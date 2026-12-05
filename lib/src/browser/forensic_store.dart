import 'dart:convert';

import 'package:flutter/foundation.dart';

/// Satu kejadian forensik dari perekam JS (channel MdmLog).
class ForensicEvent {
  ForensicEvent({
    required this.kind,
    required this.time,
    required this.url,
    this.method = '',
    this.status = -1,
    this.ms = -1,
    this.summary = '',
    this.detail = const {},
  });

  /// net | ws | crypto | eme | jwt | m3u8
  final String kind;
  final DateTime time;
  final String url;
  final String method;
  final int status;
  final int ms;
  final String summary;
  final Map<String, dynamic> detail;

  factory ForensicEvent.fromJson(Map<String, dynamic> json) {
    final kind = json['kind']?.toString() ?? 'net';
    final url = json['url']?.toString() ?? '';
    final t = json['t'];
    final time = t is num
        ? DateTime.fromMillisecondsSinceEpoch(t.toInt())
        : DateTime.now();
    switch (kind) {
      case 'ws':
        return ForensicEvent(
          kind: kind,
          time: time,
          url: url,
          summary:
              '${json['event'] ?? ''}${json['data'] != null ? ': ${json['data']}' : ''}',
          detail: Map<String, dynamic>.from(json),
        );
      case 'crypto':
        return ForensicEvent(
          kind: kind,
          time: time,
          url: url,
          summary: '${json['op'] ?? ''} (${json['alg'] ?? ''})',
          detail: Map<String, dynamic>.from(json),
        );
      case 'eme':
        return ForensicEvent(
          kind: kind,
          time: time,
          url: url,
          summary:
              '${json['event'] ?? ''}${json['keySystem'] != null ? ' — ${json['keySystem']}' : ''}${json['initDataType'] != null && (json['initDataType'] as String).isNotEmpty ? ' (${json['initDataType']})' : ''}',
          detail: Map<String, dynamic>.from(json),
        );
      case 'jwt':
        return ForensicEvent(
          kind: kind,
          time: time,
          url: url,
          summary: 'JWT ${json['token'] ?? ''}',
          detail: Map<String, dynamic>.from(json),
        );
      case 'm3u8':
        final keys = (json['keys'] as List<dynamic>? ?? [])
            .map((e) => e.toString())
            .toList();
        return ForensicEvent(
          kind: kind,
          time: time,
          url: url,
          summary:
              'm3u8: ${json['segments'] ?? 0} segmen, ${keys.length} kunci',
          detail: {'keys': keys, 'segments': json['segments'] ?? 0},
        );
      case 'net':
      default:
        return ForensicEvent(
          kind: 'net',
          time: time,
          url: url,
          method: json['method']?.toString() ?? '',
          status: (json['status'] as num?)?.toInt() ?? -1,
          ms: (json['ms'] as num?)?.toInt() ?? -1,
          summary: json['error']?.toString() ?? '',
          detail: Map<String, dynamic>.from(json),
        );
    }
  }

  Map<String, dynamic> toJson() => {
    'kind': kind,
    't': time.millisecondsSinceEpoch,
    'url': url,
    if (method.isNotEmpty) 'method': method,
    if (status >= 0) 'status': status,
    if (ms >= 0) 'ms': ms,
    if (summary.isNotEmpty) 'summary': summary,
    'detail': detail,
  };
}

/// Penyimpanan rekaman forensik per host (singleton).
/// Dibatasi 500 kejadian; pindah host mengosongkan rekaman.
class ForensicStore extends ChangeNotifier {
  ForensicStore._();
  static final ForensicStore instance = ForensicStore._();

  static const int maxEvents = 500;

  final List<ForensicEvent> _events = [];
  String _host = '';

  List<ForensicEvent> get events => List.unmodifiable(_events);
  String get host => _host;

