import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:archive/archive.dart';
import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter_chromium_webview/flutter_chromium_webview.dart'
    as cef;
import 'package:flutter_markdown/flutter_markdown.dart';
import 'package:url_launcher/url_launcher.dart';
import 'package:webview_flutter/webview_flutter.dart' as wv;
import 'package:webview_windows/webview_windows.dart' as win;

import '../ai/ai_client.dart';
import '../core/download_engine.dart';
import '../downloads/muxer.dart';
import '../passwords/password_manager.dart';
import 'browser_settings.dart';
import 'desktop_bridge.dart';
import 'desktop_webview.dart';
import 'forensic_recorder.dart';
import 'forensic_store.dart';
import 'forensics.dart';
import 'lift_script.dart';
import 'save_source.dart';
import 'userscript_manager.dart';
import 'userscripts.dart';

/// Tab Browser MDM multiplatform.
///
/// Engine per platform (satu antarmuka [MdmWebController]):
/// Android / iOS / macOS → webview_flutter; Windows → WebView2;
/// Linux → CEF (flutter_chromium_webview).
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
  const BrowserTab({
    super.key,
    required this.onDownloadLink,
    this.onTeraboxShare,
  });

  final void Function(String url) onDownloadLink;

  /// Tombol "Unduh di MDM" di halaman share Terabox (v1.1.12).
  /// Bila null, URL share jatuh ke [onDownloadLink].
  final void Function(String url)? onTeraboxShare;

  @override
  State<BrowserTab> createState() => BrowserTabState();
}

class BrowserTabState extends State<BrowserTab> {
  static const _homeUrl = 'https://www.google.com';

  /// WebView didukung di Android / iOS / macOS (webview_flutter),
  /// Windows (WebView2), dan Linux (CEF).
  static bool get _webViewSupported =>
      Platform.isAndroid ||
      Platform.isIOS ||
      Platform.isMacOS ||
      Platform.isWindows ||
      Platform.isLinux;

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

  MdmWebController? _controller;
  wv.WebViewController? _flutterController;
  win.WebviewController? _winController;
  cef.ChromiumWebViewController? _cefController;
  MdmLoopbackBridge? _bridge;
  bool _winReady = false;
  final _urlCtrl = TextEditingController(text: _homeUrl);
  final _addressFocus = FocusNode();
  String _currentUrl = _homeUrl;
  bool _canGoBack = false;
  bool _canGoForward = false;
  bool _loading = false;

  /// Pengaturan browser (dimuat dari SharedPreferences).
  BrowserSettings _settings = const BrowserSettings();

