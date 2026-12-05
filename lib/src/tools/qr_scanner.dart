import 'dart:typed_data';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:image/image.dart' as img;
import 'package:mobile_scanner/mobile_scanner.dart';
import 'package:zxing2/src/common/hybrid_binarizer.dart';
import 'package:zxing2/src/qrcode/decoder/error_correction_level.dart';
import 'package:zxing2/src/qrcode/encoder/encoder.dart';
import 'package:zxing2/src/qrcode/qrcode_reader.dart';
import 'package:zxing2/zxing2.dart';

/// Render isi [content] jadi kode QR (PNG). Dipakai berbagi file via
/// WiFi (FileSharingView) — perangkat tujuan memindai QR-nya.
/// Modul 8px + zona tenang 4 modul; level koreksi L.
Uint8List qrPngBytes(String content) {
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

/// Decode kode QR dari byte gambar (PNG/JPEG/dll).
/// Mengembalikan isi QR, atau null bila tidak ada QR yang terbaca.
String? decodeQrFromImageBytes(Uint8List bytes) {
  final decoded = img.decodeImage(bytes);
  if (decoded == null) return null;
  final rgba = decoded.convert(numChannels: 4);
  final pixels = Int32List(decoded.width * decoded.height);
  var i = 0;
  for (var y = 0; y < decoded.height; y++) {
    for (var x = 0; x < decoded.width; x++) {
      final p = rgba.getPixel(x, y);
      pixels[i++] =
          (0xFF << 24) |
          (p.r.toInt() << 16) |
          (p.g.toInt() << 8) |
          p.b.toInt();
    }
  }
  final source = RGBLuminanceSource(decoded.width, decoded.height, pixels);
  final bitmap = BinaryBitmap(HybridBinarizer(source));
  try {
    return QRCodeReader().decode(bitmap).text;
  } catch (_) {
    return null;
  }
}

/// Layar pindai QR: kamera (HP) + pilih gambar (semua platform).
/// Hasilnya dikembalikan lewat [onScanned] — pemanggil memutuskan
/// (buka di browser / unduh / salin).
class QrScannerScreen extends StatefulWidget {
  const QrScannerScreen({super.key, required this.onScanned});
  final void Function(String text) onScanned;

  @override
  State<QrScannerScreen> createState() => _QrScannerScreenState();
}

class _QrScannerScreenState extends State<QrScannerScreen> {
  bool _done = false;
  String? _fromImageError;

  void _handle(String? value) {
    if (value == null || value.isEmpty || _done) return;
    _done = true;
    widget.onScanned(value);
    Navigator.pop(context);
  }

  Future<void> _pickImage() async {
    final files = await FilePicker.pickFiles(type: FileType.image);
    final file = files.firstOrNull;
    if (file == null) return;
    final bytes = await file.readAsBytes();
    final value = decodeQrFromImageBytes(bytes);
    if (value == null) {
      if (!mounted) return;
      setState(() => _fromImageError = 'Tidak ada kode QR di gambar itu.');
      return;
    }
    _handle(value);
  }

  @override
  Widget build(BuildContext context) {
    return Scaffold(
      appBar: AppBar(
        title: const Text('Pindai QR'),
        actions: [
          IconButton(
            icon: const Icon(Icons.image),
            tooltip: 'Pilih gambar QR',
            onPressed: _pickImage,
          ),
        ],
      ),
      body: Column(
        children: [
          Expanded(
            child: MobileScanner(
              onDetect: (capture) {
                final value = capture.barcodes.isNotEmpty
                    ? capture.barcodes.first.rawValue
                    : null;
                _handle(value);
              },
            ),
          ),
          Padding(
            padding: const EdgeInsets.all(16),
            child: Column(
              children: [
                const Text(
                  'Arahkan kamera ke kode QR, atau ketuk ikon gambar '
                  'untuk memindai dari file.',
                  textAlign: TextAlign.center,
                ),
                if (_fromImageError != null) ...[
                  const SizedBox(height: 8),
                  Text(
                    _fromImageError!,
                    style: const TextStyle(color: Colors.red),
                  ),
                ],
              ],
            ),
          ),
        ],
      ),
    );
  }
}
