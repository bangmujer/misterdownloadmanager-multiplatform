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
    private readonly DownloadManager _downloads = new();
    private readonly Box _downloadsBox;
    private readonly Box _historyBox;
    private readonly Box _myFilesBox;
    private string _lastMediaJson = string.Empty;

    public MainWindow(string startUrl) : base("Mister Download Manager")
    {
        SetDefaultSize(1280, 800);
        SetPosition(WindowPosition.Center);

        var vbox = new Box(Orientation.Vertical, 0);

        // Header bar ala Adwaita
        var header = new HeaderBar { Title = "Mister Download Manager", Subtitle = "v0.4.0 — native GTK", ShowCloseButton = true };
        Titlebar = header;

        // Antrean unduhan (Mdm.Core): pulihkan antrean yang belum selesai.
        _downloads.Load();
        _downloads.JobsChanged += () =>
            Application.Invoke((_, _) => { RefreshDownloads(); RefreshHistory(); });

        // Browser view dibuat dulu — tombol toolbar memanggilnya.
        _browserView = new CefBrowserView(startUrl);

        // Address bar (Browser)
        var toolbar = new Box(Orientation.Horizontal, 6) { Margin = 8 };
        var backBtn = new Button("←");
        var fwdBtn = new Button("→");
        var reloadBtn = new Button("⟳");
        _addressEntry = new Entry { Text = startUrl, Hexpand = true };
        var goBtn = new Button("Buka");
        var dlBtn = new Button("Unduh video");
        backBtn.Clicked += (_, _) => _browserView.GoBack();
        fwdBtn.Clicked += (_, _) => _browserView.GoForward();
        reloadBtn.Clicked += (_, _) => _browserView.Reload();
        goBtn.Clicked += (_, _) => Navigate();
        dlBtn.Clicked += (_, _) => DownloadVideo();
        _addressEntry.Activated += (_, _) => Navigate();
        toolbar.PackStart(backBtn, false, false, 0);
        toolbar.PackStart(fwdBtn, false, false, 0);
        toolbar.PackStart(reloadBtn, false, false, 0);
        toolbar.PackStart(_addressEntry, true, true, 0);
        toolbar.PackStart(goBtn, false, false, 0);
        toolbar.PackStart(dlBtn, false, false, 0);
        vbox.PackStart(toolbar, false, false, 0);

        // 6 tab (sama seperti Flutter: Browser, Unduh, Riwayat, Musik, AI, Tools)
        _notebook = new Notebook();

        _notebook.AppendPage(_browserView, new Label("🌐 Browser"));

        // Tab Unduh: antrean + progres.
        var dlScroll = new ScrolledWindow();
        _downloadsBox = new Box(Orientation.Vertical, 8) { Margin = 16 };
        dlScroll.Add(_downloadsBox);
        _notebook.AppendPage(dlScroll, new Label("⬇ Unduh"));

        // Tab Riwayat: riwayat + File Saya.
        var histScroll = new ScrolledWindow();
        var histOuter = new Box(Orientation.Vertical, 8) { Margin = 16 };
        var histHeader = new Box(Orientation.Horizontal, 8);
        histHeader.PackStart(new Label("Riwayat") { Halign = Align.Start }, false, false, 0);
        var openFolderBtn = new Button("Buka folder unduhan");
        openFolderBtn.Clicked += (_, _) => OpenPath(DownloadPaths.DownloadFolder);
        var clearHistBtn = new Button("Hapus riwayat");
        clearHistBtn.Clicked += (_, _) => { HistoryStore.Clear(); RefreshHistory(); };
        histHeader.PackStart(openFolderBtn, false, false, 0);
        histHeader.PackStart(clearHistBtn, false, false, 0);
        histOuter.PackStart(histHeader, false, false, 0);
        _historyBox = new Box(Orientation.Vertical, 4);
        histOuter.PackStart(_historyBox, false, false, 0);
        histOuter.PackStart(new Label("File Saya") { Halign = Align.Start }, false, false, 0);
        _myFilesBox = new Box(Orientation.Vertical, 4);
        histOuter.PackStart(_myFilesBox, false, false, 0);
        histScroll.Add(histOuter);
        _notebook.AppendPage(histScroll, new Label("🕘 Riwayat"));

        _notebook.AppendPage(PlaceholderPage("Musik", "Pemutar musik + shuffle/repeat."), new Label("🎵 Musik"));
        _notebook.AppendPage(PlaceholderPage("AI", "Asisten AI + lampiran."), new Label("🤖 AI"));
        _notebook.AppendPage(PlaceholderPage("Tools", "QR, kata sandi, berbagi file WiFi, forensik."), new Label("🧰 Tools"));
        _notebook.SwitchPage += (_, _) =>
        {
            if (_notebook.CurrentPage == 1) RefreshDownloads();
            if (_notebook.CurrentPage == 2) RefreshHistory();
        };
        vbox.PackStart(_notebook, true, true, 0);

        _statusLabel = new Label("Chromium (CEF 120) siap") { Halign = Align.Start, Margin = 8 };
        vbox.PackStart(_statusLabel, false, false, 0);

        // Event browser (di sini supaya _addressEntry/_statusLabel sudah ada).
        _browserView.AddressChanged += url =>
            Application.Invoke((_, _) => _addressEntry.Text = url);
        _browserView.LoadingChanged += (loading, _, _) =>
            Application.Invoke((_, _) => _statusLabel.Text = loading ? "Memuat…" : "Selesai");
        _browserView.MediaFound += json =>
            Application.Invoke((_, _) =>
            {
                _lastMediaJson = json;
                _statusLabel.Text = "Media ditemukan: " + json;
            });
        _browserView.ShareRequested += json =>
            Application.Invoke((_, _) => _statusLabel.Text = "Share Terabox: " + json);

        Add(vbox);
        DeleteEvent += (_, _) => Application.Quit();
        RefreshDownloads();
        RefreshHistory();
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

    private void DownloadVideo()
    {
        if (_lastMediaJson.Length == 0)
        {
            _statusLabel.Text = "Belum ada media terdeteksi di halaman ini.";
            return;
        }
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(_lastMediaJson);
            var root = doc.RootElement;
            var url = root.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "video" : "video";
            if (url.Length == 0)
            {
                _statusLabel.Text = "Media terdeteksi tapi tanpa URL.";
                return;
            }
            var title = TitleFromUrl(url);
            var ext = ExtFromUrl(url);
            _downloads.Enqueue(title, url, ext, 0, type == "video" ? "Video" : "Link");
            _statusLabel.Text = "Ditambahkan ke antrean: " + title;
            _notebook.CurrentPage = 1; // Pindah ke tab Unduh.
        }
        catch (System.Text.Json.JsonException)
        {
            _statusLabel.Text = "Media terakhir tidak bisa dibaca.";
        }
    }

    private static string TitleFromUrl(string url)
    {
        try
        {
            var uri = new Uri(url);
            var last = Uri.UnescapeDataString(uri.Segments.LastOrDefault() ?? "video");
            var q = last.IndexOf('?');
            if (q >= 0) last = last[..q];
            if (last.Length == 0) last = uri.Host;
            return DownloadPaths.SanitizeName(last);
        }
        catch
        {
            return "video";
        }
    }

    private static string ExtFromUrl(string url)
    {
        try
        {
            var path = new Uri(url).AbsolutePath;
            var dot = path.LastIndexOf('.');
            if (dot < 0) return "";
            var ext = path[(dot + 1)..];
            if (ext.Length is < 1 or > 5 || !ext.All(char.IsLetterOrDigit)) return "";
            return ext.ToLowerInvariant();
        }
        catch
        {
            return "";
        }
    }

    // --- Tab Unduh: daftar pekerjaan dibangun ulang tiap JobsChanged. ---
    private void RefreshDownloads()
    {
        foreach (var child in _downloadsBox.Children.ToArray()) _downloadsBox.Remove(child);
        var jobs = _downloads.Jobs.ToList();
        var running = jobs.Count(j => j.Status == DownloadStatus.Downloading);
        var queued = jobs.Count(j => j.Status == DownloadStatus.Queued);
        _downloadsBox.PackStart(new Label(jobs.Count == 0
            ? "Belum ada unduhan. Buka halaman video, lalu tekan “Unduh video”."
            : $"{running} berjalan, {queued} antre, {jobs.Count} total")
        { Halign = Align.Start }, false, false, 0);
        foreach (var job in jobs)
        {
            var frame = new Frame();
            var stack = new Box(Orientation.Vertical, 4) { Margin = 8 };
            stack.PackStart(new Label(job.Title) { Halign = Align.Start }, false, false, 0);
            var status = job.Status switch
            {
                DownloadStatus.Downloading =>
                    $"Mengunduh… {job.Progress:P0} • {DownloadEngine.FormatBytes(job.Received)} / {DownloadEngine.FormatBytes(job.Size)}" +
                    (job.SpeedBps > 0 ? $" • {DownloadEngine.FormatBytes(job.SpeedBps)}/s" : ""),
                DownloadStatus.Queued => "Antre…",
                DownloadStatus.Paused => $"Jeda • {DownloadEngine.FormatBytes(job.Received)} / {DownloadEngine.FormatBytes(job.Size)}",
                DownloadStatus.Completed => $"Selesai • {DownloadEngine.FormatBytes(job.Size)}",
                DownloadStatus.Failed => "Gagal: " + (job.Error ?? "tidak diketahui"),
                _ => job.Status.ToString(),
            };
            stack.PackStart(new Label(status) { Halign = Align.Start }, false, false, 0);
            if (job.Status is DownloadStatus.Downloading or DownloadStatus.Paused or DownloadStatus.Queued)
            {
                stack.PackStart(new ProgressBar { Fraction = job.Progress }, false, false, 0);
            }
            var buttons = new Box(Orientation.Horizontal, 6);
            if (job.Status == DownloadStatus.Downloading)
            {
                var b = new Button("Jeda");
                b.Clicked += (_, _) => _downloads.Pause(job);
                buttons.PackStart(b, false, false, 0);
            }
            if (job.Status is DownloadStatus.Paused or DownloadStatus.Failed)
            {
                var b = new Button("Lanjut");
                b.Clicked += (_, _) => _downloads.Resume(job);
                buttons.PackStart(b, false, false, 0);
            }
            if (job.Status != DownloadStatus.Completed)
            {
                var b = new Button("Batal");
                b.Clicked += (_, _) => _downloads.Cancel(job);
                buttons.PackStart(b, false, false, 0);
            }
            if (job.Status == DownloadStatus.Completed && job.FilePath != null)
            {
                var path = job.FilePath;
                var b = new Button("Buka file");
                b.Clicked += (_, _) => OpenPath(path);
                buttons.PackStart(b, false, false, 0);
            }
            stack.PackStart(buttons, false, false, 0);
            frame.Add(stack);
            _downloadsBox.PackStart(frame, false, false, 0);
        }
        var clearBtn = new Button("Bersihkan selesai");
        clearBtn.Clicked += (_, _) => _downloads.ClearCompleted();
        _downloadsBox.PackStart(clearBtn, false, false, 0);
        _downloadsBox.ShowAll();
    }

    // --- Tab Riwayat + File Saya ---
    private void RefreshHistory()
    {
        foreach (var child in _historyBox.Children.ToArray()) _historyBox.Remove(child);
        var items = HistoryStore.Load();
        if (items.Count == 0)
        {
            _historyBox.PackStart(new Label("Belum ada riwayat unduhan.") { Halign = Align.Start }, false, false, 0);
        }
        foreach (var item in items)
        {
            var row = new Box(Orientation.Horizontal, 8);
            row.PackStart(new Label($"{item.Title} • {DownloadEngine.FormatBytes(item.Size)} • {item.Date:dd MMM yyyy HH:mm} • {item.Platform}") { Halign = Align.Start }, false, false, 0);
            if (item.Path.Length > 0)
            {
                var path = item.Path;
                var b = new Button("Buka");
                b.Clicked += (_, _) => OpenPath(path);
                row.PackStart(b, false, false, 0);
            }
            _historyBox.PackStart(row, false, false, 0);
        }

        foreach (var child in _myFilesBox.Children.ToArray()) _myFilesBox.Remove(child);
        var dir = DownloadPaths.DownloadFolder;
        var files = Directory.Exists(dir)
            ? Directory.GetFiles(dir).OrderByDescending(f => new FileInfo(f).LastWriteTime).ToList()
            : new List<string>();
        if (files.Count == 0)
        {
            _myFilesBox.PackStart(new Label("Folder unduhan masih kosong.") { Halign = Align.Start }, false, false, 0);
        }
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            var row = new Box(Orientation.Horizontal, 8);
            row.PackStart(new Label($"{info.Name} • {DownloadEngine.FormatBytes(info.Length)}") { Halign = Align.Start }, false, false, 0);
            var path = file;
            var b = new Button("Buka");
            b.Clicked += (_, _) => OpenPath(path);
            row.PackStart(b, false, false, 0);
            _myFilesBox.PackStart(row, false, false, 0);
        }
        _historyBox.ShowAll();
        _myFilesBox.ShowAll();
    }

    private static void OpenPath(string path)
    {
        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // File/folder sudah dipindah atau tidak bisa dibuka — abaikan.
        }
    }
}
