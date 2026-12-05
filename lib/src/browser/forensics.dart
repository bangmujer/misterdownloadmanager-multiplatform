import 'dart:convert';
import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../core/download_engine.dart';
import 'desktop_webview.dart';
import 'forensic_recorder.dart';
import 'forensic_store.dart';

/// Forensik web (port suite iOS v1.0.99 — 27 item).
///
/// Bagian statis: info halaman, header HTTP, cookie, skrip,
/// localStorage, probe sidik jari. Bagian rekaman: fetch/XHR,
/// WebSocket, crypto.subtle, EME/DRM, JWT, playlist m3u8, endpoint
/// API, snapshot + diff storage, pindai rahasia di skrip, ekspor
/// HAR / cURL / JSON / HTML.
///
/// Jujur: perekam ini hanya MENGAMATI — WebView tidak menyediakan
/// API intersepsi request, jadi tidak ada ubah request / breakpoint
/// (v1.0.98 iOS), tidak ada tangkapan PDF halaman penuh, dan tidak
/// ada Capture All seperti iOS. Lihat LIMITATIONS.md.
Future<void> showForensicsSheet(
  BuildContext context,
  MdmWebController? controller,
  String url,
) async {
  final uri = Uri.tryParse(url);
  final host = uri?.host ?? '';
  final isHttps = uri?.scheme == 'https';
  String title = '';
  List<String> scripts = [];
  List<String> storageKeys = [];
  Map<String, String> probes = {};
  String? headStatus;
  String? headType;
  String? headServer;
  List<({String name, String value})> cookies = [];

  Future<String> js(String code) async {
    try {
      final r = await controller?.runJavaScriptReturningResult(code);
      return r?.toString() ?? '';
    } catch (_) {
      return '';
    }
  }

  try {
    title = await js('document.title');
    final scriptsRaw = await js(
      "JSON.stringify(Array.from(document.scripts).map(s => s.src || '(inline)').slice(0, 50))",
    );
    scripts = _parseStringList(scriptsRaw);
    final keysRaw = await js(
      'JSON.stringify(Object.keys(localStorage).slice(0, 50))',
    );
    storageKeys = _parseStringList(keysRaw);
    final probesRaw = await js(
      "JSON.stringify({"
      "'canvas': !!document.createElement('canvas').getContext('2d'), "
      "'webgl': !!document.createElement('canvas').getContext('webgl'), "
      "'plugins': navigator.plugins.length, "
      "'bahasa': (navigator.languages || []).join(', '), "
      "'layar': screen.width + 'x' + screen.height, "
      "'cpu': navigator.hardwareConcurrency, "
      "'memoriGB': navigator.deviceMemory || 'n/a', "
      "'zonaWaktu': Intl.DateTimeFormat().resolvedOptions().timeZone"
      "})",
    );
    probes = _parseStringMap(probesRaw);
  } catch (_) {}

  try {
    final res = await Dio().head(
      url,
      options: Options(followRedirects: true),
    );
    headStatus = '${res.statusCode}';
    headType = res.headers.value('content-type');
    headServer = res.headers.value('server');
  } catch (e) {
    headStatus = 'gagal: ${e.toString().split('\n').first}';
  }

  try {
    if (uri != null) {
      cookies = await controller?.getCookies(uri) ?? [];
    }
  } catch (_) {}

  if (!context.mounted) return;
  await showModalBottomSheet(
    context: context,
    isScrollControlled: true,
    builder: (ctx) => _ForensicsSheet(
      url: url,
      host: host,
      isHttps: isHttps,
      title: title,
      scripts: scripts,
      storageKeys: storageKeys,
      probes: probes,
      headStatus: headStatus,
      headType: headType,
      headServer: headServer,
      cookies: cookies,
      controller: controller,
    ),
  );
}

class _ForensicsSheet extends StatefulWidget {
  const _ForensicsSheet({
    required this.url,
    required this.host,
    required this.isHttps,
    required this.title,
    required this.scripts,
    required this.storageKeys,
    required this.probes,
    required this.headStatus,
    required this.headType,
    required this.headServer,
    required this.cookies,
    required this.controller,
  });

