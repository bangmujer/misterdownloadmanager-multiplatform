using Gtk;
using Mdm.Core;
using Xilium.CefGlue;

namespace Mdm.Linux;

/// <summary>
/// Shell Linux native: GTK3 (GtkSharp) + Adwaita dari tema sistem +
/// browser Chromium (CEF 120 via CefGlue, off-screen rendering ke
/// CefBrowserView).
///
/// Bootstrap CEF HARUS jadi hal pertama di Main: ExecuteProcess menangani
/// render subprocess (proses yang sama di-exec ulang CEF) — kalau
/// return >= 0, proses ini adalah subprocess dan harus langsung keluar.
/// NoSandbox=true karena paket CEF tidak membawa chrome-sandbox setuid.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        MdmDebug.Log($"Main start (pid={Environment.ProcessId}) args={string.Join(" ", args)}");
        var cefApp = new MdmApp();

        // Load() TANPA argumen: CefGlue 120 di Linux TIDAK mendukung
        // Load(path) ("can't be initialized on altered path") — Load()
        // bawaan sudah menemukan libcef.so di subfolder
        // CefGlueBrowserProcess/ (terbukti: run xvfb 45 dtk tanpa crash +
        // folder cache CEF terbentuk). Jangan diubah lagi.
        CefRuntime.Load();
        MdmDebug.Log("CefRuntime.Load() ok");

        // argv[0] HARUS nama program: cef_main_args_t native menganggap
        // argv[0] sebagai nama program. Main(string[] args) .NET TIDAK
        // menyertakannya — tanpa prepend ini, argumen pertama subprocess
        // ("--type=zygote") dianggap nama program, switch --type hilang,
        // ExecuteProcess mengembalikan -1 di subprocess → subprocess
        // menjalankan aplikasi penuh → fork bomb (terbukti 2026-12-06:
        // 99 proses dalam 25 dtk, 0 yang menyelesaikan Initialize).
        var argv = new string[args.Length + 1];
        argv[0] = Environment.ProcessPath ?? "MisterDownloadManager";
        Array.Copy(args, 0, argv, 1, args.Length);
        var mainArgs = new CefMainArgs(argv);
        var exitCode = CefRuntime.ExecuteProcess(mainArgs, cefApp, IntPtr.Zero);
        MdmDebug.Log($"ExecuteProcess -> {exitCode}");
        if (exitCode >= 0) return exitCode;

        // Pengaman fork bomb: kalau ini subprocess (--type=...) tapi
        // ExecuteProcess gagal mengenalinya, keluar langsung — jangan
        // pernah menjalankan aplikasi penuh dari proses subprocess.
        if (args.Any(a => a.StartsWith("--type=", StringComparison.Ordinal)))
        {
            MdmDebug.Log("Subprocess tanpa ExecuteProcess — keluar (pengaman fork bomb).");
            return 0;
        }

        var settings = new CefSettings
        {
            WindowlessRenderingEnabled = true,
            MultiThreadedMessageLoop = true,
            NoSandbox = true,
            // Subprocess HARUS executable ini sendiri (bukan helper
            // Xilium.CefGlue.BrowserProcess): render process harus
            // menjalankan kode MDM (MdmRenderProcessHandler → objek
            // window.Mdm* di V8). Helper generik tidak punya handler itu.
            // ProcessPath null → string kosong = CEF pakai exe ini (default).
            BrowserSubprocessPath = Environment.ProcessPath ?? "",
            CachePath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "MisterDownloadManager", "cef-cache"),
            PersistSessionCookies = true,
            LogSeverity = CefLogSeverity.Warning,
        };
        CefRuntime.Initialize(mainArgs, settings, cefApp, IntPtr.Zero);
        MdmDebug.Log("CEF initialized (WindowlessRendering, MultiThreadedMessageLoop)");

        // URL awal boleh dari argumen (berguna untuk smoke test + buka link
        // dari luar): argumen pertama yang diawali http(s):// atau file://.
        var startUrl = args.FirstOrDefault(a =>
            a.StartsWith("http://") || a.StartsWith("https://") || a.StartsWith("file://"))
            ?? "https://www.google.com";

        Application.Init();
        var win = new MainWindow(startUrl);
        win.ShowAll();
        Application.Run();
        CefRuntime.Shutdown();
        return 0;
    }
}

