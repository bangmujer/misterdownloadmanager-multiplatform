import 'dart:io';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:path_provider/path_provider.dart';
import 'package:shared_preferences/shared_preferences.dart';

import 'browser_settings.dart';
import 'userscripts.dart';

/// Userscript tambahan (file .js impor pengguna).
class CustomUserscript {
  CustomUserscript({
    required this.id,
    required this.name,
    required this.source,
    this.enabled = true,
  });
  final String id;
  final String name;
  final String source;
  bool enabled;
}

/// Manajer userscript (singleton, dipakai tab Browser + layar UI):
/// saklar per script bawaan + script .js impor (tersimpan di folder
/// dokumen aplikasi). Ekstensi Chrome asli (.crx / folder unpacked)
/// di Windows menunggu engine WebView2 — dicatat di UI, bukan
/// dipura-pura sudah bisa.
class UserscriptManager extends ChangeNotifier {
  UserscriptManager._();
  static final UserscriptManager instance = UserscriptManager._();

  bool _loaded = false;
  final _builtinEnabled = <String, bool>{};
  List<CustomUserscript> customScripts = [];

  Future<void> load() async {
    if (_loaded) return;
    final prefs = await SharedPreferences.getInstance();
    for (final s in defaultUserscripts(const BrowserSettings())) {
      _builtinEnabled[s.id] = prefs.getBool('mdm_userscript_${s.id}') ?? true;
    }
    try {
      final dir = await _scriptsDir();
      if (await dir.exists()) {
        final files = await dir
            .list()
            .where((e) => e is File && e.path.endsWith('.js'))
            .toList();
        customScripts = [
          for (final f in files)
            CustomUserscript(
              id: 'custom_${f.path.split(Platform.pathSeparator).last}',
              name: f.path.split(Platform.pathSeparator).last,
              source: await (f as File).readAsString(),
              enabled:
                  prefs.getBool(
                    'mdm_userscript_custom_${f.path.split(Platform.pathSeparator).last}',
                  ) ??
                  true,
            ),
        ];
      }
    } catch (_) {}
    _loaded = true;
    notifyListeners();
  }

  Future<Directory> _scriptsDir() async {
    final docs = await getApplicationDocumentsDirectory();
    return Directory('${docs.path}${Platform.pathSeparator}userscripts');
  }

  bool builtinEnabled(String id) => _builtinEnabled[id] ?? true;

  Future<void> setBuiltinEnabled(String id, bool value) async {
    _builtinEnabled[id] = value;
    final prefs = await SharedPreferences.getInstance();
    await prefs.setBool('mdm_userscript_$id', value);
    notifyListeners();
  }

  Future<void> setCustomEnabled(String id, bool value) async {
    for (final s in customScripts) {
      if (s.id == id) s.enabled = value;
    }
    final prefs = await SharedPreferences.getInstance();
    await prefs.setBool('mdm_userscript_$id', value);
    notifyListeners();
  }

  /// Semua sumber JS yang aktif untuk [settings] (bawaan + impor).
  List<String> scriptsFor(BrowserSettings settings) {
    final out = <String>[];
    for (final s in defaultUserscripts(settings)) {
      if (s.enabled && builtinEnabled(s.id)) out.add(s.source(settings));
    }
    for (final c in customScripts) {
      if (c.enabled) out.add(c.source);
    }
    return out;
  }

  Future<String?> importScript() async {
    final files = await FilePicker.pickFiles(
      type: FileType.custom,
      allowedExtensions: ['js'],
    );
    final file = files.firstOrNull;
    if (file == null) return null;
    final bytes = await file.readAsBytes();
    final dir = await _scriptsDir();
    await dir.create(recursive: true);
    final name = file.name;
    await File('${dir.path}${Platform.pathSeparator}$name').writeAsBytes(
      bytes,
    );
    _loaded = false;
    await load();
    return name;
  }

  Future<void> deleteCustom(String id) async {
    final target = customScripts.where((s) => s.id == id).toList();
    for (final s in target) {
      try {
        final dir = await _scriptsDir();
        await File(
          '${dir.path}${Platform.pathSeparator}${s.name}',
        ).delete();
      } catch (_) {}
    }
    customScripts.removeWhere((s) => s.id == id);
    notifyListeners();
  }
}

/// Layar manajer userscript: saklar bawaan + impor/hapus .js.
class UserscriptManagerView extends StatefulWidget {
  const UserscriptManagerView({super.key});

  @override
  State<UserscriptManagerView> createState() => _UserscriptManagerViewState();
}

class _UserscriptManagerViewState extends State<UserscriptManagerView> {
  late final _manager = UserscriptManager.instance;
  BrowserSettings? _settings;

  @override
  void initState() {
    super.initState();
    _init();
  }

  Future<void> _init() async {
    await _manager.load();
    final settings = await BrowserSettings.load();
    if (mounted) setState(() => _settings = settings);
  }

  @override
  Widget build(BuildContext context) {
    final settings = _settings;
    final builtin = settings == null
        ? <Userscript>[]
        : defaultUserscripts(settings);
    return Scaffold(
      appBar: AppBar(title: const Text('Userscript')),
      body: ListenableBuilder(
        listenable: _manager,
        builder: (context, _) {
          return ListView(
            padding: const EdgeInsets.all(16),
            children: [
              const Text(
                'Script bawaan',
                style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
              ),
              for (final s in builtin)
                SwitchListTile(
                  title: Text(s.name),
                  subtitle: Text(s.description),
                  value: s.enabled && _manager.builtinEnabled(s.id),
                  onChanged: s.enabled
                      ? (v) => _manager.setBuiltinEnabled(s.id, v)
                      : null,
                ),
              const SizedBox(height: 16),
              const Text(
                'Script impor (.js)',
                style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
              ),
              const Text(
                'File .js yang diimpor disuntik ke setiap halaman, '
                'seperti userscript bawaan.',
                style: TextStyle(color: Colors.white70),
              ),
              for (final c in _manager.customScripts)
                SwitchListTile(
                  title: Text(c.name),
                  value: c.enabled,
                  secondary: IconButton(
                    icon: const Icon(Icons.delete),
                    onPressed: () => _manager.deleteCustom(c.id),
                  ),
                  onChanged: (v) => _manager.setCustomEnabled(c.id, v),
                ),
              if (_manager.customScripts.isEmpty)
                const Padding(
                  padding: EdgeInsets.symmetric(vertical: 8),
                  child: Text('Belum ada script impor.'),
                ),
              const SizedBox(height: 16),
              FilledButton.icon(
                onPressed: () async {
                  final name = await _manager.importScript();
                  if (!mounted) return;
                  ScaffoldMessenger.of(context).showSnackBar(
                    SnackBar(
                      content: Text(
                        name == null
                            ? 'Impor dibatalkan.'
                            : 'Script $name diimpor.',
                      ),
                    ),
                  );
                },
                icon: const Icon(Icons.file_upload),
                label: const Text('Impor file .js'),
              ),
              const SizedBox(height: 24),
              const Text(
                'Ekstensi Chrome (.crx / folder unpacked)',
                style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
              ),
              const Text(
                'Instal ekstensi Chrome asli di Windows butuh engine '
                'WebView2 — belum dipasang di app ini. Untuk sekarang, '
                'pakai userscript .js di atas (jalan di semua platform).',
                style: TextStyle(color: Colors.white70),
              ),
            ],
          );
        },
      ),
    );
  }
}
