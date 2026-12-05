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

/// Kunci file MEGA tersimpan "merged": 16 byte pertama = AES key XOR
/// 16 byte kedua (MAC). Unmerge = XOR 16 byte pertama dengan 16 byte
/// kedua (port MegaClient iOS — tanpa ini dekripsi menghasilkan
/// sampah, dan nama file selalu jatuh ke 'mega-file').
Uint8List unmergeMegaKey(Uint8List merged) {
  if (merged.length < 32) return Uint8List.fromList(merged);
  final out = Uint8List.fromList(merged);
  for (var i = 0; i < 16; i++) {
    out[i] ^= out[16 + i];
  }
  return out;
}

/// Kebalikan unmerge (XOR adalah inversnya sendiri): dari kunci
/// terurai [aesKey | nonce | ...] kembali ke bentuk merged. Dipakai
/// untuk file dari folder, yang kuncinya sudah terurai saat dibaca
/// dari share-key — supaya jalur dekripsi biasa (yang meng-unmerge)
/// tetap bisa dipakai tanpa cabang khusus.
Uint8List mergeMegaKey(Uint8List unmerged) {
  if (unmerged.length < 32) return Uint8List.fromList(unmerged);
  final out = Uint8List.fromList(unmerged);
  for (var i = 0; i < 16; i++) {
    out[i] ^= out[16 + i];
  }
  return out;
}

Uint8List _cbcDecryptRaw(Uint8List key16, Uint8List data) {
  final cipher = CBCBlockCipher(AESEngine());
  cipher.init(false, ParametersWithIV(KeyParameter(key16), Uint8List(16)));
  final out = Uint8List(data.length);
  var offset = 0;
  while (offset < data.length) {
    offset += cipher.processBlock(data, offset, out, offset);
  }
  return out;
}

Uint8List _ecbDecryptRaw(Uint8List key16, Uint8List data) {
  final cipher = ECBBlockCipher(AESEngine());
  cipher.init(false, KeyParameter(key16));
  final out = Uint8List(data.length);
  var offset = 0;
  while (offset < data.length) {
    offset += cipher.processBlock(data, offset, out, offset);
  }
  return out;
}

/// Atribut MEGA: "MEGA" + JSON {"n": name}, NUL-padded, AES-CBC
/// tanpa padding (bukan PKCS7 — padding lama selalu melempar
/// sehingga nama tidak pernah terbaca).
String? decryptMegaAttrs(String atB64, Uint8List aesKey) {
  try {
    final enc = _b64Decode(atB64);
    if (enc.isEmpty || enc.length % 16 != 0) return null;
    final plain = _cbcDecryptRaw(aesKey, enc);
    if (plain.length < 4 ||
        plain[0] != 0x4D ||
        plain[1] != 0x45 ||
        plain[2] != 0x47 ||
        plain[3] != 0x41) {
      return null;
    }
    var end = 4;
    while (end < plain.length && plain[end] != 0) {
      end++;
    }
    final json =
        jsonDecode(utf8.decode(plain.sublist(4, end)))
            as Map<String, dynamic>;
    final n = json['n'] as String?;
    return (n == null || n.isEmpty) ? null : n;
  } catch (_) {
    return null;
  }
}

Map<String, dynamic> _asMap(dynamic data) {
  if (data is Map<String, dynamic>) return data;
  if (data is Map) {
    return data.map((k, v) => MapEntry(k.toString(), v));
  }
  return {};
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
      {'a': 'g', 'g': 1, 'ssl': 2, 'p': link.nodeId},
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
  final unmerged = unmergeMegaKey(key);
  return decryptMegaAttrs(atB64, unmerged.sublist(0, 16));
}

