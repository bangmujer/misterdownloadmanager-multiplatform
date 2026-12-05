import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';

import 'package:misterdownloadmanager/src/media/audio_artwork.dart';

Uint8List _synchsafe(int n) => Uint8List.fromList([
  (n >> 21) & 0x7F,
  (n >> 14) & 0x7F,
  (n >> 7) & 0x7F,
  n & 0x7F,
]);

Uint8List _be32(int n) => Uint8List.fromList([
  (n >> 24) & 0xFF,
  (n >> 16) & 0xFF,
  (n >> 8) & 0xFF,
  n & 0xFF,
]);

/// Tag ID3v2.[version] minimal dengan satu frame APIC berisi [image].
Uint8List _buildId3({required int version, required Uint8List image}) {
  final apicBody = Uint8List.fromList([
    0, // encoding ISO-8859-1
    ...'image/jpeg'.codeUnits, 0, // MIME
    3, // tipe: sampul depan
    0, // deskripsi kosong
    ...image,
  ]);
  final frameHeader = Uint8List.fromList([
    ...'APIC'.codeUnits,
    ...(version == 4 ? _synchsafe(apicBody.length) : _be32(apicBody.length)),
    0, 0, // flags
  ]);
  final frames = Uint8List.fromList([...frameHeader, ...apicBody]);
  return Uint8List.fromList([
    ...'ID3'.codeUnits,
    version, 0, // versi + revisi
    0, // flags
    ..._synchsafe(frames.length),
    ...frames,
  ]);
}

void main() {
  group('extractMp3Artwork', () {
    test('ID3v2.3 APIC -> byte gambar', () {
      final image = Uint8List.fromList([0xFF, 0xD8, 0xFF, 0xE0, 1, 2, 3]);
      final tag = _buildId3(version: 3, image: image);
      expect(extractMp3Artwork(tag), image);
    });

    test('ID3v2.4 APIC -> byte gambar', () {
      final image = Uint8List.fromList([0x89, 0x50, 0x4E, 0x47, 9, 9]);
      final tag = _buildId3(version: 4, image: image);
      expect(extractMp3Artwork(tag), image);
    });

    test('tanpa tag ID3 -> null', () {
      expect(extractMp3Artwork(Uint8List.fromList([1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11])), isNull);
    });

    test('tag ID3 tanpa APIC -> null', () {
      // Header ID3v2.3 kosong (ukuran 0).
      final tag = Uint8List.fromList([
        ...'ID3'.codeUnits, 3, 0, 0, 0, 0, 0, 0,
      ]);
      expect(extractMp3Artwork(tag), isNull);
    });
  });
}
