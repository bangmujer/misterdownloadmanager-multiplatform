# Shared browser JS — MDM native (Windows / Linux / Android)

These scripts are the browser power of MJR Browser (iOS), ported verbatim from the
Flutter code (`lib/src/browser/*.dart`, which mirrors `Sources/Browser/`
in `mjr-browser-ios-macos` v1.1.18). They are plain JavaScript, so all
three native apps inject the SAME files — no per-platform rewrite:

- **Windows (WPF + CefSharp):** inject via `ChromiumWebBrowser` +
  `EvaluateScriptAsync` / `ExecuteScriptAsync`, messages via
  `CefSharp.PostMessage` / `JavascriptObjectRepository`.
- **Linux (GtkSharp + CefGlue, off-screen rendering):** inject via
  `CefBrowserHost.ExecuteJavaScript`, messages via `CefMessageRouter`.
- **Android (Kotlin + WebView):** inject via `evaluateJavascript`,
  messages via `addJavascriptInterface` (`MdmLog`, `MdmMedia`, …).

## Files

| File | Source (Flutter) | What it does |
|---|---|---|
| `lift.js` | `lift_script.dart` `_liftTemplate` | Lifts bottom bars / dialogs above MDM's chrome, collapses empty gaps, Liquid Glass 92vh dialogs. Placeholder `__CHROME_HEIGHT__`. |
| `gallery-unlock.js` | `_galleryUnlockTemplate` | Forces `accept="image/*"` on file inputs so the gallery picker opens. Placeholder `__COMPRESS__`. |
| `media-detector.js` | `mediaDetectorScript` | Reports `<video>` / `<audio>` / media links via `MdmMedia`. |
| `hide-guard.js` | `userscripts.dart` `_hideGuard` | Shared guard helpers (`__mdmTextOf`, …) — also inlined at the top of `adblock.js` and `terabox-cleanup.js`, exactly like the Dart consts. |
| `adblock.js` | `adBlockScript` | Hides ads/promos, never hides real content (root / video / forms / >500 chars). |
| `timer-bypass.js` | `_timerBypassTemplate` | Virtual clock / resolver / both + auto-click "Get Link". Placeholders `__TIMER_MODE__`, `__AUTO_GET_LINK__`. |
| `terabox-cleanup.js` | `teraboxCleanupScript` | Cleans Terabox promos (Terabox hosts only). |
| `terabox-share-button.js` | `teraboxShareButtonScript` | Floating "Unduh di MDM" button on Terabox share pages. |
| `terabox-stream.js` | `teraboxStreamScript` | Terabox stream without login (`__INITIAL_STATE__` + HMAC-SHA1). |
| `generic-stream.js` | `genericStreamScript` | Generic `.m3u8` / `.mp4` stream detection + inline player. |
| `forensic-recorder.js` | `forensic_recorder.dart` | Records fetch/XHR/WebSocket/crypto/EME events. |
| `storage-snapshot.js` | `storageSnapshotJs` | Storage snapshot helper for forensics. |
| `collect-offline-page.js` | `save_source.dart` | Collects the current page for offline saving. |

## Regenerating

Run `python3 tools/extract-shared-js.py` from the repo root. It pulls the
`r'''...'''` blocks out of the Dart files and writes these files (asserting
the block count, so a Dart-side change fails loudly instead of silently
drifting). All files pass `node --check`.

## Placeholders

`__CHROME_HEIGHT__`, `__COMPRESS__`, `__TIMER_MODE__`,
`__AUTO_GET_LINK__` are replaced by the native bridge at injection time,
the same way `buildLiftScript` / `buildGalleryUnlockScript` /
`buildTimerBypassScript` do it in Dart (`String.replaceFirst`).
