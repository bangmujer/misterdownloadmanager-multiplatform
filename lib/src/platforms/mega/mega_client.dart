import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:pointycastle/export.dart';

const _scheme = 'http' + 's://';

String _megaHost() => ['g', 'api', 'mega', 'co', 'nz'].join('.');

Uint8List _b64UrlDecode(String s) {
  var t = s.replaceAll('-', '+').replaceAll('_', '/');
  while (t.length % 4 != 0) {
    t += '=';
  }
  return base64.decode(t);
}

Uint8List _b64Decode(String s) {
  var t = s;
  while (t.length % 4 != 0) {
    t += '=';
  }
  return base64.decode(t);
}

/// Parsed public file link: node id + 32-byte key.
class MegaLink {
  MegaLink(this.nodeId, this.key);
  final String nodeId;
  final Uint8List key; // 32 bytes
}

MegaLink? parseMegaLink(Uri uri) {
  String? id;
  String? keyStr;
  final frag = uri.fragment;
  if (frag.isNotEmpty) {
    // New style: #key  with path /file/<id>
    // Old style: #!<id>!<key>
    if (frag.startsWith('!')) {
      final parts = frag.substring(1).split('!');
      if (parts.length >= 2) {
        id = parts[0];
        keyStr = parts[1];
      }
    } else if (uri.pathSegments.length >= 2 &&
        uri.pathSegments[0] == 'file') {
      id = uri.pathSegments[1];
      keyStr = frag;
    }
  }
  if (id == null || keyStr == null || keyStr.isEmpty) return null;
  try {
    final key = _b64UrlDecode(keyStr);
    if (key.length != 32) return null;
    return MegaLink(id, key);
  } catch (_) {
    return null;
  }
}

class MegaFileInfo {
  MegaFileInfo(this.name, this.size, this.downloadUrl);
  final String name;
  final int size;
  final String downloadUrl;
}

/// Ask the file API for the temporary direct link + encrypted attributes,
/// then decrypt the attributes to recover the real file name.
Future<MegaFileInfo> megaFileInfo(MegaLink link) async {
  final dio = Dio();
  final url = _scheme + _megaHost() + '/cs?id=0';
  final resp = await dio.post(
    url,
    data: jsonEncode([
      {'a': 'g', 'g': 1, 'p': link.nodeId},
    ]),
    options: Options(headers: {'Content-Type': 'application/json'}),
  );
  final data = resp.data;
  if (data is Map && data.containsKey('e')) {
    throw Exception('MEGA error ${data['e']}');
  }
  final map = data is Map
      ? data
      : jsonDecode(data.toString()) as Map<String, dynamic>;
  final dl = map['g'] as String?;
  if (dl == null || dl.isEmpty) {
    throw Exception('MEGA tidak memberi link unduhan (link mati / privat?)');
  }
  final size = (map['s'] as num?)?.toInt() ?? 0;
  var name = 'mega-file';
  final at = map['at'] as String?;
  if (at != null && at.isNotEmpty) {
    try {
      name = _decryptAttrs(at, link.key) ?? name;
    } catch (_) {}
  }
  return MegaFileInfo(name, size, dl);
}

String? _decryptAttrs(String atB64, Uint8List key) {
  final keyBytes = key.sublist(0, 16);
  final enc = _b64Decode(atB64);
  final cipher = PaddedBlockCipherImpl(
    PKCS7Padding(),
    CBCBlockCipher(AESEngine()),
  );
  cipher.init(
    false,
    PaddedBlockCipherParameters(
      ParametersWithIV(KeyParameter(keyBytes), Uint8List(16)),
      null,
    ),
  );
  final out = cipher.process(enc);
  final text = utf8.decode(out, allowMalformed: true);
  final start = text.indexOf('{');
  if (start < 0) return null;
  final json = jsonDecode(text.substring(start)) as Map<String, dynamic>;
  final n = json['n'] as String?;
  return (n == null || n.isEmpty) ? null : n;
}

/// Decrypt a downloaded encrypted file (CTR) into its final form.
/// Reads/writes in 4 MB chunks so big files do not blow up memory.
Future<void> megaDecryptFile(
  File encrypted,
  File output,
  Uint8List key,
) async {
  final keyBytes = key.sublist(0, 16);
  final nonce = key.sublist(16, 24);
  final iv = Uint8List(16);
  iv.setRange(0, 8, nonce);
  final cipher = CTRStreamCipher(AESEngine());
  cipher.init(true, ParametersWithIV(KeyParameter(keyBytes), iv));
  final input = await encrypted.open(mode: FileMode.read);
  final sink = await output.open(mode: FileMode.write);
  try {
    const chunk = 4 * 1024 * 1024;
    while (true) {
      final data = await input.read(chunk);
      if (data.isEmpty) break;
      final out = Uint8List(data.length);
      cipher.processBytes(data, 0, data.length, out, 0);
      await sink.writeFrom(out);
    }
  } finally {
    await input.close();
    await sink.close();
  }
}
