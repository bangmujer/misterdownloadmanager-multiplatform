import 'dart:async';
import 'dart:io';
import 'dart:typed_data';

import 'package:archive/archive.dart';
import 'package:dtorrent_parser/dtorrent_parser.dart';
import 'package:file_picker/file_picker.dart';
import 'package:flutter/material.dart';
import 'package:flutter/services.dart';
import 'package:flutter_secure_storage/flutter_secure_storage.dart';
import 'package:share_plus/share_plus.dart';

import '../core/download_engine.dart';
import '../core/link_resolver.dart';
import '../core/platform_detect.dart';
import '../platforms/debrid/debrid_client.dart';
import '../platforms/mega/mega_client.dart';
import '../platforms/terabox/terabox_client.dart';
import '../platforms/torrent/torrent_client.dart';
import '../platforms/youtube/youtube_view.dart';
import 'download_manager.dart';

/// Tab Unduh: resolver link + antrean + tampilan MEGA / Terabox /
/// Torrent / Debrid / Arsip. Unduhan jalan lewat [DownloadManager]
/// (antre maks 3 bareng, jeda/lanjut, tersimpan saat app ditutup).
class DownloadsView extends StatefulWidget {
  const DownloadsView({
    super.key,
    required this.manager,
    required this.teraboxNdus,
    required this.cobaltInstance,
    required this.onHistoryChanged,
  });

  final DownloadManager manager;
  final String teraboxNdus;
  final String cobaltInstance;
  final VoidCallback onHistoryChanged;

  @override
  State<DownloadsView> createState() => DownloadsViewState();
}

class DownloadsViewState extends State<DownloadsView> {
  int _section = 0; // 0 Unduh, 1 MEGA, 2 Terabox, 3 Torrent, 4 Debrid, 5 Arsip

  // Resolver (Unduh).
  final _linkCtrl = TextEditingController();
  bool _busy = false;
  String? _error;
  ResolveResult? _result;

  // MEGA.
  final _megaCtrl = TextEditingController();
  bool _megaBusy = false;
  String? _megaError;
  MegaFileInfo? _megaFile;
  MegaLink? _megaLink;
  List<MegaFolderNode>? _megaFolder;
  final _megaDownloading = <String>{};

  // Terabox.
  final _tbCtrl = TextEditingController();
  bool _tbBusy = false;
  String? _tbError;
  List<TeraboxFile>? _tbFiles;
  final _tbPath = <(String name, int fsId)>[];
  Uri? _tbShareUri;
  final _tbDownloading = <int>{};

  // Torrent.
  final _magnetCtrl = TextEditingController();
  bool _torrentBusy = false;
  String? _torrentError;
  TorrentMeta? _torrentMeta;
  Torrent? _torrentObj;
  TorrentDownload? _torrentDl;
  double _torrentProgress = 0;
  int _torrentPeers = 0;
  String _torrentSpeed = '';

  // Debrid.
  DebridService _debridService = DebridService.realDebrid;
  final _debridKeyCtrl = TextEditingController();
  final _debridLinkCtrl = TextEditingController();
  bool _debridBusy = false;
  String? _debridError;

  // Arsip.
  List<FileSystemEntity> _archives = [];
  bool _archiveBusy = false;
  String? _archiveMsg;

  static const _secure = FlutterSecureStorage();

  @override
  void dispose() {
    _linkCtrl.dispose();
    _megaCtrl.dispose();
    _tbCtrl.dispose();
    _magnetCtrl.dispose();
    _debridKeyCtrl.dispose();
    _debridLinkCtrl.dispose();
    unawaited(_torrentDl?.stop());
    super.dispose();
  }

  /// Dipanggil tab Browser ("Unduh link ini") — isi link + cari.
  void loadLink(String url) {
    _linkCtrl.text = url;
    setState(() => _section = 0);
    _resolve();
  }

  /// Dipanggil tombol "Unduh di MDM" di halaman share Terabox —
  /// isi link + buka daftar file share itu.
  void prefillTerabox(String url) {
    _tbCtrl.text = url;
    setState(() => _section = 2);
    _listTerabox();
  }

  Future<void> _paste(TextEditingController ctrl) async {
    final data = await Clipboard.getData(Clipboard.kTextPlain);
    final text = data?.text ?? '';
    final url = extractUrl(text);
    ctrl.text = url ?? text.trim();
  }

  void _snack(String msg) {
    if (!mounted) return;
    ScaffoldMessenger.of(
      context,
    ).showSnackBar(SnackBar(content: Text(msg)));
  }

  // ---------- Resolver ----------

  Future<void> _resolve() async {
    final raw = _linkCtrl.text.trim();
    if (raw.isEmpty) return;
    final url = extractUrl(raw) ?? normalizeUrl(raw);
    setState(() {
      _busy = true;
      _error = null;
      _result = null;
    });
    try {
      final res = await resolveLink(
        url,
        teraboxNdus: widget.teraboxNdus.isEmpty
            ? null
            : widget.teraboxNdus,
        cobaltInstance: widget.cobaltInstance,
      );
      if (!mounted) return;
      setState(() => _result = res);
    } catch (e) {
      if (!mounted) return;
      setState(() => _error = e.toString().replaceFirst('Exception: ', ''));
    } finally {
      if (mounted) setState(() => _busy = false);
    }
  }

