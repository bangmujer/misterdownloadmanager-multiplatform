import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:flutter/foundation.dart';
import 'package:flutter_chromium_webview/flutter_chromium_webview.dart'
    as cef;
import 'package:path_provider/path_provider.dart';
import 'package:webview_flutter/webview_flutter.dart' as wv;
import 'package:webview_windows/webview_windows.dart' as win;

/// Satu antarmuka controller web untuk ketiga engine MDM:
/// - Android / iOS / macOS: webview_flutter
/// - Windows: WebView2 (webview_windows)
/// - Linux: CEF (flutter_chromium_webview)
///
/// Perbedaan yang disembunyikan di sini:
/// - Nilai balik JS: webview_flutter + WebView2 mengembalikan hasil
///   (JSON-decoded); CEF Linux TIDAK mendukung nilai balik
///   (`evaluateJavaScript` hanya di backend macOS, dan implementasi
///   Linux-nya tidak ada) → `runJavaScriptReturningResult` mengembalikan
///   null di Linux. Pemanggil sudah menangani null.
/// - Cookie: webview_flutter menyediakannya; kedua plugin desktop
///   tidak mengekspos cookie manager → `getCookies` mengembalikan [].
abstract class MdmWebController {
  Future<void> loadUrl(String url);
  Future<void> reload();
  Future<void> goBack();
  Future<void> goForward();
  Future<bool> canGoBack();
  Future<bool> canGoForward();
  Future<void> runJavaScript(String script);
  Future<Object?> runJavaScriptReturningResult(String script);
  Future<List<({String name, String value})>> getCookies(Uri uri);
  String get currentUrl;
  void dispose();
}

/// Inisialisasi engine desktop (dipanggil sekali dari main() sebelum
/// runApp; no-op di Android/iOS/macOS).
class DesktopEngines {
  static bool _initialized = false;

  static Future<void> initialize() async {
    if (_initialized) return;
    _initialized = true;
    if (Platform.isWindows) {
      try {
        await win.WebviewController.initializeEnvironment();
      } catch (_) {}
    } else if (Platform.isLinux) {
      try {
        final dir = await getApplicationSupportDirectory();
        await cef.ChromiumWebViewController.initialize(
          cachePath: dir.path,
        );
      } catch (_) {}
    }
  }
}

/// Adapter webview_flutter (Android / iOS / macOS).
class WebViewFlutterMdmController implements MdmWebController {
  WebViewFlutterMdmController(this._c);

  final wv.WebViewController _c;
  String _currentUrl = '';

  @override
  String get currentUrl => _currentUrl;

  @override
  Future<void> loadUrl(String url) async {
    _currentUrl = url;
    await _c.loadRequest(Uri.parse(url));
  }

  @override
  Future<void> reload() => _c.reload();

  @override
  Future<void> goBack() => _c.goBack();

  @override
  Future<void> goForward() => _c.goForward();

  @override
  Future<bool> canGoBack() => _c.canGoBack();

  @override
  Future<bool> canGoForward() => _c.canGoForward();

  @override
  Future<void> runJavaScript(String script) => _c.runJavaScript(script);

  @override
  Future<Object?> runJavaScriptReturningResult(String script) =>
      _c.runJavaScriptReturningResult(script);

  @override
  Future<List<({String name, String value})>> getCookies(Uri uri) async {
    final cookies = await wv.WebViewCookieManager().getCookies(domain: uri);
    return [for (final c in cookies) (name: c.name, value: c.value)];
  }

  @override
  void dispose() {}
}

/// Adapter WebView2 (Windows).
class WindowsMdmController implements MdmWebController {
  WindowsMdmController(
    this._c, {
    required this.onChannelMessage,
    required this.onPageStarted,
    required this.onPageFinished,
    required this.onUrlChanged,
  });

  final win.WebviewController _c;
  final void Function(String channel, String message) onChannelMessage;
  final VoidCallback onPageStarted;
  final void Function(String url) onPageFinished;
  final void Function(String url) onUrlChanged;

  String _currentUrl = '';
  bool _canGoBack = false;
  bool _canGoForward = false;
  final List<StreamSubscription<dynamic>> _subs = [];

  @override
  String get currentUrl => _currentUrl;

