import 'dart:convert';
import 'dart:io';

import 'package:dio/dio.dart';
import 'package:path_provider/path_provider.dart';

import 'link_resolver.dart';
import '../platforms/mega/mega_client.dart';

class HistoryItem {
  HistoryItem({
    required this.title,
    required this.url,
    required this.path,
    required this.size,
    required this.date,
    required this.platform,
  });
  final String title;
  final String url;
  final String path;
  final int size;
  final DateTime date;
  final String platform;

  Map<String, dynamic> toJson() => {
    'title': title,
    'url': url,
    'path': path,
    'size': size,
    'date': date.toIso8601String(),
    'platform': platform,
  };

  factory HistoryItem.fromJson(Map<String, dynamic> j) => HistoryItem(
    title: j['title']?.toString() ?? 'file',
    url: j['url']?.toString() ?? '',
    path: j['path']?.toString() ?? '',
    size: (j['size'] as num?)?.toInt() ?? 0,
    date: DateTime.tryParse(j['date']?.toString() ?? '') ?? DateTime.now(),
    platform: j['platform']?.toString() ?? '',
  );
}

Future<Directory> downloadDir() async {
  if (Platform.isAndroid) {
    final ext = await getExternalStorageDirectory();
    if (ext != null) {
      final dir = Directory('${ext.path}/FinalLink');
      if (!await dir.exists()) await dir.create(recursive: true);
      return dir;
    }
  }
  final docs = await getApplicationDocumentsDirectory();
  final dir = Directory('${docs.path}/FinalLink');
  if (!await dir.exists()) await dir.create(recursive: true);
  return dir;
}

String sanitizeName(String name) {
  var n = name.replaceAll(RegExp(r'[\\/:*?"<>|]'), '_').trim();
  if (n.isEmpty) n = 'file';
  if (n.length > 120) n = n.substring(0, 120);
  return n;
}

/// Path target unik di folder unduhan untuk [name]
/// (tambah " (n)" bila nama sudah dipakai).
Future<String> uniqueTargetPath(String name) async {
  final dir = await downloadDir();
  var target = File('${dir.path}/$name');
  var n = 1;
  while (await target.exists()) {
    final base = name.contains('.')
        ? name.substring(0, name.lastIndexOf('.'))
        : name;
    final ext = name.contains('.')
        ? name.substring(name.lastIndexOf('.'))
        : '';
    target = File('${dir.path}/$base ($n)$ext');
    n++;
  }
  return target.path;
}

Future<File> _historyFile() async {
  final docs = await getApplicationDocumentsDirectory();
  return File('${docs.path}/finallink_history.json');
}

Future<List<HistoryItem>> loadHistory() async {
  try {
    final f = await _historyFile();
    if (!await f.exists()) return [];
    final list = jsonDecode(await f.readAsString()) as List;
    return list
        .map((e) => HistoryItem.fromJson(e as Map<String, dynamic>))
        .toList();
  } catch (_) {
    return [];
  }
}

Future<void> saveHistory(List<HistoryItem> items) async {
  final f = await _historyFile();
  await f.writeAsString(
    jsonEncode(items.map((e) => e.toJson()).toList()),
  );
}

String formatBytes(int bytes) {
  if (bytes <= 0) return '—';
  const units = ['B', 'KB', 'MB', 'GB'];
  var v = bytes.toDouble();
  var i = 0;
  while (v >= 1024 && i < units.length - 1) {
    v /= 1024;
    i++;
  }
  return '${v.toStringAsFixed(v >= 100 ? 0 : 1)} ${units[i]}';
}

String formatSpeed(int bytesPerSec) {
  if (bytesPerSec <= 0) return '';
  return '${formatBytes(bytesPerSec)}/s';
}

const _ua = 'FinalLink/1.0';

/// 1-byte Range probe (pola MDM): reveals total size + resume support
/// without downloading anything.
class Probe {
  Probe(this.total, this.acceptRanges);
  final int total;
  final bool acceptRanges;
}

