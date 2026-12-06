namespace Mdm.Core;

public enum DownloadFilter { All, Active, Queued, Paused, Completed, Failed }
public enum DownloadSort { Newest, Oldest, Name, Largest }

/// <summary>
/// Filter + cari + sortir tabel Unduhan (paritas iOS v1.1.20 MacDownloadsView):
/// filter Semua/Aktif/Antre/Jeda/Selesai/Gagal, cari di nama/URL/platform,
/// sortir Terbaru/Terlama/Nama A-Z/Terbesar. Murni fungsi — dipakai WPF,
/// GTK, dan harness; Android punya padanannya di Kotlin.
/// </summary>
public static class DownloadTableQuery
{
    public static List<DownloadJob> Apply(
        IEnumerable<DownloadJob> jobs, DownloadFilter filter, string? query, DownloadSort sort,
        DownloadCategory? category = null)
    {
        var list = jobs.ToList();
        if (category != null)
            list = list.Where(j => j.Category == category.Value).ToList();
        list = filter switch
        {
            DownloadFilter.Active => list.Where(j => j.Status == DownloadStatus.Downloading).ToList(),
            DownloadFilter.Queued => list.Where(j => j.Status == DownloadStatus.Queued).ToList(),
            DownloadFilter.Paused => list.Where(j => j.Status == DownloadStatus.Paused).ToList(),
            DownloadFilter.Completed => list.Where(j => j.Status == DownloadStatus.Completed).ToList(),
            DownloadFilter.Failed => list.Where(j => j.Status == DownloadStatus.Failed).ToList(),
            _ => list,
        };
        var q = query?.Trim();
        if (!string.IsNullOrEmpty(q))
        {
            list = list.Where(j =>
                j.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                || j.Url.Contains(q, StringComparison.OrdinalIgnoreCase)
                || (j.PlatformLabel ?? "").Contains(q, StringComparison.OrdinalIgnoreCase)).ToList();
        }
        switch (sort)
        {
            case DownloadSort.Newest:
                list.Sort((a, b) => b.CreatedAt.CompareTo(a.CreatedAt));
                break;
            case DownloadSort.Oldest:
                list.Sort((a, b) => a.CreatedAt.CompareTo(b.CreatedAt));
                break;
            case DownloadSort.Name:
                list.Sort((a, b) => string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase));
                break;
            case DownloadSort.Largest:
                list.Sort((a, b) => b.Size.CompareTo(a.Size));
                break;
        }
        return list;
    }
}
