# Changelog — Mister Download Manager (multiplatform)

## 0.4.0

### Added
- Native apps (scaffold, v0.4.0): Windows C# WPF (.NET 8) with a real Chromium browser tab (CefSharp.Wpf.NETCore 156.0.300) + 6-tab Fluent-style shell; Linux C# GtkSharp (GTK 3) shell with the same 6 tabs + Adwaita header bar; Android Kotlin shell with a Chromium WebView browser tab (address bar, back/forward, progress) + bottom navigation. Shared C# core library `Mdm.Core` with the multi-connection download engine (Range probe, 8–60 connections, 1 MB segments, retry-once per empty segment) used by Windows and Linux.
- Browser bridge (slice 1, v0.4.0): the 13 shared browser scripts (lift, timer bypass, Terabox stream/cleanup, generic stream, adblock, forensic recorder, gallery unlock, media detector, offline-page collector, storage snapshot) extracted verbatim from the Flutter code into `native/shared-js/` (single source of truth — Windows/Linux copy them, Android embeds them as assets); JS→native bridge on all three platforms with the same 3 channels (`MdmLog` / `MdmMedia` / `MdmShare`) — CefSharp `JavascriptObjectRepository` on Windows, CefGlue V8 extension + process messages on Linux, `addJavascriptInterface` on Android; scripts injected on every page load with the lift/timer/gallery settings. `Mdm.Core/MdmDebug` logs to stdout AND `~/.config/MisterDownloadManager/mdm-debug.log` when `MDM_DEBUG=1`.
- Downloads (slice 2, v0.4.0): `Mdm.Core` gained `DownloadManager` (queue max 3 concurrent, pause/resume/cancel, 500 ms speed window, `JobsChanged` throttled to 250 ms, queue persisted to `mdm_download_queue.json`, downloading→paused on restore), `HistoryStore` (`finallink_history.json`, max 200), `DownloadPaths` (files to `~/Downloads/MisterDownloadManager`, app data to `%APPDATA%` / `~/.config`); `DownloadEngine` now probes with a 1-byte Range GET (Dart parity) + reports per-chunk progress + falls back to a single no-Range download when the server ignores Range (probe 206, segments answered 200). Windows (WPF) + Linux (GTK) got real Downloads / History / File Saya pages wired to the manager (progress bars, speed, pause/resume/cancel, open file/folder, clear history) and the browser's "Unduh video" button now enqueues the last detected media and jumps to the Downloads tab. Android got a Kotlin port (`DownloadEngine` + `DownloadManager` + `HistoryStore`, same queue/history JSON filenames, download folder `getExternalFilesDir/FinalLink` — app-specific storage, no storage permission needed) with Downloads + History fragments (FileProvider for "Buka file"). Engine bugs fixed in this slice: resume used to destroy the already-downloaded prefix (`FileMode.Create` + copy of only `.part` files) — now it seeks to the existing length and appends; segments reported no progress (0% → 100% jump) — now per-chunk. Local end-to-end test vs a Range server on `[::1]`: 4/4 passed (fresh 5 MB download, resume from a 1 MB partial, Range-lying server fallback, history recorded). Sandbox note: .NET HttpClient to `127.0.0.1` is blocked in this sandbox (same as Java) — local tests use `[::1]`; the engine is unaffected on real machines. MEGA-encrypted jobs fail with an explicit message — decryption comes in slice 3 (Platform).
- Docs: README migration notice + this changelog entry in the same push.

### Changed
- The Flutter Windows/Linux builds keep shipping until the native apps are green in CI; then the release switches to the native artifacts.

