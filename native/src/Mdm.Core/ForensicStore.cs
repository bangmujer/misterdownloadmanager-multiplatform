using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace Mdm.Core;

/// <summary>
/// Forensik web (port lib/src/browser/forensic_store.dart).
/// Satu kejadian dari perekam JS (channel MdmLog, JSON dengan
/// mdmForensic: true) — fetch/XHR, WebSocket, crypto.subtle, EME/DRM,
/// JWT, playlist m3u8. Penyimpanan per host (pindah host mengosongkan
/// rekaman, maks 500 kejadian) + ekspor HAR / cURL / JSON / HTML +
/// pindai rahasia di skrip + snapshot/diff storage.
/// </summary>
public sealed class ForensicEvent
{
    public required string Kind { get; set; } // net | ws | crypto | eme | jwt | m3u8
    public required DateTime Time { get; set; }
    public required string Url { get; set; }
    public string Method { get; set; } = "";
    public int Status { get; set; } = -1;
    public int Ms { get; set; } = -1;
    public string Summary { get; set; } = "";
    public JsonObject Detail { get; set; } = new();

    public static ForensicEvent FromJson(JsonObject json)
    {
        var kind = json["kind"]?.GetValue<string>() ?? "net";
        var url = json["url"]?.GetValue<string>() ?? "";
        var time = json["t"] is JsonValue tv && tv.TryGetValue<long>(out var ms)
            ? DateTimeOffset.FromUnixTimeMilliseconds(ms).LocalDateTime
            : DateTime.Now;
        var detail = new JsonObject();
        foreach (var kv in json) detail[kv.Key] = kv.Value?.DeepClone();
        switch (kind)
        {
            case "ws":
                return new ForensicEvent
                {
                    Kind = kind, Time = time, Url = url, Detail = detail,
                    Summary = (json["event"]?.GetValue<string>() ?? "")
                        + (json["data"] != null ? ": " + json["data"]?.ToJsonString() : ""),
                };
            case "crypto":
                return new ForensicEvent
                {
                    Kind = kind, Time = time, Url = url, Detail = detail,
                    Summary = (json["op"]?.GetValue<string>() ?? "") + " (" + (json["alg"]?.GetValue<string>() ?? "") + ")",
                };
            case "eme":
                return new ForensicEvent
                {
                    Kind = kind, Time = time, Url = url, Detail = detail,
                    Summary = (json["event"]?.GetValue<string>() ?? "")
                        + (json["keySystem"] != null ? " — " + json["keySystem"]?.GetValue<string>() : "")
                        + (json["initDataType"]?.GetValue<string>() is string idt && idt.Length > 0 ? " (" + idt + ")" : ""),
                };
            case "jwt":
                return new ForensicEvent
                {
                    Kind = kind, Time = time, Url = url, Detail = detail,
                    Summary = "JWT " + (json["token"]?.GetValue<string>() ?? ""),
                };
            case "m3u8":
            {
                var keys = new List<string>();
                if (json["keys"] is JsonArray ka)
                {
                    foreach (var k in ka) keys.Add(k?.GetValue<string>() ?? "");
                }
                return new ForensicEvent
                {
                    Kind = kind, Time = time, Url = url,
                    Detail = new JsonObject
                    {
                        ["keys"] = new JsonArray(keys.Select(k => (JsonNode?)JsonValue.Create(k)).ToArray()),
                        ["segments"] = json["segments"]?.GetValue<int>() ?? 0,
                    },
                    Summary = "m3u8: " + (json["segments"]?.GetValue<int>() ?? 0) + " segmen, " + keys.Count + " kunci",
                };
            }
            case "breakpoint":
                return new ForensicEvent
                {
                    Kind = kind, Time = time, Url = url, Detail = detail,
                    Method = json["method"]?.GetValue<string>() ?? "",
                    Summary = "Breakpoint: " + (json["message"]?.GetValue<string>() ?? "")
                        + " — " + (json["method"]?.GetValue<string>() ?? "") + " " + url,
                };
            case "intercept":
                return new ForensicEvent
                {
                    Kind = kind, Time = time, Url = url, Detail = detail,
                    Method = json["method"]?.GetValue<string>() ?? "",
                    Status = json["status"]?.GetValue<int>() ?? -1,
                    Summary = json["message"]?.GetValue<string>() ?? "Intercept",
                };
            case "net":
            default:
                return new ForensicEvent
                {
                    Kind = "net", Time = time, Url = url, Detail = detail,
                    Method = json["method"]?.GetValue<string>() ?? "",
                    Status = json["status"]?.GetValue<int>() ?? -1,
                    Ms = json["ms"]?.GetValue<int>() ?? -1,
                    Summary = json["error"]?.GetValue<string>() ?? "",
                };
        }
    }