public sealed class MainWindow : Window
{
    private readonly Notebook _notebook;
    private readonly Entry _addressEntry;
    private readonly Label _statusLabel;
    private readonly CefBrowserView _browserView;

    public MainWindow(string startUrl) : base("Mister Download Manager")
    {
        SetDefaultSize(1280, 800);
        SetPosition(WindowPosition.Center);

        var vbox = new Box(Orientation.Vertical, 0);

        // Header bar ala Adwaita
        var header = new HeaderBar { Title = "Mister Download Manager", Subtitle = "v0.4.0 — native GTK", ShowCloseButton = true };
        Titlebar = header;

        // Browser view dibuat dulu — tombol toolbar memanggilnya.
        _browserView = new CefBrowserView(startUrl);

        // Address bar (Browser)
        var toolbar = new Box(Orientation.Horizontal, 6) { Margin = 8 };
        var backBtn = new Button("←");
        var fwdBtn = new Button("→");
        var reloadBtn = new Button("⟳");
        _addressEntry = new Entry { Text = startUrl, Hexpand = true };
        var goBtn = new Button("Buka");
        backBtn.Clicked += (_, _) => _browserView.GoBack();
        fwdBtn.Clicked += (_, _) => _browserView.GoForward();
        reloadBtn.Clicked += (_, _) => _browserView.Reload();
        goBtn.Clicked += (_, _) => Navigate();
        _addressEntry.Activated += (_, _) => Navigate();
        toolbar.PackStart(backBtn, false, false, 0);
        toolbar.PackStart(fwdBtn, false, false, 0);
        toolbar.PackStart(reloadBtn, false, false, 0);
        toolbar.PackStart(_addressEntry, true, true, 0);
        toolbar.PackStart(goBtn, false, false, 0);
        vbox.PackStart(toolbar, false, false, 0);

        // 6 tab (sama seperti Flutter: Browser, Unduh, Riwayat, Musik, AI, Tools)
        _notebook = new Notebook();
        _notebook.AppendPage(_browserView, new Label("🌐 Browser"));
        _notebook.AppendPage(PlaceholderPage("Unduh", "Antrean + progres unduhan (Mdm.Core DownloadEngine)."), new Label("⬇ Unduh"));
        _notebook.AppendPage(PlaceholderPage("Riwayat", "Riwayat unduhan + File Saya."), new Label("🕘 Riwayat"));
        _notebook.AppendPage(PlaceholderPage("Musik", "Pemutar musik + shuffle/repeat."), new Label("🎵 Musik"));
        _notebook.AppendPage(PlaceholderPage("AI", "Asisten AI + lampiran."), new Label("🤖 AI"));
        _notebook.AppendPage(PlaceholderPage("Tools", "QR, kata sandi, berbagi file WiFi, forensik."), new Label("🧰 Tools"));
        vbox.PackStart(_notebook, true, true, 0);

        _statusLabel = new Label("Chromium (CEF 120) siap") { Halign = Align.Start, Margin = 8 };
        vbox.PackStart(_statusLabel, false, false, 0);

        // Event browser (di sini supaya _addressEntry/_statusLabel sudah ada).
        _browserView.AddressChanged += url =>
            Application.Invoke((_, _) => _addressEntry.Text = url);
        _browserView.LoadingChanged += (loading, _, _) =>
            Application.Invoke((_, _) => _statusLabel.Text = loading ? "Memuat…" : "Selesai");
        _browserView.MediaFound += json =>
            Application.Invoke((_, _) => _statusLabel.Text = "Media ditemukan: " + json);
        _browserView.ShareRequested += json =>
            Application.Invoke((_, _) => _statusLabel.Text = "Share Terabox: " + json);

        Add(vbox);
        DeleteEvent += (_, _) => Application.Quit();
    }

    private static Widget PlaceholderPage(string title, string desc)
    {
        var box = new Box(Orientation.Vertical, 8) { Margin = 16 };
        box.PackStart(new Label(title) { Halign = Align.Start }, false, false, 0);
        box.PackStart(new Label(desc) { Halign = Align.Start }, false, false, 0);
        return box;
    }

    private void Navigate()
    {
        var url = _addressEntry.Text.Trim();
        if (url.Length == 0) return;
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;
        _addressEntry.Text = url;
        _browserView.Load(url);
    }
}
