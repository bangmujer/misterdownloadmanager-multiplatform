import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/cupertino.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_foreground_task/flutter_foreground_task.dart';
import 'package:share_plus/share_plus.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'src/browser/browser_tab.dart';
import 'src/core/download_engine.dart';
import 'src/core/link_resolver.dart';
import 'src/core/platform_detect.dart';
import 'src/theme/app_theme.dart';
import 'src/tools/tools_view.dart';

/// Foreground-service callback (top-level, required by the plugin).
/// The handler is intentionally idle: the download itself runs in the
/// main isolate — the service only keeps the process alive + shows
/// the notification, exactly like MDM iOS's foreground download session.
@pragma('vm:entry-point')
void downloadServiceCallback() {
  FlutterForegroundTask.setTaskHandler(_DownloadTaskHandler());
}

class _DownloadTaskHandler extends TaskHandler {
  @override
  Future<void> onStart(DateTime timestamp, TaskStarter starter) async {}

  @override
  void onRepeatEvent(DateTime timestamp) {}

  @override
  Future<void> onDestroy(DateTime timestamp, bool isTimeout) async {}

  @override
  void onReceiveData(Object data) {}
}

void main() {
  // Foreground service hanya ada di Android/iOS — di desktop (macOS /
  // Windows / Linux) unduhan jalan biasa tanpa service.
  if (Platform.isAndroid || Platform.isIOS) {
    FlutterForegroundTask.initCommunicationPort();
  }
  runApp(const MdmApp());
}

class MdmApp extends StatelessWidget {
  const MdmApp({super.key});

  @override
  Widget build(BuildContext context) {
    return MaterialApp(
      title: 'Mister Download Manager',
      debugShowCheckedModeBanner: false,
      // Tema dipilih per platform (lihat AppTheme): Android Material,
      // iOS Cupertino, macOS gaya Mac, Windows Fluent, Linux Adwaita.
      theme: AppTheme.forPlatform(defaultTargetPlatform),
      home: const HomePage(),
    );
  }
}

class HomePage extends StatefulWidget {
  const HomePage({super.key});

  @override
  State<HomePage> createState() => _HomePageState();
}

class _HomePageState extends State<HomePage> {
  int _tab = 0;
  final _browserKey = GlobalKey<BrowserTabState>();
  final _linkCtrl = TextEditingController();
  bool _busy = false;
  String? _error;
  ResolveResult? _result;
  final Map<int, double> _progress = {};
  final Map<int, bool> _downloading = {};
  CancelToken? _cancelToken;

  List<HistoryItem> _history = [];
  String _teraboxNdus = '';
  String _cobaltInstance = 'api.cobalt.tools';
  int _connections = 32;
  final _ndusCtrl = TextEditingController();
  final _cobaltCtrl = TextEditingController();
  DateTime? _dlStart;
  String _speed = '';
  int _lastFgPct = -1;

  @override
  void initState() {
    super.initState();
    _initForegroundService();
    _loadPrefs();
    _reloadHistory();
  }

  void _initForegroundService() {
    if (!Platform.isAndroid && !Platform.isIOS) return;
    FlutterForegroundTask.init(
      androidNotificationOptions: AndroidNotificationOptions(
        channelId: 'mdm_download',
        channelName: 'MDM Downloads',
        channelDescription: 'Notifikasi saat MDM mengunduh file.',
        channelImportance: NotificationChannelImportance.LOW,
        priority: NotificationPriority.LOW,
        onlyAlertOnce: true,
      ),
      iosNotificationOptions: const IOSNotificationOptions(
        showNotification: false,
        playSound: false,
      ),
      foregroundTaskOptions: ForegroundTaskOptions(
        eventAction: ForegroundTaskEventAction.repeat(5000),
        autoRunOnBoot: false,
        allowWakeLock: true,
        allowWifiLock: true,
      ),
    );
  }

  Future<void> _startFgService(String title) async {
    if (!Platform.isAndroid) return;
    if (await FlutterForegroundTask.isRunningService) return;
    await FlutterForegroundTask.startService(
      serviceId: 256,
      notificationTitle: 'MDM mengunduh',
      notificationText: title,
      callback: downloadServiceCallback,
    );
  }

  Future<void> _stopFgService() async {
    if (!Platform.isAndroid) return;
    if (await FlutterForegroundTask.isRunningService) {
      await FlutterForegroundTask.stopService();
    }
  }

