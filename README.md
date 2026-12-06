<p align="center">
  <img src="assets/logo.png" width="128" alt="Mister Download Manager">
</p>

# Mister Download Manager — Multiplatform

[![MDM multiplatform](https://github.com/bangmujer/misterdownloadmanager-multiplatform/actions/workflows/build.yml/badge.svg)](https://github.com/bangmujer/misterdownloadmanager-multiplatform/actions/workflows/build.yml)

A Flutter port of [MDM iOS](https://github.com/bangmujer/misterdownloadmanager-ios) (Swift) — one codebase, three platforms. Browser + downloader + download history. iOS and macOS are not built in this repo; they have their own Swift app in [MDM iOS](https://github.com/bangmujer/misterdownloadmanager-ios).

> **v0.4.0 — going native:** all three platforms are being rewritten as native apps in this same repo, and Flutter is retired once they reach parity: **Windows** = C# WPF (.NET 8) + Chromium via CefSharp, **Linux** = C# GtkSharp (GTK 3) + CEF sharing the same C# core library as Windows, **Android** = Kotlin + system WebView (Chromium). The Flutter code stays in the repo and its builds keep shipping until the native apps are green in CI.

## Overview

Paste any link and download it: YouTube, MEGA, Terabox, Facebook / Instagram / Threads / X / TikTok (via Cobalt), Dropbox, Google Drive, MediaFire, PixelDrain, GoFile, short links, torrents, debrid services, and direct files. Downloads run in a queue with pause/resume, up to 3 at once, split into 8–60 parallel connections.

## Key Features

- **Browser** — full WebView everywhere, native per platform (v0.4.0): Android (system WebView), Windows (Chromium via CefSharp), Linux (CEF 120 via CefGlue, off-screen rendering). Same 13 shared userscripts on all three (JS→native bridge `MdmLog` / `MdmMedia` / `MdmShare`): Safari-style collapsing bottom chrome, host pill, floating DevTools + media buttons, userscripts (Gallery Unlock, AdBlock, timer bypass with 3 modes, Terabox cleanup + "Unduh di MDM" share button), lift script that keeps bottom bars and dialogs reachable, AI panel to ask about the current page.
- **Downloads** — queue with pause/resume and persistence, multi-connection downloads, MEGA files + folders (AES-128-CTR, fixed key unmerge), Terabox browsing, torrents (.torrent + magnet, DHT metadata), 5 debrid services, archive extraction (ZIP/TAR/TAR.GZ), YouTube search (Video | Music) with auto-merge of video+audio via ffmpeg. Native v0.4.0 (slice 2): Downloads / History / File Saya tabs wired on Windows (WPF), Linux (GTK) and Android (Kotlin) — same queue (`mdm_download_queue.json`) and history (`finallink_history.json`) formats as the Flutter app; the browser's "Unduh video" button enqueues the last detected media.
- **Media & Music** — video/audio player (mpv), Spotify-style Music tab, mini player bar, My Files (browse the download folder, play, share, delete).
- **AI** — OpenAI-compatible chat (bring your own key), saved sessions, one image/file attachment per question (photos downscaled to JPEG ≤1600px, EXIF stripped), voice input, token usage shown.
- **Tools** — password manager (encrypted on-device, browser autofill), QR scanner (camera or image file), web forensics (headers, cookies, scripts, localStorage, fingerprint probes), page-source download, userscript manager (import .js).
- **Desktop (Windows/Linux)** — sectioned sidebar with an active-download badge, two-column Downloads (queue left, details right).

See [FEATURES.md](FEATURES.md) for the full list.

## Platform Compatibility

| Platform | Logo | Status v0.2.0 |
| --- | --- | --- |
| Android | <img src="android/app/src/main/res/mipmap-xxxhdpi/ic_launcher.png" width="32"> | APK (fat: arm64-v8a, armeabi-v7a, x86_64) |
| Windows | <img src="assets/logo-windows.png" width="32"> | Setup .exe — Inno Setup |
| Linux | <img src="linux/app_icon.png" width="32"> | .deb amd64 |

- **Android** 7.0 (API 24) or later. The APK is signed with the debug key — allow "Install unknown apps".
- **Windows** 10 or later, 64-bit (x64). The installer is unsigned — SmartScreen may warn.
- **Linux** 64-bit (x64), Debian/Ubuntu (.deb), needs GTK 3.

## Installation

Every green push to `main` publishes the same three files in the [`latest` release](https://github.com/bangmujer/misterdownloadmanager-multiplatform/releases/tag/latest) and in the versioned release (e.g. `v0.2.0`):

```text
https://github.com/bangmujer/misterdownloadmanager-multiplatform/releases/download/latest/MisterDownloadManager.apk
https://github.com/bangmujer/misterdownloadmanager-multiplatform/releases/download/latest/MisterDownloadManager-Windows-Setup.exe
https://github.com/bangmujer/misterdownloadmanager-multiplatform/releases/download/latest/MisterDownloadManager-linux.deb
```

- **Android:** download the APK, allow install from unknown sources, install.
- **Windows:** run the installer and follow the wizard.
- **Linux:** `sudo dpkg -i MisterDownloadManager-linux.deb` (Debian/Ubuntu).

## Build from Source

See [BUILDING.md](BUILDING.md). In short:

```sh
flutter pub get
flutter analyze --no-fatal-infos
flutter test
flutter build apk --release        # Android
flutter build windows --release    # Windows
flutter build linux --release      # Linux
```

CI builds all three on every push to `main` (Flutter 3.47.7) and publishes `v<version>` + `latest` releases.

## Limitations

Honest limits, not missing features: AdBlock in the WebView hides elements only (no network-level blocking); on Linux the WebView has no JS return values and early page fetches can escape the forensics recorder (see LIMITATIONS.md); Chrome-extension install on Windows waits for a custom WebView2 plugin; YouTube high-quality video needs ffmpeg to merge video+audio; some YouTube requests may ask for bot verification (PoToken). Full list: [LIMITATIONS.md](LIMITATIONS.md).

## Privacy & Security

History lives in a local JSON file, settings in SharedPreferences, passwords and API keys in encrypted secure storage. No analytics. Network traffic only goes to the services you download from (plus your own AI provider, if you configure one). Details: [PRIVACY.md](PRIVACY.md).

## Documentation

- [CHANGELOG.md](CHANGELOG.md) — what's new in each version
- [FEATURES.md](FEATURES.md) — full feature list
- [BUILDING.md](BUILDING.md) — build instructions
- [LIMITATIONS.md](LIMITATIONS.md) — known limits
- [PRIVACY.md](PRIVACY.md) — privacy and security

## License & Credits

GPL-3.0 — see [LICENSE](LICENSE). Port of [MDM iOS](https://github.com/bangmujer/misterdownloadmanager-ios) by Bang Mujer. YouTube via [youtube_explode_dart](https://pub.dev/packages/youtube_explode_dart), torrents via [dtorrent_task](https://pub.dev/packages/dtorrent_task), media via [media_kit](https://pub.dev/packages/media_kit), social downloads via [Cobalt](https://cobalt.tools/).
