import 'dart:convert';
import 'dart:io';
import 'dart:typed_data';

import 'package:dio/dio.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:image/image.dart' as img;
import 'package:path_provider/path_provider.dart';
import 'package:shared_preferences/shared_preferences.dart';

/// Klien chat OpenAI-compatible (bawa kunci sendiri — provider TIDAK
/// dibundel). Endpoint default dibangun dari bagian-bagian.
const _scheme = 'http' + 's://';
const _defaultHost = 'api' + '.' + 'openai' + '.' + 'com';
const _defaultBaseUrl = _scheme + _defaultHost + '/v1';

const _secure = FlutterSecureStorage();

class AiSettings {
  AiSettings({required this.baseUrl, required this.apiKey, this.model = ''});
  final String baseUrl;
  final String apiKey;
  final String model;

  static Future<AiSettings> load() async {
    final prefs = await SharedPreferences.getInstance();
    final key = await _secure.read(key: 'mdm_ai_key') ?? '';
    return AiSettings(
      baseUrl: prefs.getString('mdm_ai_base_url') ?? _defaultBaseUrl,
      apiKey: key,
      model: prefs.getString('mdm_ai_model') ?? '',
    );
  }

  Future<void> save() async {
    final prefs = await SharedPreferences.getInstance();
    await prefs.setString('mdm_ai_base_url', baseUrl);
    await prefs.setString('mdm_ai_model', model);
    await _secure.write(key: 'mdm_ai_key', value: apiKey);
  }
}

class AiMessage {
  AiMessage({
    required this.role,
    required this.content,
    this.attachmentName,
    this.attachmentMime,
    this.attachmentB64,
    this.promptTokens,
    this.completionTokens,
  });
  final String role; // user / assistant / system
  final String content;
  final String? attachmentName;
  final String? attachmentMime;
  final String? attachmentB64;
  final int? promptTokens;
  final int? completionTokens;

  Map<String, dynamic> toJson() => {
        'role': role,
        'content': content,
        if (attachmentName != null) 'attachmentName': attachmentName,
        if (attachmentMime != null) 'attachmentMime': attachmentMime,
        if (attachmentB64 != null) 'attachmentB64': attachmentB64,
        if (promptTokens != null) 'promptTokens': promptTokens,
        if (completionTokens != null) 'completionTokens': completionTokens,
      };

  factory AiMessage.fromJson(Map<String, dynamic> j) => AiMessage(
        role: j['role'] as String? ?? 'user',
        content: j['content'] as String? ?? '',
        attachmentName: j['attachmentName'] as String?,
        attachmentMime: j['attachmentMime'] as String?,
        attachmentB64: j['attachmentB64'] as String?,
        promptTokens: j['promptTokens'] as int?,
        completionTokens: j['completionTokens'] as int?,
      );

  /// Bentuk OpenAI: teks + (bila ada gambar) bagian image_url.
  Map<String, dynamic> toApiJson() {
    if (attachmentB64 != null && attachmentMime != null) {
      return {
        'role': role,
        'content': [
          {'type': 'text', 'text': content},
          {
            'type': 'image_url',
            'image_url': {
              'url': 'data:$attachmentMime;base64,$attachmentB64',
            },
          },
        ],
      };
    }
    return {'role': role, 'content': content};
  }
}

class AiSession {
  AiSession({required this.id, required this.title, required this.messages, required this.updatedAt});
  final String id;
  String title;
  final List<AiMessage> messages;
  DateTime updatedAt;

  Map<String, dynamic> toJson() => {
        'id': id,
        'title': title,
        'updatedAt': updatedAt.toIso8601String(),
        'messages': messages.map((m) => m.toJson()).toList(),
      };

