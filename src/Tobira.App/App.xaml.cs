using System.Runtime.InteropServices;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.UI.Xaml;
using Tobira.Core;
using Tobira.Core.Catalog;
using Tobira.Core.Feeds;
using Tobira.Core.Library;
using Tobira.Core.Playback;
using Tobira.Core.Study;
using Tobira.Services;
using Tobira.ViewModels;

namespace Tobira;

public partial class App : Application
{
    private Window? _window;

    private static string SettingsPath => Path.Combine(AppDataPaths.Root, "settings.json");

    /// <summary>Identifies the app to Windows (media overlay, taskbar). The installer's shortcut carries the same id.</summary>
    private const string AppUserModelId = "kurojs.Tobira";

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    public App()
    {
        _ = SetCurrentProcessExplicitAppUserModelID(AppUserModelId);

        // Must run before any resource is loaded. An empty override follows the system language.
        var language = new LanguageSettings(SettingsPath);
        var tag = language.Load() switch
        {
            "ja" => "ja-JP",
            "es" => "es-ES",
            "en" => "en-US",
            _ => null,
        };
        if (tag is not null)
        {
            // Unpackaged apps reject an empty override; leaving it unset follows the system.
            Microsoft.Windows.Globalization.ApplicationLanguages.PrimaryLanguageOverride = tag;
        }

        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            try
            {
                File.AppendAllText(Path.Combine(AppDataPaths.Root, "crash.log"), $"{DateTime.Now:s} {e.Exception}\n\n");
            }
            catch (IOException)
            {
            }
        };
        Services = ConfigureServices();
    }

    /// <summary>Service locator used by pages; keeps the app single-project while staying DI-friendly.</summary>
    public static IServiceProvider Services { get; private set; } = null!;

    /// <summary>The main window, needed by file pickers (window handle) and navigation.</summary>
    public static Window? MainWindow { get; private set; }

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        var settings = Services.GetRequiredService<AppSettings>();
        Appearance.Freeze(settings);
        Appearance.ApplyAccent(settings);
        Appearance.ApplyFont(settings);
        _window = new MainWindow();
        MainWindow = _window;
        _window.Activate();
    }

    /// <summary>Restarts the app after saving the playback position; a restart skips the window's Closed handler.</summary>
    public static async Task RestartAsync()
    {
        try
        {
            await Services.GetRequiredService<PlaybackService>().FlushAsync();
        }
        finally
        {
            Microsoft.Windows.AppLifecycle.AppInstance.Restart(string.Empty);
        }
    }

    private static ServiceProvider ConfigureServices()
    {
        var region = new RegionSettings(SettingsPath);
        var options = new CatalogOptions { Country = RegionSettings.ToStorefront(region.Load()) };
        var services = new ServiceCollection();

        services.AddSingleton(options);
        services.AddSingleton(region);
        services.AddSingleton(new SidePanelSettings(SettingsPath));
        services.AddSingleton(new LanguageSettings(SettingsPath));
        services.AddSingleton<ICatalogCache>(_ => new FileCatalogCache(AppDataPaths.EnsureDirectory(AppDataPaths.CacheDirectory)));
        services.AddSingleton(_ => new RequestRateLimiter(options.MaxRequestsPerWindow, options.RateLimitWindow));
        services.AddSingleton(_ => new HttpClient { Timeout = TimeSpan.FromSeconds(30) });
        services.AddSingleton<ICatalogClient, ItunesCatalogClient>();

        services.AddSingleton<ILibraryRepository>(_ => new SqliteLibraryRepository(AppDataPaths.DatabasePath));
        services.AddSingleton<IFeedFetcher>(sp => new HttpFeedFetcher(
            sp.GetRequiredService<HttpClient>(),
            new RequestRateLimiter(20, TimeSpan.FromMinutes(1)),
            options));

        var settings = new AppSettings(SettingsPath);
        services.AddSingleton(settings);
        services.AddSingleton<UpdateService>();
        services.AddSingleton(sp => new AudioDownloadStore(sp.GetRequiredService<HttpClient>())
        {
            Root = settings.DownloadFolder is { Length: > 0 } folder ? folder : AppDataPaths.AudioDirectory,
        });
        services.AddSingleton<FeedUpdater>();
        services.AddSingleton(sp => new DownloadManager(
            sp.GetRequiredService<AudioDownloadStore>(),
            (id, downloaded) => sp.GetRequiredService<ILibraryRepository>().SetDownloadedAsync(id, downloaded)));
        services.AddSingleton<LibraryFeeds>();
        services.AddSingleton(new ListeningLog(System.IO.Path.Combine(AppDataPaths.Root, "listening.json")));
        services.AddSingleton<PlaybackService>();
        services.AddSingleton<PlayerViewModel>();

        services.AddSingleton(sp => new EpisodeTextStore(sp.GetRequiredService<HttpClient>()));
        services.AddSingleton<SubtitleGenerator>();
        services.AddSingleton(sp =>
        {
            var settings = sp.GetRequiredService<AppSettings>();
            return new Tobira.Core.Transcripts.LineTranslator(
                sp.GetRequiredService<HttpClient>(),
                System.IO.Path.Combine(AppDataPaths.CacheDirectory, "translations"),
                () => new Tobira.Core.Transcripts.TranslationService(
                    settings.TranslationProvider, CloudKey.Get(settings.TranslationProvider)));
        });
        services.AddSingleton(sp => new ArtworkPalette(sp.GetRequiredService<HttpClient>()));

        services.AddTransient<DiscoverViewModel>();
        services.AddTransient<LibraryViewModel>();
        services.AddTransient<ShowDetailViewModel>();
        services.AddTransient<NowPlayingViewModel>();

        return services.BuildServiceProvider();
    }
}