  Future<void> _loadPrefs() async {
    final prefs = await SharedPreferences.getInstance();
    setState(() {
      _teraboxNdus = prefs.getString('terabox_ndus') ?? '';
      _cobaltInstance =
          prefs.getString('cobalt_instance') ?? 'api.cobalt.tools';
      _connections = prefs.getInt('connections') ?? 32;
      _ndusCtrl.text = _teraboxNdus;
      _cobaltCtrl.text = _cobaltInstance;
    });
  }

  Future<void> _reloadHistory() async {
    final items = await loadHistory();
    if (mounted) setState(() => _history = items);
  }

  Future<void> _paste() async {
    final data = await Clipboard.getData(Clipboard.kTextPlain);
    final text = data?.text ?? '';
    final url = extractUrl(text);
    if (url != null) {
      _linkCtrl.text = url;
    } else if (text.isNotEmpty) {
      _linkCtrl.text = text.trim();
    }
  }

  Future<void> _resolve() async {
    final raw = _linkCtrl.text.trim();
    if (raw.isEmpty) return;
    final url = extractUrl(raw) ?? normalizeUrl(raw);
    setState(() {
      _busy = true;
      _error = null;
      _result = null;
      _progress.clear();
      _downloading.clear();
    });
    try {
      final res = await resolveLink(
        url,
        teraboxNdus: _teraboxNdus.isEmpty ? null : _teraboxNdus,
        cobaltInstance: _cobaltInstance,
      );
      if (!mounted) return;
      setState(() => _result = res);
    } catch (e) {
      if (!mounted) return;
      setState(() => _error = e.toString().replaceFirst('Exception: ', ''));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  /// Dipanggil tab Browser saat pengguna menekan "Unduh link ini".
  void _downloadLinkFromBrowser(String url) {
    _linkCtrl.text = url;
    setState(() => _tab = 1);
    _resolve();
  }

  Future<void> _download(int index, Candidate c) async {
    setState(() {
      _downloading[index] = true;
      _progress[index] = 0;
      _dlStart = DateTime.now();
      _speed = '';
    });
    _cancelToken = CancelToken();
    var fgStarted = false;
    try {
      await _startFgService(c.title);
      fgStarted = true;
      final path = await downloadCandidate(
        c,
        platformLabel(_result!.platform),
        cancelToken: _cancelToken,
        connections: _connections,
        onProgress: (received, total) {
          if (!mounted) return;
          final now = DateTime.now();
          final elapsed = now.difference(_dlStart!).inMilliseconds;
          final speed = elapsed > 500
              ? formatSpeed((received * 1000) ~/ elapsed)
              : _speed;
          final pct = total > 0 ? (received / total * 100).round() : 0;
          if (fgStarted && pct % 10 == 0 && pct != _lastFgPct) {
            _lastFgPct = pct;
            FlutterForegroundTask.updateService(
              notificationText: '${c.title} — $pct% · $speed',
            );
          }
          setState(() {
            _progress[index] = total > 0 ? received / total : 0;
            _speed = speed;
          });
        },
      );
      if (!mounted) return;
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Tersimpan: $path')),
      );
      await _reloadHistory();
    } on DioException catch (e) {
      if (e.type == DioExceptionType.cancel) return;
      if (!mounted) return;
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(SnackBar(content: Text('Gagal: ${e.message}')));
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(SnackBar(content: Text('Gagal: $e')));
    } finally {
      _lastFgPct = -1;
      await _stopFgService();
      if (mounted) {
        setState(() {
          _downloading[index] = false;
        });
      }
    }
  }

  Future<void> _savePrefs() async {
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString('terabox_ndus', _ndusCtrl.text.trim());
    await prefs.setString('cobalt_instance', _cobaltCtrl.text.trim());
    await prefs.setInt('connections', _connections);
    setState(() {
      _teraboxNdus = _ndusCtrl.text.trim();
      _cobaltInstance = _cobaltCtrl.text.trim().isEmpty
          ? 'api.cobalt.tools'
          : _cobaltCtrl.text.trim();
    });
    if (!mounted) return;
    ScaffoldMessenger.of(
      context,
    ).showSnackBar(const SnackBar(content: Text('Pengaturan tersimpan')));
  }

  Future<void> _clearHistory() async {
    await saveHistory([]);
    await _reloadHistory();
  }

  void _onTabTap(int i) {
    setState(() => _tab = i);
    // Kembali ke tab Browser → chrome bawah balik penuh.
    if (i == 0) _browserKey.currentState?.expandChrome();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Mister Download Manager'),
        centerTitle: true,
      ),
      // IndexedStack supaya state tiap tab (termasuk WebView di tab
      // Browser) tetap hidup saat ganti tab — bukan di-mount ulang.
      body: IndexedStack(
        index: _tab,
        children: [
          BrowserTab(
            key: _browserKey,
            onDownloadLink: _downloadLinkFromBrowser,
          ),
          _downloadTab(),
          _historyTab(),
          ToolsView(
            ndusCtrl: _ndusCtrl,
            cobaltCtrl: _cobaltCtrl,
            connections: _connections,
            onConnectionsChanged: (v) =>
                setState(() => _connections = v),
            onSavePrefs: _savePrefs,
            onClearHistory: _clearHistory,
            historyCount: _history.length,
          ),
        ],
      ),
      // iOS pakai tab bar Cupertino; platform lain pakai
      // BottomNavigationBar Material yang di-tema per platform.
      bottomNavigationBar: defaultTargetPlatform == TargetPlatform.iOS
          ? CupertinoTabBar(
              currentIndex: _tab,
              onTap: _onTabTap,
              items: const [
                BottomNavigationBarItem(
                  icon: Icon(Icons.public),
                  label: 'Browser',
                ),
                BottomNavigationBarItem(
                  icon: Icon(Icons.download),
                  label: 'Unduh',
                ),
                BottomNavigationBarItem(
                  icon: Icon(Icons.history),
                  label: 'Riwayat',
                ),
                BottomNavigationBarItem(
                  icon: Icon(Icons.build),
                  label: 'Tools',
                ),
              ],
            )
          : BottomNavigationBar(
              currentIndex: _tab,
              onTap: _onTabTap,
              type: BottomNavigationBarType.fixed,
              items: const [
                BottomNavigationBarItem(
                  icon: Icon(Icons.public),
                  label: 'Browser',
                ),
                BottomNavigationBarItem(
                  icon: Icon(Icons.download),
                  label: 'Unduh',
                ),
                BottomNavigationBarItem(
                  icon: Icon(Icons.history),
                  label: 'Riwayat',
                ),
                BottomNavigationBarItem(
                  icon: Icon(Icons.build),
                  label: 'Tools',
                ),
              ],
            ),
    );
  }

  Widget _downloadTab() {
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        const Text(
          'Tempel link apa saja — MDM akan cari link finalnya, lalu ambil medianya.',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _linkCtrl,
          decoration: InputDecoration(
            hintText: 'Tempel link di sini…',
            border: const OutlineInputBorder(),
            suffixIcon: IconButton(
              icon: const Icon(Icons.paste),
              onPressed: _paste,
              tooltip: 'Tempel',
            ),
          ),
          onSubmitted: (_) => _resolve(),
        ),
        const SizedBox(height: 12),
        FilledButton.icon(
          onPressed: _busy ? null : _resolve,
          icon: _busy
              ? const SizedBox(
                  width: 16,
                  height: 16,
                  child: CircularProgressIndicator(strokeWidth: 2),
                )
              : const Icon(Icons.search),
          label: Text(_busy ? 'Mencari…' : 'Cari link final'),
        ),
        const SizedBox(height: 8),
        const Wrap(
          spacing: 6,
          runSpacing: 6,
          children: [
            Chip(label: Text('Terabox')),
            Chip(label: Text('MEGA')),
            Chip(label: Text('YouTube')),
            Chip(label: Text('Facebook')),
            Chip(label: Text('Instagram')),
            Chip(label: Text('Threads')),
            Chip(label: Text('X')),
            Chip(label: Text('TikTok')),
            Chip(label: Text('Dropbox')),
            Chip(label: Text('Google Drive')),
            Chip(label: Text('MediaFire')),
            Chip(label: Text('PixelDrain')),
            Chip(label: Text('GoFile')),
            Chip(label: Text('Short link')),
          ],
        ),
        if (_error != null) ...[
          const SizedBox(height: 16),
          Card(
            color: Colors.red.shade900,
            child: Padding(
              padding: const EdgeInsets.all(12),
              child: Text(_error!),
            ),
          ),
        ],
        if (_result != null) ...[
          const SizedBox(height: 16),
          _resultCard(_result!),
        ],
      ],
    );
  }

  Widget _resultCard(ResolveResult r) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Chip(label: Text(platformLabel(r.platform))),
                const SizedBox(width: 8),
                if (r.chain.length > 1)
                  Chip(label: Text('${r.chain.length - 1} lompatan')),
              ],
            ),
            const SizedBox(height: 8),
            const Text(
              'Link final:',
              style: TextStyle(fontWeight: FontWeight.bold),
            ),
            SelectableText(r.finalUrl),
            const SizedBox(height: 8),
            Row(
              children: [
                TextButton.icon(
                  onPressed: () {
                    Clipboard.setData(ClipboardData(text: r.finalUrl));
                    ScaffoldMessenger.of(context).showSnackBar(
                      const SnackBar(content: Text('Link final disalin')),
                    );
                  },
                  icon: const Icon(Icons.copy),
                  label: const Text('Salin'),
                ),
                TextButton.icon(
                  onPressed: () =>
                      Share.share(r.finalUrl, subject: 'MDM'),
                  icon: const Icon(Icons.share),
                  label: const Text('Bagikan'),
                ),
              ],
            ),
            if (r.note != null) ...[
              const SizedBox(height: 4),
              Text(r.note!, style: const TextStyle(color: Colors.amber)),
            ],
            if (r.candidates.isNotEmpty) ...[
              const Divider(),
              const Text(
                'Bisa diunduh:',
                style: TextStyle(fontWeight: FontWeight.bold),
              ),
              const SizedBox(height: 8),
              for (var i = 0; i < r.candidates.length; i++)
                _candidateTile(i, r.candidates[i]),
            ],
            if (r.needsTeraboxLogin)
              FilledButton(
                onPressed: () => setState(() => _tab = 3),
                child: const Text('Isi cookie Terabox di Tools'),
              ),
          ],
        ),
      ),
    );
  }

  Widget _candidateTile(int i, Candidate c) {
    final busy = _downloading[i] == true;
    final p = _progress[i] ?? 0;
    return Card(
      child: ListTile(
        title: Text(c.title, maxLines: 2, overflow: TextOverflow.ellipsis),
        subtitle: Text(
          '${c.quality} · ${c.ext.toUpperCase()}'
          '${c.size > 0 ? ' · ${formatBytes(c.size)}' : ''}'
          '${busy ? ' · ${(p * 100).toStringAsFixed(0)}% · $_speed' : ''}',
        ),
        trailing: busy
            ? IconButton(
                icon: const Icon(Icons.cancel),
                onPressed: () => _cancelToken?.cancel(),
              )
            : IconButton(
                icon: const Icon(Icons.download),
                onPressed: () => _download(i, c),
              ),
      ),
    );
  }

  Widget _historyTab() {
    if (_history.isEmpty) {
      return const Center(child: Text('Belum ada unduhan.'));
    }
    return ListView.builder(
      padding: const EdgeInsets.all(8),
      itemCount: _history.length,
      itemBuilder: (context, i) {
        final h = _history[i];
        final exists = File(h.path).existsSync();
        return Card(
          child: ListTile(
            title: Text(h.title, maxLines: 1, overflow: TextOverflow.ellipsis),
            subtitle: Text(
              '${h.platform} · ${formatBytes(h.size)} · '
              '${h.date.day}/${h.date.month}/${h.date.year} '
              '${h.date.hour}:${h.date.minute.toString().padLeft(2, '0')}'
              '${exists ? '' : ' · file sudah dihapus'}',
            ),
            trailing: Row(
              mainAxisSize: MainAxisSize.min,
              children: [
                IconButton(
                  icon: const Icon(Icons.share),
                  onPressed: exists
                      ? () => Share.shareXFiles([XFile(h.path)])
                      : null,
                ),
                IconButton(
                  icon: const Icon(Icons.delete),
                  onPressed: () async {
                    final items = List.of(_history)..removeAt(i);
                    if (exists) {
                      try {
                        await File(h.path).delete();
                      } catch (_) {}
                    }
                    await saveHistory(items);
                    await _reloadHistory();
                  },
                ),
              ],
            ),
          ),
        );
      },
    );
  }
}
