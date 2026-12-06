namespace Mdm.Linux;

/// <summary>
/// Satu tab browser (paritas iOS v1.1.20: sistem tab + buka-ulang tab).
/// Satu tab = satu CefBrowserView (satu browser CEF + channel JS-nya
/// sendiri). CefBrowserView tidak mengekspos alamat sebagai properti —
/// URL terakhir dicatat dari event AddressChanged. Tab yang alamatnya
/// masih halaman awal tidak dicatat ClosedTabStack saat ditutup (aturan
/// iOS "tab start page tidak pernah dicatat").
/// </summary>
public sealed class BrowserTab
{
    public required Guid Id { get; init; }
    public required CefBrowserView View { get; init; }
    public string Url { get; set; } = "";
    public string Title { get; set; } = "Tab baru";
    /// <summary>Tab incognito (v0.6.0, port iOS): konteks request terpisah tanpa cache persisten, tidak dicatat riwayat/ClosedTabStack.</summary>
    public bool IsIncognito { get; init; }
    /// <summary>Id grup tab (v0.6.0, port iOS); null = tanpa grup.</summary>
    public string? GroupId { get; set; }
}