    public JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["kind"] = Kind,
            ["t"] = new DateTimeOffset(Time).ToUnixTimeMilliseconds(),
            ["url"] = Url,
        };
        if (Method.Length > 0) o["method"] = Method;
        if (Status >= 0) o["status"] = Status;
        if (Ms >= 0) o["ms"] = Ms;
        if (Summary.Length > 0) o["summary"] = Summary;
        o["detail"] = Detail.DeepClone();
        return o;
    }
}

/// Penyimpanan rekaman forensik per host (singleton).
public sealed class ForensicStore
{
    public static ForensicStore Instance { get; } = new();
    public const int MaxEvents = 500;

    private readonly List<ForensicEvent> _events = new();
    private readonly object _lock = new();
    private string _host = "";

    public event Action? Changed;

    /// <summary>
    /// Breakpoint tertahan: (scope tab, event). UI menampilkan dialog
    /// jeda dan me-resolve lewat InterceptRuleStore.BuildResolveScript.
    /// </summary>
    public event Action<string, ForensicEvent>? PendingBreakpoint;

    public IReadOnlyList<ForensicEvent> Events
    {
        get { lock (_lock) return _events.ToList(); }
    }

    public string Host
    {
        get { lock (_lock) return _host; }
    }

    public IReadOnlyList<ForensicEvent> NetEvents => Filter("net");
    public IReadOnlyList<ForensicEvent> WsEvents => Filter("ws");
    public IReadOnlyList<ForensicEvent> CryptoEvents => Filter("crypto");
    public IReadOnlyList<ForensicEvent> EmeEvents => Filter("eme");
    public IReadOnlyList<ForensicEvent> JwtEvents => Filter("jwt");
    public IReadOnlyList<ForensicEvent> M3u8Events => Filter("m3u8");

    private IReadOnlyList<ForensicEvent> Filter(string kind)
    {
        lock (_lock) return _events.Where(e => e.Kind == kind).ToList();
    }

    /// Endpoint API berbeda (host + path) beserta jumlah panggilannya.
    public Dictionary<string, int> ApiEndpoints
    {
        get
        {
            var map = new Dictionary<string, int>();
            foreach (var e in NetEvents)
            {
                if (!Uri.TryCreate(e.Url, UriKind.Absolute, out var uri) || string.IsNullOrEmpty(uri.Host)) continue;
                var key = uri.Host + uri.AbsolutePath;
                map[key] = map.TryGetValue(key, out var n) ? n + 1 : 1;
            }
            return map;
        }
    }

    public void SetHost(string url)
    {
        var host = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : "";
        lock (_lock)
        {
            if (host == _host) return;
            _host = host;
            _events.Clear();
        }
        Changed?.Invoke();
    }

    /// Rekam satu kejadian dari JSON perekam. Mengembalikan true bila
    /// JSON-nya memang kejadian forensik (mdmForensic: true).
    public bool RecordFromJson(string json, string scope = "")
    {
        try
        {
            var node = JsonNode.Parse(json) as JsonObject;
            if (node == null) return false;
            if (node["mdmForensic"]?.GetValue<bool>() != true) return false;
            Record(node, scope);
            return true;
        }
        catch
        {
            return false;
        }
    }

    /// Rekam satu kejadian dari JSON perekam (mdmEval: true).
    public bool TryCompleteEval(string json, out string id, out string result)
    {
        id = "";
        result = "";
        try
        {
            var node = JsonNode.Parse(json) as JsonObject;
            if (node == null) return false;
            if (node["mdmEval"]?.GetValue<bool>() != true) return false;
            id = node["id"]?.GetValue<string>() ?? "";
            result = node["result"]?.GetValue<string>() ?? "";
            return id.Length > 0;
        }
        catch
        {
            return false;
        }
    }

    public void Record(JsonObject json, string scope = "")
    {
        var ev = ForensicEvent.FromJson(json);
        lock (_lock)
        {
            _events.Add(ev);
            if (_events.Count > MaxEvents)
            {
                _events.RemoveRange(0, _events.Count - MaxEvents);
            }
        }
        Changed?.Invoke();
        if (ev.Kind == "breakpoint") PendingBreakpoint?.Invoke(scope, ev);
    }

    public void Clear()
    {
        lock (_lock) _events.Clear();
        Changed?.Invoke();
    }

