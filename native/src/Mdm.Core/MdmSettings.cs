using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Pengaturan minimal (slice 3): cookie Terabox (ndus), instance Cobalt,
/// dan API key layanan debrid. Disimpan sebagai JSON di AppDataFolder
/// (mdm_settings.json) — API key tidak pernah dikirim ke mana pun selain
/// API layanan itu sendiri. UI pengaturannya ada di halaman Unduhan
/// sampai slice 5 membangun halaman Tools yang lengkap.
/// </summary>
public sealed class MdmSettings
{
    public string? TeraboxNdus { get; set; }
    public string CobaltInstance { get; set; } = "api.cobalt.tools";
    public Dictionary<string, string> DebridKeys { get; set; } = new();
    /// Koneksi paralel per file (Tools; 8/16/32/48/60, default 32).
    public int Connections { get; set; } = 32;
    /// Base URL + model AI (kunci API-nya di SecretStore, bukan di sini).
    public string? AiBaseUrl { get; set; }
    public string? AiModel { get; set; }
    /// Saklar script bawaan (id file JS -> aktif). Kosong = semua aktif.
    public Dictionary<string, bool> BuiltinScripts { get; set; } = new();

    /// <summary>Jadwal unduhan (v0.6.0, port iOS): aktif + jam mulai/selesai "HH:mm" waktu lokal.</summary>
    public bool SchedulerEnabled { get; set; }
    public string SchedulerStart { get; set; } = "22:00";
    public string SchedulerEnd { get; set; } = "06:00";
    /// <summary>Link clipboard yang sudah pernah ditawarkan (v0.6.0 — masing-masing sekali saja).</summary>
    public List<string> ClipboardOfferedLinks { get; set; } = new();

    /// <summary>Grup tab browser (v0.6.0, port iOS) + penugasan tabId → groupId.</summary>
    public List<TabGroup> TabGroups { get; set; } = new();
    public Dictionary<string, string> TabGroupAssignments { get; set; } = new();
    /// <summary>Pengaturan per situs (v0.6.0, port iOS): host → setting.</summary>
    public Dictionary<string, SiteSetting> SiteSettings { get; set; } = new();
    /// <summary>Bahasa target terjemah halaman (v0.6.0, port iOS; default Indonesia).</summary>
    public string TranslateTargetLang { get; set; } = "id";
    /// <summary>Mode agen AI (v0.6.0, port iOS; default mati — alat hanya jalan dengan persetujuan per panggilan).</summary>
    public bool AiAgentEnabled { get; set; }

    /// <summary>Mesin pencari halaman awal (v0.7.0, port iOS SearchEngine; default Google).</summary>
    public string SearchEngine { get; set; } = "Google";
    /// <summary>Zoom per situs (v0.7.0, port iOS siteZoom): host bersih → skala, 1.0 = 100%.</summary>
    public Dictionary<string, double> SiteZoom { get; set; } = new();
    /// <summary>Bookmark / favorit halaman awal (v0.7.0, port iOS browserSettings.bookmarks).</summary>
    public List<Bookmark> Bookmarks { get; set; } = new();
    /// <summary>Seksi halaman awal + visibilitasnya (v0.7.0, port iOS StartPageSectionConfig).</summary>
    public List<StartPageSectionConfig> StartPageSections { get; set; } = StartPageSectionConfig.Defaults();

    /// <summary>Proxy + DNS kustom (v0.7.0 Batch C, port iOS Models.swift).</summary>
    public ProxySettings Proxy { get; set; } = new();

    /// <summary>
    /// ID ekstensi Chrome Web Store yang dikonfigurasi (Batch F v0.7.0, port iOS).
    /// Ditulis ke "External Extensions" profil CEF; Chromium mengunduh + memasang
    /// sendiri di latar belakang, aktif luncuran berikutnya.
    /// </summary>
    public List<string> WebStoreExtensionIds { get; set; } = new();

    /// <summary>
    /// Folder ekstensi unpacked (Batch F v0.7.0). Windows: dimuat saat start lewat
    /// flag --load-extension (CefSharp 156 tidak punya API LoadExtension).
    /// Linux: dimuat langsung lewat CefGlue, daftar ini hanya cadangan.
    /// </summary>
    public List<string> UnpackedExtensionPaths { get; set; } = new();

    public bool IsBuiltinEnabled(string id) =>
        !BuiltinScripts.TryGetValue(id, out var v) || v;

    public void SetBuiltinEnabled(string id, bool value) => BuiltinScripts[id] = value;

    public string? GetDebridKey(DebridService service) =>
        DebridKeys.TryGetValue(service.ToString(), out var k) ? k : null;

    public void SetDebridKey(DebridService service, string? key)
    {
        if (string.IsNullOrWhiteSpace(key)) DebridKeys.Remove(service.ToString());
        else DebridKeys[service.ToString()] = key.Trim();
    }

    public static MdmSettings Load()
    {
        try
        {
            var path = Path.Combine(DownloadPaths.AppDataFolder, "mdm_settings.json");
            if (!File.Exists(path)) return new MdmSettings();
            var json = File.ReadAllText(path);
            return JsonSerializer.Deserialize<MdmSettings>(json) ?? new MdmSettings();
        }
        catch
        {
            return new MdmSettings();
        }
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(DownloadPaths.AppDataFolder);
            var path = Path.Combine(DownloadPaths.AppDataFolder, "mdm_settings.json");
            var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(path, json);
        }
        catch
        {
            // Pengaturan gagal disimpan — app tetap jalan.
        }
    }
}
