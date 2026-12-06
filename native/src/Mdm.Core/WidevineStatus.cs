using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Widevine (DRM) di app desktop (Batch F v0.7.0, port iOS v1.2.0
/// Sources/Native/NativeWidevine.swift). CEF mengunduh CDM dari Google lewat
/// component updater saat ada konten EME yang memintanya — tidak ada API
/// "pasang sekarang" di CefSharp/CefGlue; tombol pasang di UI membuka halaman
/// uji EME di tab baru, yang memicu unduhan CDM. Catatan jujur (sama seperti
/// iOS): CDM-nya software (L3) di host yang tidak terverifikasi — layanan yang
/// minta Verified Media Path bisa menolak atau membatasi kualitas (mis.
/// maks. 720p); penentu akhirnya tes di mesin asli.
/// </summary>
public static class WidevineStatus
{
    public enum State { NotInstalled, Installed, Unavailable }

    public sealed record Status(State State, string? Version, string Text);

    /// <summary>
    /// Halaman uji EME yang memicu component updater mengunduh CDM
    /// (dibuka di tab baru saat user menekan "Pasang Widevine sekarang").
    /// </summary>
    public const string TestPageUrl = "https://bitmovin.com/demos/drm";

    /// <summary>Cek folder WidevineCdm di profil CEF + versi dari manifest.json-nya.</summary>
    public static Status Describe(string profileDir)
    {
        var dir = Path.Combine(profileDir, "WidevineCdm");
        if (!Directory.Exists(dir))
            return new Status(State.NotInstalled, null, "Belum terpasang");
        var version = "";
        try
        {
            var manifest = Directory.GetFiles(dir, "manifest.json", SearchOption.AllDirectories)
                .OrderByDescending(f => f, StringComparer.Ordinal).FirstOrDefault();
            if (manifest != null)
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(manifest));
                if (doc.RootElement.TryGetProperty("version", out var v)
                    && v.ValueKind == JsonValueKind.String)
                    version = v.GetString() ?? "";
            }
        }
        catch { /* abaikan */ }
        return new Status(State.Installed, version,
            string.IsNullOrEmpty(version) ? "Terpasang" : $"Terpasang (v{version})");
    }
}
