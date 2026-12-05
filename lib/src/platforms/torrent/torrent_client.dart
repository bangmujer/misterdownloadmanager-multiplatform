import 'dart:async';
import 'dart:typed_data';

import 'package:dtorrent_parser/dtorrent_parser.dart';
import 'package:dtorrent_task/dtorrent_task.dart';

/// Bencode / magnet / tracker announce + unduhan peer — port
/// TorrentClient iOS (yang minimal: parse, announce HTTP, unduh
/// sekuensial satu peer). Di Flutter, unduhannya memakai dtorrent_task
/// (klien BitTorrent Dart penuh: banyak peer, DHT, uTP) — lebih mampu
/// dari port iOS. Tracker UDP tidak didukung di sini (sama seperti iOS).
class TorrentMeta {
  TorrentMeta(
    this.name,
    this.totalSize,
    this.files,
    this.announce,
    this.infoHashHex,
  );
  final String name;
  final int totalSize;
  final List<(String path, int size)> files;
  final List<String> announce;
  final String infoHashHex;
}

TorrentMeta metaFromTorrent(Torrent t) {
  final files = <(String, int)>[];
  for (final f in t.files) {
    files.add((f.path, f.length));
  }
  return TorrentMeta(
    t.name,
    t.length,
    files,
    t.announces.map((u) => u.toString()).toList(),
    t.infoHash,
  );
}

Future<TorrentMeta> parseTorrentBytes(Uint8List bytes) async {
  final t = await Torrent.parseFromBytes(bytes);
  return metaFromTorrent(t);
}

/// Parse magnet: infoHash (hex 40 atau base32), nama, tracker.
({String infoHashHex, String? name, List<String> trackers})? parseMagnet(
  String magnet,
) {
  final uri = Uri.tryParse(magnet);
  if (uri == null || uri.scheme != 'magnet') return null;
  String? hash;
  String? name;
  final trackers = <String>[];
  for (final e in uri.queryParametersAll.entries) {
    if (e.key == 'xt') {
      for (final v in e.value) {
        if (v.startsWith('urn:btih:')) {
          final h = v.substring('urn:btih:'.length);
          if (RegExp(r'^[0-9a-fA-F]{40}$').hasMatch(h)) {
            hash = h.toLowerCase();
          } else {
            try {
              final bytes = _base32Decode(h);
              if (bytes.length == 20) {
                hash = bytes
                    .map((b) => b.toRadixString(16).padLeft(2, '0'))
                    .join();
              }
            } catch (_) {}
          }
        }
      }
    } else if (e.key == 'dn') {
      name = e.value.firstOrNull;
    } else if (e.key == 'tr') {
      trackers.addAll(e.value);
    }
  }
  if (hash == null) return null;
  return (infoHashHex: hash, name: name, trackers: trackers);
}

Uint8List _base32Decode(String input) {
  const alphabet = 'ABCDEFGHIJKLMNOPQRSTUVWXYZ234567';
  final clean = input.toUpperCase().replaceAll('=', '');
  var buffer = 0;
  var bits = 0;
  final out = <int>[];
  for (final ch in clean.codeUnits) {
    final v = alphabet.indexOf(String.fromCharCode(ch));
    if (v < 0) throw const FormatException('base32 tidak valid');
    buffer = (buffer << 5) | v;
    bits += 5;
    if (bits >= 8) {
      bits -= 8;
      out.add((buffer >> bits) & 0xFF);
    }
  }
  return Uint8List.fromList(out);
}

/// Satu unduhan torrent (file .torrent atau magnet).
class TorrentDownload {
  TorrentDownload(this.meta, this.saveDir);
  final TorrentMeta meta;
  final String saveDir;

  TorrentTask? _task;
  Timer? _poll;
  final _progress =
      StreamController<(double progress, int downloaded, double speed)>
          .broadcast();

  Stream<(double, int, double)> get progressStream => _progress.stream;
  double progress = 0;
  int downloaded = 0;
  int peers = 0;
  bool get isRunning => _task != null && _task!.state == TaskState.running;

  Future<void> startFromTorrent(Torrent torrent) async {
    final task = TorrentTask.newTask(torrent, saveDir);
    _task = task;
    task.events.on<TaskCompleted>((_) => _poll?.cancel());
    task.events.on<AllComplete>((_) => _poll?.cancel());
    await task.start();
    _poll = Timer.periodic(const Duration(milliseconds: 500), (_) {
      progress = task.progress;
      downloaded = task.downloaded ?? 0;
      peers = task.connectedPeersNumber;
      if (!_progress.isClosed) {
        _progress.add((progress, downloaded, task.currentDownloadSpeed));
      }
    });
  }

  /// Ambil metadata torrent dari magnet lewat DHT (BEP 9).
  /// Melempar bila tidak ada peer yang menjawab dalam 3 menit.
  Future<Torrent> fetchMetadataFromMagnet(String infoHashHex) async {
    final dl = MetadataDownloader(infoHashHex);
    final completer = Completer<Torrent>();
    dl.events.on<MetaDataDownloadComplete>((e) async {
      try {
        final torrent = await Torrent.parseFromBytes(
          Uint8List.fromList(e.data),
        );
        if (!completer.isCompleted) completer.complete(torrent);
      } catch (err) {
        if (!completer.isCompleted) completer.completeError(err);
      }
    });
    dl.events.on<MetaDataDownloadFailed>((e) {
      if (!completer.isCompleted) {
        completer.completeError(Exception(e.error));
      }
    });
    await dl.startDownload();
    return completer.future.timeout(const Duration(minutes: 3));
  }

  void pause() => _task?.pause();

  void resume() => _task?.resume();

  Future<void> stop() async {
    _poll?.cancel();
    await _task?.stop();
    await _task?.dispose();
    _task = null;
    if (!_progress.isClosed) await _progress.close();
  }
}
