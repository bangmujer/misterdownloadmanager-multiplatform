import 'dart:convert';

import 'package:dio/dio.dart';
import 'package:flutter/material.dart';
import 'package:webview_flutter/webview_flutter.dart';

/// Forensik web (subset port dari suite iOS v1.0.99 — 27 item):
/// info halaman, header HTTP, cookie, skrip, localStorage, dan
/// probe sidik jari (canvas, WebGL, plugin, hardware).
Future<void> showForensicsSheet(
  BuildContext context,
  WebViewController? controller,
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
  List<WebViewCookie> cookies = [];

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
      cookies = await WebViewCookieManager().getCookies(domain: uri);
    }
  } catch (_) {}

  if (!context.mounted) return;
  await showModalBottomSheet(
    context: context,
    isScrollControlled: true,
    builder: (ctx) => DraggableScrollableSheet(
      expand: false,
      initialChildSize: 0.85,
      builder: (ctx, scroll) => ListView(
        controller: scroll,
        padding: const EdgeInsets.all(16),
        children: [
          const Text(
            'Forensik Web',
            style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
          ),
          const SizedBox(height: 12),
          _section('Halaman', [
            'URL: $url',
            'Host: $host',
            'Judul: ${title.isEmpty ? '(kosong)' : title}',
            'HTTPS: ${isHttps ? 'ya' : 'tidak'}',
          ]),
          _section('Header HTTP (HEAD)', [
            'Status: ${headStatus ?? '-'}',
            'Content-Type: ${headType ?? '-'}',
            'Server: ${headServer ?? '-'}',
          ]),
          _section('Cookie (${cookies.length})', [
            for (final c in cookies.take(20))
              '${c.name} = ${c.value.length > 40 ? '${c.value.substring(0, 40)}…' : c.value}',
            if (cookies.isEmpty) '(tidak ada cookie)',
          ]),
          _section('Skrip (${scripts.length})', [
            for (final s in scripts) s,
            if (scripts.isEmpty) '(tidak ada <script>)',
          ]),
          _section('localStorage (${storageKeys.length} kunci)', [
            for (final k in storageKeys) k,
            if (storageKeys.isEmpty) '(kosong)',
          ]),
          _section('Sidik jari (probe)', [
            for (final e in probes.entries) '${e.key}: ${e.value}',
          ]),
          const SizedBox(height: 8),
          const Text(
            'Subset dari suite forensik iOS (27 item) — cookie, skrip, '
            'storage, dan probe dasar. Pemeriksaan lanjutan (tracker, '
            'DRM, sertifikat) menyusul.',
            style: TextStyle(color: Colors.white70, fontSize: 12),
          ),
        ],
      ),
    ),
  );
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

List<String> _parseStringList(String raw) {
  if (raw.isEmpty) return [];
  try {
    // Hasil JS bisa berupa string JSON yang dibungkus kutip.
    var s = raw;
    if (s.startsWith('"') && s.endsWith('"')) {
      s = s.substring(1, s.length - 1).replaceAll(r'\"', '"');
    }
    final decoded = jsonDecode(s);
    if (decoded is List) return decoded.map((e) => e.toString()).toList();
  } catch (_) {}
  return [];
}

Map<String, String> _parseStringMap(String raw) {
  if (raw.isEmpty) return {};
  try {
    var s = raw;
    if (s.startsWith('"') && s.endsWith('"')) {
      s = s.substring(1, s.length - 1).replaceAll(r'\"', '"');
    }
    final decoded = jsonDecode(s);
    if (decoded is Map) {
      return decoded.map(
        (k, v) => MapEntry(k.toString(), v.toString()),
      );
    }
  } catch (_) {}
  return {};
}
