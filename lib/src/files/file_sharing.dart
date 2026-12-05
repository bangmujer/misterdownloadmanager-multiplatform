import 'dart:async';
import 'dart:convert';
import 'dart:io';
import 'dart:math';

import 'package:flutter/material.dart';
import 'package:flutter/services.dart';

import '../core/download_engine.dart';
import '../tools/qr_scanner.dart';

String _newToken() {
  final r = Random.secure();
  final bytes = List<int>.generate(4, (_) => r.nextInt(256));
  return bytes.map((b) => b.toRadixString(16).padLeft(2, '0')).join();
}

String _contentType(String name) {
  final lower = name.toLowerCase();
  if (lower.endsWith('.mp4') || lower.endsWith('.m4v')) return 'video/mp4';
  if (lower.endsWith('.webm')) return 'video/webm';
  if (lower.endsWith('.mkv')) return 'video/x-matroska';
  if (lower.endsWith('.mp3')) return 'audio/mpeg';
  if (lower.endsWith('.m4a')) return 'audio/mp4';
  if (lower.endsWith('.flac')) return 'audio/flac';
  if (lower.endsWith('.wav')) return 'audio/wav';
  if (lower.endsWith('.ogg') || lower.endsWith('.opus')) return 'audio/ogg';
  if (lower.endsWith('.jpg') || lower.endsWith('.jpeg')) return 'image/jpeg';
  if (lower.endsWith('.png')) return 'image/png';
  if (lower.endsWith('.gif')) return 'image/gif';
  if (lower.endsWith('.pdf')) return 'application/pdf';
  if (lower.endsWith('.zip')) return 'application/zip';
  if (lower.endsWith('.txt') || lower.endsWith('.md')) return 'text/plain';
  return 'application/octet-stream';
}

/// Server file via WiFi (port `FileSharingView` MDM iOS).
///
/// Ponsel ini jadi server HTTP kecil di WiFi rumah: perangkat lain di
/// WiFi yang sama membuka URL (atau memindai QR) lalu bisa melihat +
/// mengunduh (+ menghapus) isi folder Unduhan. Setiap request WAJIB
/// membawa token pairing (`?token=...`) — tanpa token: 403.
/// Hanya jalan saat aplikasi terbuka (foreground-only): pemanggil
/// menghentikan server saat aplikasi ke background / halaman ditutup.
/// Token dibuat baru tiap server dinyalakan.
class FileSharingServer {
  FileSharingServer(this.root);

  final Directory root;
  HttpServer? _server;
  String _token = '';
  InternetAddress? _lanAddress;

  String get token => _token;
  bool get running => _server != null;
  int get port => _server?.port ?? 0;

  /// URL berbagi (`http://<ip-lan>:<port>/?token=...`), atau null bila
  /// tidak ada alamat LAN (mis. tidak terhubung WiFi).
  String? get url {
    final ip = _lanAddress;
    if (_server == null || ip == null) return null;
    return 'http://${ip.address}:$port/?token=$_token';
  }

  /// Nyalakan server. [bindAddress] hanya untuk tes (default: semua
  /// antarmuka IPv4). Mengembalikan URL berbagi atau null.
  Future<String?> start({InternetAddress? bindAddress}) async {
    await stop();
    _token = _newToken();
    _server = await HttpServer.bind(
      bindAddress ?? InternetAddress.anyIPv4,
      0,
    );
    _lanAddress = await _findLanAddress();
    _server!.listen(_handle);
    return url;
  }

  Future<void> stop() async {
    await _server?.close(force: true);
    _server = null;
    _lanAddress = null;
  }

  Future<int> get fileCount async {
    var n = 0;
    try {
      await for (final e in root.list(recursive: true)) {
        if (e is File) n++;
      }
    } catch (_) {}
    return n;
  }

