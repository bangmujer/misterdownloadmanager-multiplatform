import 'dart:convert';
import 'dart:io';

import 'package:flutter/material.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:webview_flutter/webview_flutter.dart';

/// Tab Browser MDM multiplatform.
///
/// WebView asli (webview_flutter) di Android / iOS / macOS. Di Linux dan
/// Windows belum ada WebView yang dibundel Flutter — tab ini jadi bilah
/// alamat + pengirim link ke tab Unduh, sampai engine Chrome desktop
/// (WebView2 / CEF) dipasang.
/// Tombol "Unduh link ini" mengirim URL halaman aktif ke resolver
/// (tab Unduh), jadi halaman unduhan / share bisa langsung diunduh.
///
/// Chrome bawah ala Safari (port v1.1.6 MDM iOS): saat scroll ke bawah,
/// bar bawah mengecil jadi pil kecil di tengah yang isinya cuma host
/// (+ gembok untuk https); scroll ke atas / sampai atas / ketuk pil →
/// bar penuh balik. Tidak ciut saat alamat sedang diedit, di halaman
/// awal, atau saat ganti tab. Scroll dibaca lewat JavaScriptChannel
/// karena webview_flutter tidak mengekspos event scroll.
class BrowserTab extends StatefulWidget {
  const BrowserTab({super.key, required this.onDownloadLink});

  final void Function(String url) onDownloadLink;

  @override
  State<BrowserTab> createState() => BrowserTabState();
}

class BrowserTabState extends State<BrowserTab> {
  static const _homeUrl = 'https://www.google.com';

  /// WebView hanya didukung di Android / iOS / macOS.
  static bool get _webViewSupported =>
      Platform.isAndroid || Platform.isIOS || Platform.isMacOS;

  /// Ambang & lantai ciut, sama seperti iOS (12pt / 80pt).
  static const _collapseDelta = 12.0;
  static const _collapseFloor = 80.0;

  /// Listener scroll halaman — dipasang ulang tiap halaman selesai
  /// dimuat (dokumen baru = listener lama hilang).
  static const _scrollScript = '''
(function(){if(window.__mdmScroll){return;}window.__mdmScroll=true;
var tick=false;
function post(){try{MdmScroll.postMessage(JSON.stringify({y:window.scrollY}));}catch(e){}}
window.addEventListener('scroll',function(){if(tick)return;tick=true;requestAnimationFrame(function(){tick=false;post();});},{passive:true});
post();})();
''';

  WebViewController? _controller;
  final _urlCtrl = TextEditingController(text: _homeUrl);
  final _addressFocus = FocusNode();
  String _currentUrl = _homeUrl;
  bool _canGoBack = false;
  bool _canGoForward = false;
  bool _loading = false;

  /// Chrome bawah sedang ciut jadi pil host atau tidak.
  bool _collapsed = false;
  double _lastScrollY = 0;

  bool get _isStartPage => _currentUrl == _homeUrl;

  String get _host {
    final uri = Uri.tryParse(_currentUrl);
    var host = uri?.host ?? '';
    if (host.startsWith('www.')) host = host.substring(4);
    return host;
  }

  bool get _isHttps => Uri.tryParse(_currentUrl)?.scheme == 'https';

  @override
  void initState() {
    super.initState();
    _addressFocus.addListener(() {
      // Lagi edit alamat → bar penuh, jangan ciut.
      if (_addressFocus.hasFocus) _setCollapsed(false);
    });
    if (_webViewSupported) {
      final controller = WebViewController();
      controller.setJavaScriptMode(JavaScriptMode.unrestricted);
      controller.addJavaScriptChannel(
        'MdmScroll',
        onMessageReceived: (msg) => _onScrollMessage(msg.message),
      );
      controller.setNavigationDelegate(
        NavigationDelegate(
          onPageStarted: (_) => setState(() => _loading = true),
          onPageFinished: (url) async {
            _currentUrl = url;
            _urlCtrl.text = url;
            _lastScrollY = 0;
            _setCollapsed(false);
            final back = await controller.canGoBack();
            final forward = await controller.canGoForward();
            if (mounted) {
              setState(() {
                _loading = false;
                _canGoBack = back;
                _canGoForward = forward;
              });
            }
            controller.runJavaScript(_scrollScript);
          },
        ),
      );
      controller.loadRequest(Uri.parse(_homeUrl));
      _controller = controller;
    }
  }

  @override
  void dispose() {
    _urlCtrl.dispose();
    _addressFocus.dispose();
    super.dispose();
  }

  /// Dipanggil HomePage saat pengguna kembali ke tab Browser.
  void expandChrome() => _setCollapsed(false);

  void _setCollapsed(bool value) {
    if (_collapsed == value) return;
    if (mounted) setState(() => _collapsed = value);
  }

  void _onScrollMessage(String message) {
    try {
      final data = jsonDecode(message) as Map<String, dynamic>;
      final y = (data['y'] as num?)?.toDouble();
      if (y != null) _onScrollY(y);
    } catch (_) {}
  }

  void _onScrollY(double y) {
    if (!_webViewSupported) return;
    if (_addressFocus.hasFocus || _isStartPage) {
      _setCollapsed(false);
    } else if (y > _lastScrollY + _collapseDelta && y > _collapseFloor) {
      _setCollapsed(true);
    } else if (y < _lastScrollY - _collapseDelta || y <= _collapseFloor) {
      _setCollapsed(false);
    }
    _lastScrollY = y;
  }

