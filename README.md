<p align="center">
  <img src="native/installer/linux/mjr-browser.png" width="128" alt="MJR Browser">
</p>

# MJR Browser — Multiplatform

[![MJR Browser multiplatform](https://github.com/bangmujer/mjr-browser-multiplatform/actions/workflows/build.yml/badge.svg)](https://github.com/bangmujer/mjr-browser-multiplatform/actions/workflows/build.yml)

Native apps — a port of [MJR Browser (iOS)](https://github.com/bangmujer/mjr-browser-ios-macos) (Swift) to three native platforms: **Android** (Kotlin + system WebView), **Windows** (C# WPF + Chromium via CefSharp), **Linux** (C# GtkSharp + CEF, sharing the same C# core library as Windows). Browser + downloader + download history. iOS and macOS are not built in this repo; they have their own Swift app in [MJR Browser (iOS)](https://github.com/bangmujer/mjr-browser-ios-macos).

> **v0.4.0 — gone native:** the Flutter port was retired in v0.4.0 and removed from this repo (slice 6). The native apps are the release now: Windows = C# WPF (.NET 8) + CefSharp, Linux = C# GtkSharp (GTK 3) + CEF via CefGlue, Android = Kotlin + system WebView.

## Overview

Paste any link and download it: YouTube, MEGA, Terabox, Facebook / Instagram / Threads / X / TikTok (via Cobalt), Dropbox, Google Drive, MediaFire, PixelDrain, GoFile, short links, torrents, debrid services, and direct files. Downloads run in a queue with pause/resume, up to 3 at once, split into 8–60 parallel connections.

## Key Features

- **Browser** — full WebView everywhere, native per platform (v0.4.0): Android (system WebView), Windows (Chromium via CefSharp), Linux (CEF 120 via CefGlue, off-screen rendering). Same 22 shared JS files on all three (JS→native bridge `MdmLog` / `MdmMedia` / `MdmShare` / `MdmDevTools`): Safari-style collapsing bottom chrome, host pill, floating DevTools + media buttons, userscripts (Gallery Unlock, AdBlock, timer bypass with 3 modes, Terabox cleanup + "Unduh di MJR Browser" share button), lift script that keeps bottom bars and dialogs reachable, AI panel to ask about the current page. Native v0.5.0 (paritas iOS v1.1.20): real browser tab system — one browser per tab (Windows: one `ChromiumWebBrowser` + one `BrowserBridge` per tab; Linux: one `CefBrowserView` per tab; Android: one WebView + `saveState`/`restoreState` per tab), tab strip + "+" + "↩ reopen" button, Ctrl+T / Ctrl+W / Ctrl+Shift+T on desktop, tab switcher dialog on Android; last 10 closed tabs with a real URL can be reopened (start-page tabs are never recorded; closing the last tab resets it to a fresh start page). Android tabs are in-memory only (not persisted across process death). Native v0.6.0: tab groups (named + colored) + incognito tabs, reader mode, translate page, find in page (Ctrl+F), per-site settings (User-Agent, images, JavaScript). Native v0.7.0: native start page (favorites, 6 search engines, voice search, reading/recent/frequent/recommended), reading list, per-site zoom 50–200%, print, in-place page translation (20 languages), Chrome extensions + Widevine on desktop, real Chromium DevTools on F12.
- **Downloads** — queue with pause/resume and persistence, multi-connection downloads, MEGA files + folders (AES-128-CTR, fixed key unmerge), Terabox browsing, torrents (.torrent + magnet, DHT metadata), 5 debrid services, YouTube search (Video | Music) with muxed (≤720p) + audio-only streams. Native v0.4.0 (slice 2): Downloads / History / File Saya tabs wired on Windows (WPF), Linux (GTK) and Android (Kotlin) — same queue (`mdm_download_queue.json`) and history (`finallink_history.json`) formats carried over from the retired Flutter app (v0.3.0); the browser's "Unduh video" button enqueues the last detected media. Native v0.4.0 (slice 3): Tempel Link on the Downloads page of all three platforms — paste any link, pick a candidate, download it (YouTube, MEGA incl. folders with real AES-128-CTR decrypt, Terabox, torrent, debrid, cloud, Cobalt social, short links, direct files); settings for the Terabox ndus cookie, Cobalt instance, and debrid keys. Native v0.5.0 (paritas iOS v1.1.20): professional Downloads table — filter (All/Active/Queued/Paused/Completed/Failed), search (title/URL/platform), sort (Newest/Oldest/Name/Largest), detail pane (desktop) or detail dialog (Android, tap a row), right-click / long-press menu (Pause, Resume, Retry, Open File, Show in Folder, Delete), Pause All + Resume All. Native v0.6.0: video+audio merge (YouTube video-only >720p + audio → one .mp4; desktop via ffmpeg, Android via MediaMuxer), ZIP/TAR extraction, download categories + table filter, MD5/SHA-1/SHA-256 checksum verification, download scheduler, clipboard link watcher, temp cleaner.
- **Media & Music** — video/audio player (mpv), Spotify-style Music tab, mini player bar, My Files (browse the download folder, play, share, delete). **Not ported yet (slice 4, parked):** the native apps have no media player — the Music tab is a placeholder and My Files opens media with the system app.
- **AI** — OpenAI-compatible chat (bring your own key), saved sessions, one image/file attachment per question (photos downscaled to JPEG ≤1600px, EXIF stripped), voice input, token usage shown. Native v0.4.0 (slice 5): real AI tab on Windows (WPF), Linux (GTK) and Android (Kotlin) — sessions + settings (base URL, key, model picker) + token line; replies are plain text (no markdown renderer on native); image attachments are resized ≤1600px JPEG q85 on Android, sent as-is on desktop; voice input not ported. Native v0.6.0: voice input (desktop: ffmpeg mic + Whisper; Android: system SpeechRecognizer), Markdown replies, agent mode (5 rounds, each tool call asks first), video + ZIP attachments (key frames + transcript / extracted text). Native v0.7.0: agent mode now has 26 tools (names aligned with iOS).
- **Tools** — password manager (encrypted on-device, browser autofill), QR scanner (camera or image file), web forensics (headers, cookies, scripts, localStorage, fingerprint probes), page-source download, userscript manager (import .js). Native v0.4.0 (slice 5): real Tools tab on all three platforms — connections 8/16/32/48/60, Terabox ndus + Cobalt settings, 6 platform notes, clear history, and the five tools as windows/dialogs/fragments (Passwords with generator + autofill, QR with camera on Android / PNG-only decode on desktop, Forensics with live network recording + HAR/cURL/JSON/HTML export, WiFi file sharing with QR + token, Userscripts with 11 builtin toggles + custom .js import). Native v0.5.0 (paritas iOS v1.1.20): Tools is now a category workspace — category sidebar (All/Downloads/Developer/Privacy/Network) + search + card grid (Video Grabber, Terabox, YouTube, MEGA, Debrid with "N/5 Key" pill, Diagnostic Log, QR Scan, AdBlock & Extensions, Passwords, File Sharing); cards only link to destinations that exist (Music and Add Torrent have no destination here and are not shown). Debrid keys finally have a settings UI on all three platforms (5 services). File Saya is now a full file manager on all three platforms (subfolders, search, sort by date/name/size, open, share, delete, WiFi share button). Native v0.7.0: API Tester, DevTools (custom MJR Browser DevTools + real Chromium DevTools on F12), Intercept & breakpoint, Remote Control LAN, Proxy & DNS, Backup & Restore (passphrase-encrypted .tgz), Chrome Extensions + Widevine cards.
- **Desktop (Windows/Linux)** — sidebar navigation (6 tabs), Downloads / History / AI / Tools pages; the browser is the default tab.

See [FEATURES.md](FEATURES.md) for the full list.

## Platform Compatibility

| Platform | Logo | Status v0.8.0 |
| --- | --- | --- |
| Android | <img src="android-native/app/src/main/res/mipmap-xxxhdpi/ic_launcher.png" width="32"> | APK (arm64-v8a, armeabi-v7a, x86, x86_64; debug build) |
| Windows | <img src="native/installer/linux/mjr-browser.png" width="32"> | Setup .exe — Inno Setup |
| Linux | <img src="native/installer/linux/mjr-browser.png" width="32"> | .deb amd64 |

- **Android** 7.0 (API 24) or later. The APK is signed with the debug key — allow "Install unknown apps".
- **Windows** 10 or later, 64-bit (x64). The installer is unsigned — SmartScreen may warn.
- **Linux** 64-bit (x64), Debian/Ubuntu (.deb), needs GTK 3 + CEF system libraries (pulled in automatically by the .deb).

## Installation

Every green push to `main` publishes the same three files in the [`latest` release](https://github.com/bangmujer/mjr-browser-multiplatform/releases/tag/latest) and in the versioned release (e.g. `v0.8.0`):

```text
https://github.com/bangmujer/mjr-browser-multiplatform/releases/download/latest/MJRBrowser.apk
https://github.com/bangmujer/mjr-browser-multiplatform/releases/download/latest/MJRBrowser-Windows-Setup.exe
https://github.com/bangmujer/mjr-browser-multiplatform/releases/download/latest/MJRBrowser-linux.deb
```

- **Android:** download the APK, allow install from unknown sources, install.
- **Windows:** run the installer and follow the wizard.
- **Linux:** `sudo dpkg -i MJRBrowser-linux.deb` (Debian/Ubuntu).

## Rilis per versi

Setiap versi diterbitkan dalam dua bentuk: **rilis berversi** (mis. `v0.8.0`) yang isinya tetap, dan **rilis `latest`** yang selalu berisi versi terbaru. Tiga aplikasi diterbitkan di setiap rilis: APK Android, Setup Windows, dan paket `.deb` Linux. Unduh dari halaman [Releases](https://github.com/bangmujer/mjr-browser-multiplatform/releases) repo ini.

| Versi | Tanggal rilis | Android (APK) | Windows (Setup) | Linux (.deb) |
|---|---|---|---|---|
| v0.7.0 | 7 Des 2026 | `MisterDownloadManager.apk` (28,8 MB) | `MisterDownloadManager-Windows-Setup.exe` (181,3 MB) | `MisterDownloadManager-linux.deb` (138,0 MB) |
| v0.6.0 | 6 Des 2026 | `MisterDownloadManager.apk` (28,7 MB) | `MisterDownloadManager-Windows-Setup.exe` (181,2 MB) | `MisterDownloadManager-linux.deb` (137,9 MB) |
| v0.5.0 | 6 Des 2026 | `MisterDownloadManager.apk` (28,6 MB) | `MisterDownloadManager-Windows-Setup.exe` (181,2 MB) | `MisterDownloadManager-linux.deb` (137,9 MB) |
| v0.4.0 | 6 Des 2026 | `MisterDownloadManager.apk` (28,6 MB) | `MisterDownloadManager-Windows-Setup.exe` (181,2 MB) | `MisterDownloadManager-linux.deb` (137,9 MB) |
| v0.3.0 | 6 Des 2026 | `MisterDownloadManager.apk` (124,4 MB) | `MisterDownloadManager-Windows-Setup.exe` (139,8 MB) | `MisterDownloadManager-linux.deb` (255,4 MB) |
| v0.2.0 | 5 Des 2026 | `MisterDownloadManager.apk` (83,1 MB) | `MisterDownloadManager-Windows-Setup.exe` (12,2 MB) | `MisterDownloadManager-linux.deb` (9,9 MB) |
| v0.1.1 | 5 Des 2026 | `MisterDownloadManager.apk` (55,4 MB) | `MisterDownloadManager-Windows-Setup.exe` (10,7 MB) | `MisterDownloadManager-linux.deb` (8,3 MB) |

Catatan versi:

- **v0.1.1–v0.3.0** dibangun dengan Flutter (satu basis kode untuk ketiga platform).
- **v0.4.0 ke atas** dibangun native per platform: Windows (C# WPF + Chromium), Linux (C# GTK + Chromium), Android (Kotlin + WebView). Sejak v0.4.0 ukuran APK mengecil drastis karena tidak lagi membawa runtime Flutter.
- **v0.7.0** adalah versi terakhir dengan nama Mister Download Manager.

### Mulai v0.8.0 — nama baru: MJR Browser

Mulai v0.8.0 aplikasi berganti nama menjadi **MJR Browser** (nama app dan bundle id ikut berubah). Nama file di rilis juga berubah:

| Platform | Nama lama (s.d. v0.7.0) | Nama baru (mulai v0.8.0) |
|---|---|---|
| Android | `MisterDownloadManager.apk` | `MJRBrowser.apk` |
| Windows | `MisterDownloadManager-Windows-Setup.exe` | `MJRBrowser-Windows-Setup.exe` |
| Linux | `MisterDownloadManager-linux.deb` | `MJRBrowser-linux.deb` |

Rilis lama (v0.7.0 ke bawah) **tetap memakai nama file lama** dan tidak diubah. Rilis `latest` mengikuti nama baru mulai v0.8.0.

## Build from Source

See [BUILDING.md](BUILDING.md). In short:

```sh
dotnet build native/Mdm.sln -c Release
dotnet publish native/src/Mdm.Windows/Mdm.Windows.csproj -c Release -r win-x64 --self-contained true -o publish-windows-native   # Windows
dotnet publish native/src/Mdm.Linux/Mdm.Linux.csproj -c Release -r linux-x64 --self-contained true -o publish-linux-native     # Linux
cd android-native && bash gradlew assembleDebug   # Android
```

CI builds all three native apps on every push to `main` (.NET 8 + JDK 17, no Flutter) and publishes `v<version>` + `latest` releases.

## Limitations

Honest limits, not missing features: AdBlock in the WebView hides elements only (no network-level blocking); the forensics recorder injects at page load end, so network activity in the first moments of a page can escape recording (see LIMITATIONS.md); Chrome extensions work on desktop since v0.7.0 (Web Store + Load Unpacked) but Android still cannot run them — use userscripts (.js); YouTube offers muxed (≤720p) + audio-only streams, plus video-only >720p merged with audio (desktop needs ffmpeg installed; Android merges with MediaMuxer); some YouTube requests may ask for bot verification (PoToken). Full list: [LIMITATIONS.md](LIMITATIONS.md).

## Privacy & Security

History lives in a local JSON file, settings in SharedPreferences, passwords and API keys in encrypted secure storage. No analytics. Network traffic only goes to the services you download from (plus your own AI provider, if you configure one). Details: [PRIVACY.md](PRIVACY.md).

## Documentation

- [CHANGELOG.md](CHANGELOG.md) — what's new in each version
- [FEATURES.md](FEATURES.md) — full feature list
- [BUILDING.md](BUILDING.md) — build instructions
- [LIMITATIONS.md](LIMITATIONS.md) — known limits
- [PRIVACY.md](PRIVACY.md) — privacy and security

## License & Credits

GPL-3.0 — see [LICENSE](LICENSE). Port of [MJR Browser (iOS)](https://github.com/bangmujer/mjr-browser-ios-macos) by Bang Mujer. YouTube via [YoutubeExplode](https://github.com/Tyrrrz/YoutubeExplode) (.NET) + Innertube HTTP (Kotlin), torrents via [MonoTorrent](https://github.com/mono/MonoTorrent) (C#) + a hand-written BitTorrent client (Kotlin), social downloads via [Cobalt](https://cobalt.tools/).