Future<Probe?> probeUrl(String url) async {
  try {
    final dio = Dio(
      BaseOptions(
        headers: {'User-Agent': _ua, 'Range': 'bytes=0-0'},
        validateStatus: (_) => true,
      ),
    );
    final resp = await dio.get(
      url,
      options: Options(responseType: ResponseType.bytes),
    );
    final cr = resp.headers.value('content-range') ?? '';
    var total = 0;
    final m = RegExp(r'/(\d+)').firstMatch(cr);
    if (m != null) total = int.tryParse(m.group(1)!) ?? 0;
    total = total == 0
        ? int.tryParse(resp.headers.value('content-length') ?? '') ?? 0
        : total;
    final accept =
        (resp.headers.value('accept-ranges') ?? '')
            .toLowerCase()
            .contains('bytes') ||
        resp.statusCode == 206;
    if (total <= 0) return null;
    return Probe(total, accept);
  } catch (_) {
    return null;
  }
}

/// Download one byte-range into [file] at [start].
/// Returns bytes landed; retries once when a range lands empty
/// (pola MDM: range kosong diulang dari ukuran disk).
Future<int> _downloadRange(
  String url,
  int start,
  int end,
  RandomAccessFile handle,
  void Function(int) onBytes,
  CancelToken? cancelToken,
) async {
  for (var attempt = 0; attempt < 2; attempt++) {
    final client = HttpClient();
    client.userAgent = _ua;
    try {
      final req = await client.getUrl(Uri.parse(url));
      req.headers.set('Range', 'bytes=$start-$end');
      final resp = await req.close();
      if (resp.statusCode != 206 && resp.statusCode != 200) {
        await resp.drain<List<int>>([]);
        throw HttpException('HTTP ${resp.statusCode}');
      }
      var landed = 0;
      var pos = start;
      await handle.setPosition(pos);
      await for (final chunk in resp) {
        if (cancelToken?.isCancelled == true) {
          throw DioException(
            requestOptions: RequestOptions(),
            type: DioExceptionType.cancel,
          );
        }
        await handle.writeFrom(chunk);
        landed += chunk.length;
        pos += chunk.length;
        onBytes(chunk.length);
      }
      if (landed > 0) return landed;
      // Empty range: retry once (server sometimes answers empty).
    } finally {
      client.close(force: true);
    }
  }
  return 0;
}

/// Multi-connection chunked download, pola MDM:
/// probe 1 byte -> bagi file jadi [connections] segmen Range ->
/// semua segmen jalan bareng, tulis di offset masing-masing.
Future<void> _downloadChunked(
  String url,
  File target,
  int total,
  int connections,
  void Function(int received, int total) onProgress,
  CancelToken? cancelToken,
) async {
  final n = connections.clamp(2, 60);
  final chunkSize = (total / n).ceil();
  final handle = await target.open(mode: FileMode.write);
  await handle.truncate(total);
  await handle.close();
  var received = 0;
  void onBytes(int b) {
    received += b;
    onProgress(received, total);
  }

  final jobs = <Future<int>>[];
  final ranges = <(int, int)>[];
  for (var i = 0; i < n; i++) {
    final start = i * chunkSize;
    if (start >= total) break;
    final end = (start + chunkSize - 1).clamp(0, total - 1);
    ranges.add((start, end));
    jobs.add(
      () async {
        final h = await target.open(mode: FileMode.write);
        try {
          return await _downloadRange(
            url,
            start,
            end,
            h,
            onBytes,
            cancelToken,
          );
        } finally {
          await h.close();
        }
      }(),
    );
  }
  final landed = await Future.wait(jobs);
  // A segment that came up short gets one retry for its missing tail.
  for (var i = 0; i < landed.length; i++) {
    final (start, end) = ranges[i];
    final expected = end - start + 1;
    if (landed[i] < expected) {
      final h = await target.open(mode: FileMode.write);
      try {
        await _downloadRange(
          url,
          start + landed[i],
          end,
          h,
          onBytes,
          cancelToken,
        );
      } finally {
        await h.close();
      }
    }
  }
  onProgress(total, total);
}