  Widget _resolverSection() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Text(
          'Tempel link apa saja — MDM akan cari link finalnya, lalu ambil medianya.',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _linkCtrl,
          decoration: InputDecoration(
            hintText: 'Tempel link di sini…',
            border: const OutlineInputBorder(),
            suffixIcon: IconButton(
              icon: const Icon(Icons.paste),
              onPressed: () => _paste(_linkCtrl),
              tooltip: 'Tempel',
            ),
          ),
          onSubmitted: (_) => _resolve(),
        ),
        const SizedBox(height: 12),
        FilledButton.icon(
          onPressed: _busy ? null : _resolve,
          icon: _busy
              ? const SizedBox(
                  width: 16,
                  height: 16,
                  child: CircularProgressIndicator(strokeWidth: 2),
                )
              : const Icon(Icons.search),
          label: Text(_busy ? 'Mencari…' : 'Cari link final'),
        ),
        const SizedBox(height: 8),
        const Wrap(
          spacing: 6,
          runSpacing: 6,
          children: [
            Chip(label: Text('Terabox')),
            Chip(label: Text('MEGA')),
            Chip(label: Text('YouTube')),
            Chip(label: Text('Facebook')),
            Chip(label: Text('Instagram')),
            Chip(label: Text('Threads')),
            Chip(label: Text('X')),
            Chip(label: Text('TikTok')),
            Chip(label: Text('Dropbox')),
            Chip(label: Text('Google Drive')),
            Chip(label: Text('MediaFire')),
            Chip(label: Text('PixelDrain')),
            Chip(label: Text('GoFile')),
            Chip(label: Text('Short link')),
          ],
        ),
        if (_error != null) ...[
          const SizedBox(height: 16),
          Card(
            color: Colors.red.shade900,
            child: Padding(
              padding: const EdgeInsets.all(12),
              child: Text(_error!),
            ),
          ),
        ],
        if (_result != null) ...[
          const SizedBox(height: 16),
          _resultCard(_result!),
        ],
      ],
    );
  }

  Widget _resultCard(ResolveResult r) {
    return Card(
      child: Padding(
        padding: const EdgeInsets.all(12),
        child: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                Chip(label: Text(platformLabel(r.platform))),
                const SizedBox(width: 8),
                if (r.chain.length > 1)
                  Chip(label: Text('${r.chain.length - 1} lompatan')),
              ],
            ),
            const SizedBox(height: 8),
            const Text(
              'Link final:',
              style: TextStyle(fontWeight: FontWeight.bold),
            ),
            SelectableText(r.finalUrl),
            const SizedBox(height: 8),
            Row(
              children: [
                TextButton.icon(
                  onPressed: () {
                    Clipboard.setData(ClipboardData(text: r.finalUrl));
                    _snack('Link final disalin');
                  },
                  icon: const Icon(Icons.copy),
                  label: const Text('Salin'),
                ),
                TextButton.icon(
                  onPressed: () => SharePlus.instance.share(
                    ShareParams(text: r.finalUrl, subject: 'MDM'),
                  ),
                  icon: const Icon(Icons.share),
                  label: const Text('Bagikan'),
                ),
              ],
            ),
            if (r.note != null) ...[
              const SizedBox(height: 4),
              Text(r.note!, style: const TextStyle(color: Colors.amber)),
            ],
            if (r.candidates.isNotEmpty) ...[
              const Divider(),
              const Text(
                'Bisa diunduh:',
                style: TextStyle(fontWeight: FontWeight.bold),
              ),
              const SizedBox(height: 8),
              for (final c in r.candidates)
                Card(
                  child: ListTile(
                    title: Text(
                      c.title,
                      maxLines: 2,
                      overflow: TextOverflow.ellipsis,
                    ),
                    subtitle: Text(
                      '${c.quality} · ${c.ext.toUpperCase()}'
                      '${c.size > 0 ? ' · ${formatBytes(c.size)}' : ''}',
                    ),
                    trailing: IconButton(
                      icon: const Icon(Icons.download),
                      onPressed: () {
                        widget.manager.enqueue(
                          c,
                          platformLabel(r.platform),
                        );
                        _snack('Ditambahkan ke antrean');
                      },
                    ),
                  ),
                ),
            ],
            if (r.needsTeraboxLogin)
              const Text(
                'Terabox butuh login — isi cookie ndus di tab Tools.',
                style: TextStyle(color: Colors.amber),
              ),
          ],
        ),
      ),
    );
  }

  // ---------- Antrean ----------

  Widget _queueSection() {
    return ListenableBuilder(
      listenable: widget.manager,
      builder: (context, _) {
        final jobs = widget.manager.jobs;
        if (jobs.isEmpty) return const SizedBox.shrink();
        final active = jobs
            .where((j) => j.status != DownloadStatus.completed)
            .toList();
        return Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Row(
              children: [
                const Text(
                  'Antrean',
                  style: TextStyle(fontWeight: FontWeight.bold, fontSize: 16),
                ),
                const Spacer(),
                if (jobs.any(
                  (j) => j.status == DownloadStatus.completed,
                ))
                  TextButton(
                    onPressed: widget.manager.clearCompleted,
                    child: const Text('Bersihkan selesai'),
                  ),
              ],
            ),
            const SizedBox(height: 8),
            for (final job in jobs) _jobTile(job),
            if (active.isEmpty) const SizedBox(height: 8),
          ],
        );
      },
    );
  }

  Widget _jobTile(DownloadJob job) {
    final status = switch (job.status) {
      DownloadStatus.queued => 'Antre',
      DownloadStatus.downloading =>
        '${(job.progress * 100).toStringAsFixed(0)}% · ${formatSpeed(job.speedBps)}',
      DownloadStatus.paused =>
        'Jeda · ${formatBytes(job.received)} / ${formatBytes(job.size)}',
      DownloadStatus.completed => 'Selesai',
      DownloadStatus.failed => 'Gagal: ${job.error ?? ''}',
    };
    return Card(
      child: ListTile(
        title: Text(job.title, maxLines: 1, overflow: TextOverflow.ellipsis),
        subtitle: Column(
          crossAxisAlignment: CrossAxisAlignment.start,
          children: [
            Text(
              '${job.platformLabel} · ${formatBytes(job.size)} · $status',
            ),
            if (job.status == DownloadStatus.downloading ||
                job.status == DownloadStatus.paused)
              Padding(
                padding: const EdgeInsets.only(top: 6),
                child: LinearProgressIndicator(value: job.progress),
              ),
          ],
        ),
        trailing: Row(
          mainAxisSize: MainAxisSize.min,
          children: [
            if (job.status == DownloadStatus.downloading)
              IconButton(
                icon: const Icon(Icons.pause),
                tooltip: 'Jeda',
                onPressed: () => widget.manager.pause(job),
              ),
            if (job.status == DownloadStatus.paused ||
                job.status == DownloadStatus.failed)
              IconButton(
                icon: const Icon(Icons.play_arrow),
                tooltip: 'Lanjut',
                onPressed: () => widget.manager.resume(job),
              ),
            IconButton(
              icon: const Icon(Icons.close),
              tooltip: 'Batal',
              onPressed: () => widget.manager.cancel(job),
            ),
          ],
        ),
      ),
    );
  }

  // ---------- MEGA ----------

  String _extOf(String name) {
    final i = name.lastIndexOf('.');
    if (i < 0 || i == name.length - 1) return 'bin';
    return name.substring(i + 1);
  }

  Future<void> _resolveMega() async {
    final raw = _megaCtrl.text.trim();
    if (raw.isEmpty) return;
    final uri = Uri.tryParse(extractUrl(raw) ?? normalizeUrl(raw));
    if (uri == null) {
      setState(() => _megaError = 'Link tidak valid.');
      return;
    }
    setState(() {
      _megaBusy = true;
      _megaError = null;
      _megaFile = null;
      _megaLink = null;
      _megaFolder = null;
    });
    try {
      final folder = parseMegaFolderLink(uri);
      if (folder != null) {
        final files = await megaFolderFiles(folder.handle, folder.key);
        if (!mounted) return;
        setState(() => _megaFolder = files);
        return;
      }
      final link = parseMegaLink(uri);
      if (link == null) throw Exception('Link MEGA tidak valid.');
      final info = await megaFileInfo(link);
      if (!mounted) return;
      setState(() {
        _megaFile = info;
        _megaLink = link;
      });
    } catch (e) {
      if (!mounted) return;
      setState(() => _megaError = e.toString().replaceFirst('Exception: ', ''));
    } finally {
      if (mounted) setState(() => _megaBusy = false);
    }
  }

  void _enqueueMegaFile(String title, String url, int size, MegaLink link) {
    widget.manager.enqueue(
      Candidate(
        title: title,
        quality: 'MEGA',
        ext: _extOf(title),
        url: url,
        size: size,
        megaLink: link,
        isMegaEncrypted: true,
      ),
      'MEGA',
    );
    _snack('Ditambahkan ke antrean');
  }

  Widget _megaSection() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Text(
          'MEGA — tempel link file atau folder publik. Folder dibaca '
          'langsung dari API MEGA (tanpa login).',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _megaCtrl,
          decoration: InputDecoration(
            hintText: 'Link MEGA (file / folder)…',
            border: const OutlineInputBorder(),
            suffixIcon: IconButton(
              icon: const Icon(Icons.paste),
              onPressed: () => _paste(_megaCtrl),
              tooltip: 'Tempel',
            ),
          ),
          onSubmitted: (_) => _resolveMega(),
        ),
        const SizedBox(height: 12),
        FilledButton.icon(
          onPressed: _megaBusy ? null : _resolveMega,
          icon: const Icon(Icons.folder_open),
          label: Text(_megaBusy ? 'Membaca…' : 'Buka link MEGA'),
        ),
        if (_megaError != null) ...[
          const SizedBox(height: 12),
          Text(_megaError!, style: const TextStyle(color: Colors.redAccent)),
        ],
        if (_megaFile != null && _megaLink != null) ...[
          const SizedBox(height: 12),
          Card(
            child: ListTile(
              leading: const Icon(Icons.insert_drive_file),
              title: Text(_megaFile!.name),
              subtitle: Text(formatBytes(_megaFile!.size)),
              trailing: IconButton(
                icon: const Icon(Icons.download),
                onPressed: () => _enqueueMegaFile(
                  _megaFile!.name,
                  _megaFile!.downloadUrl,
                  _megaFile!.size,
                  _megaLink!,
                ),
              ),
            ),
          ),
        ],
        if (_megaFolder != null) ...[
          const SizedBox(height: 12),
          Text(
            '${_megaFolder!.length} file di folder',
            style: const TextStyle(fontWeight: FontWeight.bold),
          ),
          const SizedBox(height: 8),
          for (final node in _megaFolder!)
            Card(
              child: ListTile(
                leading: const Icon(Icons.insert_drive_file),
                title: Text(
                  node.path,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
                subtitle: Text(formatBytes(node.size)),
                trailing: _megaDownloading.contains(node.handle)
                    ? const SizedBox(
                        width: 20,
                        height: 20,
                        child: CircularProgressIndicator(strokeWidth: 2),
                      )
                    : IconButton(
                        icon: const Icon(Icons.download),
                        onPressed: () async {
                          setState(
                            () => _megaDownloading.add(node.handle),
                          );
                          try {
                            final url = await megaFolderFileUrl(node);
                            if (!mounted) return;
                            _enqueueMegaFile(
                              node.name,
                              url,
                              node.size,
                              MegaLink(node.handle, node.mergedKey),
                            );
                          } catch (e) {
                            _snack(
                              'Gagal: ${e.toString().replaceFirst('Exception: ', '')}',
                            );
                          } finally {
                            if (mounted) {
                              setState(
                                () => _megaDownloading.remove(node.handle),
                              );
                            }
                          }
                        },
                      ),
              ),
            ),
        ],
      ],
    );
  }

  // ---------- Terabox ----------

  Future<void> _listTerabox() async {
    final raw = _tbCtrl.text.trim();
    if (raw.isEmpty) return;
    final uri = Uri.tryParse(extractUrl(raw) ?? normalizeUrl(raw));
    if (uri == null) {
      setState(() => _tbError = 'Link tidak valid.');
      return;
    }
    setState(() {
      _tbBusy = true;
      _tbError = null;
      _tbFiles = null;
      _tbShareUri = uri;
      _tbPath.clear();
    });
    try {
      final client = TeraboxClient(widget.teraboxNdus);
      final files = await client.listFiles(uri);
      if (!mounted) return;
      setState(() => _tbFiles = files);
    } catch (e) {
      if (!mounted) return;
      setState(() => _tbError = e.toString().replaceFirst('Exception: ', ''));
    } finally {
      if (mounted) setState(() => _tbBusy = false);
    }
  }

  Future<void> _openTbDir(TeraboxFile dir) async {
    final uri = _tbShareUri;
    if (uri == null) return;
    setState(() => _tbBusy = true);
    try {
      final client = TeraboxClient(widget.teraboxNdus);
      final files = await client.listFiles(uri, dirFsId: dir.fsId);
      if (!mounted) return;
      setState(() {
        _tbFiles = files;
        _tbPath.add((dir.name, dir.fsId));
      });
    } catch (e) {
      if (!mounted) return;
      setState(() => _tbError = e.toString().replaceFirst('Exception: ', ''));
    } finally {
      if (mounted) setState(() => _tbBusy = false);
    }
  }

  Future<void> _tbBack() async {
    final uri = _tbShareUri;
    if (uri == null || _tbPath.isEmpty) return;
    setState(() => _tbBusy = true);
    try {
      final client = TeraboxClient(widget.teraboxNdus);
      _tbPath.removeLast();
      final dirId = _tbPath.isEmpty ? 0 : _tbPath.last.$2;
      final files = await client.listFiles(uri, dirFsId: dirId);
      if (!mounted) return;
      setState(() => _tbFiles = files);
    } catch (e) {
      if (!mounted) return;
      setState(() => _tbError = e.toString().replaceFirst('Exception: ', ''));
    } finally {
      if (mounted) setState(() => _tbBusy = false);
    }
  }

  Widget _teraboxSection() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Text(
          'Terabox — tempel link share, buka folder, unduh file-nya. '
          'Butuh cookie ndus (di tab Tools) untuk share yang butuh login.',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _tbCtrl,
          decoration: InputDecoration(
            hintText: 'Link share Terabox…',
            border: const OutlineInputBorder(),
            suffixIcon: IconButton(
              icon: const Icon(Icons.paste),
              onPressed: () => _paste(_tbCtrl),
              tooltip: 'Tempel',
            ),
          ),
          onSubmitted: (_) => _listTerabox(),
        ),
        const SizedBox(height: 12),
        FilledButton.icon(
          onPressed: _tbBusy ? null : _listTerabox,
          icon: const Icon(Icons.folder_open),
          label: Text(_tbBusy ? 'Membaca…' : 'Buka share Terabox'),
        ),
        if (_tbError != null) ...[
          const SizedBox(height: 12),
          Text(_tbError!, style: const TextStyle(color: Colors.redAccent)),
        ],
        if (_tbPath.isNotEmpty) ...[
          const SizedBox(height: 12),
          Row(
            children: [
              IconButton(
                icon: const Icon(Icons.arrow_back),
                onPressed: _tbBack,
                tooltip: 'Kembali',
              ),
              Expanded(
                child: Text(
                  _tbPath.map((e) => e.$1).join(' / '),
                  overflow: TextOverflow.ellipsis,
                ),
              ),
            ],
          ),
        ],
        if (_tbFiles != null) ...[
          const SizedBox(height: 12),
          Text(
            '${_tbFiles!.length} item',
            style: const TextStyle(fontWeight: FontWeight.bold),
          ),
          const SizedBox(height: 8),
          for (final f in _tbFiles!)
            Card(
              child: ListTile(
                leading: Icon(
                  f.isDir ? Icons.folder : Icons.insert_drive_file,
                ),
                title: Text(
                  f.name,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
                subtitle: f.isDir
                    ? const Text('Folder')
                    : Text(formatBytes(f.size)),
                trailing: f.isDir
                    ? IconButton(
                        icon: const Icon(Icons.chevron_right),
                        onPressed: () => _openTbDir(f),
                      )
                    : _tbDownloading.contains(f.fsId)
                    ? const SizedBox(
                        width: 20,
                        height: 20,
                        child: CircularProgressIndicator(strokeWidth: 2),
                      )
                    : IconButton(
                        icon: const Icon(Icons.download),
                        onPressed: () async {
                          final uri = _tbShareUri;
                          if (uri == null) return;
                          setState(() => _tbDownloading.add(f.fsId));
                          try {
                            final url = await TeraboxClient(
                              widget.teraboxNdus,
                            ).directLink(uri, f);
                            if (!mounted) return;
                            widget.manager.enqueue(
                              Candidate(
                                title: f.name,
                                quality: 'Terabox',
                                ext: _extOf(f.name),
                                url: url,
                                size: f.size,
                              ),
                              'Terabox',
                            );
                            _snack('Ditambahkan ke antrean');
                          } catch (e) {
                            _snack(
                              'Gagal: ${e.toString().replaceFirst('Exception: ', '')}',
                            );
                          } finally {
                            if (mounted) {
                              setState(
                                () => _tbDownloading.remove(f.fsId),
                              );
                            }
                          }
                        },
                      ),
              ),
            ),
        ],
      ],
    );
  }

  // ---------- Torrent ----------

  Future<void> _pickTorrentFile() async {
    final files = await FilePicker.pickFiles(
      type: FileType.custom,
      allowedExtensions: ['torrent'],
    );
    if (files.isEmpty) return;
    final bytes = await files.first.readAsBytes();
    setState(() {
      _torrentBusy = true;
      _torrentError = null;
      _torrentMeta = null;
      _torrentObj = null;
    });
    try {
      final torrent = await Torrent.parseFromBytes(
        Uint8List.fromList(bytes),
      );
      if (!mounted) return;
      setState(() {
        _torrentObj = torrent;
        _torrentMeta = metaFromTorrent(torrent);
      });
    } catch (e) {
      if (!mounted) return;
      setState(
        () => _torrentError = e.toString().replaceFirst('Exception: ', ''),
      );
    } finally {
      if (mounted) setState(() => _torrentBusy = false);
    }
  }

  Future<void> _resolveMagnet() async {
    final raw = _magnetCtrl.text.trim();
    final parsed = parseMagnet(raw);
    if (parsed == null) {
      setState(() => _torrentError = 'Magnet tidak valid.');
      return;
    }
    setState(() {
      _torrentBusy = true;
      _torrentError = null;
      _torrentMeta = null;
      _torrentObj = null;
    });
    try {
      final dl = TorrentDownload(
        TorrentMeta(
          parsed.name ?? parsed.infoHashHex,
          0,
          const [],
          parsed.trackers,
          parsed.infoHashHex,
        ),
        (await downloadDir()).path,
      );
      final torrent = await dl.fetchMetadataFromMagnet(parsed.infoHashHex);
      await dl.stop();
      if (!mounted) return;
      setState(() {
        _torrentObj = torrent;
        _torrentMeta = metaFromTorrent(torrent);
      });
    } catch (e) {
      if (!mounted) return;
      setState(
        () => _torrentError =
            'Metadata tidak ketemu (butuh peer via DHT): '
            '${e.toString().replaceFirst('Exception: ', '')}',
      );
    } finally {
      if (mounted) setState(() => _torrentBusy = false);
    }
  }

  Future<void> _startTorrent() async {
    final torrent = _torrentObj;
    final meta = _torrentMeta;
    if (torrent == null || meta == null) return;
    final dir = await downloadDir();
    final dl = TorrentDownload(meta, dir.path);
    setState(() {
      _torrentDl = dl;
      _torrentProgress = 0;
    });
    try {
      await dl.startFromTorrent(torrent);
      dl.progressStream.listen((p) {
        if (!mounted) return;
        setState(() {
          _torrentProgress = p.$1;
          _torrentSpeed = formatSpeed(p.$3.round());
          _torrentPeers = dl.peers;
        });
        if (p.$1 >= 1.0) {
          widget.onHistoryChanged();
        }
      });
    } catch (e) {
      if (!mounted) return;
      setState(
        () => _torrentError = e.toString().replaceFirst('Exception: ', ''),
      );
    }
  }

  Widget _torrentSection() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Text(
          'Torrent — file .torrent atau magnet. Unduhan peer-to-peer '
          '(DHT + tracker HTTP; tracker UDP tidak didukung).',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 12),
        Row(
          children: [
            FilledButton.icon(
              onPressed: _torrentBusy ? null : _pickTorrentFile,
              icon: const Icon(Icons.file_open),
              label: const Text('Pilih file .torrent'),
            ),
          ],
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _magnetCtrl,
          decoration: InputDecoration(
            hintText: 'magnet:?xt=urn:btih:…',
            border: const OutlineInputBorder(),
            suffixIcon: IconButton(
              icon: const Icon(Icons.paste),
              onPressed: () => _paste(_magnetCtrl),
              tooltip: 'Tempel',
            ),
          ),
          onSubmitted: (_) => _resolveMagnet(),
        ),
        const SizedBox(height: 12),
        FilledButton.icon(
          onPressed: _torrentBusy ? null : _resolveMagnet,
          icon: const Icon(Icons.link),
          label: Text(_torrentBusy ? 'Mencari peer…' : 'Buka magnet'),
        ),
        if (_torrentError != null) ...[
          const SizedBox(height: 12),
          Text(
            _torrentError!,
            style: const TextStyle(color: Colors.redAccent),
          ),
        ],
        if (_torrentMeta != null) ...[
          const SizedBox(height: 16),
          Card(
            child: Padding(
              padding: const EdgeInsets.all(12),
              child: Column(
                crossAxisAlignment: CrossAxisAlignment.start,
                children: [
                  Text(
                    _torrentMeta!.name,
                    style: const TextStyle(fontWeight: FontWeight.bold),
                  ),
                  const SizedBox(height: 4),
                  Text(
                    '${formatBytes(_torrentMeta!.totalSize)} · '
                    '${_torrentMeta!.files.length} file · '
                    '${_torrentMeta!.announce.length} tracker',
                  ),
                  if (_torrentMeta!.files.length > 1) ...[
                    const SizedBox(height: 8),
                    for (final f in _torrentMeta!.files.take(8))
                      Text(
                        '• ${f.$1} (${formatBytes(f.$2)})',
                        maxLines: 1,
                        overflow: TextOverflow.ellipsis,
                      ),
                    if (_torrentMeta!.files.length > 8)
                      Text('• … +${_torrentMeta!.files.length - 8} lagi'),
                  ],
                  const SizedBox(height: 12),
                  if (_torrentDl == null)
                    FilledButton.icon(
                      onPressed: _startTorrent,
                      icon: const Icon(Icons.download),
                      label: const Text('Unduh torrent ini'),
                    )
                  else ...[
                    LinearProgressIndicator(value: _torrentProgress),
                    const SizedBox(height: 8),
                    Text(
                      '${(_torrentProgress * 100).toStringAsFixed(1)}% · '
                      '$_torrentSpeed · $_torrentPeers peer',
                    ),
                    const SizedBox(height: 8),
                    Row(
                      children: [
                        if (_torrentDl!.isRunning)
                          FilledButton.icon(
                            onPressed: () => _torrentDl!.pause(),
                            icon: const Icon(Icons.pause),
                            label: const Text('Jeda'),
                          )
                        else
                          FilledButton.icon(
                            onPressed: () => _torrentDl!.resume(),
                            icon: const Icon(Icons.play_arrow),
                            label: const Text('Lanjut'),
                          ),
                        const SizedBox(width: 8),
                        OutlinedButton.icon(
                          onPressed: () async {
                            await _torrentDl!.stop();
                            if (mounted) {
                              setState(() => _torrentDl = null);
                            }
                          },
                          icon: const Icon(Icons.stop),
                          label: const Text('Berhenti'),
                        ),
                      ],
                    ),
                  ],
                ],
              ),
            ),
          ),
        ],
      ],
    );
  }

  // ---------- Debrid ----------

  String _debridKeyName(DebridService s) =>
      'debrid_${s.name}';

  Future<void> _loadDebridKey() async {
    final key = await _secure.read(key: _debridKeyName(_debridService));
    if (!mounted) return;
    setState(() => _debridKeyCtrl.text = key ?? '');
  }

  Future<void> _saveDebridKey() async {
    await _secure.write(
      key: _debridKeyName(_debridService),
      value: _debridKeyCtrl.text.trim(),
    );
    _snack('API key ${_debridService.label} tersimpan (aman)');
  }

  Future<void> _unrestrict() async {
    final link = _debridLinkCtrl.text.trim();
    if (link.isEmpty) return;
    setState(() {
      _debridBusy = true;
      _debridError = null;
    });
    try {
      final direct = await DebridClient(
        _debridKeyCtrl.text.trim(),
      ).unrestrict(link, _debridService);
      if (!mounted) return;
      final name = Uri.tryParse(direct)?.pathSegments.lastOrNull ?? 'file';
      widget.manager.enqueue(
        Candidate(
          title: name.isEmpty ? 'file' : Uri.decodeComponent(name),
          quality: _debridService.label,
          ext: _extOf(name),
          url: direct,
        ),
        _debridService.label,
      );
      _snack('Ditambahkan ke antrean');
    } catch (e) {
      if (!mounted) return;
      setState(
        () => _debridError = e.toString().replaceFirst('Exception: ', ''),
      );
    } finally {
      if (mounted) setState(() => _debridBusy = false);
    }
  }

  Widget _debridSection() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Text(
          'Debrid — buka link file-host berbayar lewat layanan debrid, '
          'pakai API key kamu sendiri (tersimpan aman di perangkat).',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 12),
        DropdownButton<DebridService>(
          value: _debridService,
          isExpanded: true,
          items: DebridService.values
              .map(
                (s) => DropdownMenuItem(value: s, child: Text(s.label)),
              )
              .toList(),
          onChanged: (s) {
            if (s == null) return;
            setState(() => _debridService = s);
            _loadDebridKey();
          },
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _debridKeyCtrl,
          obscureText: true,
          decoration: const InputDecoration(
            hintText: 'API key layanan debrid…',
            border: OutlineInputBorder(),
          ),
        ),
        const SizedBox(height: 8),
        OutlinedButton.icon(
          onPressed: _saveDebridKey,
          icon: const Icon(Icons.key),
          label: const Text('Simpan key'),
        ),
        const SizedBox(height: 12),
        TextField(
          controller: _debridLinkCtrl,
          decoration: InputDecoration(
            hintText: 'Link file-host / magnet (TorBox)…',
            border: const OutlineInputBorder(),
            suffixIcon: IconButton(
              icon: const Icon(Icons.paste),
              onPressed: () => _paste(_debridLinkCtrl),
              tooltip: 'Tempel',
            ),
          ),
          onSubmitted: (_) => _unrestrict(),
        ),
        const SizedBox(height: 12),
        FilledButton.icon(
          onPressed: _debridBusy ? null : _unrestrict,
          icon: const Icon(Icons.lock_open),
          label: Text(_debridBusy ? 'Membuka…' : 'Buka link + unduh'),
        ),
        if (_debridError != null) ...[
          const SizedBox(height: 12),
          Text(
            _debridError!,
            style: const TextStyle(color: Colors.redAccent),
          ),
        ],
      ],
    );
  }

  // ---------- Arsip ----------

  Future<void> _refreshArchives() async {
    setState(() => _archiveBusy = true);
    try {
      final dir = await downloadDir();
      final items = await dir.list().toList();
      items.sort(
        (a, b) => b.statSync().modified.compareTo(a.statSync().modified),
      );
      if (!mounted) return;
      setState(
        () => _archives = items
            .where(
              (e) =>
                  e is File &&
                  (e.path.toLowerCase().endsWith('.zip') ||
                      e.path.toLowerCase().endsWith('.tar.gz') ||
                      e.path.toLowerCase().endsWith('.tgz') ||
                      e.path.toLowerCase().endsWith('.tar')),
            )
            .toList(),
      );
    } finally {
      if (mounted) setState(() => _archiveBusy = false);
    }
  }

  Future<void> _extract(File archive) async {
    setState(() {
      _archiveBusy = true;
      _archiveMsg = null;
    });
    try {
      final bytes = await archive.readAsBytes();
      final name = archive.path.split(Platform.pathSeparator).last;
      final base = name.replaceAll(
        RegExp(r'\.(zip|tar\.gz|tgz|tar)$', caseSensitive: false),
        '',
      );
      final dir = await downloadDir();
      final outDir = Directory('${dir.path}/$base');
      await outDir.create(recursive: true);
      Archive decoded;
      final lower = archive.path.toLowerCase();
      if (lower.endsWith('.zip')) {
        decoded = ZipDecoder().decodeBytes(bytes);
      } else if (lower.endsWith('.tar.gz') || lower.endsWith('.tgz')) {
        decoded = TarDecoder().decodeBytes(
          GZipDecoder().decodeBytes(bytes),
        );
      } else {
        decoded = TarDecoder().decodeBytes(bytes);
      }
      var count = 0;
      for (final file in decoded.files) {
        if (!file.isFile) continue;
        final target = File('${outDir.path}/${file.name}');
        await target.parent.create(recursive: true);
        await target.writeAsBytes(file.content as List<int>);
        count++;
      }
      if (!mounted) return;
      setState(
        () => _archiveMsg = '$count file diekstrak ke folder $base.',
      );
      widget.onHistoryChanged();
    } catch (e) {
      if (!mounted) return;
      setState(
        () => _archiveMsg =
            'Gagal ekstrak: ${e.toString().replaceFirst('Exception: ', '')}',
      );
    } finally {
      if (mounted) setState(() => _archiveBusy = false);
    }
  }

  Widget _archiveSection() {
    return Column(
      crossAxisAlignment: CrossAxisAlignment.start,
      children: [
        const Text(
          'Arsip — ekstrak ZIP / TAR / TAR.GZ hasil unduhan ke folder. '
          'Remote (unduh dari URL jauh) sudah ditangani tab Unduh.',
          style: TextStyle(color: Colors.white70),
        ),
        const SizedBox(height: 12),
        FilledButton.icon(
          onPressed: _archiveBusy ? null : _refreshArchives,
          icon: const Icon(Icons.refresh),
          label: const Text('Muat daftar arsip'),
        ),
        if (_archiveMsg != null) ...[
          const SizedBox(height: 12),
          Text(_archiveMsg!),
        ],
        if (_archives.isEmpty) ...[
          const SizedBox(height: 12),
          const Text('Belum ada arsip di folder unduhan.'),
        ] else ...[
          const SizedBox(height: 12),
          for (final e in _archives)
            Card(
              child: ListTile(
                leading: const Icon(Icons.archive),
                title: Text(
                  e.path.split(Platform.pathSeparator).last,
                  maxLines: 1,
                  overflow: TextOverflow.ellipsis,
                ),
                subtitle: Text(formatBytes(e.statSync().size)),
                trailing: _archiveBusy
                    ? const SizedBox(
                        width: 20,
                        height: 20,
                        child: CircularProgressIndicator(strokeWidth: 2),
                      )
                    : IconButton(
                        icon: const Icon(Icons.unarchive),
                        tooltip: 'Ekstrak',
                        onPressed: () => _extract(e as File),
                      ),
              ),
            ),
        ],
      ],
    );
  }

  // ---------- Build ----------

  static const _sections = [
    'Unduh',
    'MEGA',
    'Terabox',
    'Torrent',
    'Debrid',
    'Arsip',
    'YouTube',
  ];

  Widget _chipsRow() {
    return SingleChildScrollView(
      scrollDirection: Axis.horizontal,
      child: Row(
        children: [
          for (var i = 0; i < _sections.length; i++)
            Padding(
              padding: const EdgeInsets.only(right: 6),
              child: ChoiceChip(
                label: Text(_sections[i]),
                selected: _section == i,
                onSelected: (_) {
                  setState(() => _section = i);
                  if (i == 4) _loadDebridKey();
                  if (i == 5) _refreshArchives();
                },
              ),
            ),
        ],
      ),
    );
  }

  Widget _sectionContent() {
    if (_section == 0) return _resolverSection();
    if (_section == 1) return _megaSection();
    if (_section == 2) return _teraboxSection();
    if (_section == 3) return _torrentSection();
    if (_section == 4) return _debridSection();
    return _archiveSection();
  }

  @override
  Widget build(BuildContext context) {
    // Desktop: dua kolom (port v1.1.9) — kiri antrean, kanan isi
    // seksi yang dipilih. YouTube punya ListView sendiri.
    if (Platform.isWindows || Platform.isLinux) {
      return Row(
        crossAxisAlignment: CrossAxisAlignment.start,
        children: [
          SizedBox(
            width: 380,
            child: ListView(
              padding: const EdgeInsets.all(16),
              children: [
                const Text(
                  'Antrean',
                  style: TextStyle(fontSize: 18, fontWeight: FontWeight.bold),
                ),
                const SizedBox(height: 8),
                _queueSection(),
              ],
            ),
          ),
          const VerticalDivider(width: 1),
          Expanded(
            child: Column(
              children: [
                Padding(
                  padding: const EdgeInsets.fromLTRB(16, 16, 16, 0),
                  child: _chipsRow(),
                ),
                Expanded(
                  child: _section == 6
                      ? YouTubeView(manager: widget.manager)
                      : SingleChildScrollView(
                          padding: const EdgeInsets.all(16),
                          child: _sectionContent(),
                        ),
                ),
              ],
            ),
          ),
        ],
      );
    }
    // YouTube punya ListView sendiri → butuh tinggi terbatas.
    if (_section == 6) {
      return Column(
        children: [
          Padding(
            padding: const EdgeInsets.fromLTRB(16, 16, 16, 0),
            child: _chipsRow(),
          ),
          Expanded(child: YouTubeView(manager: widget.manager)),
        ],
      );
    }
    return ListView(
      padding: const EdgeInsets.all(16),
      children: [
        _chipsRow(),
        const SizedBox(height: 16),
        if (_section == 0) ...[
          _queueSection(),
          _resolverSection(),
        ] else if (_section == 1) _megaSection()
        else if (_section == 2)
          _teraboxSection()
        else if (_section == 3)
          _torrentSection()
        else if (_section == 4)
          _debridSection()
        else
          _archiveSection(),
      ],
    );
  }
}
