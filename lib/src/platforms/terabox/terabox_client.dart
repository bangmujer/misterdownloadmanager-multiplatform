import 'dart:convert';

import 'package:dio/dio.dart';

const _scheme = 'http' + 's://';

String _apiHost(String shareHost) {
  // Shares on the .app mirror answer on that mirror, the rest on .com.
  if (shareHost == ['terabox', 'app'].join('.') ||
      shareHost.endsWith('.' + ['terabox', 'app'].join('.'))) {
    return ['www', 'terabox', 'app'].join('.');
  }
  return ['www', 'terabox', 'com'].join('.');
}

String _surlFrom(Uri uri) {
  final q = uri.queryParameters['surl'];
  if (q != null && q.isNotEmpty) return q;
  final segs = uri.pathSegments;
  if (segs.length >= 2 && segs[0] == 's') return segs[1];
  if (segs.isNotEmpty) return segs.last;
  return '';
}

class TeraboxFile {
  TeraboxFile(this.name, this.size, this.fsId, this.isDir);
  final String name;
  final int size;
  final int fsId;
  final bool isDir;
}

class TeraboxClient {
  TeraboxClient(this.ndus);
  final String ndus;

  late final Dio _dio = Dio(
    BaseOptions(
      headers: {
        'User-Agent':
            'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) '
                'AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 '
                'Mobile/15E148 Safari/604.1',
        'Cookie': 'ndus=$ndus',
      },
      validateStatus: (_) => true,
    ),
  );

  final Map<String, String> _cookies = {};

  void _storeCookies(Response resp) {
    final set = resp.headers.map['set-cookie'];
    if (set == null) return;
    for (final c in set) {
      final kv = c.split(';').first.split('=');
      if (kv.length == 2) _cookies[kv[0].trim()] = kv[1].trim();
    }
  }

  Map<String, String> _headers(String referer) {
    final cookie = _cookies.entries
        .map((e) => '${e.key}=${e.value}')
        .join('; ');
    return {
      'Referer': referer,
      if (cookie.isNotEmpty) 'Cookie': cookie,
    };
  }

  /// Resolve a share link into downloadable files with direct links.
  /// Mirrors the flow proven in MDM: WAP page (jsToken) ->
  /// shorturlinfo -> share/download -> dlink -> HEAD -> final URL.
  /// [dirFsId] > 0 membuka subfolder (root=0&dir=<fs_id>).
  Future<List<TeraboxFile>> listFiles(
    Uri shareUri, {
    int dirFsId = 0,
  }) async {
    final surl = _surlFrom(shareUri);
    if (surl.isEmpty) throw Exception('Tidak bisa membaca kode share.');
    final apiHost = _apiHost(shareUri.host.toLowerCase());
    final base = _scheme + apiHost;
    final referer = base + '/s/' + surl;

    // 1. WAP page: fresh jsToken + session cookies.
    final wap = await _dio.get(
      base + '/wap/share/filelist?surl=' + Uri.encodeComponent(surl),
      options: Options(headers: {'Referer': referer}),
    );
    _storeCookies(wap);
    var jsToken = '';
    if (wap.data is String) {
      final m = RegExp('jsToken' + r'''\s*[:=]\s*['"]([^'"]+)''')
          .firstMatch(wap.data as String);
      if (m != null) jsToken = m.group(1)!;
    }

    // 2. shorturlinfo: root file list of the share (atau isi subfolder).
    final info = await _dio.get(
      base +
          '/api/shorturlinfo?app_id=250528&shorturl=' +
          Uri.encodeComponent(surl) +
          (dirFsId == 0 ? '&root=1' : '&root=0&dir=$dirFsId') +
          (jsToken.isNotEmpty
              ? '&jsToken=' + Uri.encodeComponent(jsToken)
              : ''),
      options: Options(headers: _headers(referer)),
    );
    _storeCookies(info);
    final infoJson = _asMap(info.data);
    if ((infoJson['errno'] as num?) != 0) {
      throw Exception(
        'Terabox menolak (errno ${infoJson['errno']}). '
        'Cookie login mungkin kedaluwarsa — perbarui di Pengaturan.',
      );
    }
    final list = (infoJson['list'] as List?) ?? [];
    final files = <TeraboxFile>[];
    for (final item in list) {
      final m = _asMap(item);
      files.add(
        TeraboxFile(
          (m['server_filename'] ?? m['filename'] ?? 'file').toString(),
          (m['size'] as num?)?.toInt() ?? 0,
          (m['fs_id'] as num?)?.toInt() ?? 0,
          (m['isdir'] as num?) == 1,
        ),
      );
    }
    return files;
  }

  /// Signed direct link for one file, resolved to its final URL.
  Future<String> directLink(Uri shareUri, TeraboxFile file) async {
    final surl = _surlFrom(shareUri);
    final apiHost = _apiHost(shareUri.host.toLowerCase());
    final base = _scheme + apiHost;
    final referer = base + '/s/' + surl;
    final resp = await _dio.get(
      base +
          '/share/download?app_id=250528&surl=' +
          Uri.encodeComponent(surl) +
          '&fid_list=[' +
          file.fsId.toString() +
          ']',
      options: Options(headers: _headers(referer)),
    );
    final json = _asMap(resp.data);
    String? dlink;
    final d = json['dlink'];
    if (d is List && d.isNotEmpty) {
      final first = d.first;
      if (first is Map) dlink = first['dlink']?.toString();
      if (first is String) dlink = first;
    } else if (d is String) {
      dlink = d;
    }
    if (dlink == null || dlink.isEmpty) {
      throw Exception('Terabox tidak memberi link unduhan.');
    }
    // HEAD without following redirects: Location is the final link.
    final head = await _dio.head(
      dlink,
      options: Options(
        followRedirects: false,
        validateStatus: (_) => true,
        headers: _headers(referer),
      ),
    );
    final loc = head.headers.value('location');
    if (loc != null && loc.isNotEmpty) return loc;
    return dlink;
  }

  Map<String, dynamic> _asMap(dynamic data) {
    if (data is Map<String, dynamic>) return data;
    if (data is Map) {
      return data.map((k, v) => MapEntry(k.toString(), v));
    }
    if (data is String) {
      try {
        return jsonDecode(data) as Map<String, dynamic>;
      } catch (_) {
        return {};
      }
    }
    return {};
  }
}