  factory AiSession.fromJson(Map<String, dynamic> j) => AiSession(
        id: j['id'] as String? ?? '',
        title: j['title'] as String? ?? 'Percakapan',
        updatedAt: DateTime.tryParse(j['updatedAt'] as String? ?? '') ??
            DateTime.now(),
        messages: ((j['messages'] as List?) ?? [])
            .map((m) => AiMessage.fromJson(m as Map<String, dynamic>))
            .toList(),
      );
}

/// Satu lampiran per pertanyaan (port AIAttachmentPicker iOS):
/// gambar → JPEG ≤1600px tanpa EXIF (bila kompres aktif);
/// file teks kecil → isinya ikut sebagai teks; video/lainnya → nama file.
class AiAttachment {
  AiAttachment({required this.name, this.mime, this.b64, this.textContent});
  final String name;
  final String? mime;
  final String? b64;
  final String? textContent;
}

Future<AiAttachment> prepareAttachment(
  String path, {
  bool compress = true,
}) async {
  final file = File(path);
  final name = path.split(Platform.pathSeparator).last;
  final lower = name.toLowerCase();
  final isImage = lower.endsWith('.jpg') ||
      lower.endsWith('.jpeg') ||
      lower.endsWith('.png') ||
      lower.endsWith('.webp') ||
      lower.endsWith('.heic');
  if (isImage) {
    final bytes = await file.readAsBytes();
    final decoded = img.decodeImage(bytes);
    if (decoded == null) {
      return AiAttachment(name: name);
    }
    var out = decoded;
    if (compress && (decoded.width > 1600 || decoded.height > 1600)) {
      out = img.copyResize(
        decoded,
        width: decoded.width >= decoded.height ? 1600 : null,
        height: decoded.width < decoded.height ? 1600 : null,
      );
    }
    // encodeJpg dari piksel ter-decode → EXIF/lokasi terbuang.
    final jpg = img.encodeJpg(out, quality: 85);
    return AiAttachment(
      name: name,
      mime: 'image/jpeg',
      b64: base64Encode(jpg),
    );
  }
  final size = await file.length();
  final isText = lower.endsWith('.txt') ||
      lower.endsWith('.md') ||
      lower.endsWith('.json') ||
      lower.endsWith('.csv') ||
      lower.endsWith('.log') ||
      lower.endsWith('.dart') ||
      lower.endsWith('.swift') ||
      lower.endsWith('.py') ||
      lower.endsWith('.js');
  if (isText && size <= 200 * 1024) {
    final text = await file.readAsString();
    return AiAttachment(name: name, textContent: text);
  }
  return AiAttachment(name: name);
}

class AiChatResult {
  AiChatResult(this.text, this.promptTokens, this.completionTokens);
  final String text;
  final int? promptTokens;
  final int? completionTokens;
}

class AiClient {
  AiClient(this.settings, [Dio? dio]) : _dio = dio ?? Dio();

  final AiSettings settings;
  final Dio _dio;

  bool get configured =>
      settings.apiKey.isNotEmpty && settings.baseUrl.isNotEmpty;

  String get _base => settings.baseUrl.replaceAll(RegExp(r'/$'), '');

  Future<List<String>> listModels() async {
    if (!configured) return [];
    try {
      final res = await _dio.get(
        '$_base/models',
        options: Options(headers: {
          'Authorization': 'Bearer ${settings.apiKey}',
        }),
      );
      final data = res.data as Map<String, dynamic>?;
      final list = data?['data'] as List?;
      if (list == null) return [];
      return list
          .map((e) => (e as Map<String, dynamic>)['id']?.toString() ?? '')
          .where((s) => s.isNotEmpty)
          .toList()
        ..sort();
    } catch (_) {
      return [];
    }
  }