  static Future<InternetAddress?> _findLanAddress() async {
    try {
      final ifs = await NetworkInterface.list();
      InternetAddress? fallback;
      for (final i in ifs) {
        for (final a in i.addresses) {
          if (a.type != InternetAddressType.IPv4) continue;
          if (a.isLoopback) continue;
          fallback ??= a;
          final ip = a.address;
          if (ip.startsWith('192.168.') ||
              ip.startsWith('10.') ||
              ip.startsWith('172.16.') ||
              ip.startsWith('172.17.') ||
              ip.startsWith('172.18.') ||
              ip.startsWith('172.19.') ||
              ip.startsWith('172.2') ||
              ip.startsWith('172.30.') ||
              ip.startsWith('172.31.')) {
            return a;
          }
        }
      }
      return fallback;
    } catch (_) {
      return null;
    }
  }

  Future<void> _handle(HttpRequest req) async {
    try {
      if (req.uri.queryParameters['token'] != _token) {
        req.response
          ..statusCode = HttpStatus.forbidden
          ..write('Token tidak valid.');
        await req.response.close();
        return;
      }
      final segments = req.uri.pathSegments
          .where((s) => s.isNotEmpty)
          .toList();
      if (segments.any((s) => s == '..' || s.contains('/'))) {
        req.response
          ..statusCode = HttpStatus.forbidden
          ..write('Jalur tidak diizinkan.');
        await req.response.close();
        return;
      }
      final target = File(
        [root.path, ...segments].join(Platform.pathSeparator),
      );
      final dir = Directory(target.path);
      if (segments.isEmpty || await dir.exists()) {
        if (segments.isNotEmpty && await dir.exists()) {
          await _serveListing(req, dir, '/${segments.join('/')}/');
          return;
        }
        await _serveListing(req, root, '/');
        return;
      }
      if (!await target.exists()) {
        req.response
          ..statusCode = HttpStatus.notFound
          ..write('Tidak ditemukan.');
        await req.response.close();
        return;
      }
      if (req.method == 'DELETE') {
        await target.delete();
        req.response
          ..statusCode = HttpStatus.ok
          ..write('Dihapus.');
        await req.response.close();
        return;
      }
      if (req.method != 'GET' && req.method != 'HEAD') {
        req.response.statusCode = HttpStatus.methodNotAllowed;
        await req.response.close();
        return;
      }
      final name = segments.last;
      req.response.headers.contentType = ContentType.parse(
        _contentType(name),
      );
      req.response.headers.add(
        'Content-Disposition',
        'attachment; filename="${Uri.encodeComponent(name)}"',
      );
      req.response.headers.contentLength = await target.length();
      if (req.method == 'GET') {
        await req.response.addStream(target.openRead());
      }
      await req.response.close();
    } catch (_) {
      try {
        req.response.statusCode = HttpStatus.internalServerError;
        await req.response.close();
      } catch (_) {}
    }
  }

  Future<void> _serveListing(
    HttpRequest req,
    Directory dir,
    String base,
  ) async {
    final entries = await dir.list().toList();
    entries.sort((a, b) {
      final aDir = a is Directory;
      final bDir = b is Directory;
      if (aDir != bDir) return aDir ? -1 : 1;
      return a.path.toLowerCase().compareTo(b.path.toLowerCase());
    });
    final esc = const HtmlEscape();
    final buf = StringBuffer()
      ..writeln('<!doctype html><meta charset="utf-8">')
      ..writeln('<title>MDM — Berbagi File</title>')
      ..writeln('<h1>MDM — Berbagi File</h1>')
      ..writeln('<p><a href="../?token=$_token">.. naik</a></p>')
      ..writeln('<ul>');
    for (final e in entries) {
      final name = e.path.split(Platform.pathSeparator).last;
      final href =
          '$base${Uri.encodeComponent(name)}?token=$_token';
      final size = e is File ? ' (${await e.length()} B)' : ' (folder)';
      buf.writeln(
        '<li><a href="$href">${esc.convert(name)}</a>$size'
        '${e is File ? ' <a href="$href" download>[unduh]</a>' : ''}</li>',
      );
    }
    buf.writeln('</ul>');
    req.response.headers.contentType = ContentType.html;
    req.response.write(buf.toString());
    await req.response.close();
  }
}

/// Halaman berbagi file via WiFi (port `FileSharingView` MDM iOS):
/// kode QR + URL server LAN supaya PC / HP lain di WiFi yang sama
/// bisa membuka + mengunduh folder Unduhan. Hanya WiFi rumah yang
/// dipercaya, hanya selama aplikasi terbuka; setiap request wajib
/// membawa token pairing.
class FileSharingView extends StatefulWidget {
  const FileSharingView({super.key});

