import 'dart:io';

import 'package:dio/dio.dart';

import '../platforms/cloud/cloud_clients.dart';
import '../platforms/social/cobalt_client.dart';
import '../platforms/mega/mega_client.dart';
import 'platform_detect.dart';
import '../platforms/terabox/terabox_client.dart';
import '../platforms/youtube/youtube_client.dart';

class Candidate {
  Candidate({
    required this.title,
    required this.quality,
    required this.ext,
    required this.url,
    this.size = 0,
    this.megaLink,
    this.isMegaEncrypted = false,
  });
  final String title;
  final String quality;
  final String ext;
  final String url;
  final int size;
  final MegaLink? megaLink;
  final bool isMegaEncrypted;
}

class ResolveResult {
  ResolveResult({
    required this.originalUrl,
    required this.finalUrl,
    required this.chain,
    required this.platform,
    required this.candidates,
    this.note,
    this.needsTeraboxLogin = false,
  });
  final String originalUrl;
  final String finalUrl;
  final List<String> chain;
  final DlPlatform platform;
  final List<Candidate> candidates;
  final String? note;
  final bool needsTeraboxLogin;
}

/// Follow redirects by hand (max 12 hops) and return the final address.
Future<(String, List<String>)> resolveShortLink(String url) async {
  final chain = <String>[url];
  var current = url;
  final client = HttpClient();
  client.userAgent =
      'Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) '
      'AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 '
      'Mobile/15E148 Safari/604.1';
  try {
    for (var i = 0; i < 12; i++) {
      final uri = Uri.parse(current);
      final req = await client.getUrl(uri);
      req.followRedirects = false;
      final resp = await req.close();
      final loc = resp.headers.value('location');
      // Drain so the connection can close cleanly.
      await resp.drain<List<int>>([]);
      if (loc == null || loc.isEmpty) break;
      final next = uri.resolve(loc).toString();
      if (next == current) break;
      current = next;
      chain.add(current);
      final code = resp.statusCode;
      if (code < 300 || code >= 400) break;
    }
  } finally {
    client.close(force: true);
  }
  return (current, chain);
}

