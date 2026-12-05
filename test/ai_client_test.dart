import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:image/image.dart' as img;
import 'package:misterdownloadmanager/src/ai/ai_client.dart';

void main() {
  test('compressImageBytes downscales large images and strips to JPEG', () {
    // Gambar uji 2000x1000 (PNG, ada metadata palsu via encoder).
    final src = img.Image(width: 2000, height: 1000);
    img.fill(src, color: img.ColorRgb8(10, 120, 200));
    final png = Uint8List.fromList(img.encodePng(src));
    final out = compressImageBytes(png);
    // Hasilnya JPEG (magic FF D8 FF).
    expect(out[0], 0xFF);
    expect(out[1], 0xD8);
    expect(out[2], 0xFF);
    final decoded = img.decodeImage(out)!;
    expect(decoded.width, lessThanOrEqualTo(1600));
    expect(decoded.height, lessThanOrEqualTo(1600));
    // Rasio dipertahankan: lebar 1600, tinggi 800.
    expect(decoded.width, 1600);
    expect(decoded.height, 800);
  });

  test('compressImageBytes keeps small images as JPEG without upscale', () {
    final src = img.Image(width: 100, height: 50);
    img.fill(src, color: img.ColorRgb8(200, 30, 30));
    final png = Uint8List.fromList(img.encodePng(src));
    final out = compressImageBytes(png);
    final decoded = img.decodeImage(out)!;
    expect(decoded.width, 100);
    expect(decoded.height, 50);
  });

  test('AiMessage.toApiJson embeds image as image_url part', () {
    final m = AiMessage(
      role: 'user',
      content: 'Apa isi gambar ini?',
      attachmentName: 'foto.jpg',
      attachmentMime: 'image/jpeg',
      attachmentB64: 'aGVsbG8=',
    );
    final j = m.toApiJson();
    expect(j['role'], 'user');
    final content = j['content'] as List;
    expect(content.length, 2);
    expect(content[0]['type'], 'text');
    expect(content[1]['type'], 'image_url');
    expect(
      (content[1]['image_url'] as Map)['url'],
      'data:image/jpeg;base64,aGVsbG8=',
    );
  });

  test('AiMessage round-trips through JSON', () {
    final m = AiMessage(
      role: 'assistant',
      content: 'Halo bro',
      promptTokens: 12,
      completionTokens: 5,
    );
    final back = AiMessage.fromJson(m.toJson());
    expect(back.role, 'assistant');
    expect(back.content, 'Halo bro');
    expect(back.promptTokens, 12);
    expect(back.completionTokens, 5);
  });
}
