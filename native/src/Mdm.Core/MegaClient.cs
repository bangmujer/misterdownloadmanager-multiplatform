using System.Text;
using System.Text.Json;

namespace Mdm.Core;

/// <summary>Link file publik MEGA: node id + kunci 32 byte.</summary>
public sealed class MegaLink
{
    public MegaLink(string nodeId, byte[] key) { NodeId = nodeId; Key = key; }
    public string NodeId { get; }
    public byte[] Key { get; }
}

public sealed class MegaFileInfo
{
    public MegaFileInfo(string name, long size, string downloadUrl)
    { Name = name; Size = size; DownloadUrl = downloadUrl; }
    public string Name { get; }
    public long Size { get; }
    public string DownloadUrl { get; }
}

/// <summary>Satu file di dalam folder publik MEGA.</summary>
public sealed class MegaFolderNode
{
    public MegaFolderNode(string handle, string name, string path, long size, byte[] aesKey, byte[] nonce, string rootHandle)
    {
        Handle = handle; Name = name; Path = path; Size = size;
        AesKey = aesKey; Nonce = nonce; RootHandle = rootHandle;
    }
    public string Handle { get; }
    public string Name { get; }
    public string Path { get; }
    public long Size { get; }
    public byte[] AesKey { get; }
    public byte[] Nonce { get; }
    public string RootHandle { get; }

    /// <summary>Kunci 32 byte bentuk merged (supaya jalur dekripsi biasa bisa dipakai).</summary>
    public byte[] MergedKey
    {
        get
        {
            var unmerged = new byte[32];
            Array.Copy(AesKey, 0, unmerged, 0, 16);
            Array.Copy(Nonce, 0, unmerged, 16, 8);
            return MegaCrypto.MergeKey(unmerged);
        }
    }
}

