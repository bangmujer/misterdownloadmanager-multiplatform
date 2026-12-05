import 'dart:io';

import 'package:archive/archive.dart';
import 'package:dio/dio.dart';

/// Unduh Source Web lengkap (port v1.0.94 MDM iOS): salinan offline
/// halaman yang masih bisa dibuka — DOM hidup jadi `index.html` +
/// skrip/gaya/gambar/font diunduh, referensi ditulis ulang ke jalur
/// lokal relatif, disimpan sebagai folder + ZIP di folder Unduhan.
///
/// Batas (sama seperti iOS): maks 200 berkas, total maks 100 MB,
/// per berkas maks 20 MB; video + audio DILEWATI (tidak diunduh);
/// berkas yang gagal diunduh dilewati, bukan menggagalkan semuanya.

const int maxOfflineFiles = 200;
const int maxOfflineTotalBytes = 100 * 1024 * 1024;
const int maxOfflineFileBytes = 20 * 1024 * 1024;

/// JS pengumpul: DOM hidup + daftar URL resource (DOM + performance).
const String collectOfflinePageJs = r'''
(() => {
  const urls = new Set();
  const add = (u) => { if (typeof u === 'string' && u) urls.add(u); };
  document.querySelectorAll('script[src], link[href], img[src], img[srcset], source[src], source[srcset], video[poster]').forEach((el) => {
    add(el.getAttribute('src') || el.getAttribute('href') || el.getAttribute('poster'));
    const ss = el.getAttribute('srcset');
    if (ss) ss.split(',').forEach((p) => add(p.trim().split(/\s+/)[0]));
  });
  try {
    performance.getEntriesByType('resource').forEach((e) => add(e.name));
  } catch (_) {}
  return JSON.stringify({html: document.documentElement.outerHTML, resources: Array.from(urls)});
})()
''';

const _videoAudioExts = {
  '.mp4', '.m4v', '.mov', '.avi', '.webm', '.mkv',
  '.mp3', '.m4a', '.flac', '.wav', '.ogg', '.opus', '.aac',
};

/// True bila resource ini dilewati: data:/blob:/javascript:, atau
/// video/audio (batas iOS — tidak diunduh ke salinan offline).
bool shouldSkipResource(String url) {
  final lower = url.trim().toLowerCase();
  if (lower.startsWith('data:') ||
      lower.startsWith('blob:') ||
      lower.startsWith('javascript:') ||
      lower.isEmpty) {
    return true;
  }
  final path = Uri.tryParse(url)?.path.toLowerCase() ?? '';
  for (final ext in _videoAudioExts) {
    if (path.endsWith(ext)) return true;
  }
  return false;
}

/// Selesaikan referensi relatif terhadap URL halaman. Null bila tidak
/// bisa dipakai (data:/blob:/javascript:).
Uri? resolveResourceUri(Uri page, String ref) {
  final trimmed = ref.trim();
  if (trimmed.isEmpty) return null;
  if (trimmed.startsWith('data:') ||
      trimmed.startsWith('blob:') ||
      trimmed.startsWith('javascript:')) {
    return null;
  }
  try {
    return page.resolveUri(Uri.parse(trimmed));
  } catch (_) {
    return null;
  }
}

/// Tulis ulang referensi di HTML ke jalur lokal. [replacements] memetakan
/// bentuk URL yang mungkin muncul di HTML (URL absolut, path+query,
/// path saja) ke nama file lokal; diganti dari yang terpanjang dulu
/// supaya `app.js?v=2` tidak meninggalkan sisa query.
String rewriteHtml(String html, Map<String, String> replacements) {
  var out = html;
  final keys = replacements.keys.toList()
    ..sort((a, b) => b.length.compareTo(a.length));
  for (final k in keys) {
    out = out.replaceAll(k, replacements[k]!);
  }
  return out;
}

class OfflinePageResult {
  const OfflinePageResult({
    required this.folderPath,
    required this.zipPath,
    required this.files,
    required this.bytes,
    required this.skipped,
  });

  final String folderPath;
  final String zipPath;

  /// Jumlah berkas yang berhasil diunduh (tidak termasuk index.html).
  final int files;

  /// Total byte resource yang diunduh.
  final int bytes;

  /// Resource yang dilewati (video/audio/gagal/batas).
  final int skipped;
}

