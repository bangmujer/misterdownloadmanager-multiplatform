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
    private const string HomeUrl = "https://www.google.com";
    private readonly List<BrowserTab> _browserTabs = new();
    private readonly ClosedTabStack _closedTabs = new();
    private BrowserTab? _activeBrowserTab;
    private readonly Box _browserHost;
    private readonly Box _browserTabStrip;
    private readonly Button _reopenTabButton;
    // v0.6.0: bilah cari di halaman.
    private Box _findBar = null!;
    private Entry _findEntry = null!;
    private Label _findCountLabel = null!;
    private string _findText = "";

    private CefBrowserView ActiveBrowserView => _activeBrowserTab!.View;
    private readonly DownloadManager _downloads = new();
    private readonly Box _downloadsBox;
    private readonly Box _candidatesBox;
    private readonly Entry _linkEntry;
    private readonly Label _resolveStatus;
    // Unduh: tabel + detail (paritas v1.1.20)
    private TreeView _dlTree = null!;
    private ListStore _dlStore = null!;
    private Box _dlDetailBox = null!;
    private Label _dlSummary = null!;
    private DownloadFilter _dlFilter = DownloadFilter.All;
    private DownloadSort _dlSort = DownloadSort.Newest;
    private string _dlSearch = "";
    private DownloadCategory? _dlCategory;
    private Entry? _checksumEntry;

    /// <summary>Deteksi link clipboard (v0.6.0, port iOS): tiap link ditawarkan sekali — isi kotak link + status.</summary>
    private ClipboardLinkWatcher? _clipboardWatcher;

    private void StartClipboardWatcher(MdmSettings settings)
    {
        _clipboardWatcher = new ClipboardLinkWatcher(
            () =>
            {
                try
                {
                    var clip = Gtk.Clipboard.Get(Gdk.Atom.Intern("CLIPBOARD", false));
                    return clip.WaitForText();
                }
                catch { return null; }
            },
            settings.ClipboardOfferedLinks);
        _clipboardWatcher.LinkDetected += url => Application.Invoke((_, _) =>
        {
            var s = MdmSettings.Load();
            s.ClipboardOfferedLinks = _clipboardWatcher!.Offered.ToList();
            s.Save();
            if (string.IsNullOrWhiteSpace(_linkEntry.Text))
            {
                _linkEntry.Text = url;
                _resolveStatus.Text = "Link terdeteksi dari clipboard — tekan Cari untuk melihat pilihan.";
            }
            _statusLabel.Text = "Link terdeteksi dari clipboard: " + url;
        });
        GLib.Timeout.Add(2000, () => { _clipboardWatcher?.Poll(); return true; });
    }
    private string? _dlSelectedJobId;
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
    /// <summary>Teks lampiran video/ZIP (v0.6.0): transkrip video / isi teks ZIP, dikirim bersama pesan.</summary>
    private string? _aiAttachmentText;
    private readonly VoiceInput _voiceInput = new();
    private bool _aiBusy;
    // Tools (slice 5)
    private readonly Box _connectionsRow;
    private readonly Entry _toolsNdusEntry;
    private readonly Entry _toolsCobaltEntry;
    private readonly Button _toolsClearHistoryBtn;
    // Tools: workspace (paritas v1.1.20)
    private FlowBox _toolsCardBox = null!;
    private Entry _toolsSearchEntry = null!;
    private ListBox _toolsCategoryBox = null!;
    private Box _toolsDebridBox = null!;
    private readonly Dictionary<DebridService, Entry> _debridKeyEntries = new();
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
        var header = new HeaderBar { Title = "Mister Download Manager", Subtitle = "v0.6.0 — native GTK", ShowCloseButton = true };
        Titlebar = header;

        // Antrean unduhan (Mdm.Core): pulihkan antrean yang belum selesai.
        var mdmSettings = MdmSettings.Load();
        _downloads.Connections = mdmSettings.Connections;
        _downloads.Scheduler = DownloadScheduler.FromSettings(mdmSettings);
        _downloads.Load();
        _downloads.JobsChanged += () =>
            Application.Invoke((_, _) => { RefreshDownloads(); RefreshHistory(); });
        StartClipboardWatcher(mdmSettings);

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
        backBtn.Clicked += (_, _) => ActiveBrowserView.GoBack();
        fwdBtn.Clicked += (_, _) => ActiveBrowserView.GoForward();
        reloadBtn.Clicked += (_, _) => ActiveBrowserView.Reload();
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
        // v0.6.0: mode baca, terjemah, pengaturan situs, cari di halaman.
        var readerBtn = new Button("📖 Mode baca") { TooltipText = "Tampilkan artikel tanpa iklan" };
        readerBtn.Clicked += (_, _) => ShowReaderMode();
        toolbar.PackStart(readerBtn, false, false, 0);
        var translateBtn = new Button("🌐 Terjemahkan") { TooltipText = "Terjemahkan halaman ini" };
        translateBtn.Clicked += (_, _) => TranslatePage();
        toolbar.PackStart(translateBtn, false, false, 0);
        var siteBtn = new Button("⚙ Situs ini") { TooltipText = "Pengaturan untuk situs ini (UA, gambar, JS)" };
        siteBtn.Clicked += (_, _) => ShowSiteSettings();
        toolbar.PackStart(siteBtn, false, false, 0);
        var findBtn = new Button("🔎 Cari") { TooltipText = "Cari di halaman (Ctrl+F)" };
        findBtn.Clicked += (_, _) => ShowFindBar();
        toolbar.PackStart(findBtn, false, false, 0);
        vbox.PackStart(toolbar, false, false, 0);

        // v0.6.0: bilah cari di halaman (tersembunyi sampai Ctrl+F).
        _findBar = new Box(Orientation.Horizontal, 6) { Margin = 8 };
        _findEntry = new Entry { PlaceholderText = "Cari di halaman…", WidthRequest = 240 };
        _findEntry.Changed += (_, _) => OnFindTextChanged();
        _findEntry.KeyPressEvent += (_, e) =>
        {
            if (e.Event.Key == Gdk.Key.Escape) { HideFindBar(); }
            else if (e.Event.Key == Gdk.Key.Return) { FindNext(); }
        };
        _findBar.PackStart(_findEntry, false, false, 0);
        _findCountLabel = new Label("0/0") { Halign = Align.Start };
        _findBar.PackStart(_findCountLabel, false, false, 0);
        var findPrevBtn = new Button("↑") { TooltipText = "Sebelumnya" };
        findPrevBtn.Clicked += (_, _) => FindPrev();
        _findBar.PackStart(findPrevBtn, false, false, 0);
        var findNextBtn = new Button("↓") { TooltipText = "Berikutnya" };
        findNextBtn.Clicked += (_, _) => FindNext();
        _findBar.PackStart(findNextBtn, false, false, 0);
        var findCloseBtn = new Button("✕") { TooltipText = "Tutup (Esc)" };
        findCloseBtn.Clicked += (_, _) => HideFindBar();
        _findBar.PackStart(findCloseBtn, false, false, 0);
        _findBar.Hide();
        vbox.PackStart(_findBar, false, false, 0);

        // Strip tab browser (paritas v1.1.20) — di atas notebook.
        var tabStripRow = new Box(Orientation.Horizontal, 4) { Margin = 8 };
        _browserTabStrip = new Box(Orientation.Horizontal, 4);
        tabStripRow.PackStart(_browserTabStrip, true, true, 0);
        var newTabBtn = new Button("+") { TooltipText = "Tab baru (Ctrl+T)" };
        newTabBtn.Clicked += (_, _) => NewTab(HomeUrl);
        tabStripRow.PackStart(newTabBtn, false, false, 0);
        var incognitoBtn = new Button("◉") { TooltipText = "Tab incognito baru (Ctrl+Shift+N)" };
        incognitoBtn.Clicked += (_, _) => NewTab(HomeUrl, incognito: true);
        tabStripRow.PackStart(incognitoBtn, false, false, 0);
        _reopenTabButton = new Button("↩") { TooltipText = "Buka tab yang ditutup (Ctrl+Shift+T)" };
        _reopenTabButton.Clicked += (_, _) => ReopenClosedTab();
        tabStripRow.PackStart(_reopenTabButton, false, false, 0);
        vbox.PackStart(tabStripRow, false, false, 0);

        // 6 tab (sama seperti Flutter: Browser, Unduh, Riwayat, Musik, AI, Tools)
        _notebook = new Notebook();

        _browserHost = new Box(Orientation.Vertical, 0);
        _notebook.AppendPage(_browserHost, new Label("🌐 Browser"));
        NewTab(startUrl);

        // Tab Unduh: antrean + progres + Tempel Link (slice 3).
        var dlScroll = new ScrolledWindow();
        _downloadsBox = new Box(Orientation.Vertical, 8) { Margin = 16 };
        var linkRow = new Box(Orientation.Horizontal, 8);
        _linkEntry = new Entry { PlaceholderText = "Tempel link (YouTube / MEGA / Terabox / …)", WidthRequest = 420 };
        linkRow.PackStart(_linkEntry, true, true, 0);
        var resolveBtn = new Button("Cari");
        resolveBtn.Clicked += (_, _) => ResolveLink();
        linkRow.PackStart(resolveBtn, false, false, 0);
        _checksumEntry = new Entry { PlaceholderText = "Checksum opsional (MD5/SHA-1/SHA-256)", WidthRequest = 220 };
        linkRow.PackStart(_checksumEntry, false, false, 0);
        var settingsBtn = new Button("Pengaturan");
        settingsBtn.Clicked += (_, _) => ShowSettings();
        linkRow.PackStart(settingsBtn, false, false, 0);
        _downloadsBox.PackStart(linkRow, false, false, 0);
        _resolveStatus = new Label { Halign = Align.Start };
        _downloadsBox.PackStart(_resolveStatus, false, false, 0);
        _candidatesBox = new Box(Orientation.Vertical, 8);
        _downloadsBox.PackStart(_candidatesBox, false, false, 0);
        // Filter + cari + sortir + aksi massal (paritas v1.1.20) + kategori (v0.6.0).
        var dlFilterBar = new Box(Orientation.Horizontal, 8);
        var dlCategoryBox = new ComboBoxText();
        dlCategoryBox.AppendText("Semua kategori");
        dlCategoryBox.AppendText("Video");
        dlCategoryBox.AppendText("Musik");
        dlCategoryBox.AppendText("Dokumen");
        dlCategoryBox.AppendText("Arsip");
        dlCategoryBox.AppendText("Program");
        dlCategoryBox.AppendText("Gambar");
        dlCategoryBox.AppendText("Torrent");
        dlCategoryBox.AppendText("Lainnya");
        dlCategoryBox.Active = 0;
        dlCategoryBox.Changed += (_, _) =>
        {
            _dlCategory = dlCategoryBox.Active switch
            {
                1 => DownloadCategory.Video,
                2 => DownloadCategory.Music,
                3 => DownloadCategory.Documents,
                4 => DownloadCategory.Compressed,
                5 => DownloadCategory.Programs,
                6 => DownloadCategory.Images,
                7 => DownloadCategory.Torrents,
                8 => DownloadCategory.Other,
                _ => null,
            };
            RefreshDownloads();
        };
        dlFilterBar.PackStart(dlCategoryBox, false, false, 0);
        var dlFilterBox = new ComboBoxText();
        dlFilterBox.AppendText("Semua");
        dlFilterBox.AppendText("Aktif");
        dlFilterBox.AppendText("Antre");
        dlFilterBox.AppendText("Jeda");
        dlFilterBox.AppendText("Selesai");
        dlFilterBox.AppendText("Gagal");
        dlFilterBox.Active = 0;
        dlFilterBox.Changed += (_, _) =>
        {
            _dlFilter = dlFilterBox.Active switch
            {
                1 => DownloadFilter.Active,
                2 => DownloadFilter.Queued,
                3 => DownloadFilter.Paused,
                4 => DownloadFilter.Completed,
                5 => DownloadFilter.Failed,
                _ => DownloadFilter.All,
            };
            RefreshDownloads();
        };
        dlFilterBar.PackStart(dlFilterBox, false, false, 0);
        var dlSearchEntry = new Entry { PlaceholderText = "Cari unduhan…", WidthRequest = 240 };
        dlSearchEntry.Changed += (_, _) => { _dlSearch = dlSearchEntry.Text.Trim(); RefreshDownloads(); };
        dlFilterBar.PackStart(dlSearchEntry, false, false, 0);
        var dlSortBox = new ComboBoxText();
        dlSortBox.AppendText("Terbaru");
        dlSortBox.AppendText("Terlama");
        dlSortBox.AppendText("Nama A–Z");
        dlSortBox.AppendText("Terbesar");
        dlSortBox.Active = 0;
        dlSortBox.Changed += (_, _) =>
        {
            _dlSort = dlSortBox.Active switch
            {
                1 => DownloadSort.Oldest,
                2 => DownloadSort.Name,
                3 => DownloadSort.Largest,
                _ => DownloadSort.Newest,
            };
            RefreshDownloads();
        };
        dlFilterBar.PackStart(dlSortBox, false, false, 0);
        var dlPauseAllBtn = new Button("Jeda Semua");
        dlPauseAllBtn.Clicked += (_, _) => _downloads.PauseAll();
        dlFilterBar.PackStart(dlPauseAllBtn, false, false, 0);
        var dlResumeAllBtn = new Button("Lanjutkan Semua");
        dlResumeAllBtn.Clicked += (_, _) => _downloads.StartAll();
        dlFilterBar.PackStart(dlResumeAllBtn, false, false, 0);
        var dlClearBtn = new Button("Bersihkan selesai");
        dlClearBtn.Clicked += (_, _) => _downloads.ClearCompleted();
        dlFilterBar.PackStart(dlClearBtn, false, false, 0);
        _downloadsBox.PackStart(dlFilterBar, false, false, 0);
        _dlSummary = new Label { Halign = Align.Start };
        _downloadsBox.PackStart(_dlSummary, false, false, 0);
        // Tabel + panel detail (Paned horizontal).
        var dlPaned = new Paned(Orientation.Horizontal);
        _dlStore = new ListStore(typeof(string), typeof(string), typeof(string), typeof(string), typeof(int), typeof(string), typeof(string));
        _dlTree = new TreeView(_dlStore);
        _dlTree.HeadersVisible = true;
        var statusRenderer = new CellRendererText();
        var colStatus = new TreeViewColumn("Status", statusRenderer, "text", 0);
        colStatus.AddAttribute(statusRenderer, "foreground", 6);
        _dlTree.AppendColumn(colStatus);
        var nameRenderer = new CellRendererText();
        var colName = new TreeViewColumn("Unduhan", nameRenderer, "markup", 1);
        colName.Expand = true;
        _dlTree.AppendColumn(colName);
        var pctRenderer = new CellRendererText { Xalign = 1 };
        _dlTree.AppendColumn(new TreeViewColumn("Kemajuan", pctRenderer, "text", 2));
        _dlTree.AppendColumn(new TreeViewColumn("Kecepatan / Status", new CellRendererText(), "text", 3));
        var progRenderer = new CellRendererProgress();
        _dlTree.AppendColumn(new TreeViewColumn("Progres", progRenderer, "value", 4));
        _dlTree.Selection.Changed += (_, _) => OnDownloadSelected();
        _dlTree.ButtonPressEvent += (_, e) =>
        {
            if (e.Event.Button != 3) return;
            if (_dlTree.GetPathAtPos((int)e.Event.X, (int)e.Event.Y, out var path, out TreeViewColumn _))
            {
                _dlTree.Selection.SelectPath(path);
                ShowDownloadMenu(e.Event);
            }
        };
        var dlTreeScroll = new ScrolledWindow();
        dlTreeScroll.Add(_dlTree);
        dlPaned.Pack1(dlTreeScroll, true, true);
        var dlDetailScroll = new ScrolledWindow();
        _dlDetailBox = new Box(Orientation.Vertical, 8) { Margin = 12 };
        dlDetailScroll.Add(_dlDetailBox);
        dlPaned.Pack2(dlDetailScroll, false, true);
        dlPaned.Position = 700;
        _downloadsBox.PackStart(dlPaned, true, true, 0);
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
        aiClearAttBtn.Clicked += (_, _) => { _aiAttachment = null; _aiAttachmentText = null; _aiAttachmentRow.Hide(); };
        _aiAttachmentRow.PackStart(aiClearAttBtn, false, false, 0);
        aiOuter.PackStart(_aiAttachmentRow, false, false, 0);
        var aiInputRow = new Box(Orientation.Horizontal, 8);
        var aiAttachBtn = new Button("📎");
        aiAttachBtn.Clicked += (_, _) => PickAiAttachment();
        aiInputRow.PackStart(aiAttachBtn, false, false, 0);
        // v0.6.0: input suara (ffmpeg + Whisper).
        var aiMicBtn = new Button("🎙");
        aiMicBtn.Clicked += (_, _) => _ = AiMicAsync(aiMicBtn);
        aiInputRow.PackStart(aiMicBtn, false, false, 0);
        _aiInput = new Entry { PlaceholderText = "Tulis pertanyaan…", Hexpand = true };
        _aiInput.Activated += (_, _) => _ = SendAiAsync();
        aiInputRow.PackStart(_aiInput, true, true, 0);
        var aiSendBtn = new Button("Kirim");
        aiSendBtn.Clicked += (_, _) => _ = SendAiAsync();
        aiInputRow.PackStart(aiSendBtn, false, false, 0);
        aiOuter.PackStart(aiInputRow, false, false, 0);
        // v0.6.0: mode agen AI (alat butuh persetujuan per panggilan).
        var aiAgentCheck = new CheckButton("Mode agen (AI boleh memakai alat, tiap alat minta izin)")
        {
            Active = MdmSettings.Load().AiAgentEnabled,
        };
        aiAgentCheck.Toggled += (_, _) =>
        {
            var settings = MdmSettings.Load();
            settings.AiAgentEnabled = aiAgentCheck.Active;
            settings.Save();
            _statusLabel.Text = settings.AiAgentEnabled
                ? "Mode agen aktif — tiap alat AI minta izin dulu."
                : "Mode agen mati.";
        };
        aiOuter.PackStart(aiAgentCheck, false, false, 0);
        aiScroll.Add(aiOuter);
        _notebook.AppendPage(aiScroll, new Label("🤖 AI"));

        // Tab Tools: workspace kategori + kartu (paritas v1.1.20).
        var toolsPaned = new Paned(Orientation.Horizontal);
        var toolsLeft = new Box(Orientation.Vertical, 8) { Margin = 16 };
        toolsLeft.PackStart(new Label("Tools") { Halign = Align.Start }, false, false, 0);
        _toolsCategoryBox = new ListBox();
        foreach (var cat in new[] { "Semua", "Unduhan", "Developer", "Privasi", "Jaringan" })
            _toolsCategoryBox.Add(new Label(cat) { Halign = Align.Start, Margin = 8 });
        _toolsCategoryBox.RowSelected += (_, _) => RefreshToolsCards();
        toolsLeft.PackStart(_toolsCategoryBox, false, false, 0);
        toolsLeft.PackStart(new Label("Torrent dan Debrid masih eksperimental.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        toolsPaned.Pack1(toolsLeft, false, true);
        var toolsScroll = new ScrolledWindow();
        var toolsOuter = new Box(Orientation.Vertical, 8) { Margin = 16 };
        _toolsSearchEntry = new Entry { PlaceholderText = "Cari alat…" };
        _toolsSearchEntry.Changed += (_, _) => RefreshToolsCards();
        toolsOuter.PackStart(_toolsSearchEntry, false, false, 0);
        _toolsCardBox = new FlowBox { RowSpacing = 8, ColumnSpacing = 8, SelectionMode = SelectionMode.None };
        toolsOuter.PackStart(_toolsCardBox, false, false, 0);
        toolsOuter.PackStart(new Label("Pengaturan") { Halign = Align.Start }, false, false, 0);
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
        toolsOuter.PackStart(new Label("Debrid") { Halign = Align.Start }, false, false, 0);
        toolsOuter.PackStart(new Label("Kunci API layanan debrid (dipakai LinkResolver untuk link premium). Kosongkan untuk menghapus.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        _toolsDebridBox = new Box(Orientation.Vertical, 4);
        toolsOuter.PackStart(_toolsDebridBox, false, false, 0);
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
        toolsOuter.PackStart(new Label("Tentang") { Halign = Align.Start }, false, false, 0);
        toolsOuter.PackStart(new Label("Mister Download Manager v0.6.0 — port native (Windows WPF, Linux GTK, Android Kotlin) dari MDM iOS (Swift/SwiftUI).\n\nYang sudah ada: browser + downloader (YouTube, MEGA, Terabox, sosial via Cobalt, cloud, short-link resolver) + riwayat unduhan + AI + kata sandi + QR + forensik + berbagi file WiFi.\n\nYang belum di-port: pemutar media / musik (slice 4, ditunda atas arahan Ruslim).") { Halign = Align.Start, Wrap = true }, false, false, 0);
        toolsScroll.Add(toolsOuter);
        toolsPaned.Pack2(toolsScroll, true, true);
        toolsPaned.Position = 220;
        _notebook.AppendPage(toolsPaned, new Label("🧰 Tools"));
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

        // --- Tab browser + buka-ulang tab (paritas v1.1.20) ---
        // Event browser dipasang per tab di NewTab (di sini supaya
        // _addressEntry/_statusLabel sudah ada — dulu di konstruktor).
        Add(vbox);
        DeleteEvent += (_, _) => Application.Quit();
        KeyPressEvent += (_, e) =>
        {
            var ctrl = (e.Event.State & Gdk.ModifierType.ControlMask) != 0;
            var shift = (e.Event.State & Gdk.ModifierType.ShiftMask) != 0;
            if (!ctrl) return;
            if (e.Event.Key == Gdk.Key.t && !shift) NewTab(HomeUrl);
            else if (e.Event.Key == Gdk.Key.t && shift) ReopenClosedTab();
            else if (e.Event.Key == Gdk.Key.n && shift) NewTab(HomeUrl, incognito: true);
            else if (e.Event.Key == Gdk.Key.f && !shift) ShowFindBar();
            else if (e.Event.Key == Gdk.Key.w && !shift && _activeBrowserTab != null) CloseTab(_activeBrowserTab);
        };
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

    // --- Tab browser + buka-ulang tab (paritas v1.1.20) ---
    /// <summary>Tab baru; incognito = request context terpisah tanpa cache persisten (v0.6.0, port iOS).</summary>
    private BrowserTab NewTab(string url, bool incognito = false, string? groupId = null)
    {
        CefRequestContext? rc = null;
        if (incognito)
        {
            // RequestContext tanpa CachePath = penyimpanan in-memory (ala incognito Chrome).
            rc = CefRequestContext.CreateContext(new CefRequestContextSettings { CachePath = "" }, null);
        }
        var view = new CefBrowserView(url, rc);
        var tab = new BrowserTab { Id = Guid.NewGuid(), View = view, Url = url, Title = TitleForUrl(url), IsIncognito = incognito, GroupId = groupId };
        view.AddressChanged += addr => Application.Invoke((_, _) =>
        {
            tab.Url = addr;
            tab.Title = TitleForUrl(addr);
            if (_activeBrowserTab != tab) return;
            _addressEntry.Text = addr;
            ApplySiteSettings(tab);
            RefreshBrowserTabStrip();
        });
        view.FindResult += (count, ordinal) => Application.Invoke((_, _) =>
        {
            _findCountLabel.Text = count == 0 ? "0/0" : $"{ordinal + 1}/{count}";
        });
        view.LoadingChanged += (loading, _, _) => Application.Invoke((_, _) =>
        {
            if (_activeBrowserTab != tab) return;
            _statusLabel.Text = loading ? "Memuat…" : "Selesai";
        });
        view.MediaFound += json => Application.Invoke((_, _) =>
        {
            if (_activeBrowserTab != tab) return;
            _lastMediaJson = json;
            _statusLabel.Text = "Media ditemukan: " + json;
        });
        view.ShareRequested += json => Application.Invoke((_, _) => _statusLabel.Text = "Share Terabox: " + json);
        _browserTabs.Add(tab);
        _browserHost.PackStart(view, true, true, 0);
        view.Hide();
        ActivateBrowserTab(tab);
        return tab;
    }

    private void ActivateBrowserTab(BrowserTab tab)
    {
        _activeBrowserTab = tab;
        foreach (var t in _browserTabs)
        {
            if (t == tab) t.View.Show(); else t.View.Hide();
        }
        _addressEntry.Text = tab.Url;
        RefreshBrowserTabStrip();
    }

    private void RefreshBrowserTabStrip()
    {
        foreach (var child in _browserTabStrip.Children.ToArray()) _browserTabStrip.Remove(child);
        var groups = MdmSettings.Load().TabGroups;
        foreach (var tab in _browserTabs)
        {
            var title = tab.Title.Length > 24 ? tab.Title[..24] + "…" : tab.Title;
            // v0.6.0: titik warna grup + penanda incognito di depan judul.
            var group = tab.GroupId == null ? null : groups.FirstOrDefault(g => g.Id == tab.GroupId);
            var prefix = "";
            if (tab.IsIncognito) prefix += "◉ ";
            if (group != null) prefix += $"<span foreground=\"{GLib.Markup.EscapeText(group.Color)}\">●</span> ";
            var label = new Label();
            label.Markup = prefix + GLib.Markup.EscapeText(title);
            if (tab == _activeBrowserTab)
                label.Markup = "<b>" + prefix + GLib.Markup.EscapeText(title) + "</b>";
            var btn = new Button();
            btn.Add(label);
            var t = tab;
            btn.Clicked += (_, _) => ActivateBrowserTab(t);
            btn.ButtonPressEvent += (_, e) =>
            {
                // Klik kanan: menu grup tab.
                if (e.Event.Button == 3) ShowTabMenu(t, e.Event);
            };
            _browserTabStrip.PackStart(btn, false, false, 0);
            var close = new Button("×") { TooltipText = "Tutup tab (Ctrl+W)" };
            close.Clicked += (_, _) => CloseTab(t);
            _browserTabStrip.PackStart(close, false, false, 0);
        }
        _reopenTabButton.Sensitive = _closedTabs.Count > 0;
        _browserTabStrip.ShowAll();
    }

    /// <summary>Menu klik-kanan tab (v0.6.0): pindah grup / grup baru / kelola grup.</summary>
    private void ShowTabMenu(BrowserTab tab, Gdk.EventButton evt)
    {
        var menu = new Menu();
        var settings = MdmSettings.Load();
        var moveItem = new MenuItem("Pindah ke grup");
        var sub = new Menu();
        var noGroup = new MenuItem("Tanpa grup");
        noGroup.Activated += (_, _) => { tab.GroupId = null; RefreshBrowserTabStrip(); };
        sub.Append(noGroup);
        foreach (var g in settings.TabGroups)
        {
            var item = new MenuItem(g.Name);
            var gid = g.Id;
            item.Activated += (_, _) => { tab.GroupId = gid; RefreshBrowserTabStrip(); };
            sub.Append(item);
        }
        moveItem.Submenu = sub;
        menu.Append(moveItem);
        var newGroup = new MenuItem("Grup baru…");
        newGroup.Activated += (_, _) => ShowNewGroupDialog(tab);
        menu.Append(newGroup);
        var manage = new MenuItem("Kelola grup…");
        manage.Activated += (_, _) => ShowManageGroupsDialog();
        menu.Append(manage);
        menu.ShowAll();
        menu.PopupAtPointer(evt);
    }

    private void CloseTab(BrowserTab tab)
    {
        // Tab halaman awal tidak dicatat (ala iOS: tab start page tidak
        // pernah masuk tumpukan tab yang ditutup). Tab incognito juga tidak
        // dicatat (v0.6.0).
        if (!tab.IsIncognito && tab.Url is { Length: > 0 } addr && addr != HomeUrl)
            _closedTabs.Record(tab.Title, addr);
        if (_browserTabs.Count == 1)
        {
            // Tab terakhir: reset jadi halaman awal yang segar (ala iOS),
            // bukan menutup jendela.
            tab.View.Load(HomeUrl);
            tab.Url = HomeUrl;
            tab.Title = "Tab baru";
            RefreshBrowserTabStrip();
            ActivateBrowserTab(tab);
            return;
        }
        var idx = _browserTabs.IndexOf(tab);
        _browserTabs.Remove(tab);
        _browserHost.Remove(tab.View);
        tab.View.Destroy();
        ActivateBrowserTab(_browserTabs[Math.Max(0, idx - 1)]);
    }

    private void ReopenClosedTab()
    {
        var closed = _closedTabs.Reopen();
        if (closed == null) return;
        NewTab(closed.Url);
        RefreshBrowserTabStrip();
    }

    // --- Fitur browser v0.6.0 (port iOS): grup tab, reader mode, terjemah,
    // cari di halaman (Ctrl+F), pengaturan per situs. ---

    private const string DefaultDesktopUa =
        "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";
    private const string DefaultMobileUa =
        "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36";

    private void ShowNewGroupDialog(BrowserTab? tab)
    {
        var settings = MdmSettings.Load();
        var dialog = new Dialog("Grup tab baru", this, DialogFlags.Modal);
        dialog.SetDefaultSize(360, 200);
        var content = (Box)dialog.ContentArea;
        content.PackStart(new Label("Nama grup:") { Halign = Align.Start }, false, false, 4);
        var nameEntry = new Entry { Text = "Grup " + (settings.TabGroups.Count + 1) };
        content.PackStart(nameEntry, false, false, 4);
        content.PackStart(new Label("Warna:") { Halign = Align.Start }, false, false, 4);
        var colorBox = new ComboBoxText();
        foreach (var c in TabGroupColors.Palette) colorBox.AppendText(c);
        colorBox.Active = settings.TabGroups.Count % TabGroupColors.Palette.Length;
        content.PackStart(colorBox, false, false, 4);
        dialog.AddButton("Batal", ResponseType.Cancel);
        dialog.AddButton("Buat grup", ResponseType.Accept);
        dialog.ShowAll();
        if (dialog.Run() == (int)ResponseType.Accept)
        {
            var g = new TabGroup { Name = string.IsNullOrWhiteSpace(nameEntry.Text) ? "Grup" : nameEntry.Text.Trim(), Color = colorBox.ActiveText ?? TabGroupColors.Palette[0] };
            settings.TabGroups.Add(g);
            settings.Save();
            if (tab != null) tab.GroupId = g.Id;
            RefreshBrowserTabStrip();
        }
        dialog.Destroy();
    }

    private void ShowManageGroupsDialog()
    {
        var settings = MdmSettings.Load();
        var dialog = new Dialog("Kelola grup tab", this, DialogFlags.Modal);
        dialog.SetDefaultSize(420, 400);
        var content = (Box)dialog.ContentArea;
        foreach (var g in settings.TabGroups.ToList())
        {
            var row = new Box(Orientation.Horizontal, 8);
            var nameEntry = new Entry { Text = g.Name, WidthRequest = 220 };
            nameEntry.Changed += (_, _) => { g.Name = nameEntry.Text; settings.Save(); RefreshBrowserTabStrip(); };
            row.PackStart(nameEntry, false, false, 0);
            var delBtn = new Button("Hapus");
            delBtn.Clicked += (_, _) =>
            {
                settings.TabGroups.Remove(g);
                foreach (var t in _browserTabs) if (t.GroupId == g.Id) t.GroupId = null;
                settings.Save();
                dialog.Destroy();
                RefreshBrowserTabStrip();
            };
            row.PackStart(delBtn, false, false, 0);
            content.PackStart(row, false, false, 4);
        }
        if (settings.TabGroups.Count == 0)
            content.PackStart(new Label("Belum ada grup. Klik kanan tab → Grup baru…") { Halign = Align.Start, Wrap = true }, false, false, 4);
        dialog.AddButton("Tutup", ResponseType.Close);
        dialog.ShowAll();
        dialog.Run();
        dialog.Destroy();
    }

    /// <summary>Mode baca (v0.6.0): ekstrak artikel via reader-extract.js → dialog baca.</summary>
    private async void ShowReaderMode()
    {
        var url = _activeBrowserTab?.Url;
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http"))
        {
            _statusLabel.Text = "Buka dulu halaman web untuk mode baca.";
            return;
        }
        _statusLabel.Text = "Mengekstrak artikel…";
        try
        {
            var script = BrowserScripts.Load(ReaderMode.ScriptFile);
            var json = await ActiveBrowserView.EvalAsync(script);
            var article = ReaderMode.ParseResult(json);
            if (article == null)
            {
                _statusLabel.Text = "Tidak ada artikel yang bisa diekstrak dari halaman ini.";
                return;
            }
            var dialog = new Dialog(string.IsNullOrWhiteSpace(article.Title) ? "Mode baca" : article.Title, this, DialogFlags.Modal);
            dialog.SetDefaultSize(720, 600);
            var scroll = new ScrolledWindow();
            var box = new Box(Orientation.Vertical, 8) { Margin = 24 };
            box.PackStart(new Label(article.Title) { Halign = Align.Start, Wrap = true }, false, false, 0);
            box.PackStart(new Label($"{article.WordCount} kata") { Halign = Align.Start }, false, false, 0);
            box.PackStart(new Label(article.Text) { Halign = Align.Start, Wrap = true }, false, false, 0);
            scroll.Add(box);
            ((Box)dialog.ContentArea).PackStart(scroll, true, true, 0);
            dialog.AddButton("Tutup", ResponseType.Close);
            dialog.ShowAll();
            dialog.Run();
            dialog.Destroy();
            _statusLabel.Text = $"Mode baca: {article.WordCount} kata.";
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Mode baca gagal: " + ex.Message;
        }
    }

    /// <summary>Terjemah halaman (v0.6.0): buka versi terjemahan di tab baru.</summary>
    private void TranslatePage()
    {
        var url = _activeBrowserTab?.Url;
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http"))
        {
            _statusLabel.Text = "Buka dulu halaman web untuk diterjemahkan.";
            return;
        }
        var lang = MdmSettings.Load().TranslateTargetLang;
        NewTab(TranslateHelper.BuildUrl(url, lang));
        _statusLabel.Text = "Membuka terjemahan halaman…";
    }

    /// <summary>Pengaturan per situs (v0.6.0): UA, gambar, JS untuk host ini + Reset.</summary>
    private void ShowSiteSettings()
    {
        var url = _activeBrowserTab?.Url;
        var host = SiteSettingsStore.HostOf(url);
        if (string.IsNullOrWhiteSpace(host))
        {
            _statusLabel.Text = "Buka dulu halaman web untuk mengatur situs ini.";
            return;
        }
        var settings = MdmSettings.Load();
        var setting = SiteSettingsStore.GetForHost(settings.SiteSettings, host);
        var dialog = new Dialog("Pengaturan situs — " + host, this, DialogFlags.Modal);
        dialog.SetDefaultSize(420, 360);
        var content = (Box)dialog.ContentArea;
        content.PackStart(new Label("User-Agent:") { Halign = Align.Start }, false, false, 4);
        var uaBox = new ComboBoxText();
        uaBox.AppendText("Bawaan browser");
        uaBox.AppendText("Mobile");
        uaBox.AppendText("Desktop");
        uaBox.AppendText("Kustom");
        uaBox.Active = setting.UserAgent switch
        {
            SiteUserAgent.Mobile => 1,
            SiteUserAgent.Desktop => 2,
            SiteUserAgent.Custom => 3,
            _ => 0,
        };
        content.PackStart(uaBox, false, false, 4);
        var customEntry = new Entry { Text = setting.CustomUserAgent };
        content.PackStart(customEntry, false, false, 4);
        var imgCheck = new CheckButton("Muat gambar") { Active = setting.ImagesEnabled };
        content.PackStart(imgCheck, false, false, 4);
        var jsCheck = new CheckButton("Aktifkan JavaScript") { Active = setting.JavaScriptEnabled };
        content.PackStart(jsCheck, false, false, 4);
        dialog.AddButton("Reset", ResponseType.Reject);
        dialog.AddButton("Batal", ResponseType.Cancel);
        dialog.AddButton("Simpan & muat ulang", ResponseType.Accept);
        dialog.ShowAll();
        var response = (ResponseType)dialog.Run();
        if (response == ResponseType.Accept)
        {
            setting.UserAgent = uaBox.Active switch
            {
                1 => SiteUserAgent.Mobile,
                2 => SiteUserAgent.Desktop,
                3 => SiteUserAgent.Custom,
                _ => SiteUserAgent.Default,
            };
            setting.CustomUserAgent = customEntry.Text.Trim();
            setting.ImagesEnabled = imgCheck.Active;
            setting.JavaScriptEnabled = jsCheck.Active;
            SiteSettingsStore.SetForHost(settings.SiteSettings, host, setting);
            settings.Save();
            if (_activeBrowserTab != null) ApplySiteSettings(_activeBrowserTab);
            ActiveBrowserView.Reload();
            _statusLabel.Text = "Pengaturan situs disimpan.";
        }
        else if (response == ResponseType.Reject)
        {
            SiteSettingsStore.ResetForHost(settings.SiteSettings, host);
            settings.Save();
            if (_activeBrowserTab != null) ApplySiteSettings(_activeBrowserTab);
            ActiveBrowserView.Reload();
            _statusLabel.Text = "Pengaturan situs direset.";
        }
        dialog.Destroy();
    }

    /// <summary>Terapkan pengaturan situs untuk tab (dipanggil tiap navigasi + setelah dialog disimpan).</summary>
    private void ApplySiteSettings(BrowserTab tab)
    {
        var host = SiteSettingsStore.HostOf(tab.Url);
        if (string.IsNullOrWhiteSpace(host)) return;
        var settings = MdmSettings.Load();
        var setting = SiteSettingsStore.GetForHost(settings.SiteSettings, host);
        tab.View.ApplySiteSettings(setting, DefaultDesktopUa, DefaultMobileUa, DefaultDesktopUa);
    }

    // --- Cari di halaman (Ctrl+F) ---

    private void ShowFindBar()
    {
        _findBar.Show();
        _findEntry.GrabFocus();
        _findEntry.SelectRegion(0, -1);
    }

    private void HideFindBar()
    {
        _findBar.Hide();
        _findText = "";
        ActiveBrowserView.StopFinding();
    }

    private void OnFindTextChanged()
    {
        _findText = _findEntry.Text;
        if (_findText.Length == 0)
        {
            _findCountLabel.Text = "0/0";
            ActiveBrowserView.StopFinding();
            return;
        }
        ActiveBrowserView.Find(_findText, forward: true, findNext: false);
    }

    private void FindNext()
    {
        if (_findText.Length == 0) return;
        ActiveBrowserView.Find(_findText, forward: true, findNext: true);
    }

    private void FindPrev()
    {
        if (_findText.Length == 0) return;
        ActiveBrowserView.Find(_findText, forward: false, findNext: true);
    }

    private static string TitleForUrl(string url)
    {
        if (url == HomeUrl) return "Tab baru";
        try
        {
            var host = new Uri(url).Host;
            if (host.Length > 0) return host;
        }
        catch { }
        return url;
    }

    private void Navigate()
    {
        var url = _addressEntry.Text.Trim();
        if (url.Length == 0) return;
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;
        _addressEntry.Text = url;
        ActiveBrowserView.Load(url);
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
    // --- Tab Unduh: tabel + detail (paritas v1.1.20 MacDownloadsView). ---
    // Pekerjaan sedikit (antrean maks puluhan), rebuild penuh tiap 250 ms
    // lebih sederhana dan aman daripada binding manual per baris.
    private void RefreshDownloads()
    {
        var jobs = DownloadTableQuery.Apply(_downloads.Jobs, _dlFilter, _dlSearch, _dlSort, _dlCategory);
        var running = _downloads.Jobs.Count(j => j.Status == DownloadStatus.Downloading);
        var queued = _downloads.Jobs.Count(j => j.Status == DownloadStatus.Queued);
        var summary = _downloads.Jobs.Count == 0
            ? "Belum ada unduhan. Buka halaman video, lalu tekan “Unduh video”."
            : $"{running} berjalan, {queued} antre, {_downloads.Jobs.Count} total";
        if (_downloads.Scheduler.Enabled && !_downloads.Scheduler.IsWithinWindow(DateTime.Now))
            summary += $" • Di luar jadwal unduhan ({_downloads.Scheduler.Start:hh\\:mm}–{_downloads.Scheduler.End:hh\\:mm}) — antrean menunggu";
        _dlSummary.Text = summary;
        _dlStore.Clear();
        foreach (var job in jobs)
        {
            var (glyph, color) = DlGlyph(job.Status);
            var subtitle = DlJobHost(job) + " • " + (job.Size > 0 ? DownloadEngine.FormatBytes(job.Size) : "Ukuran tidak diketahui");
            var markup = "<b>" + GLib.Markup.EscapeText(job.Title) + "</b>\n" + GLib.Markup.EscapeText(subtitle);
            var pct = $"{job.Progress:P0}";
            var right = job.Status == DownloadStatus.Downloading && job.SpeedBps > 0
                ? DownloadEngine.FormatBytes(job.SpeedBps) + "/s"
                : DlStatusLabel(job.Status);
            var prog = (int)Math.Round(job.Progress * 100);
            _dlStore.AppendValues(glyph, markup, pct, right, prog, job.Id, color);
        }
        // Pulihkan seleksi (bila job masih ada).
        if (_dlSelectedJobId != null && _dlStore.GetIterFirst(out var iter))
        {
            while (true)
            {
                if ((_dlStore.GetValue(iter, 5) as string) == _dlSelectedJobId)
                {
                    _dlTree.Selection.SelectIter(iter);
                    break;
                }
                if (!_dlStore.IterNext(ref iter)) break;
            }
        }
        RefreshDownloadDetail();
    }

    private void OnDownloadSelected()
    {
        if (_dlTree.Selection.GetSelected(out var iter))
        {
            _dlSelectedJobId = _dlStore.GetValue(iter, 5) as string;
            RefreshDownloadDetail();
        }
    }

    /// <summary>Panel detail (ala MacDownloadsView): info + aksi job yang dipilih, atau empty state.</summary>
    private void RefreshDownloadDetail()
    {
        foreach (var child in _dlDetailBox.Children.ToArray()) _dlDetailBox.Remove(child);
        var job = _dlSelectedJobId == null ? null : _downloads.Jobs.FirstOrDefault(j => j.Id == _dlSelectedJobId);
        if (job == null)
        {
            _dlDetailBox.PackStart(new Label("Pilih download") { Halign = Align.Start }, false, false, 0);
            _dlDetailBox.PackStart(new Label("Pilih salah satu unduhan di daftar untuk melihat detailnya.") { Halign = Align.Start, Wrap = true }, false, false, 0);
            _dlDetailBox.ShowAll();
            return;
        }
        _dlDetailBox.PackStart(new Label(job.Title) { Halign = Align.Start, Wrap = true }, false, false, 0);
        _dlDetailBox.PackStart(new Label(DlJobHost(job) + " • " + (job.Size > 0 ? DownloadEngine.FormatBytes(job.Size) : "Ukuran tidak diketahui")) { Halign = Align.Start, Wrap = true }, false, false, 0);
        _dlDetailBox.PackStart(new Label(job.Url) { Halign = Align.Start, Wrap = true, Selectable = true }, false, false, 0);
        _dlDetailBox.PackStart(new Label($"Status: {DlStatusLabel(job.Status)} • {job.Progress:P0} • Diterima {DownloadEngine.FormatBytes(job.Received)}" + (job.SpeedBps > 0 ? $" • {DownloadEngine.FormatBytes(job.SpeedBps)}/s" : "")) { Halign = Align.Start, Wrap = true }, false, false, 0);
        if (job.Error != null)
            _dlDetailBox.PackStart(new Label("Gagal: " + job.Error) { Halign = Align.Start, Wrap = true }, false, false, 0);
        if (job.FilePath != null)
            _dlDetailBox.PackStart(new Label(job.FilePath) { Halign = Align.Start, Wrap = true, Selectable = true }, false, false, 0);
        // v0.6.0: kategori + checksum yang diharapkan.
        _dlDetailBox.PackStart(new Label("Kategori: " + DownloadCategoryHelper.Label(job.Category)) { Halign = Align.Start }, false, false, 0);
        if (!string.IsNullOrWhiteSpace(job.ExpectedChecksum))
            _dlDetailBox.PackStart(new Label($"Checksum {job.ChecksumAlgorithm}: {job.ExpectedChecksum}") { Halign = Align.Start, Wrap = true, Selectable = true }, false, false, 0);
        _dlDetailBox.PackStart(new ProgressBar { Fraction = job.Progress }, false, false, 0);
        var buttons = new Box(Orientation.Horizontal, 6);
        if (job.Status == DownloadStatus.Downloading)
        {
            var b = new Button("Jeda");
            b.Clicked += (_, _) => _downloads.Pause(job);
            buttons.PackStart(b, false, false, 0);
        }
        if (job.Status != DownloadStatus.Downloading && job.Status != DownloadStatus.Completed)
        {
            var b = new Button("Mulai / Lanjutkan");
            b.Clicked += (_, _) => _downloads.Resume(job);
            buttons.PackStart(b, false, false, 0);
        }
        if (job.Status == DownloadStatus.Failed)
        {
            var b = new Button("Coba lagi");
            b.Clicked += (_, _) => _downloads.Resume(job);
            buttons.PackStart(b, false, false, 0);
        }
        if (job.FilePath != null && File.Exists(job.FilePath))
        {
            var path = job.FilePath;
            var b = new Button("Buka file");
            b.Clicked += (_, _) => OpenPath(path);
            buttons.PackStart(b, false, false, 0);
            var b2 = new Button("Tampilkan di folder");
            b2.Clicked += (_, _) => ShowInFolder(job);
            buttons.PackStart(b2, false, false, 0);
            if (job.Status == DownloadStatus.Completed && ArchiveExtractor.IsArchive(path))
            {
                var b3 = new Button("Ekstrak di sini");
                b3.Clicked += (_, _) => ExtractArchive(job);
                buttons.PackStart(b3, false, false, 0);
            }
        }
        _dlDetailBox.PackStart(buttons, false, false, 0);
        var delBtn = new Button("Hapus");
        delBtn.Clicked += (_, _) => _downloads.Cancel(job);
        _dlDetailBox.PackStart(delBtn, false, false, 0);
        _dlDetailBox.ShowAll();
    }

    /// <summary>Menu klik-kanan baris tabel (ala MacDownloadsView.rowMenu).</summary>
    private void ShowDownloadMenu(Gdk.EventButton evt)
    {
        var job = _dlSelectedJobId == null ? null : _downloads.Jobs.FirstOrDefault(j => j.Id == _dlSelectedJobId);
        if (job == null) return;
        var menu = new Menu();
        if (job.Status == DownloadStatus.Downloading)
        {
            var item = new MenuItem("Jeda");
            item.Activated += (_, _) => _downloads.Pause(job);
            menu.Append(item);
        }
        if (job.Status != DownloadStatus.Downloading && job.Status != DownloadStatus.Completed)
        {
            var item = new MenuItem("Mulai / Lanjutkan");
            item.Activated += (_, _) => _downloads.Resume(job);
            menu.Append(item);
        }
        if (job.Status == DownloadStatus.Failed)
        {
            var item = new MenuItem("Coba lagi");
            item.Activated += (_, _) => _downloads.Resume(job);
            menu.Append(item);
        }
        menu.Append(new SeparatorMenuItem());
        var openItem = new MenuItem("Buka File");
        openItem.Sensitive = job.FilePath != null && File.Exists(job.FilePath);
        openItem.Activated += (_, _) => OpenPath(job.FilePath!);
        menu.Append(openItem);
        var folderItem = new MenuItem("Tampilkan di folder");
        folderItem.Activated += (_, _) => ShowInFolder(job);
        menu.Append(folderItem);
        // v0.6.0: ekstrak arsip hasil unduhan (ZIP/TAR) ke subfolder senama.
        if (job.Status == DownloadStatus.Completed && job.FilePath != null
            && ArchiveExtractor.IsArchive(job.FilePath) && File.Exists(job.FilePath))
        {
            var extractItem = new MenuItem("Ekstrak di sini");
            extractItem.Activated += (_, _) => ExtractArchive(job);
            menu.Append(extractItem);
        }
        menu.Append(new SeparatorMenuItem());
        var delItem = new MenuItem("Hapus");
        delItem.Activated += (_, _) => _downloads.Cancel(job);
        menu.Append(delItem);
        menu.ShowAll();
        menu.PopupAtPointer(evt);
    }

    /// <summary>Ekstrak arsip (v0.6.0) ke subfolder senama di folder unduhan.</summary>
    private void ExtractArchive(DownloadJob job)
    {
        if (job.FilePath == null) return;
        try
        {
            var dest = System.IO.Path.Combine(DownloadPaths.DownloadFolder,
                System.IO.Path.GetFileNameWithoutExtension(job.FilePath));
            var files = ArchiveExtractor.Extract(job.FilePath, dest);
            _statusLabel.Text = $"Diekstrak: {files.Count} file ke {dest}";
            RefreshHistory();
        }
        catch (Exception ex)
        {
            _statusLabel.Text = "Ekstrak gagal: " + ex.Message;
        }
    }

    private static void ShowInFolder(DownloadJob job)
    {
        try
        {
            var dir = job.FilePath != null && File.Exists(job.FilePath)
                ? System.IO.Path.GetDirectoryName(job.FilePath) ?? DownloadPaths.DownloadFolder
                : DownloadPaths.DownloadFolder;
            OpenPath(dir);
        }
        catch { }
    }

    private static (string, string) DlGlyph(DownloadStatus status) => status switch
    {
        DownloadStatus.Downloading => ("↓", "blue"),
        DownloadStatus.Queued => ("⏳", "gray"),
        DownloadStatus.Paused => ("⏸", "orange"),
        DownloadStatus.Completed => ("✓", "green"),
        DownloadStatus.Failed => ("✕", "red"),
        _ => ("?", "gray"),
    };

    private static string DlJobHost(DownloadJob job)
    {
        try
        {
            var host = new Uri(job.Url).Host;
            if (host.Length > 0) return host;
        }
        catch { }
        return string.IsNullOrEmpty(job.PlatformLabel) ? "—" : job.PlatformLabel;
    }

    private static string DlStatusLabel(DownloadStatus status) => status switch
    {
        DownloadStatus.Downloading => "Mengunduh",
        DownloadStatus.Queued => "Antre",
        DownloadStatus.Paused => "Jeda",
        DownloadStatus.Completed => "Selesai",
        DownloadStatus.Failed => "Gagal",
        _ => status.ToString(),
    };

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
                    var btn = new Button(c.IsVideoOnly ? "Unduh + Gabung" : "Unduh");
                    btn.Clicked += (_, _) =>
                    {
                        DownloadJob job;
                        if (c.IsVideoOnly && c.AudioUrl != null)
                        {
                            // v0.6.0: video-only + audio digabung jadi satu MP4 (butuh ffmpeg).
                            if (!MediaMerger.IsAvailable())
                            {
                                _statusLabel.Text = "ffmpeg tidak ditemukan — install ffmpeg dulu untuk gabung video+audio.";
                                return;
                            }
                            var pair = _downloads.EnqueueMergePair(c.Title, c.Url, c.AudioUrl,
                                LinkResolver.PlatformLabel(result.Platform), c.Quality);
                            ApplyChecksum(pair.Video);
                            _statusLabel.Text = "Ditambahkan ke antrean (video+audio, digabung otomatis): " + pair.Video.Title;
                            _linkEntry.Text = "";
                            if (_checksumEntry != null) _checksumEntry.Text = "";
                            _resolveStatus.Text = "";
                            foreach (var child in _candidatesBox.Children.ToArray()) _candidatesBox.Remove(child);
                            RefreshDownloads();
                            return;
                        }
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
                        ApplyChecksum(job);
                        _statusLabel.Text = "Ditambahkan ke antrean: " + job.Title;
                        _linkEntry.Text = "";
                        if (_checksumEntry != null) _checksumEntry.Text = "";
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

    /// <summary>Checksum dari kolom Tempel Link (v0.6.0): algoritma ditebak dari panjang hex (32 MD5, 40 SHA-1, 64 SHA-256).</summary>
    private void ApplyChecksum(DownloadJob job)
    {
        var raw = (_checksumEntry?.Text ?? "").Trim().ToLowerInvariant();
        if (raw.Length == 0) return;
        if (!System.Text.RegularExpressions.Regex.IsMatch(raw, "^[0-9a-f]+$")) return;
        job.ChecksumAlgorithm = raw.Length switch
        {
            32 => "MD5",
            40 => "SHA1",
            64 => "SHA256",
            _ => "SHA256",
        };
        job.ExpectedChecksum = raw;
    }

    /// <summary>Pengaturan minimal: cookie ndus Terabox + instance Cobalt.</summary>
    private void ShowSettings()
    {
        var settings = MdmSettings.Load();
        var dialog = new Dialog("Pengaturan", this, DialogFlags.Modal);
        dialog.SetDefaultSize(480, 420);
        var content = (Box)dialog.ContentArea;
        content.PackStart(new Label("Cookie ndus Terabox (login di terabox.com, salin dari DevTools → Cookies):") { Halign = Align.Start }, false, false, 4);
        var ndusEntry = new Entry { Text = settings.TeraboxNdus ?? "" };
        content.PackStart(ndusEntry, false, false, 4);
        content.PackStart(new Label("Instance Cobalt (untuk link sosial):") { Halign = Align.Start }, false, false, 4);
        var cobaltEntry = new Entry { Text = settings.CobaltInstance };
        content.PackStart(cobaltEntry, false, false, 4);
        // v0.6.0: jadwal unduhan (port iOS scheduler window).
        content.PackStart(new Label("Jadwal unduhan (unduhan baru hanya mulai di dalam jendela):") { Halign = Align.Start }, false, false, 4);
        var schedCheck = new CheckButton("Aktifkan jadwal") { Active = settings.SchedulerEnabled };
        content.PackStart(schedCheck, false, false, 4);
        var schedRow = new Box(Orientation.Horizontal, 8);
        schedRow.PackStart(new Label("Mulai (HH:mm):") { Halign = Align.Start }, false, false, 0);
        var schedStart = new Entry { Text = settings.SchedulerStart, WidthRequest = 80 };
        schedRow.PackStart(schedStart, false, false, 0);
        schedRow.PackStart(new Label("Selesai (HH:mm):") { Halign = Align.Start }, false, false, 0);
        var schedEnd = new Entry { Text = settings.SchedulerEnd, WidthRequest = 80 };
        schedRow.PackStart(schedEnd, false, false, 0);
        content.PackStart(schedRow, false, false, 4);
        // v0.6.0: file sementara (port iOS cache management).
        var tempSize = TempCleaner.TempSize(DownloadPaths.DownloadFolder);
        var tempLabel = new Label($"File sementara (.part/.enc): {DownloadEngine.FormatBytes(tempSize)}") { Halign = Align.Start };
        content.PackStart(tempLabel, false, false, 4);
        var cleanBtn = new Button("Bersihkan file sementara");
        cleanBtn.Clicked += (_, _) =>
        {
            var (count, freed) = TempCleaner.CleanOrphans(DownloadPaths.DownloadFolder, _downloads.LiveTempPaths());
            tempLabel.Text = $"File sementara (.part/.enc): {DownloadEngine.FormatBytes(TempCleaner.TempSize(DownloadPaths.DownloadFolder))}";
            _statusLabel.Text = count == 0 ? "Tidak ada file sementara yatim." : $"Dibersihkan {count} file ({DownloadEngine.FormatBytes(freed)}).";
        };
        content.PackStart(cleanBtn, false, false, 4);
        dialog.AddButton("Batal", ResponseType.Cancel);
        dialog.AddButton("Simpan", ResponseType.Accept);
        dialog.ShowAll();
        if (dialog.Run() == (int)ResponseType.Accept)
        {
            settings.TeraboxNdus = string.IsNullOrWhiteSpace(ndusEntry.Text) ? null : ndusEntry.Text.Trim();
            settings.CobaltInstance = string.IsNullOrWhiteSpace(cobaltEntry.Text) ? "api.cobalt.tools" : cobaltEntry.Text.Trim();
            settings.SchedulerEnabled = schedCheck.Active;
            if (TimeSpan.TryParse(schedStart.Text.Trim(), out var st)) settings.SchedulerStart = st.ToString(@"hh\:mm");
            if (TimeSpan.TryParse(schedEnd.Text.Trim(), out var en)) settings.SchedulerEnd = en.ToString(@"hh\:mm");
            settings.Save();
            _downloads.Scheduler = DownloadScheduler.FromSettings(settings);
            _statusLabel.Text = "Pengaturan disimpan.";
            RefreshDownloads();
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
        var site = ActiveBrowserView.AutofillForCurrentHost();
        _statusLabel.Text = site == null
            ? "Tidak ada kata sandi tersimpan untuk situs ini."
            : "Kata sandi diisi untuk " + site + ".";
    }

    private void ShowForensics()
    {
        var url = _addressEntry.Text.Trim();
        if (url.Length == 0) url = "https://www.google.com";
        var dialog = new ForensicsDialog(url, js => ActiveBrowserView.EvalAsync(js), this);
        dialog.Run();
        dialog.Destroy();
        foreach (var t in _browserTabs) t.View.RefreshInjectionScript();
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
            if (!isUser)
            {
                // v0.6.0: jawaban AI dirender sebagai Markdown (markup Pango).
                text.Markup = MarkdownToPango(MarkdownParser.Parse(m.Content));
            }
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

    /// <summary>Ubah subset Markdown jadi markup Pango (v0.6.0, port iOS): judul,
    /// tebal/miring/kode/link, blok kode, daftar, kutipan, garis.</summary>
    private static string MarkdownToPango(List<MarkdownParser.Block> blocks)
    {
        var sb = new System.Text.StringBuilder();
        string InlinePango(List<MarkdownParser.Inline> inlines)
        {
            var b = new System.Text.StringBuilder();
            foreach (var inline in inlines)
            {
                switch (inline)
                {
                    case MarkdownParser.TextRun t:
                        b.Append(GLib.Markup.EscapeText(t.Text));
                        break;
                    case MarkdownParser.BoldRun bold:
                        b.Append("<b>").Append(InlinePango(bold.Children)).Append("</b>");
                        break;
                    case MarkdownParser.ItalicRun it:
                        b.Append("<i>").Append(InlinePango(it.Children)).Append("</i>");
                        break;
                    case MarkdownParser.CodeRun c:
                        b.Append("<tt>").Append(GLib.Markup.EscapeText(c.Code)).Append("</tt>");
                        break;
                    case MarkdownParser.LinkRun link:
                        b.Append("<a href=\"").Append(GLib.Markup.EscapeText(link.Url)).Append("\">")
                            .Append(GLib.Markup.EscapeText(link.Text)).Append("</a>");
                        break;
                }
            }
            return b.ToString();
        }
        foreach (var block in blocks)
        {
            switch (block)
            {
                case MarkdownParser.HeadingBlock h:
                    sb.Append("<big><b>").Append(InlinePango(h.Inlines)).Append("</b></big>\n");
                    break;
                case MarkdownParser.ParagraphBlock p:
                    sb.Append(InlinePango(p.Inlines)).Append("\n");
                    break;
                case MarkdownParser.CodeBlock c:
                    sb.Append("<tt>").Append(GLib.Markup.EscapeText(c.Code)).Append("</tt>\n");
                    break;
                case MarkdownParser.ListBlock l:
                    for (var i = 0; i < l.Items.Count; i++)
                        sb.Append(l.Ordered ? $"{i + 1}. " : "• ").Append(InlinePango(l.Items[i])).Append("\n");
                    break;
                case MarkdownParser.QuoteBlock q:
                    sb.Append("<i>").Append(InlinePango(q.Inlines)).Append("</i>\n");
                    break;
                case MarkdownParser.HrBlock:
                    sb.Append("———\n");
                    break;
            }
        }
        return sb.ToString().TrimEnd('\n');
    }

    private async Task SendAiAsync()
    {
        var text = _aiInput.Text.Trim();
        if ((text.Length == 0 && _aiAttachment == null && _aiAttachmentText == null) || _aiBusy) return;
        if (!new AiClient(_aiSettings).Configured)
        {
            ShowAiSettings();
            _statusLabel.Text = "Isi base URL + kunci API dulu (tab AI → Pengaturan).";
            return;
        }
        var session = _aiCurrent ?? NewAiSession(add: true);
        _aiCurrent = session;
        var attachment = _aiAttachment;
        var attachmentText = _aiAttachmentText;
        var fullText = attachmentText != null
            ? (text.Length > 0 ? text + "\n\n" + attachmentText : attachmentText)
            : text;
        var userMsg = new AiMessage
        {
            Role = "user",
            Content = fullText.Length > 0 ? fullText : (attachment != null ? "Lampiran: " + attachment.Name : ""),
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
        _aiAttachmentText = null;
        _aiAttachmentRow.Hide();
        _aiBusy = true;
        RenderAiMessages();
        RefreshAiSessionBox();
        try
        {
            using var client = new AiClient(_aiSettings);
            string reply;
            int? promptTokens = null, completionTokens = null;
            if (MdmSettings.Load().AiAgentEnabled)
            {
                // v0.6.0: mode agen — alat dipanggil model, tiap alat minta izin.
                var agent = new AiAgent(client, BuildAiTools(), ConfirmAiToolCallAsync);
                reply = await agent.RunAsync(fullText.Length > 0 ? fullText : "Lampiran: " + (attachment?.Name ?? ""),
                    session.Messages.Take(session.Messages.Count - 1).ToList());
            }
            else
            {
                var result = await client.ChatAsync(session.Messages,
                    attachment: attachment != null && userMsg.AttachmentB64 == null ? attachment : null);
                reply = result.Text;
                promptTokens = result.PromptTokens;
                completionTokens = result.CompletionTokens;
            }
            session.Messages.Add(new AiMessage
            {
                Role = "assistant",
                Content = reply.Length == 0 ? "(AI tidak mengembalikan teks.)" : reply,
                PromptTokens = promptTokens,
                CompletionTokens = completionTokens,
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

    /// <summary>Alat mode agen (v0.6.0): hanya baca + antre/jeda/lanjut unduhan.</summary>
    private List<AiTool> BuildAiTools()
    {
        return new List<AiTool>
        {
            new("page_info", "Info halaman browser saat ini (URL + judul).", _ =>
                Task.FromResult("Halaman saat ini: " + (_activeBrowserTab?.Url ?? "(tidak ada)") + " — " + (_activeBrowserTab?.Title ?? ""))),
            new("list_downloads", "Daftar unduhan (judul + status). Argumen: filter (opsional: active/queued/completed/failed).", args =>
            {
                var filter = args.TryGetValue("filter", out var f) ? f : "";
                var jobs = _downloads.Jobs.Where(j => filter switch
                {
                    "active" => j.Status == DownloadStatus.Downloading,
                    "queued" => j.Status == DownloadStatus.Queued,
                    "completed" => j.Status == DownloadStatus.Completed,
                    "failed" => j.Status == DownloadStatus.Failed,
                    _ => true,
                }).ToList();
                return Task.FromResult(jobs.Count == 0
                    ? "Tidak ada unduhan."
                    : string.Join("\n", jobs.Select(j => $"{j.Title} — {j.Status} ({(int)(j.Progress * 100)}%)")));
            }),
            new("pause_download", "Jeda unduhan yang judulnya mengandung teks argumen 'title'.", args =>
            {
                var q = args.TryGetValue("title", out var t) ? t : "";
                var job = _downloads.Jobs.FirstOrDefault(j => j.Title.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (job == null) return Task.FromResult($"Tidak ada unduhan dengan judul mengandung '{q}'.");
                _downloads.Pause(job);
                return Task.FromResult("Dijeda: " + job.Title);
            }),
            new("resume_download", "Lanjutkan unduhan yang judulnya mengandung teks argumen 'title'.", args =>
            {
                var q = args.TryGetValue("title", out var t) ? t : "";
                var job = _downloads.Jobs.FirstOrDefault(j => j.Title.Contains(q, StringComparison.OrdinalIgnoreCase));
                if (job == null) return Task.FromResult($"Tidak ada unduhan dengan judul mengandung '{q}'.");
                _downloads.Resume(job);
                return Task.FromResult("Dilanjutkan: " + job.Title);
            }),
            new("enqueue_link", "Antre unduhan dari link (argumen 'url'): resolve lalu antre kandidat pertama.", async args =>
            {
                var url = args.TryGetValue("url", out var u) ? u : "";
                if (string.IsNullOrWhiteSpace(url)) return "Argumen 'url' kosong.";
                try
                {
                    var settings = MdmSettings.Load();
                    var result = await LinkResolver.ResolveLinkAsync(url, settings.TeraboxNdus, settings.CobaltInstance);
                    var c = result.Candidates.FirstOrDefault();
                    if (c == null) return "Tidak ada media yang bisa diunduh dari link itu.";
                    var job = _downloads.Enqueue(c.Title, c.Url, c.Ext, c.Size, LinkResolver.PlatformLabel(result.Platform), c.Quality);
                    return $"Diantre: {job.Title} ({LinkResolver.PlatformLabel(result.Platform)})";
                }
                catch (Exception ex)
                {
                    return "Gagal resolve link: " + ex.Message;
                }
            }),
        };
    }

    /// <summary>Konfirmasi per panggilan alat (v0.6.0): dialog Ya/Tidak di UI thread.</summary>
    private Task<bool> ConfirmAiToolCallAsync(AiToolCall call)
    {
        var args = string.Join(", ", call.Args.Select(kv => $"{kv.Key}={kv.Value}"));
        var dialog = new MessageDialog(this, DialogFlags.Modal, MessageType.Question, ButtonsType.YesNo,
            $"AI meminta izin memakai alat.\n\nAlat: {call.Name}\nArgumen: {args}");
        var result = dialog.Run() == (int)ResponseType.Yes;
        dialog.Destroy();
        return Task.FromResult(result);
    }

    // --- Input suara (v0.6.0): rekam mic lewat ffmpeg, transkrip via Whisper ---

    private async Task AiMicAsync(Button micBtn)
    {
        if (_voiceInput.IsRecording)
        {
            micBtn.Label = "🎙";
            _statusLabel.Text = "Mentranskrip rekaman…";
            var whisper = new WhisperClient(_aiSettings);
            var (text, error) = await _voiceInput.StopAndTranscribeAsync(whisper);
            if (error != null)
            {
                _statusLabel.Text = "Input suara gagal: " + error;
                return;
            }
            if (!string.IsNullOrWhiteSpace(text))
            {
                _aiInput.Text = _aiInput.Text.Length == 0 ? text : _aiInput.Text + " " + text;
                _aiInput.Position = _aiInput.Text.Length;
            }
            _statusLabel.Text = "Transkrip selesai.";
            return;
        }
        if (!new AiClient(_aiSettings).Configured)
        {
            ShowAiSettings();
            _statusLabel.Text = "Isi base URL + kunci API dulu (tab AI → Pengaturan) — transkrip memakai provider yang sama.";
            return;
        }
        var (ok, startError) = await _voiceInput.StartRecordingAsync();
        if (!ok)
        {
            _statusLabel.Text = "Input suara gagal: " + startError;
            return;
        }
        micBtn.Label = "⏹";
        _statusLabel.Text = "Merekam… ketuk ⏹ untuk berhenti dan transkrip.";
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

    private async void PickAiAttachment()
    {
        var dialog = new FileChooserDialog("Lampirkan foto/file", this, FileChooserAction.Open,
            "Batal", ResponseType.Cancel, "Pilih", ResponseType.Accept);
        if (dialog.Run() == (int)ResponseType.Accept)
        {
            var ext = System.IO.Path.GetExtension(dialog.Filename).ToLowerInvariant();
            try
            {
                // v0.6.0: lampiran video (frame kunci + transkrip) / ZIP (teks dari entri).
                if (ext is ".mp4" or ".mov" or ".webm" or ".mkv" or ".m4v")
                {
                    _aiAttachmentName.Text = "📎 " + System.IO.Path.GetFileName(dialog.Filename) + " — memproses video…";
                    _aiAttachmentRow.ShowAll();
                    var whisper = new WhisperClient(_aiSettings);
                    var prepared = await AttachmentProcessor.PrepareVideoAsync(dialog.Filename, whisper);
                    _aiAttachment = prepared.Images.FirstOrDefault();
                    _aiAttachmentText = prepared.TextContent;
                    _aiAttachmentName.Text = "📎 " + System.IO.Path.GetFileName(dialog.Filename) + $" ({prepared.Images.Count} frame" +
                        (prepared.TextContent != null ? " + transkrip)" : ")");
                    if (_aiAttachment == null && _aiAttachmentText == null)
                        _statusLabel.Text = "Video tidak bisa diproses (butuh ffmpeg + Whisper).";
                }
                else if (ext == ".zip")
                {
                    _aiAttachmentName.Text = "📎 " + System.IO.Path.GetFileName(dialog.Filename) + " — mengekstrak ZIP…";
                    _aiAttachmentRow.ShowAll();
                    var prepared = await AttachmentProcessor.PrepareZipAsync(dialog.Filename);
                    _aiAttachment = null;
                    _aiAttachmentText = prepared.TextContent;
                    _aiAttachmentName.Text = "📎 " + System.IO.Path.GetFileName(dialog.Filename) + " (teks ZIP)";
                }
                else
                {
                    _aiAttachment = AiAttachment.Prepare(dialog.Filename);
                    _aiAttachmentText = null;
                    _aiAttachmentName.Text = "📎 " + _aiAttachment.Name;
                    _aiAttachmentRow.ShowAll();
                }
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

    /// <summary>Satu kartu workspace. Hanya tujuan yang BENAR-BENAR ada yang ditampilkan (aturan iOS: tanpa placeholder) — Musik (slice 4 parkir), Tambah Torrent (tidak ada UI tambah torrent), Remote Control, API Tester, DevTools, dan Proxy &amp; DNS tidak ada di sini.</summary>
    private sealed record ToolCard(string Icon, string Title, string Subtitle, string Category, string? Pill, System.Action OnClick);

    private List<ToolCard> BuildToolCards()
    {
        var s = MdmSettings.Load();
        var debridCount = Enum.GetValues<DebridService>().Count(svc => s.GetDebridKey(svc) != null);
        return new()
        {
            new("🎬", "Video Grabber", "Deteksi media di halaman → unduh.", "Unduhan", null, () => _notebook.CurrentPage = 0),
            new("☁️", "Terabox", "Tempel link → resolve → unduh.", "Unduhan", null, ShowDownloadsWithLinkFocus),
            new("▶️", "YouTube", "Tempel link video → unduh .mp4.", "Unduhan", null, ShowDownloadsWithLinkFocus),
            new("🔶", "MEGA", "Tempel link publik → dekripsi + unduh.", "Unduhan", null, ShowDownloadsWithLinkFocus),
            new("🔗", "Debrid", "Kunci API layanan debrid.", "Unduhan", $"{debridCount}/5 Key", () => _debridKeyEntries[DebridService.RealDebrid].GrabFocus()),
            new("📋", "Log Diagnostik", "Rekaman jaringan + ekspor HAR / JSON / HTML.", "Developer", null, () => ShowForensics()),
            new("🔲", "Pindai QR", "Ketik teks jadi QR, atau pindai dari gambar PNG.", "Developer", null, () =>
            {
                var d = new QrDialog(url => ActiveBrowserView.Load(url), this);
                d.Run();
                d.Destroy();
            }),
            new("🛡️", "AdBlock & Ekstensi", "Saklar script + impor .js.", "Privasi", null, () =>
            {
                var d = new UserscriptsDialog(this);
                d.Run();
                d.Destroy();
                foreach (var t in _browserTabs) t.View.RefreshInjectionScript();
            }),
            new("🔑", "Kata Sandi", "Simpan + isi otomatis di browser.", "Privasi", null, () =>
            {
                var d = new PasswordsDialog(this);
                d.Run();
                d.Destroy();
            }),
            new("📶", "Berbagi Berkas", "Server file LAN + kode QR.", "Jaringan", null, () => ShowFileSharing()),
        };
    }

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
        foreach (var svc in Enum.GetValues<DebridService>())
        {
            _toolsDebridBox.PackStart(new Label(svc.Label()) { Halign = Align.Start }, false, false, 0);
            var entry = new Entry();
            _debridKeyEntries[svc] = entry;
            _toolsDebridBox.PackStart(entry, false, false, 0);
        }
        RefreshToolsCards();
        RefreshToolsPage();
    }

    private void RefreshToolsCards()
    {
        var category = _toolsCategoryBox.SelectedRow?.Index switch
        {
            1 => "Unduhan",
            2 => "Developer",
            3 => "Privasi",
            4 => "Jaringan",
            _ => null,
        };
        var q = _toolsSearchEntry.Text.Trim();
        foreach (var child in _toolsCardBox.Children.ToArray()) _toolsCardBox.Remove(child);
        foreach (var card in BuildToolCards())
        {
            if (category != null && card.Category != category) continue;
            if (q.Length > 0
                && !card.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !card.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            var b = new Button { WidthRequest = 220 };
            var stack = new Box(Orientation.Vertical, 2) { Margin = 8 };
            var head = new Box(Orientation.Horizontal, 8);
            head.PackStart(new Label(card.Icon) { Halign = Align.Start }, false, false, 0);
            head.PackStart(new Label(card.Title) { Halign = Align.Start }, false, false, 0);
            stack.PackStart(head, false, false, 0);
            stack.PackStart(new Label(card.Subtitle) { Halign = Align.Start, Wrap = true }, false, false, 0);
            if (card.Pill != null)
                stack.PackStart(new Label(card.Pill) { Halign = Align.Start }, false, false, 0);
            b.Add(stack);
            b.Clicked += (_, _) => card.OnClick();
            _toolsCardBox.Add(b);
        }
        _toolsCardBox.ShowAll();
    }

    private void ShowDownloadsWithLinkFocus()
    {
        _notebook.CurrentPage = 1;
        _linkEntry.GrabFocus();
    }

    private void RefreshToolsPage()
    {
        var s = MdmSettings.Load();
        _toolsNdusEntry.Text = s.TeraboxNdus ?? "";
        _toolsCobaltEntry.Text = s.CobaltInstance;
        foreach (var (svc, entry) in _debridKeyEntries) entry.Text = s.GetDebridKey(svc) ?? "";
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
        foreach (var (svc, entry) in _debridKeyEntries) s.SetDebridKey(svc, entry.Text);
        s.Save();
        RefreshToolsCards();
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