/// <summary>
/// Klien MEGA (port Dart mega_client.dart): API publik g.api.mega.co.nz,
/// tanpa akun. File: POST {"a":"g","g":1,"ssl":2,"p":node} → link unduhan
/// sementara + atribut terenkripsi (nama asli). Folder: POST {"a":"f",
/// "c":1,"r":1} lalu buka share-key (ECB) + atribut (CBC) tiap node.
/// </summary>
public static class MegaClient
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(30) };
    private const string ApiHost = "g.api.mega.co.nz";

    public static MegaLink? ParseLink(Uri uri)
    {
        string? id = null;
        string? keyStr = null;
        var frag = uri.Fragment.TrimStart('#');
        if (frag.Length > 0)
        {
            if (frag.StartsWith('!'))
            {
                // Gaya lama: #!&lt;id&gt;!&lt;key&gt;
                var parts = frag[1..].Split('!');
                if (parts.Length >= 2) { id = parts[0]; keyStr = parts[1]; }
            }
            else if (uri.Segments.Length >= 2 && uri.Segments[1].Trim('/') == "file")
            {
                // Gaya baru: /file/&lt;id&gt;#&lt;key&gt;
                id = uri.Segments[2].Trim('/');
                keyStr = frag;
            }
        }
        if (id == null || string.IsNullOrEmpty(keyStr)) return null;
        try
        {
            var key = MegaCrypto.Base64UrlDecode(keyStr);
            if (key.Length != 32) return null;
            return new MegaLink(id, key);
        }
        catch
        {
            return null;
        }
    }

    public static (string Handle, byte[] Key)? ParseFolderLink(Uri uri)
    {
        var segs = uri.Segments.Select(s => s.Trim('/')).Where(s => s.Length > 0).ToArray();
        if (segs.Length < 2 || segs[0] != "folder") return null;
        var frag = uri.Fragment.TrimStart('#');
        if (frag.Length == 0) return null;
        try
        {
            var key = MegaCrypto.Base64UrlDecode(frag);
            if (key.Length != 16) return null;
            return (segs[1], key);
        }
        catch
        {
            return null;
        }
    }

    /// <summary>Minta link unduhan sementara + atribut terenkripsi, lalu buka namanya.</summary>
    public static async Task<MegaFileInfo> FileInfoAsync(MegaLink link, CancellationToken token = default)
    {
        var body = "[{\"a\":\"g\",\"g\":1,\"ssl\":2,\"p\":\"" + link.NodeId + "\"}]";
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://g.api.mega.co.nz/cs?id=0")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        using var resp = await Http.SendAsync(req, token);
        var text = await resp.Content.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(text);
        var root = doc.RootElement;
        if (root.TryGetProperty("e", out var eEl))
            throw new InvalidOperationException($"MEGA error {eEl.GetRawText()}");
        var dl = root.TryGetProperty("g", out var gEl) ? gEl.GetString() : null;
        if (string.IsNullOrEmpty(dl))
            throw new InvalidOperationException("MEGA tidak memberi link unduhan (link mati / privat?)");
        var size = root.TryGetProperty("s", out var sEl) && sEl.TryGetInt64(out var s) ? s : 0;
        var name = "mega-file";
        if (root.TryGetProperty("at", out var atEl) && atEl.GetString() is { Length: > 0 } at)
        {
            try { name = MegaCrypto.DecryptAttrs(at, MegaCrypto.UnmergeKey(link.Key)[..16]) ?? name; } catch { }
        }
        return new MegaFileInfo(name, size, dl);
    }

    /// <summary>Dekripsi file yang sudah diunduh (.enc) ke bentuk akhirnya.</summary>
    public static Task DecryptFileAsync(string encryptedPath, string outputPath, byte[] key32, IProgress<long>? progress = null, CancellationToken token = default)
        => MegaCrypto.DecryptFileAsync(encryptedPath, outputPath, key32, progress, token);

    private static List<byte[]> NodeKeyCandidates(
        string keyField,
        Dictionary<string, byte[]> shareKeys,
        List<string> orderedHandles)
    {
        var outp = new List<byte[]>();
        var seen = new HashSet<string>();
        void Add(byte[] k)
        {
            var s = Convert.ToBase64String(k);
            if (seen.Add(s)) outp.Add(k);
        }
        var entries = new List<(string H, string B64)>();
        foreach (var part in keyField.Split('/'))
        {
            var kv = part.Split(':');
            if (kv.Length == 2) entries.Add((kv[0], kv[1]));
        }
        foreach (var (h, b64) in entries)
        {
            if (!shareKeys.TryGetValue(h, out var share)) continue;
            try
            {
                var decoded = MegaCrypto.Base64UrlDecode(b64);
                if (decoded.Length != 16 && decoded.Length != 32) continue;
                Add(MegaCrypto.EcbDecrypt(share, decoded));
            }
            catch { }
        }
        foreach (var (_, b64) in entries)
        {
            try
            {
                var decoded = MegaCrypto.Base64UrlDecode(b64);
                if (decoded.Length != 16 && decoded.Length != 32) continue;
                foreach (var h in orderedHandles)
                {
                    if (!shareKeys.TryGetValue(h, out var share)) continue;
                    try { Add(MegaCrypto.EcbDecrypt(share, decoded)); } catch { }
                }
            }
            catch { }
        }
        return outp;
    }

    private static string? TryNodeName(
        string keyField, string attr, Dictionary<string, byte[]> shareKeys, List<string> orderedHandles, int wantBytes)
    {
        foreach (var plain in NodeKeyCandidates(keyField, shareKeys, orderedHandles))
        {
            if (plain.Length != wantBytes) continue;
            var name = MegaCrypto.DecryptAttrs(attr, plain);
            if (name != null) return name;
        }
        return null;
    }

    private static (byte[] AesKey, byte[] Nonce, string Name)? TryFileKey(
        string keyField, string attr, Dictionary<string, byte[]> shareKeys, List<string> orderedHandles)
    {
        foreach (var plain in NodeKeyCandidates(keyField, shareKeys, orderedHandles))
        {
            if (plain.Length != 32) continue;
            var unmerged = MegaCrypto.UnmergeKey(plain);
            var aesKey = unmerged[..16];
            var name = MegaCrypto.DecryptAttrs(attr, aesKey);
            if (name != null) return (aesKey, unmerged[16..24], name);
        }
        return null;
    }

    /// <summary>Daftar file di folder publik MEGA (POST {"a":"f","c":1,"r":1}).</summary>
    public static async Task<List<MegaFolderNode>> FolderFilesAsync(string handle, byte[] rootKey, CancellationToken token = default)
    {
        var id = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 1_000_000_000;
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://{ApiHost}/cs?id={id}&n={handle}")
        {
            Content = new StringContent("""[{"a":"f","c":1,"r":1}]""", Encoding.UTF8, "application/json"),
        };
        using var resp = await Http.SendAsync(req, token);
        var text = await resp.Content.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(text);
        var list = doc.RootElement;
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new InvalidOperationException("MEGA tidak memberi daftar folder.");
        var first = list[0];
        if (first.ValueKind == JsonValueKind.Number)
            throw new InvalidOperationException($"MEGA menolak (kode {first.GetRawText()}).");
        var rawNodes = first.TryGetProperty("f", out var fEl) && fEl.ValueKind == JsonValueKind.Array
            ? fEl.EnumerateArray().Select(e => AsMap(e)).ToList()
            : new List<Dictionary<string, JsonElement>>();

        var shareKeys = new Dictionary<string, byte[]> { [handle] = rootKey };
        if (first.TryGetProperty("ok", out var okEl) && okEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var entry in okEl.EnumerateArray())
            {
                var m = AsMap(entry);
                if (!m.TryGetValue("h", out var hEl) || !m.TryGetValue("k", out var kEl)) continue;
                try
                {
                    var decoded = MegaCrypto.Base64UrlDecode(kEl.GetString() ?? "");
                    if (decoded.Length != 16) continue;
                    shareKeys[hEl.GetString()!] = MegaCrypto.EcbDecrypt(rootKey, decoded);
                }
                catch { }
            }
        }
        foreach (var m in rawNodes)
        {
            if (!m.TryGetValue("h", out var hEl) || !m.TryGetValue("sk", out var skEl)) continue;
            try
            {
                var decoded = MegaCrypto.Base64UrlDecode(skEl.GetString() ?? "");
                if (decoded.Length != 16) continue;
                shareKeys[hEl.GetString()!] = MegaCrypto.EcbDecrypt(rootKey, decoded);
            }
            catch { }
        }
        var orderedHandles = shareKeys.Keys.ToList();
        orderedHandles.Sort(StringComparer.Ordinal);
        orderedHandles.Remove(handle);
        orderedHandles.Insert(0, handle);

        var rawList = rawNodes.Where(m =>
            m.ContainsKey("h") && m.ContainsKey("t") && m.ContainsKey("a")).ToList();
        var parentOf = rawList.ToDictionary(
            m => m["h"].GetString()!,
            m => m.TryGetValue("p", out var pEl) ? pEl.GetString() : null);
        var folderNames = new Dictionary<string, string>();
        foreach (var m in rawList)
        {
            if (!m.TryGetValue("t", out var tEl) || tEl.GetInt32() != 1) continue;
            if (!m.TryGetValue("k", out var kEl)) continue;
            var name = TryNodeName(kEl.GetString() ?? "", m["a"].GetString() ?? "", shareKeys, orderedHandles, 16);
            if (name != null) folderNames[m["h"].GetString()!] = name;
        }
        var files = new List<MegaFolderNode>();
        foreach (var m in rawList)
        {
            if (!m.TryGetValue("t", out var tEl) || tEl.GetInt32() != 0) continue;
            if (!m.TryGetValue("k", out var kEl)) continue;
            var found = TryFileKey(kEl.GetString() ?? "", m["a"].GetString() ?? "", shareKeys, orderedHandles);
            if (found == null) continue;
            var (aesKey, nonce, name) = found.Value;
            var parts = new List<string> { name };
            var p = parentOf.TryGetValue(m["h"].GetString()!, out var par) ? par : null;
            var guard = 0;
            while (p != null && folderNames.TryGetValue(p, out var folderName) && guard < 20)
            {
                parts.Insert(0, folderName);
                p = parentOf.TryGetValue(p, out var par2) ? par2 : null;
                guard++;
            }
            var size = m.TryGetValue("s", out var sEl) && sEl.TryGetInt64(out var sv) ? sv : 0;
            files.Add(new MegaFolderNode(m["h"].GetString()!, name, string.Join("/", parts), size, aesKey, nonce, handle));
        }
        files.Sort((a, b) => string.Compare(a.Path, b.Path, StringComparison.OrdinalIgnoreCase));
        return files;
    }

    /// <summary>Link unduhan langsung untuk satu file di folder publik.</summary>
    public static async Task<string> FolderFileUrlAsync(MegaFolderNode node, CancellationToken token = default)
    {
        var id = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() % 1_000_000_000;
        var body = "[{\"a\":\"g\",\"g\":1,\"ssl\":2,\"n\":\"" + node.Handle + "\"}]";
        using var req = new HttpRequestMessage(HttpMethod.Post, $"https://{ApiHost}/cs?id={id}&n={node.RootHandle}")
        {
            Content = new StringContent(body, Encoding.UTF8, "application/json"),
        };
        using var resp = await Http.SendAsync(req, token);
        var text = await resp.Content.ReadAsStringAsync(token);
        using var doc = JsonDocument.Parse(text);
        var list = doc.RootElement;
        if (list.ValueKind != JsonValueKind.Array || list.GetArrayLength() == 0)
            throw new InvalidOperationException("MEGA tidak memberi link unduhan.");
        var first = list[0];
        if (first.ValueKind == JsonValueKind.Number)
            throw new InvalidOperationException($"MEGA menolak (kode {first.GetRawText()}).");
        var dl = first.TryGetProperty("g", out var gEl) ? gEl.GetString() : null;
        if (string.IsNullOrEmpty(dl))
            throw new InvalidOperationException("MEGA tidak memberi link unduhan.");
        return dl;
    }

    private static Dictionary<string, JsonElement> AsMap(JsonElement el)
    {
        var map = new Dictionary<string, JsonElement>();
        if (el.ValueKind != JsonValueKind.Object) return map;
        foreach (var prop in el.EnumerateObject()) map[prop.Name] = prop.Value;
        return map;
    }
}
