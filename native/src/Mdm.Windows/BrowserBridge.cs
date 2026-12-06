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
///
/// MdmLog dirutekan tiga arah: JSON {mdmForensic: true} → ForensicStore,
/// JSON {mdmEval: true} → penyelesaian EvalAsync yang menunggu,
/// sisanya → LogMessage (debug/status bar).
/// </summary>
public sealed class BrowserBridge
{
    private readonly ChromiumWebBrowser _browser;
    private string? _injectionScript;

    /// <summary>Log dari halaman (MdmLog). Isi bebas — untuk debug.</summary>
    public event Action<string>? LogMessage;

    /// <summary>Media ditemukan di halaman (MdmMedia): JSON {type, url}.</summary>
    public event Action<string>? MediaFound;

    /// <summary>Tombol "Unduh di MDM" di halaman share Terabox (MdmShare):
    /// JSON info share untuk di-prefill ke tab Unduh (slice 2).</summary>
    public event Action<string>? ShareRequested;

    /// <summary>Pesan DevTools dari halaman (MdmDevTools): JSON {kind: ...}.</summary>
    public event Action<string>? DevToolsMessage;

    public BrowserBridge(ChromiumWebBrowser browser)
    {
        _browser = browser;
        var log = new MdmChannel();
        var media = new MdmChannel();
        var share = new MdmChannel();
        var devTools = new MdmChannel();
        log.Message += OnLogMessage;
        media.Message += m => MediaFound?.Invoke(m);
        share.Message += m => ShareRequested?.Invoke(m);
        devTools.Message += m => DevToolsMessage?.Invoke(m);
        browser.JavascriptObjectRepository.Register("MdmLog", log);
        browser.JavascriptObjectRepository.Register("MdmMedia", media);
        browser.JavascriptObjectRepository.Register("MdmShare", share);
        browser.JavascriptObjectRepository.Register("MdmDevTools", devTools);
        browser.FrameLoadEnd += OnFrameLoadEnd;
        browser.AddressChanged += (_, _) =>
        {
            try { ForensicStore.Instance.SetHost(_browser.Address); } catch { }
        };
    }

    /// <summary>Scope tab pemilik bridge (id tab) — diteruskan ke ForensicStore supaya breakpoint tahu tab asalnya.</summary>
    public string Scope { get; set; } = "";

    private void OnLogMessage(string message)
    {
        if (ForensicStore.Instance.RecordFromJson(message, Scope))
        {
            MdmDebug.Log("forensic recorded");
            return;
        }
        if (ForensicStore.Instance.TryCompleteEval(message, out var id, out var result))
        {
            lock (_pendingEvals)
            {
                if (_pendingEvals.TryGetValue(id, out var tcs))
                {
                    _pendingEvals.Remove(id);
                    tcs.TrySetResult(result);
                }
            }
            return;
        }
        LogMessage?.Invoke(message);
    }

    private readonly Dictionary<string, TaskCompletionSource<string>> _pendingEvals = new();

    /// <summary>Evaluasi JS dengan nilai balik (CefSharp EvaluateScriptAsync).
    /// Dipakai halaman Forensik (judul, daftar skrip, storage, probe).</summary>
    public async Task<string> EvalAsync(string js, int timeoutMs = 10000)
    {
        var main = _browser.GetMainFrame();
        if (main == null) return "";
        try
        {
            using var cts = new CancellationTokenSource(timeoutMs);
            var res = await main.EvaluateScriptAsync(js).WaitAsync(cts.Token);
            if (!res.Success) return "";
            return res.Result?.ToString() ?? "";
        }
        catch
        {
            return "";
        }
    }

    /// <summary>Isi otomatis kata sandi untuk host halaman saat ini.
    /// Mengembalikan situs yang diisi, atau null bila tidak ada
    /// kredensial tersimpan / tidak ada kolom kata sandi.</summary>
    public string? AutofillForCurrentHost()
    {
        string host;
        try { host = new Uri(_browser.Address).Host; } catch { return null; }
        var entries = PasswordStore.ForHost(host);
        if (entries.Count == 0) return null;
        var main = _browser.GetMainFrame();
        if (main == null) return null;
        main.ExecuteJavaScriptAsync(AutofillScript.Build(entries[0]));
        return entries[0].Site;
    }

    /// <summary>Bangun ulang skrip injeksi (sesudah saklar userscript /
    /// pengaturan berubah). Dipanggil UI setelah dialog ditutup.</summary>
    public void RefreshInjectionScript() => _injectionScript = null;

    private string BuildCurrentInjectionScript()
    {
        var settings = MdmSettings.Load();
        var us = new UserscriptManager();
        us.Load();
        return BrowserScripts.BuildInjectionScript(
            enabledBuiltins: us.EnabledBuiltinIds(settings),
            customScripts: us.EnabledCustomSources());
    }

    private void OnFrameLoadEnd(object? sender, FrameLoadEndEventArgs e)
    {
        if (!e.Frame.IsMain) return;
        try
        {
            _injectionScript ??= BuildCurrentInjectionScript();
            e.Frame.ExecuteJavaScriptAsync(_injectionScript);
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