  final String url;
  final String host;
  final bool isHttps;
  final String title;
  final List<String> scripts;
  final List<String> storageKeys;
  final Map<String, String> probes;
  final String? headStatus;
  final String? headType;
  final String? headServer;
  final List<({String name, String value})> cookies;
  final MdmWebController? controller;

  @override
  State<_ForensicsSheet> createState() => _ForensicsSheetState();
}

class _ForensicsSheetState extends State<_ForensicsSheet> {
  StorageSnapshot? _prevSnapshot;
  String _storageDiff = '';
  List<SecretHit> _secretHits = [];
  bool _scanningSecrets = false;
  String _exportMsg = '';

  Future<void> _snapshotStorage() async {
    try {
      final raw = await widget.controller?.runJavaScriptReturningResult(
        storageSnapshotJs,
      );
      final decoded = jsonDecode(
        _unwrapJsString(raw?.toString() ?? ''),
      ) as Map<String, dynamic>;
      final snap = StorageSnapshot.fromJson(decoded);
      setState(() {
        if (_prevSnapshot == null) {
          _storageDiff =
              'Snapshot pertama: ${snap.local.length} localStorage, '
              '${snap.session.length} sessionStorage, '
              '${snap.cookies.isEmpty ? 'tanpa cookie' : 'cookie ada'}.';
        } else {
          final d = diffStorage(_prevSnapshot!, snap);
          final parts = <String>[];
          if (d.added.isNotEmpty) parts.add('bertambah: ${d.added.join(', ')}');
          if (d.removed.isNotEmpty) parts.add('hilang: ${d.removed.join(', ')}');
          if (d.changed.isNotEmpty) parts.add('berubah: ${d.changed.join(', ')}');
          _storageDiff = parts.isEmpty
              ? 'Tidak ada perubahan sejak snapshot sebelumnya.'
              : parts.join('\n');
        }
        _prevSnapshot = snap;
      });
    } catch (_) {
      setState(() => _storageDiff = 'Gagal mengambil snapshot.');
    }
  }

  Future<void> _scanSecrets() async {
    setState(() {
      _scanningSecrets = true;
      _secretHits = [];
    });
    final hits = <SecretHit>[];
    final dio = Dio();
    for (final src in widget.scripts) {
      if (src.isEmpty || src == '(inline)') continue;
      if (hits.length >= 50) break;
      try {
        final res = await dio.get<String>(
          src,
          options: Options(
            responseType: ResponseType.plain,
            receiveTimeout: const Duration(seconds: 10),
          ),
        );
        hits.addAll(scanSecrets(res.data ?? ''));
      } catch (_) {}
    }
    if (mounted) {
      setState(() {
        _secretHits = hits;
        _scanningSecrets = false;
      });
    }
  }

  Future<void> _saveReport(String kind) async {
    try {
      final dir = await downloadDir();
      final store = ForensicStore.instance;
      final base = widget.host.isEmpty ? 'forensik' : widget.host;
      final path = '${dir.path}${Platform.pathSeparator}$base-$kind';
      if (kind == 'json') {
        await File('$path.json').writeAsString(
          jsonEncode(
            store.toJsonReport(url: widget.url, title: widget.title),
          ),
        );
      } else {
        await File('$path.html').writeAsString(
          store.toHtmlReport(url: widget.url, title: widget.title),
        );
      }
      setState(() => _exportMsg = 'Tersimpan: $path.${kind == 'json' ? 'json' : 'html'}');
    } catch (e) {
      setState(() => _exportMsg = 'Gagal menyimpan: $e');
    }
  }

