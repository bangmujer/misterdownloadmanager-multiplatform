import 'dart:io';

import 'package:flutter/material.dart';
import 'package:youtube_explode_dart/youtube_explode_dart.dart';

import '../../core/download_engine.dart';
import '../../core/link_resolver.dart';
import '../../downloads/download_manager.dart';
import '../../downloads/muxer.dart';

class _PendingMerge {
  _PendingMerge({
    required this.videoJobId,
    required this.audioJobId,
    required this.title,
    required this.quality,
    required this.outputExt,
    required this.watchUrl,
  });
  final String videoJobId;
  final String audioJobId;
  final String title;
  final String quality;
  final String outputExt;
  final String watchUrl;
}

/// Label codec pendek (port v1.0.76–83 MDM iOS): avc1 -> H.264,
/// vp09/vp9 -> VP9, av01 -> AV1, mp4a -> AAC, opus -> Opus.
String shortCodecLabel(String raw) {
  final c = raw.toLowerCase();
  if (c.contains('avc1') || c.startsWith('avc.')) return 'H.264';
  if (c.contains('vp09') || c.contains('vp9')) return 'VP9';
  if (c.contains('av01')) return 'AV1';
  if (c.contains('mp4a')) return 'AAC';
  if (c.contains('opus')) return 'Opus';
  if (c.contains('vorbis')) return 'Vorbis';
  return raw.split('.').first;
}

/// Dedup baris video per resolusi (port v1.0.76–83): satu baris per
/// qualityLabel — H.264 didahulukan, lalu bitrate tertinggi; hasil
/// diurutkan H.264 dulu, lalu bitrate turun.
List<T> dedupVideoStreams<T extends VideoStreamInfo>(List<T> streams) {
  final byLabel = <String, T>{};
  for (final s in streams) {
    final cur = byLabel[s.qualityLabel];
    if (cur == null) {
      byLabel[s.qualityLabel] = s;
      continue;
    }
    final sH = s.videoCodec.toLowerCase().contains('avc1');
    final cH = cur.videoCodec.toLowerCase().contains('avc1');
    if (sH && !cH) {
      byLabel[s.qualityLabel] = s;
    } else if (sH == cH &&
        s.bitrate.bitsPerSecond > cur.bitrate.bitsPerSecond) {
      byLabel[s.qualityLabel] = s;
    }
  }
  final out = byLabel.values.toList();
  out.sort((a, b) {
    final aH = a.videoCodec.toLowerCase().contains('avc1') ? 0 : 1;
    final bH = b.videoCodec.toLowerCase().contains('avc1') ? 0 : 1;
    if (aH != bH) return aH - bH;
    return b.bitrate.bitsPerSecond.compareTo(a.bitrate.bitsPerSecond);
  });
  return out;
}

/// Tampilan YouTube: cari (Video | Musik), pilih kualitas, antre.
class YouTubeView extends StatefulWidget {
  const YouTubeView({super.key, required this.manager});
  final DownloadManager manager;

  @override
  State<YouTubeView> createState() => _YouTubeViewState();
}

class _YouTubeViewState extends State<YouTubeView> {
  final _yt = YoutubeExplode();
  final _queryCtrl = TextEditingController();
  int _mode = 0; // 0 Video, 1 Musik
  List<Video> _results = [];
  bool _busy = false;
  String? _error;
  bool _ffmpeg = false;
  final _merges = <String, _PendingMerge>{};

  @override
  void initState() {
    super.initState();
    _initFfmpeg();
    widget.manager.addListener(_checkMerges);
  }

  @override
  void dispose() {
    _yt.close();
    widget.manager.removeListener(_checkMerges);
    _queryCtrl.dispose();
    super.dispose();
  }

  Future<void> _initFfmpeg() async {
    final ok = await Muxer.ffmpegAvailable;
    if (mounted) setState(() => _ffmpeg = ok);
  }