### Fixed
- CefSharp API facts (verified against the 156.0.300 assemblies + CefSharp source): each UI binding ships its OWN `CefSettings` class — WPF uses `CefSharp.Wpf.CefSettings` (`using CefSharp.Wpf;`), not `CefSharp.CefSettings`. `Cef.IsInitialized` is `bool?` — test with `!= true`. CefSharp requires `PlatformTarget x64` (AnyCPU is rejected by its .targets). Building the WPF project on Linux needs `<EnableWindowsTargeting>true</EnableWindowsTargeting>`.
- CefGlue (Linux) fork bomb: `CefMainArgs` needs `argv[0]` = program name — .NET `Main(string[] args)` excludes it, so without prepending it the first subprocess argument (`--type=zygote`) was treated as the program name, the `--type` switch was lost, `ExecuteProcess` returned -1 in every subprocess, and each subprocess ran the full app (99 processes in 25 s, none finishing `Initialize`). Fixed by prepending `Environment.ProcessPath` + a `--type=` guard that exits subprocesses immediately. `CefRuntime.Load(path)` is unsupported on Linux — plain `Load()` only. `WinExe` on Linux discards all console output — the Linux project is `Exe`. `CreateBrowserSync` returns null when called off CEF's UI thread — browser creation now goes through `CefRuntime.PostTask(CefThreadId.UI, ...)` + async `CreateBrowser`. No zygote from a .NET host (forking a multithreaded managed process kills GPU/renderer children) — `--no-zygote`, plus `--disable-gpu` and `--disable-dev-shm-usage` for headless/small-`/dev/shm` machines. CefGlue 120 has no message router (`window.cefQuery` does not exist) — JS→C# goes through a V8 extension + `CefProcessMessage`.
- Linux browser verified end-to-end (xvfb): browser created (id=1), first paint 800×600, V8 context on the real page, `load end` status 200, `MdmMedia` messages received for both a `<video>` element and an `.mp4` link. .NET build 0 warnings / 0 errors; Android APK 5,949,791 B (sha256 `1f353069…`), all 13 JS files byte-identical inside its assets.

## 0.3.0

### Added
- Desktop WebView engines: Windows uses real WebView2 (Edge Chromium) and Linux uses CEF 149, so the Browser tab is a full browser on desktop — no more "open in external browser" fallback. One `MdmWebController` abstraction serves webview_flutter (Android), WebView2 (Windows), and CEF (Linux); the app starts the desktop engines before `runApp`. CEF cannot use a wildcard JavaScript channel origin, so Linux bridges JS→Dart through a tiny loopback HTTP server on 127.0.0.1 (POST + Private Network Access header); Windows posts through `window.chrome.webview.postMessage`.
- Liquid Glass + 92vh dialogs (v1.1.12): GitHub Overlay dialogs stretch to 92vh with a frosted-glass style (dark/light aware, blur 24px + saturate 1.6), and docked sheets are no longer lifted past 96% of viewport height.
- Generic stream detection (v1.0.93): any site's `.m3u8`/`.mp4`/`.mov`/`.m4v` links (og:video / twitter:player:stream metas + script scans) get an in-page video player injected, with ad-domain filtering and Terabox hosts skipped.
- Timer bypass, full port (v1.0.75): three modes — virtual clock (wraps Date/performance.now/timers ×50 while an episode is armed), resolver (shrinks intervals/timeouts to 20–25ms + unlocks hidden UI), or both — plus optional auto-click "Get Link" (one click per episode, 60s window). Mode + auto-click are set in Browser settings. Fully generic — no per-provider matchers exist in the iOS source.
- Music: shuffle + repeat (off → all → one) in the player and Music tab; MP3 artwork (ID3v2 APIC) shown in the player and song rows.
- YouTube: codec labels (H.264 / VP9 / AV1 / AAC / Opus / Vorbis) on every stream row, H.264-first ordering, and one row per resolution (duplicates removed, preferring H.264 then higher bitrate).
- WiFi file sharing (FileSharingView): a LAN file server over the Downloads folder with a QR code + URL, a fresh 8-hex pairing token per start, token required on every request (403 otherwise), file download + delete, path-traversal guard; stops when the app goes to background.
- Offline web source (v1.0.94): "Simpan halaman offline" downloads the page plus its resources (max 200 files / 100 MB total / 20 MB per file), rewrites links to local files, and saves an index.html + ZIP.
- Forensics recorder + power tools (v1.0.95–1.0.99, DRM v1.1.0): records fetch/XHR (with JWT sniffing + m3u8 `#EXT-X-KEY` peek), WebSocket frames, crypto.subtle operations (algorithm names only, never key material), and EME/DRM events; the forensics sheet adds live network recording, API endpoint grouping, JWT payload view, DRM section, storage snapshot + diff, secret scanning (masked hits), and HAR / cURL / JSON / HTML export. Power tools: download the playing video (direct file, or HLS → MP4 via ffmpeg when available), download all images as a ZIP (max 100 URLs / 100 MB), export the current session (URL + history + cookies) as JSON.
- Media playback actually works now: `media_kit_libs_video` added — without it, media_kit had no mpv backend on any platform and the player could not play anything (the v0.2.0 APK shipped without it; playback was never tested on a real device). Linux runtime needs system `libmpv2` (declared in the .deb Depends); CI installs `libmpv-dev` + `libepoxy-dev` for the Linux build.

