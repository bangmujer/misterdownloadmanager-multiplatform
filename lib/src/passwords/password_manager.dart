import 'dart:convert';
import 'dart:math';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';

const _secure = FlutterSecureStorage();
const _key = 'mdm_passwords_v1';

class PasswordEntry {
  PasswordEntry({
    required this.id,
    required this.site,
    required this.username,
    required this.password,
  });
  final String id;
  final String site;
  final String username;
  final String password;

  Map<String, dynamic> toJson() => {
        'id': id,
        'site': site,
        'username': username,
        'password': password,
      };

  factory PasswordEntry.fromJson(Map<String, dynamic> j) => PasswordEntry(
        id: j['id'] as String? ?? '',
        site: j['site'] as String? ?? '',
        username: j['username'] as String? ?? '',
        password: j['password'] as String? ?? '',
      );
}

class PasswordStore {
  static Future<List<PasswordEntry>> load() async {
    try {
      final raw = await _secure.read(key: _key);
      if (raw == null || raw.isEmpty) return [];
      final list = jsonDecode(raw) as List;
      return list
          .map((e) => PasswordEntry.fromJson(e as Map<String, dynamic>))
          .toList();
    } catch (_) {
      return [];
    }
  }

  static Future<void> save(List<PasswordEntry> entries) async {
    await _secure.write(
      key: _key,
      value: jsonEncode(entries.map((e) => e.toJson()).toList()),
    );
  }

  static Future<List<PasswordEntry>> forHost(String host) async {
    final all = await load();
    final h = host.toLowerCase();
    return all.where((e) => e.site.toLowerCase() == h).toList();
  }
}

/// Buat kata sandi acak 16 karakter (huruf + angka + simbol).
String generatePassword({int length = 16}) {
  const lower = 'abcdefghijklmnopqrstuvwxyz';
  const upper = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ';
  const digits = '0123456789';
  const symbols = r'!@#$%^&*';
  const all = lower + upper + digits + symbols;
  final rnd = Random.secure();
  // Jamin tiap kelas muncul minimal sekali. Sebelumnya tiap karakter
  // dipilih acak murni dari gabungan — kata sandi 16 karakter bisa
  // tidak mengandung satu pun digit (peluang ~8%), dan tes "mixed
  // chars" gagal sesekali di CI (run #66). Posisi karakter jaminan
  // diacak supaya tidak selalu di depan.
  final chars = <String>[
    lower[rnd.nextInt(lower.length)],
    upper[rnd.nextInt(upper.length)],
    digits[rnd.nextInt(digits.length)],
    symbols[rnd.nextInt(symbols.length)],
  ];
  final n = length < chars.length ? chars.length : length;
  for (var i = chars.length; i < n; i++) {
    chars.add(all[rnd.nextInt(all.length)]);
  }
  for (var i = chars.length - 1; i > 0; i--) {
    final j = rnd.nextInt(i + 1);
    final tmp = chars[i];
    chars[i] = chars[j];
    chars[j] = tmp;
  }
  return chars.join();
}

/// Script isi-otomatis untuk halaman web: isi kolom kata sandi +
/// kolom nama pengguna di depannya dengan kredensial tersimpan.
/// Nilai disisipkan sebagai string JSON (aman dari kutip).
String buildAutofillScript(PasswordEntry entry) {
  final user = jsonEncode(entry.username);
  final pass = jsonEncode(entry.password);
  return '''
(function() {
  var pw = document.querySelector('input[type="password"]');
  if (!pw) return 'no-password-field';
  var form = pw.form || pw.closest('form') || document;
  var user = form.querySelector('input[type="email"], input[type="text"], input[name*="user" i], input[name*="email" i]');
  if (user) {
    user.focus();
    user.value = $user;
    user.dispatchEvent(new Event('input', {bubbles: true}));
    user.dispatchEvent(new Event('change', {bubbles: true}));
  }
  pw.focus();
  pw.value = $pass;
  pw.dispatchEvent(new Event('input', {bubbles: true}));
  pw.dispatchEvent(new Event('change', {bubbles: true}));
  return 'filled';
})();
''';
}

/// Layar manajer kata sandi: daftar + tambah/ubah/hapus + salin.
class PasswordManagerView extends StatefulWidget {
  const PasswordManagerView({super.key});

  @override
  State<PasswordManagerView> createState() => _PasswordManagerViewState();
}

