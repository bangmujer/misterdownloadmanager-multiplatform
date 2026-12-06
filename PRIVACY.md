# Privacy & Security — Mister Download Manager (multiplatform)

## What stays on your device

- **Download history** — a local JSON file in the app documents folder (`finallink_history.json`). Never uploaded.
- **Settings** — desktop: a local JSON file (`mdm_settings.json` in the app data folder); Android: SharedPreferences. Connection count, Terabox `ndus` cookie, Cobalt instance, browser toggles, userscript toggles.
- **Download queue** — a local JSON file (`mdm_download_queue.json`); completed jobs are dropped on reload.
- **AI sessions** — a local JSON file (`mdm_ai_sessions.json`).
- **Passwords** — encrypted on-device (desktop: DPAPI on Windows, AES-256-GCM + local key file on Linux; Android: EncryptedSharedPreferences). Never sent anywhere except to the website you autofill, in your own browser.
- **API keys** (AI, debrid) — same encrypted store as passwords. Sent only to the provider you configured, for your own requests.
- **Downloaded files** — local, in the download folder. The app never uploads them.

## Network

- The app only contacts services you download from (YouTube, MEGA, Terabox, Cobalt instance, cloud hosts, torrent trackers/peers, debrid services) — plus your own AI provider, if you configure one.
- No analytics, no tracking, no ads SDK, no crash reporting.

## Permissions

- **Android:** internet, foreground service (download notification), storage (download folder), camera + microphone (QR scan, voice input — only when you use them).
- **Desktop:** internet only (plus file access to the download folder).

## Notes

- The Terabox `ndus` cookie is a session credential for your own Terabox account. Treat it like a password; it is stored locally and sent only to Terabox.
- Debrid and AI keys are yours; the app never shares them with anyone else.