  /// Gabung otomatis pasangan video-saja + audio-saja saat keduanya
  /// selesai (ffmpeg passthrough, tanpa re-encode).
  Future<void> _checkMerges() async {
    if (_merges.isEmpty) return;
    for (final entry in List.of(_merges.entries)) {
      final m = entry.value;
      final video = _findJob(m.videoJobId);
      final audio = _findJob(m.audioJobId);
      if (video == null || audio == null) continue;
      if (video.status != DownloadStatus.completed ||
          audio.status != DownloadStatus.completed) {
        continue;
      }
      _merges.remove(entry.key);
      try {
        final dir = await downloadDir();
        final safe = m.title.replaceAll(RegExp(r'[\\/:*?"<>|]'), '_');
        final out =
            '${dir.path}${Platform.pathSeparator}$safe (${m.quality}).${m.outputExt}';
        await Muxer.mux(
          videoPath: video.filePath!,
          audioPath: audio.filePath!,
          outputPath: out,
        );
        final size = await File(out).length();
        await saveHistory([
          ...await loadHistory(),
          HistoryItem(
            title: '$safe (${m.quality})',
            url: m.watchUrl,
            platform: 'YouTube',
            size: size,
            path: out,
            date: DateTime.now(),
          ),
        ]);
        try {
          await File(video.filePath!).delete();
          await File(audio.filePath!).delete();
        } catch (_) {}
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Video digabung: $safe (${m.quality})')),
        );
      } catch (e) {
        if (!mounted) return;
        ScaffoldMessenger.of(context).showSnackBar(
          SnackBar(content: Text('Gagal menggabung: $e')),
        );
      }
    }
  }

  DownloadJob? _findJob(String id) {
    for (final j in widget.manager.jobs) {
      if (j.id == id) return j;
    }
    return null;
  }

  Future<void> _search() async {
    final q = _queryCtrl.text.trim();
    if (q.isEmpty) return;
    FocusScope.of(context).unfocus();
    setState(() {
      _busy = true;
      _error = null;
      _results = [];
    });
    try {
      final list = await _yt.search.search(q);
      if (!mounted) return;
      setState(() => _results = list.toList());
    } catch (e) {
      if (!mounted) return;
      setState(() => _error = _friendlySearchError(e));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  String _friendlySearchError(Object e) {
    final msg = e.toString().toLowerCase();
    if (msg.contains('botguard') || msg.contains('potoken')) {
      return 'YouTube meminta verifikasi bot (PoToken) — coba lagi nanti '
          'atau ganti jaringan.';
    }
    return 'Pencarian gagal: ${e.toString().replaceFirst('Exception: ', '')}';
  }

  Future<void> _openCandidates(Video video) async {
    setState(() {
      _busy = true;
      _error = null;
    });
    try {
      final manifest = await _yt.videos.streamsClient.getManifest(video.id);
      if (!mounted) return;
      setState(() => _busy = false);
      final muxed = dedupVideoStreams(manifest.muxed.toList());
      final audioOnly = manifest.audioOnly.toList();
      final videoOnly = dedupVideoStreams(manifest.videoOnly.toList());
      final audio = _mode == 1;
      await showModalBottomSheet(
        context: context,
        isScrollControlled: true,
        builder: (ctx) => DraggableScrollableSheet(
          expand: false,
          initialChildSize: 0.7,
          builder: (ctx, scroll) => ListView(
            controller: scroll,
            padding: const EdgeInsets.all(16),
            children: [
              Text(
                video.title,
                style: const TextStyle(
                  fontSize: 16,
                  fontWeight: FontWeight.bold,
                ),
              ),
              Text(
                '${video.author} · ${_fmtDur(video.duration)}',
                style: const TextStyle(color: Colors.white70),
              ),
              const SizedBox(height: 12),
              if (audio) ...[
                const Text(
                  'Audio',
                  style: TextStyle(fontWeight: FontWeight.bold),
                ),
                for (final a in audioOnly)
                  _candidateTile(
                    '${a.bitrate.kiloBitsPerSecond.round()} kbps · '
                    '${a.container.name} · ${shortCodecLabel(a.audioCodec)}',
                    a.size.totalBytes,
                    () => _enqueue(
                      video,
                      a.url.toString(),
                      '${a.bitrate.kiloBitsPerSecond.round()} kbps',
                      a.container.name,
                      a.size.totalBytes,
                    ),
                  ),
                if (audioOnly.isEmpty)
                  const Text('Tidak ada aliran audio.'),
              ] else ...[
                const Text(
                  'Video (sudah ada suara)',
                  style: TextStyle(fontWeight: FontWeight.bold),
                ),
                for (final m in muxed)
                  _candidateTile(
                    '${m.qualityLabel} · ${m.container.name} · '
                    '${shortCodecLabel(m.videoCodec)}',
                    m.size.totalBytes,
                    () => _enqueue(
                      video,
                      m.url.toString(),
                      m.qualityLabel,
                      m.container.name,
                      m.size.totalBytes,
                    ),
                  ),
                if (muxed.isEmpty)
                  const Text('Tidak ada aliran gabungan.'),
                const SizedBox(height: 12),
                const Text(
                  'Video saja (kualitas lebih tinggi, digabung otomatis)',
                  style: TextStyle(fontWeight: FontWeight.bold),
                ),
                if (!_ffmpeg)
                  const Text(
                    'Butuh ffmpeg untuk menggabung video + audio — '
                    'tidak ditemukan di perangkat ini.',
                    style: TextStyle(color: Colors.orange),
                  )
                else if (videoOnly.isEmpty)
                  const Text('Tidak ada aliran video saja.')
                else
                  for (final v in videoOnly.take(6))
                    _candidateTile(
                      '${v.qualityLabel} · ${v.container.name} · '
                      '${shortCodecLabel(v.videoCodec)}',
                      v.size.totalBytes,
                      () => _enqueuePair(video, v, audioOnly),
                    ),
              ],
            ],
          ),
        ),
      );
    } catch (e) {
      if (!mounted) return;
      setState(() {
        _busy = false;
        _error = _friendlySearchError(e);
      });
    }
  }

  Widget _candidateTile(String label, int size, VoidCallback onTap) {
    return ListTile(
      title: Text(label),
      subtitle: Text(formatBytes(size)),
      trailing: const Icon(Icons.download),
      onTap: () {
        Navigator.pop(context);
        onTap();
      },
    );
  }

  void _enqueue(
    Video video,
    String url,
    String quality,
    String ext,
    int size,
  ) {
    widget.manager.enqueue(
      Candidate(
        title: video.title,
        quality: quality,
        ext: ext,
        url: url,
        size: size,
      ),
      'YouTube',
    );
    ScaffoldMessenger.of(context).showSnackBar(
      const SnackBar(content: Text('Ditambahkan ke antrean')),
    );
  }

  Future<void> _enqueuePair(
    Video video,
    VideoOnlyStreamInfo v,
    List<AudioOnlyStreamInfo> audioOnly,
  ) async {
    if (audioOnly.isEmpty) return;
    final bestAudio = audioOnly.reduce(
      (a, b) => a.bitrate.bitsPerSecond >= b.bitrate.bitsPerSecond ? a : b,
    );
    final videoJob = widget.manager.enqueue(
      Candidate(
        title: '${video.title} (video)',
        quality: v.qualityLabel,
        ext: v.container.name,
        url: v.url.toString(),
        size: v.size.totalBytes,
      ),
      'YouTube',
    );
    final audioJob = widget.manager.enqueue(
      Candidate(
        title: '${video.title} (audio)',
        quality: '${bestAudio.bitrate.kiloBitsPerSecond.round()} kbps',
        ext: bestAudio.container.name,
        url: bestAudio.url.toString(),
        size: bestAudio.size.totalBytes,
      ),
      'YouTube',
    );
    _merges[videoJob.id] = _PendingMerge(
      videoJobId: videoJob.id,
      audioJobId: audioJob.id,
      title: video.title,
      quality: v.qualityLabel,
      outputExt: v.container.name == 'webm' ? 'mkv' : 'mp4',
      watchUrl: 'https://www.youtube.com/watch?v=${video.id.value}',
    );
    if (!mounted) return;
    ScaffoldMessenger.of(context).showSnackBar(
      const SnackBar(
        content: Text(
          'Video + audio diunduh terpisah, digabung otomatis setelah selesai.',
        ),
      ),
    );
  }

  String _fmtDur(Duration? d) {
    if (d == null) return '';
    final m = d.inMinutes;
    final s = d.inSeconds % 60;
    return '$m:${s.toString().padLeft(2, '0')}';
  }

  @override
  Widget build(BuildContext context) {
    final results = _mode == 1
        ? _results.where((v) => (v.duration ?? Duration.zero).inSeconds > 0).toList()
        : _results;
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 12, 16, 0),
          child: Row(
            children: [
              Expanded(
                child: TextField(
                  controller: _queryCtrl,
                  decoration: const InputDecoration(
                    hintText: 'Cari video YouTube…',
                    border: OutlineInputBorder(),
                    isDense: true,
                    prefixIcon: Icon(Icons.search),
                  ),
                  textInputAction: TextInputAction.search,
                  onSubmitted: (_) => _search(),
                ),
              ),
              const SizedBox(width: 8),
              FilledButton(
                onPressed: _busy ? null : _search,
                child: const Text('Cari'),
              ),
            ],
          ),
        ),
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
          child: SegmentedButton<int>(
            segments: const [
              ButtonSegment(value: 0, label: Text('Video')),
              ButtonSegment(value: 1, label: Text('Musik')),
            ],
            selected: {_mode},
            onSelectionChanged: (s) => setState(() => _mode = s.first),
          ),
        ),
        if (_error != null)
          Padding(
            padding: const EdgeInsets.all(16),
            child: Text(_error!, style: const TextStyle(color: Colors.red)),
          ),
        if (_busy)
          const Padding(
            padding: EdgeInsets.all(24),
            child: CircularProgressIndicator(),
          ),
        Expanded(
          child: results.isEmpty && !_busy && _error == null
              ? const Center(
                  child: Text(
                    'Cari video atau lagu, lalu pilih kualitasnya.\n'
                    'Video 720p+ diunduh video + audio terpisah lalu '
                    'digabung otomatis (butuh ffmpeg).',
                    textAlign: TextAlign.center,
                  ),
                )
              : ListView.builder(
                  padding: const EdgeInsets.all(8),
                  itemCount: results.length,
                  itemBuilder: (context, i) {
                    final v = results[i];
                    return Card(
                      child: ListTile(
                        leading: ClipRRect(
                          borderRadius: BorderRadius.circular(4),
                          child: Image.network(
                            v.thumbnails.highResUrl,
                            width: 96,
                            height: 54,
                            fit: BoxFit.cover,
                            errorBuilder: (_, _, _) => const Icon(
                              Icons.play_circle,
                              size: 40,
                            ),
                          ),
                        ),
                        title: Text(
                          v.title,
                          maxLines: 2,
                          overflow: TextOverflow.ellipsis,
                        ),
                        subtitle: Text(
                          '${v.author} · ${_fmtDur(v.duration)}',
                        ),
                        trailing: const Icon(Icons.download),
                        onTap: () => _openCandidates(v),
                      ),
                    );
                  },
                ),
        ),
      ],
    );
  }
}
