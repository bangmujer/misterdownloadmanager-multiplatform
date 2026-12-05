import 'dart:io';

import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:flutter_markdown/flutter_markdown.dart';
import 'package:image_picker/image_picker.dart';
import 'package:speech_to_text/speech_to_text.dart';

import '../browser/browser_settings.dart';
import 'ai_client.dart';

/// Tab AI: chat OpenAI-compatible (kunci sendiri) + sesi tersimpan
/// lokal + lampiran 1 gambar/file per pertanyaan + input suara.
class AiTab extends StatefulWidget {
  const AiTab({super.key});

  @override
  State<AiTab> createState() => _AiTabState();
}

class _AiTabState extends State<AiTab> {
  AiSettings? _settings;
  bool _compressPhotos = true;
  List<AiSession> _sessions = [];
  AiSession? _current;
  final _inputCtrl = TextEditingController();
  final _scrollCtrl = ScrollController();
  bool _busy = false;
  AiAttachment? _attachment;
  String? _attachmentThumb;
  final _speech = SpeechToText();
  bool _listening = false;
  List<String> _models = [];
  bool _modelsBusy = false;

  @override
  void initState() {
    super.initState();
    _init();
  }

  @override
  void dispose() {
    _inputCtrl.dispose();
    _scrollCtrl.dispose();
    _speech.stop();
    super.dispose();
  }

  Future<void> _init() async {
    final settings = await AiSettings.load();
    final sessions = await loadAiSessions();
    final browserSettings = await BrowserSettings.load();
    if (!mounted) return;
    setState(() {
      _settings = settings;
      _compressPhotos = browserSettings.compressPhotos;
      _sessions = sessions;
      _current = sessions.isNotEmpty ? sessions.first : _newSession();
      if (_current != null && !sessions.contains(_current)) {
        _sessions.insert(0, _current!);
      }
    });
  }

  AiSession _newSession() => AiSession(
        id: DateTime.now().millisecondsSinceEpoch.toString(),
        title: 'Percakapan baru',
        messages: [],
        updatedAt: DateTime.now(),
      );

  Future<void> _persist() async {
    if (_current == null) return;
    _current!.updatedAt = DateTime.now();
    if (!_sessions.any((s) => s.id == _current!.id)) {
      _sessions.insert(0, _current!);
    }
    _sessions.sort((a, b) => b.updatedAt.compareTo(a.updatedAt));
    await saveAiSessions(_sessions);
  }

