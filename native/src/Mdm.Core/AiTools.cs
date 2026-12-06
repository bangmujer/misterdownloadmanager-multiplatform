using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mdm.Core;

/// <summary>Satu unduhan untuk alat agen (DTO agar logika alat bisa dites tanpa UI).</summary>
public sealed record AiDownloadInfo(
    string Id, string Title, string Status, double Progress, long Received, long Total, string Url);

/// <summary>Satu tab browser untuk alat agen.</summary>
public sealed record AiTabInfo(string Id, string Title, string Url, bool IsActive, bool IsIncognito);

/// <summary>Satu bookmark untuk alat agen.</summary>
public sealed record AiBookmarkInfo(string Title, string Url);

/// <summary>Satu entri riwayat browser untuk alat agen.</summary>
public sealed record AiHistoryInfo(string Title, string Url);

/// <summary>
/// API Tester untuk alat agen (Batch C): hanya request yang sudah tersimpan
/// yang bisa dibaca/dikirim — AI tidak bisa membuat URL baru.
/// Implementasi nyata di Batch C (ApiTesterStore); alat agen memakai
/// antarmuka ini supaya Batch B sudah bisa dites dengan fake.
/// </summary>
public interface IApiTester
{
    string ListRequests();
    string ReadRequest(string query);
    Task<string> SendRequestAsync(string query);
}

/// <summary>
/// Konteks yang dibutuhkan 26 alat agen (port iOS AgentToolRunner).
/// Diimplementasikan per platform oleh UI (punya akses ke tab, WebView,
/// DownloadManager, dan file app). Semua yang bisa murni (format,
/// sandbox path, batas potong) tinggal di factory agar bisa dites.
/// </summary>
public interface IAiToolContext
{
    string DocumentsDir { get; }
    string Version { get; }
    IReadOnlyList<AiDownloadInfo> Downloads { get; }
    IReadOnlyList<AiTabInfo> Tabs { get; }
    IReadOnlyList<AiBookmarkInfo> Bookmarks { get; }
    IReadOnlyList<AiHistoryInfo> BrowserHistory { get; }
    IApiTester? ApiTester { get; }

    string ManageDownload(AiDownloadInfo job, string action);
    string AddDownload(string url, string? fileName);
    string OpenUrl(string url);
    string CloseTab(string tabId);
    string SwitchTab(string tabId);
    string AppInfo();

    /// <summary>Evaluasi JS di tab aktif; kembalikan hasil sebagai string ("" bila gagal).</summary>
    Task<string> EvalPageAsync(string script);

    /// <summary>
    /// Cookie tab aktif: HANYA nama, domain, path, dan masa berlaku —
    /// nilai cookie TIDAK PERNAH dikembalikan (aturan iOS: token sesi
    /// tidak boleh sampai ke model). Implementasi per platform memakai
    /// cookie manager-nya masing-masing.
    /// </summary>
    Task<string> GetCookiesAsync();

    /// <summary>Log console tab aktif (diisi bridge DevTools Batch C; kosong bila belum ada).</summary>
    string ConsoleLogs();

    /// <summary>Request jaringan terekam tab aktif (dari ForensicStore).</summary>
    string NetworkRequests(int limit);
}

/// <summary>
/// Log console halaman (port iOS BrowserSession.consoleLogs): ring buffer
/// 50 entri terakhir per scope (id tab / host). Diisi bridge DevTools
/// (Batch C); alat agen get_console_logs membacanya dari sini.
/// </summary>
public static class DevToolsLog
{
    public sealed record Entry(DateTime Time, string Level, string Text);

    private static readonly object _lock = new();
    private static readonly Dictionary<string, List<Entry>> _byScope = new();

    public static void Record(string scope, string level, string text)
    {
        lock (_lock)
        {
            if (!_byScope.TryGetValue(scope, out var list))
            {
                list = new List<Entry>();
                _byScope[scope] = list;
            }
            list.Add(new Entry(DateTime.Now, level, text));
            while (list.Count > 50) list.RemoveAt(0);
        }
    }

