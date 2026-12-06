using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Manajer userscript (port lib/src/browser/userscript_manager.dart).
/// Script bawaan = 13 file shared-js (saklar per file, default aktif,
/// tersimpan di MdmSettings.BuiltinScripts). Script kustom = file .js
/// yang diimpor pengguna, tersimpan sebagai JSON
/// (mdm_userscripts.json di folder data aplikasi) dan diinjeksikan
/// setelah script bawaan.
/// </summary>
public sealed class CustomUserscript
{
    public string Id { get; set; } = "";
    public string Name { get; set; } = "";
    public string Source { get; set; } = "";
    public bool Enabled { get; set; } = true;
}

public sealed class UserscriptManager
{
    /// Id script bawaan = nama file di native/shared-js (yang
    /// diinjeksikan tiap halaman; hide-guard + storage-snapshot
    /// tidak diinjeksikan sendiri — lihat BrowserScripts).
    public static readonly string[] BuiltinIds =
    {
        "lift.js", "gallery-unlock.js", "media-detector.js", "adblock.js",
        "timer-bypass.js", "terabox-cleanup.js", "terabox-share-button.js",
        "terabox-stream.js", "generic-stream.js", "forensic-recorder.js",
        "collect-offline-page.js",
    };

    private static string StorePath =>
        Path.Combine(DownloadPaths.AppDataFolder, "mdm_userscripts.json");

    public List<CustomUserscript> CustomScripts { get; private set; } = new();

    public void Load()
    {
        try
        {
            if (!File.Exists(StorePath)) { CustomScripts = new(); return; }
            var json = File.ReadAllText(StorePath);
            CustomScripts = JsonSerializer.Deserialize<List<CustomUserscript>>(json) ?? new();
        }
        catch
        {
            CustomScripts = new();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DownloadPaths.AppDataFolder);
            File.WriteAllText(StorePath, JsonSerializer.Serialize(CustomScripts));
        }
        catch { }
    }

    /// Himpunan id script bawaan yang aktif (untuk BuildInjectionScript).
    public HashSet<string> EnabledBuiltinIds(MdmSettings settings)
    {
        var set = new HashSet<string>();
        foreach (var id in BuiltinIds)
        {
            if (settings.IsBuiltinEnabled(id)) set.Add(id);
        }
        return set;
    }

    /// Sumber script kustom yang aktif, sesuai urutan simpan.
    public List<string> EnabledCustomSources() =>
        CustomScripts.Where(s => s.Enabled).Select(s => s.Source).ToList();

    public CustomUserscript Import(string filePath)
    {
        var source = File.ReadAllText(filePath);
        var script = new CustomUserscript
        {
            Id = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(),
            Name = Path.GetFileName(filePath),
            Source = source,
            Enabled = true,
        };
        CustomScripts.Add(script);
        Save();
        return script;
    }

    public void SetCustomEnabled(string id, bool value)
    {
        var s = CustomScripts.FirstOrDefault(x => x.Id == id);
        if (s == null) return;
        s.Enabled = value;
        Save();
    }

    public void DeleteCustom(string id)
    {
        CustomScripts.RemoveAll(x => x.Id == id);
        Save();
    }
}
