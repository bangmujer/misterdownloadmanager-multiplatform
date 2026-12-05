using CefSharp;
using CefSharp.Wpf;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// JS → C# bridge untuk browser WPF. Skrip bersama memanggil
/// MdmLog / MdmMedia / MdmShare .postMessage(...); CefSharp mengekspos
/// ketiganya sebagai bound object (CefSharp 156: binding selalu async —
/// Register(name, obj) tanpa parameter isAsync; JS tidak pernah await
/// hasilnya, jadi fire-and-forget aman).
///
/// Objek didaftarkan SEBELUM navigasi pertama (MainWindow memanggil
/// konstruktor ini lalu Load(startUrl) sendiri, bukan Address di XAML),
/// dan skrip bersama diinjeksikan tiap main frame selesai dimuat
/// (konteks JS dibuat ulang tiap navigasi; skrip menjaga diri dengan
/// flag window.__mdm* per halaman).
/// </summary>
public sealed class BrowserBridge
{
    private readonly ChromiumWebBrowser _browser;

    /// <summary>Log dari halaman (MdmLog). Isi bebas — untuk debug.</summary>
    public event Action<string>? LogMessage;

    /// <summary>Media ditemukan di halaman (MdmMedia): JSON {type, url}.</summary>
    public event Action<string>? MediaFound;

    /// <summary>Tombol "Unduh di MDM" di halaman share Terabox (MdmShare):
    /// JSON info share untuk di-prefill ke tab Unduh (slice 2).</summary>
    public event Action<string>? ShareRequested;

    public BrowserBridge(ChromiumWebBrowser browser)
    {
        _browser = browser;
        var log = new MdmChannel();
        var media = new MdmChannel();
        var share = new MdmChannel();
        log.Message += m => LogMessage?.Invoke(m);
        media.Message += m => MediaFound?.Invoke(m);
        share.Message += m => ShareRequested?.Invoke(m);
        browser.JavascriptObjectRepository.Register("MdmLog", log);
        browser.JavascriptObjectRepository.Register("MdmMedia", media);
        browser.JavascriptObjectRepository.Register("MdmShare", share);
        browser.FrameLoadEnd += OnFrameLoadEnd;
    }

    private void OnFrameLoadEnd(object? sender, FrameLoadEndEventArgs e)
    {
        if (!e.Frame.IsMain) return;
        try
        {
            var script = BrowserScripts.BuildInjectionScript();
            e.Frame.ExecuteJavaScriptAsync(script);
        }
        catch (Exception ex)
        {
            // Injeksikan gagal (mis. shared-js tidak ikut ter-copy):
            // jangan jatuhkan browser, laporkan lewat status bar.
            LogMessage?.Invoke("inject gagal: " + ex.Message);
        }
    }
}

/// <summary>Satu channel JS → C#. CefSharp mengekspos method publik
/// sebagai fungsi JS; nama method sudah camelCase (postMessage).</summary>
public sealed class MdmChannel
{
    public event Action<string>? Message;

    public void postMessage(string message) => Message?.Invoke(message);
}