    public static IReadOnlyList<Entry> Recent(string scope)
    {
        lock (_lock)
            return _byScope.TryGetValue(scope, out var list) ? list.ToList() : Array.Empty<Entry>();
    }

    public static void Clear(string scope)
    {
        lock (_lock) _byScope.Remove(scope);
    }
}

/// <summary>
/// File di dalam sandbox app untuk alat agen (port iOS resolvedPath):
/// path relatif terhadap DocumentsDir; segmen pertama "Downloads"
/// dialihkan ke folder unduhan. Path yang keluar dari sandbox ditolak.
/// </summary>
public static class AiToolFiles
{
    public static string? Resolve(string documentsDir, string path)
    {
        var baseDir = Path.GetFullPath(documentsDir);
        string target;
        var parts = path.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length > 0 && parts[0].Equals("Downloads", StringComparison.OrdinalIgnoreCase))
        {
            var rest = parts.Skip(1).ToArray();
            target = rest.Length == 0
                ? DownloadPaths.DownloadFolder
                : Path.GetFullPath(Path.Combine(new[] { DownloadPaths.DownloadFolder }.Concat(rest).ToArray()));
            var dlBase = Path.GetFullPath(DownloadPaths.DownloadFolder);
            if (target != dlBase && !target.StartsWith(dlBase + Path.DirectorySeparatorChar)) return null;
        }
        else
        {
            target = parts.Length == 0
                ? baseDir
                : Path.GetFullPath(Path.Combine(new[] { baseDir }.Concat(parts).ToArray()));
            if (target != baseDir && !target.StartsWith(baseDir + Path.DirectorySeparatorChar)) return null;
        }
        return target;
    }

    public static string ListFiles(string documentsDir, string path)
    {
        var dir = Resolve(documentsDir, path);
        if (dir == null) return "Path tidak valid atau keluar dari folder aplikasi.";
        if (!Directory.Exists(dir)) return $"Folder tidak ditemukan: {(string.IsNullOrEmpty(path) ? "(utama)" : path)}.";
        string[] entries;
        try { entries = Directory.GetFileSystemEntries(dir); }
        catch { return $"Folder tidak bisa dibaca: {path}."; }
        if (entries.Length == 0) return "Folder kosong.";
        var lines = entries
            .Select(e => new FileInfo(e))
            .OrderBy(f => f.Name, StringComparer.OrdinalIgnoreCase)
            .Take(100)
            .Select(f => Directory.Exists(f.FullName)
                ? f.Name + "/"
                : $"{f.Name} ({FormatBytes(f.Length)})");
        return string.Join("\n", lines);
    }

    public static string ReadFile(string documentsDir, string path)
    {
        if (string.IsNullOrWhiteSpace(path)) return "Path tidak valid.";
        var file = Resolve(documentsDir, path);
        if (file == null) return "Path tidak valid atau keluar dari folder aplikasi.";
        if (!File.Exists(file)) return $"File tidak ditemukan: {path}.";
        byte[] data;
        try { data = File.ReadAllBytes(file); }
        catch { return $"File tidak bisa dibaca: {path}."; }
        if (data.Length > 64 * 1024) return $"File terlalu besar ({FormatBytes(data.Length)}, maks 64 KB).";
        var text = Encoding.UTF8.GetString(data);
        if (text.Contains('\0')) return $"File bukan teks yang bisa dibaca: {path}.";
        return text.Length == 0 ? "(File kosong.)" : text;
    }

    public static string WriteFile(string documentsDir, string path, string content)
    {
        if (string.IsNullOrWhiteSpace(path)) return "Path tidak valid.";
        var file = Resolve(documentsDir, path);
        if (file == null) return "Path tidak valid atau keluar dari folder aplikasi.";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, content, new UTF8Encoding(false));
            return $"Ditulis {path} ({Encoding.UTF8.GetByteCount(content)} byte).";
        }
        catch (Exception ex)
        {
            return $"Gagal menulis {path}: {ex.Message}";
        }
    }

    public static string FormatBytes(long n)
    {
        if (n < 1024) return $"{n} B";
        if (n < 1024 * 1024) return $"{n / 1024.0:0} KB";
        return $"{n / 1024.0 / 1024.0:0.0} MB";
    }
}

