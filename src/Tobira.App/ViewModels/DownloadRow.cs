using CommunityToolkit.Mvvm.ComponentModel;
using Tobira.Core.Playback;

namespace Tobira.ViewModels;

/// <summary>One unfinished download in the queue.</summary>
public sealed partial class DownloadRow : ObservableObject
{
    public DownloadRow(string episodeId, string title)
    {
        EpisodeId = episodeId;
        Title = title;
    }

    public string EpisodeId { get; }

    public string Title { get; }

    [ObservableProperty]
    public partial double Percent { get; set; }

    [ObservableProperty]
    public partial string Status { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ActionText { get; set; } = string.Empty;

    public DownloadState State { get; private set; }

    public void Update(DownloadJob job)
    {
        State = job.State;
        Percent = job.Progress * 100;
        Status = L.T(job.State switch
        {
            DownloadState.Queued => "DownloadQueued",
            DownloadState.Downloading => "Downloading",
            DownloadState.Failed => "DownloadStopped",
            _ => "DownloadPaused",
        });
        ActionText = L.T(job.State is DownloadState.Queued or DownloadState.Downloading ? "Pause" : "Resume");
    }
}
