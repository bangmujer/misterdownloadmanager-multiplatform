# Features — Mister Download Manager (multiplatform) v0.6.0 (native)

Every feature below is implemented in the code. Anything not listed here is not in the app. Features marked **not ported yet** exist in the retired Flutter app (v0.3.0) but not in the native apps.

## Browser

- WebView on Android (system WebView), Windows (Chromium via CefSharp 156), Linux (CEF 120 via CefGlue, off-screen rendering) — same 13 shared userscripts and the same 3 JS channels (`MdmLog` / `MdmMedia` / `MdmShare`) on all three: Windows binds them with CefSharp's JavaScript object repository, Linux with a V8 extension + process message (CefGlue has no message router), Android with `addJavascriptInterface`. No loopback bridge anywhere.
- Browser tabs (v0.5.0, paritas iOS v1.1.20): one browser per tab (Windows: one `ChromiumWebBrowser` + one `BrowserBridge` per tab; Linux: one `CefBrowserView` per tab; Android: one WebView + `saveState`/`restoreState` per tab). Tab strip + "+" + "↩ reopen" button; Ctrl+T (new tab), Ctrl+W (close tab), Ctrl+Shift+T (reopen closed tab) on desktop; tab switcher dialog on Android. Last 10 closed tabs with a real URL can be reopened; start-page tabs are never recorded; closing the last tab resets it to a fresh start page. Media from a background tab never takes over the "Unduh video" button (active tab only). Android tabs are in-memory only (not persisted across process death).
- Tab groups + incognito (v0.6.0): named + colored tab groups (right-click / long-press a tab → "Pindah ke grup", "Grup baru…", "Kelola grup…"; Windows/Linux saved in settings, Android in settings JSON). Incognito tabs (desktop: separate request context without a cache path; Android: `LOAD_NO_CACHE` + cache cleared on exit — never recorded in closed tabs, no saved state; honest limit on Android: cookies are still shared with normal tabs because Android has one `CookieManager` per app).
- Reader mode (v0.6.0): extracts the article from the current page (`reader-extract.js`, readability-lite heuristic) into a reading dialog with word count.
- Translate page (v0.6.0): opens a translated copy of the current page in a new tab (target language from settings, default "id").
- Find in page (v0.6.0): desktop Ctrl+F find bar with match count; Android find bar with `findAllAsync` + `FindListener` count.
- Per-site settings (v0.6.0): User-Agent (Default/Mobile/Desktop/Custom), images, JavaScript — applied on every navigation and after saving; Reset restores defaults.
- Safari-style collapsing bottom chrome: full bar (64px) collapses to a host pill (44px) on scroll down, expands on scroll up / top / address focus.
- Address pill (Via-style): tap the pill to open the address field with the whole URL selected.
- "Unduh link ini" sends the current page URL to the Unduh tab resolver.
- Floating DevTools + Media buttons that hide with the chrome on scroll down (v1.1.8).
- Lift script: keeps bottom bars, dialogs, and drawers reachable above the chrome; docked bottom sheets are never lifted (v1.1.11); MediaFire empty bars are not lifted; general hide guard refuses root containers and real-content containers (v1.1.10); Terabox video/player containers are never hidden (v1.1.12).
- Userscripts: Gallery Unlock (open the gallery instead of the camera for file inputs; optional JPEG ±1600px compression with EXIF stripped), AdBlock (element hiding), timer bypass (countdown overlays, Skip/Continue), Terabox cleanup + floating "Unduh di MDM" button on Terabox share pages.
- Browser AI panel: ask about the current page (page text up to 4000 chars as context).
- Password autofill from the password manager; web forensics sheet (with live network recorder); page-source download; save page offline; WiFi file sharing.

## Downloads

- Link resolver: short links followed to the final URL, then the media resolved per service.
- YouTube: search (Video | Music), muxed streams (≤720p), audio-only; PoToken/BotGuard failures shown as a friendly error. Video-only streams (>720p) are offered as "Unduh + Gabung" — video + audio merged into one .mp4 (v0.6.0; desktop via ffmpeg, Android via MediaMuxer).
- Download categories (v0.6.0): Video/Music/Documents/Compressed/Programs/Images/Torrents/Other — filter in the Downloads table + shown in the detail pane/dialog.
- Checksum verification (v0.6.0): MD5/SHA-1/SHA-256 on the Tempel Link row (algorithm guessed from hex length); mismatch fails the job with a clear message.
- Download scheduler (v0.6.0): time window (including across midnight, e.g. 22:00–06:00); outside the window the queue waits, noted in the summary.
- Clipboard link watcher (v0.6.0): each detected link is offered once — fills the link box + status.
- Temp cleaner (v0.6.0): removes orphan `.part`/`.enc`/`.tmp`/`.segments` files, protecting live downloads.
- Archives: extract ZIP, TAR, TAR.GZ into a same-named subfolder (v0.6.0; hand-written TAR parser, zip-slip guard; TAR.BZ2 rejected with a clear message).
- MEGA: public file links + folder browsing (share-key decryption), AES-128-CTR decrypt, resume by restart.
- Terabox: share links, folder navigation, `ndus` login cookie for listing.
- Social (via Cobalt): Facebook, Instagram, Threads, X, TikTok.
- Cloud: Dropbox, Google Drive, MediaFire, PixelDrain, GoFile.
- Torrents: .torrent files + magnet links (DHT metadata on desktop via MonoTorrent; Android uses a hand-written client — magnets without trackers fail with a clear message, no DHT), peer download, pause/resume/stop.
- Debrid: Real-Debrid, AllDebrid, Premiumize, TorBox, Mega-Debrid (keys in secure storage).
- Archives: extract ZIP, TAR, TAR.GZ into a same-named subfolder (v0.6.0; hand-written TAR parser, zip-slip guard; TAR.BZ2 rejected with a clear message).
- Queue: max 3 concurrent downloads, pause/resume (HTTP Range), persistence across restarts, per-job progress + speed, clear completed.
- Downloads table (v0.5.0, paritas iOS v1.1.20; category filter added v0.6.0): filter Semua/Aktif/Antre/Jeda/Selesai/Gagal + category, search (title/URL/platform), sort Terbaru/Terlama/Nama A–Z/Terbesar; row (status icon, title + host•size, % + speed/status, progress bar); detail pane (desktop) or detail dialog (Android, tap a row); right-click / long-press menu (Pause, Resume, Retry, Open File, Show in Folder, Delete, "Ekstrak di sini" for archives); Pause All + Resume All. No "Verifying" status (Active = Downloading only); "Show in Folder" has no Android equivalent and is not shown there.
- Multi-connection: 8–60 parallel connections per file (default 32), empty segments retried once, falls back to 1 connection when the server ignores Range.
- Android foreground service: notification with progress + speed while downloading.