/// <summary>
/// 26 alat agen AI (port iOS AgentTool.all): 5 yang sudah ada diganti
/// namanya ke nama iOS (page_info → get_page_info, pause/resume →
/// manage_download, enqueue_link → add_download) + 21 baru. Semua aksi
/// hanya baca + antre/jeda/lanjut unduhan — tidak ada hapus file, tidak
/// ada kirim data keluar tanpa konfirmasi per alat (AiAgent).
/// Nilai cookie TIDAK PERNAH dikirim ke model (hanya nama/domain/path/
//// masa berlaku); token/password/API key di API Tester disembunyikan.
/// </summary>
public static class AiToolsFactory
{
    // --- Skrip JS bersama (port iOS DevToolsBridge + AgentToolRunner) ---
    internal const string PageTextScript =
        "(function(){ try { return (document.body ? (document.body.innerText || '') : ''); } catch (e) { return 'Error: ' + e.message; } })()";

    internal const string PageHtmlScript =
        "(function(){ try { return document.documentElement.outerHTML || ''; } catch (e) { return 'Error: ' + e.message; } })()";

    internal const string StorageDumpScript =
        "(function(){ var ls = {}, ss = {}; try { for (var i = 0; i < localStorage.length; i++) { var k = localStorage.key(i); ls[k] = String(localStorage.getItem(k)).slice(0, 300); } } catch (e) {} try { for (var j = 0; j < sessionStorage.length; j++) { var k2 = sessionStorage.key(j); ss[k2] = String(sessionStorage.getItem(k2)).slice(0, 300); } } catch (e2) {} return JSON.stringify({cookie: document.cookie || '', local: ls, session: ss}); })()";

    internal const string PageInfoScript =
        "(function(){ var nav = {}; try { var n = performance.getEntriesByType('navigation')[0]; if (n) nav = {duration: Math.round(n.duration), domContentLoaded: Math.round(n.domContentLoadedEventEnd), load: Math.round(n.loadEventEnd)}; } catch (e) {} return JSON.stringify({ua: navigator.userAgent, width: window.innerWidth, height: window.innerHeight, dpr: window.devicePixelRatio || 1, charset: document.characterSet || '', title: document.title || '', nav: nav}); })()";

    /// <summary>
    /// Bungkus script agar hasilnya selalu string (port iOS runJavaScript):
    /// nilai yang tidak bisa di-bridge (function/Symbol/BigInt) tidak
    /// menggagalkan panggilan; error dikembalikan sebagai teks.
    /// </summary>
    internal static string WrapRunJavascript(string script)
    {
        var encoded = JsonSerializer.Serialize(script);
        return "(function(){ try { const __mdmR = eval(" + encoded + "); if (__mdmR === undefined) return 'undefined'; if (typeof __mdmR === 'function') return '[function ' + (__mdmR.name || 'anonymous') + ']'; try { const __mdmJ = JSON.stringify(__mdmR); if (__mdmJ !== undefined) return __mdmJ; } catch (__mdmE) {} return String(__mdmR); } catch (__mdmE) { return 'Error: ' + (__mdmE && __mdmE.message ? __mdmE.message : String(__mdmE)); } })()";
    }

    internal static string Truncate(string text, int max, string? note = null)
    {
        if (text.Length <= max) return text;
        return text[..max] + (note ?? $"\n…(dipotong, total {text.Length} karakter)");
    }

    /// <summary>Cari item by nomor urut (1-based), awalan id, atau kata kunci judul.</summary>
    internal static T? FindByQuery<T>(IReadOnlyList<T> items, string query, Func<T, string> id, Func<T, string> title)
    {
        var needle = query.Trim();
        if (string.IsNullOrEmpty(needle)) return default;
        if (int.TryParse(needle, out var n) && n >= 1 && n <= items.Count) return items[n - 1];
        var lower = needle.ToLowerInvariant();
        return items.FirstOrDefault(x => id(x).ToLowerInvariant().StartsWith(lower))
            ?? items.FirstOrDefault(x => title(x).ToLowerInvariant().Contains(lower));
    }