### Changed
- Linux build dependencies: `clang cmake ninja-build pkg-config libpulse-dev libmpv-dev libepoxy-dev` added to the build-linux job (CEF + media_kit_video plugin requirements).
- Linux .deb now declares `Depends: libgtk-3-0, libsecret-1-0, libmpv2`.
- LIMITATIONS.md: new honest notes for the desktop engines (Linux has no JS return values, early page fetches can escape the recorder, no cookies exposed on desktop) and the timer bypass (no captcha, no per-provider matchers).

### Fixed
- Desktop WebView shim syntax: the minified `mk()` bridge had an unbalanced brace that made both shims invalid JavaScript; rewritten in readable form and covered by a Node harness (4/4).
- Linux build: first attempt failed at CMake because `media_kit_video_plugin` links `PkgConfig::mpv` — fixed by installing `libmpv-dev` + `libepoxy-dev`.
- Windows build: the STL1011 silence attempt used a misspelled macro (`__SILENCE_EXPERIMENTAL_COROUTINE_DEPRECATION_WARNINGS`); corrected to `_SILENCE_EXPERIMENTAL_COROUTINE_DEPRECATION_WARNINGS` so the define actually reaches the webview_windows plugin build.

## 0.2.0

### Added
- Download manager: queue (max 3 concurrent), pause/resume with Range, persistence across restarts, MEGA restarts from scratch (cipher depends on byte offset).
- MEGA folders: browse folder links, share-key decryption, per-file download.
- Terabox: browse subfolders, prefill from the browser's "Unduh di MDM" share button.
- Torrents: .torrent + magnet links (DHT metadata for magnets), peer download, pause/resume/stop.
- Debrid: Real-Debrid, AllDebrid, Premiumize, TorBox, Mega-Debrid (keys in secure storage).
- Archive extraction: ZIP, TAR, TAR.GZ into a same-named subfolder.
- YouTube view: search (Video | Music tabs), muxed + audio-only streams, video-only + audio auto-merge via ffmpeg.
- Media player (mpv): full-screen video/audio player, mini player bar, Music tab (Spotify-style), My Files (browse the download folder).
- AI tab: OpenAI-compatible chat (own key), saved sessions, one image/file attachment per question, voice input, token usage; browser AI panel (ask about the current page).
- Password manager: encrypted on-device, generate, browser autofill.
- QR scanner: camera + image file (zxing2), opens URLs in the browser.
- Web forensics (subset): page info, HTTP headers, cookies, scripts, localStorage, fingerprint probes.
- Page-source download (Unduh Source Web) from the browser menu.
- Userscript manager: per-script toggles, import .js files.
- Desktop shell (Windows/Linux): sectioned sidebar with an active-download badge, two-column Downloads.
- Browser power: lift script with docked-sheet guard (v1.1.11), MediaFire empty-bar skip, general hide guard (v1.1.10), Terabox video guard + share button (v1.1.12), Gallery Unlock userscript, floating DevTools + media buttons (v1.1.8), Via-style address pill with select-all (v1.1.10), collapse empty gaps (v1.1.14; v1.1.15: visible-text check, ad-iframe exception, trim trailing min-height so the footer rises), Terabox in-page video streaming without login (v1.1.16: API-first, `__INITIAL_STATE__` fallback, HLS via signed streaming URL).

