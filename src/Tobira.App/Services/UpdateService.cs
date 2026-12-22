using System.Diagnostics;
using Tobira.Core;
using Tobira.Core.Updates;

namespace Tobira.Services;

public enum UpdateCheckResult
{
    UpToDate,
    Available,
    Failed,
}

/// <summary>
/// Looks for a newer release on GitHub, downloads its installer, checks it against the published SHA-256
/// and hands over to it. The installer replaces the app in place, so settings and library are kept.
/// </summary>
public sealed class UpdateService(HttpClient http, AppSettings settings)
{
    /// <summary>GitHub is asked at most this often, however many times the app is opened.</summary>
    private static readonly TimeSpan CheckInterval = TimeSpan.FromHours(12);

    /// <summary>The version of the running build, taken from Directory.Build.props.</summary>
    public static AppVersion Current
    {
        get
        {
            var version = typeof(UpdateService).Assembly.GetName().Version!;
            return new AppVersion(version.Major, version.Minor, version.Build);
        }
    }

    /// <summary>The newer release found by the last check, or null.</summary>
    public UpdateInfo? Available { get; private set; }

    /// <summary>Raised on whatever thread finished a check; listeners move to the UI thread themselves.</summary>
    public event EventHandler? AvailableChanged;

    /// <summary>The automatic check made when the app opens. Does nothing when the person turned it off or it ran recently.</summary>
    public async Task CheckOnLaunchAsync()
    {
        if (!settings.AutoUpdateCheck || DateTimeOffset.UtcNow - settings.LastUpdateCheck < CheckInterval)
        {
            return;
        }

        await CheckAsync();
    }

    public async Task<UpdateCheckResult> CheckAsync(CancellationToken cancellation = default)
    {
        try
        {
            Available = await UpdateChecker.CheckAsync(http, Current, cancellation);
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or OperationCanceledException)
        {
            return UpdateCheckResult.Failed;
        }

        try
        {
            settings.LastUpdateCheck = DateTimeOffset.UtcNow;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Not being able to remember the time only means the next launch checks again.
        }

        AvailableChanged?.Invoke(this, EventArgs.Empty);
        return Available is null ? UpdateCheckResult.UpToDate : UpdateCheckResult.Available;
    }

    /// <summary>
    /// Downloads and verifies the installer, then starts it. Returns once the installer is running; the caller
    /// saves its state and exits so the installer can replace the files.
    /// </summary>
    /// <exception cref="InvalidDataException">The download does not match the published checksum.</exception>
    /// <exception cref="HttpRequestException">The download failed.</exception>
    public async Task DownloadAndStartAsync(UpdateInfo update, IProgress<double> progress, CancellationToken cancellation = default)
    {
        var directory = Path.Combine(Path.GetTempPath(), "Tobira-update");
        Directory.CreateDirectory(directory);
        var file = Path.Combine(directory, Path.GetFileName(update.InstallerUrl.LocalPath));

        var checksum = await http.GetStringAsync(update.ChecksumUrl, cancellation);
        using (var response = await http.GetAsync(update.InstallerUrl, HttpCompletionOption.ResponseHeadersRead, cancellation))
        {
            response.EnsureSuccessStatusCode();
            var total = response.Content.Headers.ContentLength ?? update.Size;
            await using var source = await response.Content.ReadAsStreamAsync(cancellation);
            await using var target = File.Create(file);
            var buffer = new byte[81920];
            long done = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellation)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellation);
                done += read;
                if (total > 0)
                {
                    progress.Report(Math.Min(1, (double)done / total));
                }
            }
        }

        if (!await Checksum.MatchesAsync(file, checksum, cancellation))
        {
            File.Delete(file);
            throw new InvalidDataException("The installer does not match its published checksum.");
        }

        // /SILENT shows a small progress window instead of the full wizard; the installer reopens Tobira when it is done.
        Process.Start(new ProcessStartInfo(file, "/SILENT /SUPPRESSMSGBOXES /NORESTART /UPDATE") { UseShellExecute = true });
    }
}
