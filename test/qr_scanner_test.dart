import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;
import 'package:misterdownloadmanager/src/tools/qr_scanner.dart';
import 'package:zxing2/src/qrcode/decoder/error_correction_level.dart';
import 'package:zxing2/src/qrcode/encoder/encoder.dart';

/// Render matriks QR jadi PNG (modul 8px + zona tenang 4 modul).
Uint8List renderQrPng(String content) {
  final qr = Encoder.encode(content, ErrorCorrectionLevel.l);
  final m = qr.matrix!;
  const scale = 8;
  const quiet = 4;
  final size = (m.width + quiet * 2) * scale;
  final image = img.Image(width: size, height: size);
  img.fill(image, color: img.ColorRgb8(255, 255, 255));
  for (var y = 0; y < m.height; y++) {
    for (var x = 0; x < m.width; x++) {
      if (m.get(x, y) == 1) {
        img.fillRect(
          image,
          x1: (x + quiet) * scale,
          y1: (y + quiet) * scale,
          x2: (x + quiet + 1) * scale - 1,
          y2: (y + quiet + 1) * scale - 1,
          color: img.ColorRgb8(0, 0, 0),
        );
      }
    }
  }
  return Uint8List.fromList(img.encodePng(image));
}

void main() {
  test('QR round-trip: encode -> PNG -> decode returns the text', () {
    const text = 'https://example.com/unduh?file=lagu.mp3';
    final png = renderQrPng(text);
    expect(decodeQrFromImageBytes(png), text);
  });

  test('QR decode returns null for an image without a QR code', () {
    final blank = img.Image(width: 200, height: 200);
    img.fill(blank, color: img.ColorRgb8(255, 255, 255));
    final png = Uint8List.fromList(img.encodePng(blank));
    expect(decodeQrFromImageBytes(png), isNull);
  });

  test('QR decode returns null for non-image bytes', () {
    expect(decodeQrFromImageBytes(Uint8List.fromList([1, 2, 3, 4])), isNull);
  });
}