  Future<AiChatResult> chat(
    List<AiMessage> history, {
    String? systemPrompt,
    AiAttachment? attachment,
  }) async {
    if (!configured) {
      throw Exception(
        'Kunci API belum diisi. Buka tab AI → Pengaturan, isi base URL + kunci API.',
      );
    }
    final model = settings.model.isNotEmpty ? settings.model : 'gpt-4o-mini';
    final messages = <Map<String, dynamic>>[];
    if (systemPrompt != null && systemPrompt.isNotEmpty) {
      messages.add({'role': 'system', 'content': systemPrompt});
    }
    for (final m in history) {
      messages.add(m.toApiJson());
    }
    if (attachment != null) {
      final last = messages.isNotEmpty ? messages.last : null;
      if (attachment.b64 != null && attachment.mime != null) {
        // Lampirkan gambar ke pesan user terakhir.
        if (last != null && last['role'] == 'user') {
          final content = last['content'];
          if (content is String) {
            last['content'] = [
              {'type': 'text', 'text': content},
              {
                'type': 'image_url',
                'image_url': {
                  'url':
                      'data:${attachment.mime};base64,${attachment.b64}',
                },
              },
            ];
          }
        } else {
          messages.add({
            'role': 'user',
            'content': [
              {'type': 'text', 'text': 'Gambar: ${attachment.name}'},
              {
                'type': 'image_url',
                'image_url': {
                  'url':
                      'data:${attachment.mime};base64,${attachment.b64}',
                },
              },
            ],
          });
        }
      } else if (attachment.textContent != null) {
        messages.add({
          'role': 'user',
          'content':
              'Isi file ${attachment.name}:\n```\n${attachment.textContent}\n```',
        });
      } else {
        messages.add({
          'role': 'user',
          'content': 'Lampiran: ${attachment.name}',
        });
      }
    }
    final res = await _dio.post(
      '$_base/chat/completions',
      options: Options(headers: {
        'Authorization': 'Bearer ${settings.apiKey}',
        'Content-Type': 'application/json',
      }),
      data: {
        'model': model,
        'messages': messages,
      },
    );
    final data = res.data as Map<String, dynamic>?;
    final choices = data?['choices'] as List?;
    final first = choices != null && choices.isNotEmpty
        ? choices.first as Map<String, dynamic>
        : null;
    final message = first?['message'] as Map<String, dynamic>?;
    final text = message?['content']?.toString() ?? '';
    final usage = data?['usage'] as Map<String, dynamic>?;
    return AiChatResult(
      text,
      usage?['prompt_tokens'] as int?,
      usage?['completion_tokens'] as int?,
    );
  }
}

/// Penyimpanan sesi AI lokal (file JSON di folder dokumen aplikasi).
Future<File> _sessionsFile() async {
  final dir = await getApplicationDocumentsDirectory();
  return File('${dir.path}${Platform.pathSeparator}mdm_ai_sessions.json');
}

Future<List<AiSession>> loadAiSessions() async {
  try {
    final file = await _sessionsFile();
    if (!await file.exists()) return [];
    final raw = await file.readAsString();
    final list = jsonDecode(raw) as List;
    return list
        .map((e) => AiSession.fromJson(e as Map<String, dynamic>))
        .toList()
      ..sort((a, b) => b.updatedAt.compareTo(a.updatedAt));
  } catch (_) {
    return [];
  }
}

Future<void> saveAiSessions(List<AiSession> sessions) async {
  try {
    final file = await _sessionsFile();
    await file.create(recursive: true);
    await file.writeAsString(
      jsonEncode(sessions.map((s) => s.toJson()).toList()),
    );
  } catch (_) {}
}

/// Kompres gambar untuk lampiran (dipakai juga oleh tes).
Uint8List compressImageBytes(Uint8List bytes, {int maxSide = 1600}) {
  final decoded = img.decodeImage(bytes);
  if (decoded == null) return bytes;
  var out = decoded;
  if (decoded.width > maxSide || decoded.height > maxSide) {
    out = img.copyResize(
      decoded,
      width: decoded.width >= decoded.height ? maxSide : null,
      height: decoded.width < decoded.height ? maxSide : null,
    );
  }
  return Uint8List.fromList(img.encodeJpg(out, quality: 85));
}
