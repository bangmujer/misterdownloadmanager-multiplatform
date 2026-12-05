import 'package:youtube_explode_dart/youtube_explode_dart.dart';

class YoutubeCandidate {
  YoutubeCandidate(this.title, this.quality, this.ext, this.url, this.size);
  final String title;
  final String quality;
  final String ext;
  final String url;
  final int size;
}

/// Video + audio streams for a video link, via the public player data.
class YoutubeClient {
  Future<List<YoutubeCandidate>> candidates(String url) async {
    final yt = YoutubeExplode();
    try {
      final video = await yt.videos.get(url);
      final manifest = await yt.videos.streamsClient.getManifest(url);
      final out = <YoutubeCandidate>[];
      final muxed = List.of(manifest.muxed)
        ..sort((a, b) => b.videoQuality.index - a.videoQuality.index);
      for (final s in muxed) {
        out.add(
          YoutubeCandidate(
            video.title,
            '${s.qualityLabel} (video+audio)',
            s.container.name,
            s.url.toString(),
            s.size.totalBytes,
          ),
        );
      }
      final audio = List.of(manifest.audioOnly)
        ..sort((a, b) => b.bitrate.compareTo(a.bitrate));
      if (audio.isNotEmpty) {
        final a = audio.first;
        out.add(
          YoutubeCandidate(
            video.title,
            'Audio saja (${a.bitrate.kiloBitsPerSecond.round()} kbps)',
            a.container.name,
            a.url.toString(),
            a.size.totalBytes,
          ),
        );
      }
      if (out.isEmpty) {
        throw Exception('Tidak ada stream yang bisa diunduh.');
      }
      return out;
    } finally {
      yt.close();
    }
  }
}
