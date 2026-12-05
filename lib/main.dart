import 'dart:io';

import 'package:flutter/cupertino.dart';
import 'package:flutter/foundation.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_foreground_task/flutter_foreground_task.dart';
import 'package:share_plus/share_plus.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'src/ai/ai_tab.dart';
import 'src/browser/browser_tab.dart';
import 'src/browser/desktop_webview.dart';
import 'src/browser/userscript_manager.dart';
import 'src/core/download_engine.dart';
import 'src/downloads/download_manager.dart';
import 'src/downloads/downloads_view.dart';
import 'src/files/my_files_view.dart';
import 'src/media/media_player_screen.dart';
import 'src/media/media_service.dart';
import 'src/media/music_tab.dart';
import 'src/passwords/password_manager.dart';
import 'src/theme/app_theme.dart';
import 'src/tools/qr_scanner.dart';
import 'src/tools/tools_view.dart';
import 'src/ui/desktop_shell.dart';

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

Future<void> main() async {
  WidgetsFlutterBinding.ensureInitialized();
  // Engine desktop: WebView2 (Windows) / CEF (Linux). No-op di
  // Android/iOS/macOS.
  await DesktopEngines.initialize();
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
  final _downloadsKey = GlobalKey<DownloadsViewState>();
  final _manager = DownloadManager();
  final _mediaService = MediaPlayerService();
  int _historySegment = 0; // 0 Riwayat, 1 File Saya

  List<HistoryItem> _history = [];
  String _teraboxNdus = '';
  String _cobaltInstance = 'api.cobalt.tools';
  int _connections = 32;
  final _ndusCtrl = TextEditingController();
  final _cobaltCtrl = TextEditingController();
  int _lastFgPct = -1;
  int _completedCount = 0;
  int _activeDownloadCount = 0;

  @override
  void initState() {
    super.initState();
    _initForegroundService();
    _loadPrefs();
    _reloadHistory();
    _manager.load();
    _manager.addListener(_syncFgService);
    _manager.addListener(_onManagerChanged);
  }

  @override
  void dispose() {
    _manager.removeListener(_syncFgService);
    _manager.removeListener(_onManagerChanged);
    _manager.dispose();
    _mediaService.dispose();
    _ndusCtrl.dispose();
    _cobaltCtrl.dispose();
    super.dispose();
  }

  /// Badge unduhan aktif di sidebar desktop — rebuild hanya saat
  /// jumlahnya berubah (bukan tiap notifikasi progres).
  void _onManagerChanged() {
    final active = _manager.jobs
        .where((j) => j.status == DownloadStatus.downloading)
        .length;
    if (active != _activeDownloadCount) {
      setState(() => _activeDownloadCount = active);
    }
  }

  /// Sinkronkan foreground service + riwayat dengan antrean:
  /// service jalan saat ada unduhan aktif, berhenti saat antrean
  /// kosong; riwayat dimuat ulang tiap ada unduhan yang selesai.
  void _syncFgService() {
    DownloadJob? active;
    for (final j in _manager.jobs) {
      if (j.status == DownloadStatus.downloading) {
        active = j;
        break;
      }
    }
    final completed = _manager.jobs
        .where((j) => j.status == DownloadStatus.completed)
        .length;
    if (completed != _completedCount) {
      _completedCount = completed;
      _reloadHistory();
    }
    if (active == null) {
      _lastFgPct = -1;
      _stopFgService();
      return;
    }
    final pct = (active.progress * 100).round();
    _startFgService('${active.title} — $pct%');
    if (pct % 10 == 0 && pct != _lastFgPct) {
      _lastFgPct = pct;
      FlutterForegroundTask.updateService(
        notificationText:
            '${active.title} — $pct% · ${formatSpeed(active.speedBps)}',
      );
    }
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
      _manager.connections = _connections;
      _ndusCtrl.text = _teraboxNdus;
      _cobaltCtrl.text = _cobaltInstance;
    });
  }

  Future<void> _reloadHistory() async {
    final items = await loadHistory();
    if (mounted) setState(() => _history = items);
  }

  /// Dipanggil tab Browser saat pengguna menekan "Unduh link ini".
  void _downloadLinkFromBrowser(String url) {
    setState(() => _tab = 1);
    _downloadsKey.currentState?.loadLink(url);
  }

  /// Dipanggil tombol "Unduh di MDM" di halaman share Terabox.
  void _onTeraboxShare(String url) {
    setState(() => _tab = 1);
    _downloadsKey.currentState?.prefillTerabox(url);
  }

  void _openPlayer() {
    Navigator.of(context).push(
      MaterialPageRoute(
        builder: (_) => MediaPlayerScreen(service: _mediaService),
      ),
    );
  }

  void _openPasswords() {
    Navigator.of(context).push(
      MaterialPageRoute(builder: (_) => const PasswordManagerView()),
    );
  }

  void _openQrScanner() {
    Navigator.of(context).push(
      MaterialPageRoute(
        builder: (_) => QrScannerScreen(onScanned: _onQrScanned),
      ),
    );
  }

  void _openUserscripts() {
    Navigator.of(context).push(
      MaterialPageRoute(builder: (_) => const UserscriptManagerView()),
    );
  }

  /// Hasil pindai QR: URL → buka di tab Browser; teks lain → dialog
  /// dengan tombol salin.
  void _onQrScanned(String text) {
    final uri = Uri.tryParse(text.trim());
    final isUrl = uri != null &&
        (uri.scheme == 'http' || uri.scheme == 'https') &&
        uri.host.isNotEmpty;
    if (isUrl) {
      setState(() => _tab = 0);
      _browserKey.currentState?.loadUrl(text.trim());
      return;
    }
    showDialog(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Hasil pindai QR'),
        content: SelectableText(text),
        actions: [
          TextButton(
            onPressed: () {
              Clipboard.setData(ClipboardData(text: text));
              Navigator.pop(ctx);
            },
            child: const Text('Salin'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(ctx),
            child: const Text('Tutup'),
          ),
        ],
      ),
    );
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
      _manager.connections = _connections;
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
    // IndexedStack supaya state tiap tab (termasuk WebView di tab
    // Browser) tetap hidup saat ganti tab — bukan di-mount ulang.
    final content = IndexedStack(
      index: _tab,
      children: [
        BrowserTab(
          key: _browserKey,
          onDownloadLink: _downloadLinkFromBrowser,
          onTeraboxShare: _onTeraboxShare,
        ),
        DownloadsView(
          key: _downloadsKey,
          manager: _manager,
          teraboxNdus: _teraboxNdus,
          cobaltInstance: _cobaltInstance,
          onHistoryChanged: _reloadHistory,
        ),
        _historyTab(),
        MusicTab(service: _mediaService, onOpenPlayer: _openPlayer),
        const AiTab(),
        ToolsView(
          ndusCtrl: _ndusCtrl,
          cobaltCtrl: _cobaltCtrl,
          connections: _connections,
          onConnectionsChanged: (v) => setState(() => _connections = v),
          onSavePrefs: _savePrefs,
          onClearHistory: _clearHistory,
          historyCount: _history.length,
          onOpenPasswords: _openPasswords,
          onOpenQrScanner: _openQrScanner,
          onOpenUserscripts: _openUserscripts,
        ),
      ],
    );
    // Desktop (Windows/Linux): sidebar + badge unduhan aktif,
    // bukan tab bar bawah.
    if (isDesktopShell) {
      return Scaffold(
        appBar: AppBar(
          title: const Text('Mister Download Manager'),
          centerTitle: true,
        ),
        body: DesktopShell(
          selectedIndex: _tab,
          onSelect: _onTabTap,
          activeDownloads: _activeDownloadCount,
          miniPlayer: MiniPlayerBar(
            service: _mediaService,
            onTap: _openPlayer,
          ),
          child: content,
        ),
      );
    }
    return Scaffold(
      appBar: AppBar(
        title: const Text('Mister Download Manager'),
        centerTitle: true,
      ),
      body: content,
      // Bar mini pemutar di atas tab bar (muncul saat ada media diputar).
      // iOS pakai tab bar Cupertino; platform lain pakai
      // BottomNavigationBar Material yang di-tema per platform.
      bottomNavigationBar: Column(
        mainAxisSize: MainAxisSize.min,
        children: [
          MiniPlayerBar(service: _mediaService, onTap: _openPlayer),
          defaultTargetPlatform == TargetPlatform.iOS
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
                      icon: Icon(Icons.music_note),
                      label: 'Musik',
                    ),
                    BottomNavigationBarItem(
                      icon: Icon(Icons.smart_toy),
                      label: 'AI',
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
                      icon: Icon(Icons.music_note),
                      label: 'Musik',
                    ),
                    BottomNavigationBarItem(
                      icon: Icon(Icons.smart_toy),
                      label: 'AI',
                    ),
                    BottomNavigationBarItem(
                      icon: Icon(Icons.build),
                      label: 'Tools',
                    ),
                  ],
                ),
        ],
      ),
    );
  }

  Widget _historyTab() {
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 12, 16, 0),
          child: SegmentedButton<int>(
            segments: const [
              ButtonSegment(value: 0, label: Text('Riwayat')),
              ButtonSegment(value: 1, label: Text('File Saya')),
            ],
            selected: {_historySegment},
            onSelectionChanged: (s) =>
                setState(() => _historySegment = s.first),
          ),
        ),
        Expanded(
          child: _historySegment == 0
              ? _historyList()
              : MyFilesView(
                  service: _mediaService,
                  onOpenPlayer: _openPlayer,
                ),
        ),
      ],
    );
  }

  Widget _historyList() {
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
                      ? () => SharePlus.instance.share(
                          ShareParams(files: [XFile(h.path)]),
                        )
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