### Changed
- Tab bar grows to six tabs: Browser, Unduh, Riwayat, Musik, AI, Tools.
- Riwayat tab gains a "File Saya" segment (the download-folder file manager).
- README redesigned as an English landing page + FEATURES / BUILDING / LIMITATIONS / PRIVACY docs.
- Release bodies now use the standard template (What's New / Improvements / Bug Fixes / Downloads / Compatibility / Installation Notes / Full Changelog), generated from this changelog.

### Fixed
- MEGA decryption: the 32-byte link key is merged — it must be unmerged (XOR first 16 bytes with second 16) before use; without this, downloads were garbage and file names always fell back to "mega-file".
- MEGA attributes: decrypt with raw CBC (no padding) instead of PKCS7, which always threw on NUL-padded attributes.
- Terabox `listFiles` now navigates subfolders (`root=0&dir=<fs_id>`).
- file_picker upgraded 8.3.7 → 13.4.1: the 8.x Android module was compiled against android-34 and failed the compileSdk 36 check (`:file_picker:checkReleaseAarMetadata`); 13.x has no Android module of its own (federated `android_file_picker`). share_plus upgraded 10.1.4 → 13.3.1 and flutter_secure_storage 9.2.4 → 11.2.0 for the same reason (file_picker 13.x needs win32 6.x; share_plus 10.x and secure-storage-windows 3.x pin win32 5.x). mime forced to ^2.0.0 via `dependency_overrides` because share_plus 13.x needs mime 2.x while dtorrent_task 0.4.1 (latest) still pins mime 1.x — dtorrent_task only uses `lookupMimeType`, unchanged in mime 2.0.0. file_picker 13.x also changes the Dart API (`FilePicker.pickFiles()` returns `List<PlatformFile>`, bytes via `readAsBytes()`); share_plus 13.x deprecates `Share` in favor of `SharePlus.instance.share(ShareParams(...))` — both migrated.
- pubspec structure: the v0.2.0 dependencies were accidentally written under `dependency_overrides:` instead of `dependencies:`, so the Android plugin registrant silently omitted WebView, SharedPreferences, foreground service, and the other plugins (the APK built and analyze passed, but the app would have failed at runtime with MissingPluginException). All 18 packages moved back to `dependencies:`; the registrant now lists all 19 Android plugins.
- Random password generator now guarantees at least one lowercase, one uppercase, one digit, and one symbol (previously pure random — a 16-char password could contain no digit at all, ~8% chance, and the "mixed chars" test failed intermittently in CI run #66).
- Linux CI: added system dependencies `libsecret-1-dev` (required by flutter_secure_storage 11) and `libasound2-dev` (required by volume_controller, ALSA) to the build-linux job.

## 0.1.1
- Per-platform themes: Android Material 3, Windows Fluent, Linux Adwaita. (iOS/macOS themes are dead code — those folders were removed; they are not built in this repo.)
- Workflow: old runs auto-cancel on a new push (concurrency, saves GitHub Actions quota).
- Releases are versioned (v0.1.1) + `latest` stays; each release shows the three apps + fix notes.

## 0.1.0
- First release: Flutter scaffold + core downloader (browser, YouTube, MEGA, Terabox, social via Cobalt, cloud, short-link resolver) + download history.
- Safari-style bottom chrome (collapses to a host pill on scroll).
