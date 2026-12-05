import 'dart:async';
import 'dart:math';

import 'package:flutter/foundation.dart';
import 'package:media_kit/media_kit.dart';

/// Mode ulang antrean (port v1.0.87 MDM iOS): mati, ulang semua,
/// ulang satu lagu.
enum MdmRepeatMode { off, all, one }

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
  // Acak + ulang (port v1.0.87): acak memilih lagu berikut secara
  // acak (bukan lagu yang sedang diputar); riwayat dipakai tombol
  // sebelumnya supaya kembali ke lagu yang baru saja diputar.
  MdmRepeatMode _repeat = MdmRepeatMode.off;
  bool _shuffle = false;
  final List<int> _history = [];
  final Random _random = Random();

  List<MediaTrack> get queue => List.unmodifiable(_queue);
  int get index => _index;
  MediaTrack? get current =>
      _index >= 0 && _index < _queue.length ? _queue[_index] : null;
  bool get playing => _playing;
  Duration get position => _position;
  Duration get duration => _duration;
  bool get hasTrack => current != null;
  Player? get player => _player;
  MdmRepeatMode get repeat => _repeat;
  bool get shuffle => _shuffle;
  bool get canPrev => _shuffle ? _history.isNotEmpty : _index > 0;
  bool get canNext =>
      _queue.length > 1 ||
      _repeat == MdmRepeatMode.one ||
      _repeat == MdmRepeatMode.all;

  /// Acak: mati -> nyala (riwayat dibersihkan saat dimatikan).
  void toggleShuffle() {
    _shuffle = !_shuffle;
    if (!_shuffle) _history.clear();
    notifyListeners();
  }

  /// Ulang: mati -> semua -> satu -> mati.
  void toggleRepeat() {
    _repeat = _repeat == MdmRepeatMode.off
        ? MdmRepeatMode.all
        : _repeat == MdmRepeatMode.all
            ? MdmRepeatMode.one
            : MdmRepeatMode.off;
    notifyListeners();
  }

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
      if (done) unawaited(_onTrackCompleted());
    });
  }

  Future<void> _onTrackCompleted() async {
    if (_repeat == MdmRepeatMode.one) {
      await _openCurrent();
      return;
    }
    await next();
  }

  Future<void> playQueue(List<MediaTrack> tracks, int index) async {
    await _ensurePlayer();
    _queue = tracks;
    _index = index;
    _history.clear();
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
    if (_queue.isEmpty) return;
    if (_shuffle && _queue.length > 1) {
      _history.add(_index);
      int n;
      do {
        n = _random.nextInt(_queue.length);
      } while (n == _index);
      _index = n;
      await _openCurrent();
      return;
    }
    if (_index + 1 < _queue.length) {
      _index++;
      await _openCurrent();
    } else if (_repeat == MdmRepeatMode.all) {
      _index = 0;
      await _openCurrent();
    }
    // Ulang satu ditangani _onTrackCompleted; mati + di ujung: diam.
  }

  Future<void> prev() async {
    if (_shuffle && _history.isNotEmpty) {
      _index = _history.removeLast();
      await _openCurrent();
      return;
    }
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