  @override
  Widget build(BuildContext context) {
    final store = ForensicStore.instance;
    final net = store.netEvents;
    final endpoints = store.apiEndpoints.entries.toList()
      ..sort((a, b) => b.value.compareTo(a.value));
    return DraggableScrollableSheet(
      expand: false,
      initialChildSize: 0.85,
      builder: (ctx, scroll) => ListenableBuilder(
        listenable: store,
        builder: (ctx, _) => ListView(
          controller: scroll,
          padding: const EdgeInsets.all(16),
          children: [
            const Text(
              'Forensik Web',
              style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
            ),
            const SizedBox(height: 12),
            _section('Halaman', [
              'URL: ${widget.url}',
              'Host: ${widget.host}',
              'Judul: ${widget.title.isEmpty ? '(kosong)' : widget.title}',
              'HTTPS: ${widget.isHttps ? 'ya' : 'tidak'}',
            ]),
            _section('Header HTTP (HEAD)', [
              'Status: ${widget.headStatus ?? '-'}',
              'Content-Type: ${widget.headType ?? '-'}',
              'Server: ${widget.headServer ?? '-'}',
            ]),
            _section('Cookie (${widget.cookies.length})', [
              for (final c in widget.cookies.take(20))
                '${c.name} = ${c.value.length > 40 ? '${c.value.substring(0, 40)}…' : c.value}',
              if (widget.cookies.isEmpty) '(tidak ada cookie)',
            ]),
            _section('Skrip (${widget.scripts.length})', [
              for (final s in widget.scripts) s,
              if (widget.scripts.isEmpty) '(tidak ada <script>)',
            ]),
            _section(
              'localStorage (${widget.storageKeys.length} kunci)',
              [
                for (final k in widget.storageKeys) k,
                if (widget.storageKeys.isEmpty) '(kosong)',
              ],
            ),
            _section('Sidik jari (probe)', [
              for (final e in widget.probes.entries) '${e.key}: ${e.value}',
            ]),
            _section('Rekaman jaringan (${net.length})', [
              for (final e in net.reversed.take(15))
                '${e.method.isEmpty ? 'GET' : e.method} ${e.status} — '
                '${e.url} (${e.ms} ms)${e.summary.isNotEmpty ? ' — ${e.summary}' : ''}',
              if (net.isEmpty)
                '(belum ada request terekam — muat ulang halaman)',
            ]),
            _section('Endpoint API (${endpoints.length})', [
              for (final e in endpoints.take(15)) '${e.key} ×${e.value}',
              if (endpoints.isEmpty) '(belum ada)',
            ]),
            _section('WebSocket (${store.wsEvents.length})', [
              for (final e in store.wsEvents.reversed.take(15))
                '${e.summary} — ${e.url}',
              if (store.wsEvents.isEmpty) '(tidak ada)',
            ]),
            _section('JWT (${store.jwtEvents.length})', [
              for (final e in store.jwtEvents)
                '${e.summary} — ${e.url}\n'
                'payload: ${jsonEncode(e.detail['payload'] ?? {})}',
              if (store.jwtEvents.isEmpty) '(tidak ada token terlihat)',
            ]),
            _section('DRM (${store.emeEvents.length} EME, ${store.m3u8Events.length} m3u8)', [
              for (final e in store.emeEvents) e.summary,
              for (final e in store.m3u8Events)
                '${e.summary} — ${e.url}\n'
                'kunci: ${(e.detail['keys'] as List<dynamic>? ?? []).join(', ')}',
              if (store.emeEvents.isEmpty && store.m3u8Events.isEmpty)
                '(tidak ada sinyal DRM)',
              'Catatan: kunci konten tidak pernah keluar dari CDM — '
                  'yang tercatat hanya jenis key system + baris #EXT-X-KEY.',
            ]),
            _section('crypto.subtle (${store.cryptoEvents.length})', [
              for (final e in store.cryptoEvents) e.summary,
              if (store.cryptoEvents.isEmpty) '(tidak ada)',
            ]),
            Padding(
              padding: const EdgeInsets.only(bottom: 16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    'Snapshot storage',
                    style: TextStyle(fontWeight: FontWeight.bold),
                  ),
                  const SizedBox(height: 4),
                  FilledButton(
                    onPressed: _snapshotStorage,
                    child: const Text('Ambil snapshot storage'),
                  ),
                  if (_storageDiff.isNotEmpty) ...[
                    const SizedBox(height: 4),
                    Text(_storageDiff, style: const TextStyle(fontSize: 13)),
                  ],
                ],
              ),
            ),
            Padding(
              padding: const EdgeInsets.only(bottom: 16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    'Pindai rahasia di skrip',
                    style: TextStyle(fontWeight: FontWeight.bold),
                  ),
                  const SizedBox(height: 4),
                  FilledButton(
                    onPressed: _scanningSecrets ? null : _scanSecrets,
                    child: Text(
                      _scanningSecrets ? 'Memindai…' : 'Pindai skrip halaman',
                    ),
                  ),
                  if (_secretHits.isNotEmpty) ...[
                    const SizedBox(height: 4),
                    for (final h in _secretHits)
                      Text(
                        '${h.pattern} — ${h.masked} (baris ${h.line})',
                        style: const TextStyle(fontSize: 13),
                      ),
                  ] else if (!_scanningSecrets && _secretHits.isEmpty) ...[
                    const SizedBox(height: 4),
                    const Text(
                      'Belum dipindai / tidak ada yang cocok. Cocok '
                      'heuristik — bisa false positive.',
                      style: TextStyle(fontSize: 13, color: Colors.white70),
                    ),
                  ],
                ],
              ),
            ),
            Padding(
              padding: const EdgeInsets.only(bottom: 16),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  const Text(
                    'Ekspor',
                    style: TextStyle(fontWeight: FontWeight.bold),
                  ),
                  const SizedBox(height: 4),
                  Wrap(
                    spacing: 8,
                    runSpacing: 8,
                    children: [
                      FilledButton(
                        onPressed: net.isEmpty
                            ? null
                            : () async {
                                await Clipboard.setData(
                                  ClipboardData(
                                    text: jsonEncode(store.toHar()),
                                  ),
                                );
                                setState(
                                  () => _exportMsg = 'HAR tersalin.',
                                );
                              },
                        child: const Text('Salin HAR'),
                      ),
                      FilledButton(
                        onPressed: net.isEmpty
                            ? null
                            : () async {
                                await Clipboard.setData(
                                  ClipboardData(
                                    text: store.curlFor(net.first),
                                  ),
                                );
                                setState(
                                  () => _exportMsg = 'cURL tersalin.',
                                );
                              },
                        child: const Text('Salin cURL'),
                      ),
                      FilledButton(
                        onPressed: () => _saveReport('json'),
                        child: const Text('Simpan laporan JSON'),
                      ),
                      FilledButton(
                        onPressed: () => _saveReport('html'),
                        child: const Text('Simpan laporan HTML'),
                      ),
                      FilledButton(
                        onPressed: store.events.isEmpty
                            ? null
                            : () {
                                store.clear();
                                setState(
                                  () => _exportMsg = 'Rekaman dihapus.',
                                );
                              },
                        child: const Text('Hapus rekaman'),
                      ),
                    ],
                  ),
                  if (_exportMsg.isNotEmpty) ...[
                    const SizedBox(height: 4),
                    Text(_exportMsg, style: const TextStyle(fontSize: 13)),
                  ],
                ],
              ),
            ),
            const SizedBox(height: 8),
            const Text(
              'Perekam hanya mengamati: request tidak dicegat/diubah, '
              'tidak ada breakpoint, tidak ada tangkapan PDF halaman '
              'penuh, dan tidak ada Capture All seperti iOS — WebView '
              'tidak menyediakan API-nya.',
              style: TextStyle(color: Colors.white70, fontSize: 12),
            ),
          ],
        ),
      ),
    );
  }
}

