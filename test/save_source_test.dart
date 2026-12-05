import 'dart:io';

import 'package:flutter_test/flutter_test.dart';

import 'package:misterdownloadmanager/src/browser/save_source.dart';

void main() {
  group('shouldSkipResource', () {
    test('video/audio dilewati', () {
      expect(shouldSkipResource('https://x.com/v.mp4'), isTrue);
      expect(shouldSkipResource('https://x.com/v.webm'), isTrue);
      expect(shouldSkipResource('https://x.com/a.mp3'), isTrue);
      expect(shouldSkipResource('https://x.com/a.m4a'), isTrue);
    });

    test('data:/blob: dilewati; css/js/png tidak', () {
      expect(shouldSkipResource('data:image/png;base64,AAA'), isTrue);
      expect(shouldSkipResource('blob:https://x.com/123'), isTrue);
      expect(shouldSkipResource('https://x.com/a.css'), isFalse);
      expect(shouldSkipResource('https://x.com/a.js'), isFalse);
      expect(shouldSkipResource('https://x.com/a.png'), isFalse);
    });
  });

  test('rewriteHtml mengganti dari yang terpanjang dulu', () {
    final html =
        '<link href="/s/app.js?v=2"><script src="https://x.com/s/app.js?v=2">';
    final out = rewriteHtml(html, {
      'https://x.com/s/app.js?v=2': 'app.js',
      '/s/app.js?v=2': 'app.js',
      '/s/app.js': 'app.js',
    });
    expect(out, '<link href="app.js"><script src="app.js">');
  });

  group('saveOfflinePage (server lokal)', () {
    late HttpServer server;
    late Directory tmp;

    setUp(() async {
      server = await HttpServer.bind(InternetAddress.loopbackIPv4, 0);
      server.listen((req) async {
        if (req.uri.path == '/a.css') {
          req.response
            ..headers.contentType = ContentType.text
            ..write('body{color:red}');
        } else if (req.uri.path == '/i.png') {
          req.response
            ..headers.contentType = ContentType.binary
            ..add([0x89, 0x50, 0x4E, 0x47]);
        } else {
          req.response.statusCode = HttpStatus.notFound;
        }
        await req.response.close();
      });
      tmp = await Directory.systemTemp.createTemp('mdm-offline-');
    });

    tearDown(() async {
      await server.close(force: true);
      await tmp.delete(recursive: true);
    });

    test('folder + index.html ditulis ulang + ZIP', () async {
      final base = 'http://127.0.0.1:${server.port}';
      final result = await saveOfflinePage(
        html:
            '<html><head><link href="$base/a.css"></head>'
            '<body><img src="/i.png"><video src="$base/v.mp4"></body></html>',
        resources: ['$base/a.css', '/i.png', '$base/v.mp4', '$base/hilang.js'],
        pageUri: Uri.parse('$base/halaman'),
        downloadDir: tmp,
      );
      expect(result.files, 2);
      expect(result.skipped, 2); // video + 404
      final index = await File('${result.folderPath}/index.html')
          .readAsString();
      expect(index, contains('href="a.css"'));
      expect(index, contains('src="i.png"'));
      expect(index, contains('src="$base/v.mp4"')); // video tidak ditulis ulang
      expect(await File('${result.folderPath}/a.css').readAsString(),
          'body{color:red}');
      expect(await File(result.zipPath).exists(), isTrue);
      expect(await File(result.zipPath).length(), greaterThan(0));
    });
  });
}
