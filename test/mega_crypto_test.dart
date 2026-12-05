import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:flutter_test/flutter_test.dart';
import 'package:pointycastle/export.dart';

import 'package:misterdownloadmanager/src/platforms/mega/mega_client.dart';

Uint8List _cbcEncryptRaw(Uint8List key16, Uint8List data) {
  final cipher = CBCBlockCipher(AESEngine());
  cipher.init(true, ParametersWithIV(KeyParameter(key16), Uint8List(16)));
  final out = Uint8List(data.length);
  var offset = 0;
  while (offset < data.length) {
    offset += cipher.processBlock(data, offset, out, offset);
  }
  return out;
}

Uint8List _ctrCrypt(Uint8List key16, Uint8List nonce8, Uint8List data) {
  final iv = Uint8List(16)..setRange(0, 8, nonce8);
  final cipher = CTRStreamCipher(AESEngine());
  cipher.init(true, ParametersWithIV(KeyParameter(key16), iv));
  final out = Uint8List(data.length);
  cipher.processBytes(data, 0, data.length, out, 0);
  return out;
}

void main() {
  test('unmerge/merge saling membalikkan', () {
    final merged = Uint8List.fromList(
      List.generate(32, (i) => i * 7 + 3),
    );
    expect(unmergeMegaKey(mergeMegaKey(merged)), merged);
    expect(mergeMegaKey(unmergeMegaKey(merged)), merged);
  });

  test('atribut MEGA terenkripsi lalu terbaca namanya', () {
    final aesKey = Uint8List.fromList(List.generate(16, (i) => i + 1));
    final plain = Uint8List(32);
    final payload = utf8.encode('MEGA{"n":"foto-liburan.mp4"}');
    plain.setRange(0, payload.length, payload);
    final enc = _cbcEncryptRaw(aesKey, plain);
    final atB64 = base64.encode(enc);
    expect(decryptMegaAttrs(atB64, aesKey), 'foto-liburan.mp4');
  });

  test('megaDecryptFile memulihkan file (kunci merged)', () async {
    final aesKey = Uint8List.fromList(List.generate(16, (i) => 0xA0 + i));
    final nonce = Uint8List.fromList([1, 2, 3, 4, 5, 6, 7, 8]);
    final unmerged = Uint8List(32)
      ..setRange(0, 16, aesKey)
      ..setRange(16, 24, nonce);
    final merged = mergeMegaKey(unmerged);
    final data = Uint8List.fromList(utf8.encode('isi file rahasia ' * 100));
    final enc = _ctrCrypt(aesKey, nonce, data);
    final dir = await Directory.systemTemp.createTemp('mega-test');
    final encFile = File('${dir.path}/x.enc')..writeAsBytesSync(enc);
    final outFile = File('${dir.path}/x.bin');
    await megaDecryptFile(encFile, outFile, merged);
    expect(await outFile.readAsBytes(), data);
    await dir.delete(recursive: true);
  });
}
