using System.Text.Json;
using System.Text.Json.Nodes;

namespace Mdm.Core;

/// <summary>
/// Ekstensi Chrome di app desktop (Batch F v0.7.0, port iOS v1.2.0
/// Sources/Native/NativeExtensions.swift).
///
/// Cara pasang dari Chrome Web Store: app menyimpan ID ekstensi (32 huruf a-p);
/// Chromium sendiri yang mengunduh + memasangnya di latar belakang lewat
/// mekanisme "External Extensions" (file JSON per ID di folder profil) dan
/// menjaganya tetap terbaru — aktif di luncuran berikutnya, sama seperti iOS.
/// "Load unpacked": Linux langsung jalan lewat CefGlue LoadExtension;
/// Windows tidak punya API LoadExtension di CefSharp 156, jadi folder yang
/// dipilih disimpan di pengaturan dan dimuat saat start lewat flag
/// --load-extension (aktif luncuran berikutnya).
/// </summary>
public static class ChromeExtensions
{
    /// <summary>Endpoint update Web Store (dipakai file External Extensions).</summary>
    public const string ExternalUpdateUrl = "https://clients2.google.com/service/update2/crx";

    public sealed record ExtensionInfo(
        string Id, string Name, string Version, string Description,
        string Source, bool FromWebStore);

    /// <summary>
    /// Terima URL toko lengkap atau ID mentah; kembalikan ID 32 huruf (a-p) atau null.
    /// (Port iOS parseWebStoreID.)
    /// </summary>
    public static string? ParseWebStoreId(string text)
    {
        var trimmed = text.Trim();
        string candidate;
        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri)
            && uri.Segments.Length > 0)
        {
            var last = uri.Segments[^1].Trim('/');
            candidate = string.IsNullOrEmpty(last) ? trimmed : last;
        }
        else candidate = trimmed;
        if (candidate.Length != 32) return null;
        return candidate.All(c => c is >= 'a' and <= 'p') ? candidate : null;
    }

    /// <summary>Folder "External Extensions" di dalam folder profil CEF.</summary>
    public static string ExternalExtensionsDir(string profileDir) =>
        Path.Combine(profileDir, "External Extensions");

    /// <summary>Tulis file &lt;id&gt;.json supaya Chromium mengunduh + memasang ID itu.</summary>
    public static void WriteExternalExtension(string profileDir, string id)
    {
        var dir = ExternalExtensionsDir(profileDir);
        Directory.CreateDirectory(dir);
        var json = JsonSerializer.Serialize(new { external_update_url = ExternalUpdateUrl });
        File.WriteAllText(Path.Combine(dir, id + ".json"), json);
    }

    /// <summary>Hapus file External Extensions untuk ID itu (berlaku luncuran berikut).</summary>
    public static bool RemoveExternalExtension(string profileDir, string id)
    {
        var path = Path.Combine(ExternalExtensionsDir(profileDir), id + ".json");
        if (!File.Exists(path)) return false;
        File.Delete(path);
        return true;
    }

    /// <summary>ID Web Store yang sudah dikonfigurasi (file JSON-nya ada).</summary>
    public static List<string> ConfiguredWebStoreIds(string profileDir)
    {
        var dir = ExternalExtensionsDir(profileDir);
        if (!Directory.Exists(dir)) return new();
        return Directory.GetFiles(dir, "*.json")
            .Select(f => Path.GetFileNameWithoutExtension(f))
            .Where(id => ParseWebStoreId(id) != null)
            .OrderBy(id => id)
            .ToList();
    }

    /// <summary>
    /// Daftar ekstensi yang terpasang di profil: baca folder Extensions/&lt;id&gt;/&lt;versi&gt;/manifest.json.
    /// IsEnabled dibaca dari Preferences (extensions.settings.&lt;id&gt;.state: 1 aktif, 0 nonaktif)
    /// bila file Preferences ada; kalau tidak ada, dianggap aktif.
    /// </summary>
    public static List<ExtensionInfo> ListInstalled(string profileDir)
    {
        var result = new List<ExtensionInfo>();
        var extDir = Path.Combine(profileDir, "Extensions");
        if (!Directory.Exists(extDir)) return result;
        var states = ReadExtensionStates(profileDir);
        var webStoreIds = ConfiguredWebStoreIds(profileDir).ToHashSet(StringComparer.Ordinal);
        foreach (var idDir in Directory.GetDirectories(extDir))
        {
            var id = Path.GetFileName(idDir);
            var versions = Directory.GetDirectories(idDir)
                .OrderByDescending(v => v, StringComparer.Ordinal).ToList();
            if (versions.Count == 0) continue;
            var manifestPath = Path.Combine(versions[0], "manifest.json");
            if (!File.Exists(manifestPath)) continue;
            try
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
                var root = doc.RootElement;
                var name = root.TryGetProperty("name", out var n) && n.ValueKind == JsonValueKind.String
                    ? n.GetString() ?? id : id;
                // Nama bisa berupa __MSG_xxx__ (i18n) — tampilkan ID saja kalau begitu.
                if (name.StartsWith("__MSG_", StringComparison.Ordinal)) name = id;
                var version = root.TryGetProperty("version", out var v) && v.ValueKind == JsonValueKind.String
                    ? v.GetString() ?? "" : "";
                var desc = root.TryGetProperty("description", out var d) && d.ValueKind == JsonValueKind.String
                    ? d.GetString() ?? "" : "";
                if (desc.StartsWith("__MSG_", StringComparison.Ordinal)) desc = "";
                var enabled = !states.TryGetValue(id, out var st) || st;
                result.Add(new ExtensionInfo(id, name, version, desc,
                    webStoreIds.Contains(id) ? "Chrome Web Store" : "Load unpacked", webStoreIds.Contains(id)));
            }
            catch { /* manifest rusak — lewati */ }
        }
        return result.OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Baca state aktif/nonaktif tiap ekstensi dari file Preferences profil.</summary>
    public static Dictionary<string, bool> ReadExtensionStates(string profileDir)
    {
        var states = new Dictionary<string, bool>(StringComparer.Ordinal);
        var prefPath = Path.Combine(profileDir, "Preferences");
        if (!File.Exists(prefPath)) return states;
        try
        {
            using var doc = JsonDocument.Parse(File.ReadAllText(prefPath));
            if (!doc.RootElement.TryGetProperty("extensions", out var ext)) return states;
            if (!ext.TryGetProperty("settings", out var settings)) return states;
            foreach (var prop in settings.EnumerateObject())
            {
                if (prop.Value.TryGetProperty("state", out var st)
                    && st.ValueKind == JsonValueKind.Number)
                    states[prop.Name] = st.GetInt32() == 1;
            }
        }
        catch { /* Preferences rusak/tidak lengkap — abaikan */ }
        return states;
    }

    /// <summary>Hapus folder ekstensi terpasang (dipakai uninstall; berlaku luncuran berikut di Windows).</summary>
    public static bool DeleteInstalledDir(string profileDir, string id)
    {
        var dir = Path.Combine(profileDir, "Extensions", id);
        if (!Directory.Exists(dir)) return false;
        Directory.Delete(dir, recursive: true);
        return true;
    }
}