  List<ForensicEvent> get netEvents =>
      _events.where((e) => e.kind == 'net').toList();
  List<ForensicEvent> get wsEvents =>
      _events.where((e) => e.kind == 'ws').toList();
  List<ForensicEvent> get cryptoEvents =>
      _events.where((e) => e.kind == 'crypto').toList();
  List<ForensicEvent> get emeEvents =>
      _events.where((e) => e.kind == 'eme').toList();
  List<ForensicEvent> get jwtEvents =>
      _events.where((e) => e.kind == 'jwt').toList();
  List<ForensicEvent> get m3u8Events =>
      _events.where((e) => e.kind == 'm3u8').toList();

  /// Endpoint API berbeda (host + path) beserta jumlah panggilannya.
  Map<String, int> get apiEndpoints {
    final map = <String, int>{};
    for (final e in netEvents) {
      final uri = Uri.tryParse(e.url);
      if (uri == null || uri.host.isEmpty) continue;
      final key = '${uri.host}${uri.path}';
      map[key] = (map[key] ?? 0) + 1;
    }
    return map;
  }

  void setHost(String url) {
    final host = Uri.tryParse(url)?.host ?? '';
    if (host != _host) {
      _host = host;
      _events.clear();
      notifyListeners();
    }
  }

  void record(Map<String, dynamic> json) {
    _events.add(ForensicEvent.fromJson(json));
    if (_events.length > maxEvents) {
      _events.removeRange(0, _events.length - maxEvents);
    }
    notifyListeners();
  }

  void clear() {
    _events.clear();
    notifyListeners();
  }

  /// Perintah cURL untuk satu kejadian jaringan (metode + URL saja —
  /// header tidak direkam).
  String curlFor(ForensicEvent e) {
    final m = e.method.isEmpty ? 'GET' : e.method;
    return "curl -X $m '${e.url.replaceAll("'", "'\\''")}'";
  }

  /// Ekspor HAR 1.2 (hanya kejadian jaringan).
  Map<String, dynamic> toHar() {
    return {
      'log': {
        'version': '1.2',
        'creator': {'name': 'MDM', 'version': '0.3.0'},
        'entries': [
          for (final e in netEvents)
            {
              'startedDateTime': e.time.toIso8601String(),
              'time': e.ms < 0 ? 0 : e.ms,
              'request': {
                'method': e.method.isEmpty ? 'GET' : e.method,
                'url': e.url,
                'headers': [],
                'queryString': [],
              },
              'response': {
                'status': e.status < 0 ? 0 : e.status,
                'statusText': '',
                'headers': [],
                'content': {'size': -1, 'mimeType': ''},
              },
            },
        ],
      },
    };
  }

  Map<String, dynamic> toJsonReport({
    required String url,
    required String title,
  }) {
    return {
      'page': {'url': url, 'title': title, 'host': _host},
      'exportedAt': DateTime.now().toIso8601String(),
      'events': [for (final e in _events) e.toJson()],
      'apiEndpoints': apiEndpoints,
    };
  }

  String toHtmlReport({required String url, required String title}) {
    const esc = HtmlEscape();
    final buf = StringBuffer()
      ..writeln('<!doctype html><meta charset="utf-8">')
      ..writeln('<title>Laporan Forensik — ${esc.convert(title)}</title>')
      ..writeln('<h1>Laporan Forensik</h1>')
      ..writeln('<p>${esc.convert(url)}</p>')
      ..writeln('<h2>Rekaman (${_events.length})</h2>')
      ..writeln('<table border="1" cellpadding="4">')
      ..writeln('<tr><th>Waktu</th><th>Jenis</th><th>Detail</th></tr>');
    for (final e in _events) {
      final detail = e.kind == 'net'
          ? '${e.method} ${e.status} — ${e.url} (${e.ms} ms)'
          : '${e.kind}: ${e.summary} — ${e.url}';
      buf.writeln(
        '<tr><td>${e.time.toIso8601String()}</td>'
        '<td>${e.kind}</td><td>${esc.convert(detail)}</td></tr>',
      );
    }
    buf.writeln('</table>');
    return buf.toString();
  }
}