    private static string FormatDownload(AiDownloadInfo j, int? index = null)
    {
        var total = j.Total > 0 ? AiToolFiles.FormatBytes(j.Total) : "?";
        var prefix = index.HasValue ? $"{index}. " : "";
        return $"{prefix}[{j.Id[..Math.Min(8, j.Id.Length)]}] {j.Title} — {j.Status}, {(int)(j.Progress * 100)}%, {AiToolFiles.FormatBytes(j.Received)}/{total} — {j.Url}";
    }

    public static IReadOnlyList<AiTool> Build(IAiToolContext ctx)
    {
        var tools = new List<AiTool>
        {
            new("list_files",
                "Lihat isi folder di dalam aplikasi. Folder download ada di path \"Downloads\".",
                args => Task.FromResult(AiToolFiles.ListFiles(ctx.DocumentsDir, args.TryGetValue("path", out var p) ? p : ""))),

            new("read_file",
                "Baca file teks di dalam folder dokumen aplikasi (maks 64 KB). File biner tidak bisa dibaca.",
                args => Task.FromResult(AiToolFiles.ReadFile(ctx.DocumentsDir, args.TryGetValue("path", out var p) ? p : ""))),

            new("write_file",
                "Tulis file teks baru atau timpa file teks di dalam folder dokumen aplikasi. Path tidak boleh keluar dari folder aplikasi.",
                args => Task.FromResult(AiToolFiles.WriteFile(ctx.DocumentsDir,
                    args.TryGetValue("path", out var p) ? p : "",
                    args.TryGetValue("content", out var c) ? c : ""))),

            new("list_downloads",
                "Lihat semua download beserta status, progres, dan ukurannya.",
                _ => Task.FromResult(ctx.Downloads.Count == 0
                    ? "Belum ada download."
                    : string.Join("\n", ctx.Downloads.Select((j, i) => FormatDownload(j, i + 1)).Take(30)))),

            new("manage_download",
                "Mulai, jeda, ulangi, atau hapus satu download. remove tidak menghapus file yang sudah selesai.",
                args =>
                {
                    var id = args.TryGetValue("id", out var v) ? v : "";
                    var action = args.TryGetValue("action", out var a) ? a : "";
                    var job = FindByQuery(ctx.Downloads, id, j => j.Id, j => j.Title);
                    if (job == null) return Task.FromResult($"Download tidak ditemukan: {id}. Lihat dulu list_downloads.");
                    if (action is not ("start" or "pause" or "retry" or "remove"))
                        return Task.FromResult($"Aksi tidak dikenal: {action}. Pakai start, pause, retry, atau remove.");
                    return Task.FromResult(ctx.ManageDownload(job, action));
                }),

            new("add_download",
                "Tambah download baru dari sebuah URL.",
                args =>
                {
                    var url = args.TryGetValue("url", out var u) ? u : "";
                    var name = args.TryGetValue("fileName", out var f) ? f : null;
                    if (string.IsNullOrWhiteSpace(url)) return Task.FromResult("URL tidak valid atau ditolak: (kosong).");
                    return Task.FromResult(ctx.AddDownload(url, string.IsNullOrWhiteSpace(name) ? null : name));
                }),

            new("list_tabs",
                "Lihat tab browser yang sedang terbuka beserta judul dan URL-nya.",
                _ => Task.FromResult(ctx.Tabs.Count == 0
                    ? "Tidak ada tab."
                    : string.Join("\n", ctx.Tabs.Select((t, i) =>
                        $"{i + 1}. {t.Title} — {(string.IsNullOrEmpty(t.Url) ? "(tab baru)" : t.Url)}" +
                        (t.IsActive ? " [aktif]" : "") + (t.IsIncognito ? " [incognito]" : ""))))),

            new("open_url",
                "Buka URL di tab browser baru.",
                args =>
                {
                    var url = args.TryGetValue("url", out var u) ? u : "";
                    if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
                        return Task.FromResult($"URL tidak valid: {url}.");
                    return Task.FromResult(ctx.OpenUrl(url));
                }),

            new("get_page_text",
                "Baca teks halaman yang sedang terbuka di tab browser aktif (dipotong 6000 karakter).",
                async _ =>
                {
                    var text = (await ctx.EvalPageAsync(PageTextScript)).Trim();
                    if (string.IsNullOrEmpty(text)) return "Halaman aktif tidak punya teks yang bisa dibaca.";
                    return Truncate(text, 6000);
                }),

            new("fetch_url",
                "Ambil isi sebuah URL lewat jaringan dan kembalikan sebagai teks (tag HTML dibersihkan, dipotong 8000 karakter).",
                async args => await FetchUrlAsync(args.TryGetValue("url", out var u) ? u : "")),

            new("app_info",
                "Info aplikasi: versi, jumlah download per status, jumlah file, dan jumlah tab browser.",
                _ => Task.FromResult(ctx.AppInfo())),

            new("close_tab",
                "Tutup satu tab browser. Tab terakhir tidak ditutup, tapi dikembalikan ke halaman awal.",
                args =>
                {
                    var id = args.TryGetValue("id", out var v) ? v : "";
                    var tab = FindByQuery(ctx.Tabs, id, t => t.Id, t => t.Title);
                    if (tab == null) return Task.FromResult($"Tab tidak ditemukan: {id}. Lihat dulu list_tabs.");
                    return Task.FromResult(ctx.CloseTab(tab.Id));
                }),

            new("switch_tab",
                "Pindah ke tab browser lain dan jadikan tab aktif.",
                args =>
                {
                    var id = args.TryGetValue("id", out var v) ? v : "";
                    var tab = FindByQuery(ctx.Tabs, id, t => t.Id, t => t.Title);
                    if (tab == null) return Task.FromResult($"Tab tidak ditemukan: {id}. Lihat dulu list_tabs.");
                    return Task.FromResult(ctx.SwitchTab(tab.Id));
                }),

            new("search_downloads",
                "Cari download berdasarkan nama file (tidak peduli huruf besar/kecil).",
                args =>
                {
                    var q = (args.TryGetValue("query", out var v) ? v : "").Trim().ToLowerInvariant();
                    var matches = ctx.Downloads.Where(j => q.Length == 0 || j.Title.ToLowerInvariant().Contains(q)).ToList();
                    if (matches.Count == 0) return Task.FromResult("Tidak ada download yang cocok dengan \"" + (args.TryGetValue("query", out var qq) ? qq : "") + "\".");
                    return Task.FromResult(string.Join("\n", matches.Take(20).Select((j, i) => FormatDownload(j, i + 1))));
                }),

            new("list_bookmarks",
                "Lihat bookmark browser yang tersimpan beserta URL-nya.",
                _ => Task.FromResult(ctx.Bookmarks.Count == 0
                    ? "Belum ada bookmark."
                    : string.Join("\n", ctx.Bookmarks.Select((b, i) => $"{i + 1}. {b.Title} — {b.Url}")))),

            new("list_history",
                "Lihat 30 entri riwayat browser terbaru beserta judul dan URL-nya.",
                _ => Task.FromResult(ctx.BrowserHistory.Count == 0
                    ? "Riwayat browser kosong."
                    : string.Join("\n", ctx.BrowserHistory.Take(30).Select(e =>
                        $"{(string.IsNullOrEmpty(e.Title) ? e.Url : e.Title)} — {e.Url}")))),

            new("run_javascript",
                "Jalankan JavaScript di tab browser aktif dan kembalikan hasilnya. Ini console DevTools-nya: baca document.scripts, query DOM, panggil fetch, periksa localStorage — semua dari konteks halaman itu sendiri.",
                async args =>
                {
                    var script = (args.TryGetValue("script", out var s) ? s : "").Trim();
                    if (string.IsNullOrEmpty(script)) return "Script kosong.";
                    var result = await ctx.EvalPageAsync(WrapRunJavascript(script));
                    return Truncate(result, 8000);
                }),

            new("get_page_html",
                "Ambil HTML mentah (outerHTML) tab browser aktif, dipotong 8000 karakter.",
                async _ =>
                {
                    var html = await ctx.EvalPageAsync(PageHtmlScript);
                    if (string.IsNullOrEmpty(html) || html == "null") return "Tab aktif belum memuat halaman.";
                    return Truncate(html, 8000, $"\n…(HTML dipotong, total {html.Length} karakter)");
                }),

            new("get_console_logs",
                "Lihat 50 log console terakhir tab browser aktif (console.log/warn/error dan error JavaScript halaman). Log direkam sejak halaman dimuat.",
                _ => Task.FromResult(ctx.ConsoleLogs())),

            new("get_network_requests",
                "Lihat request jaringan yang terekam di tab browser aktif: navigasi plus fetch/XHR beserta method, status, durasi, dan cuplikan isi respons.",
                args =>
                {
                    var limit = 20;
                    if (args.TryGetValue("limit", out var l) && int.TryParse(l, out var n)) limit = Math.Clamp(n, 1, 30);
                    return Task.FromResult(ctx.NetworkRequests(limit));
                }),

            new("get_cookies",
                "Lihat cookie tab browser aktif: hanya nama, domain, path, dan masa berlaku. Nilai cookie TIDAK PERNAH dikirim ke model.",
                async _ => await ctx.GetCookiesAsync()),

            new("get_storage",
                "Baca localStorage dan sessionStorage tab browser aktif (nilai dipotong 300 karakter).",
                async _ =>
                {
                    var json = await ctx.EvalPageAsync(StorageDumpScript);
                    if (string.IsNullOrEmpty(json)) return "Info storage tidak tersedia.";
                    try
                    {
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        var parts = new List<string>();
                        void AddSection(string name, string key)
                        {
                            if (!root.TryGetProperty(key, out var obj) || obj.ValueKind != JsonValueKind.Object)
                            {
                                parts.Add($"{name}: (kosong)");
                                return;
                            }
                            var entries = obj.EnumerateObject().ToList();
                            if (entries.Count == 0) { parts.Add($"{name}: (kosong)"); return; }
                            parts.Add($"{name}:");
                            foreach (var e in entries.OrderBy(x => x.Name))
                                parts.Add($"  {e.Name} = {e.Value.GetString() ?? ""}");
                        }
                        AddSection("localStorage", "local");
                        AddSection("sessionStorage", "session");
                        var text = string.Join("\n", parts);
                        return Truncate(text, 8000);
                    }
                    catch
                    {
                        return "Info storage tidak bisa dibaca.";
                    }
                }),

            new("get_page_info",
                "Info halaman tab browser aktif: URL, judul, user-agent, ukuran viewport, charset, dan waktu muat.",
                async _ =>
                {
                    var json = await ctx.EvalPageAsync(PageInfoScript);
                    if (string.IsNullOrEmpty(json)) return "Info halaman tidak tersedia.";
                    try
                    {
                        using var doc = JsonDocument.Parse(json);
                        var root = doc.RootElement;
                        var lines = new List<string>();
                        if (root.TryGetProperty("title", out var t) && t.GetString() is { Length: > 0 } title) lines.Add("Judul: " + title);
                        if (root.TryGetProperty("ua", out var u) && u.GetString() is { Length: > 0 } ua) lines.Add("User-Agent: " + ua);
                        if (root.TryGetProperty("width", out var w) && root.TryGetProperty("height", out var h))
                            lines.Add($"Viewport: {w.GetInt32()}×{h.GetInt32()}");
                        if (root.TryGetProperty("dpr", out var dpr)) lines.Add("DPR: " + dpr.GetRawText());
                        if (root.TryGetProperty("charset", out var c) && c.GetString() is { Length: > 0 } cs) lines.Add("Charset: " + cs);
                        if (root.TryGetProperty("nav", out var nav) && nav.ValueKind == JsonValueKind.Object
                            && nav.TryGetProperty("duration", out var dur))
                        {
                            var timing = $"Waktu muat: {dur.GetInt32()} ms";
                            if (nav.TryGetProperty("domContentLoaded", out var dom)) timing += $", DOMContentLoaded {dom.GetInt32()} ms";
                            if (nav.TryGetProperty("load", out var load)) timing += $", load {load.GetInt32()} ms";
                            lines.Add(timing);
                        }
                        return lines.Count == 0 ? "Info halaman tidak tersedia." : string.Join("\n", lines);
                    }
                    catch
                    {
                        return "Info halaman tidak bisa dibaca.";
                    }
                }),

            new("list_api_requests",
                "Daftar request API yang tersimpan di API Tester: nama, method, URL, dan status terakhir.",
                _ => Task.FromResult(ctx.ApiTester == null
                    ? "Belum ada request API tersimpan. Buka tab API untuk membuatnya."
                    : ctx.ApiTester.ListRequests())),

            new("read_api_request",
                "Baca detail satu request API tersimpan (method, URL, query, header, jenis auth, body) beserta respons terakhirnya. Nilai token, password, dan API key TIDAK PERNAH ditampilkan.",
                args => Task.FromResult(ctx.ApiTester == null
                    ? "Belum ada request API tersimpan. Buka tab API untuk membuatnya."
                    : ctx.ApiTester.ReadRequest(args.TryGetValue("request", out var r) ? r : ""))),

            new("send_api_request",
                "Kirim satu request API yang sudah tersimpan di API Tester dan baca respons lengkapnya (status, header, body). Hanya request tersimpan yang bisa dikirim — AI tidak bisa membuat URL baru.",
                async args => ctx.ApiTester == null
                    ? "Belum ada request API tersimpan. Buka tab API untuk membuatnya."
                    : await ctx.ApiTester.SendRequestAsync(args.TryGetValue("request", out var r) ? r : "")),
        };
        return tools;
    }

