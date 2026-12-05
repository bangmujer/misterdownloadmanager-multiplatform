import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

import 'package:misterdownloadmanager/src/files/file_sharing.dart';
import 'package:misterdownloadmanager/src/tools/qr_scanner.dart';

Future<String> _get(HttpClient c, String url) async {
  final req = await c.getUrl(Uri.parse(url));
  final res = await req.close();
  final body = await res.transform(const SystemEncoding().decoder).join();
  return '${res.statusCode}:$body';
}

Future<String> _delete(HttpClient c, String url) async {
  final req = await c.deleteUrl(Uri.parse(url));
  final res = await req.close();
  final body = await res.transform(const SystemEncoding().decoder).join();
  return '${res.statusCode}:$body';
}

void main() {
  group('FileSharingServer', () {
    late Directory tmp;
    late FileSharingServer server;
    late HttpClient client;
    late String base;

    setUp(() async {
      tmp = await Directory.systemTemp.createTemp('mdm-share-');
      await File('${tmp.path}/a.txt').writeAsString('halo');
      await Directory('${tmp.path}/sub').create();
      await File('${tmp.path}/sub/b.mp3').writeAsBytes([1, 2, 3]);
      server = FileSharingServer(tmp);
      await server.start(bindAddress: InternetAddress.loopbackIPv4);
      client = HttpClient();
      base = 'http://127.0.0.1:${server.port}';
    });

    tearDown(() async {
      client.close(force: true);
      await server.stop();
      await tmp.delete(recursive: true);
    });

    test('tanpa token -> 403; token salah -> 403', () async {
      expect((await _get(client, '$base/')).startsWith('403:'), isTrue);
      expect(
        (await _get(client, '$base/?token=salah')).startsWith('403:'),
        isTrue,
      );
    });

    test('daftar + unduh + hapus dengan token', () async {
      final token = server.token;
      final list = await _get(client, '$base/?token=$token');
      expect(list.startsWith('200:'), isTrue);
      expect(list, contains('a.txt'));
      expect(list, contains('sub'));
      final file = await _get(client, '$base/a.txt?token=$token');
      expect(file, '200:halo');
      final del = await _delete(client, '$base/a.txt?token=$token');
      expect(del.startsWith('200:'), isTrue);
      expect(await File('${tmp.path}/a.txt').exists(), isFalse);
      final gone = await _get(client, '$base/a.txt?token=$token');
      expect(gone.startsWith('404:'), isTrue);
    });

    test('hapus tanpa token -> 403; traversal ditolak', () async {
      final token = server.token;
      final del = await _delete(client, '$base/a.txt');
      expect(del.startsWith('403:'), isTrue);
      expect(await File('${tmp.path}/a.txt').exists(), isTrue);
      final trav = await _get(
        client,
        '$base/..%2F..%2Fetc%2Fpasswd?token=$token',
      );
      expect(
        trav.startsWith('403:') || trav.startsWith('404:'),
        isTrue,
      );
    });

    test('fileCount menghitung rekursif', () async {
      expect(await server.fileCount, 2);
    });
  });

  test('qrPngBytes round-trip lewat decoder', () {
    const url = 'http://192.168.1.2:8080/?token=abcd1234';
    final png = qrPngBytes(url);
    expect(png.length, greaterThan(100));
    expect(png.sublist(0, 8), [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
    expect(decodeQrFromImageBytes(png), url);
  });
}