  /// Log diagnostik (channel MdmLog + kejadian Dart) + media yang
  /// terdeteksi halaman (channel MdmMedia).
  final List<String> _diagLog = [];
  final List<(String, String)> _mediaItems = [];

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
    _loadSettings();
    unawaited(UserscriptManager.instance.load());
    _addressFocus.addListener(() {
      // Lagi edit alamat → bar penuh, jangan ciut; seluruh URL
      // terseleksi (pil ala Via, v1.1.10) supaya bisa langsung ketik.
      if (_addressFocus.hasFocus) {
        _setCollapsed(false);
        WidgetsBinding.instance.addPostFrameCallback((_) {
          _urlCtrl.selection = TextSelection(
            baseOffset: 0,
            extentOffset: _urlCtrl.text.length,
          );
        });
      }
    });
    if (Platform.isAndroid || Platform.isIOS || Platform.isMacOS) {
      final controller = wv.WebViewController();
      controller.setJavaScriptMode(wv.JavaScriptMode.unrestricted);
      controller.addJavaScriptChannel(
        'MdmScroll',
        onMessageReceived: (msg) => _onScrollMessage(msg.message),
      );
      controller.addJavaScriptChannel(
        'MdmLog',
        onMessageReceived: (msg) => _onLogMessage(msg.message),
      );
      controller.addJavaScriptChannel(
        'MdmMedia',
        onMessageReceived: (msg) => _onMediaMessage(msg.message),
      );
      controller.addJavaScriptChannel(
        'MdmShare',
        onMessageReceived: (msg) => _onShareMessage(msg.message),
      );
      controller.setNavigationDelegate(
        wv.NavigationDelegate(
          onPageStarted: (_) => _onPageStarted(),
          onPageFinished: (url) => unawaited(_onPageFinished(url)),
        ),
      );
      controller.loadRequest(Uri.parse(_homeUrl));
      _flutterController = controller;
      _controller = WebViewFlutterMdmController(controller);
    } else if (Platform.isWindows) {
      unawaited(_initWindows());
    } else if (Platform.isLinux) {
      unawaited(_initLinux());
    }
  }

  /// Pesan channel JS→Dart dari engine desktop (WebView2 `webMessage`
  /// / jembatan loopback CEF) — dirutekan ke handler yang sama dengan
  /// JavaScriptChannel webview_flutter.
  void _onChannelMessage(String channel, String message) {
    switch (channel) {
      case 'MdmScroll':
        _onScrollMessage(message);
      case 'MdmLog':
        _onLogMessage(message);
      case 'MdmMedia':
        _onMediaMessage(message);
      case 'MdmShare':
        _onShareMessage(message);
    }
  }

  void _onPageStarted() {
    if (mounted) setState(() => _loading = true);
  }

  Future<void> _onPageFinished(String url) async {
    _currentUrl = url;
    _urlCtrl.text = url;
    ForensicStore.instance.setHost(url);
    _lastScrollY = 0;
    _setCollapsed(false);
    final back = await _controller?.canGoBack() ?? false;
    final forward = await _controller?.canGoForward() ?? false;
    if (mounted) {
      setState(() {
        _loading = false;
        _canGoBack = back;
        _canGoForward = forward;
      });
    }
    await _controller?.runJavaScript(_scrollScript);
    await _injectPageScripts();
  }

  /// Windows: WebView2 + skrip awal (shim channel + perekam forensik +
  /// timer bypass) disuntik SEBELUM halaman dimuat.
  Future<void> _initWindows() async {
    final settings = await BrowserSettings.load();
    if (!mounted) return;
    final raw = win.WebviewController();
    final adapter = WindowsMdmController(
      raw,
      onChannelMessage: _onChannelMessage,
      onPageStarted: _onPageStarted,
      onPageFinished: (url) => unawaited(_onPageFinished(url)),
      onUrlChanged: (u) {
        if (mounted) {
          setState(() {
            _currentUrl = u;
            _urlCtrl.text = u;
          });
        }
      },
    );
    final earlyScript =
        buildDesktopShim(isWindows: true, bridgePort: 0) +
        forensicRecorderScript +
        buildTimerBypassScript(
          mode: settings.timerBypassMode.name,
          autoClickGetLink: settings.autoClickGetLink,
        );
    try {
      await adapter.initialize(earlyScript: earlyScript);
    } catch (_) {
      // WebView2 Runtime tidak ada — tab tetap menampilkan bilah
      // alamat + pengirim link (fallback di bawah).
      return;
    }
    if (!mounted) return;
    setState(() {
      _winController = raw;
      _controller = adapter;
      _winReady = true;
    });
    await adapter.loadUrl(_homeUrl);
  }

  /// Linux: CEF + jembatan loopback untuk channel JS→Dart.
  Future<void> _initLinux() async {
    final bridge = MdmLoopbackBridge();
    bridge.onMessage = _onChannelMessage;
    await bridge.start();
    if (!mounted) return;
    final cefController = cef.ChromiumWebViewController(
      initialUrl: _homeUrl,
      profileName: 'mdm',
      mediaPlaybackRequiresUserGesture: false,
    );
    final adapter = LinuxMdmController(
      cefController,
      onChannelMessage: _onChannelMessage,
      onPageStarted: _onPageStarted,
      onPageFinished: (url) => unawaited(_onPageFinished(url)),
      onUrlChanged: (u) {
        if (mounted) {
          setState(() {
            _currentUrl = u;
            _urlCtrl.text = u;
          });
        }
      },
      onEarlyInject: () {
        // CEF tidak punya API document-created: suntik shim + perekam
        // seawal mungkin saat navigasi mulai (fetch awal halaman bisa
        // lolos dari rekaman — lihat LIMITATIONS.md).
        unawaited(
          _controller?.runJavaScript(
            buildDesktopShim(isWindows: false, bridgePort: bridge.port) +
                forensicRecorderScript,
          ),
        );
      },
    );
    setState(() {
      _bridge = bridge;
      _cefController = cefController;
      _controller = adapter;
    });
  }

  Widget _buildWebView() {
    if (Platform.isAndroid || Platform.isIOS || Platform.isMacOS) {
      if (_flutterController == null) {
        return const Center(child: CircularProgressIndicator());
      }
      return Stack(
        children: [
          wv.WebViewWidget(controller: _flutterController!),
          _floatingButtons(),
        ],
      );
    }
    if (Platform.isWindows) {
      if (!_winReady || _winController == null) {
        return const Center(child: Text('Menyiapkan WebView2…'));
      }
      return Stack(
        children: [
          win.Webview(_winController!),
          _floatingButtons(),
        ],
      );
    }
    if (Platform.isLinux) {
      if (_cefController == null) {
        return const Center(child: Text('Menyiapkan CEF…'));
      }
      return Stack(
        children: [
          cef.ChromiumWebView(controller: _cefController!),
          _floatingButtons(),
        ],
      );
    }
    return const Center(
      child: Text('Browser tidak didukung di platform ini.'),
    );
  }

  @override
  void dispose() {
    _controller?.dispose();
    unawaited(_bridge?.stop());
    _urlCtrl.dispose();
    _addressFocus.dispose();
    super.dispose();
  }

  /// Dipanggil HomePage saat pengguna kembali ke tab Browser.
  void expandChrome() => _setCollapsed(false);

  void _setCollapsed(bool value) {
    if (_collapsed == value) return;
    if (mounted) setState(() => _collapsed = value);
    _applyLiftHeight();
  }

  Future<void> _loadSettings() async {
    final s = await BrowserSettings.load();
    if (mounted) setState(() => _settings = s);
  }

  /// Tinggi chrome bawah saat ini (64 penuh / 44 pil) — dipakai
  /// sebagai tinggi lift skrip halaman.
  double get _chromeHeightPx => _collapsed ? 44 : 64;

  void _log(String line) {
    if (!_settings.diagnosticLog || !mounted) return;
    final now = DateTime.now();
    final hh = now.hour.toString().padLeft(2, '0');
    final mm = now.minute.toString().padLeft(2, '0');
    setState(() {
      _diagLog.insert(0, '$hh:$mm $line');
      if (_diagLog.length > 100) _diagLog.removeRange(100, _diagLog.length);
    });
  }

  void _onLogMessage(String message) {
    // Pesan perekam forensik (JSON dengan mdmForensic: true) masuk ke
    // store forensik; sisanya ke log diagnostik seperti biasa.
    try {
      final decoded = jsonDecode(message);
      if (decoded is Map<String, dynamic> &&
          decoded['mdmForensic'] == true) {
        ForensicStore.instance.record(decoded);
        return;
      }
    } catch (_) {}
    _log(message);
  }

  void _onMediaMessage(String message) {
    try {
      final data = jsonDecode(message) as Map<String, dynamic>;
      final type = data['type']?.toString() ?? 'media';
      final url = data['url']?.toString() ?? '';
      if (url.isEmpty || !mounted) return;
      if (_mediaItems.any((e) => e.$2 == url)) return;
      setState(() => _mediaItems.add((type, url)));
    } catch (_) {}
  }

  /// Panel AI browser: tanya tentang halaman ini. Teks halaman
  /// diambil dari WebView (dipotong 4000 karakter) sebagai konteks;
  /// AI tidak melihat halaman — hanya teks ini + pertanyaan.
  Future<void> _askAiAboutPage() async {
    String pageText = '';
    try {
      final result = await _controller?.runJavaScriptReturningResult(
        "document.body ? document.body.innerText.slice(0, 4000) : ''",
      );
      pageText = result?.toString() ?? '';
    } catch (_) {}
    if (!mounted) return;
    final questionCtrl = TextEditingController();
    String? answer;
    bool busy = false;
    await showModalBottomSheet(
      context: context,
      isScrollControlled: true,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setSheet) => Padding(
          padding: EdgeInsets.only(
            left: 16,
            right: 16,
            top: 16,
            bottom: MediaQuery.of(ctx).viewInsets.bottom + 16,
          ),
          child: SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              crossAxisAlignment: CrossAxisAlignment.start,
              children: [
                const Text(
                  'Tanya AI tentang halaman ini',
                  style: TextStyle(fontSize: 16, fontWeight: FontWeight.bold),
                ),
                const SizedBox(height: 4),
                Text(
                  _currentUrl,
                  maxLines: 2,
                  overflow: TextOverflow.ellipsis,
                  style: const TextStyle(color: Colors.white70),
                ),
                const SizedBox(height: 12),
                TextField(
                  controller: questionCtrl,
                  decoration: const InputDecoration(
                    hintText: 'Mis. ringkas halaman ini…',
                    border: OutlineInputBorder(),
                  ),
                  minLines: 1,
                  maxLines: 4,
                ),
                const SizedBox(height: 12),
                if (busy)
                  const Center(child: CircularProgressIndicator())
                else if (answer != null)
                  MarkdownBody(data: answer!, shrinkWrap: true)
                else if (pageText.isEmpty)
                  const Text(
                    'Teks halaman tidak terbaca (halaman kosong atau '
                    'belum selesai dimuat).',
                  ),
                const SizedBox(height: 12),
                Row(
                  mainAxisAlignment: MainAxisAlignment.end,
                  children: [
                    TextButton(
                      onPressed: () => Navigator.pop(ctx),
                      child: const Text('Tutup'),
                    ),
                    FilledButton(
                      onPressed: busy
                          ? null
                          : () async {
                              final q = questionCtrl.text.trim();
                              if (q.isEmpty) return;
                              setSheet(() => busy = true);
                              try {
                                final settings = await AiSettings.load();
                                final client = AiClient(settings);
                                if (!client.configured) {
                                  setSheet(() {
                                    busy = false;
                                    answer =
                                        'Kunci API belum diisi. Buka tab AI → '
                                        'Pengaturan, isi base URL + kunci API.';
                                  });
                                  return;
                                }
                                final result = await client.chat(
                                  [AiMessage(role: 'user', content: q)],
                                  systemPrompt:
                                      'Jawab berdasarkan teks halaman berikut. '
                                      'Bila jawabannya tidak ada di teks, '
                                      'katakan begitu.\n\n$pageText',
                                );
                                setSheet(() {
                                  busy = false;
                                  answer = result.text;
                                });
                              } catch (e) {
                                setSheet(() {
                                  busy = false;
                                  answer =
                                      'Gagal: ${e.toString().replaceFirst('Exception: ', '')}';
                                });
                              }
                            },
                      child: const Text('Tanya'),
                    ),
                  ],
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }
  /// kirim URL halaman ke tampilan Terabox (prefill) bila tersedia,
  /// kalau tidak ke resolver tab Unduh.
  /// Isi kata sandi tersimpan untuk host halaman ini.
  Future<void> _fillPassword() async {
    final host = Uri.tryParse(_currentUrl)?.host ?? '';
    if (host.isEmpty) return;
    final entries = await PasswordStore.forHost(host);
    if (!mounted) return;
    if (entries.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Tidak ada kata sandi untuk $host.')),
      );
      return;
    }
    PasswordEntry entry = entries.first;
    if (entries.length > 1) {
      final picked = await showDialog<PasswordEntry>(
        context: context,
        builder: (ctx) => SimpleDialog(
          title: Text('Pilih akun — $host'),
          children: [
            for (final e in entries)
              SimpleDialogOption(
                child: Text(e.username),
                onPressed: () => Navigator.pop(ctx, e),
              ),
          ],
        ),
      );
      if (picked == null) return;
      entry = picked;
    }
    try {
      final result = await _controller?.runJavaScriptReturningResult(
        buildAutofillScript(entry),
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            result.toString() == 'filled'
                ? 'Kata sandi diisi.'
                : 'Tidak ada kolom kata sandi di halaman ini.',
          ),
        ),
      );
    } catch (_) {}
  }

  void _snack(String message) {
    if (!mounted) return;
    ScaffoldMessenger.of(
      context,
    ).showSnackBar(SnackBar(content: Text(message)));
  }

  List<String> _parseJsStringList(String raw) {
    try {
      var s = raw;
      if (s.startsWith('"') && s.endsWith('"')) {
        s = s.substring(1, s.length - 1).replaceAll(r'\"', '"');
      }
      final decoded = jsonDecode(s);
      if (decoded is List) return decoded.map((e) => e.toString()).toList();
    } catch (_) {}
    return [];
  }

  /// Unduh video yang sedang diputar (power tool, port iOS).
  /// URL langsung (.mp4/dll) → kirim ke tab Unduh; HLS (.m3u8) →
  /// unduh segmen lalu gabung via ffmpeg bila ada, kalau tidak
  /// simpan playlist + segmen mentah di folder.
  Future<void> _downloadPlayingVideo() async {
    if (_mediaItems.isEmpty) {
      _snack('Belum ada video yang terdeteksi di halaman ini.');
      return;
    }
    final url = _mediaItems.last.$2;
    if (url.toLowerCase().contains('.m3u8')) {
      await _downloadHls(url);
      return;
    }
    widget.onDownloadLink(url);
  }

  Future<void> _downloadHls(String playlistUrl) async {
    try {
      final dir = await downloadDir();
      final host = _host.isEmpty ? 'video' : _host;
      final folder = Directory(
        '${dir.path}${Platform.pathSeparator}$host-hls',
      );
      await folder.create(recursive: true);
      final dio = Dio();
      final playlist = await dio.get<String>(
        playlistUrl,
        options: Options(
          responseType: ResponseType.plain,
          receiveTimeout: const Duration(seconds: 30),
        ),
      );
      final text = playlist.data ?? '';
      final playlistFile = File(
        '${folder.path}${Platform.pathSeparator}playlist.m3u8',
      );
      await playlistFile.writeAsString(text);
      final base = Uri.parse(playlistUrl);
      final segments = <String>{};
      for (final line in text.split('\n')) {
        final t = line.trim();
        if (t.isEmpty || t.startsWith('#')) continue;
        segments.add(t);
      }
      var downloaded = 0;
      for (final seg in segments.take(500)) {
        try {
          final uri = base.resolveUri(Uri.parse(seg));
          final rel = uri.pathSegments.join('/');
          if (rel.isEmpty || rel.contains('..')) continue;
          final target = File(
            '${folder.path}${Platform.pathSeparator}$rel',
          );
          await target.parent.create(recursive: true);
          final res = await dio.get<List<int>>(
            uri.toString(),
            options: Options(
              responseType: ResponseType.bytes,
              receiveTimeout: const Duration(seconds: 20),
            ),
          );
          await target.writeAsBytes(res.data ?? []);
          downloaded++;
        } catch (_) {}
      }
      if (await Muxer.ffmpegAvailable) {
        final out = '${folder.path}${Platform.pathSeparator}$host.mp4';
        final r = await Process.run(
          'ffmpeg',
          ['-y', '-i', playlistFile.path, '-c', 'copy', out],
        );
        if (r.exitCode == 0) {
          _snack('Video tersimpan: $out ($downloaded segmen).');
          return;
        }
      }
      _snack(
        'ffmpeg tidak tersedia — playlist + $downloaded segmen mentah '
        'tersimpan di: ${folder.path}',
      );
    } catch (e) {
      _snack('Gagal mengunduh video: $e');
    }
  }

  /// Unduh semua gambar di halaman jadi satu ZIP (maks 100 gambar,
  /// total maks 100 MB).
  Future<void> _downloadAllImages() async {
    try {
      final raw = await _controller?.runJavaScriptReturningResult(
        "JSON.stringify(Array.from(document.images)"
        ".map(i => i.currentSrc || i.src).filter(Boolean))",
      );
      final urls = _parseJsStringList(raw?.toString() ?? '')
          .where((u) => u.startsWith('http'))
          .toSet()
          .take(100)
          .toList();
      if (urls.isEmpty) {
        _snack('Tidak ada gambar di halaman ini.');
        return;
      }
      final dir = await downloadDir();
      final dio = Dio();
      final archive = Archive();
      var bytes = 0;
      var n = 0;
      for (final u in urls) {
        try {
          final res = await dio.get<List<int>>(
            u,
            options: Options(
              responseType: ResponseType.bytes,
              receiveTimeout: const Duration(seconds: 15),
            ),
          );
          final data = res.data ?? [];
          if (data.isEmpty || bytes + data.length > 100 * 1024 * 1024) {
            continue;
          }
          var name =
              Uri.tryParse(u)?.pathSegments.lastOrNull ?? 'img_$n';
          if (name.isEmpty) name = 'img_$n';
          archive.addFile(ArchiveFile(name, data.length, data));
          bytes += data.length;
          n++;
        } catch (_) {}
      }
      if (n == 0) {
        _snack('Semua gambar gagal diunduh.');
        return;
      }
      final zipPath =
          '${dir.path}${Platform.pathSeparator}'
          '${_host.isEmpty ? 'gambar' : _host}-gambar.zip';
      await File(zipPath).writeAsBytes(ZipEncoder().encode(archive));
      _snack('$n gambar tersimpan: $zipPath');
    } catch (e) {
      _snack('Gagal mengunduh gambar: $e');
    }
  }

  /// Ekspor sesi: URL aktif + riwayat + cookie jadi satu JSON.
  Future<void> _exportSession() async {
    try {
      final dir = await downloadDir();
      final history = await loadHistory();
      final cookies = <Map<String, String>>[];
      final uri = Uri.tryParse(_currentUrl);
      if (uri != null) {
        for (final c in await _controller?.getCookies(uri) ?? []) {
          cookies.add({'name': c.name, 'value': c.value});
        }
      }
      final data = {
        'url': _currentUrl,
        'exportedAt': DateTime.now().toIso8601String(),
        'history': [for (final h in history) h.toJson()],
        'cookies': cookies,
      };
      final path =
          '${dir.path}${Platform.pathSeparator}mdm-sesi.json';
      await File(path).writeAsString(jsonEncode(data));
      _snack('Sesi tersimpan: $path');
    } catch (e) {
      _snack('Gagal mengekspor sesi: $e');
    }
  }

  /// Simpan salinan offline lengkap halaman (Unduh Source Web v1.0.94):
  /// DOM hidup + resource → folder + ZIP di folder unduhan.
  Future<void> _saveOfflinePage() async {
    final c = _controller;
    if (c == null) return;
    showDialog<void>(
      context: context,
      barrierDismissible: false,
      builder: (_) => const AlertDialog(
        content: Row(
          children: [
            CircularProgressIndicator(),
            SizedBox(width: 16),
            Expanded(child: Text('Mengunduh salinan offline…')),
          ],
        ),
      ),
    );
    try {
      final raw = await c.runJavaScriptReturningResult(collectOfflinePageJs);
      final decoded = jsonDecode(raw.toString()) as Map<String, dynamic>;
      final html = decoded['html']?.toString() ?? '';
      final resources = (decoded['resources'] as List<dynamic>? ?? [])
          .map((e) => e.toString())
          .toList();
      if (html.isEmpty) throw StateError('Halaman kosong.');
      final dir = await downloadDir();
      final result = await saveOfflinePage(
        html: html,
        resources: resources,
        pageUri: Uri.parse(_currentUrl),
        downloadDir: dir,
      );
      if (!mounted) return;
      Navigator.of(context).pop();
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(
          content: Text(
            'Salinan offline tersimpan: ${result.files} berkas, '
            '${result.skipped} dilewati. ZIP: ${result.zipPath}',
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      Navigator.of(context).pop();
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Gagal menyimpan salinan offline: $e')),
      );
    }
  }

  /// Simpan source HTML halaman (Unduh Source Web) ke folder unduhan.
  Future<void> _savePageSource() async {
    try {
      final html = await _controller?.runJavaScriptReturningResult(
        'document.documentElement.outerHTML',
      );
      final text = html?.toString() ?? '';
      if (text.isEmpty) return;
      final dir = await downloadDir();
      final host = _host.isEmpty ? 'halaman' : _host;
      var path = '${dir.path}${Platform.pathSeparator}$host-source.html';
      var n = 1;
      while (await File(path).exists()) {
        n++;
        path = '${dir.path}${Platform.pathSeparator}$host-source ($n).html';
      }
      await File(path).writeAsString(text);
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Source tersimpan: $path')),
      );
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(SnackBar(content: Text('Gagal menyimpan source: $e')));
    }
  }

  void _onShareMessage(String message) {
    try {
      final data = jsonDecode(message) as Map<String, dynamic>;
      final url = data['url']?.toString() ?? '';
      if (url.isEmpty) return;
      if (widget.onTeraboxShare != null) {
        widget.onTeraboxShare!(url);
      } else {
        widget.onDownloadLink(url);
      }
    } catch (_) {}
  }

  /// Jalankan skrip lift + userscript aktif + detektor media di halaman.
  Future<void> _injectPageScripts() async {
    final c = _controller;
    if (c == null) return;
    try {
      var count = 0;
      if (_settings.liftEnabled) {
        await c.runJavaScript(
          buildLiftScript(chromeHeightPx: _chromeHeightPx),
        );
        count++;
      }
      for (final source in UserscriptManager.instance.scriptsFor(_settings)) {
        await c.runJavaScript(source);
        count++;
      }
      await c.runJavaScript(mediaDetectorScript);
      // Perekam forensik (observasi saja — fetch/XHR/WS/crypto/EME).
      await c.runJavaScript(forensicRecorderScript);
      _log('Skrip disuntik: lift + $count userscript — $_currentUrl');
    } catch (_) {}
  }

  /// Chrome berubah (ciut/pulih) → terapkan ulang tinggi lift.
  Future<void> _applyLiftHeight() async {
    final c = _controller;
    if (c == null || !_settings.liftEnabled) return;
    try {
      await c.runJavaScript(
        'if (window.__mdmLift) window.__mdmLift('
        '${_chromeHeightPx.toStringAsFixed(0)});',
      );
    } catch (_) {}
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
    _controller?.loadUrl(uri.toString());
    FocusScope.of(context).unfocus();
  }

  /// Muat URL dari luar (mis. hasil pindai QR).
  void loadUrl(String url) {
    _urlCtrl.text = url;
    _currentUrl = url;
    _setCollapsed(false);
    final uri = Uri.tryParse(url);
    if (uri != null) _controller?.loadUrl(uri.toString());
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
          child: _buildWebView(),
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
            } else if (value == 'settings') {
              _showBrowserSettings();
            } else if (value == 'ask-ai') {
              _askAiAboutPage();
            } else if (value == 'fill-password') {
              _fillPassword();
            } else if (value == 'forensics') {
              showForensicsSheet(context, _controller, _currentUrl);
            } else if (value == 'save-source') {
              _savePageSource();
            } else if (value == 'save-offline') {
              _saveOfflinePage();
            } else if (value == 'download-playing-video') {
              _downloadPlayingVideo();
            } else if (value == 'download-all-images') {
              _downloadAllImages();
            } else if (value == 'export-session') {
              _exportSession();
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
            PopupMenuItem(
              value: 'ask-ai',
              child: ListTile(
                leading: Icon(Icons.smart_toy),
                title: Text('Tanya AI tentang halaman ini'),
              ),
            ),
            PopupMenuItem(
              value: 'fill-password',
              child: ListTile(
                leading: Icon(Icons.key),
                title: Text('Isi kata sandi'),
              ),
            ),
            PopupMenuItem(
              value: 'forensics',
              child: ListTile(
                leading: Icon(Icons.search),
                title: Text('Forensik web'),
              ),
            ),
            PopupMenuItem(
              value: 'save-source',
              child: ListTile(
                leading: Icon(Icons.code),
                title: Text('Simpan source halaman'),
              ),
            ),
            PopupMenuItem(
              value: 'save-offline',
              child: ListTile(
                leading: Icon(Icons.archive),
                title: Text('Simpan halaman offline (ZIP)'),
              ),
            ),
            PopupMenuItem(
              value: 'download-playing-video',
              child: ListTile(
                leading: Icon(Icons.video_library),
                title: Text('Unduh video yang diputar'),
              ),
            ),
            PopupMenuItem(
              value: 'download-all-images',
              child: ListTile(
                leading: Icon(Icons.image),
                title: Text('Unduh semua gambar (ZIP)'),
              ),
            ),
            PopupMenuItem(
              value: 'export-session',
              child: ListTile(
                leading: Icon(Icons.save),
                title: Text('Ekspor sesi (JSON)'),
              ),
            ),
            PopupMenuItem(
              value: 'settings',
              child: ListTile(
                leading: Icon(Icons.settings),
                title: Text('Pengaturan browser'),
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

  /// Tombol melayang DevTools + media (port v1.1.8): ikut hilang saat
  /// chrome ciut (fade + scale 0.8), balik saat chrome pulih.
  Widget _floatingButtons() {
    return Positioned(
      right: 12,
      bottom: 12,
      child: AnimatedOpacity(
        opacity: _collapsed ? 0 : 1,
        duration: const Duration(milliseconds: 250),
        child: AnimatedScale(
          scale: _collapsed ? 0.8 : 1,
          duration: const Duration(milliseconds: 250),
          child: IgnorePointer(
            ignoring: _collapsed,
            child: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                FloatingActionButton.small(
                  heroTag: 'devtools',
                  onPressed: _showDevTools,
                  tooltip: 'DevTools',
                  child: const Icon(Icons.code),
                ),
                const SizedBox(width: 8),
                FloatingActionButton.small(
                  heroTag: 'media',
                  onPressed: _showMediaPanel,
                  tooltip: 'Media di halaman',
                  child: const Icon(Icons.movie),
                ),
              ],
            ),
          ),
        ),
      ),
    );
  }

  void _showDevTools() {
    showModalBottomSheet(
      context: context,
      isScrollControlled: true,
      builder: (context) => DraggableScrollableSheet(
        expand: false,
        initialChildSize: 0.6,
        minChildSize: 0.4,
        maxChildSize: 0.9,
        builder: (context, scrollCtrl) => Column(
          children: [
            Padding(
              padding: const EdgeInsets.fromLTRB(16, 12, 16, 4),
              child: Row(
                children: [
                  const Text(
                    'DevTools',
                    style: TextStyle(
                      fontSize: 18,
                      fontWeight: FontWeight.bold,
                    ),
                  ),
                  const Spacer(),
                  TextButton.icon(
                    onPressed: () {
                      _injectPageScripts();
                      ScaffoldMessenger.of(context).showSnackBar(
                        const SnackBar(
                          content: Text('Skrip lift + userscript dimuat ulang'),
                        ),
                      );
                    },
                    icon: const Icon(Icons.refresh, size: 18),
                    label: const Text('Muat ulang skrip'),
                  ),
                  TextButton.icon(
                    onPressed: () {
                      setState(_diagLog.clear);
                      Navigator.of(context).pop();
                    },
                    icon: const Icon(Icons.delete, size: 18),
                    label: const Text('Bersihkan log'),
                  ),
                ],
              ),
            ),
            Padding(
              padding: const EdgeInsets.symmetric(horizontal: 16),
              child: Row(
                children: [
                  Expanded(
                    child: Text(
                      _currentUrl,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                      style: const TextStyle(color: Colors.white70),
                    ),
                  ),
                  TextButton(
                    onPressed: () {
                      Navigator.of(context).pop();
                      _showBrowserSettings();
                    },
                    child: const Text('Pengaturan browser'),
                  ),
                ],
              ),
            ),
            const Divider(),
            Expanded(
              child: _diagLog.isEmpty
                  ? const Center(
                      child: Text(
                        'Log diagnostik kosong.\nNyalakan "Log diagnostik" '
                        'di Pengaturan browser.',
                        textAlign: TextAlign.center,
                      ),
                    )
                  : ListView.builder(
                      controller: scrollCtrl,
                      itemCount: _diagLog.length,
                      itemBuilder: (context, i) => ListTile(
                        dense: true,
                        title: Text(
                          _diagLog[i],
                          style: const TextStyle(fontSize: 13),
                        ),
                      ),
                    ),
            ),
          ],
        ),
      ),
    );
  }

  void _showMediaPanel() {
    showModalBottomSheet(
      context: context,
      isScrollControlled: true,
      builder: (context) => DraggableScrollableSheet(
        expand: false,
        initialChildSize: 0.6,
        minChildSize: 0.4,
        maxChildSize: 0.9,
        builder: (context, scrollCtrl) => Column(
          children: [
            const Padding(
              padding: EdgeInsets.fromLTRB(16, 12, 16, 4),
              child: Row(
                children: [
                  Text(
                    'Media di halaman',
                    style: TextStyle(
                      fontSize: 18,
                      fontWeight: FontWeight.bold,
                    ),
                  ),
                ],
              ),
            ),
            const Divider(),
            Expanded(
              child: _mediaItems.isEmpty
                  ? const Center(
                      child: Text(
                        'Belum ada media terdeteksi di halaman ini.',
                        textAlign: TextAlign.center,
                      ),
                    )
                  : ListView.builder(
                      controller: scrollCtrl,
                      itemCount: _mediaItems.length,
                      itemBuilder: (context, i) {
                        final (type, url) = _mediaItems[i];
                        return ListTile(
                          leading: Icon(
                            type == 'link'
                                ? Icons.link
                                : Icons.play_circle,
                          ),
                          title: Text(
                            url,
                            maxLines: 2,
                            overflow: TextOverflow.ellipsis,
                            style: const TextStyle(fontSize: 13),
                          ),
                          subtitle: Text(type),
                          trailing: IconButton(
                            icon: const Icon(Icons.download),
                            tooltip: 'Unduh media ini',
                            onPressed: () {
                              Navigator.of(context).pop();
                              widget.onDownloadLink(url);
                            },
                          ),
                        );
                      },
                    ),
            ),
          ],
        ),
      ),
    );
  }

  void _showBrowserSettings() {
    var draft = _settings;
    showDialog(
      context: context,
      builder: (context) => StatefulBuilder(
        builder: (context, setDialogState) {
          Future<void> update(BrowserSettings next) async {
            draft = next;
            setDialogState(() {});
            await next.save();
            if (mounted) setState(() => _settings = next);
            _injectPageScripts();
          }

          return AlertDialog(
            title: const Text('Pengaturan browser'),
            content: SingleChildScrollView(
              child: Column(
                mainAxisSize: MainAxisSize.min,
                children: [
                  SwitchListTile(
                    title: const Text('Buka galeri saat pilih foto'),
                    subtitle: const Text(
                      'Input file dibuka sebagai galeri, bukan kamera.',
                    ),
                    value: draft.galleryUnlock,
                    onChanged: (v) =>
                        update(draft.copyWith(galleryUnlock: v)),
                  ),
                  SwitchListTile(
                    title: const Text('Kompres foto sebelum dikirim'),
                    subtitle: const Text(
                      'Foto dikecilkan ke JPEG ±1600px, EXIF/lokasi dibuang.',
                    ),
                    value: draft.compressPhotos,
                    onChanged: (v) =>
                        update(draft.copyWith(compressPhotos: v)),
                  ),
                  SwitchListTile(
                    title: const Text('AdBlock'),
                    subtitle: const Text(
                      'Sembunyikan elemen iklan di halaman.',
                    ),
                    value: draft.adBlock,
                    onChanged: (v) => update(draft.copyWith(adBlock: v)),
                  ),
                  SwitchListTile(
                    title: const Text('Lewati Timer'),
                    subtitle: const Text(
                      'Lewati hitung mundur di halaman pemendek link.',
                    ),
                    value: draft.timerBypass,
                    onChanged: (v) =>
                        update(draft.copyWith(timerBypass: v)),
                  ),
                  if (draft.timerBypass) ...[
                    ListTile(
                      title: const Text('Mode Lewati Timer'),
                      subtitle: Text(draft.timerBypassMode.label),
                      trailing: DropdownButton<TimerBypassMode>(
                        value: draft.timerBypassMode,
                        items: TimerBypassMode.values
                            .map(
                              (m) => DropdownMenuItem(
                                value: m,
                                child: Text(m.label),
                              ),
                            )
                            .toList(),
                        onChanged: (m) {
                          if (m != null) {
                            update(draft.copyWith(timerBypassMode: m));
                          }
                        },
                      ),
                    ),
                    SwitchListTile(
                      title: const Text('Otomatis klik Get Link'),
                      subtitle: const Text(
                        'Setelah timer selesai, tombol Get Link diketuk '
                        'otomatis (sekali per halaman, max 60 detik). '
                        'Mati = ketuk sendiri.',
                      ),
                      value: draft.autoClickGetLink,
                      onChanged: (v) =>
                          update(draft.copyWith(autoClickGetLink: v)),
                    ),
                  ],
                  SwitchListTile(
                    title: const Text('Lift chrome'),
                    subtitle: const Text(
                      'Angkat bilah/dialog bawah di atas chrome browser.',
                    ),
                    value: draft.liftEnabled,
                    onChanged: (v) =>
                        update(draft.copyWith(liftEnabled: v)),
                  ),
                  SwitchListTile(
                    title: const Text('Log diagnostik'),
                    subtitle: const Text(
                      'Catat kejadian skrip ke panel DevTools.',
                    ),
                    value: draft.diagnosticLog,
                    onChanged: (v) =>
                        update(draft.copyWith(diagnosticLog: v)),
                  ),
                  SwitchListTile(
                    title: const Text('AI di browser'),
                    subtitle: const Text(
                      'Ringkas / tanya soal halaman aktif.',
                    ),
                    value: draft.browserAi,
                    onChanged: (v) => update(draft.copyWith(browserAi: v)),
                  ),
                ],
              ),
            ),
            actions: [
              TextButton(
                onPressed: () => Navigator.of(context).pop(),
                child: const Text('Tutup'),
              ),
            ],
          );
        },
      ),
    );
  }

}
