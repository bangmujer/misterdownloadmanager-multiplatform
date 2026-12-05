import 'dart:io';
import 'dart:typed_data';

import 'package:flutter/material.dart';

import '../core/download_engine.dart';
import 'audio_artwork.dart';
import 'media_service.dart';

/// Tab Musik ala Spotify: daftar file audio (dari riwayat + folder
/// unduhan) + kartu "Sedang diputar". Ketuk lagu → antrean = semua
/// lagu, mulai dari yang diketuk.
class MusicTab extends StatefulWidget {
  const MusicTab({
    super.key,
    required this.service,
    required this.onOpenPlayer,
  });
  final MediaPlayerService service;
  final VoidCallback onOpenPlayer;

  @override
  State<MusicTab> createState() => _MusicTabState();
}

class _MusicTabState extends State<MusicTab> {
  List<MediaTrack> _tracks = [];
  final Map<String, Uint8List> _artwork = {};
  bool _busy = false;

  @override
  void initState() {
    super.initState();
    _load();
  }

  Future<void> _load() async {
    setState(() => _busy = true);
    try {
      final byPath = <String, MediaTrack>{};
      for (final h in await loadHistory()) {
        if (isAudioFile(h.path)) {
          byPath[h.path] = MediaTrack(h.title, h.path, h.size, false);
        }
      }
      try {
        final dir = await downloadDir();
        await for (final e in dir.list(recursive: true)) {
          if (e is File && isAudioFile(e.path)) {
            byPath.putIfAbsent(
              e.path,
              () => MediaTrack(
                e.path.split(Platform.pathSeparator).last,
                e.path,
                e.statSync().size,
                false,
              ),
            );
          }
        }
      } catch (_) {}
      if (!mounted) return;
      final tracks = byPath.values.toList()
        ..sort((a, b) => a.title.toLowerCase().compareTo(b.title.toLowerCase()));
      setState(() => _tracks = tracks);
      // Sampul MP3 (ID3 APIC, port v1.0.85): baca 1 MB pertama tiap
      // lagu .mp3; video tidak diambil sampulnya (butuh ffmpeg).
      for (final t in tracks) {
        if (!t.path.toLowerCase().endsWith('.mp3')) continue;
        try {
          final bytes = await File(
            t.path,
          ).openRead(0, 1024 * 1024).fold<Uint8List>(
            Uint8List(0),
            (a, c) => Uint8List.fromList([...a, ...c]),
          );
          final art = extractMp3Artwork(bytes);
          if (art != null && mounted) {
            setState(() => _artwork[t.path] = art);
          }
        } catch (_) {}
      }
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: widget.service,
      builder: (context, _) {
        final service = widget.service;
        final current = service.current;
        return ListView(
          padding: const EdgeInsets.all(16),
          children: [
            Row(
              children: [
                const Text(
                  'Musik',
                  style: TextStyle(fontSize: 20, fontWeight: FontWeight.bold),
                ),
                const Spacer(),
                IconButton(
                  icon: Icon(
                    Icons.shuffle,
                    color: service.shuffle
                        ? Theme.of(context).colorScheme.primary
                        : null,
                  ),
                  onPressed: () => service.toggleShuffle(),
                  tooltip: 'Acak',
                ),
                IconButton(
                  icon: Icon(
                    service.repeat == MdmRepeatMode.one
                        ? Icons.repeat_one
                        : Icons.repeat,
                    color: service.repeat != MdmRepeatMode.off
                        ? Theme.of(context).colorScheme.primary
                        : null,
                  ),
                  onPressed: () => service.toggleRepeat(),
                  tooltip: 'Ulang',
                ),
                IconButton(
                  icon: const Icon(Icons.refresh),
                  onPressed: _busy ? null : _load,
                  tooltip: 'Muat ulang',
                ),
              ],
            ),
            if (current != null && !current.isVideo) ...[
              const SizedBox(height: 8),
              Card(
                color: Theme.of(context).colorScheme.primaryContainer,
                child: ListTile(
                  leading: _artwork[current.path] != null
                      ? CircleAvatar(
                          backgroundImage: MemoryImage(
                            _artwork[current.path]!,
                          ),
                        )
                      : const Icon(Icons.music_note),
                  title: Text(
                    current.title,
                    maxLines: 1,
                    overflow: TextOverflow.ellipsis,
                  ),
                  subtitle: Text(
                    service.playing ? 'Sedang diputar' : 'Jeda',
                  ),
                  trailing: IconButton(
                    icon: Icon(
                      service.playing ? Icons.pause : Icons.play_arrow,
                    ),
                    onPressed: () => service.toggle(),
                  ),
                  onTap: widget.onOpenPlayer,
                ),
              ),
            ],
            const SizedBox(height: 8),
            if (_tracks.isEmpty && !_busy)
              const Padding(
                padding: EdgeInsets.only(top: 32),
                child: Center(
                  child: Text(
                    'Belum ada lagu.\nUnduh audio (MP3/M4A/FLAC) dulu, '
                    'lagu akan muncul di sini.',
                    textAlign: TextAlign.center,
                  ),
                ),
              )
            else
              for (var i = 0; i < _tracks.length; i++)
                Card(
                  child: ListTile(
                    leading: _artwork[_tracks[i].path] != null
                        ? CircleAvatar(
                            backgroundImage: MemoryImage(
                              _artwork[_tracks[i].path]!,
                            ),
                          )
                        : CircleAvatar(
                            child: Text(
                              _tracks[i].title.isNotEmpty
                                  ? _tracks[i].title[0].toUpperCase()
                                  : '?',
                            ),
                          ),
                    title: Text(
                      _tracks[i].title,
                      maxLines: 1,
                      overflow: TextOverflow.ellipsis,
                    ),
                    subtitle: Text(formatBytes(_tracks[i].size)),
                    trailing: IconButton(
                      icon: Icon(
                        current?.path == _tracks[i].path && service.playing
                            ? Icons.pause
                            : Icons.play_arrow,
                      ),
                      onPressed: () async {
                        if (current?.path == _tracks[i].path) {
                          await service.toggle();
                        } else {
                          await service.playQueue(_tracks, i);
                        }
                      },
                    ),
                    onTap: () async {
                      await service.playQueue(_tracks, i);
                      widget.onOpenPlayer();
                    },
                  ),
                ),
          ],
        );
      },
    );
  }
}
