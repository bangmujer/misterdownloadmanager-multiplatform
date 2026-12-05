import 'dart:io';

/// Gabung video + audio jadi satu file — port MediaMuxer iOS.
/// iOS memakai AVFoundation (AVMutableComposition + passthrough) yang
/// tidak ada di Android/Windows/Linux, jadi di Flutter jalurnya:
/// 1) ffmpeg sistem (desktop) bila terpasang — passthrough tanpa
///    re-encode (`-c copy`), sama hasilnya dengan preset Passthrough iOS;
/// 2) tanpa ffmpeg: unduhan tetap disimpan sebagai pasangan file dan
///    pengguna diberi tahu (atau pilih stream muxed YouTube yang sudah
///    tergabung dari server).
class Muxer {
  static Future<bool> get ffmpegAvailable async {
    try {
      final r = await Process.run('ffmpeg', ['-version']);
      return r.exitCode == 0;
    } catch (_) {
      return false;
    }
  }

  /// Gabung [videoPath] + [audioPath] ke [outputPath] tanpa re-encode.
  /// Melempar bila ffmpeg tidak ditemukan atau gagal.
  static Future<String> mux({
    required String videoPath,
    required String audioPath,
    required String outputPath,
  }) async {
    if (!await ffmpegAvailable) {
      throw Exception(
        'ffmpeg tidak ditemukan. Pasang ffmpeg untuk menggabungkan '
        'video + audio, atau unduh versi muxed (video+audio) saja.',
      );
    }
    final result = await Process.run('ffmpeg', [
      '-y',
      '-i',
      videoPath,
      '-i',
      audioPath,
      '-map',
      '0:v:0',
      '-map',
      '1:a:0',
      '-c',
      'copy',
      outputPath,
    ]);
    if (result.exitCode != 0) {
      throw Exception('ffmpeg gagal: ${(result.stderr as String).trim()}');
    }
    return outputPath;
  }
}