/// Decrypt a downloaded encrypted file (CTR) into its final form.
/// Reads/writes in 4 MB chunks so big files do not blow up memory.
Future<void> megaDecryptFile(
  File encrypted,
  File output,
  Uint8List key,
) async {
  final unmerged = unmergeMegaKey(key);
  final keyBytes = unmerged.sublist(0, 16);
  final nonce = unmerged.sublist(16, 24);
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

/// Satu file di dalam folder publik MEGA.
class MegaFolderNode {
  MegaFolderNode(
    this.handle,
    this.name,
    this.path,
    this.size,
    this.aesKey,
    this.nonce,
    this.rootHandle,
  );
  final String handle;
  final String name;

  /// Jalur lengkap di dalam folder (subfolder/nama).
  final String path;
  final int size;
  final Uint8List aesKey;
  final Uint8List nonce;
  final String rootHandle;

  /// Kunci 32 byte bentuk merged (supaya jalur dekripsi biasa bisa
  /// dipakai: unmerge di dalam akan mengembalikan aesKey + nonce ini).
  Uint8List get mergedKey {
    final unmerged = Uint8List(32);
    unmerged.setRange(0, 16, aesKey);
    unmerged.setRange(16, 24, nonce);
    return mergeMegaKey(unmerged);
  }
}

/// Link folder MEGA: /folder/<handle>#<16-byte key>.
({String handle, Uint8List key})? parseMegaFolderLink(Uri uri) {
  final segs = uri.pathSegments;
  if (segs.length < 2 || segs[0] != 'folder') return null;
  final handle = segs[1];
  final frag = uri.fragment;
  if (frag.isEmpty) return null;
  try {
    final key = _b64UrlDecode(frag);
    if (key.length != 16) return null;
    return (handle: handle, key: key);
  } catch (_) {
    return null;
  }
}

/// Kandidat kunci node dari field "k" ("handle:base64/..."): kunci
/// share yang cocok dulu, lalu semua share key (root dulu). Tiap
/// kandidat divalidasi dengan mendekripsi atribut node.
List<Uint8List> _nodeKeyCandidates(
  String keyField,
  Map<String, Uint8List> shareKeys,
  List<String> orderedHandles,
) {
  final out = <Uint8List>[];
  final seen = <String>{};
  void add(Uint8List k) {
    final s = base64.encode(k);
    if (seen.add(s)) out.add(k);
  }

  final entries = <(String, String)>[];
  for (final part in keyField.split('/')) {
    final kv = part.split(':');
    if (kv.length == 2) entries.add((kv[0], kv[1]));
  }
  for (final (h, b64) in entries) {
    final share = shareKeys[h];
    if (share == null) continue;
    try {
      final decoded = _b64UrlDecode(b64);
      if (decoded.length != 16 && decoded.length != 32) continue;
      add(_ecbDecryptRaw(share, decoded));
    } catch (_) {}
  }
  for (final (_, b64) in entries) {
    try {
      final decoded = _b64UrlDecode(b64);
      if (decoded.length != 16 && decoded.length != 32) continue;
      for (final h in orderedHandles) {
        final share = shareKeys[h];
        if (share == null) continue;
        try {
          add(_ecbDecryptRaw(share, decoded));
        } catch (_) {}
      }
    } catch (_) {}
  }
  return out;
}

String? _tryNodeName(
  String keyField,
  String attr,
  Map<String, Uint8List> shareKeys,
  List<String> orderedHandles, {
  required int wantBytes,
}) {
  for (final plain in _nodeKeyCandidates(
    keyField,
    shareKeys,
    orderedHandles,
  )) {
    if (plain.length != wantBytes) continue;
    final name = decryptMegaAttrs(attr, plain);
    if (name != null) return name;
  }
  return null;
}

(Uint8List, Uint8List, String)? _tryFileKey(
  String keyField,
  String attr,
  Map<String, Uint8List> shareKeys,
  List<String> orderedHandles,
) {
  for (final plain in _nodeKeyCandidates(
    keyField,
    shareKeys,
    orderedHandles,
  )) {
    if (plain.length != 32) continue;
    final unmerged = unmergeMegaKey(plain);
    final aesKey = unmerged.sublist(0, 16);
    final name = decryptMegaAttrs(attr, aesKey);
    if (name != null) {
      return (aesKey, unmerged.sublist(16, 24), name);
    }
  }
  return null;
}

/// Daftar file di folder publik MEGA: POST cs {"a":"f","c":1,"r":1}
/// dengan ?n=<root handle>, lalu buka share-key (ECB) + atribut
/// (CBC) tiap node — port resolveFolder MegaClient iOS.
Future<List<MegaFolderNode>> megaFolderFiles(
  String handle,
  Uint8List rootKey,
) async {
  final dio = Dio();
  final id = DateTime.now().microsecondsSinceEpoch % 1000000000;
  final url = '${_scheme + _megaHost()}/cs?id=$id&n=$handle';
  final resp = await dio.post(
    url,
    data: jsonEncode([
      {'a': 'f', 'c': 1, 'r': 1},
    ]),
    options: Options(headers: {'Content-Type': 'application/json'}),
  );
  final data = resp.data;
  final list = data is List
      ? data
      : (data is String ? jsonDecode(data) as List : []);
  if (list.isEmpty) throw Exception('MEGA tidak memberi daftar folder.');
  final first = list.first;
  if (first is num) throw Exception('MEGA menolak (kode $first).');
  final obj = _asMap(first);
  final rawNodes = (obj['f'] as List?) ?? [];

  final shareKeys = <String, Uint8List>{handle: rootKey};
  for (final entry in (obj['ok'] as List?) ?? []) {
    final m = _asMap(entry);
    final h = m['h']?.toString();
    final k = m['k']?.toString();
    if (h == null || k == null) continue;
    try {
      final decoded = _b64UrlDecode(k);
      if (decoded.length != 16) continue;
      shareKeys[h] = _ecbDecryptRaw(rootKey, decoded);
    } catch (_) {}
  }
  for (final entry in rawNodes) {
    final m = _asMap(entry);
    final h = m['h']?.toString();
    final sk = m['sk']?.toString();
    if (h == null || sk == null) continue;
    try {
      final decoded = _b64UrlDecode(sk);
      if (decoded.length != 16) continue;
      shareKeys[h] = _ecbDecryptRaw(rootKey, decoded);
    } catch (_) {}
  }
  final orderedHandles = shareKeys.keys.toList()..sort();
  orderedHandles.remove(handle);
  orderedHandles.insert(0, handle);

  final rawList = <Map<String, dynamic>>[];
  for (final entry in rawNodes) {
    final m = _asMap(entry);
    if (m['h'] == null || m['t'] == null || m['a'] == null) continue;
    rawList.add(m);
  }
  final parentOf = <String, String?>{};
  for (final m in rawList) {
    parentOf[m['h'].toString()] = m['p']?.toString();
  }
  final folderNames = <String, String>{};
  for (final m in rawList) {
    if ((m['t'] as num?)?.toInt() != 1) continue;
    final keyField = m['k']?.toString();
    if (keyField == null) continue;
    final name = _tryNodeName(
      keyField,
      m['a'].toString(),
      shareKeys,
      orderedHandles,
      wantBytes: 16,
    );
    if (name != null) folderNames[m['h'].toString()] = name;
  }
  final files = <MegaFolderNode>[];
  for (final m in rawList) {
    if ((m['t'] as num?)?.toInt() != 0) continue;
    final keyField = m['k']?.toString();
    if (keyField == null) continue;
    final found = _tryFileKey(
      keyField,
      m['a'].toString(),
      shareKeys,
      orderedHandles,
    );
    if (found == null) continue;
    final (aesKey, nonce, name) = found;
    final parts = <String>[name];
    var p = parentOf[m['h'].toString()];
    var guard = 0;
    while (p != null && folderNames.containsKey(p) && guard < 20) {
      parts.insert(0, folderNames[p]!);
      p = parentOf[p];
      guard++;
    }
    files.add(
      MegaFolderNode(
        m['h'].toString(),
        name,
        parts.join('/'),
        (m['s'] as num?)?.toInt() ?? 0,
        aesKey,
        nonce,
        handle,
      ),
    );
  }
  files.sort((a, b) => a.path.toLowerCase().compareTo(b.path.toLowerCase()));
  return files;
}

/// Link unduhan langsung untuk satu file di folder publik:
/// POST cs {"a":"g","g":1,"n":handle} dengan ?n=<root handle>.
Future<String> megaFolderFileUrl(MegaFolderNode node) async {
  final dio = Dio();
  final id = DateTime.now().microsecondsSinceEpoch % 1000000000;
  final url = '${_scheme + _megaHost()}/cs?id=$id&n=${node.rootHandle}';
  final resp = await dio.post(
    url,
    data: jsonEncode([
      {'a': 'g', 'g': 1, 'ssl': 2, 'n': node.handle},
    ]),
    options: Options(headers: {'Content-Type': 'application/json'}),
  );
  final data = resp.data;
  final list = data is List
      ? data
      : (data is String ? jsonDecode(data) as List : []);
  if (list.isEmpty) throw Exception('MEGA tidak memberi link unduhan.');
  final first = list.first;
  if (first is num) throw Exception('MEGA menolak (kode $first).');
  final map = _asMap(first);
  final dl = map['g'] as String?;
  if (dl == null || dl.isEmpty) {
    throw Exception('MEGA tidak memberi link unduhan.');
  }
  return dl;
}