class _PasswordManagerViewState extends State<PasswordManagerView> {
  List<PasswordEntry> _entries = [];
  String _query = '';
  final _shown = <String>{};

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    final entries = await PasswordStore.load();
    if (mounted) setState(() => _entries = entries);
  }

  Future<void> _persist() async {
    await PasswordStore.save(_entries);
  }

  List<PasswordEntry> get _visible {
    if (_query.isEmpty) return _entries;
    final q = _query.toLowerCase();
    return _entries
        .where(
          (e) =>
              e.site.toLowerCase().contains(q) ||
              e.username.toLowerCase().contains(q),
        )
        .toList();
  }

  Future<void> _edit([PasswordEntry? existing]) async {
    final siteCtrl = TextEditingController(text: existing?.site ?? '');
    final userCtrl = TextEditingController(text: existing?.username ?? '');
    final passCtrl = TextEditingController(text: existing?.password ?? '');
    var obscure = true;
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => StatefulBuilder(
        builder: (ctx, setDlg) => AlertDialog(
          title: Text(existing == null ? 'Tambah kata sandi' : 'Ubah'),
          content: SingleChildScrollView(
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                TextField(
                  controller: siteCtrl,
                  decoration: const InputDecoration(
                    labelText: 'Situs / host (mis. github.com)',
                  ),
                ),
                TextField(
                  controller: userCtrl,
                  decoration: const InputDecoration(
                    labelText: 'Nama pengguna / email',
                  ),
                ),
                TextField(
                  controller: passCtrl,
                  decoration: InputDecoration(
                    labelText: 'Kata sandi',
                    suffixIcon: IconButton(
                      icon: Icon(
                        obscure ? Icons.visibility : Icons.visibility_off,
                      ),
                      onPressed: () => setDlg(() => obscure = !obscure),
                    ),
                  ),
                  obscureText: obscure,
                ),
                Align(
                  alignment: Alignment.centerLeft,
                  child: TextButton.icon(
                    icon: const Icon(Icons.casino),
                    label: const Text('Buat kata sandi acak'),
                    onPressed: () =>
                        setDlg(() => passCtrl.text = generatePassword()),
                  ),
                ),
              ],
            ),
          ),
          actions: [
            TextButton(
              onPressed: () => Navigator.pop(ctx, false),
              child: const Text('Batal'),
            ),
            FilledButton(
              onPressed: () => Navigator.pop(ctx, true),
              child: const Text('Simpan'),
            ),
          ],
        ),
      ),
    );
    if (saved != true) return;
    final site = siteCtrl.text.trim();
    if (site.isEmpty) return;
    setState(() {
      if (existing == null) {
        _entries.add(
          PasswordEntry(
            id: DateTime.now().millisecondsSinceEpoch.toString(),
            site: site,
            username: userCtrl.text.trim(),
            password: passCtrl.text,
          ),
        );
      } else {
        final i = _entries.indexWhere((e) => e.id == existing.id);
        if (i >= 0) {
          _entries[i] = PasswordEntry(
            id: existing.id,
            site: site,
            username: userCtrl.text.trim(),
            password: passCtrl.text,
          );
        }
      }
    });
    await _persist();
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Kata Sandi')),
      body: Column(
        children: [
          Padding(
            padding: const EdgeInsets.all(12),
            child: TextField(
              decoration: const InputDecoration(
                hintText: 'Cari situs / pengguna…',
                border: OutlineInputBorder(),
                isDense: true,
                prefixIcon: Icon(Icons.search),
              ),
              onChanged: (v) => setState(() => _query = v),
            ),
          ),
          Expanded(
            child: _visible.isEmpty
                ? const Center(
                    child: Text(
                      'Belum ada kata sandi tersimpan.\n'
                      'Disimpan terenkripsi di perangkat ini saja.',
                      textAlign: TextAlign.center,
                    ),
                  )
                : ListView.builder(
                    itemCount: _visible.length,
                    itemBuilder: (context, i) {
                      final e = _visible[i];
                      final shown = _shown.contains(e.id);
                      return Card(
                        margin: const EdgeInsets.symmetric(
                          horizontal: 12,
                          vertical: 4,
                        ),
                        child: ListTile(
                          title: Text(e.site),
                          subtitle: Text(
                            '${e.username}\n${shown ? e.password : '••••••••'}',
                          ),
                          isThreeLine: true,
                          trailing: Row(
                            mainAxisSize: MainAxisSize.min,
                            children: [
                              IconButton(
                                icon: Icon(
                                  shown
                                      ? Icons.visibility_off
                                      : Icons.visibility,
                                ),
                                onPressed: () => setState(() {
                                  shown
                                      ? _shown.remove(e.id)
                                      : _shown.add(e.id);
                                }),
                              ),
                              IconButton(
                                icon: const Icon(Icons.copy),
                                onPressed: () {
                                  Clipboard.setData(
                                    ClipboardData(text: e.password),
                                  );
                                  ScaffoldMessenger.of(context).showSnackBar(
                                    const SnackBar(
                                      content: Text('Kata sandi disalin'),
                                    ),
                                  );
                                },
                              ),
                              IconButton(
                                icon: const Icon(Icons.delete),
                                onPressed: () async {
                                  setState(
                                    () => _entries.removeWhere(
                                      (x) => x.id == e.id,
                                    ),
                                  );
                                  await _persist();
                                },
                              ),
                            ],
                          ),
                          onTap: () => _edit(e),
                        ),
                      );
                    },
                  ),
          ),
        ],
      ),
      floatingActionButton: FloatingActionButton(
        onPressed: () => _edit(),
        child: const Icon(Icons.add),
      ),
    );
  }
}
