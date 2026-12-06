namespace Mdm.Core;

/// <summary>Kategori unduhan (port iOS: Video, Music, Documents, Compressed, Programs, Images, Torrents, Other).</summary>
public enum DownloadCategory { Video, Music, Documents, Compressed, Programs, Images, Torrents, Other }

/// <summary>
/// Klasifikasi kategori dari ekstensi / MIME (port iOS). Dipakai filter
/// tabel Unduhan (v0.6.0) — kategori dihitung dari nama file, bukan disimpan.
/// </summary>
public static class DownloadCategoryHelper
{
    public static DownloadCategory Classify(string fileName, string? mime = null)
    {
        var ext = Path.GetExtension(fileName).TrimStart('.').ToLowerInvariant();
        if (!string.IsNullOrEmpty(mime))
        {
            var m = mime.ToLowerInvariant();
            if (m.StartsWith("video/")) return DownloadCategory.Video;
            if (m.StartsWith("audio/")) return DownloadCategory.Music;
            if (m.StartsWith("image/")) return DownloadCategory.Images;
            if (m is "application/zip" or "application/x-tar" or "application/gzip"
                or "application/x-7z-compressed" or "application/x-rar-compressed")
                return DownloadCategory.Compressed;
            if (m is "application/x-bittorrent") return DownloadCategory.Torrents;
            if (m is "application/pdf" or "application/msword"
                or "application/vnd.openxmlformats-officedocument.wordprocessingml.document"
                or "text/plain" or "text/csv")
                return DownloadCategory.Documents;
            if (m is "application/x-msdownload" or "application/x-executable"
                or "application/vnd.debian.binary-package" or "application/x-apple-diskimage")
                return DownloadCategory.Programs;
        }
        return ext switch
        {
            "mp4" or "mkv" or "webm" or "mov" or "m4v" or "avi" or "flv" or "wmv" or "3gp"
                => DownloadCategory.Video,
            "mp3" or "m4a" or "aac" or "flac" or "wav" or "ogg" or "opus"
                => DownloadCategory.Music,
            "jpg" or "jpeg" or "png" or "gif" or "webp" or "bmp" or "svg" or "heic"
                => DownloadCategory.Images,
            "zip" or "tar" or "gz" or "tgz" or "7z" or "rar" or "bz2" or "xz"
                => DownloadCategory.Compressed,
            "torrent" => DownloadCategory.Torrents,
            "pdf" or "doc" or "docx" or "xls" or "xlsx" or "ppt" or "pptx" or "txt"
            or "csv" or "epub" or "md" => DownloadCategory.Documents,
            "exe" or "msi" or "apk" or "deb" or "dmg" or "pkg" or "appimage" or "bin" or "run"
                => DownloadCategory.Programs,
            _ => DownloadCategory.Other,
        };
    }

    public static string Label(DownloadCategory c) => c switch
    {
        DownloadCategory.Video => "Video",
        DownloadCategory.Music => "Musik",
        DownloadCategory.Documents => "Dokumen",
        DownloadCategory.Compressed => "Arsip",
        DownloadCategory.Programs => "Program",
        DownloadCategory.Images => "Gambar",
        DownloadCategory.Torrents => "Torrent",
        _ => "Lainnya",
    };
}
