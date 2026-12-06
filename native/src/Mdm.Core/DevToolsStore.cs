using System.Text.Json;

namespace Mdm.Core;

/// <summary>Entri network DevTools (port iOS DevNetworkEntry).</summary>
public sealed record DevNetworkEntry(
    DateTime Time,
    string Method,
    string Url,
    int Status,
    long DurationMs,
    string Source,
    Dictionary<string, string> RequestHeaders,
    string RequestBody,
    Dictionary<string, string> ResponseHeaders,
    string ResponseBody,
    string MimeType);

/// <summary>Elemen hasil tap-to-inspect (port iOS DevElementInfo).</summary>
public sealed record DevElementInfo(
    string Tag,
    string Id,
    string Classes,
    string Text,
    string Html,
    string Rect,
    Dictionary<string, string> Style);

/// <summary>Entri resource timing (port iOS DevResourceEntry).</summary>
public sealed record DevResourceEntry(string Name, string Type, long Duration, long Size, long Start);

/// <summary>Dump storage halaman (port iOS fetchStorageDump).</summary>
public sealed record DevStorageDump(string Cookie, Dictionary<string, string> Local, Dictionary<string, string> Session);

/// <summary>
/// Store DevTools per tab (port iOS BrowserSession console/network/
/// inspectedElement, Batch C): menerima pesan JSON dari devtools-bridge.js
/// lewat channel MdmDevTools. Console dialirkan ke DevToolsLog (dipakai
/// juga alat agen get_console_logs); network disimpan di sini (cap 100/tab).
/// </summary>
public sealed class DevToolsStore
{
    public static DevToolsStore Instance { get; } = new();

    public event Action<string>? Changed;

    private readonly object _lock = new();
    private readonly Dictionary<string, List<DevNetworkEntry>> _network = new();
    private readonly Dictionary<string, DevElementInfo> _inspected = new();
    private readonly Dictionary<string, List<DevResourceEntry>> _resources = new();
    private readonly Dictionary<string, DevStorageDump> _storage = new();
    private readonly Dictionary<string, string> _pageInfo = new();

    /// <summary>Terima satu pesan JSON dari bridge ({kind: ...}).</summary>
    public void RecordFromJson(string tabId, string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object) return;
            var kind = root.TryGetProperty("kind", out var k) ? k.GetString() ?? "" : "";
            switch (kind)
            {
                case "console":
                    DevToolsLog.Record(tabId,
                        root.TryGetProperty("level", out var lv) ? lv.GetString() ?? "log" : "log",
                        root.TryGetProperty("text", out var tx) ? tx.GetString() ?? "" : "");
                    break;
                case "network":
                    var entry = new DevNetworkEntry(
                        DateTime.Now,
                        GetStr(root, "method", "GET"),
                        GetStr(root, "url", ""),
                        GetInt(root, "status"),
                        GetLong(root, "duration"),
                        "fetch/xhr",
                        GetDict(root, "reqHeaders"),
                        GetStr(root, "reqBody", ""),
                        GetDict(root, "resHeaders"),
                        GetStr(root, "resBody", ""),
                        GetStr(root, "mime", ""));
                    lock (_lock)
                    {
                        if (!_network.TryGetValue(tabId, out var list))
                        {
                            list = new List<DevNetworkEntry>();
                            _network[tabId] = list;
                        }
                        list.Add(entry);
                        while (list.Count > 100) list.RemoveAt(0);
                    }
                    break;
                case "inspect":
                    var el = new DevElementInfo(
                        GetStr(root, "tag", ""),
                        GetStr(root, "id", ""),
                        GetStr(root, "classes", ""),
                        GetStr(root, "text", ""),
                        GetStr(root, "html", ""),
                        GetStr(root, "rect", ""),
                        GetDict(root, "style"));
                    lock (_lock) _inspected[tabId] = el;
                    break;
                default:
                    return;
            }
            Changed?.Invoke(tabId);
        }
        catch
        {
            // Pesan rusak — abaikan.
        }
    }

    public IReadOnlyList<DevNetworkEntry> Network(string tabId)
    {
        lock (_lock)
            return _network.TryGetValue(tabId, out var list) ? list.ToList() : Array.Empty<DevNetworkEntry>();
    }

    public DevElementInfo? Inspected(string tabId)
    {
        lock (_lock)
            return _inspected.TryGetValue(tabId, out var el) ? el : null;
    }

    public void SetResources(string tabId, List<DevResourceEntry> entries)
    {
        lock (_lock) _resources[tabId] = entries;
        Changed?.Invoke(tabId);
    }

    public IReadOnlyList<DevResourceEntry> Resources(string tabId)
    {
        lock (_lock)
            return _resources.TryGetValue(tabId, out var list) ? list.ToList() : Array.Empty<DevResourceEntry>();
    }

    public void SetStorage(string tabId, DevStorageDump dump)
    {
        lock (_lock) _storage[tabId] = dump;
        Changed?.Invoke(tabId);
    }

    public DevStorageDump? Storage(string tabId)
    {
        lock (_lock)
            return _storage.TryGetValue(tabId, out var d) ? d : null;
    }

    public void SetPageInfo(string tabId, string json)
    {
        lock (_lock) _pageInfo[tabId] = json;
        Changed?.Invoke(tabId);
    }

    public string? PageInfo(string tabId)
    {
        lock (_lock)
            return _pageInfo.TryGetValue(tabId, out var j) ? j : null;
    }

    public void ClearTab(string tabId)
    {
        lock (_lock)
        {
            _network.Remove(tabId);
            _inspected.Remove(tabId);
            _resources.Remove(tabId);
            _storage.Remove(tabId);
            _pageInfo.Remove(tabId);
        }
        DevToolsLog.Clear(tabId);
        Changed?.Invoke(tabId);
    }

    private static string GetStr(JsonElement root, string name, string fallback) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String
            ? v.GetString() ?? fallback : fallback;

    private static int GetInt(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetInt32() : 0;

    private static long GetLong(JsonElement root, string name) =>
        root.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number
            ? v.GetInt64() : 0;

    private static Dictionary<string, string> GetDict(JsonElement root, string name)
    {
        var dict = new Dictionary<string, string>();
        if (!root.TryGetProperty(name, out var v) || v.ValueKind != JsonValueKind.Object) return dict;
        foreach (var prop in v.EnumerateObject())
            dict[prop.Name] = prop.Value.ValueKind == JsonValueKind.String
                ? prop.Value.GetString() ?? ""
                : prop.Value.ToString();
        return dict;
    }

    /// <summary>Parse hasil devtools-resources.js (JSON array) jadi entri.</summary>
    public static List<DevResourceEntry> ParseResources(string json)
    {
        var list = new List<DevResourceEntry>();
        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return list;
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                list.Add(new DevResourceEntry(
                    GetStr(el, "name", ""),
                    GetStr(el, "type", ""),
                    GetLong(el, "duration"),
                    GetLong(el, "size"),
                    GetLong(el, "start")));
            }
        }
        catch { }
        return list;
    }

    /// <summary>Parse hasil devtools-storage.js ({cookie, local, session}) jadi dump.</summary>
    public static DevStorageDump ParseStorage(string json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            return new DevStorageDump(
                GetStr(root, "cookie", ""),
                GetDict(root, "local"),
                GetDict(root, "session"));
        }
        catch
        {
            return new DevStorageDump("", new Dictionary<string, string>(), new Dictionary<string, string>());
        }
    }
}
