using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mdm.Core;

/// <summary>
/// Cloud file-host (port Dart cloud_clients.dart): Dropbox (ubah dl=0
/// jadi dl=1), Google Drive (export + token confirm), MediaFire (cari
/// tombol unduhan di halaman), PixelDrain (API info), GoFile (token tamu
/// + contents API).
/// </summary>
public static class CloudClients
{
    private const string Ua =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1";

    private static readonly HttpClient Http = new(new HttpClientHandler { AllowAutoRedirect = true })
    { Timeout = TimeSpan.FromSeconds(30) };

    static CloudClients()
    {
        Http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Ua);
    }

    /// <summary>Dropbox share link → direct download link.</summary>
    public static string DropboxDirect(Uri uri)
    {
        if (uri.Host.Equals("dl.dropboxusercontent.com", StringComparison.OrdinalIgnoreCase))
            return uri.ToString();
        var q = new Dictionary<string, string>();
        var raw = uri.Query.TrimStart('?');
        foreach (var part in raw.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2) q[Uri.UnescapeDataString(kv[0])] = Uri.UnescapeDataString(kv[1]);
        }
        q["dl"] = "1";
        var qb = new UriBuilder(uri) { Query = string.Join("&", q.Select(e => $"{Uri.EscapeDataString(e.Key)}={Uri.EscapeDataString(e.Value)}")) };
        return qb.Uri.ToString();
    }

    /// <summary>Google Drive share link → export-download link (confirm token diulang maks 3x).</summary>
    public static async Task<string> GoogleDriveDirectAsync(Uri uri, CancellationToken token = default)
    {
        string? id = null;
        var segs = uri.Segments.Select(s => s.Trim('/')).Where(s => s.Length > 0).ToArray();
        var dIdx = Array.IndexOf(segs, "d");
        if (dIdx >= 0 && dIdx + 1 < segs.Length) id = segs[dIdx + 1];
        id ??= GetQuery(uri, "id");
        if (string.IsNullOrEmpty(id))
            throw new InvalidOperationException("Link Google Drive tidak dikenali (id file hilang).");
        var url = "https://drive.google.com/uc?export=download&id=" + Uri.EscapeDataString(id);
        using var noRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(30) };
        noRedirect.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Ua);
        for (var attempt = 0; attempt < 3; attempt++)
        {
            using var resp = await noRedirect.GetAsync(url, token);
            var loc = resp.Headers.Location?.ToString();
            var type = resp.Content.Headers.ContentType?.MediaType ?? "";
            if (!string.IsNullOrEmpty(loc))
            {
                url = new Uri(new Uri(url), loc).ToString();
                // Redirect ke host konten = link final.
                if (!url.Contains("drive") && !url.Contains("google")) return url;
                continue;
            }
            if (type.Contains("text/html"))
            {
                var body = await resp.Content.ReadAsStringAsync(token);
                var confirm = Regex.Match(body, @"confirm=([0-9A-Za-z_\-]+)").Groups[1].Value;
                var uuid = Regex.Match(body, @"uuid=([0-9A-Za-z_\-]+)").Groups[1].Value;
                if (confirm.Length > 0)
                {
                    url = "https://drive.google.com/uc?export=download&confirm=" + confirm
                        + "&id=" + Uri.EscapeDataString(id)
                        + (uuid.Length > 0 ? "&uuid=" + uuid : "");
                    continue;
                }
                // Halaman peringatan scan virus tanpa token: kembalikan URL export;
                // downloader tetap mencobanya.
                return url;
            }
            return url;
        }
        return url;
    }

    /// <summary>MediaFire share page → link tombol unduhan (best effort).</summary>
    public static async Task<string> MediafireDirectAsync(Uri uri, CancellationToken token = default)
    {
        var body = await Http.GetStringAsync(uri, token);
        var m = Regex.Match(body, @"href=""(https?://download[0-9]*\.[^""]+)""");
        if (m.Success) return m.Groups[1].Value;
        var m2 = Regex.Match(body, @"""(https?://[^""]*download[^""]*)""");
        if (m2.Success) return m2.Groups[1].Value;
        throw new InvalidOperationException("MediaFire tidak memberi link unduhan (halaman berubah / butuh tunggu).");
    }

    public sealed class PixeldrainInfo
    {
        public PixeldrainInfo(string name, long size, string directUrl)
        { Name = name; Size = size; DirectUrl = directUrl; }
        public string Name { get; }
        public long Size { get; }
        public string DirectUrl { get; }
    }

    /// <summary>PixelDrain share link → API info + direct download link.</summary>
    public static async Task<PixeldrainInfo> PixeldrainInfoAsync(Uri uri, CancellationToken token = default)
    {
        var segs = uri.Segments.Select(s => s.Trim('/')).Where(s => s.Length > 0).ToArray();
        if (segs.Length == 0) throw new InvalidOperationException("Link PixelDrain tidak dikenali.");
        var id = segs[^1];
        var text = await Http.GetStringAsync("https://pixeldrain.com/api/file/" + id + "/info", token);
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.TryGetProperty("success", out var okEl) && okEl.ValueKind == JsonValueKind.False)
            throw new InvalidOperationException("PixelDrain: " + (root.TryGetProperty("value", out var vEl) ? vEl.GetString() : "file tidak ditemukan"));
        var name = root.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "file" : "file";
        var size = root.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sv) ? sv : 0;
        return new PixeldrainInfo(name, size, "https://pixeldrain.com/api/file/" + id);
    }

    public sealed class GofileFile
    {
        public GofileFile(string name, long size, string link)
        { Name = name; Size = size; Link = link; }
        public string Name { get; }
        public long Size { get; }
        public string Link { get; }
    }

    /// <summary>GoFile share link → token tamu + contents API → direct links.</summary>
    public static async Task<List<GofileFile>> GofileFilesAsync(Uri uri, CancellationToken token = default)
    {
        var segs = uri.Segments.Select(s => s.Trim('/')).Where(s => s.Length > 0).ToArray();
        if (segs.Length == 0) throw new InvalidOperationException("Link GoFile tidak dikenali.");
        var contentId = segs[^1];
        using var accResp = await Http.PostAsync("https://api.gofile.io/accounts",
            new StringContent("{}", System.Text.Encoding.UTF8, "application/json"), token);
        var accText = await accResp.Content.ReadAsStringAsync(token);
        using var accDoc = JsonDocument.Parse(accText);
        var accToken = accDoc.RootElement.TryGetProperty("data", out var dEl)
            && dEl.TryGetProperty("token", out var tEl) ? tEl.GetString() ?? "" : "";
        if (accToken.Length == 0)
            throw new InvalidOperationException("GoFile menolak (tidak dapat token tamu).");
        var text = await Http.GetStringAsync(
            "https://api.gofile.io/contents?contentId=" + Uri.EscapeDataString(contentId)
            + "&token=" + accToken + "&wt=4fd6sg89d7s6", token);
        using var doc = JsonDocument.Parse(text);
        if (!doc.RootElement.TryGetProperty("data", out var dataEl)
            || !dataEl.TryGetProperty("contents", out var contentsEl)
            || contentsEl.ValueKind != JsonValueKind.Object)
            throw new InvalidOperationException("GoFile: folder kosong / link mati.");
        var outp = new List<GofileFile>();
        foreach (var entry in contentsEl.EnumerateObject())
        {
            var m = entry.Value;
            if (m.TryGetProperty("type", out var typeEl) && typeEl.GetString() == "file")
            {
                outp.Add(new GofileFile(
                    m.TryGetProperty("name", out var nEl) ? nEl.GetString() ?? "file" : "file",
                    m.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sv) ? sv : 0,
                    m.TryGetProperty("link", out var lEl) ? lEl.GetString() ?? "" : ""));
            }
        }
        if (outp.Count == 0) throw new InvalidOperationException("GoFile: tidak ada file di share ini.");
        return outp;
    }

    private static string? GetQuery(Uri uri, string key)
    {
        var q = uri.Query.TrimStart('?');
        foreach (var part in q.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var kv = part.Split('=', 2);
            if (kv.Length == 2 && Uri.UnescapeDataString(kv[0]) == key)
                return Uri.UnescapeDataString(kv[1]);
        }
        return null;
    }
}
