using System.Globalization;

namespace Mdm.Core;

/// <summary>
/// Shared browser JS (native/shared-js/*.js) — kekuatan browser MJR Browser iOS,
/// di-port verbatim dari kode Flutter (lib/src/browser/*.dart), yang
/// memirror Sources/Browser/ di mjr-browser-ios-macos v1.1.18.
///
/// File-file .js dicopy ke output oleh .csproj (Content link
/// ..\..\shared-js\*.js → shared-js\) dan dibaca dari disk saat runtime,
/// jadi regenerasi via tools/extract-shared-js.py langsung kepakai tanpa
/// rebuild resource. Placeholder diganti seperti builder Dart
/// (buildLiftScript / buildGalleryUnlockScript / buildTimerBypassScript).
/// </summary>
public static class BrowserScripts
{
    /// <summary>Channel JS → C# yang dipakai skrip bersama (satu nama objek
    /// + satu method postMessage per channel, ala webview_flutter).</summary>
    public static readonly string[] ChannelNames = { "MdmLog", "MdmMedia", "MdmShare", "MdmDevTools" };

    /// <summary>File .js yang diinjeksikan tiap halaman selesai dimuat,
    /// sesuai urutan dependensi (lift dulu, forensik + offline terakhir).
    /// hide-guard.js TIDAK diinjeksikan sendiri — sudah di-inline di
    /// adblock.js + terabox-cleanup.js. storage-snapshot.js hanya
    /// dipakai on-demand oleh forensik, bukan tiap halaman.</summary>
    private static readonly string[] OrderedFiles =
    {
        "lift.js",
        "gallery-unlock.js",
        "media-detector.js",
        "adblock.js",
        "timer-bypass.js",
        "terabox-cleanup.js",
        "terabox-share-button.js",
        "terabox-stream.js",
        "generic-stream.js",
        "intercept.js",
        "forensic-recorder.js",
        "collect-offline-page.js",
        "devtools-bridge.js",
    };

    /// <summary>Nama process message render → browser untuk channel
    /// JS → C# di Linux (CefGlue 120 TIDAK punya CefMessageRouter, jadi
    /// tidak ada window.cefQuery). Argumen: [0] = nama channel
    /// ("MdmLog"/"MdmMedia"/"MdmShare"), [1] = payload string.
    /// Objek Mdm* di halaman didefinisikan V8 extension di render process
    /// (MdmRenderProcessHandler), bukan lewat shim JS.</summary>
    public const string ProcessMessageName = "MdmMessage";

    /// <summary>Folder shared-js di samping assembly/executable.</summary>
    public static string SharedJsDirectory =>
        Path.Combine(AppContext.BaseDirectory, "shared-js");

    public static string Load(string fileName) =>
        File.ReadAllText(Path.Combine(SharedJsDirectory, fileName));

    /// <summary>Satu skrip injeksi untuk tiap halaman selesai dimuat.
    /// chromeHeightPx = tinggi chrome MDM (dipakai lift.js);
    /// timerMode = "virtualClock" | "resolver" | "both".
    /// enabledBuiltins = id file JS bawaan yang aktif (null = semua);
    /// customScripts = sumber script kustom pengguna (diinjeksikan
    /// setelah script bawaan). Selalu diawali helper __mdmEval untuk
    /// eval JS berbalikan-nilai di Linux (CefGlue tidak punya
    /// EvaluateScriptAsync — hasilnya diposting balik lewat MdmLog).</summary>
    public static string BuildInjectionScript(
        double chromeHeightPx = 64, bool compressPhotos = true,
        string timerMode = "both", bool autoClickGetLink = true,
        IReadOnlySet<string>? enabledBuiltins = null,
        IEnumerable<string>? customScripts = null)
    {
        var parts = new List<string>(OrderedFiles.Length + 1);
        parts.Add(EvalHelperJs);
        foreach (var file in OrderedFiles)
        {
            if (enabledBuiltins != null && !enabledBuiltins.Contains(file)) continue;
            var js = Load(file)
                .Replace("__CHROME_HEIGHT__", chromeHeightPx.ToString("0", CultureInfo.InvariantCulture))
                .Replace("__COMPRESS__", compressPhotos ? "true" : "false")
                .Replace("__TIMER_MODE__", timerMode)
                .Replace("__AUTO_GET_LINK__", autoClickGetLink ? "true" : "false");
            parts.Add(js);
        }
        if (customScripts != null)
        {
            foreach (var js in customScripts) parts.Add(js);
        }
        return string.Join("\n", parts);
    }

    /// <summary>Helper eval berbalikan-nilai (Linux/CefGlue).
    /// window.__mdmEval(id, code) mengevaluasi code lalu memposting
    /// {mdmEval: true, id, result} ke MdmLog; hasil string apa adanya,
    /// selain itu JSON.stringify. Error eval jadi string "ERR: ...".
    /// Dipakai halaman Forensik (judul, daftar skrip, storage, probe).</summary>
    public const string EvalHelperJs = """
        (function () {
          if (window.__mdmEval) return;
          window.__mdmEval = function (id, code) {
            var r;
            try { r = eval(code); } catch (e) { r = 'ERR:' + (e && e.message || e); }
            try {
              MdmLog.postMessage(JSON.stringify({mdmEval: true, id: id,
                result: typeof r === 'string' ? r : JSON.stringify(r)}));
            } catch (_) {}
          };
        })();
        """;
}
