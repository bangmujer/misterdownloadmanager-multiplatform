import 'dart:io';

import 'package:flutter/material.dart';
import 'package:share_plus/share_plus.dart';
import 'package:url_launcher/url_launcher.dart';

import '../core/download_engine.dart';
import '../media/media_service.dart';
import 'file_sharing.dart';

/// File Saya — manajer file folder unduhan: telusuri folder, cari,
/// urutkan, putar media, bagikan, hapus. Buka dengan aplikasi sistem
/// hanya di desktop (di HP, pakai Putar / Bagikan).
class MyFilesView extends StatefulWidget {
  const MyFilesView({
    super.key,
    required this.service,
    required this.onOpenPlayer,
  });
  final MediaPlayerService service;
  final VoidCallback onOpenPlayer;

  @override
  State<MyFilesView> createState() => _MyFilesViewState();
}

enum _Sort { name, date, size }

class _MyFilesViewState extends State<MyFilesView> {
  Directory? _root;
  Directory? _dir;
  List<FileSystemEntity> _items = [];
  String _query = '';
  _Sort _sort = _Sort.date;
  bool _busy = false;
  final _searchCtrl = TextEditingController();

  @override
  void initState() {
    super.initState();
    _load();
  }

  @override
  void dispose() {
    _searchCtrl.dispose();
    super.dispose();
  }

