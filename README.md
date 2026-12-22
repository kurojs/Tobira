<img src="assets/icon/tobira.svg" alt="" width="96">

# Tobira Podcasts

A native podcast player for Windows 11, built for language learners. It browses the Apple Podcasts catalog, plays any RSS feed, and adds optional Japanese study tools on top: synced transcripts, furigana and Yomitan word lookups.

Local-first: your library, downloads and settings stay on your PC. No ads, no telemetry, no account.

## Features

**Podcasts**
- Search, home shelves by category, new releases and regional charts from the Apple Podcasts catalog
- Library with subscriptions, saved episodes, history and offline downloads (manual or automatic)
- OPML import and export, settings import and export
- Player with queue, speed control, skip buttons, sleep timer, chapters and Windows media controls
- Video podcasts, with picture-in-picture and configurable captions
- System tray and floating mini player
- Light, dark or system theme, accent color and fonts

**Transcripts and subtitles**
- Synced transcripts from SRT, VTT and LRC files or the Podcasting 2.0 transcript tag
- Optional transcript generation with Gemini or Groq Whisper (bring your own key)
- Optional subtitle translation with Google, DeepL, Gemini or Groq
- Floating subtitle popup with a configurable look, and an audio visualizer

**Japanese study** (only shown for Japanese content)
- Furigana over kanji
- Word lookups with [Yomitan](https://github.com/yomidevs/yomitan)
- A-B loop, shadowing practice, listening time and streak

The interface is available in English, Spanish and Japanese.

## Requirements

- Windows 11
- [.NET SDK 10](https://dotnet.microsoft.com/download): `winget install Microsoft.DotNet.SDK.10`

## Build and run

```powershell
# Build
dotnet build Tobira.slnx -p:Platform=x64

# Run
dotnet run --project src/Tobira.App -p:Platform=x64

# Test
dotnet test tests/Tobira.Core.Tests -p:Platform=x64

# Build and test in one step
powershell scripts/check.ps1
```

## Install

Download `Tobira-Setup-<version>.exe` from the [releases page](https://github.com/kurojs/Tobira/releases) and run it. The wizard installs the app, replaces an older version in place (your library and settings are kept) and adds Tobira to the Start menu and Settings > Apps, with an optional desktop shortcut. No administrator rights are needed.

The installer is not signed with a certificate from a trusted authority, so SmartScreen may warn about it the first time.

**Updates.** Tobira checks GitHub for a newer release when it starts (at most every 12 hours; Settings > About turns it off). When one is found, a dialog offers *Update*: the app downloads the installer, checks it against the published SHA-256 and runs it. Only installers published under this repository, with a matching `.sha256` file, are accepted.

**Uninstall** from Settings > Apps. You are asked whether to delete your data (library, subscriptions, history, settings and downloads in the default folder). Keeping it is the default; a reinstall picks it up again. For scripts: `unins000.exe /VERYSILENT /DELETEDATA=yes`.

## Build a package and publish a release

The installer is built with [Inno Setup 6](https://jrsoftware.org/isinfo.php): `winget install JRSoftware.InnoSetup --scope user`.

```powershell
powershell scripts/bump-version.ps1 0.2.0       # sets the version in Directory.Build.props; commit it
powershell scripts/build-installer.ps1          # artifacts\Tobira-Setup-0.2.0.exe and its .sha256
powershell scripts/release.ps1 -Notes "..."     # tests, installer, tag v0.2.0 and a GitHub release
```

## Repository layout

```
src/Tobira.App/            WinUI 3 app: pages, views, view models, platform services
src/Tobira.Core/           UI-independent logic: catalog, feeds, library, playback, study, transcripts
tests/Tobira.Core.Tests/   xUnit tests for Tobira.Core
assets/icon/               Source SVG for the app icon
scripts/                   Version bump, installer, release and icon generation
docs/                      Architecture notes
```

See [docs/architecture.md](docs/architecture.md) for how the pieces fit together.

## Data and privacy

Everything lives in `%LOCALAPPDATA%\Tobira`: the SQLite library, settings, downloaded audio, the catalog cache and subtitles. The app itself lives in `%LOCALAPPDATA%\Programs\Tobira`, so the data survives updates, and uninstalling keeps it unless you ask otherwise.
The only network calls are the ones you trigger and the update check: Apple's public catalog, each podcast's own feed and audio, GitHub's releases API (nothing but the request itself is sent), and the optional transcription and translation features. Those send the episode's audio or its subtitle text to the service you choose; translation uses Google's keyless web endpoint unless you pick another one.
API keys are kept in Windows Credential Manager.

## Credits

- Podcast data comes from Apple's public catalog and each show's RSS feed. Tobira is not affiliated with Apple.
- Furigana readings use Kawazu with the IPADIC dictionary.
- Word lookups use [Yomitan](https://github.com/yomidevs/yomitan).

## License

[MIT](LICENSE)
