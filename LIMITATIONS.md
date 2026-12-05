# Limitations — Mister Download Manager (multiplatform) v0.2.0

Honest limits. These are platform or architecture constraints, not bugs to report.

## Browser

- **Desktop WebView engine (Windows WebView2 / Linux CEF) — v0.3.0.** Tab Browser kini memakai WebView asli di Windows (WebView2, runtime bawaan Windows 11 / 10 21H2+) dan Linux (CEF 149, diunduh saat build CI). Batasan Linux yang jujur: CEF tidak menyediakan nilai balik JS (`evaluateJavaScript` hanya di backend macOS) — jadi fitur yang butuh membaca halaman (judul, teks halaman untuk AI, daftar gambar, probe forensik) mengembalikan kosong di Linux; channel JS→Dart lewat jembatan loopback `http://127.0.0.1` (fetch POST + header Private Network Access), bukan `JavaScriptChannel` — paket CEF menolak wildcard `'*'` di origin allowlist (dicek dari source paket 0.5.10), jadi channel MDM yang harus jalan di semua situs tidak bisa lewat API itu. Fetch awal halaman bisa lolos dari rekaman forensik di Linux karena CEF tidak punya API document-created (di Windows perekam disuntik sebelum halaman dimuat). Cookie tidak bisa dibaca di kedua engine desktop (plugin tidak mengekspos cookie manager) — bagian Cookie di lembar forensik + Ekspor Sesi kosong di desktop.
- **AdBlock is element hiding only.** In the WebView, ads are hidden by selector; there is no network-level or Ghostery-style blocking.
- **Gallery Unlock forces `accept="image/*"`** on file inputs. The OS file chooser itself is not under MDM's control; photo compression applies on MDM's own file paths (e.g. the AI picker).
- **Timer bypass does not work on captcha / human verification.** The 3-mode bypass (Virtual Clock 50x / Aggressive Resolver / Both) only accelerates timers and clicks Get Link; sites that demand a captcha or a server-side wait still need the user. There are no per-provider domain matchers — the iOS implementation is generic too.

## Downloads

- **Terabox listing needs login.** Without the `ndus` cookie, file listing is refused ("need verify"). Video download can still work via HLS segments.
- **MEGA is public links only** (no account). Free-quota error 509 stops a download with a clear message; the partial file can be resumed.
- **YouTube:** made-for-kids rows cannot be fetched without login; signed URLs can expire (403) if too much time passes between resolve and download; some requests may demand bot verification (PoToken) — the app shows a friendly error instead of crashing.
- **YouTube high quality needs ffmpeg.** Video-only streams (720p+) download as video + audio and are merged with the system ffmpeg (passthrough, no re-encode). Without ffmpeg, only muxed (≤720p) and audio-only streams are offered.
- **Torrents** use a pure-Dart client (dtorrent_task). UDP trackers are not supported by the underlying iOS design and are not promised here either.

## Extensions

- **Chrome-extension install (.crx / unpacked folder) on Windows waits for the WebView2 engine.** For now, use userscripts (.js) — they run on all platforms. Android cannot run Chrome extensions at all (Chrome for Android never supported them).

## AI

- **No provider is bundled.** The AI tab needs your own OpenAI-compatible base URL + API key. Image attachments are sent as base64 JPEG; videos are attached by name only (the model cannot view video).

## Media

- **Playback is untested on a real phone so far** (verified by analyze + unit tests + a local ffmpeg merge test only). The player uses the system mpv library bundled by media_kit.
- **Video artwork (first frame) is not supported.** The Music tab shows cover art from MP3 ID3 tags only; video files show the music-note icon.

## Forensics

- **The recorder only observes.** `webview_flutter` has no request-interception API, so there is no request modify / breakpoint (v1.0.98 on iOS), no full-page PDF screenshot, and no Capture All as iOS does it. What the recorder does: log fetch/XHR/WebSocket/crypto.subtle/EME calls, JWT payloads, m3u8 keys, API endpoints, storage diffs, and secrets found in downloaded JS (heuristic — false positives possible). Content keys never leave the CDM.
- **Download Playing Video needs ffmpeg for HLS.** Direct video files download through the normal engine; HLS (.m3u8) segments are merged with the system ffmpeg — without it, the playlist + raw segments are saved and the user is told so.

## Signing

- **Android APK is debug-signed** (no release keystore in CI). Allow "Install unknown apps".
- **Windows Setup is unsigned.** SmartScreen may warn.
