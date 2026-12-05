import 'dart:convert';

import 'package:dio/dio.dart';
import 'package:flutter_test/flutter_test.dart';

import 'package:misterdownloadmanager/src/browser/desktop_bridge.dart';

void main() {
  group('MdmLoopbackBridge', () {
    test('POST /mdm?channel= meneruskan pesan + preflight PNA', () async {
      final bridge = MdmLoopbackBridge();
      final received = <(String, String)>[];
      bridge.onMessage = (ch, msg) => received.add((ch, msg));
      await bridge.start();
      addTearDown(bridge.stop);
      expect(bridge.running, isTrue);
      expect(bridge.port, greaterThan(0));

      final dio = Dio();
      // Preflight Private Network Access.
      final pre = await dio.request<dynamic>(
        'http://127.0.0.1:${bridge.port}/mdm?channel=MdmLog',
        options: Options(method: 'OPTIONS'),
      );
      expect(pre.statusCode, 204);
      expect(
        pre.headers.value('access-control-allow-private-network'),
        'true',
      );

      await dio.post<dynamic>(
        'http://127.0.0.1:${bridge.port}/mdm?channel=MdmLog',
        data: '{"y": 120}',
        options: Options(contentType: 'text/plain'),
      );
      expect(received, [('MdmLog', '{"y": 120}')]);

      // Jalur salah -> 404.
      try {
        await dio.get<dynamic>('http://127.0.0.1:${bridge.port}/nope');
        fail('harusnya 404');
      } on DioException catch (e) {
        expect(e.response?.statusCode, 404);
      }
    });
  });

  group('buildDesktopShim', () {
    test('Windows: lewat chrome.webview.postMessage', () {
      final shim = buildDesktopShim(isWindows: true, bridgePort: 0);
      expect(shim, contains('window.chrome.webview.postMessage'));
      expect(shim, contains('MdmScroll'));
      expect(shim, contains('MdmLog'));
      expect(shim, contains('MdmMedia'));
      expect(shim, contains('MdmShare'));
      expect(shim, isNot(contains('127.0.0.1')));
    });

    test('Linux: lewat fetch ke jembatan loopback', () {
      const port = 18099;
      final shim = buildDesktopShim(isWindows: false, bridgePort: port);
      expect(shim, contains('http://127.0.0.1:$port/mdm?channel='));
      expect(shim, contains('no-cors'));
      expect(shim, contains('MdmScroll'));
      expect(shim, contains('MdmLog'));
      expect(shim, contains('MdmMedia'));
      expect(shim, contains('MdmShare'));
      expect(shim, isNot(contains('chrome.webview')));
    });
  });

  group('JSON pesan WebView2', () {
    test('format {channel, message} terurai', () {
      final decoded =
          jsonDecode(
                '{"channel":"MdmMedia","message":"{\\"type\\":\\"video\\",\\"url\\":\\"https://a.com/v.mp4\\"}"}',
              )
              as Map<String, dynamic>;
      expect(decoded['channel'], 'MdmMedia');
      final inner =
          jsonDecode(decoded['message'] as String) as Map<String, dynamic>;
      expect(inner['url'], 'https://a.com/v.mp4');
    });
  });
}
