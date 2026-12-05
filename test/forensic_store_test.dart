import 'package:flutter_test/flutter_test.dart';

import 'package:misterdownloadmanager/src/browser/forensic_store.dart';

Map<String, dynamic> _net(String url, {int status = 200}) => {
  'kind': 'net',
  'method': 'GET',
  'url': url,
  'status': status,
  'ms': 42,
  't': 1000,
};

void main() {
  group('ForensicStore', () {
    test('record + batas 500 + setHost mengosongkan', () {
      final s = ForensicStore.instance;
      s.clear();
      s.setHost('https://a.com/x');
      for (var i = 0; i < 505; i++) {
        s.record(_net('https://a.com/x$i'));
      }
      expect(s.events.length, 500);
      expect(s.netEvents.length, 500);
      s.setHost('https://b.com/y');
      expect(s.events, isEmpty);
      expect(s.host, 'b.com');
      s.clear();
    });

    test('apiEndpoints mengelompokkan host+path', () {
      final s = ForensicStore.instance;
      s.clear();
      s.setHost('https://a.com');
      s.record(_net('https://api.x.com/v1/users?x=1'));
      s.record(_net('https://api.x.com/v1/users?x=2'));
      s.record(_net('https://api.x.com/v1/posts'));
      expect(s.apiEndpoints, {
        'api.x.com/v1/users': 2,
        'api.x.com/v1/posts': 1,
      });
      s.clear();
    });

    test('curlFor + toHar', () {
      final s = ForensicStore.instance;
      s.clear();
      s.setHost('https://a.com');
      s.record(_net('https://api.x.com/v1/u', status: 404));
      expect(
        s.curlFor(s.netEvents.first),
        "curl -X GET 'https://api.x.com/v1/u'",
      );
      final har = s.toHar();
      expect(har['log']['version'], '1.2');
      final entries = har['log']['entries'] as List;
      expect(entries.length, 1);
      expect(entries.first['response']['status'], 404);
      s.clear();
    });

    test('kejadian jwt + m3u8 terurai', () {
      final s = ForensicStore.instance;
      s.clear();
      s.setHost('https://a.com');
      s.record({
        'kind': 'jwt',
        'url': 'https://a.com/api',
        'token': 'abc…',
        'payload': {'sub': '7'},
        't': 1000,
      });
      s.record({
        'kind': 'm3u8',
        'url': 'https://a.com/v.m3u8',
        'keys': ['#EXT-X-KEY:METHOD=AES-128'],
        'segments': 12,
        't': 1000,
      });
      expect(s.jwtEvents.length, 1);
      expect(s.jwtEvents.first.summary, contains('JWT'));
      expect(s.m3u8Events.first.detail['keys'], [
        '#EXT-X-KEY:METHOD=AES-128',
      ]);
      s.clear();
    });
  });

  group('scanSecrets', () {
    test('menemukan AWS + GitHub token, tersamarkan', () {
      final hits = scanSecrets(
        'const k = "AKIAIOSFODNN7EXAMPLE";\n'
        'const g = "ghp_abcdefghijklmnopqrstuvwxyz0123456789";\n'
        'const biasa = "hello world";\n',
      );
      expect(hits.length, 2);
      expect(hits.map((h) => h.pattern), contains('AWS Access Key'));
      expect(hits.map((h) => h.pattern), contains('GitHub token'));
      expect(hits.first.masked, startsWith('AKIAIO'));
      expect(hits.first.masked, isNot(contains('AKIAIOSFODNN7EXAMPLE')));
      expect(hits.first.line, 1);
    });

    test('teks bersih -> kosong', () {
      expect(scanSecrets('const a = 1;\nconsole.log("hi");\n'), isEmpty);
    });
  });

  group('diffStorage', () {
    test('bertambah / hilang / berubah', () {
      const oldSnap = StorageSnapshot(
        local: {'a': '1', 'b': '2'},
        session: {'s': 'x'},
      );
      const newSnap = StorageSnapshot(
        local: {'a': '1', 'b': '3', 'c': '9'},
        session: {},
      );
      final d = diffStorage(oldSnap, newSnap);
      expect(d.added, ['local:c']);
      expect(d.removed, ['session:s']);
      expect(d.changed, ['local:b']);
    });
  });
}
