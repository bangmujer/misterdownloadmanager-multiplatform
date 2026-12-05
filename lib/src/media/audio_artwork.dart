import 'dart:typed_data';

/// Ekstrak gambar sampul (frame APIC) dari file MP3 ber-tag ID3v2.
///
/// Port v1.0.85 MDM iOS ("embedded artwork"): iOS memakai AVFoundation
/// yang membaca sampul semua format; di Flutter tidak ada pustaka
/// penanda audio, jadi parser kecil ini membaca tag ID3v2.3/ID3v2.4
/// langsung dari byte file (hanya 1 MB pertama yang perlu dibaca).
/// Mengembalikan byte gambar (JPEG/PNG) atau null bila tidak ada
/// sampul. Video (frame pertama) TIDAK didukung — butuh ffmpeg yang
/// tidak ada di HP; dicatat jujur di LIMITATIONS.md.
Uint8List? extractMp3Artwork(Uint8List bytes) {
  if (bytes.length < 10) return null;
  if (bytes[0] != 0x49 || bytes[1] != 0x44 || bytes[2] != 0x33) {
    return null; // bukan "ID3"
  }
  final version = bytes[3];
  if (version != 3 && version != 4) return null;
  final tagSize = _synchsafe(bytes, 6);
  var offset = 10;
  final end = (10 + tagSize).clamp(10, bytes.length);
  while (offset + 10 <= end) {
    final id = String.fromCharCodes(bytes.sublist(offset, offset + 4));
    if (id.codeUnitAt(0) == 0) break; // padding
    final size = version == 4
        ? _synchsafe(bytes, offset + 4)
        : _be32(bytes, offset + 4);
    if (size <= 0 || offset + 10 + size > bytes.length) break;
    if (id == 'APIC') {
      final art = _parseApic(bytes.sublist(offset + 10, offset + 10 + size));
      if (art != null) return art;
    }
    offset += 10 + size;
  }
  return null;
}

int _synchsafe(Uint8List b, int off) =>
    ((b[off] & 0x7F) << 21) |
    ((b[off + 1] & 0x7F) << 14) |
    ((b[off + 2] & 0x7F) << 7) |
    (b[off + 3] & 0x7F);

int _be32(Uint8List b, int off) =>
    (b[off] << 24) | (b[off + 1] << 16) | (b[off + 2] << 8) | b[off + 3];

/// APIC: [encoding 1B][MIME 0-terminated][tipe 1B][deskripsi
/// 0-terminated][data gambar]. Deskripsi berakhir 2 byte nol untuk
/// UTF-16 (encoding 1/2), 1 byte untuk lainnya.
Uint8List? _parseApic(Uint8List frame) {
  if (frame.length < 4) return null;
  final encoding = frame[0];
  var i = 1;
  while (i < frame.length && frame[i] != 0) {
    i++;
  }
  if (i >= frame.length) return null;
  i++; // lewati ujung MIME
  if (i >= frame.length) return null;
  i++; // lewati tipe gambar
  if (encoding == 1 || encoding == 2) {
    // Deskripsi UTF-16: cari dua byte nol berurutan.
    while (i + 1 < frame.length && !(frame[i] == 0 && frame[i + 1] == 0)) {
      i += 2;
    }
    i += 2;
  } else {
    while (i < frame.length && frame[i] != 0) {
      i++;
    }
    i++;
  }
  if (i >= frame.length) return null;
  final art = frame.sublist(i);
  return art.isEmpty ? null : Uint8List.fromList(art);
}