String _sanitizeName(String name) {
  var n = name.replaceAll(RegExp(r'[^A-Za-z0-9._-]'), '_');
  if (n.isEmpty || n == '.' || n == '..') n = 'file';
  if (n.length > 80) n = n.substring(0, 80);
  return n;
}

Future<Directory> _uniqueDir(Directory parent, String base) async {
  var path = '${parent.path}${Platform.pathSeparator}$base';
  var n = 1;
  while (await Directory(path).exists()) {
    n++;
    path = '${parent.path}${Platform.pathSeparator}$base ($n)';
  }
  return Directory(path);
}

/// Unduh resource + tulis salinan offline. [html] = outerHTML halaman,
/// [resources] = URL mentah dari pengumpul JS, [pageUri] = URL halaman.
/// Mengembalikan hasil (folder + ZIP). Lempar hanya bila folder/zip
/// tidak bisa ditulis — kegagalan per berkas dihitung sebagai skipped.
Future<OfflinePageResult> saveOfflinePage({
  required String html,
  required List<String> resources,
  required Uri pageUri,
  required Directory downloadDir,
  Dio? dio,
  void Function(int done, int total)? onProgress,
}) async {
  final client = dio ?? Dio();
  final host = pageUri.host.isEmpty ? 'halaman' : pageUri.host;
  final folder = await _uniqueDir(
    downloadDir,
    '${_sanitizeName(host)}-offline',
  );
  await folder.create(recursive: true);

  final replacements = <String, String>{};
  final usedNames = <String>{};
  var files = 0;
  var bytes = 0;
  var skipped = 0;
  final total = resources.toSet().length;
  var done = 0;

  for (final raw in resources.toSet()) {
    done++;
    onProgress?.call(done, total);
    final uri = resolveResourceUri(pageUri, raw);
    if (uri == null || shouldSkipResource(uri.toString())) {
      skipped++;
      continue;
    }
    if (files >= maxOfflineFiles || bytes >= maxOfflineTotalBytes) {
      skipped++;
      continue;
    }
    try {
      final res = await client.get<List<int>>(
        uri.toString(),
        options: Options(
          responseType: ResponseType.bytes,
          receiveTimeout: const Duration(seconds: 20),
        ),
      );
      final data = res.data ?? const <int>[];
      if (data.length > maxOfflineFileBytes) {
        skipped++;
        continue;
      }
      if (bytes + data.length > maxOfflineTotalBytes) {
        skipped++;
        continue;
      }
      var name = _sanitizeName(
        uri.pathSegments.isEmpty ? 'file' : uri.pathSegments.last,
      );
      if (name == 'file' || name.isEmpty) name = 'file_$files';
      var candidate = name;
      var n = 1;
      while (usedNames.contains(candidate)) {
        n++;
        final dot = name.lastIndexOf('.');
        candidate = dot > 0
            ? '${name.substring(0, dot)} ($n)${name.substring(dot)}'
            : '$name ($n)';
      }
      usedNames.add(candidate);
      await File(
        '${folder.path}${Platform.pathSeparator}$candidate',
      ).writeAsBytes(data);
      files++;
      bytes += data.length;
      // Bentuk-bentuk URL yang mungkin muncul di HTML.
      replacements[uri.toString()] = candidate;
      final noFragment = uri.removeFragment().toString();
      replacements[noFragment] = candidate;
      if (uri.query.isNotEmpty) {
        replacements['${uri.path}?${uri.query}'] = candidate;
      }
      // Jalur polos hanya bila bukan root ('/') — mengganti '/' akan
      // merusak seluruh HTML.
      if (uri.path.length > 1) {
        replacements[uri.path] = candidate;
      }
    } catch (_) {
      skipped++;
    }
  }

  final rewritten = rewriteHtml(html, replacements);
  await File(
    '${folder.path}${Platform.pathSeparator}index.html',
  ).writeAsString(rewritten);

  final zipPath =
      '${downloadDir.path}${Platform.pathSeparator}'
      '${folder.path.split(Platform.pathSeparator).last}.zip';
  final archive = Archive();
  await for (final e in folder.list(recursive: true)) {
    if (e is File) {
      final rel = e.path.substring(folder.path.length + 1);
      archive.addFile(
        ArchiveFile(rel, await e.length(), await e.readAsBytes()),
      );
    }
  }
  await File(zipPath).writeAsBytes(ZipEncoder().encode(archive));

  return OfflinePageResult(
    folderPath: folder.path,
    zipPath: zipPath,
    files: files,
    bytes: bytes,
    skipped: skipped,
  );
}