/// Hasil pindai rahasia di teks skrip (heuristik — bisa false positive).
class SecretHit {
  const SecretHit({
    required this.pattern,
    required this.masked,
    required this.line,
  });

  final String pattern;
  final String masked;
  final int line;
}

final _secretPatterns = <String, RegExp>{
  'AWS Access Key': RegExp(r'AKIA[0-9A-Z]{16}'),
  'GitHub token': RegExp(r'ghp_[A-Za-z0-9]{36}'),
  'OpenAI key': RegExp(r'sk-[A-Za-z0-9]{20,}'),
  'Slack token': RegExp(r'xox[baprs]-[A-Za-z0-9-]{10,}'),
  'Google API key': RegExp(r'AIza[0-9A-Za-z\-_]{35}'),
  'Kunci privat': RegExp(r'-----BEGIN (?:RSA |EC )?PRIVATE KEY-----'),
  'api_key / secret': RegExp(
    r'''(?:api[_-]?key|secret|token)\s*[:=]\s*['"][A-Za-z0-9_\-]{8,}['"]''',
  ),
};

String _maskSecret(String value) {
  if (value.length <= 8) return '${value.substring(0, 2)}…';
  return '${value.substring(0, 6)}…${value.substring(value.length - 2)}';
}

/// Pindai [text] (isi file JS) dengan pola rahasia di atas.
/// Mengembalikan maksimal 1 hit per pola per baris.
List<SecretHit> scanSecrets(String text) {
  final hits = <SecretHit>[];
  final lines = text.split('\n');
  for (var i = 0; i < lines.length; i++) {
    for (final entry in _secretPatterns.entries) {
      final m = entry.value.firstMatch(lines[i]);
      if (m != null) {
        hits.add(
          SecretHit(
            pattern: entry.key,
            masked: _maskSecret(m.group(0)!),
            line: i + 1,
          ),
        );
      }
    }
  }
  return hits;
}

/// Snapshot storage halaman (hasil `storageSnapshotJs`).
class StorageSnapshot {
  const StorageSnapshot({
    this.local = const {},
    this.session = const {},
    this.cookies = '',
  });

  final Map<String, String> local;
  final Map<String, String> session;
  final String cookies;

  factory StorageSnapshot.fromJson(Map<String, dynamic> json) {
    Map<String, String> pairs(dynamic raw) {
      final out = <String, String>{};
      if (raw is List) {
        for (final e in raw) {
          if (e is List && e.length >= 2) {
            out[e[0].toString()] = e[1].toString();
          }
        }
      }
      return out;
    }

    return StorageSnapshot(
      local: pairs(json['local']),
      session: pairs(json['session']),
      cookies: json['cookies']?.toString() ?? '',
    );
  }
}

/// Bandingkan dua snapshot: kunci yang bertambah / hilang / berubah.
({List<String> added, List<String> removed, List<String> changed})
diffStorage(StorageSnapshot oldSnap, StorageSnapshot newSnap) {
  final added = <String>[];
  final removed = <String>[];
  final changed = <String>[];
  for (final e in newSnap.local.entries) {
    if (!oldSnap.local.containsKey(e.key)) {
      added.add('local:${e.key}');
    } else if (oldSnap.local[e.key] != e.value) {
      changed.add('local:${e.key}');
    }
  }
  for (final k in oldSnap.local.keys) {
    if (!newSnap.local.containsKey(k)) removed.add('local:$k');
  }
  for (final e in newSnap.session.entries) {
    if (!oldSnap.session.containsKey(e.key)) {
      added.add('session:${e.key}');
    } else if (oldSnap.session[e.key] != e.value) {
      changed.add('session:${e.key}');
    }
  }
  for (final k in oldSnap.session.keys) {
    if (!newSnap.session.containsKey(k)) removed.add('session:$k');
  }
  return (added: added, removed: removed, changed: changed);
}
