# Limitations — Mister Download Manager (multiplatform) v0.7.0 (native)

Honest limits. These are platform or architecture constraints, not bugs to report.

## Browser

- **Desktop WebView engines (Windows CefSharp 156 / Linux CEF 120 via CefGlue) — v0.4.0.** The recorder injects at page load end, so network activity in the first moments of a page can escape recording (proven in the Linux smoke test: a fetch fired immediately after load was missed, one fired 1 s later was recorded). JS return values work on both desktops (Windows: `EvaluateScriptAsync`; Linux: a `__mdmEval` helper that posts the result back on `MdmLog`). Cookies are readable on Windows (CefSharp cookie manager); on Linux only `document.cookie` is visible, so HttpOnly cookies do not appear in the forensics sheet.
- **AdBlock is element hiding only.** In the WebView, ads are hidden by selector; there is no network-level or Ghostery-style blocking.
- **Gallery Unlock forces `accept="image/*"`** on file inputs. The OS file chooser itself is not under MDM's control; photo compression applies on MDM's own file paths (e.g. the AI picker).
- **Timer bypass does not work on captcha / human verification.** The 3-mode bypass (Virtual Clock 50x / Aggressive Resolver / Both) only accelerates timers and clicks Get Link; sites that demand a captcha or a server-side wait still need the user. There are no per-provider domain matchers — the iOS implementation is generic too.

## Downloads

- **Terabox listing needs login.** Without the `ndus` cookie, file listing is refused ("need verify"). Video download can still work via HLS segments.
- **MEGA is public links only** (no account). Free-quota error 509 stops a download with a clear message; the partial file can be resumed.
- **YouTube:** made-for-kids rows cannot be fetched without login; signed URLs can expire (403) if too much time passes between resolve and download; some requests may demand bot verification (PoToken) — the app shows a friendly error instead of crashing.
- **YouTube high quality is muxed + audio-only + merged video-only.** Video-only streams (>720p) are merged with their audio track since v0.6.0 (desktop via ffmpeg — not bundled, install it first; Android via MediaMuxer).
- **Torrents** use MonoTorrent 2.0.7 (C# desktop) and a hand-written BitTorrent client (Kotlin Android). UDP trackers are not supported; on Android there is no DHT, so magnet links without trackers fail with a clear message.

## Extensions

- **Chrome extensions work on desktop since v0.7.0** (Web Store IDs via Chromium's External Extensions + Load Unpacked; Windows unpacked loads at next launch, Linux immediately). **Android cannot run Chrome extensions at all** (Chrome for Android never supported them; WebView has no extension API) — use userscripts (.js) there instead.
- **Widevine (v0.7.0, desktop): the CDM is software (L3) on an unverified host.** Services that require Verified Media Path may refuse playback or cap quality (e.g. max 720p). Chrome Sync / Google account login is not possible (Google closed Sync access for third-party Chromium browsers in 2021).
- **Translate (v0.7.0) uses the unofficial Google web endpoint** (no API key). It works today but Google can change it without notice; the endpoint is replaceable in code.

## AI

- **No provider is bundled.** The AI tab needs your own OpenAI-compatible base URL + API key. Image attachments are sent as base64 JPEG; videos are attached by name only (the model cannot view video).

## Media

- **No media player in the native apps yet** (slice 4, parked). My Files opens media with the system app. The retired Flutter app played video/audio via mpv (media_kit).
- **Video artwork (first frame) is not supported.** The Music tab shows cover art from MP3 ID3 tags only; video files show the music-note icon.

## Forensics

- **Custom DNS is stored only (v0.7.0).** The Proxy & DNS setting saves the DNS field, but nothing applies it yet. Real DNS needs Secure DNS (DoH) in CEF preferences on desktop; Android browsing follows the system DNS.
- **The recorder observes, but since v0.7.0 it can also intercept.** Intercept rules and breakpoints work on fetch/XHR only — not on a page's earliest requests, not on WebSocket frames, and cookie names come only from explicit request headers (automatic/HttpOnly cookies are invisible from JS). There is no full-page PDF screenshot and no Capture All as iOS does it. What the recorder does: log fetch/XHR/WebSocket/crypto.subtle/EME calls, JWT payloads, m3u8 keys, API endpoints, storage diffs, and secrets found in downloaded JS (heuristic — false positives possible). Content keys never leave the CDM.
- **Download Playing Video needs ffmpeg for HLS.** Direct video files download through the normal engine; HLS (.m3u8) segments are merged with the system ffmpeg — without it, the playlist + raw segments are saved and the user is told so.

## Signing

- **Android APK is debug-signed** (no release keystore in CI). Allow "Install unknown apps".
- **Windows Setup is unsigned.** SmartScreen may warn.
