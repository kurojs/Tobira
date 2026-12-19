using System.Diagnostics;
using Microsoft.UI.Dispatching;
using Tobira.Core;
using Tobira.Core.Library;
using Tobira.Core.Playback;
using Tobira.Core.Study;
using Windows.Media;
using Windows.Media.Core;
using Windows.Media.Playback;
using Windows.Media.Streaming.Adaptive;
using Windows.Storage.Streams;

namespace Tobira.Services;

/// <summary>
/// Single playback engine for the whole window. Owns the <see cref="MediaPlayer"/>,
/// the L.T("UpNext") queue, the sleep timer and progress persistence. UI code
/// talks to this service; the player bar renders it through <see cref="ViewModels.PlayerViewModel"/>.
/// </summary>
public sealed class PlaybackService : IDisposable
{
    private readonly ILibraryRepository _library;
    private readonly AudioDownloadStore _downloads;
    private readonly AppSettings _settings;
    private readonly ListeningLog _listening;
    private readonly object _listenGate = new();
    private DateTimeOffset _listenTick = DateTimeOffset.MinValue;
    private double _pendingListen;
    private readonly MediaPlayer _player = new();
    private readonly PlaybackQueue _queue = new();
    private readonly SleepTimer _sleep = new();
    private readonly DispatcherQueue? _dispatcher = DispatcherQueue.GetForCurrentThread();

    private string? _episodeId;
    private TimeSpan _savedPosition;
    private TimeSpan? _durationHint;
    private TimeSpan? _duration;
    private double _speed = 1.0;
    private DateTimeOffset _lastPersist = DateTimeOffset.MinValue;
    private bool _disposed;

    public PlaybackService(ILibraryRepository library, AudioDownloadStore downloads, AppSettings settings, ListeningLog listening)
    {
        _settings = settings;
        _listening = listening;
        _speed = settings.Speed;
        _library = library;
        _downloads = downloads;

        VideoFrames.Attach(_player);
        _player.AutoPlay = false;
        _player.AudioCategory = MediaPlayerAudioCategory.Speech;

        var session = _player.PlaybackSession;
        session.PositionChanged += OnPositionChanged;
        session.PlaybackStateChanged += OnPlaybackStateChanged;
        session.NaturalVideoSizeChanged += (_, _) => UpdateVideo();
        _player.MediaOpened += OnMediaOpened;
        _player.MediaEnded += OnMediaEnded;
        _player.MediaFailed += OnMediaFailed;

        _downloads.Changed += (_, _) => RaiseState();
        ConfigureSmtc();
    }

    /// <summary>Current episode or playing state changed (also fires when the queue changes).</summary>
    public event EventHandler? StateChanged;

    /// <summary>Position or duration moved; fires a few times per second while playing.</summary>
    public event EventHandler? PositionChanged;

    /// <summary>User-facing playback failure.</summary>
    public event EventHandler<string>? Error;

    public PlaybackQueue Queue => _queue;

    /// <summary>The shared player, so a video surface can draw its picture.</summary>
    public MediaPlayer Player => _player;

    /// <summary>The episode now loaded has a video track (video podcasts).</summary>
    public bool HasVideo { get; private set; }

    /// <summary>Width / height of the video, 16:9 until known.</summary>
    public double VideoAspect { get; private set; } = 16.0 / 9.0;

    private string? _videoUrl;
    private bool _playingVideoUrl;

    /// <summary>The listener asked to see the picture; kept while the app runs.</summary>
    public bool VideoRequested { get; private set; }

    /// <summary>This episode has a picture, either in the audio file or as a separate video version.</summary>
    public bool CanShowVideo => _videoUrl is not null || HasVideo;

