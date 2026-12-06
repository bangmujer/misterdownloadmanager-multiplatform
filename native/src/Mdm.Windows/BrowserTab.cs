using CefSharp.Wpf;

namespace Mdm.Windows;

/// <summary>
/// Satu tab browser (paritas iOS v1.1.20: sistem tab + buka-ulang tab).
/// Satu tab = satu ChromiumWebBrowser + satu BrowserBridge (channel
/// MdmLog/MdmMedia/MdmShare didaftarkan per browser). Tab yang alamatnya
/// masih halaman awal tidak dicatat ClosedTabStack saat ditutup — aturan
/// iOS "tab start page tidak pernah dicatat", dengan definisi lokal:
/// alamat == HomeUrl.
/// </summary>
public sealed class BrowserTab
{
    public required Guid Id { get; init; }
    public required ChromiumWebBrowser Browser { get; init; }
    public required BrowserBridge Bridge { get; init; }
    public string Title { get; set; } = "Tab baru";
    /// <summary>Tab halaman awal (v0.7.0, port iOS showsStartPage): belum ada URL — panel halaman awal tampil, bukan Google.</summary>
    public bool IsStartPage { get; set; }
    /// <summary>Tab incognito (v0.6.0, port iOS): konteks request terpisah tanpa cache persisten, tidak dicatat riwayat/ClosedTabStack.</summary>
    public bool IsIncognito { get; init; }
    /// <summary>Id grup tab (v0.6.0, port iOS); null = tanpa grup.</summary>
    public string? GroupId { get; set; }
}
