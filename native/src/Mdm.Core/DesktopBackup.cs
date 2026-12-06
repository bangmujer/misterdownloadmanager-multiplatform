using System.Text;
using System.Text.Json;

namespace Mdm.Core;

/// <summary>Tab untuk mdm-browser-tabs.json (bukan tab incognito / halaman awal).</summary>
public sealed record BackupTab(string Id, string Title, string Url, string? GroupId);

public sealed class RestoreApplySummary
{
    public int JsonRestored { get; set; }
    public int DownloadsRestored { get; set; }
    public int LoginsRestored { get; set; }
    public int SecretsRestored { get; set; }
    public bool HadVault { get; set; }
    public List<BackupTab> RestoredTabs { get; set; } = new();
}

/// <summary>
/// Kolektor + penerap backup untuk desktop (Windows/Linux).
/// Nama di dalam tar (format yang disepakati, sama dengan iOS v1.1.22):
/// manifest.json, mdm-state.json, mdm-browser-settings.json,
/// mdm-browser-history.json, mdm-reading-list.json, mdm-logins.json
/// (tanpa kata sandi), mdm-browser-tabs.json, mdm-ai-chats.json,
/// mdm-api-requests.json, mdm-intercept-rules.json, vault.json,
/// Downloads/... — pemetaan ke file lokal:
/// mdm-browser-settings.json → mdm_settings.json (rahasia dibersihkan,
/// masuk vault), mdm-ai-chats.json → mdm_ai_sessions.json, sisanya
/// verbatim ke AppDataFolder. Unduhan yang belum selesai (.part) dan
/// antrean unduhan TIDAK ikut di-backup (iOS juga begitu).
/// </summary>
public static class DesktopBackup
{
    private static readonly JsonSerializerOptions _camel = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
    };

    public static BackupInput Collect(string platform, List<BackupTab> tabs, bool includeFiles, string passphrase)
    {
        var settings = MdmSettings.Load();
        var vault = new VaultPayload();
        foreach (var e in PasswordStore.Load())
            if (!string.IsNullOrEmpty(e.Password))
                vault.Passwords.Add(new VaultLogin { Id = e.Id, Value = e.Password });
        foreach (var (k, v) in settings.DebridKeys)
            if (!string.IsNullOrEmpty(v)) vault.Debrid[k] = v;
        vault.TeraboxNdus = string.IsNullOrEmpty(settings.TeraboxNdus) ? null : settings.TeraboxNdus;
        var aiKey = SecretStore.Get("mdm_ai_key");
        vault.AiKey = string.IsNullOrEmpty(aiKey) ? null : aiKey;

        // Secret API Tester (kunci SecretStore api-request-{id}-*).
        var apiStore = new ApiTesterStore();
        foreach (var req in apiStore.Load())
        {
            var pw = SecretStore.Get($"api-request-{req.Id}-password");
            var token = SecretStore.Get($"api-request-{req.Id}-token");
            var key = SecretStore.Get($"api-request-{req.Id}-key");
            if (string.IsNullOrEmpty(pw) && string.IsNullOrEmpty(token) && string.IsNullOrEmpty(key)) continue;
            vault.ApiSecrets.Add(new VaultApiSecret
            {
                RequestId = req.Id,
                Password = string.IsNullOrEmpty(pw) ? null : pw,
                Token = string.IsNullOrEmpty(token) ? null : token,
                Key = string.IsNullOrEmpty(key) ? null : key,
            });
        }

        // mdm-browser-settings.json: settings yang SAMA, tapi rahasia
        // dibersihkan — rahasia pindah ke vault, bukan ke file JSON.
        var scrubbed = MdmSettings.Load();
        scrubbed.TeraboxNdus = null;
        scrubbed.DebridKeys = new Dictionary<string, string>();
        var settingsJson = JsonSerializer.Serialize(scrubbed, new JsonSerializerOptions { WriteIndented = true });

        var state = new Dictionary<string, object>
        {
            ["appVersion"] = MdmVersion.Current,
            ["exportedAt"] = DateTimeOffset.UtcNow.ToString("o"),
            ["platform"] = platform,
        };

        var jsonFiles = new Dictionary<string, byte[]>
        {
            ["mdm-state.json"] = JsonSerializer.SerializeToUtf8Bytes(state, _camel),
            ["mdm-browser-settings.json"] = Encoding.UTF8.GetBytes(settingsJson),
            ["mdm-browser-tabs.json"] = JsonSerializer.SerializeToUtf8Bytes(tabs, _camel),
        };
        var logins = PasswordStore.Load()
            .Select(e => new Dictionary<string, string>
            {
                ["id"] = e.Id, ["site"] = e.Site, ["username"] = e.Username,
            }).ToList();
        jsonFiles["mdm-logins.json"] = JsonSerializer.SerializeToUtf8Bytes(logins, _camel);
        AddFileIfExists(jsonFiles, "mdm-browser-history.json", DownloadPaths.BrowserHistoryFile);
        AddFileIfExists(jsonFiles, "mdm-reading-list.json", DownloadPaths.ReadingListFile);
        AddFileIfExists(jsonFiles, "mdm-ai-chats.json", Path.Combine(DownloadPaths.AppDataFolder, "mdm_ai_sessions.json"));
        AddFileIfExists(jsonFiles, "mdm-api-requests.json", apiStore.FilePath);
        AddFileIfExists(jsonFiles, "mdm-intercept-rules.json", InterceptRuleStore.DefaultPath);

        var downloads = new List<(string Relative, string FullPath)>();
        if (includeFiles && Directory.Exists(DownloadPaths.DownloadFolder))
        {
            foreach (var file in Directory.EnumerateFiles(DownloadPaths.DownloadFolder, "*", SearchOption.AllDirectories))
            {
                if (string.Equals(Path.GetExtension(file), ".part", StringComparison.OrdinalIgnoreCase)) continue;
                downloads.Add((Path.GetRelativePath(DownloadPaths.DownloadFolder, file), file));
            }
        }

        return new BackupInput
        {
            AppVersion = MdmVersion.Current,
            Platform = platform,
            IncludeFiles = includeFiles,
            Passphrase = passphrase,
            JsonFiles = jsonFiles,
            Downloads = downloads,
            Vault = vault,
        };
    }

    private static void AddFileIfExists(Dictionary<string, byte[]> jsonFiles, string name, string path)
    {
        if (File.Exists(path)) jsonFiles[name] = File.ReadAllBytes(path);
    }

    /// <summary>Terapkan hasil restore ke disk + SecretStore. UI memanggil ini, lalu membuka RestoredTabs + memuat ulang settings.</summary>
    public static RestoreApplySummary Apply(RestoreData data)
    {
        var summary = new RestoreApplySummary { HadVault = data.Manifest.HasVault };
        var appData = DownloadPaths.AppDataFolder;
        Directory.CreateDirectory(appData);
        foreach (var (name, bytes) in data.JsonFiles)
        {
            switch (name)
            {
                case "mdm-state.json":
                    break; // info saja, tidak diterapkan
                case "mdm-browser-settings.json":
                    File.WriteAllBytes(Path.Combine(appData, "mdm_settings.json"), bytes);
                    summary.JsonRestored++;
                    break;
                case "mdm-browser-history.json":
                    File.WriteAllBytes(DownloadPaths.BrowserHistoryFile, bytes);
                    summary.JsonRestored++;
                    break;
                case "mdm-reading-list.json":
                    File.WriteAllBytes(DownloadPaths.ReadingListFile, bytes);
                    summary.JsonRestored++;
                    break;
                case "mdm-ai-chats.json":
                    File.WriteAllBytes(Path.Combine(appData, "mdm_ai_sessions.json"), bytes);
                    summary.JsonRestored++;
                    break;
                case "mdm-api-requests.json":
                    File.WriteAllBytes(Path.Combine(appData, "mdm-api-requests.json"), bytes);
                    summary.JsonRestored++;
                    break;
                case "mdm-intercept-rules.json":
                    File.WriteAllBytes(InterceptRuleStore.DefaultPath, bytes);
                    summary.JsonRestored++;
                    break;
                case "mdm-browser-tabs.json":
                    try
                    {
                        var tabs = JsonSerializer.Deserialize<List<BackupTab>>(bytes, _camel) ?? new List<BackupTab>();
                        summary.RestoredTabs = tabs.Where(t => !string.IsNullOrEmpty(t.Url)).ToList();
                        summary.JsonRestored++;
                    }
                    catch (JsonException) { }
                    break;
                case "mdm-logins.json":
                    ApplyLogins(bytes, data.Vault, summary);
                    summary.JsonRestored++;
                    break;
            }
        }
        // Vault: rahasia kembali ke tempatnya masing-masing.
        if (data.Vault != null)
        {
            var vault = data.Vault;
            if (!string.IsNullOrEmpty(vault.TeraboxNdus) || !string.IsNullOrEmpty(vault.AiKey) || vault.Debrid.Count > 0)
            {
                var settings = MdmSettings.Load();
                if (!string.IsNullOrEmpty(vault.TeraboxNdus)) settings.TeraboxNdus = vault.TeraboxNdus;
                foreach (var (k, v) in vault.Debrid) settings.DebridKeys[k] = v;
                settings.Save();
                summary.SecretsRestored += vault.Debrid.Count + (string.IsNullOrEmpty(vault.TeraboxNdus) ? 0 : 1);
            }
            if (!string.IsNullOrEmpty(vault.AiKey))
            {
                SecretStore.Set("mdm_ai_key", vault.AiKey);
                summary.SecretsRestored++;
            }
            foreach (var s in vault.ApiSecrets)
            {
                if (!string.IsNullOrEmpty(s.Password)) SecretStore.Set($"api-request-{s.RequestId}-password", s.Password);
                if (!string.IsNullOrEmpty(s.Token)) SecretStore.Set($"api-request-{s.RequestId}-token", s.Token);
                if (!string.IsNullOrEmpty(s.Key)) SecretStore.Set($"api-request-{s.RequestId}-key", s.Key);
                summary.SecretsRestored++;
            }
        }
        // File unduhan (dari staging).
        var extractedDownloads = Path.Combine(data.StagingDir, "extracted", "Downloads");
        foreach (var relative in data.DownloadNames)
        {
            var src = Path.Combine(extractedDownloads, relative.Replace('/', Path.DirectorySeparatorChar));
            if (!File.Exists(src)) continue;
            var dest = Path.Combine(DownloadPaths.DownloadFolder, relative.Replace('/', Path.DirectorySeparatorChar));
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(src, dest, overwrite: true);
                summary.DownloadsRestored++;
            }
            catch { }
        }
        return summary;
    }

    private static void ApplyLogins(byte[] bytes, VaultPayload? vault, RestoreApplySummary summary)
    {
        try
        {
            using var doc = JsonDocument.Parse(bytes);
            var byId = new Dictionary<string, (string Site, string Username)>();
            foreach (var el in doc.RootElement.EnumerateArray())
            {
                var id = el.TryGetProperty("id", out var i) ? i.GetString() ?? "" : "";
                if (id.Length == 0) continue;
                byId[id] = (
                    el.TryGetProperty("site", out var s) ? s.GetString() ?? "" : "",
                    el.TryGetProperty("username", out var u) ? u.GetString() ?? "" : "");
            }
            var passwords = vault?.Passwords.ToDictionary(p => p.Id, p => p.Value) ?? new Dictionary<string, string>();
            var current = PasswordStore.Load().ToDictionary(e => e.Id);
            foreach (var (id, meta) in byId)
            {
                var entry = new PasswordEntry
                {
                    Id = id,
                    Site = meta.Site,
                    Username = meta.Username,
                    Password = passwords.TryGetValue(id, out var pw) ? pw : (current.TryGetValue(id, out var old) ? old.Password : ""),
                };
                current[id] = entry;
                summary.LoginsRestored++;
            }
            // Kata sandi di vault yang loginnya tidak ada di mdm-logins.json
            // (mis. file lama) tetap dipulihkan dengan situs kosong.
            foreach (var (id, pw) in passwords)
            {
                if (byId.ContainsKey(id)) continue;
                current[id] = new PasswordEntry { Id = id, Site = "", Username = "", Password = pw };
                summary.LoginsRestored++;
            }
            PasswordStore.Save(current.Values.ToList());
        }
        catch (JsonException) { }
    }
}