## History & Files

- History: title, service, size, date; share or delete (deletes the file too).
- My Files: browse the download folder (subfolders, search, sort by name/date/size), play media, share, delete, open with the system app (desktop). In the native apps, "play" opens the file with the system app (no built-in player yet — slice 4, parked).

## Media & Music

**Not ported yet (slice 4, parked).** The native apps have no media player and the Music tab is a placeholder. The retired Flutter app had:

- Player (mpv via media_kit): full-screen video or audio, seek slider, volume, previous/next, auto-advance, shuffle + repeat (off/all/one).
- Mini player bar above the tab bar while something plays.
- Music tab: audio files from history + the download folder, Spotify-style list, now-playing card, MP3 artwork (ID3v2 APIC).

## AI

- OpenAI-compatible chat (bring your own key + base URL + model; model list from `/v1/models`).
- Sessions saved locally; one image/file attachment per question (photos downscaled to JPEG ≤1600px, EXIF stripped when compression is on; small text files included as text). On desktop the native apps send image attachments as-is (no resize); Android resizes to ≤1600px JPEG q85.
- Voice input (v0.6.0): desktop records the mic via ffmpeg (dshow on Windows, pulse then alsa on Linux) and transcribes via the same Whisper provider as chat — ffmpeg is not bundled, the UI refuses with an install message when it is missing; Android uses the system `SpeechRecognizer` (id-ID, needs microphone permission).
- Markdown answers (v0.6.0): assistant replies render as Markdown (headings, bold/italic/code/links, code blocks, lists, quotes, rules) — WPF inlines on Windows, Pango markup on Linux, `Html.fromHtml` on Android.
- Agent mode (v0.6.0): toggle in the AI tab; the model may call tools for up to 5 rounds, each tool call asks the user first (Yes/No dialog). Tools: `page_info`, `list_downloads`, `pause_download`, `resume_download`, `enqueue_link` — read-only + queue/pause/resume only.
- Video + ZIP attachments (v0.6.0): video gives 3 key frames (0/30/60s) + a transcript of the first 90 seconds via Whisper; ZIP gives the text of its entries (max 100 KB/file, 500 KB total). One attachment per message; the first video frame is sent as the image, the transcript always as text.

## Tools

- Password manager: encrypted on-device, add/edit/delete/search, copy, generate 16-char passwords, browser autofill.
- QR scanner: camera (mobile) or image file (all platforms), URLs open in the browser. On desktop the native QR decode reads PNG files only (JPEG scan is Android-only).
- Web forensics: page info, HTTP headers, cookies, scripts, localStorage keys, fingerprint probes (canvas, WebGL, plugins, hardware) — plus a live recorder (fetch/XHR, WebSocket, crypto.subtle, EME/DRM, JWT, m3u8 keys), API endpoint grouping, storage snapshot + diff, secret scanning, HAR / cURL / JSON / HTML export.
- WiFi file sharing: serve the Downloads folder over LAN (QR + URL, per-start pairing token).
- Save page offline: full page + resources as index.html + ZIP.
- Userscript manager: toggle built-in scripts, import .js files.
- Tools workspace (v0.5.0, paritas iOS v1.1.20): category sidebar (All/Downloads/Developer/Privacy/Network) + search + card grid — Video Grabber, Terabox, YouTube, MEGA, Debrid (pill "N/5 Key"), Diagnostic Log, QR Scan, AdBlock & Extensions, Passwords, File Sharing. Cards only link to destinations that exist (Music, Add Torrent, Remote Control, API Tester, DevTools, Proxy & DNS have no destination here and are not shown). "Torrent dan Debrid masih eksperimental."
- Settings: connection count, Terabox `ndus` cookie, Cobalt instance, Debrid keys (5 services, v0.5.0), clear history.

## Desktop (Windows/Linux)

- Sidebar navigation (6 tabs: Browser, Unduhan, Riwayat, Musik, AI, Tools).
- Downloads / History / AI / Tools as full pages; the browser is the default tab.
- Per-platform themes: Android Material 3, Windows Fluent (approximation), Linux Adwaita (approximation).
