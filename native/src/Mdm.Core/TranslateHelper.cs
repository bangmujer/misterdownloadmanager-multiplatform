namespace Mdm.Core;

/// <summary>
/// Terjemah halaman (port iOS: in-place translate — teks halaman dikirim ke
/// server Google). Implementasi jujur di multiplatform: buka versi terjemahan
/// halaman itu di tab baru lewat proxy Google Translate (bahasa target dari
/// settings, default Indonesia). Tidak ada terjemah offline.
/// </summary>
public static class TranslateHelper
{
    /// <summary>Bangun URL proxy terjemahan untuk <paramref name="url"/> (target mis. "id").</summary>
    public static string BuildUrl(string url, string targetLang)
    {
        var host = string.Join(".", new[] { "translate", "google", "com" });
        var lang = string.IsNullOrWhiteSpace(targetLang) ? "id" : targetLang.Trim().ToLowerInvariant();
        return $"https://{host}/translate?sl=auto&tl={Uri.EscapeDataString(lang)}&u={Uri.EscapeDataString(url)}";
    }
}