    /// Perintah cURL untuk satu kejadian jaringan (metode + URL saja —
    /// header tidak direkam).
    public static string CurlFor(ForensicEvent e)
    {
        var m = string.IsNullOrEmpty(e.Method) ? "GET" : e.Method;
        return "curl -X " + m + " '" + e.Url.Replace("'", "'\\''") + "'";
    }

    /// Ekspor HAR 1.2 (hanya kejadian jaringan).
    public JsonObject ToHar()
    {
        var entries = new JsonArray();
        foreach (var e in NetEvents)
        {
            entries.Add(new JsonObject
            {
                ["startedDateTime"] = e.Time.ToString("o"),
                ["time"] = e.Ms < 0 ? 0 : e.Ms,
                ["request"] = new JsonObject
                {
                    ["method"] = string.IsNullOrEmpty(e.Method) ? "GET" : e.Method,
                    ["url"] = e.Url,
                    ["headers"] = new JsonArray(),
                    ["queryString"] = new JsonArray(),
                },
                ["response"] = new JsonObject
                {
                    ["status"] = e.Status < 0 ? 0 : e.Status,
                    ["statusText"] = "",
                    ["headers"] = new JsonArray(),
                    ["content"] = new JsonObject { ["size"] = -1, ["mimeType"] = "" },
                },
            });
        }
        return new JsonObject
        {
            ["log"] = new JsonObject
            {
                ["version"] = "1.2",
                ["creator"] = new JsonObject { ["name"] = "MDM", ["version"] = "0.7.0" },
                ["entries"] = entries,
            },
        };
    }

    public JsonObject ToJsonReport(string url, string title)
    {
        var events = new JsonArray();
        lock (_lock)
        {
            foreach (var e in _events) events.Add(e.ToJson());
        }
        var endpoints = new JsonObject();
        foreach (var kv in ApiEndpoints) endpoints[kv.Key] = kv.Value;
        return new JsonObject
        {
            ["page"] = new JsonObject { ["url"] = url, ["title"] = title, ["host"] = Host },
            ["exportedAt"] = DateTime.Now.ToString("o"),
            ["events"] = events,
            ["apiEndpoints"] = endpoints,
        };
    }

    public string ToHtmlReport(string url, string title)
    {
        var esc = (string? s) => System.Net.WebUtility.HtmlEncode(s);
        var buf = new StringBuilder();
        buf.Append("<!doctype html><meta charset=\"utf-8\">");
        buf.Append("<title>Laporan Forensik — ").Append(esc(title)).Append("</title>");
        buf.Append("<h1>Laporan Forensik</h1>");
        buf.Append("<p>").Append(esc(url)).Append("</p>");
        buf.Append("<h2>Rekaman (").Append(Events.Count).Append(")</h2>");
        buf.Append("<table border=\"1\" cellpadding=\"4\">");
        buf.Append("<tr><th>Waktu</th><th>Jenis</th><th>Detail</th></tr>");
        foreach (var e in Events)
        {
            var detail = e.Kind == "net"
                ? e.Method + " " + e.Status + " — " + e.Url + " (" + e.Ms + " ms)"
                : e.Kind + ": " + e.Summary + " — " + e.Url;
            buf.Append("<tr><td>").Append(e.Time.ToString("o")).Append("</td>")
                .Append("<td>").Append(e.Kind).Append("</td><td>").Append(esc(detail)).Append("</td></tr>");
        }
        buf.Append("</table>");
        return buf.ToString();
    }
}

/// Hasil pindai rahasia di teks skrip (heuristik — bisa false positive).
public sealed record SecretHit(string Pattern, string Masked, int Line);

public static class SecretScanner
{
    private static readonly (string Name, Regex Rx)[] Patterns =
    {
        ("AWS Access Key", new Regex(@"AKIA[0-9A-Z]{16}")),
        ("GitHub token", new Regex(@"ghp_[A-Za-z0-9]{36}")),
        ("OpenAI key", new Regex(@"sk-[A-Za-z0-9]{20,}")),
        ("Slack token", new Regex(@"xox[baprs]-[A-Za-z0-9-]{10,}")),
        ("Google API key", new Regex(@"AIza[0-9A-Za-z\-_]{35}")),
        ("Kunci privat", new Regex(@"-----BEGIN (?:RSA |EC )?PRIVATE KEY-----")),
        ("api_key / secret", new Regex(@"(?:api[_-]?key|secret|token)\s*[:=]\s*['""][A-Za-z0-9_\-]{8,}['""]")),
    };

    private static string MaskSecret(string value)
    {
        if (value.Length <= 8) return value[..2] + "…";
        return value[..6] + "…" + value[^2..];
    }