  Future<void> _load() async {
    setState(() => _busy = true);
    try {
      final root = await downloadDir();
      final dir = _dir ?? root;
      final items = await dir.list().toList();
      if (!mounted) return;
      setState(() {
        _root = root;
        _dir = dir;
        _items = items;
      });
    } catch (_) {
      if (mounted) setState(() => _items = []);
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  List<FileSystemEntity> get _visible {
    var list = List.of(_items);
    if (_query.isNotEmpty) {
      final q = _query.toLowerCase();
      list = list
          .where(
            (e) => e.path
                .split(Platform.pathSeparator)
                .last
                .toLowerCase()
                .contains(q),
          )
          .toList();
    }
    list.sort((a, b) {
      final aDir = a is Directory;
      final bDir = b is Directory;
      if (aDir != bDir) return aDir ? -1 : 1;
      switch (_sort) {
        case _Sort.name:
          return a.path.toLowerCase().compareTo(b.path.toLowerCase());
        case _Sort.date:
          return b.statSync().modified.compareTo(a.statSync().modified);
        case _Sort.size:
          final sa = a is File ? a.statSync().size : 0;
          final sb = b is File ? b.statSync().size : 0;
          return sb.compareTo(sa);
      }
    });
    return list;
  }

  Future<void> _delete(FileSystemEntity e) async {
    final ok = await showDialog<bool>(
      context: context,
      builder: (ctx) => AlertDialog(
        title: const Text('Hapus file?'),
        content: Text(e.path.split(Platform.pathSeparator).last),
        actions: [
          TextButton(
            onPressed: () => Navigator.pop(ctx, false),
            child: const Text('Batal'),
          ),
          FilledButton(
            onPressed: () => Navigator.pop(ctx, true),
            child: const Text('Hapus'),
          ),
        ],
      ),
    );
    if (ok != true) return;
    try {
      await e.delete(recursive: true);
    } catch (_) {}
    await _load();
  }

  @override
  Widget build(BuildContext context) {
    final isDesktop =
        Platform.isWindows || Platform.isLinux || Platform.isMacOS;
    final items = _visible;
    final canGoUp = _dir != null &&
        _root != null &&
        _dir!.path != _root!.path;
    return Column(
      children: [
        Padding(
          padding: const EdgeInsets.fromLTRB(16, 12, 16, 0),
          child: Row(
            children: [
              if (canGoUp)
                IconButton(
                  icon: const Icon(Icons.arrow_back),
                  onPressed: () async {
                    _dir = _dir!.parent;
                    await _load();
                  },
                  tooltip: 'Kembali',
                ),
              Expanded(
                child: TextField(
                  controller: _searchCtrl,
                  decoration: const InputDecoration(
                    hintText: 'Cari file…',
                    border: OutlineInputBorder(),
                    isDense: true,
                    prefixIcon: Icon(Icons.search),
                  ),
                  onChanged: (v) => setState(() => _query = v),
                ),
              ),
              PopupMenuButton<_Sort>(
                icon: const Icon(Icons.sort),
                onSelected: (s) => setState(() => _sort = s),
                itemBuilder: (ctx) => const [
                  PopupMenuItem(
                    value: _Sort.date,
                    child: Text('Terbaru'),
                  ),
                  PopupMenuItem(
                    value: _Sort.name,
                    child: Text('Nama'),
                  ),
                  PopupMenuItem(value: _Sort.size, child: Text('Ukuran')),
                ],
              ),
              IconButton(
                icon: const Icon(Icons.wifi),
                onPressed: () => Navigator.of(context).push(
                  MaterialPageRoute(
                    builder: (_) => const FileSharingView(),
                  ),
                ),
                tooltip: 'Bagikan via WiFi',
              ),
              IconButton(
                icon: const Icon(Icons.refresh),
                onPressed: _busy ? null : _load,
                tooltip: 'Muat ulang',
              ),
            ],
          ),
        ),
        if (_dir != null && _root != null && _dir!.path != _root!.path)
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 8, 16, 0),
            child: Align(
              alignment: Alignment.centerLeft,
              child: Text(
                _dir!.path.replaceFirst(_root!.path, '').replaceAll(
                  Platform.pathSeparator,
                  ' / ',
                ),
                style: const TextStyle(color: Colors.white70),
              ),
            ),
          ),
        Expanded(
          child: _items.isEmpty && !_busy
              ? const Center(child: Text('Folder unduhan masih kosong.'))
              : ListView.builder(
                  padding: const EdgeInsets.all(8),
                  itemCount: items.length,
                  itemBuilder: (context, i) {
                    final e = items[i];
                    final name = e.path.split(Platform.pathSeparator).last;
                    final isDir = e is Directory;
                    final isMedia = e is File && isMediaFile(e.path);
                    final size = e is File ? e.statSync().size : 0;
                    return Card(
                      child: ListTile(
                        leading: Icon(
                          isDir
                              ? Icons.folder
                              : isVideoFile(e.path)
                              ? Icons.movie
                              : isAudioFile(e.path)
                              ? Icons.music_note
                              : Icons.insert_drive_file,
                        ),
                        title: Text(
                          name,
                          maxLines: 1,
                          overflow: TextOverflow.ellipsis,
                        ),
                        subtitle: isDir
                            ? const Text('Folder')
                            : Text(
                                '${formatBytes(size)} · '
                                '${e.statSync().modified.day}/${e.statSync().modified.month}/${e.statSync().modified.year}',
                              ),
                        trailing: Row(
                          mainAxisSize: MainAxisSize.min,
                          children: [
                            if (isMedia)
                              IconButton(
                                icon: const Icon(Icons.play_arrow),
                                tooltip: 'Putar',
                                onPressed: () async {
                                  await widget.service.playSingle(
                                    MediaTrack(
                                      name,
                                      e.path,
                                      size,
                                      isVideoFile(e.path),
                                    ),
                                  );
                                  widget.onOpenPlayer();
                                },
                              ),
                            if (e is File && isDesktop)
                              IconButton(
                                icon: const Icon(Icons.open_in_new),
                                tooltip: 'Buka',
                                onPressed: () =>
                                    launchUrl(Uri.file(e.path)),
                              ),
                            if (e is File)
                              IconButton(
                                icon: const Icon(Icons.share),
                                tooltip: 'Bagikan',
                                onPressed: () =>
                                    SharePlus.instance.share(
                                      ShareParams(files: [XFile(e.path)]),
                                    ),
                              ),
                            IconButton(
                              icon: const Icon(Icons.delete),
                              tooltip: 'Hapus',
                              onPressed: () => _delete(e),
                            ),
                          ],
                        ),
                        onTap: isDir
                            ? () async {
                                _dir = e;
                                await _load();
                              }
                            : isMedia
                            ? () async {
                                await widget.service.playSingle(
                                  MediaTrack(
                                    name,
                                    e.path,
                                    size,
                                    isVideoFile(e.path),
                                  ),
                                );
                                widget.onOpenPlayer();
                              }
                            : null,
                      ),
                    );
                  },
                ),
        ),
      ],
    );
  }
}
