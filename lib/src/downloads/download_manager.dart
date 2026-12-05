import 'dart:async';
import 'dart:convert';
import 'dart:io';

import 'package:dio/dio.dart';
import 'package:flutter/foundation.dart';
import 'package:path_provider/path_provider.dart';

import '../core/download_engine.dart';
import '../core/link_resolver.dart';
import '../platforms/mega/mega_client.dart';

enum DownloadStatus { queued, downloading, paused, completed, failed }

class DownloadJob {
  DownloadJob({
    required this.id,
    required this.title,
    required this.url,
    required this.ext,
    required this.size,
    required this.platformLabel,
    this.quality = '',
    this.isMegaEncrypted = false,
    this.megaNodeId,
    this.megaKeyB64,
    this.filePath,
    this.received = 0,
    this.status = DownloadStatus.queued,
    this.error,
  });

  final String id;
  final String title;
  final String url;
  final String ext;
  final int size;
  final String platformLabel;
  final String quality;
  final bool isMegaEncrypted;
  final String? megaNodeId;

  /// Kunci MEGA (32 byte) sebagai base64 standar — tersimpan lokal di
  /// file antrean milik app, sama seperti riwayat.
  final String? megaKeyB64;
  String? filePath;
  int received;
  DownloadStatus status;
  String? error;

  /// Kecepatan sesaat (byte/detik), dihitung dari jendela 500 ms.
  int speedBps = 0;

  MegaLink? get megaLink {
    if (megaNodeId == null || megaKeyB64 == null) return null;
    try {
      return MegaLink(megaNodeId!, base64.decode(megaKeyB64!));
    } catch (_) {
      return null;
    }
  }

  double get progress =>
      size > 0 ? (received / size).clamp(0.0, 1.0) : 0.0;

  Map<String, dynamic> toJson() => {
    'id': id,
    'title': title,
    'url': url,
    'ext': ext,
    'size': size,
    'platformLabel': platformLabel,
    'quality': quality,
    'isMegaEncrypted': isMegaEncrypted,
    'megaNodeId': megaNodeId,
    'megaKeyB64': megaKeyB64,
    'filePath': filePath,
    'received': received,
    'status': status.name,
    'error': error,
  };

  factory DownloadJob.fromJson(Map<String, dynamic> j) => DownloadJob(
    id: j['id']?.toString() ??
        DateTime.now().microsecondsSinceEpoch.toString(),
    title: j['title']?.toString() ?? 'file',
    url: j['url']?.toString() ?? '',
    ext: j['ext']?.toString() ?? '',
    size: (j['size'] as num?)?.toInt() ?? 0,
    platformLabel: j['platformLabel']?.toString() ?? '',
    quality: j['quality']?.toString() ?? '',
    isMegaEncrypted: j['isMegaEncrypted'] == true,
    megaNodeId: j['megaNodeId']?.toString(),
    megaKeyB64: j['megaKeyB64']?.toString(),
    filePath: j['filePath']?.toString(),
    received: (j['received'] as num?)?.toInt() ?? 0,
    status: _statusFrom(j['status']?.toString()),
    error: j['error']?.toString(),
  );

  static DownloadStatus _statusFrom(String? s) {
    switch (s) {
      case 'downloading':
      case 'paused':
        return DownloadStatus.paused;
      case 'failed':
        return DownloadStatus.failed;
      case 'completed':
        return DownloadStatus.completed;
      default:
        return DownloadStatus.queued;
    }
  }
}

/// Antrean unduhan: maks 3 unduhan jalan bareng, sisanya antre.
/// Jeda / lanjut memakai Range-append ke file parsial (MEGA selalu
/// mulai ulang dari 0 karena cipher-nya bergantung pada offset byte).
/// Antrean yang belum selesai tersimpan di file JSON lokal dan
/// dipulihkan saat app dibuka lagi (status jalan → jeda).
class DownloadManager extends ChangeNotifier {
  DownloadManager({this.maxConcurrent = 3, this.connections = 32});

  final int maxConcurrent;
  int connections;
  final List<DownloadJob> jobs = [];

  final Map<String, CancelToken> _tokens = {};
  final Set<String> _pausing = {};
  final Set<String> _cancelling = {};
  DateTime _lastNotify = DateTime.fromMillisecondsSinceEpoch(0);

  Future<File> _queueFile() async {
    final docs = await getApplicationDocumentsDirectory();
    return File('${docs.path}/mdm_download_queue.json');
  }

  Future<void> load() async {
    try {
      final f = await _queueFile();
      if (!await f.exists()) return;
      final list = jsonDecode(await f.readAsString()) as List;
      jobs.clear();
      for (final e in list) {
        final job = DownloadJob.fromJson(e as Map<String, dynamic>);
        if (job.status == DownloadStatus.completed) continue;
        if (job.filePath != null && job.received > 0) {
          final exists = await File(job.filePath!).exists();
          if (!exists) job.received = 0;
        }
        jobs.add(job);
      }
      notifyListeners();
    } catch (_) {}
  }

  Future<void> _save() async {
    try {
      final f = await _queueFile();
      final open = jobs
          .where((j) => j.status != DownloadStatus.completed)
          .toList();
      await f.writeAsString(
        jsonEncode(open.map((j) => j.toJson()).toList()),
      );
    } catch (_) {}
  }

  void _notifyThrottled() {
    final now = DateTime.now();
    if (now.difference(_lastNotify).inMilliseconds < 250) return;
    _lastNotify = now;
    notifyListeners();
  }

