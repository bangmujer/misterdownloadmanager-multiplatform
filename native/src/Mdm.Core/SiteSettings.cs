namespace Mdm.Core;

/// <summary>Mode User-Agent untuk satu situs (port iOS: per-site UA / desktop mode).</summary>
public enum SiteUserAgent { Default, Mobile, Desktop, Custom }

/// <summary>
/// Pengaturan per situs (port iOS: per-site settings — UA, desktop mode, gambar, JS).
/// Disimpan per host di settings; "Reset" menghapus entri host itu.
/// </summary>
public sealed class SiteSetting
{
    public SiteUserAgent UserAgent { get; set; } = SiteUserAgent.Default;
    public string CustomUserAgent { get; set; } = "";
    public bool ImagesEnabled { get; set; } = true;
    public bool JavaScriptEnabled { get; set; } = true;

    /// <summary>Mode desktop = UA desktop (aturan iOS: desktop mode via UA).</summary>
    public bool DesktopMode => UserAgent == SiteUserAgent.Desktop;

    /// <summary>UA efektif untuk host ini (null = pakai bawaan browser).</summary>
    public string? EffectiveUserAgent(string defaultUa, string mobileUa, string desktopUa) => UserAgent switch
    {
        SiteUserAgent.Mobile => mobileUa,
        SiteUserAgent.Desktop => desktopUa,
        SiteUserAgent.Custom => string.IsNullOrWhiteSpace(CustomUserAgent) ? null : CustomUserAgent.Trim(),
        _ => null,
    };
}

/// <summary>Penyimpanan pengaturan per situs (host → setting), murni fungsi.</summary>
public static class SiteSettingsStore
{
    public static SiteSetting GetForHost(Dictionary<string, SiteSetting> store, string? host)
    {
        if (string.IsNullOrWhiteSpace(host)) return new SiteSetting();
        var h = host.Trim().ToLowerInvariant();
        return store.TryGetValue(h, out var s) ? s : new SiteSetting();
    }

    public static void SetForHost(Dictionary<string, SiteSetting> store, string host, SiteSetting setting)
    {
        store[host.Trim().ToLowerInvariant()] = setting;
    }

    public static bool ResetForHost(Dictionary<string, SiteSetting> store, string host) =>
        store.Remove(host.Trim().ToLowerInvariant());

    public static string? HostOf(string? url)
    {
        if (string.IsNullOrWhiteSpace(url)) return null;
        return Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : null;
    }
}