/// Lanjutkan unduhan yang terhenti: GET Range bytes=received- lalu
/// tempel (append) ke file parsial. Kalau server mengabaikan Range
/// (200, bukan 206), mulai ulang dari 0.
Future<void> resumeDownload(
  String url,
  String path,
  int received,
  int total,
  void Function(int received, int total) onProgress,
  CancelToken? cancelToken,
) async {
  final client = HttpClient();
  client.userAgent = _ua;
  try {
    final req = await client.getUrl(Uri.parse(url));
    req.headers.set('Range', 'bytes=$received-');
    final resp = await req.close();
    if (resp.statusCode != 206 && resp.statusCode != 200) {
      await resp.drain<List<int>>([]);
      throw HttpException('HTTP ${resp.statusCode}');
    }
    // Server mengabaikan Range: mulai ulang dari 0.
    var start = received;
    if (resp.statusCode == 200 && received > 0) start = 0;
    final file = File(path);
    final handle = await file.open(
      mode: start == 0 ? FileMode.write : FileMode.append,
    );
    var landed = start;
    try {
      await for (final chunk in resp) {
        if (cancelToken?.isCancelled == true) {
          throw DioException(
            requestOptions: RequestOptions(),
            type: DioExceptionType.cancel,
          );
        }
        await handle.writeFrom(chunk);
        landed += chunk.length;
        onProgress(landed, total);
      }
    } finally {
      await handle.close();
    }
  } finally {
    client.close(force: true);
  }
}

Future<void> _downloadSingle(
  String url,
  String path,
  void Function(int received, int total) onProgress,
  CancelToken? cancelToken,
) async {
  final dio = Dio();
  await dio.download(
    url,
    path,
    onReceiveProgress: onProgress,
    cancelToken: cancelToken,
    options: Options(
      headers: {'User-Agent': _ua},
      validateStatus: (_) => true,
    ),
  );
}

/// Download one candidate into the FinalLink folder.
/// MEGA candidates arrive encrypted and are decrypted after download
/// (single connection: the cipher state depends on the byte offset).
/// Everything else uses the multi-connection chunked engine when the
/// server supports Range, mirroring MDM's 30–60 connection mode.
Future<String> downloadCandidate(
  Candidate c,
  String platformLabel, {
  required void Function(int received, int total) onProgress,
  CancelToken? cancelToken,
  int connections = 32,
  String? targetPath,
}) async {
  var name = sanitizeName(c.title);
  if (!name.toLowerCase().endsWith('.${c.ext.toLowerCase()}') &&
      c.ext.isNotEmpty &&
      c.ext != 'bin') {
    name = '$name.${c.ext}';
  }
  var target = targetPath != null
      ? File(targetPath)
      : File(await uniqueTargetPath(name));

  if (c.isMegaEncrypted && c.megaLink != null) {
    final encFile = File('${target.path}.enc');
    await _downloadSingle(c.url, encFile.path, onProgress, cancelToken);
    await megaDecryptFile(encFile, target, c.megaLink!.key);
    await encFile.delete();
  } else {
    final probe = await probeUrl(c.url);
    final canChunk = probe != null &&
        probe.acceptRanges &&
        probe.total >= 2 * 1024 * 1024;
    if (canChunk) {
      await _downloadChunked(
        c.url,
        target,
        probe.total,
        connections,
        onProgress,
        cancelToken,
      );
    } else {
      await _downloadSingle(c.url, target.path, onProgress, cancelToken);
    }
  }

  final size = await target.length();
  final items = await loadHistory();
  items.insert(
    0,
    HistoryItem(
      title: c.title,
      url: c.url,
      path: target.path,
      size: size,
      date: DateTime.now(),
      platform: platformLabel,
    ),
  );
  await saveHistory(items.take(200).toList());
  return target.path;
}
