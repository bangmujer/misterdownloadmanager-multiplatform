import 'dart:async';

import 'package:flutter/foundation.dart';
import 'package:media_kit/media_kit.dart';

/// Satu trek media (dari riwayat atau folder unduhan).
class MediaTrack {
  MediaTrack(this.title, this.path, this.size, this.isVideo);
  final String title;
  final String path;
  final int size;
  final bool isVideo;
}

bool isVideoFile(String path) {
  final lower = path.toLowerCase();
  return lower.endsWith('.mp4') ||
      lower.endsWith('.mkv') ||
      lower.endsWith('.webm') ||
      lower.endsWith('.mov') ||
      lower.endsWith('.avi') ||
      lower.endsWith('.m4v') ||
      lower.endsWith('.3gp');
}

bool isAudioFile(String path) {
  final lower = path.toLowerCase();
  return lower.endsWith('.mp3') ||
      lower.endsWith('.m4a') ||
      lower.endsWith('.flac') ||
      lower.endsWith('.wav') ||
      lower.endsWith('.ogg') ||
      lower.endsWith('.opus') ||
      lower.endsWith('.aac');
}

bool isMediaFile(String path) => isVideoFile(path) || isAudioFile(path);

/// Pemutar media bersama (satu Player untuk semua tab). Player dibuat
/// malas — baru saat pengguna pertama kali memutar — supaya startup
/// dan test tidak menyentuh library native mpv.
class MediaPlayerService extends ChangeNotifier {
  Player? _player;
  List<MediaTrack> _queue = [];
  int _index = -1;
  bool _playing = false;
  Duration _position = Duration.zero;
  Duration _duration = Duration.zero;
  bool _initialized = false;
  StreamSubscription? _posSub;
  StreamSubscription? _durSub;
  StreamSubscription? _playingSub;
  StreamSubscription? _completedSub;

  List<MediaTrack> get queue => List.unmodifiable(_queue);
  int get index => _index;
  MediaTrack? get current =>
      _index >= 0 && _index < _queue.length ? _queue[_index] : null;
  bool get playing => _playing;
  Duration get position => _position;
  Duration get duration => _duration;
  bool get hasTrack => current != null;
  Player? get player => _player;

  Future<void> _ensurePlayer() async {
    if (_player != null) return;
    if (!_initialized) {
      try {
        MediaKit.ensureInitialized();
      } catch (_) {}
      _initialized = true;
    }
    final p = Player();
    _player = p;
    _posSub = p.stream.position.listen((d) {
      _position = d;
      notifyListeners();
    });
    _durSub = p.stream.duration.listen((d) {
      _duration = d;
      notifyListeners();
    });
    _playingSub = p.stream.playing.listen((v) {
      _playing = v;
      notifyListeners();
    });
    _completedSub = p.stream.completed.listen((done) {
      if (done) unawaited(next());
    });
  }

  Future<void> playQueue(List<MediaTrack> tracks, int index) async {
    await _ensurePlayer();
    _queue = tracks;
    _index = index;
    await _openCurrent();
  }

  Future<void> playSingle(MediaTrack track) async {
    await playQueue([track], 0);
  }

  Future<void> _openCurrent() async {
    final track = current;
    if (track == null || _player == null) return;
    _position = Duration.zero;
    _duration = Duration.zero;
    await _player!.open(Media(Uri.file(track.path).toString()));
    await _player!.play();
    notifyListeners();
  }

  Future<void> toggle() async {
    if (_player == null) return;
    if (_playing) {
      await _player!.pause();
    } else {
      await _player!.play();
    }
  }

  Future<void> next() async {
    if (_index + 1 < _queue.length) {
      _index++;
      await _openCurrent();
    }
  }

  Future<void> prev() async {
    if (_index > 0) {
      _index--;
      await _openCurrent();
    }
  }

  Future<void> seek(Duration d) async {
    await _player?.seek(d);
  }

  Future<void> setVolume(double v) async {
    await _player?.setVolume(v);
  }

  Future<void> stop() async {
    await _player?.stop();
    _index = -1;
    _playing = false;
    _position = Duration.zero;
    notifyListeners();
  }

  @override
  void dispose() {
    _posSub?.cancel();
    _durSub?.cancel();
    _playingSub?.cancel();
    _completedSub?.cancel();
    _player?.dispose();
    super.dispose();
  }
}