  /// Siapkan controller + suntik [earlyScript] (shim channel + perekam
  /// forensik + timer bypass) SEBELUM halaman dimuat, supaya wrapper
  /// fetch/setTimeout sudah aktif saat skrip halaman jalan.
  Future<void> initialize({required String earlyScript}) async {
    await _c.initialize();
    await _c.addScriptToExecuteOnDocumentCreated(earlyScript);
    _subs.add(
      _c.url.listen((u) {
        _currentUrl = u;
        onUrlChanged(u);
      }),
    );
    _subs.add(
      _c.loadingState.listen((s) {
        if (s == win.LoadingState.loading) {
          onPageStarted();
        } else if (s == win.LoadingState.navigationCompleted) {
          onPageFinished(_currentUrl);
        }
      }),
    );
    _subs.add(
      _c.historyChanged.listen((h) {
        _canGoBack = h.canGoBack;
        _canGoForward = h.canGoForward;
      }),
    );
    _subs.add(
      _c.webMessage.listen((m) {
        try {
          final d = jsonDecode(m.toString());
          if (d is Map) {
            final ch = d['channel']?.toString() ?? '';
            final msg = d['message']?.toString() ?? '';
            if (ch.isNotEmpty) onChannelMessage(ch, msg);
          }
        } catch (_) {}
      }),
    );
  }

  @override
  Future<void> loadUrl(String url) async {
    _currentUrl = url;
    await _c.loadUrl(url);
  }

  @override
  Future<void> reload() => _c.reload();

  @override
  Future<void> goBack() => _c.goBack();

  @override
  Future<void> goForward() => _c.goForward();

  @override
  Future<bool> canGoBack() async => _canGoBack;

  @override
  Future<bool> canGoForward() async => _canGoForward;

  @override
  Future<void> runJavaScript(String script) async {
    await _c.executeScript(script);
  }

  @override
  Future<Object?> runJavaScriptReturningResult(String script) =>
      _c.executeScript(script);

  @override
  Future<List<({String name, String value})>> getCookies(Uri uri) async =>
      [];

  @override
  void dispose() {
    for (final s in _subs) {
      unawaited(s.cancel());
    }
    unawaited(_c.dispose());
  }
}

/// Adapter CEF (Linux).
class LinuxMdmController implements MdmWebController {
  LinuxMdmController(
    this._c, {
    required this.onChannelMessage,
    required this.onPageStarted,
    required this.onPageFinished,
    required this.onUrlChanged,
    required this.onEarlyInject,
  }) {
    _c.onUrlChanged = (u) {
      onUrlChanged(u);
    };
    _c.onLoadingStateChanged = (loading, back, fwd) {
      _canGoBack = back;
      _canGoForward = fwd;
      if (loading) {
        onPageStarted();
        onEarlyInject();
      } else {
        onPageFinished(_c.currentUrl);
      }
    };
    _c.onNewWindowRequested = (req) {
      // Popup dibuka di tab yang sama (tidak ada tab baru di MDM).
      unawaited(_c.loadRequest(req.url));
    };
  }

  final cef.ChromiumWebViewController _c;
  final void Function(String channel, String message) onChannelMessage;
  final VoidCallback onPageStarted;
  final void Function(String url) onPageFinished;
  final void Function(String url) onUrlChanged;

  /// Dipanggil saat navigasi mulai (CEF tidak punya API
  /// document-created) — suntik shim + perekam seawal mungkin.
  final VoidCallback onEarlyInject;

  bool _canGoBack = false;
  bool _canGoForward = false;

  @override
  String get currentUrl => _c.currentUrl;

  @override
  Future<void> loadUrl(String url) => _c.loadRequest(url);

  @override
  Future<void> reload() => _c.reload();

  @override
  Future<void> goBack() => _c.goBack();

  @override
  Future<void> goForward() => _c.goForward();

  @override
  Future<bool> canGoBack() async => _canGoBack;

  @override
  Future<bool> canGoForward() async => _canGoForward;

  @override
  Future<void> runJavaScript(String script) => _c.executeJavaScript(script);

  @override
  Future<Object?> runJavaScriptReturningResult(String script) async {
    // CEF Linux tidak mendukung nilai balik JS (evaluateJavaScript
    // hanya di backend macOS). Pemanggil menangani null.
    return null;
  }

  @override
  Future<List<({String name, String value})>> getCookies(Uri uri) async =>
      [];

  @override
  void dispose() {
    unawaited(_c.dispose());
  }
}
