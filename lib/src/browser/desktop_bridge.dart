import 'dart:async';
import 'dart:convert';
import 'dart:io';

/// Jembatan loopback untuk channel JS→Dart di Linux (CEF).
///
/// `flutter_chromium_webview` hanya mengizinkan channel dengan origin
/// allowlist eksplisit — `'*'` ditolak konstruktornya (dicek dari
/// source paket 0.5.10: `_origin()` melempar untuk `'*'`, dan
/// pencocokan di Dart memakai `allowedOrigins.contains(origin)`
/// eksak) — jadi channel MDM (harus jalan di SEMUA situs) tidak bisa
/// lewat `JavaScriptChannel`. Sebagai gantinya shim JS mem-POST pesan
/// ke server HTTP kecil ini di 127.0.0.1 (hanya loopback, tidak
/// pernah keluar dari perangkat). Chrome/CEF mengizinkan fetch ke
/// loopback dari halaman https (loopback = origin yang berpotensi
/// tepercaya); preflight Private Network Access dijawab dengan header
/// yang benar.
class MdmLoopbackBridge {
  HttpServer? _server;

  int get port => _server?.port ?? 0;
  bool get running => _server != null;

  void Function(String channel, String message)? onMessage;

  Future<void> start() async {
    _server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
    _server!.listen(_handle);
  }

  Future<void> stop() async {
    await _server?.close(force: true);
    _server = null;
  }

  Future<void> _handle(HttpRequest req) async {
    req.response.headers.set('Access-Control-Allow-Origin', '*');
    req.response.headers.set(
      'Access-Control-Allow-Private-Network',
      'true',
    );
    req.response.headers.set(
      'Access-Control-Allow-Methods',
      'POST, OPTIONS',
    );
    req.response.headers.set(
      'Access-Control-Allow-Headers',
      'content-type',
    );
    if (req.method == 'OPTIONS') {
      req.response.statusCode = HttpStatus.noContent;
      await req.response.close();
      return;
    }
    if (req.method == 'POST' && req.uri.path == '/mdm') {
      final channel = req.uri.queryParameters['channel'] ?? '';
      final body = await utf8.decoder.bind(req).join();
      if (channel.isNotEmpty) onMessage?.call(channel, body);
      req.response.statusCode = HttpStatus.noContent;
      await req.response.close();
      return;
    }
    req.response.statusCode = HttpStatus.notFound;
    await req.response.close();
  }
}

/// Shim JS channel untuk engine desktop: mendefinisikan objek
/// MdmScroll / MdmLog / MdmMedia / MdmShare dengan `.postMessage()`.
/// - Windows (WebView2): kirim lewat `window.chrome.webview.postMessage`
///   (tanpa batasan origin — pesan dari semua situs diterima).
/// - Linux (CEF): kirim lewat fetch POST ke jembatan loopback
///   ([MdmLoopbackBridge]).
String buildDesktopShim({required bool isWindows, required int bridgePort}) {
  if (isWindows) {
    return r"""
(function () {
  if (window.__mdmBridge) return;
  window.__mdmBridge = true;
  function mk(name) {
    window[name] = {
      postMessage: function (m) {
        try {
          window.chrome.webview.postMessage(
            JSON.stringify({channel: name, message: String(m)}),
          );
        } catch (e) {}
      },
    };
  }
  ['MdmScroll', 'MdmLog', 'MdmMedia', 'MdmShare'].forEach(mk);
})();
""";
  }
  return """
(function () {
  if (window.__mdmBridge) return;
  window.__mdmBridge = true;
  function mk(name) {
    window[name] = {
      postMessage: function (m) {
        try {
          fetch('http://127.0.0.1:$bridgePort/mdm?channel=' + name, {
            method: 'POST',
            mode: 'no-cors',
            keepalive: true,
            headers: {'Content-Type': 'text/plain'},
            body: String(m),
          }).catch(function () {});
        } catch (e) {}
      },
    };
  }
  ['MdmScroll', 'MdmLog', 'MdmMedia', 'MdmShare'].forEach(mk);
})();
""";
}