    /// <summary>Ambil isi URL lewat jaringan, bersihkan tag HTML (port iOS fetchURL/stripHTML).</summary>
    internal static async Task<string> FetchUrlAsync(string urlString)
    {
        if (!Uri.TryCreate(urlString, UriKind.Absolute, out var uri) || (uri.Scheme != "http" && uri.Scheme != "https"))
            return $"URL tidak valid: {urlString}.";
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Mozilla/5.0");
            using var resp = await http.GetAsync(uri);
            if ((int)resp.StatusCode < 200 || (int)resp.StatusCode >= 300)
                return $"HTTP {(int)resp.StatusCode} untuk {urlString}.";
            var bytes = await resp.Content.ReadAsByteArrayAsync();
            if (bytes.Length > 100 * 1024) bytes = bytes[..(100 * 1024)];
            var html = Encoding.UTF8.GetString(bytes);
            var text = StripHtml(html).Trim();
            if (string.IsNullOrEmpty(text)) return "(Tidak ada teks.)";
            return Truncate(text, 8000);
        }
        catch (Exception ex)
        {
            return $"Gagal mengambil {urlString}: {ex.Message}";
        }
    }

    internal static string StripHtml(string html)
    {
        var out1 = Regex.Replace(html, "<script[^>]*>.*?</script>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        out1 = Regex.Replace(out1, "<style[^>]*>.*?</style>", " ", RegexOptions.Singleline | RegexOptions.IgnoreCase);
        out1 = Regex.Replace(out1, "<[^>]+>", " ");
        out1 = out1.Replace("&nbsp;", " ").Replace("&amp;", "&").Replace("&lt;", "<")
            .Replace("&gt;", ">").Replace("&quot;", "\"");
        var lines = out1.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0);
        return string.Join("\n", lines);
    }
}
