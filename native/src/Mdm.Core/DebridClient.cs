using System.Text.Json;

namespace Mdm.Core;

public enum DebridService { RealDebrid, AllDebrid, Premiumize, TorBox, MegaDebrid }

public static class DebridServiceLabels
{
    public static string Label(this DebridService s) => s switch
    {
        DebridService.RealDebrid => "Real-Debrid",
        DebridService.AllDebrid => "AllDebrid",
        DebridService.Premiumize => "Premiumize",
        DebridService.TorBox => "TorBox",
        DebridService.MegaDebrid => "Mega-Debrid",
        _ => s.ToString(),
    };
}

/// <summary>
/// Debrid (port Dart debrid_client.dart): unrestrict lewat API resmi
/// tiap layanan, memakai API key milik pengguna (disimpan di secure
/// storage, tidak dikirim ke mana pun selain API layanan itu sendiri).
/// </summary>
public sealed class DebridClient
{
    private readonly string _apiKey;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };

    public DebridClient(string apiKey) { _apiKey = apiKey; }

    /// <summary>Kembalikan link unduhan langsung untuk [link] (tautan file-host atau magnet untuk TorBox).</summary>
    public async Task<string> UnrestrictAsync(string link, DebridService service, CancellationToken token = default)
    {
        var key = _apiKey.Trim();
        if (key.Length == 0)
            throw new InvalidOperationException($"Masukkan API key {service.Label()} dulu di Pengaturan → Debrid.");
        HttpResponseMessage resp;
        switch (service)
        {
            case DebridService.RealDebrid:
            {
                using var req = new HttpRequestMessage(HttpMethod.Post,
                    "https://api.real-debrid.com/rest/1.0/unrestrict/link")
                {
                    Content = new FormUrlEncodedContent(new Dictionary<string, string> { ["link"] = link }),
                };
                req.Headers.TryAddWithoutValidation("Authorization", "Bearer " + key);
                resp = await Http.SendAsync(req, token);
                break;
            }
            case DebridService.AllDebrid:
                resp = await Http.GetAsync(
                    "https://api.alldebrid.com/v4/link/unlock?agent=mdm-multiplatform&apikey="
                    + Uri.EscapeDataString(key) + "&link=" + Uri.EscapeDataString(link), token);
                break;
            case DebridService.Premiumize:
                resp = await Http.GetAsync(
                    "https://www.premiumize.me/api/transfer/directdl?apikey="
                    + Uri.EscapeDataString(key) + "&src=" + Uri.EscapeDataString(link), token);
                break;
            case DebridService.TorBox:
                resp = await Http.GetAsync(
                    "https://api.torbox.app/v1/api/torrents/requestdl?token="
                    + Uri.EscapeDataString(key) + "&magnet=" + Uri.EscapeDataString(link), token);
                break;
            case DebridService.MegaDebrid:
                resp = await Http.GetAsync(
                    "https://www.mega-debrid.eu/api.php?action=getLink&token="
                    + Uri.EscapeDataString(key) + "&link=" + Uri.EscapeDataString(link), token);
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(service));
        }
        using (resp)
        {
            if ((int)resp.StatusCode >= 400)
                throw new InvalidOperationException("Layanan debrid menolak permintaan (periksa key / kuota).");
            var text = await resp.Content.ReadAsStringAsync(token);
            var json = TryJson(text);
            foreach (var k in new[] { "download", "link", "location" })
            {
                if (json.TryGetValue(k, out var v) && v.ValueKind == JsonValueKind.String
                    && !string.IsNullOrEmpty(v.GetString()))
                    return v.GetString()!;
            }
            if (json.TryGetValue("data", out var dataEl) && dataEl.ValueKind == JsonValueKind.Object)
            {
                foreach (var k in new[] { "link", "download", "location", "directlink" })
                {
                    if (dataEl.TryGetProperty(k, out var v) && v.ValueKind == JsonValueKind.String
                        && !string.IsNullOrEmpty(v.GetString()))
                        return v.GetString()!;
                }
            }
            var msg = (json.TryGetValue("error", out var err) ? err.GetString() : null)
                ?? (json.TryGetValue("message", out var msgEl) ? msgEl.GetString() : null)
                ?? "Respons debrid tidak dikenali.";
            throw new InvalidOperationException(msg);
        }
    }

    private static Dictionary<string, JsonElement> TryJson(string s)
    {
        try
        {
            using var doc = JsonDocument.Parse(s);
            var map = new Dictionary<string, JsonElement>();
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in doc.RootElement.EnumerateObject()) map[p.Name] = p.Value.Clone();
            return map;
        }
        catch
        {
            return new Dictionary<string, JsonElement>();
        }
    }
}
