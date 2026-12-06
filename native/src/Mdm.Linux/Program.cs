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
    private readonly Box _jobsBox;
    private readonly Box _candidatesBox;
    private readonly Entry _linkEntry;
    private readonly Label _resolveStatus;
    private readonly Box _historyBox;
    private readonly Box _myFilesBox;
    private string _lastMediaJson = string.Empty;
    // AI (slice 5)
    private readonly Box _aiMessagesBox;
    private readonly ComboBoxText _aiSessionBox;
    private readonly Entry _aiInput;
    private readonly Box _aiAttachmentRow;
    private readonly Label _aiAttachmentName;
    private AiSettings _aiSettings = new();
    private List<AiSession> _aiSessions = new();
    private AiSession? _aiCurrent;
    private AiAttachment? _aiAttachment;
    private bool _aiBusy;
    // Tools (slice 5)
    private readonly Box _connectionsRow;
    private readonly Entry _toolsNdusEntry;
    private readonly Entry _toolsCobaltEntry;
    private readonly Button _toolsClearHistoryBtn;
    private readonly Box _toolsList;
    private readonly Box _platformNotesBox;
    // File Saya (slice 5)
    private string _myFilesDir = DownloadPaths.DownloadFolder;
    private string _myFilesQuery = "";
    private int _myFilesSort;
    private readonly Entry _myFilesSearch;
    private readonly ComboBoxText _myFilesSortBox;
    private readonly Button _myFilesUpBtn;
    private readonly Label _myFilesPathLabel;

    public MainWindow(string startUrl) : base("Mister Download Manager")
    {
        SetDefaultSize(1280, 800);
        SetPosition(WindowPosition.Center);

        var vbox = new Box(Orientation.Vertical, 0);

        // Header bar ala Adwaita
        var header = new HeaderBar { Title = "Mister Download Manager", Subtitle = "v0.4.0 — native GTK", ShowCloseButton = true };
        Titlebar = header;

        // Antrean unduhan (Mdm.Core): pulihkan antrean yang belum selesai.
        var mdmSettings = MdmSettings.Load();
        _downloads.Connections = mdmSettings.Connections;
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
        var autofillBtn = new Button("🔑 Isi kata sandi");
        autofillBtn.Clicked += (_, _) => Autofill();
        var forensicBtn = new Button("🔍 Forensik");
        forensicBtn.Clicked += (_, _) => ShowForensics();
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
        toolbar.PackStart(autofillBtn, false, false, 0);
        toolbar.PackStart(forensicBtn, false, false, 0);
        vbox.PackStart(toolbar, false, false, 0);

        // 6 tab (sama seperti Flutter: Browser, Unduh, Riwayat, Musik, AI, Tools)
        _notebook = new Notebook();

        _notebook.AppendPage(_browserView, new Label("🌐 Browser"));

        // Tab Unduh: antrean + progres + Tempel Link (slice 3).
        var dlScroll = new ScrolledWindow();
        _downloadsBox = new Box(Orientation.Vertical, 8) { Margin = 16 };
        var linkRow = new Box(Orientation.Horizontal, 8);
        _linkEntry = new Entry { PlaceholderText = "Tempel link (YouTube / MEGA / Terabox / …)", WidthRequest = 420 };
        linkRow.PackStart(_linkEntry, true, true, 0);
        var resolveBtn = new Button("Cari");
        resolveBtn.Clicked += (_, _) => ResolveLink();
        linkRow.PackStart(resolveBtn, false, false, 0);
        var settingsBtn = new Button("Pengaturan");
        settingsBtn.Clicked += (_, _) => ShowSettings();
        linkRow.PackStart(settingsBtn, false, false, 0);
        _downloadsBox.PackStart(linkRow, false, false, 0);
        _resolveStatus = new Label { Halign = Align.Start };
        _downloadsBox.PackStart(_resolveStatus, false, false, 0);
        _candidatesBox = new Box(Orientation.Vertical, 8);
        _downloadsBox.PackStart(_candidatesBox, false, false, 0);
        _jobsBox = new Box(Orientation.Vertical, 8);
        _downloadsBox.PackStart(_jobsBox, false, false, 0);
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
        var myFilesControls = new Box(Orientation.Horizontal, 8);
        _myFilesSearch = new Entry { PlaceholderText = "Cari file…", WidthRequest = 200 };
        _myFilesSearch.Changed += (_, _) => { _myFilesQuery = _myFilesSearch.Text.Trim(); RefreshMyFiles(); };
        myFilesControls.PackStart(_myFilesSearch, false, false, 0);
        _myFilesSortBox = new ComboBoxText();
        _myFilesSortBox.AppendText("Terbaru");
        _myFilesSortBox.AppendText("Nama");
        _myFilesSortBox.AppendText("Ukuran");
        _myFilesSortBox.Active = 0;
        _myFilesSortBox.Changed += (_, _) => { _myFilesSort = _myFilesSortBox.Active; RefreshMyFiles(); };
        myFilesControls.PackStart(_myFilesSortBox, false, false, 0);
        _myFilesUpBtn = new Button("↑");
        _myFilesUpBtn.Clicked += (_, _) =>
        {
            var parent = Directory.GetParent(_myFilesDir);
            if (parent == null) return;
            _myFilesDir = parent.FullName;
            RefreshMyFiles();
        };
        myFilesControls.PackStart(_myFilesUpBtn, false, false, 0);
        var myFilesShareBtn = new Button("📶 Bagikan via WiFi");
        myFilesShareBtn.Clicked += (_, _) => ShowFileSharing();
        myFilesControls.PackStart(myFilesShareBtn, false, false, 0);
        histOuter.PackStart(myFilesControls, false, false, 0);
        _myFilesPathLabel = new Label { Halign = Align.Start };
        histOuter.PackStart(_myFilesPathLabel, false, false, 0);
        _myFilesBox = new Box(Orientation.Vertical, 4);
        histOuter.PackStart(_myFilesBox, false, false, 0);
        histScroll.Add(histOuter);
        _notebook.AppendPage(histScroll, new Label("🕘 Riwayat"));

        _notebook.AppendPage(PlaceholderPage("Musik", "Pemutar musik + shuffle/repeat."), new Label("🎵 Musik"));

        // Tab AI (slice 5): chat OpenAI-compatible + sesi tersimpan.
        var aiScroll = new ScrolledWindow();
        var aiOuter = new Box(Orientation.Vertical, 8) { Margin = 16 };
        var aiTop = new Box(Orientation.Horizontal, 8);
        _aiSessionBox = new ComboBoxText();
        _aiSessionBox.Changed += (_, _) =>
        {
            var i = _aiSessionBox.Active;
            if (i < 0 || i >= _aiSessions.Count) return;
            _aiCurrent = _aiSessions[i];
            RenderAiMessages();
        };
        aiTop.PackStart(_aiSessionBox, true, true, 0);
        var aiNewBtn = new Button("＋");
        aiNewBtn.Clicked += (_, _) => NewAiSession();
        aiTop.PackStart(aiNewBtn, false, false, 0);
        var aiDelBtn = new Button("🗑");
        aiDelBtn.Clicked += (_, _) => DeleteAiSession();
        aiTop.PackStart(aiDelBtn, false, false, 0);
        var aiSettingsBtn = new Button("Pengaturan");
        aiSettingsBtn.Clicked += (_, _) => ShowAiSettings();
        aiTop.PackStart(aiSettingsBtn, false, false, 0);
        aiOuter.PackStart(aiTop, false, false, 0);
        _aiMessagesBox = new Box(Orientation.Vertical, 8);
        aiOuter.PackStart(_aiMessagesBox, true, true, 0);
        _aiAttachmentRow = new Box(Orientation.Horizontal, 8);
        _aiAttachmentName = new Label { Halign = Align.Start };
        _aiAttachmentRow.PackStart(_aiAttachmentName, false, false, 0);
        var aiClearAttBtn = new Button("✕");
        aiClearAttBtn.Clicked += (_, _) => { _aiAttachment = null; _aiAttachmentRow.Hide(); };
        _aiAttachmentRow.PackStart(aiClearAttBtn, false, false, 0);
        aiOuter.PackStart(_aiAttachmentRow, false, false, 0);
        var aiInputRow = new Box(Orientation.Horizontal, 8);
        var aiAttachBtn = new Button("📎");
        aiAttachBtn.Clicked += (_, _) => PickAiAttachment();
        aiInputRow.PackStart(aiAttachBtn, false, false, 0);
        _aiInput = new Entry { PlaceholderText = "Tulis pertanyaan…", Hexpand = true };
        _aiInput.Activated += (_, _) => _ = SendAiAsync();
        aiInputRow.PackStart(_aiInput, true, true, 0);
        var aiSendBtn = new Button("Kirim");
        aiSendBtn.Clicked += (_, _) => _ = SendAiAsync();
        aiInputRow.PackStart(aiSendBtn, false, false, 0);
        aiOuter.PackStart(aiInputRow, false, false, 0);
        aiScroll.Add(aiOuter);
        _notebook.AppendPage(aiScroll, new Label("🤖 AI"));

        // Tab Tools (slice 5): pengaturan + alat + tentang.
        var toolsScroll = new ScrolledWindow();
        var toolsOuter = new Box(Orientation.Vertical, 8) { Margin = 16 };
        toolsOuter.PackStart(new Label("Tools") { Halign = Align.Start }, false, false, 0);
        toolsOuter.PackStart(new Label("Kecepatan unduhan") { Halign = Align.Start }, false, false, 0);
        toolsOuter.PackStart(new Label("Jumlah koneksi paralel per file. File dipecah jadi segmen dan semua segmen diunduh bareng. Kalau server tidak mendukung Range, otomatis balik ke 1 koneksi.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        _connectionsRow = new Box(Orientation.Horizontal, 8);
        toolsOuter.PackStart(_connectionsRow, false, false, 0);
        toolsOuter.PackStart(new Label("Terabox") { Halign = Align.Start }, false, false, 0);
        toolsOuter.PackStart(new Label("Terabox menolak daftar file tanpa login. Isi cookie ndus dari browser yang sudah login Terabox (sekali saja, tersimpan di perangkat).") { Halign = Align.Start, Wrap = true }, false, false, 0);
        _toolsNdusEntry = new Entry();
        toolsOuter.PackStart(_toolsNdusEntry, false, false, 0);
        toolsOuter.PackStart(new Label("Cobalt (Facebook / Instagram / Threads / X / TikTok)") { Halign = Align.Start }, false, false, 0);
        toolsOuter.PackStart(new Label("Server pengambil media. Biarkan bawaan kecuali server itu mati.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        _toolsCobaltEntry = new Entry { Text = "api.cobalt.tools" };
        toolsOuter.PackStart(_toolsCobaltEntry, false, false, 0);
        var toolsSaveBtn = new Button("Simpan pengaturan");
        toolsSaveBtn.Clicked += (_, _) => SaveToolsSettings();
        toolsOuter.PackStart(toolsSaveBtn, false, false, 0);
        toolsOuter.PackStart(new Label("Layanan yang didukung") { Halign = Align.Start }, false, false, 0);
        _platformNotesBox = new Box(Orientation.Vertical, 4);
        toolsOuter.PackStart(_platformNotesBox, false, false, 0);
        toolsOuter.PackStart(new Label("Riwayat") { Halign = Align.Start }, false, false, 0);
        _toolsClearHistoryBtn = new Button("Hapus semua riwayat");
        _toolsClearHistoryBtn.Clicked += (_, _) => { HistoryStore.Clear(); RefreshHistory(); RefreshToolsPage(); };
        toolsOuter.PackStart(_toolsClearHistoryBtn, false, false, 0);
        toolsOuter.PackStart(new Label("Alat") { Halign = Align.Start }, false, false, 0);
        _toolsList = new Box(Orientation.Vertical, 6);
        toolsOuter.PackStart(_toolsList, false, false, 0);
        toolsOuter.PackStart(new Label("Tentang") { Halign = Align.Start }, false, false, 0);
        toolsOuter.PackStart(new Label("Mister Download Manager v0.4.0 — port native (Windows WPF, Linux GTK, Android Kotlin) dari MDM iOS (Swift/SwiftUI).\n\nYang sudah ada: browser + downloader (YouTube, MEGA, Terabox, sosial via Cobalt, cloud, short-link resolver) + riwayat unduhan + AI + kata sandi + QR + forensik + berbagi file WiFi.\n\nYang belum di-port: pemutar media / musik (slice 4, ditunda atas arahan Ruslim).") { Halign = Align.Start, Wrap = true }, false, false, 0);
        toolsScroll.Add(toolsOuter);
        _notebook.AppendPage(toolsScroll, new Label("🧰 Tools"));
        _notebook.SwitchPage += (_, _) =>
        {
            if (_notebook.CurrentPage == 1) RefreshDownloads();
            if (_notebook.CurrentPage == 2) RefreshHistory();
            if (_notebook.CurrentPage == 4) RenderAiMessages();
            if (_notebook.CurrentPage == 5) RefreshToolsPage();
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
        BuildToolsPage();
        InitAi();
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
        foreach (var child in _jobsBox.Children.ToArray()) _jobsBox.Remove(child);
        var jobs = _downloads.Jobs.ToList();
        var running = jobs.Count(j => j.Status == DownloadStatus.Downloading);
        var queued = jobs.Count(j => j.Status == DownloadStatus.Queued);
        _jobsBox.PackStart(new Label(jobs.Count == 0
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
            _jobsBox.PackStart(frame, false, false, 0);
        }
        var clearBtn = new Button("Bersihkan selesai");
        clearBtn.Clicked += (_, _) => _downloads.ClearCompleted();
        _jobsBox.PackStart(clearBtn, false, false, 0);
        _jobsBox.ShowAll();
    }

    /// <summary>Tempel Link (slice 3): resolve di thread pool → kandidat di bawah kotak link.</summary>
    private void ResolveLink()
    {
        var raw = _linkEntry.Text.Trim();
        if (raw.Length == 0)
        {
            _resolveStatus.Text = "Tempel dulu linknya.";
            return;
        }
        _resolveStatus.Text = "Mencari…";
        foreach (var child in _candidatesBox.Children.ToArray()) _candidatesBox.Remove(child);
        var settings = MdmSettings.Load();
        Task.Run(() =>
        {
            ResolveResult result;
            try
            {
                result = LinkResolver.ResolveLinkAsync(raw, settings.TeraboxNdus, settings.CobaltInstance).GetAwaiter().GetResult();
            }
            catch (Exception ex)
            {
                Application.Invoke((_, _) =>
                {
                    _resolveStatus.Text = "Gagal: " + ex.Message;
                    RefreshDownloads();
                });
                return;
            }
            Application.Invoke((_, _) =>
            {
                if (result.NeedsTeraboxLogin)
                {
                    _resolveStatus.Text = result.Note ?? "Terabox butuh login.";
                    RefreshDownloads();
                    return;
                }
                if (result.Candidates.Count == 0)
                {
                    _resolveStatus.Text = result.Note ?? "Tidak ada media yang bisa diunduh dari link ini.";
                    RefreshDownloads();
                    return;
                }
                _resolveStatus.Text = LinkResolver.PlatformLabel(result.Platform) + " — " + result.Candidates.Count + " pilihan:";
                foreach (var c in result.Candidates)
                {
                    var box = new Box(Orientation.Vertical, 2) { Margin = 8 };
                    box.PackStart(new Label(c.Title) { Halign = Align.Start }, false, false, 0);
                    box.PackStart(new Label(c.Quality + " • " + c.Ext +
                        (c.Size > 0 ? " • " + DownloadEngine.FormatBytes(c.Size) : "")) { Halign = Align.Start }, false, false, 0);
                    var btn = new Button("Unduh");
                    btn.Clicked += (_, _) =>
                    {
                        DownloadJob job;
                        if (c.IsMegaEncrypted && c.MegaLink != null)
                        {
                            job = _downloads.Enqueue(c.Title, c.Url, c.Ext, c.Size, "MEGA", c.Quality,
                                isMegaEncrypted: true, megaNodeId: c.MegaLink.NodeId,
                                megaKeyB64: Convert.ToBase64String(c.MegaLink.Key));
                        }
                        else
                        {
                            job = _downloads.Enqueue(c.Title, c.Url, c.Ext, c.Size,
                                LinkResolver.PlatformLabel(result.Platform), c.Quality);
                        }
                        _statusLabel.Text = "Ditambahkan ke antrean: " + job.Title;
                        _linkEntry.Text = "";
                        _resolveStatus.Text = "";
                        foreach (var child in _candidatesBox.Children.ToArray()) _candidatesBox.Remove(child);
                        RefreshDownloads();
                    };
                    box.PackStart(btn, false, false, 0);
                    _candidatesBox.PackStart(box, false, false, 0);
                }
                _candidatesBox.ShowAll();
                RefreshDownloads();
            });
        });
    }

    /// <summary>Pengaturan minimal: cookie ndus Terabox + instance Cobalt.</summary>
    private void ShowSettings()
    {
        var settings = MdmSettings.Load();
        var dialog = new Dialog("Pengaturan", this, DialogFlags.Modal);
        dialog.SetDefaultSize(480, 260);
        var content = (Box)dialog.ContentArea;
        content.PackStart(new Label("Cookie ndus Terabox (login di terabox.com, salin dari DevTools → Cookies):") { Halign = Align.Start }, false, false, 4);
        var ndusEntry = new Entry { Text = settings.TeraboxNdus ?? "" };
        content.PackStart(ndusEntry, false, false, 4);
        content.PackStart(new Label("Instance Cobalt (untuk link sosial):") { Halign = Align.Start }, false, false, 4);
        var cobaltEntry = new Entry { Text = settings.CobaltInstance };
        content.PackStart(cobaltEntry, false, false, 4);
        dialog.AddButton("Batal", ResponseType.Cancel);
        dialog.AddButton("Simpan", ResponseType.Accept);
        dialog.ShowAll();
        if (dialog.Run() == (int)ResponseType.Accept)
        {
            settings.TeraboxNdus = string.IsNullOrWhiteSpace(ndusEntry.Text) ? null : ndusEntry.Text.Trim();
            settings.CobaltInstance = string.IsNullOrWhiteSpace(cobaltEntry.Text) ? "api.cobalt.tools" : cobaltEntry.Text.Trim();
            settings.Save();
            _statusLabel.Text = "Pengaturan disimpan.";
        }
        dialog.Destroy();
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

        RefreshMyFiles();
        _historyBox.ShowAll();
    }

    // --- File Saya (slice 5): manajer file folder unduhan — telusuri
    // subfolder, cari, urutkan, buka, salin path, hapus. Putar media
    // menunggu slice 4 (pemutar media ditunda); "Buka" memakai aplikasi
    // sistem untuk file media.
    private void RefreshMyFiles()
    {
        foreach (var child in _myFilesBox.Children.ToArray()) _myFilesBox.Remove(child);
        var root = DownloadPaths.DownloadFolder;
        if (!_myFilesDir.StartsWith(root, StringComparison.OrdinalIgnoreCase)) _myFilesDir = root;
        _myFilesPathLabel.Text = _myFilesDir == root ? "Folder unduhan" : _myFilesDir[root.Length..].TrimStart(System.IO.Path.DirectorySeparatorChar).Replace(System.IO.Path.DirectorySeparatorChar, '/');
        _myFilesUpBtn.Sensitive = _myFilesDir != root;
        var items = new List<FileSystemInfo>();
        try
        {
            var dir = new DirectoryInfo(_myFilesDir);
            items.AddRange(dir.GetDirectories());
            items.AddRange(dir.GetFiles());
        }
        catch { }
        if (_myFilesQuery.Length > 0)
        {
            var q = _myFilesQuery.ToLowerInvariant();
            items = items.Where(i => i.Name.ToLowerInvariant().Contains(q)).ToList();
        }
        items.Sort((a, b) =>
        {
            var aDir = a is DirectoryInfo;
            var bDir = b is DirectoryInfo;
            if (aDir != bDir) return aDir ? -1 : 1;
            return _myFilesSort switch
            {
                1 => string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase),
                2 => (b is FileInfo fb ? fb.Length : 0).CompareTo(a is FileInfo fa ? fa.Length : 0),
                _ => b.LastWriteTime.CompareTo(a.LastWriteTime),
            };
        });
        if (items.Count == 0)
        {
            _myFilesBox.PackStart(new Label(_myFilesQuery.Length > 0 ? "Tidak ada file yang cocok." : "Folder unduhan masih kosong.") { Halign = Align.Start }, false, false, 0);
            _myFilesBox.ShowAll();
            return;
        }
        foreach (var item in items)
        {
            var isDir = item is DirectoryInfo;
            var size = item is FileInfo fi ? fi.Length : 0;
            var row = new Box(Orientation.Horizontal, 8);
            row.PackStart(new Label((isDir ? "📁 " : "📄 ") + item.Name +
                (isDir ? " • Folder" : $" • {DownloadEngine.FormatBytes(size)} • {item.LastWriteTime:dd MMM yyyy HH:mm}")) { Halign = Align.Start }, false, false, 0);
            if (isDir)
            {
                var dir = (DirectoryInfo)item;
                var b = new Button("Buka");
                b.Clicked += (_, _) => { _myFilesDir = dir.FullName; RefreshMyFiles(); };
                row.PackStart(b, false, false, 0);
            }
            else
            {
                var path = item.FullName;
                var b = new Button("Buka");
                b.Clicked += (_, _) => OpenPath(path);
                row.PackStart(b, false, false, 0);
                var copyBtn = new Button("Salin path");
                copyBtn.Clicked += (_, _) => Clipboard.Get(Gdk.Selection.Clipboard).Text = path;
                row.PackStart(copyBtn, false, false, 0);
            }
            var target = item;
            var delBtn = new Button("Hapus");
            delBtn.Clicked += (_, _) => DeleteMyFile(target);
            row.PackStart(delBtn, false, false, 0);
            _myFilesBox.PackStart(row, false, false, 0);
        }
        _myFilesBox.ShowAll();
    }

    private void DeleteMyFile(FileSystemInfo item)
    {
        var dialog = new Dialog("Hapus file?", this, DialogFlags.Modal);
        dialog.AddButton("Batal", ResponseType.Cancel);
        dialog.AddButton("Hapus", ResponseType.Accept);
        ((Box)dialog.ContentArea).PackStart(new Label("Hapus " + item.Name + "?") { Halign = Align.Start }, false, false, 8);
        dialog.ShowAll();
        var ok = dialog.Run() == (int)ResponseType.Accept;
        dialog.Destroy();
        if (!ok) return;
        try
        {
            if (item is DirectoryInfo d) d.Delete(recursive: true);
            else item.Delete();
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Gagal menghapus: " + ex.Message;
        }
        RefreshMyFiles();
    }

    // --- Toolbar browser: isi kata sandi + forensik (slice 5) ---
    private void Autofill()
    {
        var site = _browserView.AutofillForCurrentHost();
        _statusLabel.Text = site == null
            ? "Tidak ada kata sandi tersimpan untuk situs ini."
            : "Kata sandi diisi untuk " + site + ".";
    }

    private void ShowForensics()
    {
        var url = _addressEntry.Text.Trim();
        if (url.Length == 0) url = "https://www.google.com";
        var dialog = new ForensicsDialog(url, js => _browserView.EvalAsync(js), this);
        dialog.Run();
        dialog.Destroy();
        _browserView.RefreshInjectionScript();
    }

    private void ShowFileSharing()
    {
        var dialog = new FileSharingDialog(this);
        dialog.Run();
        dialog.Destroy();
    }

    // --- Tab AI (slice 5) ---
    private void InitAi()
    {
        _aiSettings = AiSettings.Load();
        _aiSessions = AiSessionStore.Load();
        _aiCurrent = _aiSessions.Count > 0 ? _aiSessions[0] : NewAiSession(add: true);
        RefreshAiSessionBox();
        RenderAiMessages();
    }

    private AiSession NewAiSession(bool add)
    {
        var s = new AiSession
        {
            Id = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(),
            Title = "Percakapan baru",
            UpdatedAt = DateTime.Now,
        };
        if (add) _aiSessions.Insert(0, s);
        return s;
    }

    private void RefreshAiSessionBox()
    {
        _aiSessionBox.RemoveAll();
        foreach (var s in _aiSessions) _aiSessionBox.AppendText(s.Title);
        _aiSessionBox.Active = _aiCurrent == null ? -1 : _aiSessions.IndexOf(_aiCurrent);
    }

    private void RenderAiMessages()
    {
        foreach (var child in _aiMessagesBox.Children.ToArray()) _aiMessagesBox.Remove(child);
        var messages = _aiCurrent?.Messages ?? new List<AiMessage>();
        if (messages.Count == 0)
        {
            _aiMessagesBox.PackStart(new Label("Tanya apa saja.\nLampirkan 1 foto/file per pertanyaan.") { Halign = Align.Start }, false, false, 0);
            _aiMessagesBox.ShowAll();
            return;
        }
        foreach (var m in messages)
        {
            var isUser = m.Role == "user";
            var frame = new Frame();
            var stack = new Box(Orientation.Vertical, 2) { Margin = 8 };
            if (m.AttachmentName != null)
            {
                stack.PackStart(new Label("📎 " + m.AttachmentName) { Halign = Align.Start }, false, false, 0);
            }
            var text = new Label(m.Content) { Halign = Align.Start, Wrap = true, Selectable = true };
            stack.PackStart(text, false, false, 0);
            if (!isUser && (m.PromptTokens != null || m.CompletionTokens != null))
            {
                stack.PackStart(new Label($"Token: {m.PromptTokens?.ToString() ?? "?"} in / {m.CompletionTokens?.ToString() ?? "?"} out") { Halign = Align.Start }, false, false, 0);
            }
            frame.Add(stack);
            _aiMessagesBox.PackStart(frame, false, false, 0);
        }
        if (_aiBusy)
        {
            _aiMessagesBox.PackStart(new Label("AI sedang mengetik…") { Halign = Align.Start }, false, false, 0);
        }
        _aiMessagesBox.ShowAll();
    }

    private async Task SendAiAsync()
    {
        var text = _aiInput.Text.Trim();
        if ((text.Length == 0 && _aiAttachment == null) || _aiBusy) return;
        if (!new AiClient(_aiSettings).Configured)
        {
            ShowAiSettings();
            _statusLabel.Text = "Isi base URL + kunci API dulu (tab AI → Pengaturan).";
            return;
        }
        var session = _aiCurrent ?? NewAiSession(add: true);
        _aiCurrent = session;
        var attachment = _aiAttachment;
        var userMsg = new AiMessage
        {
            Role = "user",
            Content = text.Length > 0 ? text : (attachment != null ? "Lampiran: " + attachment.Name : ""),
            AttachmentName = attachment?.Name,
            AttachmentMime = attachment?.Mime,
            AttachmentB64 = attachment?.B64,
        };
        session.Messages.Add(userMsg);
        if (session.Messages.Count == 1 && text.Length > 0)
        {
            session.Title = text.Length > 40 ? text[..40] + "…" : text;
        }
        _aiInput.Text = "";
        _aiAttachment = null;
        _aiAttachmentRow.Hide();
        _aiBusy = true;
        RenderAiMessages();
        RefreshAiSessionBox();
        try
        {
            using var client = new AiClient(_aiSettings);
            var result = await client.ChatAsync(session.Messages,
                attachment: attachment != null && userMsg.AttachmentB64 == null ? attachment : null);
            session.Messages.Add(new AiMessage
            {
                Role = "assistant",
                Content = result.Text.Length == 0 ? "(AI tidak mengembalikan teks.)" : result.Text,
                PromptTokens = result.PromptTokens,
                CompletionTokens = result.CompletionTokens,
            });
        }
        catch (Exception ex)
        {
            session.Messages.Add(new AiMessage
            {
                Role = "assistant",
                Content = "Gagal: " + ex.Message,
            });
        }
        _aiBusy = false;
        await PersistAiAsync();
        Application.Invoke((_, _) => RenderAiMessages());
    }

    private async Task PersistAiAsync()
    {
        if (_aiCurrent == null) return;
        _aiCurrent.UpdatedAt = DateTime.Now;
        if (!_aiSessions.Any(s => s.Id == _aiCurrent.Id)) _aiSessions.Insert(0, _aiCurrent);
        _aiSessions.Sort((a, b) => b.UpdatedAt.CompareTo(a.UpdatedAt));
        await Task.Run(() => AiSessionStore.Save(_aiSessions));
    }

    private void NewAiSession()
    {
        _aiCurrent = NewAiSession(add: true);
        RefreshAiSessionBox();
        RenderAiMessages();
        _ = PersistAiAsync();
    }

    private void DeleteAiSession()
    {
        if (_aiCurrent == null) return;
        _aiSessions.RemoveAll(s => s.Id == _aiCurrent.Id);
        _aiCurrent = _aiSessions.Count > 0 ? _aiSessions[0] : null;
        RefreshAiSessionBox();
        RenderAiMessages();
        _ = Task.Run(() => AiSessionStore.Save(_aiSessions));
    }

    private void PickAiAttachment()
    {
        var dialog = new FileChooserDialog("Lampirkan foto/file", this, FileChooserAction.Open,
            "Batal", ResponseType.Cancel, "Pilih", ResponseType.Accept);
        if (dialog.Run() == (int)ResponseType.Accept)
        {
            try
            {
                _aiAttachment = AiAttachment.Prepare(dialog.Filename);
                _aiAttachmentName.Text = "📎 " + _aiAttachment.Name;
                _aiAttachmentRow.ShowAll();
            }
            catch (Exception ex)
            {
                _statusLabel.Text = "Gagal membaca lampiran: " + ex.Message;
            }
        }
        dialog.Destroy();
    }

    private void ShowAiSettings()
    {
        var dialog = new Dialog("Pengaturan AI", this, DialogFlags.Modal);
        dialog.SetDefaultSize(520, 340);
        var content = (Box)dialog.ContentArea;
        content.PackStart(new Label("Base URL (OpenAI-compatible):") { Halign = Align.Start }, false, false, 4);
        var baseEntry = new Entry { Text = _aiSettings.BaseUrl };
        content.PackStart(baseEntry, false, false, 4);
        content.PackStart(new Label("Kunci API:") { Halign = Align.Start }, false, false, 4);
        var keyEntry = new Entry { Text = _aiSettings.ApiKey, Visibility = false };
        content.PackStart(keyEntry, false, false, 4);
        content.PackStart(new Label("Model (mis. gpt-4o-mini):") { Halign = Align.Start }, false, false, 4);
        var modelEntry = new Entry { Text = _aiSettings.Model };
        content.PackStart(modelEntry, false, false, 4);
        var msg = new Label("Kunci disimpan aman di perangkat. Provider tidak dibundel — pakai kunci API sendiri.") { Halign = Align.Start, Wrap = true };
        content.PackStart(msg, false, false, 4);
        dialog.AddButton("Muat daftar model", ResponseType.Apply);
        dialog.AddButton("Batal", ResponseType.Cancel);
        dialog.AddButton("Simpan", ResponseType.Accept);
        dialog.ShowAll();
        while (true)
        {
            var resp = (ResponseType)dialog.Run();
            if (resp == ResponseType.Apply)
            {
                var tmp = new AiSettings { BaseUrl = baseEntry.Text.Trim(), ApiKey = keyEntry.Text.Trim(), Model = modelEntry.Text.Trim() };
                using var client = new AiClient(tmp);
                var models = client.ListModelsAsync().GetAwaiter().GetResult();
                if (models.Count == 0)
                {
                    msg.Text = "Tidak bisa memuat daftar model — isi model manual.";
                    continue;
                }
                var pick = new Dialog("Pilih model", this, DialogFlags.Modal);
                var list = new ListBox();
                foreach (var m in models) list.Add(new Label(m));
                ((Box)pick.ContentArea).PackStart(list, true, true, 0);
                pick.AddButton("Batal", ResponseType.Cancel);
                pick.AddButton("Pilih", ResponseType.Accept);
                pick.ShowAll();
                if (pick.Run() == (int)ResponseType.Accept && list.SelectedRow is ListBoxRow row
                    && row.Child is Label label)
                {
                    modelEntry.Text = label.Text;
                }
                pick.Destroy();
                continue;
            }
            if (resp == ResponseType.Accept)
            {
                _aiSettings = new AiSettings
                {
                    BaseUrl = baseEntry.Text.Trim(),
                    ApiKey = keyEntry.Text.Trim(),
                    Model = modelEntry.Text.Trim(),
                };
                _aiSettings.Save();
                _statusLabel.Text = "Pengaturan AI disimpan.";
            }
            break;
        }
        dialog.Destroy();
    }

    // --- Tab Tools (slice 5) ---
    private static readonly (string Name, string Note)[] PlatformNotesData =
    {
        ("Terabox", "Daftar file butuh login. Isi cookie ndus sekali di bawah ini; tanpa login, unduhan video masih bisa lewat segmen HLS."),
        ("MEGA", "Link publik saja (tanpa akun). File dan folder di-resolve lalu diunduh dengan dekripsi AES-128-CTR; kuota gratis 509 menghentikan unduhan dengan pesan jelas."),
        ("YouTube", "Video + audio diunduh lalu digabung jadi satu .mp4 (H.264). Baris made-for-kids tidak bisa diambil tanpa login."),
        ("Facebook / Instagram / Threads / X / TikTok", "Diambil lewat server Cobalt. Kalau server bawaan mati, ganti instansinya di bawah ini."),
        ("Dropbox / Google Drive / MediaFire / PixelDrain / GoFile", "Link file langsung di-resolve ke URL unduhan final, termasuk token konfirmasi Google Drive."),
        ("Short link", "bit.ly, ouo.io, linkvertise, dan pemendek lain di-follow sampai ke link final sebelum diunduh."),
    };

    private void BuildToolsPage()
    {
        foreach (var n in new[] { 8, 16, 32, 48, 60 })
        {
            var b = new Button(n.ToString());
            var value = n;
            b.Clicked += (_, _) =>
            {
                var s = MdmSettings.Load();
                s.Connections = value;
                s.Save();
                _downloads.Connections = value;
                RefreshToolsPage();
                _statusLabel.Text = "Koneksi paralel: " + value;
            };
            _connectionsRow.PackStart(b, false, false, 0);
        }
        foreach (var (name, note) in PlatformNotesData)
        {
            _platformNotesBox.PackStart(new Label(name) { Halign = Align.Start }, false, false, 0);
            _platformNotesBox.PackStart(new Label(note) { Halign = Align.Start, Wrap = true }, false, false, 0);
        }
        AddToolRow("🔑 Kata Sandi", "Simpan + isi otomatis di browser.", () =>
        {
            var d = new PasswordsDialog(this);
            d.Run();
            d.Destroy();
        });
        AddToolRow("🔲 Pindai QR", "Ketik teks jadi QR, atau pindai dari gambar PNG.", () =>
        {
            var d = new QrDialog(url => _browserView.Load(url), this);
            d.Run();
            d.Destroy();
        });
        AddToolRow("📜 Userscript", "Saklar script + impor file .js.", () =>
        {
            var d = new UserscriptsDialog(this);
            d.Run();
            d.Destroy();
            _browserView.RefreshInjectionScript();
        });
        AddToolRow("🔍 Forensik Web", "Rekaman jaringan halaman ini + ekspor HAR / JSON / HTML.", () => ShowForensics());
        AddToolRow("📶 Bagikan via WiFi", "Server file LAN + kode QR untuk perangkat lain.", () => ShowFileSharing());
        RefreshToolsPage();
    }

    private void AddToolRow(string title, string subtitle, System.Action onClick)
    {
        var b = new Button();
        var stack = new Box(Orientation.Vertical, 2) { Margin = 8 };
        stack.PackStart(new Label(title) { Halign = Align.Start }, false, false, 0);
        stack.PackStart(new Label(subtitle) { Halign = Align.Start, Wrap = true }, false, false, 0);
        b.Add(stack);
        b.Clicked += (_, _) => onClick();
        _toolsList.PackStart(b, false, false, 0);
    }

    private void RefreshToolsPage()
    {
        var s = MdmSettings.Load();
        _toolsNdusEntry.Text = s.TeraboxNdus ?? "";
        _toolsCobaltEntry.Text = s.CobaltInstance;
        var count = HistoryStore.Load().Count;
        _toolsClearHistoryBtn.Label = "Hapus semua riwayat (" + count + ")";
        _toolsClearHistoryBtn.Sensitive = count > 0;
        foreach (var child in _connectionsRow.Children)
        {
            if (child is Button b && int.TryParse(b.Label, out var n))
            {
                b.Label = (n == s.Connections ? "● " : "") + n;
            }
        }
    }

    private void SaveToolsSettings()
    {
        var s = MdmSettings.Load();
        s.TeraboxNdus = string.IsNullOrWhiteSpace(_toolsNdusEntry.Text) ? null : _toolsNdusEntry.Text.Trim();
        s.CobaltInstance = string.IsNullOrWhiteSpace(_toolsCobaltEntry.Text) ? "api.cobalt.tools" : _toolsCobaltEntry.Text.Trim();
        s.Save();
        _statusLabel.Text = "Pengaturan disimpan.";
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