Future<ResolveResult> resolveLink(
  String raw, {
  String? teraboxNdus,
  String cobaltInstance = 'api.cobalt.tools',
}) async {
  final original = normalizeUrl(raw);
  final detected = detectPlatform(Uri.parse(original));
  var finalUrl = original;
  var chain = <String>[original];
  // Short links and share links always resolve first: the final address
  // is what the platform step needs.
  if (detected == DlPlatform.shortlink ||
      detected == DlPlatform.tiktok ||
      detected == DlPlatform.unknown ||
      detected == DlPlatform.dropbox ||
      detected == DlPlatform.googledrive ||
      detected == DlPlatform.mediafire ||
      detected == DlPlatform.pixeldrain ||
      detected == DlPlatform.gofile) {
    try {
      final r = await resolveShortLink(original);
      finalUrl = r.$1;
      chain = r.$2;
    } catch (_) {
      // Keep the original link; the platform step may still work.
    }
  }
  final platform = detectPlatform(Uri.parse(finalUrl));
  final uri = Uri.parse(finalUrl);

  switch (platform) {
    case DlPlatform.youtube:
      final list = await YoutubeClient().candidates(finalUrl);
      return ResolveResult(
        originalUrl: original,
        finalUrl: finalUrl,
        chain: chain,
        platform: platform,
        candidates: list
            .map(
              (c) => Candidate(
                title: c.title,
                quality: c.quality,
                ext: c.ext,
                url: c.url,
                size: c.size,
              ),
            )
            .toList(),
      );
    case DlPlatform.mega:
      final link = parseMegaLink(uri);
      if (link == null) {
        throw Exception('Link MEGA tidak dikenali (id / kunci hilang).');
      }
      final info = await megaFileInfo(link);
      return ResolveResult(
        originalUrl: original,
        finalUrl: finalUrl,
        chain: chain,
        platform: platform,
        candidates: [
          Candidate(
            title: info.name,
            quality: 'File MEGA (terenkripsi, didekripsi otomatis)',
            ext: info.name.contains('.')
                ? info.name.split('.').last
                : 'bin',
            url: info.downloadUrl,
            size: info.size,
            megaLink: link,
            isMegaEncrypted: true,
          ),
        ],
      );
    case DlPlatform.terabox:
      if (teraboxNdus == null || teraboxNdus.isEmpty) {
        return ResolveResult(
          originalUrl: original,
          finalUrl: finalUrl,
          chain: chain,
          platform: platform,
          candidates: const [],
          needsTeraboxLogin: true,
          note:
              'Terabox butuh login: isi cookie ndus di Pengaturan dulu. '
              'Tanpa login, Terabox menolak daftar file.',
        );
      }
      final tb = TeraboxClient(teraboxNdus);
      final files = await tb.listFiles(uri);
      final cands = <Candidate>[];
      for (final f in files.where((f) => !f.isDir)) {
        final dl = await tb.directLink(uri, f);
        cands.add(
          Candidate(
            title: f.name,
            quality: 'Terabox',
            ext: f.name.contains('.') ? f.name.split('.').last : 'bin',
            url: dl,
            size: f.size,
          ),
        );
      }
      if (cands.isEmpty) {
        throw Exception('Share Terabox ini tidak berisi file.');
      }
      return ResolveResult(
        originalUrl: original,
        finalUrl: finalUrl,
        chain: chain,
        platform: platform,
        candidates: cands,
      );
    case DlPlatform.facebook:
    case DlPlatform.instagram:
    case DlPlatform.threads:
    case DlPlatform.x:
    case DlPlatform.tiktok:
      final results = await CobaltClient(
        cobaltInstance,
      ).resolve(finalUrl);
      return ResolveResult(
        originalUrl: original,
        finalUrl: finalUrl,
        chain: chain,
        platform: platform,
        candidates: results
            .map(
              (r) => Candidate(
                title: r.filename,
                quality: platformLabel(platform),
                ext: r.filename.contains('.')
                    ? r.filename.split('.').last
                    : 'mp4',
                url: r.url,
              ),
            )
            .toList(),
      );
    case DlPlatform.dropbox:
      final direct = dropboxDirect(uri);
      final name = uri.pathSegments.isEmpty
          ? 'file'
          : uri.pathSegments.last;
      return ResolveResult(
        originalUrl: original,
        finalUrl: direct,
        chain: chain,
        platform: platform,
        candidates: [
          Candidate(
            title: name,
            quality: 'Dropbox',
            ext: name.contains('.') ? name.split('.').last : 'bin',
            url: direct,
          ),
        ],
      );
    case DlPlatform.googledrive:
      final direct = await googleDriveDirect(uri);
      return ResolveResult(
        originalUrl: original,
        finalUrl: direct,
        chain: chain,
        platform: platform,
        candidates: [
          Candidate(
            title: 'Google Drive file',
            quality: 'Google Drive',
            ext: 'bin',
            url: direct,
          ),
        ],
        note:
            'Nama file Drive baru ketahuan saat unduhan mulai; '
            'file besar kadang minta konfirmasi dulu.',
      );
    case DlPlatform.mediafire:
      final direct = await mediafireDirect(uri);
      final name = uri.pathSegments.isEmpty
          ? 'file'
          : uri.pathSegments.last;
      return ResolveResult(
        originalUrl: original,
        finalUrl: direct,
        chain: chain,
        platform: platform,
        candidates: [
          Candidate(
            title: name,
            quality: 'MediaFire',
            ext: name.contains('.') ? name.split('.').last : 'bin',
            url: direct,
          ),
        ],
      );
    case DlPlatform.pixeldrain:
      final info = await pixeldrainInfo(uri);
      return ResolveResult(
        originalUrl: original,
        finalUrl: finalUrl,
        chain: chain,
        platform: platform,
        candidates: [
          Candidate(
            title: info.name,
            quality: 'PixelDrain',
            ext: info.name.contains('.')
                ? info.name.split('.').last
                : 'bin',
            url: info.directUrl,
            size: info.size,
          ),
        ],
      );
    case DlPlatform.gofile:
      final files = await gofileFiles(uri);
      return ResolveResult(
        originalUrl: original,
        finalUrl: finalUrl,
        chain: chain,
        platform: platform,
        candidates: files
            .map(
              (f) => Candidate(
                title: f.name,
                quality: 'GoFile',
                ext: f.name.contains('.') ? f.name.split('.').last : 'bin',
                url: f.link,
                size: f.size,
              ),
            )
            .toList(),
      );
    case DlPlatform.direct:
      final name = uri.pathSegments.isEmpty
          ? 'file'
          : uri.pathSegments.last;
      return ResolveResult(
        originalUrl: original,
        finalUrl: finalUrl,
        chain: chain,
        platform: platform,
        candidates: [
          Candidate(
            title: name,
            quality: 'File langsung',
            ext: name.contains('.') ? name.split('.').last : 'bin',
            url: finalUrl,
          ),
        ],
      );
    case DlPlatform.shortlink:
    case DlPlatform.unknown:
      // After resolving, if the final address is a media/file page,
      // offer it as a direct download; otherwise hand back the link.
      try {
        final dio = Dio();
        final head = await dio.head(
          finalUrl,
          options: Options(
            followRedirects: true,
            validateStatus: (_) => true,
          ),
        );
        final type =
            head.headers.value('content-type')?.toLowerCase() ?? '';
        final len =
            int.tryParse(head.headers.value('content-length') ?? '') ?? 0;
        if (!type.contains('text/html') && type.isNotEmpty) {
          final name = uri.pathSegments.isEmpty
              ? 'file'
              : uri.pathSegments.last;
          return ResolveResult(
            originalUrl: original,
            finalUrl: finalUrl,
            chain: chain,
            platform: DlPlatform.direct,
            candidates: [
              Candidate(
                title: name,
                quality: type,
                ext: name.contains('.') ? name.split('.').last : 'bin',
                url: finalUrl,
                size: len,
              ),
            ],
          );
        }
      } catch (_) {}
      return ResolveResult(
        originalUrl: original,
        finalUrl: finalUrl,
        chain: chain,
        platform: platform,
        candidates: const [],
        note: chain.length > 1
            ? 'Link final sudah ketemu di bawah — salin / buka dari sana.'
            : 'Tidak ada media langsung di link ini. Salin link finalnya.',
      );
  }
}
