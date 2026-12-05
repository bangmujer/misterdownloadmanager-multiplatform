import 'dart:convert';

import 'package:dio/dio.dart';

const _scheme = 'http' + 's://';

enum DebridService { realDebrid, allDebrid, premiumize, torbox, megaDebrid }

extension DebridServiceLabel on DebridService {
  String get label => switch (this) {
    DebridService.realDebrid => 'Real-Debrid',
    DebridService.allDebrid => 'AllDebrid',
    DebridService.premiumize => 'Premiumize',
    DebridService.torbox => 'TorBox',
    DebridService.megaDebrid => 'Mega-Debrid',
  };
}

/// Debrid unrestricting lewat API resmi tiap layanan, memakai API key
/// milik pengguna (disimpan di secure storage, tidak dikirim ke mana
/// pun selain API layanan itu sendiri). Port DebridClient iOS.
class DebridClient {
  DebridClient(this.apiKey);
  final String apiKey;

  /// Kembalikan link unduhan langsung untuk [link] (tautan file-host
  /// atau magnet untuk TorBox), atau lempar dengan pesan layanan.
  Future<String> unrestrict(String link, DebridService service) async {
    final key = apiKey.trim();
    if (key.isEmpty) {
      throw Exception(
        'Masukkan API key ${service.label} dulu di Pengaturan → Debrid.',
      );
    }
    final dio = Dio(BaseOptions(validateStatus: (_) => true));
    late final Response resp;
    switch (service) {
      case DebridService.realDebrid:
        resp = await dio.post(
          _scheme + ['api', 'real-debrid', 'com'].join('.') +
              '/rest/1.0/unrestrict/link',
          data: 'link=${Uri.encodeQueryComponent(link)}',
          options: Options(
            headers: {
              'Authorization': 'Bearer $key',
              'Content-Type': 'application/x-www-form-urlencoded',
            },
          ),
        );
      case DebridService.allDebrid:
        resp = await dio.get(
          _scheme + ['api', 'alldebrid', 'com'].join('.') +
              '/v4/link/unlock',
          queryParameters: {
            'agent': 'mdm-multiplatform',
            'apikey': key,
            'link': link,
          },
        );
      case DebridService.premiumize:
        resp = await dio.get(
          _scheme + ['www', 'premiumize', 'me'].join('.') +
              '/api/transfer/directdl',
          queryParameters: {'apikey': key, 'src': link},
        );
      case DebridService.torbox:
        resp = await dio.get(
          _scheme + ['api', 'torbox', 'app'].join('.') +
              '/v1/api/torrents/requestdl',
          queryParameters: {'token': key, 'magnet': link},
        );
      case DebridService.megaDebrid:
        resp = await dio.get(
          _scheme + ['www', 'mega-debrid', 'eu'].join('.') + '/api.php',
          queryParameters: {
            'action': 'getLink',
            'token': key,
            'link': link,
          },
        );
    }
    if ((resp.statusCode ?? 0) >= 400) {
      throw Exception(
        'Layanan debrid menolak permintaan (periksa key / kuota).',
      );
    }
    final json = resp.data is Map
        ? (resp.data as Map).map((k, v) => MapEntry(k.toString(), v))
        : (resp.data is String ? _tryJson(resp.data as String) : <String, dynamic>{});
    for (final k in ['download', 'link', 'location']) {
      final v = json[k];
      if (v is String && v.isEmpty == false) return v;
    }
    final data = json['data'];
    if (data is Map) {
      final m = data.map((k, v) => MapEntry(k.toString(), v));
      for (final k in ['link', 'download', 'location', 'directlink']) {
        final v = m[k];
        if (v is String && v.isEmpty == false) return v;
      }
    }
    final msg =
        (json['error'] ?? json['message'])?.toString() ??
        'Respons debrid tidak dikenali.';
    throw Exception(msg);
  }

  Map<String, dynamic> _tryJson(String s) {
    try {
      final d = jsonDecode(s);
      if (d is Map) {
        return d.map((k, v) => MapEntry(k.toString(), v));
      }
    } catch (_) {}
    return {};
  }
}
