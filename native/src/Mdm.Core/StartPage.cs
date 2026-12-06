using System.Globalization;
using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Halaman awal browser (port iOS StartPageView + SearchEngine +
/// ReadingListItem + browserHistory, v0.7.0 Batch A).
///
/// Seksi halaman awal (urutan default iOS): favorites, privacy,
/// reading, recent, frequent, recommended. Favorit = bookmark;
/// recent/frequent dihitung dari riwayat browser (bukan riwayat
/// unduhan — itu HistoryStore yang terpisah).
/// </summary>
public static class SearchEngine
{
    public static readonly string[] All =
        ["Google", "DuckDuckGo", "Bing", "Yahoo", "Ecosia", "Brave"];

    public const string Default = "Google";

    public static string SearchUrl(string engine, string query)
    {
        var q = Uri.EscapeDataString(query);
        return engine switch
        {
            "DuckDuckGo" => $"https://duckduckgo.com/?q={q}",
            "Bing" => $"https://www.bing.com/search?q={q}",
            "Yahoo" => $"https://search.yahoo.com/search?p={q}",
            "Ecosia" => $"https://www.ecosia.org/search?q={q}",
            "Brave" => $"https://search.brave.com/search?q={q}",
            _ => $"https://www.google.com/search?q={q}",
        };
    }

    /// <summary>
    /// Resolusi input address bar (port iOS resolveAddressInput):
    /// teks berisi titik / localhost = URL (IP literal, localhost dan
    /// .local pakai http://, sisanya https://); selain itu = pencarian
    /// dengan mesin yang dipilih.
    /// </summary>
    public static string? ResolveAddressInput(string raw, string engine)
    {
        var text = raw.Trim();
        if (text.Length == 0) return null;
        var lower = text.ToLowerInvariant();
        var looksLikeHost = text.Contains('.') || lower.StartsWith("localhost");
        if (!looksLikeHost) return SearchUrl(engine, text);
        if (text.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || text.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            return text;
        var hostPart = lower.Split('/')[0];
        var host = hostPart.Split(':')[0];
        var octets = host.Split('.');
        var isIpLiteral = octets.Length == 4 && octets.All(o => int.TryParse(o, out _));
        var isLocal = isIpLiteral || host == "localhost" || host.EndsWith(".local");
        return (isLocal ? "http://" : "https://") + text;
    }
}

/// <summary>Satu bookmark / favorit halaman awal (port iOS BrowserBookmark).</summary>
public sealed record Bookmark(string Id, string Title, string Url);

/// <summary>Konfigurasi satu seksi halaman awal (port iOS StartPageSectionConfig).</summary>
public sealed record StartPageSectionConfig(string Id, bool Visible = true)
{
    public static List<StartPageSectionConfig> Defaults() =>
        StartPageSections.Order.Select(id => new StartPageSectionConfig(id)).ToList();
}

/// <summary>Urutan default seksi halaman awal (port iOS).</summary>
public static class StartPageSections
{
    public static readonly string[] Order =
        ["favorites", "privacy", "reading", "recent", "frequent", "recommended"];

    public static readonly Dictionary<string, string> Titles = new()
    {
        ["favorites"] = "Situs Favorit",
        ["privacy"] = "Laporan Privasi",
        ["reading"] = "Daftar Bacaan",
        ["recent"] = "Terakhir Dikunjungi",
        ["frequent"] = "Sering Dikunjungi",
        ["recommended"] = "Rekomendasi",
    };
}

/// <summary>Satu item daftar bacaan (port iOS ReadingListItem).</summary>
public sealed record ReadingListItem(string Id, string Title, string Url, DateTime Date, bool Read);

/// <summary>
/// Daftar bacaan (port iOS DownloadStore.readingList): JSON di AppData
/// (mdm-reading-list.json — nama file sama seperti iOS, ikut backup
/// tar.gz). Tambah menolak duplikat URL.
/// </summary>
public static class ReadingListStore
{
    private static readonly JsonSerializerOptions JsonOptions = new();

    public static List<ReadingListItem> Load()
    {
        try
        {
            var file = DownloadPaths.ReadingListFile;
            if (!File.Exists(file)) return [];
            return JsonSerializer.Deserialize<List<ReadingListItem>>(
                File.ReadAllText(file), JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void Save(List<ReadingListItem> items)
    {
        try
        {
            File.WriteAllText(DownloadPaths.ReadingListFile,
                JsonSerializer.Serialize(items, JsonOptions));
        }
        catch
        {
            // Gagal simpan daftar bacaan bukan alasan app crash.
        }
    }

    /// <summary>Tambah item; false bila URL sudah ada.</summary>
    public static bool Add(string title, string url)
    {
        var items = Load();
        if (items.Any(i => i.Url == url)) return false;
        items.Add(new ReadingListItem(Guid.NewGuid().ToString(), title, url,
            DateTime.UtcNow, false));
        Save(items);
        return true;
    }

    public static void Remove(string id)
    {
        var items = Load();
        items.RemoveAll(i => i.Id == id);
        Save(items);
    }

    public static void MarkRead(string id, bool read)
    {
        var items = Load();
        var idx = items.FindIndex(i => i.Id == id);
        if (idx < 0) return;
        items[idx] = items[idx] with { Read = read };
        Save(items);
    }

    /// <summary>Hapus semua item yang sudah dibaca; kembalikan jumlah yang dihapus.</summary>
    public static int ClearRead()
    {
        var items = Load();
        var n = items.RemoveAll(i => i.Read);
        if (n > 0) Save(items);
        return n;
    }
}

/// <summary>Satu entri riwayat browser (port iOS BrowserHistoryEntry).</summary>
public sealed record BrowserHistoryEntry(string Id, string Title, string Url, DateTime Date);

/// <summary>
/// Riwayat browser (port iOS DownloadStore.browserHistory): JSON di
/// AppData (mdm-browser-history.json — nama file sama seperti iOS,
/// ikut backup tar.gz). Maks 500 entri; kunjungan beruntun ke URL yang
/// sama tidak diduplikasi.
/// </summary>
public static class BrowserHistoryStore
{
    public const int MaxEntries = 500;

    private static readonly JsonSerializerOptions JsonOptions = new();

    public static List<BrowserHistoryEntry> Load()
    {
        try
        {
            var file = DownloadPaths.BrowserHistoryFile;
            if (!File.Exists(file)) return [];
            return JsonSerializer.Deserialize<List<BrowserHistoryEntry>>(
                File.ReadAllText(file), JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void Save(List<BrowserHistoryEntry> items)
    {
        try
        {
            var trimmed = items.TakeLast(MaxEntries).ToList();
            File.WriteAllText(DownloadPaths.BrowserHistoryFile,
                JsonSerializer.Serialize(trimmed, JsonOptions));
        }
        catch
        {
            // Gagal simpan riwayat bukan alasan app crash.
        }
    }

    public static void Add(string title, string url)
    {
        var items = Load();
        if (items.Count > 0 && items[^1].Url == url) return;
        items.Add(new BrowserHistoryEntry(Guid.NewGuid().ToString(), title, url,
            DateTime.UtcNow));
        Save(items);
    }

    public static void Remove(string id)
    {
        var items = Load();
        items.RemoveAll(i => i.Id == id);
        Save(items);
    }

    public static void Clear()
    {
        try
        {
            var file = DownloadPaths.BrowserHistoryFile;
            if (File.Exists(file)) File.Delete(file);
        }
        catch
        {
            // Gagal hapus riwayat bukan alasan app crash.
        }
    }
}

/// <summary>
/// Data turunan halaman awal dari riwayat browser (port iOS
/// StartPageView.recentItems / frequentItems / recommendedSites +
/// distinctHostsLast7Days). Riwayat di sini terurut menaik (terlama
/// dulu) seperti iOS.
/// </summary>
public static class StartPageData
{
    /// <summary>Host bersih untuk favicon + pengelompokan (huruf kecil, tanpa www.).</summary>
    public static string? HostOf(string url)
    {
        try
        {
            if (!Uri.TryCreate(url, UriKind.Absolute, out var uri)) return null;
            var host = uri.Host.ToLowerInvariant();
            if (host.StartsWith("www.")) host = host[4..];
            return host.Length == 0 ? null : host;
        }
        catch
        {
            return null;
        }
    }

    /// <summary>URL favicon (port iOS FaviconView — layanan Google s2).</summary>
    public static string FaviconUrl(string host) =>
        $"https://www.google.com/s2/favicons?domain={Uri.EscapeDataString(host)}&sz=64";

    /// <summary>Entri terbaru per host (maks 4), terbaru dulu.</summary>
    public static List<BrowserHistoryEntry> RecentItems(
        List<BrowserHistoryEntry> history, int count = 4)
    {
        var latestByHost = new Dictionary<string, BrowserHistoryEntry>();
        foreach (var entry in history)
        {
            var host = HostOf(entry.Url);
            if (host == null) continue;
            if (!latestByHost.TryGetValue(host, out var cur) || entry.Date > cur.Date)
                latestByHost[host] = entry;
        }
        return latestByHost.Values.OrderByDescending(e => e.Date).Take(count).ToList();
    }

    /// <summary>Host paling sering dikunjungi (maks 4): jumlah kunjungan desc, lalu terbaru.</summary>
    public static List<(BrowserHistoryEntry Entry, int Count)> FrequentItems(
        List<BrowserHistoryEntry> history, int count = 4)
    {
        var latestByHost = new Dictionary<string, BrowserHistoryEntry>();
        var counts = new Dictionary<string, int>();
        foreach (var entry in history)
        {
            var host = HostOf(entry.Url);
            if (host == null) continue;
            counts[host] = counts.TryGetValue(host, out var c) ? c + 1 : 1;
            if (!latestByHost.TryGetValue(host, out var cur) || entry.Date > cur.Date)
                latestByHost[host] = entry;
        }
        return latestByHost
            .Select(kv => (kv.Value, counts[kv.Key]))
            .OrderByDescending(x => x.Item2)
            .ThenByDescending(x => x.Value.Date)
            .Take(count)
            .ToList();
    }

    /// <summary>Jumlah host berbeda yang dikunjungi 7 hari terakhir (kartu privasi).</summary>
    public static int DistinctHostsLast7Days(List<BrowserHistoryEntry> history)
    {
        var cutoff = DateTime.UtcNow.AddDays(-7);
        return history.Where(e => e.Date >= cutoff)
            .Select(e => HostOf(e.Url))
            .Where(h => h != null)
            .Distinct()
            .Count();
    }

    /// <summary>Footnote tanggal relatif (ala iOS relativeDayString).</summary>
    public static string RelativeDayString(DateTime date)
    {
        var days = (DateTime.UtcNow.Date - date.ToUniversalTime().Date).Days;
        return days switch
        {
            0 => "Hari ini",
            1 => "Kemarin",
            <= 7 => $"{days} hari lalu",
            _ => date.ToLocalTime().ToString("d MMM yyyy", new CultureInfo("id-ID")),
        };
    }

    /// <summary>
    /// Daftar kurasi bawaan (port iOS StartPageView.recommendedSites):
    /// saran statis, bukan data — tidak ada rekomendasi berbasis perilaku.
    /// </summary>
    public static readonly (string Title, string Host, string Url)[] RecommendedSites =
    [
        ("Wikipedia", "id.wikipedia.org", "https://id.wikipedia.org"),
        ("YouTube", "www.youtube.com", "https://www.youtube.com"),
        ("GitHub", "github.com", "https://github.com"),
        ("Stack Overflow", "stackoverflow.com", "https://stackoverflow.com"),
        ("MDN Web Docs", "developer.mozilla.org", "https://developer.mozilla.org"),
        ("Kompas", "www.kompas.com", "https://www.kompas.com"),
        ("detikcom", "www.detik.com", "https://www.detik.com"),
        ("Tokopedia", "www.tokopedia.com", "https://www.tokopedia.com"),
    ];
}
