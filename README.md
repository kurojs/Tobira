<div align="center">

<img src="assets/icon/tobira.svg" alt="Tobira Podcasts icon" width="112">

# Tobira Podcasts

**A podcast player built for learning Japanese that works great in any language.**

![Platform](https://img.shields.io/badge/platform-Windows%2011-0078D4)
![UI](https://img.shields.io/badge/UI-WinUI%203-005FB8)
![License](https://img.shields.io/badge/license-MIT-green)

[Download](https://github.com/kurojs/Tobira/releases) · [Features](#features) · [Customization](#customization) · [AI providers](#ai-providers) · [Privacy](#privacy) · [Development](#development) · [Architecture](docs/architecture.md)

</div>

---

## Screenshots

<table>
  <tr>
    <td width="50%" valign="top">
      <a href="https://i.imgur.com/qyeYVi1.png"><img src="https://i.imgur.com/qyeYVi1.png" alt="Library"></a>
      <p align="center"><b>Library</b><br><sub>Shows, new episodes, downloads and history, with the live transcript in the side panel.</sub></p>
    </td>
    <td width="50%" valign="top">
      <a href="https://i.imgur.com/tW7zNlR.png"><img src="https://i.imgur.com/tW7zNlR.png" alt="Player"></a>
      <p align="center"><b>Player</b><br><sub>Synced transcript with furigana and translation. Look up any word without leaving the episode.</sub></p>
    </td>
  </tr>
  <tr>
    <td width="50%" valign="top">
      <a href="https://i.imgur.com/aSUfOPl.png"><img src="https://i.imgur.com/aSUfOPl.png" alt="Floating player"></a>
      <p align="center"><b>Floating player</b><br><sub>Keep the transcript and word lookups on your desktop while you do something else.</sub></p>
    </td>
    <td width="50%" valign="top">
      <a href="https://i.imgur.com/2GnPUim.png"><img src="https://i.imgur.com/2GnPUim.png" alt="Video podcasts"></a>
      <p align="center"><b>Video podcasts</b><br><sub>Watch with Japanese captions and look up words right on top of the video.</sub></p>
    </td>
  </tr>
</table>

<p align="center"><sub>Click any image to view it full size.</sub></p>

## Overview

Tobira turns podcasts into a language-learning environment. Listen, follow the transcript and look up words in one native Windows app, without switching tools or losing your place.

It is designed around Japanese, with furigana and integrated dictionary lookups, and remains a full-featured podcast player for content in any language.

## Features

### Listen

| Area | What you get |
| --- | --- |
| Discovery | Search, category shelves, new releases and regional charts from the Apple Podcasts catalog |
| Library | Subscriptions, saved episodes, history, manual or automatic offline downloads |
| Player | Queue, speed control, skip buttons, sleep timer, chapters, Windows media controls |
| Video | Video podcasts with picture-in-picture and configurable captions |
| Desktop | System tray, floating mini player, audio visualizer |
| Personalization | Light, dark or system theme, accent color and fonts |
| Portability | OPML and settings import and export |

### Read along

- Synced transcripts from SRT, VTT and LRC files, or the Podcasting 2.0 transcript tag
- Transcript generation with Gemini or Groq Whisper *(optional, bring your own key)*
- Subtitle translation with Google, DeepL, Gemini or Groq *(optional)*
- Floating subtitle popup with a configurable look

### Study Japanese

These tools appear only for Japanese content.

- Furigana over kanji
- Word lookups with [Yomitan](https://github.com/yomidevs/yomitan), right on the transcript and on video captions
- A-B loop and shadowing practice
- Listening time, streaks and an activity grid

#### Set up word lookups

1. In Tobira's settings, choose **Install Yomitan**. The app downloads the official extension for you.
2. Open the Yomitan settings from Tobira and import the dictionaries you want, such as [Jitendex](https://jitendex.org).

## Customization

Tobira adapts to the way you listen and study.

- **Appearance:** themes, accent colors, window materials, fonts and interface scale.
- **Subtitles:** typography, colors, furigana and placement, with separate styles for each view.
- **Floating player and video:** layout, controls, visualizer and captions.
- **Playback and library:** speed, skip intervals, downloads and background behavior.

## AI providers

Transcripts and translation are optional and **off by default**. Turn them on in Settings and pick a provider.

| Task | Providers | API key |
| --- | --- | --- |
| Transcription | Gemini, Groq (Whisper) | Your own |
| Translation | Google (default) | Not needed |
| Translation | DeepL, Gemini, Groq | Your own |

Tobira can also create transcripts automatically and, with a Gemini key, remove ads from them.

## Installation

1. Download the latest installer from the [releases page](https://github.com/kurojs/Tobira/releases).
2. Run it and follow the wizard. No administrator rights are needed.
3. Open **Tobira** from the Start menu.

Requires Windows 11 (x64). Everything else is included.

> [!NOTE]
> Windows SmartScreen may warn you the first time. Choose **More info → Run anyway**.

Tobira lets you know when a new version is available.

## Privacy

Your library, downloads and settings are stored locally on your PC, and API keys are kept in Windows Credential Manager. Tobira collects no telemetry.

If you use transcription or translation, audio or text is sent to the provider you choose. With a Gemini key saved, generated transcripts are also sent to Gemini to filter ads.

## Development

With Windows 11 and a current [.NET SDK](https://dotnet.microsoft.com/download):

```powershell
git clone https://github.com/kurojs/Tobira.git
cd Tobira
dotnet run --project src/Tobira.App -p:Platform=x64
```

See [docs/architecture.md](docs/architecture.md) for the project structure.

## Credits

- Podcast data comes from Apple's public catalog and each show's RSS feed. Tobira is not affiliated with Apple.
- Word lookups use [Yomitan](https://github.com/yomidevs/yomitan).

## License

Released under the [MIT License](LICENSE).