  Future<void> _send() async {
    final text = _inputCtrl.text.trim();
    if (text.isEmpty && _attachment == null) return;
    final settings = _settings;
    if (settings == null) return;
    if (!AiClient(settings).configured) {
      _showSettings();
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(content: Text('Isi base URL + kunci API dulu.')),
      );
      return;
    }
    final session = _current ?? _newSession();
    if (_current == null) {
      _current = session;
      _sessions.insert(0, session);
    }
    final attachment = _attachment;
    final userMsg = AiMessage(
      role: 'user',
      content: text.isEmpty
          ? (attachment != null ? 'Lampiran: ${attachment.name}' : '')
          : text,
      attachmentName: attachment?.name,
      attachmentMime: attachment?.mime,
      attachmentB64: attachment?.b64,
    );
    setState(() {
      session.messages.add(userMsg);
      if (session.messages.length == 1 && text.isNotEmpty) {
        session.title = text.length > 40 ? '${text.substring(0, 40)}…' : text;
      }
      _inputCtrl.clear();
      _attachment = null;
      _attachmentThumb = null;
      _busy = true;
    });
    _scrollToBottom();
    try {
      final result = await AiClient(settings).chat(
        session.messages,
        attachment: attachment != null && userMsg.attachmentB64 == null
            ? attachment
            : null,
      );
      if (!mounted) return;
      setState(() {
        session.messages.add(
          AiMessage(
            role: 'assistant',
            content: result.text.isEmpty
                ? '(AI tidak mengembalikan teks.)'
                : result.text,
            promptTokens: result.promptTokens,
            completionTokens: result.completionTokens,
          ),
        );
        _busy = false;
      });
      await _persist();
    } catch (e) {
      if (!mounted) return;
      setState(() {
        session.messages.add(
          AiMessage(
            role: 'assistant',
            content: 'Gagal: ${e.toString().replaceFirst('Exception: ', '')}',
          ),
        );
        _busy = false;
      });
      await _persist();
    }
    _scrollToBottom();
  }

  void _scrollToBottom() {
    WidgetsBinding.instance.addPostFrameCallback((_) {
      if (!_scrollCtrl.hasClients) return;
      _scrollCtrl.animateTo(
        _scrollCtrl.position.maxScrollExtent,
        duration: const Duration(milliseconds: 300),
        curve: Curves.easeOut,
      );
    });
  }

  Future<void> _pickAttachment() async {
    final choice = await showModalBottomSheet<String>(
      context: context,
      builder: (ctx) => SafeArea(
        child: Column(
          mainAxisSize: MainAxisSize.min,
          children: [
            ListTile(
              leading: const Icon(Icons.photo_library),
              title: const Text('Foto dari galeri'),
              onTap: () => Navigator.pop(ctx, 'gallery'),
            ),
            ListTile(
              leading: const Icon(Icons.photo_camera),
              title: const Text('Foto dari kamera'),
              onTap: () => Navigator.pop(ctx, 'camera'),
            ),
            ListTile(
              leading: const Icon(Icons.videocam),
              title: const Text('Video dari galeri'),
              onTap: () => Navigator.pop(ctx, 'video'),
            ),
            ListTile(
              leading: const Icon(Icons.attach_file),
              title: const Text('File lain'),
              onTap: () => Navigator.pop(ctx, 'file'),
            ),
          ],
        ),
      ),
    );
    if (choice == null) return;
    String? path;
    try {
      if (choice == 'gallery') {
        final x = await ImagePicker().pickImage(
          source: ImageSource.gallery,
        );
        path = x?.path;
      } else if (choice == 'camera') {
        final x = await ImagePicker().pickImage(source: ImageSource.camera);
        path = x?.path;
      } else if (choice == 'video') {
        final x = await ImagePicker().pickVideo(source: ImageSource.gallery);
        path = x?.path;
      } else {
        final files = await FilePicker.pickFiles();
        path = files.firstOrNull?.path;
      }
    } catch (e) {
      if (!mounted) return;
      ScaffoldMessenger.of(
        context,
      ).showSnackBar(SnackBar(content: Text('Gagal memilih: $e')));
      return;
    }
    if (path == null) return;
    final att = await prepareAttachment(
      path,
      compress: _compressPhotos,
    );
    if (!mounted) return;
    setState(() {
      _attachment = att;
      _attachmentThumb = att.mime == 'image/jpeg' ? path : null;
    });
  }

  Future<void> _toggleListening() async {
    if (_listening) {
      await _speech.stop();
      setState(() => _listening = false);
      return;
    }
    try {
      final ok = await _speech.initialize();
      if (!ok) throw Exception('mikrofon tidak tersedia');
      setState(() => _listening = true);
      await _speech.listen(
        onResult: (r) {
          _inputCtrl.text = r.recognizedWords;
        },
      );
      setState(() => _listening = false);
    } catch (e) {
      if (!mounted) return;
      setState(() => _listening = false);
      ScaffoldMessenger.of(context).showSnackBar(
        SnackBar(content: Text('Input suara gagal: $e')),
      );
    }
  }

  Future<void> _loadModels() async {
    final settings = _settings;
    if (settings == null) return;
    setState(() => _modelsBusy = true);
    final models = await AiClient(settings).listModels();
    if (!mounted) return;
    setState(() {
      _models = models;
      _modelsBusy = false;
    });
    if (models.isEmpty) {
      ScaffoldMessenger.of(context).showSnackBar(
        const SnackBar(
          content: Text('Tidak bisa memuat daftar model — isi model manual.'),
        ),
      );
    }
  }

  Future<void> _showSettings() async {
    final settings = _settings;
    if (settings == null) return;
    final baseCtrl = TextEditingController(text: settings.baseUrl);
    final keyCtrl = TextEditingController(text: settings.apiKey);
    final modelCtrl = TextEditingController(text: settings.model);
    final saved = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Pengaturan AI'),
        content: SingleChildScrollView(
          child: Column(
            mainAxisSize: MainAxisSize.min,
            children: [
              TextField(
                controller: baseCtrl,
                decoration: const InputDecoration(
                  labelText: 'Base URL (OpenAI-compatible)',
                ),
              ),
              TextField(
                controller: keyCtrl,
                decoration: const InputDecoration(
                  labelText: 'Kunci API',
                ),
                obscureText: true,
              ),
              Row(
                children: [
                  Expanded(
                    child: TextField(
                      controller: modelCtrl,
                      decoration: const InputDecoration(
                        labelText: 'Model (mis. gpt-4o-mini)',
                      ),
                    ),
                  ),
                  IconButton(
                    icon: _modelsBusy
                        ? const SizedBox(
                            width: 20,
                            height: 20,
                            child: CircularProgressIndicator(strokeWidth: 2),
                          )
                        : const Icon(Icons.cloud_download),
                    tooltip: 'Muat daftar model',
                    onPressed: () async {
                      await _loadModels();
                      if (_models.isNotEmpty && mounted) {
                        final picked = await showDialog<String>(
                          context: ctx,
                          builder: (c2) => SimpleDialog(
                            title: const Text('Pilih model'),
                            children: _models
                                .map(
                                  (m) => SimpleDialogOption(
                                    child: Text(m),
                                    onPressed: () => Navigator.pop(c2, m),
                                  ),
                                )
                                .toList(),
                          ),
                        );
                        if (picked != null) modelCtrl.text = picked;
                      }
                    },
                  ),
                ],
              ),
              const SizedBox(height: 8),
              const Text(
                'Kunci disimpan aman di perangkat. Provider tidak dibundel — '
                'pakai kunci API sendiri.',
                style: TextStyle(fontSize: 12),
              ),
            ],
          ),
        ),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx, false),
            child: const Text('Batal'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('Simpan'),
          ),
        ],
      ),
    );
    if (saved != true) return;
    final next = AiSettings(
      baseUrl: baseCtrl.text.trim(),
      apiKey: keyCtrl.text.trim(),
      model: modelCtrl.text.trim(),
    );
    await next.save();
    if (!mounted) return;
    setState(() => _settings = next);
  }

  @override
  Widget build(BuildContext context) {
    final session = _current;
    final messages = session?.messages ?? [];
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(12, 12, 12, 0),
          child: Row(
            children: [
              Expanded(
                child: DropdownButton<String>(
                  isExpanded: true,
                  value: session?.id,
                  hint: const Text('Pilih sesi'),
                  items: _sessions
                      .map(
                        (s) => DropdownMenuItem(
                          value: s.id,
                          child: Text(
                            s.title,
                            maxLines: 1,
                            overflow: TextOverflow.ellipsis,
                          ),
                        ),
                      )
                      .toList(),
                  onChanged: (id) {
                    final s = _sessions.firstWhere((e) => e.id == id);
                    setState(() => _current = s);
                  },
                ),
              ),
              IconButton(
                icon: const Icon(Icons.add),
                tooltip: 'Sesi baru',
                onPressed: () async {
                  final s = _newSession();
                  setState(() {
                    _current = s;
                    _sessions.insert(0, s);
                  });
                  await _persist();
                },
              ),
              IconButton(
                icon: const Icon(Icons.delete),
                tooltip: 'Hapus sesi ini',
                onPressed: session == null
                    ? null
                    : () async {
                        setState(() {
                          _sessions.removeWhere((s) => s.id == session.id);
                          _current = _sessions.isNotEmpty
                              ? _sessions.first
                              : null;
                        });
                        await saveAiSessions(_sessions);
                      },
              ),
              IconButton(
                icon: const Icon(Icons.settings),
                tooltip: 'Pengaturan AI',
                onPressed: _showSettings,
              ),
            ],
          ),
        ),
        Expanded(
          child: messages.isEmpty
              ? const Center(
                  child: Padding(
                    padding: EdgeInsets.all(24),
                    child: Text(
                      'Tanya apa saja.\nLampirkan 1 foto/file per pertanyaan, '
                      'atau pakai mikrofon.',
                      textAlign: TextAlign.center,
                    ),
                  ),
                )
              : ListView.builder(
                  controller: _scrollCtrl,
                  padding: const EdgeInsets.all(12),
                  itemCount: messages.length + (_busy ? 1 : 0),
                  itemBuilder: (context, i) {
                    if (i >= messages.length) {
                      return const Padding(
                        padding: EdgeInsets.all(12),
                        child: Center(child: CircularProgressIndicator()),
                      );
                    }
                    final m = messages[i];
                    final isUser = m.role == 'user';
                    return Align(
                      alignment: isUser
                          ? Alignment.centerRight
                          : Alignment.centerLeft,
                      child: Container(
                        margin: const EdgeInsets.symmetric(vertical: 4),
                        padding: const EdgeInsets.all(12),
                        constraints: BoxConstraints(
                          maxWidth:
                              MediaQuery.of(context).size.width * 0.85,
                        ),
                        decoration: BoxDecoration(
                          color: isUser
                              ? Theme.of(
                                  context,
                                ).colorScheme.primaryContainer
                              : Theme.of(
                                  context,
                                ).colorScheme.surfaceContainerHighest,
                          borderRadius: BorderRadius.circular(12),
                        ),
                        child: Column(
                          crossAxisAlignment: CrossAxisAlignment.start,
                          children: [
                            if (m.attachmentName != null)
                              Padding(
                                padding: const EdgeInsets.only(bottom: 6),
                                child: Text(
                                  '📎 ${m.attachmentName}',
                                  style: const TextStyle(
                                    fontSize: 12,
                                    fontStyle: FontStyle.italic,
                                  ),
                                ),
                              ),
                            if (isUser)
                              Text(m.content)
                            else
                              MarkdownBody(
                                data: m.content,
                                shrinkWrap: true,
                              ),
                            if (!isUser &&
                                (m.promptTokens != null ||
                                    m.completionTokens != null))
                              Padding(
                                padding: const EdgeInsets.only(top: 6),
                                child: Text(
                                  'Token: ${m.promptTokens ?? '?'} in / '
                                  '${m.completionTokens ?? '?'} out',
                                  style: const TextStyle(fontSize: 11),
                                ),
                              ),
                          ],
                        ),
                      ),
                    );
                  },
                ),
        ),
        if (_attachment != null)
          Padding(
            padding: const EdgeInsets.symmetric(horizontal: 12),
            child: Align(
              alignment: Alignment.centerLeft,
              child: Chip(
                avatar: _attachmentThumb != null
                    ? CircleAvatar(
                        backgroundImage: FileImage(File(_attachmentThumb!)),
                      )
                    : const Icon(Icons.attach_file, size: 18),
                label: Text(
                  _attachment!.name,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
                deleteIcon: const Icon(Icons.close, size: 18),
                onDeleted: () => setState(() {
                  _attachment = null;
                  _attachmentThumb = null;
                }),
              ),
            ),
          ),
        Padding(
          padding: const EdgeInsets.fromLTRB(12, 6, 12, 12),
          child: Row(
            children: [
              IconButton(
                icon: const Icon(Icons.attach_file),
                tooltip: 'Lampirkan foto/file',
                onPressed: _busy ? null : _pickAttachment,
              ),
              IconButton(
                icon: Icon(_listening ? Icons.mic_off : Icons.mic),
                color: _listening ? Colors.red : null,
                tooltip: 'Input suara',
                onPressed: _busy ? null : _toggleListening,
              ),
              Expanded(
                child: TextField(
                  controller: _inputCtrl,
                  decoration: const InputDecoration(
                    hintText: 'Tulis pertanyaan…',
                    border: OutlineInputBorder(),
                    isDense: true,
                  ),
                  minLines: 1,
                  maxLines: 5,
                  onSubmitted: (_) => _send(),
                ),
              ),
              const SizedBox(width: 8),
              FilledButton(
                onPressed: _busy ? null : _send,
                child: const Icon(Icons.send),
              ),
            ],
          ),
        ),
      ],
    );
  }
}