    /// Pindai [text] (isi file JS) dengan pola di atas.
    /// Mengembalikan maksimal 1 hit per pola per baris.
    public static List<SecretHit> ScanSecrets(string text)
    {
        var hits = new List<SecretHit>();
        var lines = text.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            foreach (var (name, rx) in Patterns)
            {
                var m = rx.Match(lines[i]);
                if (m.Success)
                {
                    hits.Add(new SecretHit(name, MaskSecret(m.Value), i + 1));
                }
            }
        }
        return hits;
    }
}

/// Snapshot storage halaman (hasil `storageSnapshotJs`).
public sealed class StorageSnapshot
{
    public Dictionary<string, string> Local { get; set; } = new();
    public Dictionary<string, string> Session { get; set; } = new();
    public string Cookies { get; set; } = "";

    public static StorageSnapshot FromJson(JsonObject json)
    {
        static Dictionary<string, string> Pairs(JsonNode? raw)
        {
            var out_ = new Dictionary<string, string>();
            if (raw is JsonArray arr)
            {
                foreach (var e in arr)
                {
                    if (e is JsonArray pair && pair.Count >= 2)
                    {
                        out_[pair[0]?.GetValue<string>() ?? ""] = pair[1]?.GetValue<string>() ?? "";
                    }
                }
            }
            return out_;
        }
        return new StorageSnapshot
        {
            Local = Pairs(json["local"]),
            Session = Pairs(json["session"]),
            Cookies = json["cookies"]?.GetValue<string>() ?? "",
        };
    }
}

/// <summary>
/// Diff dua rekaman (baseline vs saat ini): apa yang muncul dan hilang —
/// endpoint, token, nama cookie, operasi kripto (port iOS ForensicDiff.compute).
/// Batas jujur: nama cookie hanya dari header Cookie eksplisit halaman +
/// set-cookie yang terbaca — cookie HttpOnly/otomatis tidak terlihat dari JS.
/// </summary>
public sealed record ForensicDiff(
    List<string> EndpointsAdded,
    List<string> EndpointsRemoved,
    List<string> TokensAdded,
    List<string> CookiesAdded,
    List<string> HmacAdded)
{
    public bool IsEmpty => EndpointsAdded.Count == 0 && EndpointsRemoved.Count == 0
        && TokensAdded.Count == 0 && CookiesAdded.Count == 0 && HmacAdded.Count == 0;

    public static ForensicDiff Compute(IReadOnlyList<ForensicEvent> baseline, IReadOnlyList<ForensicEvent> current)
    {
        static HashSet<string> Endpoints(IReadOnlyList<ForensicEvent> events)
        {
            var set = new HashSet<string>();
            foreach (var e in events)
            {
                if (e.Kind != "net") continue;
                try
                {
                    var uri = new Uri(e.Url);
                    set.Add((e.Method.Length > 0 ? e.Method.ToUpperInvariant() : "GET") + " " + uri.Host + uri.AbsolutePath);
                }
                catch { }
            }
            return set;
        }
        static HashSet<string> Tokens(IReadOnlyList<ForensicEvent> events)
        {
            var set = new HashSet<string>();
            foreach (var e in events)
            {
                if (e.Kind != "jwt") continue;
                var token = e.Detail["token"]?.GetValue<string>() ?? "";
                if (token.Length > 0) set.Add("jwt: " + token);
            }
            return set;
        }
        static HashSet<string> Cookies(IReadOnlyList<ForensicEvent> events)
        {
            var set = new HashSet<string>();
            foreach (var e in events)
            {
                if (e.Kind != "net") continue;
                if (e.Detail["cookieNames"] is JsonArray cn)
                    foreach (var n in cn) set.Add(n?.GetValue<string>() ?? "");
                if (e.Detail["setCookieNames"] is JsonArray sc)
                    foreach (var n in sc) set.Add(n?.GetValue<string>() ?? "");
            }
            set.Remove("");
            return set;
        }
        static HashSet<string> Hmacs(IReadOnlyList<ForensicEvent> events)
        {
            var set = new HashSet<string>();
            foreach (var e in events)
            {
                if (e.Kind != "crypto") continue;
                set.Add((e.Detail["op"]?.GetValue<string>() ?? "") + " " + (e.Detail["alg"]?.GetValue<string>() ?? ""));
            }
            set.Remove(" ");
            return set;
        }
        var bE = Endpoints(baseline); var cE = Endpoints(current);
        var bT = Tokens(baseline); var cT = Tokens(current);
        var bC = Cookies(baseline); var cC = Cookies(current);
        var bH = Hmacs(baseline); var cH = Hmacs(current);
        return new ForensicDiff(
            cE.Except(bE).OrderBy(x => x).ToList(),
            bE.Except(cE).OrderBy(x => x).ToList(),
            cT.Except(bT).OrderBy(x => x).ToList(),
            cC.Except(bC).OrderBy(x => x).ToList(),
            cH.Except(bH).OrderBy(x => x).ToList());
    }
}

