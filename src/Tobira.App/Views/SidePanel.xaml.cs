using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Tobira.Core;
using Tobira.ViewModels;

namespace Tobira.Views;

/// <summary>Right panel: transcript, queue and episode details.</summary>
public sealed partial class SidePanel : UserControl
{
    private readonly SidePanelSettings _settings;

    public SidePanel()
    {
        ViewModel = App.Services.GetRequiredService<NowPlayingViewModel>();
        Player = App.Services.GetRequiredService<PlayerViewModel>();
        _settings = App.Services.GetRequiredService<SidePanelSettings>();
        InitializeComponent();
        _follower = new CueFollower(CueList, ViewModel, "side");
        // The artwork is a whole square as wide as the panel; the transcript card takes a good part of the height.
        CueHost.SizeChanged += (_, e) =>
        {
            var side = Math.Floor(Math.Clamp(e.NewSize.Width - 24, 96, 420));
            BigCover.CoverWidth = side;
            BigCover.CoverHeight = side;
            BigCover.Refit();
            SizeTranscript();
        };
        ViewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(NowPlayingViewModel.HasSubtitles))
            {
                SizeTranscript();
            }
            else if (e.PropertyName == nameof(NowPlayingViewModel.Title))
            {
                CueHost.ChangeView(null, 0, null, disableAnimation: true);
                UpdateEmptyState();
            }
        };
        // Following the spoken line never moves the page around the transcript.
        var state = _settings.Load();
        WasOpen = state.IsOpen;
        Width = state.Width;
        Tabs.SelectedItem = Tabs.Items[Math.Clamp(state.Tab, 0, Tabs.Items.Count - 1)];
        ViewModel.PropertyChanged += (_, e) => { if (e.PropertyName == "TranscriptEnabled") ApplyTranscriptSetting(); };
        ApplyTranscriptSetting();
        UpdateEmptyState();
    }

    private readonly CueFollower _follower;

    public NowPlayingViewModel ViewModel { get; }

    /// <summary>The line being spoken is bright; the others are dimmed.</summary>
    public static double CueOpacity(bool active) => active ? 1 : 0.5;

    private void Description_TimeRequested(object? sender, TimeSpan time) => ViewModel.SeekTo(time);

    /// <summary>With nothing playing there is no cover, title or transcript to show, so no empty cards either.</summary>
    private void UpdateEmptyState()
    {
        var playing = ViewModel.Title.Length > 0;
        CueContent.Visibility = Show(playing);
        DetailsContent.Visibility = Show(playing);
        NothingPlaying.Visibility = Show(!playing && SelectedTab != 1);
    }

    private void ApplyTranscriptSetting()
    {
        // The first tab is about what is playing; only its transcript part can be turned off.
        TranscriptCard.Visibility = Show(ViewModel.TranscriptEnabled);
    }

    /// <summary>With lines the list has a fixed height and scrolls inside; without them it fits its message.</summary>
    private void SizeTranscript() => CueList.Height = ViewModel.HasSubtitles
        ? Math.Clamp(CueHost.ActualHeight * 0.6, 240, 520)
        : double.NaN;

    private async void Generate_Click(object sender, RoutedEventArgs e) => await ViewModel.GenerateSubtitlesAsync();

    private void CancelGenerate_Click(object sender, RoutedEventArgs e) => ViewModel.CancelGeneration();

    public PlayerViewModel Player { get; }

    /// <summary>Over the page the panel needs to blur what is behind it; docked it matches the page layer.</summary>
    public void SetOverlay(bool overlay) => PanelRoot.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources[
        overlay ? "AcrylicInAppFillColorDefaultBrush" : "LayerFillColorDefaultBrush"];

    public event EventHandler<long>? ShowRequested;

    public event EventHandler? CloseRequested;

    private void Close_Click(object sender, RoutedEventArgs e) => CloseRequested?.Invoke(this, EventArgs.Empty);

    public int SelectedTab => Math.Max(0, Tabs.Items.IndexOf(Tabs.SelectedItem));

    /// <summary>Reloads texts, e.g. after a subtitle import done on another page.</summary>
    public void Refresh() => _ = ViewModel.LoadAsync();

    /// <summary>Whether the panel was open when the app last ran.</summary>
    public bool WasOpen { get; private set; }

    public void SaveState(bool isOpen) => Save(new SidePanelState(isOpen, SelectedTab, Width));

    private void Save(SidePanelState state)
    {
        try
        {
            _settings.Save(state);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The panel still works; only its state is not remembered.
        }
    }

    private void Tabs_SelectionChanged(SelectorBar sender, SelectorBarSelectionChangedEventArgs args)
    {
        var index = SelectedTab;
        CueHost.Visibility = Show(index == 0);
        if (index == 0)
        {
            _follower.Refresh();
        }

        QueueHost.Visibility = Show(index == 1);
        DetailsHost.Visibility = Show(index == 2);
        UpdateEmptyState();

        SaveState(_settings.Load().IsOpen);
    }

    private static Visibility Show(bool value) => value ? Visibility.Visible : Visibility.Collapsed;

    private void Grip_ManipulationDelta(object sender, ManipulationDeltaRoutedEventArgs e) =>
        Width = SidePanelSettings.ClampWidth(ActualWidth - e.Delta.Translation.X);

    private void Grip_ManipulationCompleted(object sender, ManipulationCompletedRoutedEventArgs e) => SaveState(true);

    private void Item_Click(object sender, ItemClickEventArgs e)
    {
        switch (e.ClickedItem)
        {
            case CueItem cue when !_follower.ClickSuppressed:
                ViewModel.SeekTo(cue.Start);

                break;
        }
    }

    private async void Queue_ItemClick(object sender, ItemClickEventArgs e)
    {
        if (e.ClickedItem is QueueRow row)
        {
            await Player.PlayQueueItemAsync(row.Item);
        }
    }

    private void QueueUp_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: QueueRow row })
        {
            Player.MoveQueueItem(row.Item, -1);
        }
    }

    private void QueueDown_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: QueueRow row })
        {
            Player.MoveQueueItem(row.Item, 1);
        }
    }

    private void QueueRemove_Click(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement { Tag: QueueRow row })
        {
            Player.RemoveQueueItem(row.Item);
        }
    }

    private void ClearQueue_Click(object sender, RoutedEventArgs e) => Player.ClearUpcoming();

    private void ViewShow_Click(object sender, RoutedEventArgs e)
    {
        if (ViewModel.CollectionId is { } id)
        {
            ShowRequested?.Invoke(this, id);
        }
    }
}
