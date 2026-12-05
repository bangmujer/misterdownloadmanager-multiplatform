import 'dart:convert';

import 'package:dio/dio.dart';

const _scheme = 'http' + 's://';

String _cobaltHost(String instance) => instance;

/// Generic extractor for social / video hosts, via the open Cobalt API.
/// One POST returns a direct media link (or a picker list).
class CobaltClient {
  CobaltClient([this.instance = 'api.cobalt.tools']);
  final String instance;

  Future<List<CobaltResult>> resolve(String url) async {
    final dio = Dio();
    final endpoint = _scheme + _cobaltHost(instance) + '/';
    final resp = await dio.post(
      endpoint,
      data: jsonEncode({
        'url': url,
        'videoQuality': '720',
        'filenameStyle': 'basic',
        'downloadMode': 'auto',
      }),
      options: Options(
        headers: {
          'Accept': 'application/json',
          'Content-Type': 'application/json',
        },
        validateStatus: (_) => true,
      ),
    );
    final data = resp.data is Map
        ? resp.data as Map
        : jsonDecode(resp.data.toString()) as Map;
    final status = data['status']?.toString() ?? '';
    if (status == 'error') {
      throw Exception(
        (data['error']?['code'] ?? data['text'] ?? 'gagal').toString(),
      );
    }
    final results = <CobaltResult>[];
    if (status == 'redirect' || status == 'tunnel') {
      final u = data['url']?.toString() ?? '';
      final fn = data['filename']?.toString() ?? 'video.mp4';
      if (u.isNotEmpty) results.add(CobaltResult(fn, u));
    } else if (status == 'picker') {
      final items = (data['picker'] as List?) ?? [];
      for (final item in items) {
        final m = item as Map;
        final u = m['url']?.toString() ?? '';
        if (u.isEmpty) continue;
        results.add(
          CobaltResult(
            (m['type']?.toString() ?? 'media') + '.mp4',
            u,
          ),
        );
      }
    }
    if (results.isEmpty) {
      throw Exception('Tidak ada media yang bisa diambil dari link ini.');
    }
    return results;
  }
}

class CobaltResult {
  CobaltResult(this.filename, this.url);
  final String filename;
  final String url;
}
