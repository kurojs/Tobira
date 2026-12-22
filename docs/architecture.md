# Architecture

Tobira is split in two projects so the logic can be tested without a UI.

```
Tobira.App  ──references──▶  Tobira.Core  ◀──references──  Tobira.Core.Tests
(WinUI 3)                    (net10.0)                      (xUnit)
```

## Tobira.Core

Plain .NET library with no Windows or UI dependencies. Everything that has rules worth testing lives here.

| Folder | Responsibility |
| --- | --- |
| `Catalog` | Apple Podcasts catalog client, response models, request rate limiting, cache, genres and regions |
| `Feeds` | RSS fetching and parsing, including Podcasting 2.0 tags, transcripts and chapters |
| `Library` | SQLite repository for shows, episodes, history and favorites; OPML import and export |
| `Playback` | Queue, playback policy, sleep timer and offline downloads |
| `Study` | Furigana conversion, A-B loop, shadowing planner, listening log and streak |
| `Transcripts` | Subtitle parsers (SRT, VTT, LRC, JSON), tracks, Gemini and Groq transcription, and translation with Google, DeepL, Gemini or Groq |
| `Updates` | Semantic versions, the GitHub release checker and installer checksum verification |

Files at the root hold app-wide state: `AppSettings` (key-value settings persisted as JSON), `SettingsTransfer`
(import and export), `PopupLayout` and `AppDataPaths` (every on-disk location).

## Tobira.App

The WinUI 3 front end, organised by role:

| Folder | Contents |
| --- | --- |
| `Pages` | Navigable pages: search, browse, library, show detail, now playing, activity, settings |
| `ViewModels` | Presentation models built with CommunityToolkit.Mvvm |
| `Views` | Reusable controls and windows: player bar, side panel, subtitle popup, visualizer |
| `Views/Video` | Video surface, controls, picture-in-picture and video subtitles |
| `Views/Lookup` | Yomitan word lookup popup and its settings window |
| `Views/Settings` | Building blocks for the settings screen and the subtitle style editor |
| `Services` | Platform services: playback engine and system media controls, tray icon, artwork color extraction, credential storage |
| `Strings` | `.resw` localization (en-US, es-ES, ja-JP) |
| `Converters` | XAML value converters |

`UiState` holds the small pieces of state that several windows share (settings access, cover color, favorite changes).

Services are registered in `App.xaml.cs` with `Microsoft.Extensions.DependencyInjection`.
The app is unpackaged and self-contained: it has no package identity, so nothing may rely on `ApplicationData.Current` or `Package.Current`.

## Packaging, updates and data

- **Version.** One number, in `Directory.Build.props`, changed with `scripts/bump-version.ps1`. The running app reads it from its assembly.
- **Installer.** `scripts/build-installer.ps1` publishes the app and wraps it with Inno Setup (`scripts/installer/Tobira.iss`). It installs per user into `%LOCALAPPDATA%\Programs\Tobira`, refuses to go back to an older version and registers one entry in Settings > Apps.
- **Updates.** `UpdateService` (app) asks `UpdateChecker` (core) for the latest GitHub release when the app starts. A release is only offered when its installer and `.sha256` file are attached and live under this repository. The service downloads the installer, checks the SHA-256 and starts it silently; the installer reopens the app.
- **Data.** Everything is in `%LOCALAPPDATA%\Tobira`, apart from the API keys in Windows Credential Manager. The uninstaller asks whether to delete both.
- **Releases.** `scripts/release.ps1` runs the checks, builds the installer, tags the commit and publishes the installer and checksum.

## Conventions

- Logic goes in `Tobira.Core` and gets a test. The app project holds only what needs a window or a Windows API.
- User-facing text is never hard-coded: add the key to all three `.resw` files and read it through `Localization`.
- Code, comments, commit messages and documentation are written in English.