  void _go() {
    var raw = _urlCtrl.text.trim();
    if (raw.isEmpty) return;
    if (!raw.contains('://')) {
      raw = raw.contains(' ') || !raw.contains('.')
          ? 'https://www.google.com/search?q=${Uri.encodeComponent(raw)}'
          : 'https://$raw';
    }
    final uri = Uri.tryParse(raw);
    if (uri == null) return;
    _currentUrl = uri.toString();
    _setCollapsed(false);
    _controller?.loadRequest(uri);
    FocusScope.of(context).unfocus();
  }

  Future<void> _openExternal() async {
    final uri = Uri.tryParse(_urlCtrl.text.trim());
    if (uri == null) return;
    await launchUrl(uri, mode: LaunchMode.externalApplication);
  }

  @override
  Widget build(BuildContext context) {
    return Column(
      children: [
        if (_loading) const LinearProgressIndicator(minHeight: 2),
        Expanded(
          child: _webViewSupported && _controller != null
              ? WebViewWidget(controller: _controller!)
              : _desktopFallback(),
        ),
        AnimatedContainer(
          duration: const Duration(milliseconds: 350),
          curve: Curves.easeInOutCubic,
          height: _collapsed ? 44 : 64,
          padding: const EdgeInsets.symmetric(horizontal: 8, vertical: 4),
          decoration: BoxDecoration(
            color: Theme.of(context).colorScheme.surface,
            border: Border(
              top: BorderSide(color: Theme.of(context).dividerColor),
            ),
          ),
          child: AnimatedSwitcher(
            duration: const Duration(milliseconds: 300),
            switchInCurve: Curves.easeOutBack,
            switchOutCurve: Curves.easeInCubic,
            transitionBuilder: (child, animation) => FadeTransition(
              opacity: animation,
              child: ScaleTransition(scale: animation, child: child),
            ),
            child: _collapsed ? _hostPill() : _fullBar(),
          ),
        ),
      ],
    );
  }

  Widget _fullBar() {
    return Row(
      key: const ValueKey('full'),
      children: [
        IconButton(
          icon: const Icon(Icons.arrow_back),
          onPressed: _canGoBack ? () => _controller?.goBack() : null,
          tooltip: 'Kembali',
        ),
        IconButton(
          icon: const Icon(Icons.arrow_forward),
          onPressed: _canGoForward ? () => _controller?.goForward() : null,
          tooltip: 'Maju',
        ),
        Expanded(
          child: TextField(
            controller: _urlCtrl,
            focusNode: _addressFocus,
            decoration: const InputDecoration(
              hintText: 'Alamat web atau kata kunci…',
              border: OutlineInputBorder(),
              contentPadding: EdgeInsets.symmetric(
                horizontal: 12,
                vertical: 8,
              ),
            ),
            onSubmitted: (_) => _go(),
          ),
        ),
        const SizedBox(width: 4),
        IconButton(
          icon: const Icon(Icons.download),
          onPressed: () => widget.onDownloadLink(_currentUrl),
          tooltip: 'Unduh link ini',
        ),
        PopupMenuButton<String>(
          icon: const Icon(Icons.more_vert),
          tooltip: 'Menu',
          onSelected: (value) {
            if (value == 'reload') {
              _controller?.reload();
            } else if (value == 'external') {
              _openExternal();
            }
          },
          itemBuilder: (context) => const [
            PopupMenuItem(
              value: 'reload',
              child: ListTile(
                leading: Icon(Icons.refresh),
                title: Text('Muat ulang'),
              ),
            ),
            PopupMenuItem(
              value: 'external',
              child: ListTile(
                leading: Icon(Icons.open_in_browser),
                title: Text('Buka di browser luar'),
              ),
            ),
          ],
        ),
      ],
    );
  }

  Widget _hostPill() {
    return Center(
      key: const ValueKey('pill'),
      child: GestureDetector(
        onTap: expandChrome,
        child: Container(
          padding: const EdgeInsets.symmetric(horizontal: 16, vertical: 8),
          decoration: BoxDecoration(
            color: Theme.of(context).colorScheme.surfaceContainerHighest,
            borderRadius: BorderRadius.circular(20),
            border: Border.all(color: Theme.of(context).dividerColor),
          ),
          child: Row(
            mainAxisSize: MainAxisSize.min,
            children: [
              if (_isHttps) ...[
                const Icon(Icons.lock, size: 14),
                const SizedBox(width: 6),
              ],
              Text(
                _host,
                style: const TextStyle(fontWeight: FontWeight.w600),
              ),
            ],
          ),
        ),
      ),
    );
  }

  Widget _desktopFallback() {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: const [
        Icon(Icons.public, size: 48, color: Colors.white38),
        SizedBox(height: 12),
        Text(
          'WebView di Linux / Windows menyusul.',
          style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
          textAlign: TextAlign.center,
        ),
        SizedBox(height: 8),
        Text(
          'Flutter belum membundel WebView untuk Linux dan Windows, jadi '
          'tab ini sementara jadi bilah alamat saja: ketik alamat di bawah, '
          'lalu tekan ikon unduh untuk mengirimnya ke resolver, atau buka '
          'di browser desktop lewat menu titik tiga.',
          style: TextStyle(color: Colors.white70),
          textAlign: TextAlign.center,
        ),
      ],
    );
  }
}
