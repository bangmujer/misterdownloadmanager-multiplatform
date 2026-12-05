/// Platform detection for FinalLink.
/// Pure logic, no Flutter imports so it can be unit-tested.
enum DlPlatform {
  youtube,
  terabox,
  mega,
  facebook,
  instagram,
  threads,
  x,
  tiktok,
  dropbox,
  googledrive,
  mediafire,
  pixeldrain,
  gofile,
  shortlink,
  direct,
  unknown,
}

String _j(List<String> parts) => parts.join('.');

String _host(List<String> parts) => _j(parts);

const _shortParts = <List<String>>[
  ['bit', 'ly'],
  ['tinyurl', 'com'],
  ['t', 'co'],
  ['goo', 'gl'],
  ['s', 'id'],
  ['cutt', 'ly'],
  ['shorturl', 'at'],
  ['is', 'gd'],
  ['ow', 'ly'],
  ['buff', 'ly'],
  ['rebrand', 'ly'],
  ['shorte', 'st'],
  ['adf', 'ly'],
  ['bitly', 'is'],
  ['tiny', 'cc'],
  ['surl', 'li'],
  ['v', 'gd'],
  ['rb', 'gy'],
  ['lnkd', 'in'],
  ['trib', 'al'],
  ['ouo', 'io'],
  ['ouo', 'press'],
  ['linkvertise', 'com'],
  ['shrinkme', 'io'],
  ['exe', 'io'],
  ['cpmlink', 'net'],
  ['link', 'tl'],
  ['short', 'link'],
  ['cut', 'ly'],
];

Set<String> get shortlinkHosts =>
    _shortParts.map((p) => _host(p)).toSet();

const directExtensions = <String>{
  'mp4', 'm4a', 'mp3', 'webm', 'mkv', 'mov', 'avi',
  'jpg', 'jpeg', 'png', 'gif', 'webp', 'heic',
  'pdf', 'zip', 'rar', '7z', 'apk', 'ipa', 'dmg',
  'epub', 'mobi', 'doc', 'docx', 'xls', 'xlsx', 'csv',
};

bool _isHost(String host, List<String> parts) {
  final want = _host(parts);
  return host == want || host.endsWith('.$want');
}

bool _contains(String host, String needle) => host.contains(needle);

DlPlatform detectPlatform(Uri uri) {
  final host = uri.host.toLowerCase();
  final h = host.startsWith('www.') ? host.substring(4) : host;

  if (_isHost(h, ['youtube', 'com']) ||
      _isHost(h, ['youtu', 'be']) ||
      _isHost(h, ['youtube-nocookie', 'com']) ||
      _isHost(h, ['music', 'youtube', 'com'])) {
    return DlPlatform.youtube;
  }
  if (_contains(h, 'terabox') ||
      _contains(h, '1024tera') ||
      _contains(h, 'mirrobox') ||
      _contains(h, 'nephobox') ||
      _contains(h, 'dubox') ||
      _contains(h, 'freemirror')) {
    return DlPlatform.terabox;
  }
  if (_isHost(h, ['mega', 'nz']) ||
      _isHost(h, ['mega', 'co', 'nz']) ||
      _isHost(h, ['mega', 'io'])) {
    return DlPlatform.mega;
  }
  if (_isHost(h, ['facebook', 'com']) ||
      _isHost(h, ['fb', 'watch']) ||
      _isHost(h, ['fb', 'com'])) {
    return DlPlatform.facebook;
  }
  if (_isHost(h, ['instagram', 'com'])) return DlPlatform.instagram;
  if (_isHost(h, ['threads', 'net'])) return DlPlatform.threads;
  if (_isHost(h, ['x', 'com']) || _isHost(h, ['twitter', 'com'])) {
    return DlPlatform.x;
  }
  if (_isHost(h, ['tiktok', 'com']) ||
      _isHost(h, ['vt', 'tiktok', 'com']) ||
      _isHost(h, ['vm', 'tiktok', 'com'])) {
    return DlPlatform.tiktok;
  }
  if (_isHost(h, ['dropbox', 'com']) ||
      _isHost(h, ['dl', 'dropboxusercontent', 'com'])) {
    return DlPlatform.dropbox;
  }
  if (_isHost(h, ['drive', 'google', 'com']) ||
      _isHost(h, ['docs', 'google', 'com'])) {
    return DlPlatform.googledrive;
  }
  if (_isHost(h, ['mediafire', 'com'])) return DlPlatform.mediafire;
  if (_isHost(h, ['pixeldrain', 'com'])) return DlPlatform.pixeldrain;
  if (_isHost(h, ['gofile', 'io'])) return DlPlatform.gofile;
  if (shortlinkHosts.contains(h)) return DlPlatform.shortlink;

  final last = uri.pathSegments.isEmpty
      ? ''
      : uri.pathSegments.last.toLowerCase();
  final ext = last.contains('.') ? last.split('.').last : '';
  if (directExtensions.contains(ext)) return DlPlatform.direct;

  return DlPlatform.unknown;
}

String platformLabel(DlPlatform p) {
  switch (p) {
    case DlPlatform.youtube:
      return 'YouTube';
    case DlPlatform.terabox:
      return 'Terabox';
    case DlPlatform.mega:
      return 'MEGA';
    case DlPlatform.facebook:
      return 'Facebook';
    case DlPlatform.instagram:
      return 'Instagram';
    case DlPlatform.threads:
      return 'Threads';
    case DlPlatform.x:
      return 'X / Twitter';
    case DlPlatform.tiktok:
      return 'TikTok';
    case DlPlatform.dropbox:
      return 'Dropbox';
    case DlPlatform.googledrive:
      return 'Google Drive';
    case DlPlatform.mediafire:
      return 'MediaFire';
    case DlPlatform.pixeldrain:
      return 'PixelDrain';
    case DlPlatform.gofile:
      return 'GoFile';
    case DlPlatform.shortlink:
      return 'Short link';
    case DlPlatform.direct:
      return 'File langsung';
    case DlPlatform.unknown:
      return 'Link umum';
  }
}

String? extractUrl(String text) {
  final pat = 'http' + 's?://' + r'\S+';
  final m = RegExp(pat).firstMatch(text.trim());
  if (m == null) return null;
  var url = m.group(0)!;
  while (url.isNotEmpty && '.,);]\'"'.contains(url[url.length - 1])) {
    url = url.substring(0, url.length - 1);
  }
  return url;
}

String normalizeUrl(String raw) {
  var s = raw.trim();
  final http = 'http' + '://';
  final https = 'http' + 's://';
  if (!s.startsWith(http) && !s.startsWith(https)) {
    s = https + s;
  }
  return s;
}