Widget _section(String title, List<String> lines) {
  return Padding(
    padding: const EdgeInsets.only(bottom: 16),
    child: Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        Text(title, style: const TextStyle(fontWeight: FontWeight.bold)),
        const SizedBox(height: 4),
        for (final l in lines)
          Padding(
            padding: const EdgeInsets.only(bottom: 2),
            child: Text(l, style: const TextStyle(fontSize: 13)),
          ),
      ],
    ),
  );
}

String _unwrapJsString(String raw) {
  var s = raw;
  if (s.startsWith('"') && s.endsWith('"')) {
    s = s.substring(1, s.length - 1).replaceAll(r'\"', '"');
  }
  return s;
}

List<String> _parseStringList(String raw) {
  if (raw.isEmpty) return [];
  try {
    final decoded = jsonDecode(_unwrapJsString(raw));
    if (decoded is List) return decoded.map((e) => e.toString()).toList();
  } catch (_) {}
  return [];
}

Map<String, String> _parseStringMap(String raw) {
  if (raw.isEmpty) return {};
  try {
    final decoded = jsonDecode(_unwrapJsString(raw));
    if (decoded is Map) {
      return decoded.map(
        (k, v) => MapEntry(k.toString(), v.toString()),
      );
    }
  } catch (_) {}
  return {};
}