/// <summary>
/// Laporan DRM (port iOS DrmReportBuilder — versi HTML, bukan PDF):
/// ringkasan event EME, sistem kunci, request lisensi, diagnosis.
/// Batas jujur: KID/PSSH tidak direkam (perekam tidak mem-parse initData)
/// — laporan berisi apa yang terekam: event, keySystem, initDataType.
/// </summary>
public static class DrmReport
{
    public static string BuildHtml(string host, IReadOnlyList<ForensicEvent> events)
    {
        var eme = events.Where(e => e.Kind == "eme").ToList();
        var systems = eme.Select(e => e.Detail["keySystem"]?.GetValue<string>() ?? "")
            .Where(s => s.Length > 0).Distinct().OrderBy(s => s).ToList();
        var initTypes = eme.Select(e => e.Detail["initDataType"]?.GetValue<string>() ?? "")
            .Where(s => s.Length > 0).Distinct().OrderBy(s => s).ToList();
        var licReqs = events.Count(e => e.Kind == "net"
            && e.Url.Contains("license", StringComparison.OrdinalIgnoreCase));
        var diag = new List<string>();
        if (eme.Count == 0)
            diag.Add("INFO: Tidak ada event DRM — halaman ini tidak memakai EME/Widevine selama direkam.");
        if (systems.Count > 0)
            diag.Add("INFO: Sistem kunci terdeteksi: " + string.Join(", ", systems) + ".");
        if (licReqs > 0)
            diag.Add("INFO: " + licReqs + " request ke URL lisensi terdeteksi.");
        if (eme.Count > 0 && systems.Count == 0)
            diag.Add("PERINGATAN: Ada event encrypted tapi keySystem tidak terekam.");
        static string Esc(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        var sb = new System.Text.StringBuilder();
        sb.Append("<!doctype html><html><head><meta charset=utf-8><title>Laporan DRM — ").Append(Esc(host)).Append("</title></head><body>");
        sb.Append("<h1>Laporan DRM — ").Append(Esc(host)).Append("</h1>");
        sb.Append("<p>Diekspor ").Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm")).Append(" · Mister Download Manager</p>");
        sb.Append("<h2>Diagnosis</h2><ul>");
        foreach (var d in diag) sb.Append("<li>").Append(Esc(d)).Append("</li>");
        sb.Append("</ul><h2>Ringkasan</h2><p>Event DRM: ").Append(eme.Count)
            .Append(" · request lisensi: ").Append(licReqs)
            .Append(" · sistem: ").Append(systems.Count > 0 ? Esc(string.Join(", ", systems)) : "—").Append("</p>");
        if (initTypes.Count > 0)
            sb.Append("<p>initDataType: ").Append(Esc(string.Join(", ", initTypes))).Append("</p>");
        sb.Append("<h2>Event DRM (").Append(eme.Count).Append(")</h2>");
        foreach (var e in eme.OrderBy(e => e.Time))
            sb.Append("<p>").Append(e.Time.ToString("HH:mm:ss")).Append(" · ").Append(Esc(e.Summary)).Append("</p>");
        sb.Append("</body></html>");
        return sb.ToString();
    }
}

/// Bandingkan dua snapshot: kunci yang bertambah / hilang / berubah.
public static class StorageDiff
{
    public static (List<string> Added, List<string> Removed, List<string> Changed) Diff(
        StorageSnapshot oldSnap, StorageSnapshot newSnap)
    {
        var added = new List<string>();
        var removed = new List<string>();
        var changed = new List<string>();
        foreach (var e in newSnap.Local)
        {
            if (!oldSnap.Local.ContainsKey(e.Key)) added.Add("local:" + e.Key);
            else if (oldSnap.Local[e.Key] != e.Value) changed.Add("local:" + e.Key);
        }
        foreach (var k in oldSnap.Local.Keys)
        {
            if (!newSnap.Local.ContainsKey(k)) removed.Add("local:" + k);
        }
        foreach (var e in newSnap.Session)
        {
            if (!oldSnap.Session.ContainsKey(e.Key)) added.Add("session:" + e.Key);
            else if (oldSnap.Session[e.Key] != e.Value) changed.Add("session:" + e.Key);
        }
        foreach (var k in oldSnap.Session.Keys)
        {
            if (!newSnap.Session.ContainsKey(k)) removed.Add("session:" + k);
        }
        return (added, removed, changed);
    }
}
