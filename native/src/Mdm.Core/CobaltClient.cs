using System.Text;
using System.Text.Json;

namespace Mdm.Core;

public sealed class CobaltResult
{
    public CobaltResult(string filename, string url) { Filename = filename; Url = url; }
    public string Filename { get; }
    public string Url { get; }
}

/// <summary>
/// Cobalt (port Dart cobalt_client.dart): extractor generik untuk host
/// sosial/video lewat API Cobalt terbuka. Satu POST mengembalikan link
/// media langsung (atau daftar picker).
/// </summary>
public sealed class CobaltClient
{
    private readonly string _instance;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public CobaltClient(string instance = "api.cobalt.tools") { _instance = instance; }

    public async Task<List<CobaltResult>> ResolveAsync(string url, CancellationToken token = default)
    {
        var endpoint = "https://" + _instance + "/";
        var payload = JsonSerializer.Serialize(new
        {
            url,
            videoQuality = "720",
            filenameStyle = "basic",
            downloadMode = "auto",
        });
        using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
        {
            Content = new StringContent(payload, Encoding.UTF8, "application/json"),
        };
        req.Headers.TryAddWithoutValidation("Accept", "application/json");
        using var resp = await Http.SendAsync(req, token);
        var text = await resp.Content.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        var status = root.TryGetProperty("status", out var sEl) ? sEl.GetString() ?? "" : "";
        if (status == "error")
        {
            var code = root.TryGetProperty("error", out var errEl) && errEl.ValueKind == JsonValueKind.Object
                && errEl.TryGetProperty("code", out var codeEl) ? codeEl.GetString()
                : root.TryGetProperty("text", out var textEl) ? textEl.GetString() : "gagal";
            throw new InvalidOperationException(code ?? "gagal");
        }
        var results = new List<CobaltResult>();
        if (status == "redirect" || status == "tunnel")
        {
            var u = root.TryGetProperty("url", out var uEl) ? uEl.GetString() ?? "" : "";
            var fn = root.TryGetProperty("filename", out var fEl) ? fEl.GetString() ?? "video.mp4" : "video.mp4";
            if (u.Length > 0) results.Add(new CobaltResult(fn, u));
        }
        else if (status == "picker")
        {
            if (root.TryGetProperty("picker", out var pickerEl) && pickerEl.ValueKind == JsonValueKind.Array)
            {
                foreach (var item in pickerEl.EnumerateArray())
                {
                    var u = item.TryGetProperty("url", out var uEl) ? uEl.GetString() ?? "" : "";
                    if (u.Length == 0) continue;
                    var type = item.TryGetProperty("type", out var tEl) ? tEl.GetString() ?? "media" : "media";
                    results.Add(new CobaltResult(type + ".mp4", u));
                }
            }
        }
        if (results.Count == 0)
            throw new InvalidOperationException("Tidak ada media yang bisa diambil dari link ini.");
        return results;
    }
}
