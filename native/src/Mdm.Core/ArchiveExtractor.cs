using System.IO.Compression;

namespace Mdm.Core;

/// <summary>
/// Ekstrak arsip ke subfolder senama (port iOS: ZIP extraction).
/// ZIP pakai System.IO.Compression; TAR dibaca manual (header 512 byte,
/// ukuran oktal, prefix ustar) supaya tidak butuh paket tambahan.
/// Semua path tujuan divalidasi tetap di dalam folder tujuan (anti zip-slip).
/// </summary>
public static class ArchiveExtractor
{
    public static bool IsArchive(string fileName)
    {
        var lower = fileName.ToLowerInvariant();
        return lower.EndsWith(".zip") || lower.EndsWith(".tar") || lower.EndsWith(".tar.gz")
            || lower.EndsWith(".tgz") || lower.EndsWith(".tar.bz2");
    }

    /// <summary>Ekstrak arsip ke <paramref name="destDir"/>; kembalikan daftar file hasil ekstrak.</summary>
    public static List<string> Extract(string archivePath, string destDir)
    {
        Directory.CreateDirectory(destDir);
        var lower = archivePath.ToLowerInvariant();
        if (lower.EndsWith(".zip")) return ExtractZip(archivePath, destDir);
        if (lower.EndsWith(".tar") || lower.EndsWith(".tar.gz") || lower.EndsWith(".tgz")
            || lower.EndsWith(".tar.bz2"))
            return ExtractTar(archivePath, destDir);
        throw new InvalidOperationException("Format arsip tidak dikenal: " + Path.GetFileName(archivePath));
    }

    private static List<string> ExtractZip(string archivePath, string destDir)
    {
        var outFiles = new List<string>();
        using var archive = ZipFile.OpenRead(archivePath);
        foreach (var entry in archive.Entries)
        {
            if (entry.FullName.EndsWith('/')) continue;
            var target = SafeJoin(destDir, entry.FullName);
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            entry.ExtractToFile(target, overwrite: true);
            outFiles.Add(target);
        }
        return outFiles;
    }

    private static List<string> ExtractTar(string archivePath, string destDir)
    {
        var outFiles = new List<string>();
        using var raw = File.OpenRead(archivePath);
        Stream stream = raw;
        var lower = archivePath.ToLowerInvariant();
        if (lower.EndsWith(".gz") || lower.EndsWith(".tgz"))
            stream = new GZipStream(raw, CompressionMode.Decompress);
        else if (lower.EndsWith(".bz2"))
            throw new InvalidOperationException("TAR.BZ2 belum didukung — pakai ZIP atau TAR.GZ.");

        using (stream)
        {
            var header = new byte[512];
            while (ReadFull(stream, header) == 512)
            {
                if (header[0] == 0) break; // Blok nol = akhir arsip.
                var name = ReadString(header, 0, 100);
                var prefix = ReadString(header, 345, 155);
                if (prefix.Length > 0) name = prefix + "/" + name;
                var size = ParseOctal(header, 124, 12);
                var type = (char)header[156];
                var isDir = type == '5' || name.EndsWith('/');
                if (!isDir && size >= 0 && name.Length > 0)
                {
                    var target = SafeJoin(destDir, name);
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    using var outFile = File.Create(target);
                    CopyExact(stream, outFile, size);
                    outFiles.Add(target);
                }
                else
                {
                    SkipExact(stream, size);
                }
                // Loncat ke batas blok 512 berikutnya.
                var pad = (512 - (size % 512)) % 512;
                SkipExact(stream, pad);
            }
        }
        return outFiles;
    }

    private static int ReadFull(Stream s, byte[] buf)
    {
        var read = 0;
        while (read < buf.Length)
        {
            var n = s.Read(buf, read, buf.Length - read);
            if (n == 0) break;
            read += n;
        }
        return read;
    }

    private static void CopyExact(Stream src, Stream dst, long size)
    {
        var buf = new byte[81920];
        while (size > 0)
        {
            var n = src.Read(buf, 0, (int)Math.Min(buf.Length, size));
            if (n == 0) throw new InvalidDataException("Arsip TAR terpotong.");
            dst.Write(buf, 0, n);
            size -= n;
        }
    }

    private static void SkipExact(Stream s, long size)
    {
        var buf = new byte[81920];
        while (size > 0)
        {
            var n = s.Read(buf, 0, (int)Math.Min(buf.Length, size));
            if (n == 0) throw new InvalidDataException("Arsip TAR terpotong.");
            size -= n;
        }
    }

    private static string ReadString(byte[] buf, int offset, int length)
    {
        var end = offset;
        while (end < offset + length && buf[end] != 0) end++;
        return System.Text.Encoding.UTF8.GetString(buf, offset, end - offset);
    }

    private static long ParseOctal(byte[] buf, int offset, int length)
    {
        var text = ReadString(buf, offset, length).Trim();
        if (text.Length == 0) return 0;
        return Convert.ToInt64(text, 8);
    }

    /// <summary>Gabung path dengan aman: tolak `..` / path absolut yang keluar dari destDir.</summary>
    private static string SafeJoin(string destDir, string entry)
    {
        var clean = entry.Replace('\\', '/').TrimStart('/');
        var full = Path.GetFullPath(Path.Combine(destDir, clean));
        var root = Path.GetFullPath(destDir);
        if (!full.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.Ordinal)
            && full != root)
            throw new InvalidDataException("Entri arsip keluar dari folder tujuan: " + entry);
        return full;
    }
}
