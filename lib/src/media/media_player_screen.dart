import 'package:flutter/material.dart';
import 'package:media_kit_video/media_kit_video.dart';

import 'media_service.dart';

String _fmt(Duration d) {
  final m = d.inMinutes;
  final s = d.inSeconds % 60;
  return '$m:${s.toString().padLeft(2, '0')}';
}

/// Layar pemutar penuh: video (atau sampul audio) + kontrol
/// putar/jeda, slider posisi, volume, lanjut/sebelumnya.
class MediaPlayerScreen extends StatefulWidget {
  const MediaPlayerScreen({super.key, required this.service});
  final MediaPlayerService service;

  @override
  State<MediaPlayerScreen> createState() => _MediaPlayerScreenState();
}

class _MediaPlayerScreenState extends State<MediaPlayerScreen> {
  VideoController? _videoController;
  double _volume = 1.0;

  @override
  void initState() {
    super.initState();
    _maybeAttachVideo();
    widget.service.addListener(_onServiceChanged);
  }

  void _onServiceChanged() {
    final track = widget.service.current;
    final player = widget.service.player;
    if (track != null && track.isVideo && player != null) {
      if (_videoController == null) {
        setState(() => _videoController = VideoController(player));
      }
    } else if (_videoController != null) {
      setState(() {
        _videoController = null;
      });
    }
  }

  void _maybeAttachVideo() {
    final track = widget.service.current;
    final player = widget.service.player;
    if (track != null && track.isVideo && player != null) {
      _videoController = VideoController(player);
    }
  }

  @override
  void dispose() {
    widget.service.removeListener(_onServiceChanged);
    super.dispose();
  }

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: widget.service,
      builder: (context, _) {
        final service = widget.service;
        final track = service.current;
        if (track == null) {
          return Scaffold(
            appBar: AppBar(title: const Text('Pemutar')),
            body: const Center(child: Text('Belum ada media diputar.')),
          );
        }
        final pos = service.position;
        final dur = service.duration;
        final maxMs = dur.inMilliseconds > 0
            ? dur.inMilliseconds.toDouble()
            : 1.0;
        return Scaffold(
          appBar: AppBar(
            title: Text(
              track.title,
              maxLines: 1,
              overflow: TextOverflow.ellipsis,
            ),
          ),
          body: Column(
            children: [
              Expanded(
                child: track.isVideo && _videoController != null
                    ? Video(controller: _videoController!)
                    : Center(
                        child: Column(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            const Icon(
                              Icons.music_note,
                              size: 120,
                              color: Colors.white38,
                            ),
                            const SizedBox(height: 16),
                            Padding(
                              padding: const EdgeInsets.symmetric(
                                horizontal: 24,
                              ),
                              child: Text(
                                track.title,
                                textAlign: TextAlign.center,
                                style: const TextStyle(fontSize: 18),
                              ),
                            ),
                          ],
                        ),
                      ),
              ),
              Padding(
                padding: const EdgeInsets.symmetric(horizontal: 16),
                child: Column(
                  children: [
                    Slider(
                      value: pos.inMilliseconds
                          .toDouble()
                          .clamp(0.0, maxMs),
                      max: maxMs,
                      onChanged: (v) =>
                          service.seek(Duration(milliseconds: v.round())),
                    ),
                    Row(
                      mainAxisAlignment: MainAxisAlignment.spaceBetween,
                      children: [
                        Text(_fmt(pos)),
                        Text(_fmt(dur)),
                      ],
                    ),
                    const SizedBox(height: 8),
                    Row(
                      mainAxisAlignment: MainAxisAlignment.center,
                      children: [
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
                          icon: const Icon(Icons.skip_previous, size: 36),
                          onPressed: service.canPrev
                              ? () => service.prev()
                              : null,
                        ),
                        const SizedBox(width: 16),
                        IconButton(
                          icon: Icon(
                            service.playing
                                ? Icons.pause_circle_filled
                                : Icons.play_circle_filled,
                            size: 64,
                          ),
                          onPressed: () => service.toggle(),
                        ),
                        const SizedBox(width: 16),
                        IconButton(
                          icon: const Icon(Icons.skip_next, size: 36),
                          onPressed: service.canNext
                              ? () => service.next()
                              : null,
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
                      ],
                    ),
                    Row(
                      children: [
                        const Icon(Icons.volume_down),
                        Expanded(
                          child: Slider(
                            value: _volume,
                            onChanged: (v) {
                              setState(() => _volume = v);
                              service.setVolume(v * 100);
                            },
                          ),
                        ),
                        const Icon(Icons.volume_up),
                      ],
                    ),
                    const SizedBox(height: 8),
                  ],
                ),
              ),
            ],
          ),
        );
      },
    );
  }
}

/// Bar mini di atas tab bar — muncul saat ada media diputar.
class MiniPlayerBar extends StatelessWidget {
  const MiniPlayerBar({
    super.key,
    required this.service,
    required this.onTap,
  });
  final MediaPlayerService service;
  final VoidCallback onTap;

  @override
  Widget build(BuildContext context) {
    return ListenableBuilder(
      listenable: service,
      builder: (context, _) {
        final track = service.current;
        if (track == null) return const SizedBox.shrink();
        final pos = service.position;
        final dur = service.duration;
        final progress = dur.inMilliseconds > 0
            ? (pos.inMilliseconds / dur.inMilliseconds).clamp(0.0, 1.0)
            : 0.0;
        return Material(
          color: Theme.of(context).colorScheme.surfaceContainerHighest,
          child: InkWell(
            onTap: onTap,
            child: Column(
              mainAxisSize: MainAxisSize.min,
              children: [
                Padding(
                  padding: const EdgeInsets.symmetric(
                    horizontal: 8,
                    vertical: 4,
                  ),
                  child: Row(
                    children: [
                      Icon(
                        track.isVideo ? Icons.movie : Icons.music_note,
                      ),
                      const SizedBox(width: 8),
                      Expanded(
                        child: Text(
                          track.title,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                      ),
                      IconButton(
                        icon: Icon(
                          service.playing ? Icons.pause : Icons.play_arrow,
                        ),
                        onPressed: () => service.toggle(),
                      ),
                      IconButton(
                        icon: const Icon(Icons.close),
                        onPressed: () => service.stop(),
                      ),
                    ],
                  ),
                ),
                LinearProgressIndicator(
                  value: progress,
                  minHeight: 2,
                ),
              ],
            ),
          ),
        );
      },
    );
  }
}