  DownloadJob enqueue(Candidate c, String platformLabel) {
    final job = DownloadJob(
      id: DateTime.now().microsecondsSinceEpoch.toString(),
      title: c.title,
      url: c.url,
      ext: c.ext,
      size: c.size,
      platformLabel: platformLabel,
      quality: c.quality,
      isMegaEncrypted: c.isMegaEncrypted,
      megaNodeId: c.megaLink?.nodeId,
      megaKeyB64:
          c.megaLink != null ? base64.encode(c.megaLink!.key) : null,
    );
    jobs.insert(0, job);
    _save();
    notifyListeners();
    _pump();
    return job;
  }

  void pause(DownloadJob job) {
    if (job.status != DownloadStatus.downloading) return;
    _pausing.add(job.id);
    _tokens[job.id]?.cancel();
  }

  void resume(DownloadJob job) {
    if (job.status != DownloadStatus.paused &&
        job.status != DownloadStatus.failed) {
      return;
    }
    if (job.isMegaEncrypted) {
      // MEGA: cipher bergantung pada offset — mulai ulang dari 0.
      job.received = 0;
      job.filePath = null;
    }
    job.error = null;
    job.status = DownloadStatus.queued;
    _save();
    notifyListeners();
    _pump();
  }

  void cancel(DownloadJob job) {
    if (job.status == DownloadStatus.downloading) {
      _cancelling.add(job.id);
      _tokens[job.id]?.cancel();
      return;
    }
    unawaited(_removeJob(job));
  }

  Future<void> _removeJob(DownloadJob job) async {
    jobs.remove(job);
    if (job.filePath != null) {
      try {
        await File(job.filePath!).delete();
      } catch (_) {}
      try {
        await File('${job.filePath!}.enc').delete();
      } catch (_) {}
    }
    await _save();
    notifyListeners();
  }

  void clearCompleted() {
    jobs.removeWhere((j) => j.status == DownloadStatus.completed);
    _save();
    notifyListeners();
  }

  void _pump() {
    final running = jobs
        .where((j) => j.status == DownloadStatus.downloading)
        .length;
    if (running >= maxConcurrent) return;
    DownloadJob? next;
    for (final j in jobs) {
      if (j.status == DownloadStatus.queued) {
        next = j;
        break;
      }
    }
    if (next == null) return;
    unawaited(_run(next));
  }

  Future<void> _run(DownloadJob job) async {
    job.status = DownloadStatus.downloading;
    job.error = null;
    final token = CancelToken();
    _tokens[job.id] = token;
    notifyListeners();
    final startedAt = DateTime.now();
    var lastReceived = job.received;
    var lastAt = startedAt;
    void onProgress(int received, int total) {
      job.received = received;
      final now = DateTime.now();
      final dt = now.difference(lastAt).inMilliseconds;
      if (dt > 500) {
        job.speedBps = ((received - lastReceived) * 1000) ~/ dt;
        lastReceived = received;
        lastAt = now;
      }
      _notifyThrottled();
    }

    try {
      job.filePath ??= await _targetPathFor(job);
      final candidate = Candidate(
        title: job.title,
        quality: job.quality,
        ext: job.ext,
        url: job.url,
        size: job.size,
        megaLink: job.megaLink,
        isMegaEncrypted: job.isMegaEncrypted,
      );
      if (job.isMegaEncrypted) {
        await downloadCandidate(
          candidate,
          job.platformLabel,
          targetPath: job.filePath,
          cancelToken: token,
          connections: connections,
          onProgress: onProgress,
        );
      } else if (job.received > 0 && job.size > 0) {
        // Sinkronkan dengan ukuran file di disk (sumber kebenaran
        // setelah app mati mendadak di tengah tulis).
        final onDisk =
            await File(job.filePath!).length().catchError((_) => 0);
        job.received = onDisk;
        if (job.received >= job.size) {
          await _markCompleted(job);
        } else {
          await resumeDownload(
            job.url,
            job.filePath!,
            job.received,
            job.size,
            onProgress,
            token,
          );
        }
      } else {
        await downloadCandidate(
          candidate,
          job.platformLabel,
          targetPath: job.filePath,
          cancelToken: token,
          connections: connections,
          onProgress: onProgress,
        );
      }
      if (job.status == DownloadStatus.downloading) {
        await _markCompleted(job);
      }
    } on DioException catch (e) {
      if (e.type == DioExceptionType.cancel) {
        if (_cancelling.remove(job.id)) {
          await _removeJob(job);
          _pump();
          return;
        }
        _pausing.remove(job.id);
        job.status = job.received > 0
            ? DownloadStatus.paused
            : DownloadStatus.queued;
        job.speedBps = 0;
      } else {
        job.status = DownloadStatus.failed;
        job.error = e.message ?? e.toString();
        job.speedBps = 0;
      }
    } catch (e) {
      job.status = DownloadStatus.failed;
      job.error = e.toString().replaceFirst('Exception: ', '');
      job.speedBps = 0;
    } finally {
      _tokens.remove(job.id);
      await _save();
      notifyListeners();
      _pump();
    }
  }

  Future<void> _markCompleted(DownloadJob job) async {
    job.status = DownloadStatus.completed;
    job.speedBps = 0;
    final items = await loadHistory();
    final size = job.size > 0 ? job.size : job.received;
    items.insert(
      0,
      HistoryItem(
        title: job.title,
        url: job.url,
        path: job.filePath!,
        size: size,
        date: DateTime.now(),
        platform: job.platformLabel,
      ),
    );
    await saveHistory(items);
  }

  Future<String> _targetPathFor(DownloadJob job) async {
    var name = sanitizeName(job.title);
    if (!name.toLowerCase().endsWith('.${job.ext.toLowerCase()}') &&
        job.ext.isNotEmpty &&
        job.ext != 'bin') {
      name = '$name.${job.ext}';
    }
    return uniqueTargetPath(name);
  }
}
