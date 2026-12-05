import 'package:flutter_test/flutter_test.dart';
import 'package:http_parser/http_parser.dart';
import 'package:youtube_explode_dart/youtube_explode_dart.dart';

import 'package:misterdownloadmanager/src/platforms/youtube/youtube_view.dart';

VideoOnlyStreamInfo _v({
  required String codec,
  required String label,
  required int bitrate,
}) {
  return VideoOnlyStreamInfo(
    VideoId('dQw4w9WgXcQ'),
    137,
    Uri.parse('https://example.com/v.mp4'),
    StreamContainer.mp4,
    FileSize(1000000),
    Bitrate(bitrate),
    codec,
    label,
    VideoQuality.high1080,
    VideoResolution(1920, 1080),
    Framerate(30),
    const [],
    MediaType('video', 'mp4', {'codecs': codec}),
  );
}

void main() {
  group('shortCodecLabel', () {
    test('avc1 -> H.264, vp09 -> VP9, av01 -> AV1, mp4a -> AAC', () {
      expect(shortCodecLabel('avc1.640028'), 'H.264');
      expect(shortCodecLabel('vp09.00.51.08'), 'VP9');
      expect(shortCodecLabel('av01.0.08M.08'), 'AV1');
      expect(shortCodecLabel('mp4a.40.2'), 'AAC');
      expect(shortCodecLabel('opus'), 'Opus');
    });
  });

  group('dedupVideoStreams', () {
    test('satu baris per resolusi, H.264 menang atas VP9', () {
      final out = dedupVideoStreams([
        _v(codec: 'vp09.00.51.08', label: '1080p', bitrate: 8000000),
        _v(codec: 'avc1.640028', label: '1080p', bitrate: 5000000),
        _v(codec: 'avc1.640028', label: '720p', bitrate: 3000000),
      ]);
      expect(out.map((s) => s.qualityLabel), ['1080p', '720p']);
      expect(out.first.videoCodec, contains('avc1'));
    });

    test('H.264 diurutkan dulu walau bitrate lebih kecil', () {
      final out = dedupVideoStreams([
        _v(codec: 'vp09.00.51.08', label: '2160p', bitrate: 20000000),
        _v(codec: 'avc1.640028', label: '1080p', bitrate: 5000000),
      ]);
      expect(out.first.qualityLabel, '1080p');
    });
  });
}
