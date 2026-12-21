using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using Microsoft.UI.Xaml.Media;
using Tobira.Core.Library;
using Tobira.Core.Study;
using Tobira.Core.Transcripts;
using Tobira.Services;

namespace Tobira.ViewModels;

/// <summary>One subtitle line with its own highlight flag (karaoke style).</summary>
public sealed partial class CueItem : ObservableObject
{
    public required int Index { get; init; }

    public required TimeSpan Start { get; init; }

    public required string StartText { get; init; }

    public required string Text { get; init; }

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>Furigana for this line; null while the furigana switch is off.</summary>
    [ObservableProperty]
    public partial IReadOnlyList<FuriganaSegment>? Segments { get; set; }

    /// <summary>Translation shown under the line; empty while translation is off or pending.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTranslation))]
    public partial string Translation { get; set; } = string.Empty;

    public bool HasTranslation => Translation.Length > 0;
}

/// <summary>
/// Now Playing screen: large artwork, dominant-color backdrop, transport,
/// the synced transcript with a user-adjustable delay.
/// </summary>
public sealed partial class NowPlayingViewModel : ObservableObject, IDisposable
{
    private readonly PlaybackService _playback;
    private readonly ILibraryRepository _library;
    private readonly EpisodeTextStore _texts;
    private readonly ArtworkPalette _palette;

    private CancellationTokenSource? _load;
    private SubtitleTrack _track = SubtitleTrack.Empty;
    private string? _loadedEpisodeId;
    private string? _headerEpisodeId;
    private int _activeCue = -2;
    private static readonly FuriganaConverter Furigana = new();
    private CancellationTokenSource? _furiganaCts;
    private readonly SubtitleGenerator _generator;
    private readonly Tobira.Core.AppSettings _settings;
    private readonly LineTranslator _translator;
    private CancellationTokenSource? _translateCts;
    private string? _translatingTo;

    public NowPlayingViewModel(
        PlaybackService playback,
        ILibraryRepository library,
        EpisodeTextStore texts,
        ArtworkPalette palette,
        SubtitleGenerator generator,
        Tobira.Core.AppSettings settings,
        LineTranslator translator)
    {
        _translator = translator;
        _generator = generator;
        _settings = settings;
        TranscriptEnabled = settings.TranscriptionEnabled;
        ShowFurigana = settings.ShowFurigana;
        settings.Changed += OnSettingsChanged;
        generator.Changed += OnGenerationChanged;
        CloudKey.Changed += OnKeysChanged;
        _playback = playback;
        _library = library;
        _texts = texts;
        _palette = palette;

        _playback.StateChanged += OnStateChanged;
        _playback.PositionChanged += OnPositionChanged;
        _playback.Error += OnError;

        SyncHeader();
        RefreshPosition();
    }

    /// <summary>Raised when the highlighted line moves so the view can scroll to it.</summary>
    public event Action<CueItem>? ActiveCueChanged;

    public ObservableCollection<CueItem> Cues { get; } = new();

