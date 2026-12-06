namespace Mdm.Core;

/// <summary>
/// Manajemen file sementara unduhan (port iOS: download cache management).
/// Menghitung ukuran file `.part`/`.enc`/segmen di folder unduhan dan
/// menghapus yang sudah yatim — yaitu file sementara yang job-nya sudah
/// tidak ada di antrean (selesai/dihapus). Data resume untuk job yang masih
/// Queued/Paused/Failed SELALU dipertahankan.
/// </summary>
public static class TempCleaner
{
    private static readonly string[] TempSuffixes = { ".part", ".enc", ".tmp", ".segments" };

    public static bool IsTempFile(string name) =>
        TempSuffixes.Any(s => name.EndsWith(s, StringComparison.OrdinalIgnoreCase));

    /// <summary>Total ukuran file sementara di folder unduhan (byte).</summary>
    public static long TempSize(string folder)
    {
        if (!Directory.Exists(folder)) return 0;
        return Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly)
            .Where(f => IsTempFile(Path.GetFileName(f)))
            .Sum(f => { try { return new FileInfo(f).Length; } catch { return 0; } });
    }

    /// <summary>
    /// Daftar file sementara yatim: tidak dirujuk FilePath job aktif mana pun.
    /// </summary>
    public static List<string> FindOrphans(string folder, IEnumerable<string?> livePaths)
    {
        var live = new HashSet<string>(
            livePaths.Where(p => p != null).Select(p => Path.GetFullPath(p!)),
            StringComparer.OrdinalIgnoreCase);
        var orphans = new List<string>();
        if (!Directory.Exists(folder)) return orphans;
        foreach (var file in Directory.EnumerateFiles(folder, "*", SearchOption.TopDirectoryOnly))
        {
            if (!IsTempFile(Path.GetFileName(file))) continue;
            var full = Path.GetFullPath(file);
            // File utama job (mis. .enc milik job MEGA aktif) ikut dilindungi
            // lewat FilePath + ".enc" — panggil dengan livePaths yang sudah
            // mencakup varian itu (lihat DownloadManager.LiveTempPaths()).
            if (!live.Contains(full)) orphans.Add(file);
        }
        return orphans;
    }

    /// <summary>Hapus file yatim; kembalikan (jumlah file, byte yang dibebaskan).</summary>
    public static (int Count, long Freed) CleanOrphans(string folder, IEnumerable<string?> livePaths)
    {
        var orphans = FindOrphans(folder, livePaths);
        long freed = 0;
        var count = 0;
        foreach (var file in orphans)
        {
            try
            {
                freed += new FileInfo(file).Length;
                File.Delete(file);
                count++;
            }
            catch
            {
                // File terkunci — lewati, bukan alasan gagal total.
            }
        }
        return (count, freed);
    }
}
