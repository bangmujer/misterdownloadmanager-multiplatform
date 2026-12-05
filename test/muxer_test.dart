import 'dart:io';

import 'package:flutter_test/flutter_test.dart';
import 'package:misterdownloadmanager/src/downloads/muxer.dart';

void main() {
  test('Muxer merges video + audio with ffmpeg passthrough', () async {
    if (!await Muxer.ffmpegAvailable) {
      // ignore: avoid_print
      print('SKIP: ffmpeg tidak ada di mesin ini');
      return;
    }
    final tmp = await Directory.systemTemp.createTemp('mdm-muxer-test');
    final video = File('${tmp.path}/v.mp4');
    final audio = File('${tmp.path}/a.m4a');
    final out = File('${tmp.path}/out.mp4');
    // Video 1 detik (testsrc) + audio 1 detik (sine).
    final v = await Process.run('ffmpeg', [
      '-y', '-f', 'lavfi', '-i', 'testsrc=duration=1:size=320x240:rate=10',
      '-c:v', 'libx264', '-pix_fmt', 'yuv420p', video.path,
    ]);
    expect(v.exitCode, 0, reason: v.stderr.toString());
    final a = await Process.run('ffmpeg', [
      '-y', '-f', 'lavfi', '-i', 'sine=frequency=440:duration=1',
      '-c:a', 'aac', audio.path,
    ]);
    expect(a.exitCode, 0, reason: a.stderr.toString());
    final merged = await Muxer.mux(
      videoPath: video.path,
      audioPath: audio.path,
      outputPath: out.path,
    );
    expect(merged, out.path);
    expect(await out.exists(), isTrue);
    expect(await out.length(), greaterThan(0));
    await tmp.delete(recursive: true);
  });
}
