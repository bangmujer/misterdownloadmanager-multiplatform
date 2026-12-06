namespace Mdm.Core;

/// <summary>
/// Zoom per situs (port iOS BrowserSession.siteZoom + zoomScale(for:) +
/// applyZoom + installPinchZoom, v0.7.0 Batch A).
///
/// Aturan pencocokan sama seperti iOS: host bersih persis menang,
/// lalu kecocokan tanpa-www / subdomain. Diterapkan lewat properti
/// CSS `zoom` di document.body (Chromium menghormatinya sama seperti
/// WebKit) dan diterapkan ulang tiap halaman selesai dimuat, karena
/// dokumen baru mulai dari 100%.
/// </summary>
public static class SiteZoom
{
    public const double Min = 0.5;
    public const double Max = 2.0;
    public const double Step = 0.1;

    /// <summary>Host bersih untuk kunci map (huruf kecil, tanpa www., tanpa titik akhir).</summary>
    public static string CleanHost(string host)
    {
        var h = (host ?? "").Trim().ToLowerInvariant();
        if (h.StartsWith("www.")) h = h[4..];
        return h.TrimEnd('.');
    }

    /// <summary>Skala zoom untuk host: entri persis menang, lalu subdomain, default 1.0.</summary>
    public static double ZoomScaleFor(string host, IReadOnlyDictionary<string, double> map)
    {
        var clean = CleanHost(host);
        if (clean.Length == 0) return 1.0;
        if (map.TryGetValue(clean, out var exact)) return exact;
        var bare = clean.StartsWith("www.") ? clean[4..] : clean;
        foreach (var (key, scale) in map)
        {
            var b = CleanHost(key);
            if (b.StartsWith("www.")) b = b[4..];
            if (bare == b || bare.EndsWith("." + b)) return scale;
        }
        return 1.0;
    }

    /// <summary>Geser zoom sebesar delta (langkah 0.1, dijepit 50%..200%).</summary>
    public static double Adjust(double current, double delta) =>
        Math.Round(Math.Clamp(current + delta, Min, Max), 1);

    /// <summary>
    /// JS penerapan zoom: 1.0 = bersihkan properti (kembali 100%),
    /// selain itu set document.body.style.zoom.
    /// </summary>
    public static string ApplyZoomScript(double scale) =>
        scale == 1.0
            ? "if(document.body){document.body.style.zoom='';}"
            : $"if(document.body){{document.body.style.zoom='{scale.ToString(System.Globalization.CultureInfo.InvariantCulture)}';}}";

    /// <summary>Skrip perbaikan viewport pinch-zoom (shared-js/pinch-zoom.js, port iOS).</summary>
    public static string PinchZoomScript => BrowserScripts.Load("pinch-zoom.js");
}