  @override
  State<FileSharingView> createState() => _FileSharingViewState();
}

class _FileSharingViewState extends State<FileSharingView> {
  FileSharingServer? _server;
  String? _url;
  int _count = 0;
  String? _error;
  bool _copied = false;
  bool _starting = false;
  AppLifecycleListener? _lifecycle;

  @override
  void initState() {
    super.initState();
    _lifecycle = AppLifecycleListener(
      onPause: _stop,
      onDetach: _stop,
      onResume: _start,
    );
    _start();
  }

  @override
  void dispose() {
    _lifecycle?.dispose();
    unawaited(_server?.stop());
    super.dispose();
  }

  Future<void> _start() async {
    if (_starting || !mounted) return;
    _starting = true;
    try {
      final root = await downloadDir();
      final server = FileSharingServer(root);
      final url = await server.start();
      final count = await server.fileCount;
      if (!mounted) {
        await server.stop();
        return;
      }
      setState(() {
        _server = server;
        _url = url;
        _count = count;
        _error = url == null
            ? 'Perangkat ini belum terhubung ke WiFi, jadi tidak ada '
                  'alamat berbagi. Hubungkan perangkat ini ke WiFi yang '
                  'sama dengan perangkat tujuan, lalu tutup dan buka lagi '
                  'halaman ini agar alamat berbagi diperbarui.'
            : null;
      });
    } catch (e) {
      if (mounted) setState(() => _error = 'Gagal menyalakan server: $e');
    } finally {
      _starting = false;
    }
  }

  void _stop() {
    unawaited(_server?.stop());
    if (mounted) {
      setState(() {
        _server = null;
        _url = null;
      });
    }
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(title: const Text('Bagikan via WiFi')),
      body: SingleChildScrollView(
        padding: const EdgeInsets.all(20),
        child: Column(
          children: [
            if (_url == null) ...[
              const Icon(Icons.wifi_off, size: 48),
              const SizedBox(height: 16),
              Text(
                _error ?? 'Menyalakan server…',
                textAlign: TextAlign.center,
              ),
              const SizedBox(height: 12),
              const Text(
                'Hanya WiFi rumah yang dipercaya, dan hanya selama '
                'aplikasi terbuka. Setiap request wajib membawa token '
                'pairing.',
                style: TextStyle(color: Colors.white70),
                textAlign: TextAlign.center,
              ),
            ] else ...[
              Container(
                padding: const EdgeInsets.all(16),
                decoration: BoxDecoration(
                  color: Colors.white,
                  borderRadius: BorderRadius.circular(16),
                ),
                child: Image.memory(
                  qrPngBytes(_url!),
                  width: 240,
                  height: 240,
                ),
              ),
              const SizedBox(height: 16),
              SelectableText(
                _url!,
                style: const TextStyle(fontFamily: 'monospace'),
                textAlign: TextAlign.center,
              ),
              const SizedBox(height: 8),
              FilledButton.icon(
                onPressed: () async {
                  await Clipboard.setData(ClipboardData(text: _url!));
                  if (mounted) setState(() => _copied = true);
                },
                icon: const Icon(Icons.copy),
                label: Text(_copied ? 'Tersalin' : 'Salin URL'),
              ),
              const SizedBox(height: 16),
              const Text(
                'Pindai kode QR di atas dari perangkat tujuan, atau buka '
                'URL di atas dari peramban di perangkat lain yang '
                'terhubung ke WiFi yang sama.',
                textAlign: TextAlign.center,
              ),
              const SizedBox(height: 8),
              Text('$_count berkas dibagikan dari folder Unduhan.'),
              const SizedBox(height: 8),
              const Text(
                'Catatan: agar transfer tidak terputus, jangan tutup '
                'aplikasi atau mengaktifkan mode tidur di perangkat ini. '
                'URL ini memakai token pairing — siapa pun yang '
                'memindainya bisa mengunduh dan menghapus berkas.',
                style: TextStyle(color: Colors.white70),
                textAlign: TextAlign.center,
              ),
            ],
          ],
        ),
      ),
    );
  }
}