    /// <summary>Shows or hides the picture, switching between the audio and video versions at the same position.</summary>
    public async Task SetVideoRequestedAsync(bool requested)
    {
        VideoRequested = requested;
        if (_videoUrl is not null && requested != _playingVideoUrl && _episodeId is not null)
        {
            var playing = IsPlaying;
            await PersistAsync(force: true).ConfigureAwait(true);
            await StartCurrentAsync(playing).ConfigureAwait(true);
        }

        VideoChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>HasVideo or VideoAspect changed (raised on the UI thread).</summary>
    public event EventHandler? VideoChanged;

    private void UpdateVideo()
    {
        var session = _player.PlaybackSession;
        var width = session.NaturalVideoWidth;
        var height = session.NaturalVideoHeight;
        var has = width > 0 && height > 0;
        void Apply()
        {
            var aspect = has ? Math.Clamp((double)width / height, 0.5, 3.0) : VideoAspect;
            if (has == HasVideo && Math.Abs(aspect - VideoAspect) < 0.001)
            {
                return;
            }

            HasVideo = has;
            VideoAspect = aspect;
            VideoChanged?.Invoke(this, EventArgs.Empty);
        }

        if (_dispatcher is null || _dispatcher.HasThreadAccess)
        {
            Apply();
        }
        else
        {
            _dispatcher.TryEnqueue(Apply);
        }
    }

    /// <summary>Loads what was playing last time, paused at the saved position.</summary>
    public async Task RestoreAsync()
    {
        if (_queue.Current is not null || LastQueue.Load() is not { Items.Count: > 0 } saved)
        {
            return;
        }

        _queue.SetQueue(saved.Items, Math.Clamp(saved.Index, 0, saved.Items.Count - 1));
        await StartCurrentAsync(play: false).ConfigureAwait(true);
    }

    public QueueItem? Current => _queue.Current;

    public bool HasCurrent => _queue.Current is not null;

    public bool IsPlaying => _player.PlaybackSession.PlaybackState == MediaPlaybackState.Playing;

    public TimeSpan Position => _player.PlaybackSession.Position;

    public TimeSpan? Duration => _duration ?? _durationHint;

    public double Speed => _speed;

    private bool _repeat;
    private bool _shuffle;

    public event EventHandler? ModesChanged;

    public bool Repeat { get => _repeat; set { _repeat = value; ModesChanged?.Invoke(this, EventArgs.Empty); } }

    public bool Shuffle => _shuffle;

    /// <summary>Shuffles the episodes still to come. Turning it off keeps the current order.</summary>
    public void SetShuffle(bool on)
    {
        _shuffle = on;
        ModesChanged?.Invoke(this, EventArgs.Empty);
        if (!on) return;
        for (var i = _queue.Items.Count - 1; i > _queue.CurrentIndex + 1; i--)
        {
            _queue.Move(Random.Shared.Next(_queue.CurrentIndex + 1, i + 1), i);
        }

        RaiseState();
    }
    public double Volume { get => _player.Volume; set => _player.Volume = value; }

    public int SkipSeconds => _settings.SkipSeconds;

    public SleepTimer Sleep => _sleep;

    public bool IsDownloaded(string episodeId) => _downloads.IsDownloaded(episodeId);

    /// <summary>Queues a whole list (a show's episodes) and starts at <paramref name="startIndex"/>.</summary>
    public async Task PlayAsync(IReadOnlyList<QueueItem> items, int startIndex = 0)
    {
        if (items.Count == 0)
        {
            return;
        }

        await PersistAsync(force: true).ConfigureAwait(true);
        _queue.SetQueue(items, startIndex);
        await StartCurrentAsync().ConfigureAwait(true);
    }

    /// <summary>Plays one episode, replacing the queue.</summary>
    public Task PlayAsync(QueueItem item) => PlayAsync(new[] { item });

    public async Task PlayAtAsync(int index)
    {
        await PersistAsync(force: true).ConfigureAwait(true);
        if (_queue.PlayAt(index) is not null)
        {
            await StartCurrentAsync().ConfigureAwait(true);
        }
    }

    public async Task TogglePlayPauseAsync()
    {
        var item = _queue.Current;
        if (item is null)
        {
            return;
        }

        if (IsPlaying)
        {
            await PauseAsync().ConfigureAwait(true);
            return;
        }

        if (_player.Source is null)
        {
            await StartCurrentAsync().ConfigureAwait(true);
            return;
        }

        // Pressing play on a finished episode restarts it instead of sitting at the end.
        if (Duration is { } total && total > TimeSpan.Zero && Position >= total - TimeSpan.FromSeconds(1))
        {
            Seek(TimeSpan.Zero);
        }

        _player.Play();
        UpdateSmtcStatus();
        RaiseState();
    }

    public async Task PauseAsync()
    {
        _player.Pause();
        await PersistAsync(force: true).ConfigureAwait(true);
        UpdateSmtcStatus();
        RaiseState();
    }

    public void Seek(TimeSpan position)
    {
        if (!HasCurrent)
        {
            return;
        }

        var target = position;
        if (target < TimeSpan.Zero)
        {
            target = TimeSpan.Zero;
        }

        if (Duration is { } total && total > TimeSpan.Zero && target > total)
        {
            target = total;
        }

        _player.PlaybackSession.Position = target;
        UpdateTimeline();
        RaisePosition();
    }

    public void Skip(int seconds) =>
        Seek(PlaybackPolicy.Skip(Position, TimeSpan.FromSeconds(seconds), Duration));

    public void SetSpeed(double speed)
    {
        var target = PlaybackPolicy.ClampSpeed(speed);

        // Nothing loaded yet: keep the preference, apply it on MediaOpened.
        if (_player.Source is null)
        {
            _speed = target;
            SaveSpeed();
            RaiseState();
            return;
        }

        var session = _player.PlaybackSession;

        // Media Foundation does not honour every rate for every codec; ask first.
        if (!session.IsSupportedPlaybackRateRange(target, target))
        {
            ReportError(L.F("SpeedUnsupported", target));
            return;
        }

        session.PlaybackRate = target;
        _speed = target;
        SaveSpeed();
        RaiseState();
    }

    private void SaveSpeed()
    {
        try
        {
            _settings.Speed = _speed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }

    public async Task PlayNextAsync()
    {
        if (_queue.Current is null)
        {
            return;
        }

        await PersistAsync(force: true).ConfigureAwait(true);
        if (_queue.MoveNext() is not null)
        {
            await StartCurrentAsync().ConfigureAwait(true);
        }
    }

    public async Task PlayPreviousAsync()
    {
        if (_queue.Current is null)
        {
            return;
        }

        // Standard behaviour: restart the current episode before jumping back.
        if (Position > TimeSpan.FromSeconds(5))
        {
            Seek(TimeSpan.Zero);
            return;
        }

        if (_queue.CurrentIndex > 0)
        {
            await PersistAsync(force: true).ConfigureAwait(true);
            _queue.PlayAt(_queue.CurrentIndex - 1);
            await StartCurrentAsync().ConfigureAwait(true);
            return;
        }

        Seek(TimeSpan.Zero);
    }

    public bool MoveInQueue(int from, int to)
    {
        var moved = _queue.Move(from, to);
        if (moved)
        {
            RaiseState();
        }

        return moved;
    }

    /// <summary>Removes a queued episode; the current one is never removed.</summary>
    public bool RemoveFromQueue(string episodeId)
    {
        if (episodeId == _episodeId)
        {
            return false;
        }

        var removed = _queue.Remove(episodeId);
        if (removed)
        {
            RaiseState();
        }

        return removed;
    }

    public void StartSleepTimer(TimeSpan duration)
    {
        _sleep.Start(duration);
        RaiseState();
    }

    public void StopSleepTimer()
    {
        _sleep.Stop();
        RaiseState();
    }

    /// <summary>Called once per second by the UI timer; pauses when the sleep timer expires.</summary>
    public void Tick()
    {
        if (!_sleep.Tick())
        {
            return;
        }

        _ = PauseAsync();
        RaiseState();
    }

    public async Task DownloadAsync(QueueItem item, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(item.AudioUrl))
        {
            return;
        }

        await _downloads.DownloadAsync(item.EpisodeId, item.AudioUrl, progress, cancellationToken)
            .ConfigureAwait(true);
        await _library.SetDownloadedAsync(item.EpisodeId, true).ConfigureAwait(true);
    }

    public void DeleteDownload(string episodeId)
    {
        _downloads.Delete(episodeId);
        _ = _library.SetDownloadedAsync(episodeId, false);
    }

    /// <summary>Writes the current position; called on pause, episode change and app close.</summary>
    public Task FlushAsync() => PersistAsync(force: true);

    // Bumped by every load, so a slow one (HLS) cannot replace a newer request for the same episode.
    private int _loadId;

    private async Task StartCurrentAsync(bool play = true)
    {
        var load = ++_loadId;
        var item = _queue.Current;
        if (item is null || string.IsNullOrWhiteSpace(item.AudioUrl))
        {
            _episodeId = null;
            _duration = null;
            _player.Source = null;
            RaiseState();
            RaisePosition();
            return;
        }

        // Switching between audio and video of the same episode keeps what is playing until the other is ready.
        var switching = _episodeId == item.EpisodeId && _player.Source is not null;
        _episodeId = item.EpisodeId;
        _duration = null;
        _durationHint = item.Duration;
        _savedPosition = TimeSpan.Zero;
        if (!switching)
        {
            _videoUrl = null;
        }

        _playingVideoUrl = false;

        try
        {
            var episode = await _library.GetEpisodeAsync(item.EpisodeId).ConfigureAwait(true);
            if (episode is not null)
            {
                _savedPosition = TimeSpan.FromSeconds(episode.PositionSeconds);
                _durationHint ??= episode.Duration;
                _videoUrl = episode.VideoUrl;
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
        }

        if (load != _loadId)
        {
            return;
        }

        var local = _downloads.FindExisting(item.EpisodeId);
        var uri = local is not null
            ? new Uri(local, UriKind.Absolute)
            : new Uri(item.AudioUrl!, UriKind.Absolute);

        if (VideoRequested && Uri.TryCreate(_videoUrl, UriKind.Absolute, out var videoUri))
        {
            uri = videoUri;
            _playingVideoUrl = true;
        }

        _lastPersist = DateTimeOffset.UtcNow;
        if (HasVideo)
        {
            // The picture of the previous episode must not stay while the next one opens.
            HasVideo = false;
            VideoChanged?.Invoke(this, EventArgs.Empty);
        }

        if (!switching)
        {
            _player.Source = null;
        }

        var source = await CreateSourceAsync(uri, load).ConfigureAwait(true);
        if (load != _loadId || _episodeId != item.EpisodeId)
        {
            source.Dispose();
            return;
        }

        if (switching)
        {
            // The old version kept playing while the new one was prepared.
            play = IsPlaying;
            _savedPosition = _player.PlaybackSession.Position;
        }

        _player.Source = source;
        if (play)
        {
            _player.Play();
        }

        UpdateSmtc(item);
        UpdateSmtcStatus();
        RaiseState();
        RaisePosition();
    }

    // 720p is plenty for a window and decodes without stutter; full screen lifts the cap.
    private const uint WindowBitrate = 4_500_000;

    private AdaptiveMediaSource? _adaptive;
    private bool _fullQuality;

    public void SetVideoFullQuality(bool full)
    {
        _fullQuality = full;
        if (_adaptive is not null)
        {
            _adaptive.DesiredMaxBitrate = full ? null : WindowBitrate;
        }
    }

    private async Task<MediaSource> CreateSourceAsync(Uri uri, int load)
    {
        _adaptive = null;
        if (!uri.IsFile && uri.AbsolutePath.EndsWith(".m3u8", StringComparison.OrdinalIgnoreCase))
        {
            var result = await AdaptiveMediaSource.CreateFromUriAsync(uri);
            if (result.Status == AdaptiveMediaSourceCreationStatus.Success && load == _loadId)
            {
                _adaptive = result.MediaSource;

                // Start on the best picture under the cap instead of climbing up from the lowest one.
                var start = _adaptive.AvailableBitrates.Where(static b => b <= WindowBitrate).DefaultIfEmpty(0u).Max();
                if (start > 0)
                {
                    _adaptive.InitialBitrate = start;
                }

                SetVideoFullQuality(_fullQuality);
                return MediaSource.CreateFromAdaptiveMediaSource(_adaptive);
            }
        }

        return MediaSource.CreateFromUri(uri);
    }

    private void OnMediaOpened(MediaPlayer sender, object args)
    {
        var session = sender.PlaybackSession;
        if (session.NaturalDuration > TimeSpan.Zero)
        {
            _duration = session.NaturalDuration;
        }

        var resume = PlaybackPolicy.ResumePosition(_savedPosition, Duration);
        if (resume > TimeSpan.Zero)
        {
            session.Position = resume;
        }

        session.PlaybackRate = _speed;
        UpdateVideo();
        UpdateTimeline();
        RaisePosition();
        RaiseState();
    }

    private async void OnMediaEnded(MediaPlayer sender, object args)
    {
        var finished = _episodeId;
        await PersistAsync(force: true, markPlayed: true).ConfigureAwait(true);
        if (finished is not null && _settings.DeleteAfterPlayed && _downloads.IsDownloaded(finished))
        {
            // Let go of the file before deleting it.
            _dispatcher?.TryEnqueue(() =>
            {
                if (_episodeId == finished)
                {
                    _player.Source = null;
                }

                DeleteDownload(finished);
            });
        }

        if (Repeat && _queue.Current is not null)
        {
            await StartCurrentAsync().ConfigureAwait(true);
            return;
        }

        if (_queue.HasNext && _queue.MoveNext() is { } next && !string.IsNullOrWhiteSpace(next.AudioUrl))
        {
            await StartCurrentAsync().ConfigureAwait(true);
            return;
        }

        UpdateSmtcStatus();
        RaiseState();
    }

    private void OnMediaFailed(MediaPlayer sender, MediaPlayerFailedEventArgs args)
    {
        Debug.WriteLine($"MediaFailed: {args.Error} {args.ErrorMessage} {args.ExtendedErrorCode}");
        // A broken video version must not stop the episode: go back to the audio.
        if (_playingVideoUrl)
        {
            _dispatcher?.TryEnqueue(async () => await SetVideoRequestedAsync(false));
            return;
        }

        ReportError(L.T("PlaybackFailed"));
        RaiseState();
    }

    /// <summary>Listened time per day and the day streak (H5).</summary>
    public ListeningLog Listening => _listening;

    private void TrackListening(bool playing)
    {
        var now = DateTimeOffset.UtcNow;
        lock (_listenGate)
        {
            if (playing)
            {
                if (_listenTick != DateTimeOffset.MinValue)
                {
                    var delta = (now - _listenTick).TotalSeconds;
                    if (delta is > 0 and <= 5)
                    {
                        _pendingListen += delta;
                    }
                }

                _listenTick = now;
            }
            else
            {
                _listenTick = DateTimeOffset.MinValue;
            }

            if (_pendingListen >= (playing ? 15 : 0.5))
            {
                try
                {
                    _listening.Add(DateOnly.FromDateTime(DateTime.Now), _pendingListen);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Statistics are optional: never break playback over them.
                }

                _pendingListen = 0;
            }
        }
    }

    private void OnPositionChanged(MediaPlaybackSession sender, object args)
    {
        TrackListening(sender.PlaybackState == MediaPlaybackState.Playing);
        RaisePosition();

        var now = DateTimeOffset.UtcNow;
        if (PlaybackPolicy.ShouldPersist(now - _lastPersist, sender.Position, Duration))
        {
            _lastPersist = now;
            _ = PersistAsync(force: false);
        }
    }

    private void OnPlaybackStateChanged(MediaPlaybackSession sender, object args)
    {
        TrackListening(sender.PlaybackState == MediaPlaybackState.Playing);
        UpdateSmtcStatus();
        RaiseState();

        if (sender.PlaybackState == MediaPlaybackState.Paused)
        {
            _ = PersistAsync(force: true);
        }
    }

    private async Task PersistAsync(bool force, bool markPlayed = false)
    {
        var id = _episodeId;
        if (id is null)
        {
            return;
        }

        var position = _player.PlaybackSession.Position;
        var duration = Duration ?? TimeSpan.Zero;

        // Closing before the media opened must not erase the saved position.
        if (!markPlayed && _duration is null && position == TimeSpan.Zero && _savedPosition > TimeSpan.Zero)
        {
            return;
        }

        if (markPlayed)
        {
            position = TimeSpan.Zero;
        }
        else if (!force && position < PlaybackPolicy.MinimumResumePosition)
        {
            return;
        }

        try
        {
            await _library
                .SetPlaybackAsync(id, position.TotalSeconds, duration.TotalSeconds)
                .ConfigureAwait(false);

            if (markPlayed)
            {
                await _library.MarkPlayedAsync(id, true).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException)
        {
        }
    }

    // ---- System media controls: the Windows media overlay, media keys, FluentFlyout and the like ----
    //
    // The player's own integration is switched off. Left on, it fills the session from the tags of the file
    // and ignores everything written here (no title, artist or cover; next, previous and shuffle disabled).
    // With it off, the app says what is playing, how far along it is, which buttons work and the shuffle
    // and repeat state, and answers every request that comes back.

    private static readonly HttpClient ArtworkClient = new() { Timeout = TimeSpan.FromSeconds(15) };

    private (string Url, RandomAccessStreamReference Reference)? _artworkCache;
    private bool? _smtcNext;
    private bool? _smtcPrevious;

    private SystemMediaTransportControls Smtc => _player.SystemMediaTransportControls;

    private void ConfigureSmtc()
    {
        _player.CommandManager.IsEnabled = false;
        var smtc = Smtc;
        smtc.IsEnabled = true;
        smtc.IsPlayEnabled = true;
        smtc.IsPauseEnabled = true;
        smtc.IsStopEnabled = true;
        smtc.IsFastForwardEnabled = true;
        smtc.IsRewindEnabled = true;
        smtc.PlaybackStatus = MediaPlaybackStatus.Closed;
        smtc.ButtonPressed += OnSmtcButtonPressed;
        smtc.PlaybackPositionChangeRequested += OnSmtcPositionRequested;
        smtc.PlaybackRateChangeRequested += OnSmtcRateRequested;
        smtc.ShuffleEnabledChangeRequested += OnSmtcShuffleRequested;
        smtc.AutoRepeatModeChangeRequested += OnSmtcRepeatRequested;
        ModesChanged += OnModesChangedForSmtc;
        OnModesChangedForSmtc(this, EventArgs.Empty);
        UpdateSmtcButtons();
    }

    /// <summary>Requests come on another thread; the player and the queue are used from the UI thread.</summary>
    private void OnUi(Action action)
    {
        if (_dispatcher is null || _dispatcher.HasThreadAccess)
        {
            action();
            return;
        }

        _dispatcher.TryEnqueue(() => action());
    }

    private void OnSmtcButtonPressed(
        SystemMediaTransportControls sender,
        SystemMediaTransportControlsButtonPressedEventArgs args)
    {
        var button = args.Button;
        OnUi(() =>
        {
            switch (button)
            {
                case SystemMediaTransportControlsButton.Play:
                    if (!IsPlaying)
                    {
                        _ = TogglePlayPauseAsync();
                    }

                    break;
                case SystemMediaTransportControlsButton.Pause:
                case SystemMediaTransportControlsButton.Stop:
                    if (IsPlaying)
                    {
                        _ = PauseAsync();
                    }

                    break;
                case SystemMediaTransportControlsButton.Next:
                    _ = PlayNextAsync();
                    break;
                case SystemMediaTransportControlsButton.Previous:
                    _ = PlayPreviousAsync();
                    break;
                case SystemMediaTransportControlsButton.FastForward:
                    Skip(SkipSeconds);
                    break;
                case SystemMediaTransportControlsButton.Rewind:
                    Skip(-SkipSeconds);
                    break;
            }
        });
    }

    private void OnSmtcPositionRequested(SystemMediaTransportControls sender, PlaybackPositionChangeRequestedEventArgs args)
    {
        var position = args.RequestedPlaybackPosition;
        OnUi(() => Seek(position));
    }

    private void OnSmtcRateRequested(SystemMediaTransportControls sender, PlaybackRateChangeRequestedEventArgs args)
    {
        var rate = args.RequestedPlaybackRate;
        OnUi(() => SetSpeed(rate));
    }

    private void OnSmtcShuffleRequested(SystemMediaTransportControls sender, ShuffleEnabledChangeRequestedEventArgs args)
    {
        var on = args.RequestedShuffleEnabled;
        OnUi(() => SetShuffle(on));
    }

    private void OnSmtcRepeatRequested(SystemMediaTransportControls sender, AutoRepeatModeChangeRequestedEventArgs args)
    {
        // The app repeats the episode, so any repeat mode that is asked for is that one.
        var repeat = args.RequestedAutoRepeatMode != MediaPlaybackAutoRepeatMode.None;
        OnUi(() => Repeat = repeat);
    }

    private void OnModesChangedForSmtc(object? sender, EventArgs e)
    {
        var smtc = Smtc;
        smtc.ShuffleEnabled = _shuffle;
        smtc.AutoRepeatMode = _repeat ? MediaPlaybackAutoRepeatMode.Track : MediaPlaybackAutoRepeatMode.None;
    }

    /// <summary>Title, show and cover of the episode that is loading, so the overlay changes at once.</summary>
    private void UpdateSmtc(QueueItem item)
    {
        var smtc = Smtc;
        var updater = smtc.DisplayUpdater;
        var show = item.ShowTitle ?? string.Empty;
        updater.Type = MediaPlaybackType.Music;
        updater.AppMediaId = item.EpisodeId;
        var music = updater.MusicProperties;
        music.Title = item.Title;
        music.Artist = show;
        music.AlbumArtist = show;
        music.AlbumTitle = show;

        // A cover already fetched is used straight away; otherwise the app icon stands in until it arrives,
        // so the previous episode's cover never stays under a new title.
        var cached = _artworkCache is { } known && known.Url == item.ArtworkUrl;
        updater.Thumbnail = cached ? _artworkCache!.Value.Reference : LogoReference();
        updater.Update();

        var hint = item.Duration ?? TimeSpan.Zero;
        smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero,
            MinSeekTime = TimeSpan.Zero,
            MaxSeekTime = hint,
            EndTime = hint,
            Position = TimeSpan.Zero,
        });

        if (!cached)
        {
            _ = LoadSmtcArtworkAsync(item);
        }
    }

    private static RandomAccessStreamReference? LogoReference()
    {
        try
        {
            var logo = File.ReadAllBytes(Path.Combine(AppContext.BaseDirectory, "Assets", "Square150x150Logo.scale-200.png"));
            return RandomAccessStreamReference.CreateFromStream(new MemoryStream(logo).AsRandomAccessStream());
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            return null;
        }
    }

    /// <summary>
    /// The cover is read here and handed over as a stream: a web address given to the system is opened
    /// by whoever reads the session, later and on their side, and often comes out empty.
    /// </summary>
    private async Task LoadSmtcArtworkAsync(QueueItem item)
    {
        if (!Uri.TryCreate(item.ArtworkUrl, UriKind.Absolute, out var uri)
            || !(uri.IsFile || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            return;
        }

        try
        {
            var bytes = uri.IsFile
                ? await File.ReadAllBytesAsync(uri.LocalPath).ConfigureAwait(true)
                : await ArtworkClient.GetByteArrayAsync(uri).ConfigureAwait(true);
            if (bytes.Length is 0 or > 12_000_000)
            {
                return;
            }

            var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
                await writer.FlushAsync();
                writer.DetachStream();
            }

            stream.Seek(0);
            var reference = RandomAccessStreamReference.CreateFromStream(stream);
            _artworkCache = (item.ArtworkUrl!, reference);
            if (_disposed || _episodeId != item.EpisodeId)
            {
                return;
            }

            var updater = Smtc.DisplayUpdater;
            updater.Thumbnail = reference;
            updater.Update();
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or IOException
            or UnauthorizedAccessException or InvalidOperationException or System.Runtime.InteropServices.COMException)
        {
            // No cover is not an error: the app icon stays.
            Debug.WriteLine($"SMTC artwork failed: {ex.Message}");
        }
    }

    private void UpdateSmtcStatus()
    {
        var smtc = Smtc;
        smtc.PlaybackStatus = _queue.Current is null
            ? MediaPlaybackStatus.Closed
            : IsPlaying
                ? MediaPlaybackStatus.Playing
                : MediaPlaybackStatus.Paused;
        UpdateSmtcButtons();

        // Whoever reads the session works out the position from this moment, the status and the rate.
        UpdateTimeline();
    }

    /// <summary>Next is only offered when there is a next episode; previous restarts the current one.</summary>
    private void UpdateSmtcButtons()
    {
        var smtc = Smtc;
        var next = _queue.Current is not null && _queue.HasNext;
        var previous = _queue.Current is not null;
        if (_smtcNext != next)
        {
            _smtcNext = next;
            smtc.IsNextEnabled = next;
        }

        if (_smtcPrevious != previous)
        {
            _smtcPrevious = previous;
            smtc.IsPreviousEnabled = previous;
        }
    }

    private void UpdateTimeline()
    {
        if (!HasCurrent || Duration is not { } total || total <= TimeSpan.Zero)
        {
            return;
        }

        var smtc = Smtc;
        smtc.PlaybackRate = _speed;
        smtc.UpdateTimelineProperties(new SystemMediaTransportControlsTimelineProperties
        {
            StartTime = TimeSpan.Zero,
            MinSeekTime = TimeSpan.Zero,
            MaxSeekTime = total,
            EndTime = total,
            Position = Position,
        });
    }

    private void ReportError(string message)
    {
        if (_dispatcher is null || _dispatcher.HasThreadAccess)
        {
            Error?.Invoke(this, message);
            return;
        }

        _dispatcher.TryEnqueue(() => Error?.Invoke(this, message));
    }

    private void RaiseState()
    {
        LastQueue.Save(_queue);
        if (_dispatcher is null || _dispatcher.HasThreadAccess)
        {
            StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _dispatcher.TryEnqueue(() => StateChanged?.Invoke(this, EventArgs.Empty));
    }

    private void RaisePosition()
    {
        if (_dispatcher is null || _dispatcher.HasThreadAccess)
        {
            PositionChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _dispatcher.TryEnqueue(() => PositionChanged?.Invoke(this, EventArgs.Empty));
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        try
        {
            var session = _player.PlaybackSession;
            session.PositionChanged -= OnPositionChanged;
            session.PlaybackStateChanged -= OnPlaybackStateChanged;
            _player.MediaOpened -= OnMediaOpened;
            _player.MediaEnded -= OnMediaEnded;
            _player.MediaFailed -= OnMediaFailed;
            _player.SystemMediaTransportControls.ButtonPressed -= OnSmtcButtonPressed;
            _player.Dispose();
        }
        catch (Exception ex)
        {
            Debug.WriteLine($"PlaybackService dispose failed: {ex}");
        }
    }
}
