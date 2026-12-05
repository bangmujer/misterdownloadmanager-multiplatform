# Changelog — Mister Download Manager (multiplatform)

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
