using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mdm.Core;

public sealed class TeraboxFile
{
    public TeraboxFile(string name, long size, long fsId, bool isDir)
    { Name = name; Size = size; FsId = fsId; IsDir = isDir; }
    public string Name { get; }
    public long Size { get; }
    public long FsId { get; }
    public bool IsDir { get; }
}

/// <summary>
/// Terabox (port Dart terabox_client.dart): butuh cookie login `ndus`
/// (diisi pengguna di Pengaturan; tanpa login, daftar file ditolak).
/// Alur: halaman WAP (jsToken + cookie sesi) → shorturlinfo →
/// share/download → dlink → HEAD (Location = link final).
/// </summary>
public sealed class TeraboxClient
{
    private readonly string _ndus;
    private readonly HttpClient _http;
    private readonly Dictionary<string, string> _cookies = new();

    public TeraboxClient(string ndus)
    {
        _ndus = ndus;
        _http = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
        {
            Timeout = TimeSpan.FromSeconds(30),
        };
        _http.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1");
        _http.DefaultRequestHeaders.TryAddWithoutValidation("Cookie", $"ndus={ndus}");
    }

    private static string ApiHost(string shareHost)
    {
        if (shareHost == "terabox.app" || shareHost.EndsWith(".terabox.app", StringComparison.OrdinalIgnoreCase))
            return "www.terabox.app";
        return "www.terabox.com";
    }

    private static string SurlFrom(Uri uri)
    {
        var q = GetQuery(uri, "surl");
        if (!string.IsNullOrEmpty(q)) return q;
        var segs = uri.Segments.Select(s => s.Trim('/')).Where(s => s.Length > 0).ToArray();
        if (segs.Length >= 2 && segs[0] == "s") return segs[1];
        if (segs.Length > 0) return segs[^1];
        return "";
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

    private void StoreCookies(HttpResponseMessage resp)
    {
        if (!resp.Headers.TryGetValues("Set-Cookie", out var values)) return;
        foreach (var c in values)
        {
            var kv = c.Split(';')[0].Split('=', 2);
            if (kv.Length == 2) _cookies[kv[0].Trim()] = kv[1].Trim();
        }
    }

    private void ApplyHeaders(HttpRequestMessage req, string referer)
    {
        req.Headers.TryAddWithoutValidation("Referer", referer);
        if (_cookies.Count > 0)
            req.Headers.TryAddWithoutValidation("Cookie",
                string.Join("; ", _cookies.Select(e => $"{e.Key}={e.Value}")));
    }

    /// <summary>Daftar file share (dirFsId &gt; 0 = buka subfolder).</summary>
    public async Task<List<TeraboxFile>> ListFilesAsync(Uri shareUri, long dirFsId = 0, CancellationToken token = default)
    {
        var surl = SurlFrom(shareUri);
        if (surl.Length == 0) throw new InvalidOperationException("Tidak bisa membaca kode share.");
        var apiHost = ApiHost(shareUri.Host.ToLowerInvariant());
        var baseUrl = "https://" + apiHost;
        var referer = baseUrl + "/s/" + surl;

        // 1. Halaman WAP: jsToken segar + cookie sesi.
        string jsToken = "";
        using (var wapReq = new HttpRequestMessage(HttpMethod.Get,
                   baseUrl + "/wap/share/filelist?surl=" + Uri.EscapeDataString(surl)))
        {
            ApplyHeaders(wapReq, referer);
            using var wap = await _http.SendAsync(wapReq, token);
            StoreCookies(wap);
            var body = await wap.Content.ReadAsStringAsync(token);
            var m = Regex.Match(body, @"jsToken\s*[:=]\s*['""]([^'""]+)");
            if (m.Success) jsToken = m.Groups[1].Value;
        }

        // 2. shorturlinfo: daftar file root (atau isi subfolder).
        var infoUrl = baseUrl + "/api/shorturlinfo?app_id=250528&shorturl=" + Uri.EscapeDataString(surl)
            + (dirFsId == 0 ? "&root=1" : $"&root=0&dir={dirFsId}")
            + (jsToken.Length > 0 ? "&jsToken=" + Uri.EscapeDataString(jsToken) : "");
        using var infoReq = new HttpRequestMessage(HttpMethod.Get, infoUrl);
        ApplyHeaders(infoReq, referer);
        using var info = await _http.SendAsync(infoReq, token);
        StoreCookies(info);
        var infoJson = await info.Content.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(infoJson);
        var root = doc.RootElement;
        var errno = root.TryGetProperty("errno", out var eEl) && eEl.TryGetInt64(out var e) ? e : -1;
        if (errno != 0)
            throw new InvalidOperationException(
                $"Terabox menolak (errno {errno}). Cookie login mungkin kedaluwarsa — perbarui di Pengaturan.");
        var files = new List<TeraboxFile>();
        if (root.TryGetProperty("list", out var listEl) && listEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in listEl.EnumerateArray())
            {
                var name = item.TryGetProperty("server_filename", out var n1) ? n1.GetString()
                    : item.TryGetProperty("filename", out var n2) ? n2.GetString() : "file";
                var size = item.TryGetProperty("size", out var sEl) && sEl.TryGetInt64(out var sv) ? sv : 0;
                var fsId = item.TryGetProperty("fs_id", out var fEl) && fEl.TryGetInt64(out var fv) ? fv : 0;
                var isDir = item.TryGetProperty("isdir", out var dEl) && dEl.TryGetInt64(out var dv) && dv == 1;
                files.Add(new TeraboxFile(name ?? "file", size, fsId, isDir));
            }
        }
        return files;
    }

    /// <summary>Link langsung bertanda tangan untuk satu file, diresolusi ke URL final.</summary>
    public async Task<string> DirectLinkAsync(Uri shareUri, TeraboxFile file, CancellationToken token = default)
    {
        var surl = SurlFrom(shareUri);
        var apiHost = ApiHost(shareUri.Host.ToLowerInvariant());
        var baseUrl = "https://" + apiHost;
        var referer = baseUrl + "/s/" + surl;
        var dlUrl = baseUrl + "/share/download?app_id=250528&surl=" + Uri.EscapeDataString(surl)
            + "&fid_list=[" + file.FsId + "]";
        using var req = new HttpRequestMessage(HttpMethod.Get, dlUrl);
        ApplyHeaders(req, referer);
        using var resp = await _http.SendAsync(req, token);
        var text = await resp.Content.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(text);
        string? dlink = null;
        if (doc.RootElement.TryGetProperty("dlink", out var dEl))
        {
            if (dEl.ValueKind == JsonValueKind.Array && dEl.GetArrayLength() > 0)
            {
                var first = dEl[0];
                dlink = first.ValueKind == JsonValueKind.Object && first.TryGetProperty("dlink", out var dd)
                    ? dd.GetString()
                    : first.ValueKind == JsonValueKind.String ? first.GetString() : null;
            }
            else if (dEl.ValueKind == JsonValueKind.String) dlink = dEl.GetString();
        }
        if (string.IsNullOrEmpty(dlink))
            throw new InvalidOperationException("Terabox tidak memberi link unduhan.");
        // HEAD tanpa ikut redirect: Location adalah link final.
        using var headReq = new HttpRequestMessage(HttpMethod.Head, dlink);
        ApplyHeaders(headReq, referer);
        using var noRedirect = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(30) };
        using var head = await noRedirect.SendAsync(headReq, token);
        if (head.Headers.Location != null && !string.IsNullOrEmpty(head.Headers.Location.ToString()))
            return head.Headers.Location.ToString();
        return dlink;
    }
}
