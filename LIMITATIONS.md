# Limitations — Mister Download Manager (multiplatform) v0.2.0

Honest limits. These are platform or architecture constraints, not bugs to report.

## Browser

- **No desktop WebView engine yet (Windows/Linux).** The Browser tab there is an address bar + link sender; pages open in the external browser or send their URL to the Unduh tab. A WebView2 (Windows) / CEF (Linux) engine is planned.
- **AdBlock is element hiding only.** In the WebView, ads are hidden by selector; there is no network-level or Ghostery-style blocking.
- **Gallery Unlock forces `accept="image/*"`** on file inputs. The OS file chooser itself is not under MDM's control; photo compression applies on MDM's own file paths (e.g. the AI picker).
- **Timer bypass is conservative.** It hides guarded countdown overlays and clicks Skip/Continue once the countdown text is gone. Per-provider scripts from MDM iOS are a later port.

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

## Signing

- **Android APK is debug-signed** (no release keystore in CI). Allow "Install unknown apps".
- **Windows Setup is unsigned.** SmartScreen may warn.