    [ObservableProperty]
    public partial string Title { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string Subtitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial ImageSource? Artwork { get; set; }

    [ObservableProperty]
    public partial Brush? AccentBrush { get; set; }

    [ObservableProperty]
    public partial bool IsPlaying { get; set; }

    [ObservableProperty]
    public partial string PlayGlyph { get; set; } = "\uE768";

    [ObservableProperty]
    public partial double PositionSeconds { get; set; }

    [ObservableProperty]
    public partial double DurationSeconds { get; set; }

    [ObservableProperty]
    public partial string PositionText { get; set; } = "0:00";

    [ObservableProperty]
    public partial string DurationText { get; set; } = "0:00";

    [ObservableProperty]
    public partial string SpeedLabel { get; set; } = "1.0x";

    [ObservableProperty]
    public partial string SleepLabel { get; set; } = L.T("Sleep");

    [ObservableProperty]
    public partial bool HasSubtitles { get; set; }

    [ObservableProperty]
    public partial bool TranscriptEnabled { get; set; }

    [ObservableProperty]
    public partial string GenerateError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasGenerateError { get; set; }

    /// <summary>True while the current episode is being transcribed.</summary>
    [ObservableProperty]
    public partial bool IsGenerating { get; set; }

    [ObservableProperty]
    public partial double GenerateProgress { get; set; }

    [ObservableProperty]
    public partial string GenerateStatus { get; set; } = string.Empty;

    /// <summary>The service gives no progress while it works, so the bar just moves.</summary>
    [ObservableProperty]
    public partial bool IsWaitingService { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingText { get; set; }

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasError { get; set; }

    [ObservableProperty]
    public partial bool ShowFurigana { get; set; }

    [ObservableProperty]
    public partial string TranslationError { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool HasTranslationError { get; set; }

    [ObservableProperty]
    public partial bool IsLoadingFurigana { get; set; }

    public bool IsSeeking { get; set; }

    [ObservableProperty]
    public partial string Description { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string EpisodeInfo { get; set; } = string.Empty;

    public long? CollectionId => _playback.Current?.CollectionId;

    /// <summary>Loads the subtitles for the current episode; safe to call repeatedly.</summary>
    public async Task LoadAsync()
    {
        var item = _playback.Current;
        if (item is null)
        {
            _loadedEpisodeId = null;
            ResetText();
            return;
        }

        if (_loadedEpisodeId != item.EpisodeId)
        {
            _loadedEpisodeId = item.EpisodeId;
            ResetText();
        }

        _load?.Cancel();
        _load?.Dispose();
        _load = new CancellationTokenSource();
        var token = _load.Token;

        LibraryEpisode? episode;
        try
        {
            episode = await _library.GetEpisodeAsync(item.EpisodeId, token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        Description = Tobira.Core.Feeds.HtmlText.ToPlain(episode?.DescriptionHtml);
        EpisodeInfo = episode is null
            ? string.Empty
            : new EpisodeItem(episode) is var row && row.DurationText.Length > 0
                ? $"{row.DateText} \u00B7 {row.DurationText}"
                : row.DateText;

        IsLoadingText = true;

        try
        {
            var subtitles = await _texts.GetSubtitlesAsync(episode, token).ConfigureAwait(true);
            if (token.IsCancellationRequested)
            {
                return;
            }

            ApplySubtitles(subtitles);
            RefreshGeneration();
        }
        catch (OperationCanceledException)
        {
        }
        finally
        {
            if (!token.IsCancellationRequested)
            {
                IsLoadingText = false;
            }
        }
    }

    public Task TogglePlayPauseAsync() => _playback.TogglePlayPauseAsync();

    public Task NextAsync() => _playback.PlayNextAsync();

    public Task PreviousAsync() => _playback.PlayPreviousAsync();

    public void SkipBack() => _playback.Skip(-_playback.SkipSeconds);

    public void SkipForward() => _playback.Skip(_playback.SkipSeconds);

    public void SetSpeed(double speed)
    {
        _playback.SetSpeed(speed);
        SpeedLabel = $"{_playback.Speed:0.0#}x";
    }

    public void StartSleep(int minutes)
    {
        _playback.StartSleepTimer(TimeSpan.FromMinutes(minutes));
        RefreshSleep();
    }

    public void StopSleep()
    {
        _playback.StopSleepTimer();
        RefreshSleep();
    }

    public void SeekFromSlider(double seconds)
    {
        IsSeeking = false;
        _playback.Seek(TimeSpan.FromSeconds(seconds));
        RefreshPosition();
    }

    public void SeekTo(TimeSpan position)
    {
        _playback.Seek(position);
        RefreshPosition();
    }

    // ---- Furigana ----

    partial void OnShowFuriganaChanged(bool value) => _ = ApplyFuriganaAsync();

    private async Task ApplyFuriganaAsync()
    {
        _furiganaCts?.Cancel();
        var cts = _furiganaCts = new CancellationTokenSource();
        var cues = Cues.ToList();

        if (!ShowFurigana)
        {
            foreach (var cue in cues)
            {
                cue.Segments = null;
            }

            IsLoadingFurigana = false;
            return;
        }

        IsLoadingFurigana = true;
        try
        {
            var texts = cues.Select(static c => c.Text).ToArray();
            var results = await Task.Run(
                async () =>
                {
                    var list = new IReadOnlyList<FuriganaSegment>[texts.Length];
                    for (var i = 0; i < texts.Length; i++)
                    {
                        cts.Token.ThrowIfCancellationRequested();
                        list[i] = await Furigana.ConvertAsync(texts[i]).ConfigureAwait(false);
                    }

                    return list;
                },
                cts.Token).ConfigureAwait(true);

            for (var i = 0; i < cues.Count; i++)
            {
                cues[i].Segments = results[i];
            }
        }
        catch (OperationCanceledException)
        {
            // A newer request (switch toggled or new subtitles) took over.
        }
        finally
        {
            if (ReferenceEquals(_furiganaCts, cts))
            {
                IsLoadingFurigana = false;
            }
        }
    }

    // ---- Translation ----

    private string? TranslationTarget()
    {
        if (!_settings.TranslationEnabled || !_settings.TranscriptionEnabled)
        {
            return null;
        }

        var code = _settings.TranslationLanguage;
        return code.Length == 0 ? L.T("TranslationDefaultCode") : code;
    }

    /// <summary>A saved key can be what a failed translation was missing.</summary>
    private void OnKeysChanged()
    {
        if (HasTranslationError)
        {
            _ = ApplyTranslationAsync(force: true);
        }
    }

    private async Task ApplyTranslationAsync(bool force)
    {
        var target = TranslationTarget();
        var request = target is null ? null : $"{_settings.TranslationProvider}:{target}";
        if (!force && request == _translatingTo)
        {
            return;
        }

        _translatingTo = request;
        _translateCts?.Cancel();
        var cts = _translateCts = new CancellationTokenSource();
        var cues = Cues.ToList();
        foreach (var cue in cues)
        {
            cue.Translation = string.Empty;
        }

        TranslationError = string.Empty;
        HasTranslationError = false;
        if (target is null || cues.Count == 0)
        {
            return;
        }

        try
        {
            await _translator.TranslateAsync(
                cues.Select(static c => c.Text).ToArray(),
                target,
                Math.Max(0, _activeCue),
                (i, text) =>
                {
                    // A line already in the target language comes back unchanged; showing it twice is noise.
                    if (!cts.IsCancellationRequested && !string.Equals(text, cues[i].Text.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        cues[i].Translation = text;
                    }
                },
                cts.Token).ConfigureAwait(true);
        }
        catch (OperationCanceledException)
        {
        }
        catch (TranslationException ex)
        {
            if (!cts.IsCancellationRequested)
            {
                TranslationError = L.T(ex.Kind switch
                {
                    Tobira.Core.Transcripts.TranslationError.NoKey => "TranslationNoKey",
                    Tobira.Core.Transcripts.TranslationError.InvalidKey => "TranslationBadKey",
                    Tobira.Core.Transcripts.TranslationError.RateLimited => "TranslationRateLimited",
                    _ => "TranslationFailed",
                });
                HasTranslationError = true;
            }
        }
    }

    // ---- Generated subtitles ----

    public async Task GenerateSubtitlesAsync()
    {
        var item = _playback.Current;
        if (item is null || IsGenerating)
        {
            return;
        }

        var episode = await _library.GetEpisodeAsync(item.EpisodeId).ConfigureAwait(true);
        if (episode is null)
        {
            SetGenerateError(L.T("EpisodeNotInLibrary"));
            return;
        }

        try
        {
            await _generator.GenerateAsync(episode).ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is SubtitleGenerationException or OperationCanceledException)
        {
            // OnGenerationChanged shows the message; a cancel has nothing to report.
        }
    }

    public void CancelGeneration()
    {
        if (_playback.Current?.EpisodeId is { } id)
        {
            _generator.Cancel(id);
        }
    }

    private void OnGenerationChanged(string episodeId)
    {
        if (_playback.Current?.EpisodeId != episodeId)
        {
            return;
        }

        var wasGenerating = IsGenerating;
        RefreshGeneration();
        if (wasGenerating && !IsGenerating)
        {
            _ = LoadAsync();
        }
    }

    private void RefreshGeneration()
    {
        var id = _playback.Current?.EpisodeId;
        var percent = id is null ? null : _generator.Progress(id);
        IsGenerating = percent is not null;
        IsWaitingService = percent is <= 0;
        GenerateProgress = Math.Max(0, percent ?? 0);
        GenerateStatus = percent switch
        {
            > 0 => L.F("DownloadingPercent", percent),
            < -1 => L.F("TranscribingPercent", -percent - 1),
            -1 => L.T("Transcribing"),
            _ => L.T("Generating"),
        };
        SetGenerateError(id is null ? null : _generator.Error(id));
    }

    private void SetGenerateError(string? message)
    {
        GenerateError = message ?? string.Empty;
        HasGenerateError = !string.IsNullOrEmpty(message);
    }

    private void OnSettingsChanged(object? sender, EventArgs e)
    {
        TranscriptEnabled = _settings.TranscriptionEnabled;
        ShowFurigana = _settings.ShowFurigana;
        _ = ApplyTranslationAsync(force: false);
    }

    private void ApplySubtitles(SubtitleLoadResult result)
    {
        _track = result.Track;

        Cues.Clear();
        for (var i = 0; i < result.Track.Cues.Count; i++)
        {
            var cue = result.Track.Cues[i];
            Cues.Add(new CueItem
            {
                Index = i,
                Start = cue.Start,
                StartText = Format(cue.Start),
                Text = cue.SingleLineText,
            });
        }

        HasSubtitles = result.Track.Cues.Count > 0;

        _activeCue = -2;
        UpdateHighlights();

        if (ShowFurigana)
        {
            _ = ApplyFuriganaAsync();
        }

        _ = ApplyTranslationAsync(force: true);
    }

    private void ResetText()
    {
        _translateCts?.Cancel();
        _track = SubtitleTrack.Empty;
        Cues.Clear();
        HasSubtitles = false;
        _activeCue = -2;
    }

    private void SyncHeader()
    {
        var item = _playback.Current;
        if (item is null)
        {
            if (_headerEpisodeId is not null)
            {
                _headerEpisodeId = null;
                Title = string.Empty;
                Subtitle = string.Empty;
                Artwork = null;
                AccentBrush = null;
                ResetText();
            }

            IsPlaying = false;
            PlayGlyph = "\uE768";
            return;
        }

        IsPlaying = _playback.IsPlaying;
        PlayGlyph = IsPlaying ? "\uE769" : "\uE768";

        if (_headerEpisodeId == item.EpisodeId)
        {
            return;
        }

        _headerEpisodeId = item.EpisodeId;
        Title = item.Title;
        Subtitle = item.ShowTitle ?? string.Empty;
        Artwork = Tobira.ViewModels.Artwork.Load(item.ArtworkUrl, 640);

        _ = LoadAccentAsync(item.ArtworkUrl);
        _ = LoadAsync();
    }

    private async Task LoadAccentAsync(string? artworkUrl)
    {
        var color = await _palette.GetDominantColorAsync(artworkUrl).ConfigureAwait(true);
        AccentBrush = color is null ? null : new SolidColorBrush(color.Value);
        Tobira.UiState.SetCoverColor(color);
    }

    private void OnStateChanged(object? sender, EventArgs e)
    {
        SyncHeader();
        RefreshSleep();
        UpdateHighlights();
    }

    private void OnPositionChanged(object? sender, EventArgs e)
    {
        RefreshPosition();
        UpdateHighlights();
    }

    private void OnError(object? sender, string message) => ShowError(message);

    private void RefreshPosition()
    {
        var position = _playback.Position;
        var duration = _playback.Duration ?? TimeSpan.Zero;

        DurationSeconds = Math.Max(0, duration.TotalSeconds);
        if (!IsSeeking)
        {
            PositionSeconds = Math.Max(0, Math.Min(position.TotalSeconds, DurationSeconds));
            PositionText = Format(position);
        }

        DurationText = Format(duration);
    }

    private void RefreshSleep()
    {
        SleepLabel = _playback.Sleep.IsRunning
            ? $"{L.T("Sleep")} {Format(_playback.Sleep.Remaining)}"
            : L.T("Sleep");
    }

    /// <summary>
    /// The line a video shows now. The line already on screen outlives its cue through short silences;
    /// after a jump into a silence nothing is shown.
    /// </summary>
    public CueItem? CaptionCue(CueItem? shown)
    {
        var position = _playback.Position;
        var active = _track.IndexAt(position);
        var index = active >= 0 ? active : _track.CaptionIndexAt(position, TimeSpan.FromSeconds(3));
        var cue = index >= 0 && index < Cues.Count ? Cues[index] : null;
        return active >= 0 || ReferenceEquals(cue, shown) ? cue : null;
    }

    private void UpdateHighlights()
    {
        var position = _playback.Position;

        var cueIndex = _track.IndexAt(position);
        if (cueIndex != _activeCue)
        {
            if (_activeCue >= 0 && _activeCue < Cues.Count)
            {
                Cues[_activeCue].IsActive = false;
            }

            _activeCue = cueIndex;

            if (cueIndex >= 0 && cueIndex < Cues.Count)
            {
                var cue = Cues[cueIndex];
                cue.IsActive = true;
                ActiveCueChanged?.Invoke(cue);
            }
        }

    }

    private void ShowError(string message)
    {
        ErrorMessage = message;
        HasError = true;
    }

    internal static string Format(TimeSpan value) =>
        value.TotalHours >= 1
            ? value.ToString(@"h\:mm\:ss")
            : value.ToString(@"m\:ss");

    public void Dispose()
    {
        _load?.Cancel();
        _load?.Dispose();
        _translateCts?.Cancel();
        _playback.StateChanged -= OnStateChanged;
        _playback.PositionChanged -= OnPositionChanged;
        _playback.Error -= OnError;
        _settings.Changed -= OnSettingsChanged;
        _generator.Changed -= OnGenerationChanged;
        CloudKey.Changed -= OnKeysChanged;
    }
}
