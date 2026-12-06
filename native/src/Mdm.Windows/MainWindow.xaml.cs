using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using CefSharp;
using CefSharp.Wpf;
using Mdm.Core;

namespace Mdm.Windows;

public partial class MainWindow : Window
{
    private readonly List<BrowserTab> _tabs = new();
    private readonly ClosedTabStack _closedTabs = new();
    private BrowserTab? _activeTab;
    private readonly DownloadManager _downloads = new();
    private readonly InterceptRuleStore _interceptRules = InterceptRuleStore.Load();
    private readonly Queue<(string Scope, ForensicEvent Ev)> _bpQueue = new();
    private bool _bpDialogOpen;
    private string _lastMediaJson = string.Empty;

    private ChromiumWebBrowser ActiveBrowser => _activeTab!.Browser;
    private BrowserBridge ActiveBridge => _activeTab!.Bridge;

    /// <summary>
    /// Folder profil CEF (cache + cookies + Extensions + WidevineCdm).
    /// Batch F: dipakai juga ExtensionsWindow / WidevineWindow.
    /// </summary>
    public static readonly string CefProfileDir = System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "MisterDownloadManager", "cef-cache");

    public MainWindow()
    {
        InitializeComponent();
        // CefSharp butuh Cef.Initialize sekali sebelum browser dipakai.
        // Dipanggil di sini karena XAML membuat ChromiumWebBrowser saat load.
        var settings = new CefSettings
        {
            // Cache + cookies persisten di %LocalAppData%\MisterDownloadManager
            CachePath = CefProfileDir,
            PersistSessionCookies = true,
        };
        // v0.7.0 Batch C: proxy dari pengaturan (berlaku saat CEF start;
        // ubah proxy → restart aplikasi). DNS kustom hanya tersimpan.
        var proxyArg = MdmSettings.Load().Proxy.ProxyServerArg;
        if (proxyArg != null) settings.CefCommandLineArgs["proxy-server"] = proxyArg;
        // v0.7.0 Batch F: ekstensi unpacked dimuat saat start lewat flag
        // --load-extension (CefSharp 156 tidak punya API LoadExtension).
        var unpacked = MdmSettings.Load().UnpackedExtensionPaths
            .Where(p => Directory.Exists(Path.Combine(p, "manifest.json"))).ToList();
        if (unpacked.Count > 0)
            settings.CefCommandLineArgs["load-extension"] = string.Join(",", unpacked);
        if (Cef.IsInitialized != true)
        {
            Cef.Initialize(settings);
        }
        // v0.7.0 Batch F: pastikan file External Extensions ada untuk semua
        // ID Web Store yang dikonfigurasi (Chromium mengunduhnya sendiri).
        foreach (var id in MdmSettings.Load().WebStoreExtensionIds)
            ChromeExtensions.WriteExternalExtension(CefProfileDir, id);
        // Antrean unduhan (Mdm.Core): pulihkan antrean yang belum selesai.
        var mdmSettings = MdmSettings.Load();
        _downloads.Connections = mdmSettings.Connections;
        _downloads.Scheduler = DownloadScheduler.FromSettings(mdmSettings);
        _downloads.Load();
        _downloads.JobsChanged += () =>
            Dispatcher.Invoke(() => { RefreshDownloads(); RefreshHistory(); });
        StartClipboardWatcher(mdmSettings);
        // v0.7.0 Batch D: breakpoint ditahan → dialog jeda (antrean,
        // satu dialog sekali jalan; JS auto-lanjut setelah 60 dtk).
        ForensicStore.Instance.PendingBreakpoint += (scope, ev) =>
            Dispatcher.Invoke(() => { _bpQueue.Enqueue((scope, ev)); ShowNextBreakpoint(); });
        // Tab browser pertama (v0.7.0): halaman awal native, bukan Google.
        NewTab();
        RefreshDownloads();
        RefreshHistory();
        BuildToolsPage();
        InitAi();
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not ListBoxItem item) return;
        var tag = item.Tag?.ToString() ?? "Browser";
        BrowserPage.Visibility = tag == "Browser" ? Visibility.Visible : Visibility.Collapsed;
        DownloadsPage.Visibility = tag == "Downloads" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = tag == "History" ? Visibility.Visible : Visibility.Collapsed;
        AiPage.Visibility = tag == "Ai" ? Visibility.Visible : Visibility.Collapsed;
        ToolsPage.Visibility = tag == "Tools" ? Visibility.Visible : Visibility.Collapsed;
        OtherPage.Visibility = tag == "Music" ? Visibility.Visible : Visibility.Collapsed;
        if (tag == "History") RefreshHistory();
        if (tag == "Downloads") RefreshDownloads();
        if (tag == "Ai") RenderAiMessages();
        if (tag == "Tools") RefreshToolsPage();
        OtherTitle.Text = tag == "Music" ? "Musik" : "";
    }

    private void Go_Click(object sender, RoutedEventArgs e) => Navigate();
    // --- Tab browser + buka-ulang tab (paritas v1.1.20) ---
    /// <summary>Tab baru; tanpa URL = tab halaman awal (v0.7.0, port iOS showsStartPage).
    /// incognito = konteks request terpisah tanpa cache persisten (v0.6.0, port iOS).</summary>
    private BrowserTab NewTab(string? url = null, bool incognito = false, string? groupId = null)
    {
        ChromiumWebBrowser browser;
        if (incognito)
        {
            // RequestContext tanpa CachePath = penyimpanan in-memory (ala
            // incognito Chrome). Disetel SEBELUM Load — tidak bisa diganti
            // setelah browser dibuat.
            browser = new ChromiumWebBrowser();
            browser.RequestContext = new RequestContext(new RequestContextSettings { CachePath = "" });
        }
        else
        {
            browser = new ChromiumWebBrowser();
        }
        var bridge = new BrowserBridge(browser);
        var tab = new BrowserTab { Id = Guid.NewGuid(), Browser = browser, Bridge = bridge, IsIncognito = incognito, GroupId = groupId, IsStartPage = url == null };
        bridge.Scope = tab.Id.ToString();
        bridge.MediaFound += json => Dispatcher.Invoke(() =>
        {
            // Media tab latar tidak boleh menguasai tombol "Unduh video".
            if (_activeTab != tab) return;
            _lastMediaJson = json;
            StatusText.Text = "Media ditemukan: " + json;
        });
        bridge.ShareRequested += json =>
            Dispatcher.Invoke(() => StatusText.Text = "Share Terabox: " + json);
        bridge.DevToolsMessage += json => DevToolsStore.Instance.RecordFromJson(tab.Id.ToString(), json);
        bridge.LogMessage += msg =>
            Dispatcher.Invoke(() => StatusText.Text = msg);
        browser.AddressChanged += (_, e) => Dispatcher.Invoke(() =>
        {
            if (_activeTab != tab) return;
            var addr = e.NewValue as string ?? string.Empty;
            AddressBox.Text = addr;
            if (addr.Length > 0 && tab.IsStartPage)
            {
                tab.IsStartPage = false;
                StartPagePanel.Visibility = Visibility.Collapsed;
            }
            ApplySiteSettings(tab);
        });
        browser.TitleChanged += (_, e) => Dispatcher.Invoke(() =>
        {
            var title = e.NewValue?.ToString();
            tab.Title = string.IsNullOrWhiteSpace(title) ? tab.Browser.Address : title!;
            RefreshTabStrip();
        });
        browser.StatusMessage += (_, e) => Dispatcher.Invoke(() =>
        {
            if (_activeTab != tab) return;
            StatusText.Text = e.Value ?? string.Empty;
        });
        browser.LoadingStateChanged += (_, e) => Dispatcher.Invoke(() =>
        {
            if (_activeTab != tab) return;
            StatusText.Text = e.IsLoading ? "Memuat…" : "Selesai";
            // v0.7.0: halaman selesai dimuat = terapkan zoom per situs +
            // perbaikan viewport pinch-zoom + catat riwayat browser.
            if (!e.IsLoading && !tab.IsIncognito && !string.IsNullOrEmpty(tab.Browser.Address)
                && tab.Browser.Address != "about:blank")
            {
                ApplyZoom(tab);
                BrowserHistoryStore.Add(tab.Title, tab.Browser.Address);
            }
            // v0.7.0 Batch D: push aturan intercept ke halaman (juga tab
            // incognito — intercept itu alat, bukan riwayat).
            if (!e.IsLoading && !string.IsNullOrEmpty(tab.Browser.Address)
                && tab.Browser.Address != "about:blank")
            {
                tab.Browser.GetMainFrame()?.ExecuteJavaScriptAsync(_interceptRules.BuildPushScript());
            }
        });
        if (url != null) browser.Load(url);
        _tabs.Add(tab);
        BrowserHost.Children.Add(browser);
        browser.Visibility = Visibility.Collapsed;
        ActivateTab(tab);
        return tab;
    }

    private void ActivateTab(BrowserTab tab)
    {
        _activeTab = tab;
        foreach (var t in _tabs) t.Browser.Visibility = t == tab ? Visibility.Visible : Visibility.Collapsed;
        AddressBox.Text = tab.IsStartPage ? string.Empty : (tab.Browser.Address ?? string.Empty);
        StartPagePanel.Visibility = tab.IsStartPage ? Visibility.Visible : Visibility.Collapsed;
        if (tab.IsStartPage) BuildStartPage();
        RefreshTabStrip();
    }

    private void RefreshTabStrip()
    {
        TabStrip.Children.Clear();
        var groups = MdmSettings.Load().TabGroups;
        foreach (var tab in _tabs)
        {
            var title = tab.Title.Length > 24 ? tab.Title[..24] + "…" : tab.Title;
            // v0.6.0: titik warna grup + penanda incognito di depan judul.
            var prefix = "";
            if (tab.IsIncognito) prefix += "◉ ";
            var group = tab.GroupId == null ? null : groups.FirstOrDefault(g => g.Id == tab.GroupId);
            var btn = new Button
            {
                Content = prefix + title,
                FontWeight = tab == _activeTab ? FontWeights.Bold : FontWeights.Normal,
                Margin = new Thickness(0, 0, 2, 0),
                Padding = new Thickness(8, 2, 8, 2),
            };
            if (group != null)
            {
                try { btn.BorderBrush = (System.Windows.Media.Brush)new System.Windows.Media.BrushConverter().ConvertFromString(group.Color)!; btn.BorderThickness = new Thickness(0, 0, 0, 3); } catch { }
            }
            var t = tab;
            btn.Click += (_, _) => ActivateTab(t);
            btn.ContextMenu = BuildTabMenu(t);
            TabStrip.Children.Add(btn);
            var close = new Button
            {
                Content = "×",
                Width = 24,
                Margin = new Thickness(0, 0, 8, 0),
                Padding = new Thickness(0, 2, 0, 2),
                ToolTip = "Tutup tab (Ctrl+W)",
            };
            close.Click += (_, _) => CloseTab(t);
            TabStrip.Children.Add(close);
        }
        ReopenTabButton.IsEnabled = _closedTabs.Count > 0;
    }

    /// <summary>Menu klik-kanan tab (v0.6.0): pindah grup / grup baru / kelola grup.</summary>
    private ContextMenu BuildTabMenu(BrowserTab tab)
    {
        var menu = new ContextMenu();
        var settings = MdmSettings.Load();
        var moveItem = new MenuItem { Header = "Pindah ke grup" };
        var noGroup = new MenuItem { Header = "Tanpa grup" };
        noGroup.Click += (_, _) => { tab.GroupId = null; RefreshTabStrip(); };
        moveItem.Items.Add(noGroup);
        foreach (var g in settings.TabGroups)
        {
            var item = new MenuItem { Header = $"{g.Name}" };
            var gid = g.Id;
            item.Click += (_, _) => { tab.GroupId = gid; RefreshTabStrip(); };
            moveItem.Items.Add(item);
        }
        menu.Items.Add(moveItem);
        var newGroup = new MenuItem { Header = "Grup baru…" };
        newGroup.Click += (_, _) => ShowNewGroupDialog(tab);
        menu.Items.Add(newGroup);
        var manage = new MenuItem { Header = "Kelola grup…" };
        manage.Click += (_, _) => ShowManageGroupsDialog();
        menu.Items.Add(manage);
        return menu;
    }

    private void CloseTab(BrowserTab tab)
    {
        // Tab halaman awal tidak dicatat (ala iOS: tab start page tidak
        // pernah masuk tumpukan tab yang ditutup). Tab incognito juga tidak
        // dicatat (v0.6.0).
        if (!tab.IsIncognito && !tab.IsStartPage && tab.Browser.Address is { Length: > 0 } addr)
            _closedTabs.Record(tab.Title, addr);
        if (_tabs.Count == 1)
        {
            // Tab terakhir: reset jadi halaman awal yang segar (ala iOS),
            // bukan menutup jendela.
            ShowStartPage(tab);
            return;
        }
        var idx = _tabs.IndexOf(tab);
        _tabs.Remove(tab);
        BrowserHost.Children.Remove(tab.Browser);
        tab.Browser.Dispose();
        ActivateTab(_tabs[Math.Max(0, idx - 1)]);
    }

    private void ReopenClosedTab()
    {
        var closed = _closedTabs.Reopen();
        if (closed == null) return;
        NewTab(closed.Url);
        RefreshTabStrip();
    }

    private void NewTab_Click(object sender, RoutedEventArgs e) => NewTab();

    private void NewIncognitoTab_Click(object sender, RoutedEventArgs e) => NewTab(incognito: true);

    private void ReopenTab_Click(object sender, RoutedEventArgs e) => ReopenClosedTab();

    /// <summary>Tab yang DevTools Chromium-nya sedang terbuka (F12) — untuk toggle per tab.</summary>
    private readonly HashSet<Guid> _devToolsOpen = new();

    /// <summary>F12 ala Chrome: buka/tutup DevTools Chromium asli di jendelanya sendiri (bukan DevTools kustom MDM).</summary>
    private void ToggleDevTools()
    {
        var tab = _activeTab;
        if (tab == null) return;
        if (_devToolsOpen.Contains(tab.Id))
        {
            tab.Browser.CloseDevTools();
            _devToolsOpen.Remove(tab.Id);
        }
        else
        {
            tab.Browser.ShowDevTools();
            _devToolsOpen.Add(tab.Id);
        }
        // Catatan: kalau jendela DevTools ditutup pakai tombol X-nya sendiri,
        // set ini ketinggalan satu langkah — F12 berikutnya menutup (no-op)
        // lalu F12 setelahnya membuka lagi.
    }

    /// <summary>v0.7.0 Batch D: tampilkan dialog breakpoint berikutnya
    /// (satu sekali jalan). Resolve dieval di tab asal request.</summary>
    private void ShowNextBreakpoint()
    {
        if (_bpDialogOpen || _bpQueue.Count == 0) return;
        var (scope, ev) = _bpQueue.Dequeue();
        var bpId = ev.Detail["bpId"]?.GetValue<string>() ?? "";
        var tab = _tabs.FirstOrDefault(t => t.Id.ToString() == scope);
        if (tab == null || bpId.Length == 0)
        {
            // Tab sudah ditutup — JS auto-lanjut sendiri setelah 60 dtk.
            ShowNextBreakpoint();
            return;
        }
        var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (ev.Detail["reqHeaders"] is JsonObject reqH)
        {
            foreach (var kv in reqH) headers[kv.Key] = kv.Value?.GetValue<string>() ?? "";
        }
        var body = ev.Detail["reqBody"]?.GetValue<string>() ?? "";
        _bpDialogOpen = true;
        var dialog = new BreakpointDialog(ev.Detail["message"]?.GetValue<string>() ?? "Breakpoint",
            ev.Method, ev.Url, headers, body,
            (action, newUrl, newHeaders, newBody) =>
                tab.Browser.GetMainFrame()?.ExecuteJavaScriptAsync(
                    InterceptRuleStore.BuildResolveScript(bpId, action, newUrl, newHeaders, newBody)));
        dialog.Owner = this;
        dialog.Closed += (_, _) => { _bpDialogOpen = false; ShowNextBreakpoint(); };
        dialog.ShowDialog();
    }

    protected override void OnKeyDown(KeyEventArgs e)
    {
        if (e.Key == Key.F12) { ToggleDevTools(); e.Handled = true; }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && (e.Key == Key.I || e.Key == Key.C)) { ToggleDevTools(); e.Handled = true; }
        else if (Keyboard.Modifiers == ModifierKeys.Control)
        {
            if (e.Key == Key.T) { NewTab(); e.Handled = true; }
            else if (e.Key == Key.W && _activeTab != null) { CloseTab(_activeTab); e.Handled = true; }
            else if (e.Key == Key.F) { ShowFindBar(); e.Handled = true; }
            else if (e.Key == Key.P) { Print_Click(this, new RoutedEventArgs()); e.Handled = true; }
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.T)
        {
            ReopenClosedTab(); e.Handled = true;
        }
        else if (Keyboard.Modifiers == (ModifierKeys.Control | ModifierKeys.Shift) && e.Key == Key.N)
        {
            NewTab(incognito: true); e.Handled = true;
        }
        base.OnKeyDown(e);
    }

    private void Back_Click(object sender, RoutedEventArgs e) { if (ActiveBrowser.CanGoBack) ActiveBrowser.Back(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { if (ActiveBrowser.CanGoForward) ActiveBrowser.Forward(); }
    private void Reload_Click(object sender, RoutedEventArgs e) => ActiveBrowser.Reload();

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Navigate();
    }

    private void Navigate()
    {
        var text = AddressBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(text)) return;
        var url = SearchEngine.ResolveAddressInput(text, MdmSettings.Load().SearchEngine);
        if (url == null) return;
        if (_activeTab != null)
        {
            _activeTab.IsStartPage = false;
            StartPagePanel.Visibility = Visibility.Collapsed;
        }
        ActiveBrowser.Load(url);
    }

    // --- Halaman awal / bookmark / daftar bacaan / cetak (v0.7.0) ---
    private void Home_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab != null) ShowStartPage(_activeTab);
    }

    /// <summary>Ubah tab jadi tab halaman awal (ala iOS): hentikan muatan, tampilkan panel.</summary>
    private void ShowStartPage(BrowserTab tab)
    {
        tab.IsStartPage = true;
        tab.Title = "Tab baru";
        try { tab.Browser.Stop(); } catch { }
        AddressBox.Text = string.Empty;
        StartPagePanel.Visibility = Visibility.Visible;
        BuildStartPage();
        RefreshTabStrip();
        ActivateTab(tab);
    }

    private void Bookmark_Click(object sender, RoutedEventArgs e)
    {
        var url = _activeTab?.Browser.Address;
        if (string.IsNullOrWhiteSpace(url) || _activeTab?.IsStartPage == true)
        {
            StatusText.Text = "Buka dulu halaman web untuk disimpan ke favorit.";
            return;
        }
        var settings = MdmSettings.Load();
        if (settings.Bookmarks.Any(b => b.Url == url))
        {
            StatusText.Text = "Sudah ada di favorit.";
            return;
        }
        settings.Bookmarks.Add(new Bookmark(Guid.NewGuid().ToString(), _activeTab!.Title, url));
        settings.Save();
        StatusText.Text = "Ditambahkan ke favorit.";
    }

    private void Print_Click(object sender, RoutedEventArgs e)
    {
        if (_activeTab == null || _activeTab.IsStartPage || string.IsNullOrEmpty(_activeTab.Browser.Address))
        {
            StatusText.Text = "Buka dulu halaman web untuk mencetak.";
            return;
        }
        try
        {
            ActiveBrowser.Print();
            StatusText.Text = "Dialog cetak dibuka.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Cetak gagal: " + ex.Message;
        }
    }

    /// <summary>Terapkan zoom per situs + perbaikan viewport pinch-zoom (v0.7.0, port iOS applyZoom).</summary>
    private void ApplyZoom(BrowserTab tab)
    {
        try
        {
            var host = SiteSettingsStore.HostOf(tab.Browser.Address);
            if (string.IsNullOrWhiteSpace(host)) return;
            var scale = SiteZoom.ZoomScaleFor(host, MdmSettings.Load().SiteZoom);
            // CefSharp 156: ExecuteJavaScriptAsync ada di IFrame, bukan di browser langsung.
            tab.Browser.GetMainFrame()?.ExecuteJavaScriptAsync(SiteZoom.ApplyZoomScript(scale));
            tab.Browser.GetMainFrame()?.ExecuteJavaScriptAsync(SiteZoom.PinchZoomScript);
        }
        catch { }
    }

    private void DownloadVideo_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(_lastMediaJson))
        {
            StatusText.Text = "Belum ada media terdeteksi di halaman ini.";
            return;
        }
        try
        {
            using var doc = JsonDocument.Parse(_lastMediaJson);
            var root = doc.RootElement;
            var url = root.TryGetProperty("url", out var u) ? u.GetString() ?? "" : "";
            var type = root.TryGetProperty("type", out var t) ? t.GetString() ?? "video" : "video";
            if (url.Length == 0)
            {
                StatusText.Text = "Media terdeteksi tapi tanpa URL.";
                return;
            }
            var title = TitleFromUrl(url);
            var ext = ExtFromUrl(url);
            _downloads.Enqueue(title, url, ext, 0, type == "video" ? "Video" : "Link");
            StatusText.Text = "Ditambahkan ke antrean: " + title;
            // Pindah ke tab Unduh supaya progresnya langsung kelihatan.
            ShowPage("Downloads");
        }
        catch (JsonException)
        {
            StatusText.Text = "Media terakhir tidak bisa dibaca: " + _lastMediaJson;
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

    // --- Tab Unduh: tabel + detail (paritas v1.1.20 MacDownloadsView). ---
    // Pekerjaan sedikit (antrean maks puluhan), rebuild penuh tiap 250 ms
    // lebih sederhana dan aman daripada binding INotifyPropertyChanged.
    private DownloadFilter _dlFilter = DownloadFilter.All;
    private DownloadSort _dlSort = DownloadSort.Newest;
    private DownloadCategory? _dlCategory;

    /// <summary>Deteksi link clipboard (v0.6.0, port iOS): tiap link ditawarkan sekali — isi LinkInput + status.</summary>
    private ClipboardLinkWatcher? _clipboardWatcher;

    private void StartClipboardWatcher(MdmSettings settings)
    {
        _clipboardWatcher = new ClipboardLinkWatcher(
            () =>
            {
                try { return System.Windows.Clipboard.GetText(); }
                catch { return null; }
            },
            settings.ClipboardOfferedLinks);
        _clipboardWatcher.LinkDetected += url => Dispatcher.Invoke(() =>
        {
            var s = MdmSettings.Load();
            s.ClipboardOfferedLinks = _clipboardWatcher!.Offered.ToList();
            s.Save();
            if (string.IsNullOrWhiteSpace(LinkInput.Text))
            {
                LinkInput.Text = url;
                ResolveStatus.Text = "Link terdeteksi dari clipboard — tekan Cari untuk melihat pilihan.";
            }
            StatusText.Text = "Link terdeteksi dari clipboard: " + url;
        });
        var timer = new System.Windows.Threading.DispatcherTimer
        {
            Interval = TimeSpan.FromSeconds(2),
        };
        timer.Tick += (_, _) => _clipboardWatcher?.Poll();
        timer.Start();
    }

    private void DlCategory_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _dlCategory = DlCategoryBox.SelectedIndex switch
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
    }
    private string? _selectedJobId;

    private void DlFilter_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _dlFilter = DlFilterBox.SelectedIndex switch
        {
            1 => DownloadFilter.Active,
            2 => DownloadFilter.Queued,
            3 => DownloadFilter.Paused,
            4 => DownloadFilter.Completed,
            5 => DownloadFilter.Failed,
            _ => DownloadFilter.All,
        };
        RefreshDownloads();
    }

    private void DlSort_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        _dlSort = DlSortBox.SelectedIndex switch
        {
            1 => DownloadSort.Oldest,
            2 => DownloadSort.Name,
            3 => DownloadSort.Largest,
            _ => DownloadSort.Newest,
        };
        RefreshDownloads();
    }

    private void DlSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshDownloads();
    }

    private void PauseAll_Click(object sender, RoutedEventArgs e) => _downloads.PauseAll();
    private void ResumeAll_Click(object sender, RoutedEventArgs e) => _downloads.StartAll();

    private void RefreshDownloads()
    {
        var jobs = DownloadTableQuery.Apply(_downloads.Jobs, _dlFilter, DlSearchBox?.Text, _dlSort, _dlCategory);
        var running = _downloads.Jobs.Count(j => j.Status == DownloadStatus.Downloading);
        var queued = _downloads.Jobs.Count(j => j.Status == DownloadStatus.Queued);
        var summary = _downloads.Jobs.Count == 0
            ? "Belum ada unduhan. Buka halaman video, lalu tekan “Unduh video”."
            : $"{running} berjalan, {queued} antre, {_downloads.Jobs.Count} total";
        if (_downloads.Scheduler.Enabled && !_downloads.Scheduler.IsWithinWindow(DateTime.Now))
            summary += $" • Di luar jadwal unduhan ({_downloads.Scheduler.Start:hh\\:mm}–{_downloads.Scheduler.End:hh\\:mm}) — antrean menunggu";
        DownloadsSummary.Text = summary;
        DownloadsListView.Items.Clear();
        ListViewItem? selected = null;
        foreach (var job in jobs)
        {
            var item = new ListViewItem { Content = BuildDownloadRow(job), Tag = job.Id };
            item.ContextMenu = BuildDownloadMenu(job);
            if (job.Id == _selectedJobId) selected = item;
            DownloadsListView.Items.Add(item);
        }
        if (selected != null) selected.IsSelected = true;
        RefreshDownloadDetail();
    }

    /// <summary>Satu baris tabel (ala MacDownloadsView): ikon status, nama + host•ukuran, % + kecepatan/status, bilah progres tipis.</summary>
    private static UIElement BuildDownloadRow(DownloadJob job)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(84) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
        var (glyph, color) = job.Status switch
        {
            DownloadStatus.Downloading => ("↓", System.Windows.Media.Brushes.DodgerBlue),
            DownloadStatus.Queued => ("⏳", System.Windows.Media.Brushes.Gray),
            DownloadStatus.Paused => ("⏸", System.Windows.Media.Brushes.Orange),
            DownloadStatus.Completed => ("✓", System.Windows.Media.Brushes.Green),
            DownloadStatus.Failed => ("✕", System.Windows.Media.Brushes.Red),
            _ => ("?", System.Windows.Media.Brushes.Gray),
        };
        var icon = new TextBlock { Text = glyph, Foreground = color, FontSize = 14, VerticalAlignment = VerticalAlignment.Center };
        Grid.SetColumn(icon, 0);
        grid.Children.Add(icon);
        var nameStack = new StackPanel();
        nameStack.Children.Add(new TextBlock { Text = job.Title, FontWeight = FontWeights.Bold, TextTrimming = TextTrimming.CharacterEllipsis });
        var host = JobHost(job);
        nameStack.Children.Add(new TextBlock
        {
            Text = host + " • " + (job.Size > 0 ? DownloadEngine.FormatBytes(job.Size) : "Ukuran tidak diketahui"),
            Foreground = System.Windows.Media.Brushes.Gray,
            TextTrimming = TextTrimming.CharacterEllipsis,
        });
        Grid.SetColumn(nameStack, 1);
        grid.Children.Add(nameStack);
        var rightStack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        rightStack.Children.Add(new TextBlock { Text = $"{job.Progress:P0}", HorizontalAlignment = HorizontalAlignment.Right, FontFamily = new System.Windows.Media.FontFamily("Consolas") });
        var rightText = job.Status == DownloadStatus.Downloading && job.SpeedBps > 0
            ? DownloadEngine.FormatBytes(job.SpeedBps) + "/s"
            : StatusLabel(job.Status);
        rightStack.Children.Add(new TextBlock { Text = rightText, Foreground = System.Windows.Media.Brushes.Gray, HorizontalAlignment = HorizontalAlignment.Right });
        Grid.SetColumn(rightStack, 2);
        grid.Children.Add(rightStack);
        var bar = new ProgressBar
        {
            Minimum = 0, Maximum = 1, Value = job.Progress, Height = 8,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
        };
        if (job.Status == DownloadStatus.Failed) bar.Foreground = System.Windows.Media.Brushes.Red;
        Grid.SetColumn(bar, 3);
        grid.Children.Add(bar);
        return grid;
    }

    private static string JobHost(DownloadJob job)
    {
        try
        {
            var host = new Uri(job.Url).Host;
            if (host.Length > 0) return host;
        }
        catch { }
        return string.IsNullOrEmpty(job.PlatformLabel) ? "—" : job.PlatformLabel;
    }

    private static string StatusLabel(DownloadStatus status) => status switch
    {
        DownloadStatus.Downloading => "Mengunduh",
        DownloadStatus.Queued => "Antre",
        DownloadStatus.Paused => "Jeda",
        DownloadStatus.Completed => "Selesai",
        DownloadStatus.Failed => "Gagal",
        _ => status.ToString(),
    };

    private ContextMenu BuildDownloadMenu(DownloadJob job)
    {
        var menu = new ContextMenu();
        if (job.Status == DownloadStatus.Downloading)
            menu.Items.Add(MenuItem("Jeda", () => _downloads.Pause(job)));
        if (job.Status != DownloadStatus.Downloading && job.Status != DownloadStatus.Completed)
            menu.Items.Add(MenuItem("Mulai / Lanjutkan", () => _downloads.Resume(job)));
        if (job.Status == DownloadStatus.Failed)
            menu.Items.Add(MenuItem("Coba lagi", () => _downloads.Resume(job)));
        if (menu.Items.Count > 0) menu.Items.Add(new Separator());
        var openItem = MenuItem("Buka File", () => OpenPath(job.FilePath!));
        openItem.IsEnabled = job.FilePath != null && File.Exists(job.FilePath);
        menu.Items.Add(openItem);
        menu.Items.Add(MenuItem("Tampilkan di folder", () => ShowInFolder(job)));
        // v0.6.0: ekstrak arsip hasil unduhan (ZIP/TAR) ke subfolder senama.
        if (job.Status == DownloadStatus.Completed && job.FilePath != null
            && ArchiveExtractor.IsArchive(job.FilePath) && File.Exists(job.FilePath))
        {
            menu.Items.Add(MenuItem("Ekstrak di sini", () => ExtractArchive(job)));
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(MenuItem("Hapus", () => _downloads.Cancel(job)));
        return menu;
    }

    /// <summary>Ekstrak arsip (v0.6.0) ke subfolder senama di folder unduhan.</summary>
    private void ExtractArchive(DownloadJob job)
    {
        if (job.FilePath == null) return;
        try
        {
            var dest = Path.Combine(DownloadPaths.DownloadFolder,
                Path.GetFileNameWithoutExtension(job.FilePath));
            var files = ArchiveExtractor.Extract(job.FilePath, dest);
            StatusText.Text = $"Diekstrak: {files.Count} file ke {dest}";
            RefreshHistory();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Ekstrak gagal: " + ex.Message;
        }
    }

    private static MenuItem MenuItem(string header, Action onClick)
    {
        var item = new MenuItem { Header = header };
        item.Click += (_, _) => onClick();
        return item;
    }

    private static void ShowInFolder(DownloadJob job)
    {
        try
        {
            if (job.FilePath != null && File.Exists(job.FilePath))
            {
                Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{job.FilePath}\"") { UseShellExecute = true });
                return;
            }
            OpenPath(DownloadPaths.DownloadFolder);
        }
        catch { }
    }

    private void DownloadsListView_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DownloadsListView.SelectedItem is ListViewItem item && item.Tag is string id)
        {
            _selectedJobId = id;
            RefreshDownloadDetail();
        }
    }

    /// <summary>Panel detail (ala MacDownloadsView): info + aksi job yang dipilih, atau empty state.</summary>
    private void RefreshDownloadDetail()
    {
        DownloadDetail.Children.Clear();
        var job = _selectedJobId == null ? null : _downloads.Jobs.FirstOrDefault(j => j.Id == _selectedJobId);
        if (job == null)
        {
            DownloadDetail.Children.Add(new TextBlock
            {
                Text = "Pilih download", FontSize = 16, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 4),
            });
            DownloadDetail.Children.Add(new TextBlock
            {
                Text = "Pilih salah satu unduhan di daftar untuk melihat detailnya.",
                Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap,
            });
            return;
        }
        DownloadDetail.Children.Add(new TextBlock { Text = job.Title, FontSize = 16, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
        DownloadDetail.Children.Add(new TextBlock { Text = JobHost(job) + " • " + (job.Size > 0 ? DownloadEngine.FormatBytes(job.Size) : "Ukuran tidak diketahui"), Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        DownloadDetail.Children.Add(new TextBlock { Text = job.Url, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        DownloadDetail.Children.Add(new TextBlock { Text = $"Status: {StatusLabel(job.Status)} • {job.Progress:P0} • Diterima {DownloadEngine.FormatBytes(job.Received)}" + (job.SpeedBps > 0 ? $" • {DownloadEngine.FormatBytes(job.SpeedBps)}/s" : ""), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap });
        if (job.Error != null)
            DownloadDetail.Children.Add(new TextBlock { Text = "Gagal: " + job.Error, Foreground = System.Windows.Media.Brushes.Red, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        if (job.FilePath != null)
            DownloadDetail.Children.Add(new TextBlock { Text = job.FilePath, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        // v0.6.0: kategori + checksum yang diharapkan.
        DownloadDetail.Children.Add(new TextBlock { Text = "Kategori: " + DownloadCategoryHelper.Label(job.Category), Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 4, 0, 0) });
        if (!string.IsNullOrWhiteSpace(job.ExpectedChecksum))
            DownloadDetail.Children.Add(new TextBlock { Text = $"Checksum {job.ChecksumAlgorithm}: {job.ExpectedChecksum}", Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        DownloadDetail.Children.Add(new ProgressBar { Minimum = 0, Maximum = 1, Value = job.Progress, Height = 8, Margin = new Thickness(0, 8, 0, 8) });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        if (job.Status == DownloadStatus.Downloading)
            buttons.Children.Add(MakeJobButton("Jeda", () => _downloads.Pause(job)));
        if (job.Status != DownloadStatus.Downloading && job.Status != DownloadStatus.Completed)
            buttons.Children.Add(MakeJobButton("Mulai / Lanjutkan", () => _downloads.Resume(job)));
        if (job.Status == DownloadStatus.Failed)
            buttons.Children.Add(MakeJobButton("Coba lagi", () => _downloads.Resume(job)));
        if (job.FilePath != null && File.Exists(job.FilePath))
        {
            var path = job.FilePath;
            buttons.Children.Add(MakeJobButton("Buka file", () => OpenPath(path)));
            buttons.Children.Add(MakeJobButton("Tampilkan di folder", () => ShowInFolder(job)));
            if (job.Status == DownloadStatus.Completed && ArchiveExtractor.IsArchive(path))
                buttons.Children.Add(MakeJobButton("Ekstrak di sini", () => ExtractArchive(job)));
        }
        if (buttons.Children.Count > 0) DownloadDetail.Children.Add(buttons);
        var delBtn = MakeJobButton("Hapus", () => _downloads.Cancel(job));
        delBtn.Margin = new Thickness(0, 8, 0, 0);
        DownloadDetail.Children.Add(delBtn);
    }

    private static Button MakeJobButton(string label, Action onClick)
    {
        var b = new Button { Content = label, Margin = new Thickness(0, 4, 8, 0), Padding = new Thickness(8, 2, 8, 2) };
        b.Click += (_, _) => onClick();
        return b;
    }

    private void ClearCompleted_Click(object sender, RoutedEventArgs e) => _downloads.ClearCompleted();

    /// <summary>Tempel Link (slice 3): resolve di thread pool → kandidat di panel Unduh.</summary>
    private async void ResolveLink_Click(object sender, RoutedEventArgs e)
    {
        var raw = LinkInput.Text.Trim();
        if (raw.Length == 0)
        {
            ResolveStatus.Text = "Tempel dulu linknya.";
            return;
        }
        ResolveStatus.Text = "Mencari…";
        CandidatesList.Children.Clear();
        var settings = MdmSettings.Load();
        ResolveResult result;
        try
        {
            result = await LinkResolver.ResolveLinkAsync(raw, settings.TeraboxNdus, settings.CobaltInstance);
        }
        catch (Exception ex)
        {
            ResolveStatus.Text = "Gagal: " + ex.Message;
            RefreshDownloads();
            return;
        }
        if (result.NeedsTeraboxLogin)
        {
            ResolveStatus.Text = result.Note ?? "Terabox butuh login.";
            RefreshDownloads();
            return;
        }
        if (result.Candidates.Count == 0)
        {
            ResolveStatus.Text = result.Note ?? "Tidak ada media yang bisa diunduh dari link ini.";
            RefreshDownloads();
            return;
        }
        ResolveStatus.Text = LinkResolver.PlatformLabel(result.Platform) + " — " + result.Candidates.Count + " pilihan:";
        foreach (var c in result.Candidates)
        {
            var panel = new StackPanel { Margin = new Thickness(0, 8, 0, 8) };
            panel.Children.Add(new TextBlock
            {
                Text = c.Title, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap
            });
            panel.Children.Add(new TextBlock
            {
                Text = c.Quality + " • " + c.Ext +
                    (c.Size > 0 ? " • " + DownloadEngine.FormatBytes(c.Size) : ""),
                Foreground = System.Windows.Media.Brushes.Gray
            });
            var btn = new Button { Content = c.IsVideoOnly ? "Unduh + Gabung" : "Unduh", Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(16, 4, 16, 4) };
            btn.Click += (_, _) =>
            {
                DownloadJob job;
                if (c.IsVideoOnly && c.AudioUrl != null)
                {
                    // v0.6.0: video-only + audio digabung jadi satu MP4 (butuh ffmpeg).
                    if (!MediaMerger.IsAvailable())
                    {
                        StatusText.Text = "ffmpeg tidak ditemukan — install ffmpeg dulu untuk gabung video+audio.";
                        return;
                    }
                    var pair = _downloads.EnqueueMergePair(c.Title, c.Url, c.AudioUrl,
                        LinkResolver.PlatformLabel(result.Platform), c.Quality);
                    ApplyChecksum(pair.Video);
                    StatusText.Text = "Ditambahkan ke antrean (video+audio, digabung otomatis): " + pair.Video.Title;
                    LinkInput.Text = "";
                    ChecksumInput.Text = "";
                    CandidatesList.Children.Clear();
                    ResolveStatus.Text = "";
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
                    job = _downloads.Enqueue(c.Title, c.Url, c.Ext, c.Size, LinkResolver.PlatformLabel(result.Platform), c.Quality);
                }
                ApplyChecksum(job);
                StatusText.Text = "Ditambahkan ke antrean: " + job.Title;
                LinkInput.Text = "";
                ChecksumInput.Text = "";
                CandidatesList.Children.Clear();
                ResolveStatus.Text = "";
                RefreshDownloads();
            };
            panel.Children.Add(btn);
            CandidatesList.Children.Add(panel);
        }
        RefreshDownloads();
    }

    /// <summary>Checksum dari kolom Tempel Link (v0.6.0): algoritma ditebak dari panjang hex (32 MD5, 40 SHA-1, 64 SHA-256).</summary>
    private void ApplyChecksum(DownloadJob job)
    {
        var raw = ChecksumInput.Text.Trim().ToLowerInvariant();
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
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var settings = MdmSettings.Load();
        var win = new Window
        {
            Title = "Pengaturan",
            Width = 480,
            Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new StackPanel { Margin = new Thickness(16) }
        };
        var panel = (StackPanel)win.Content;
        panel.Children.Add(new TextBlock { Text = "Cookie ndus Terabox (login di terabox.com, salin dari DevTools → Cookies):", TextWrapping = TextWrapping.Wrap });
        var ndusBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = settings.TeraboxNdus ?? "" };
        panel.Children.Add(ndusBox);
        panel.Children.Add(new TextBlock { Text = "Instance Cobalt (untuk link sosial):" });
        var cobaltBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = settings.CobaltInstance };
        panel.Children.Add(cobaltBox);
        // v0.6.0: jadwal unduhan (port iOS scheduler window).
        panel.Children.Add(new TextBlock { Text = "Jadwal unduhan (unduhan baru hanya mulai di dalam jendela):", FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap });
        var schedCheck = new CheckBox { Content = "Aktifkan jadwal", IsChecked = settings.SchedulerEnabled, Margin = new Thickness(0, 4, 0, 4) };
        panel.Children.Add(schedCheck);
        var schedRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
        schedRow.Children.Add(new TextBlock { Text = "Mulai (HH:mm):", VerticalAlignment = VerticalAlignment.Center });
        var schedStart = new TextBox { Width = 70, Margin = new Thickness(6, 0, 12, 0), Text = settings.SchedulerStart };
        schedRow.Children.Add(schedStart);
        schedRow.Children.Add(new TextBlock { Text = "Selesai (HH:mm):", VerticalAlignment = VerticalAlignment.Center });
        var schedEnd = new TextBox { Width = 70, Margin = new Thickness(6, 0, 0, 0), Text = settings.SchedulerEnd };
        schedRow.Children.Add(schedEnd);
        panel.Children.Add(schedRow);
        // v0.6.0: file sementara (port iOS cache management).
        var tempSize = TempCleaner.TempSize(DownloadPaths.DownloadFolder);
        var tempLabel = new TextBlock { Text = $"File sementara (.part/.enc): {DownloadEngine.FormatBytes(tempSize)}", TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(tempLabel);
        var cleanBtn = new Button { Content = "Bersihkan file sementara", Margin = new Thickness(0, 4, 0, 12), Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
        cleanBtn.Click += (_, _) =>
        {
            var (count, freed) = TempCleaner.CleanOrphans(DownloadPaths.DownloadFolder, _downloads.LiveTempPaths());
            tempLabel.Text = $"File sementara (.part/.enc): {DownloadEngine.FormatBytes(TempCleaner.TempSize(DownloadPaths.DownloadFolder))}";
            StatusText.Text = count == 0 ? "Tidak ada file sementara yatim." : $"Dibersihkan {count} file ({DownloadEngine.FormatBytes(freed)}).";
        };
        panel.Children.Add(cleanBtn);
        var saveBtn = new Button { Content = "Simpan", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left };
        saveBtn.Click += (_, _) =>
        {
            settings.TeraboxNdus = string.IsNullOrWhiteSpace(ndusBox.Text) ? null : ndusBox.Text.Trim();
            settings.CobaltInstance = string.IsNullOrWhiteSpace(cobaltBox.Text) ? "api.cobalt.tools" : cobaltBox.Text.Trim();
            settings.SchedulerEnabled = schedCheck.IsChecked == true;
            if (TimeSpan.TryParse(schedStart.Text.Trim(), out var st)) settings.SchedulerStart = st.ToString(@"hh\:mm");
            if (TimeSpan.TryParse(schedEnd.Text.Trim(), out var en)) settings.SchedulerEnd = en.ToString(@"hh\:mm");
            settings.Save();
            _downloads.Scheduler = DownloadScheduler.FromSettings(settings);
            win.Close();
            StatusText.Text = "Pengaturan disimpan.";
            RefreshDownloads();
        };
        panel.Children.Add(saveBtn);
        win.ShowDialog();
    }

    // --- Tab Riwayat + File Saya ---
    private void RefreshHistory()
    {
        HistoryList.Children.Clear();
        var items = HistoryStore.Load();
        if (items.Count == 0)
        {
            HistoryList.Children.Add(new TextBlock
            {
                Text = "Belum ada riwayat unduhan.",
                Foreground = System.Windows.Media.Brushes.Gray,
            });
        }
        foreach (var item in items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock
            {
                Text = $"{item.Title} • {DownloadEngine.FormatBytes(item.Size)} • {item.Date:dd MMM yyyy HH:mm} • {item.Platform}",
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 640,
            });
            if (item.Path.Length > 0)
            {
                var path = item.Path;
                row.Children.Add(MakeJobButton("Buka", () => OpenPath(path)));
            }
            HistoryList.Children.Add(row);
        }

        RefreshMyFiles();
    }

    // --- File Saya (slice 5): manajer file folder unduhan — telusuri
    // subfolder, cari, urutkan, buka, salin path, hapus. Putar media
    // menunggu slice 4 (pemutar media ditunda); "Buka" memakai aplikasi
    // sistem untuk file media.
    private string _myFilesDir = DownloadPaths.DownloadFolder;
    private string _myFilesQuery = "";
    private int _myFilesSort; // 0 terbaru, 1 nama, 2 ukuran

    private void RefreshMyFiles()
    {
        MyFilesList.Children.Clear();
        var root = DownloadPaths.DownloadFolder;
        if (!_myFilesDir.StartsWith(root, StringComparison.OrdinalIgnoreCase)) _myFilesDir = root;
        MyFilesPath.Text = _myFilesDir == root ? "Folder unduhan" : _myFilesDir[root.Length..].TrimStart(Path.DirectorySeparatorChar).Replace(Path.DirectorySeparatorChar, '/');
        MyFilesUpBtn.IsEnabled = _myFilesDir != root;
        List<FileSystemInfo> items = new();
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
            MyFilesList.Children.Add(new TextBlock
            {
                Text = _myFilesQuery.Length > 0 ? "Tidak ada file yang cocok." : "Folder unduhan masih kosong.",
                Foreground = System.Windows.Media.Brushes.Gray,
            });
            return;
        }
        foreach (var item in items)
        {
            var isDir = item is DirectoryInfo;
            var size = item is FileInfo fi ? fi.Length : 0;
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock
            {
                Text = (isDir ? "📁 " : "📄 ") + item.Name +
                    (isDir ? " • Folder" : $" • {DownloadEngine.FormatBytes(size)} • {item.LastWriteTime:dd MMM yyyy HH:mm}"),
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 560,
            });
            if (isDir)
            {
                var dir = (DirectoryInfo)item;
                row.Children.Add(MakeJobButton("Buka", () => { _myFilesDir = dir.FullName; RefreshMyFiles(); }));
            }
            else
            {
                var path = item.FullName;
                row.Children.Add(MakeJobButton("Buka", () => OpenPath(path)));
                row.Children.Add(MakeJobButton("Salin path", () => Clipboard.SetText(path)));
            }
            var target = item;
            row.Children.Add(MakeJobButton("Hapus", () => DeleteMyFile(target)));
            MyFilesList.Children.Add(row);
        }
    }

    private void DeleteMyFile(FileSystemInfo item)
    {
        var result = MessageBox.Show("Hapus " + item.Name + "?", "Hapus file",
            MessageBoxButton.YesNo, MessageBoxImage.Warning);
        if (result != MessageBoxResult.Yes) return;
        try
        {
            if (item is DirectoryInfo d) d.Delete(recursive: true);
            else item.Delete();
        }
        catch (Exception ex)
        {
            StatusText.Text = "Gagal menghapus: " + ex.Message;
        }
        RefreshMyFiles();
    }

    private void MyFilesSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        _myFilesQuery = MyFilesSearch.Text.Trim();
        RefreshMyFiles();
    }

    private void MyFilesSort_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        _myFilesSort = MyFilesSort.SelectedIndex;
        if (MyFilesList != null) RefreshMyFiles();
    }

    private void MyFilesUp_Click(object sender, RoutedEventArgs e)
    {
        var parent = Directory.GetParent(_myFilesDir);
        if (parent == null) return;
        _myFilesDir = parent.FullName;
        RefreshMyFiles();
    }

    private void MyFilesShare_Click(object sender, RoutedEventArgs e)
    {
        var win = new FileSharingWindow();
        win.Owner = this;
        win.ShowDialog();
    }

    private void OpenDownloadFolder_Click(object sender, RoutedEventArgs e) => OpenPath(DownloadPaths.DownloadFolder);

    private void ClearHistory_Click(object sender, RoutedEventArgs e)
    {
        HistoryStore.Clear();
        RefreshHistory();
    }

    private static void OpenPath(string path)
    {
        try
        {
            Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch
        {
            // File/folder sudah dipindah atau tidak bisa dibuka — abaikan.
        }
    }

    // --- Toolbar browser: isi kata sandi + forensik (slice 5) ---
    private void Autofill_Click(object sender, RoutedEventArgs e)
    {
        var site = ActiveBridge.AutofillForCurrentHost();
        StatusText.Text = site == null
            ? "Tidak ada kata sandi tersimpan untuk situs ini."
            : "Kata sandi diisi untuk " + site + ".";
    }

    private void Forensics_Click(object sender, RoutedEventArgs e)
    {
        var url = AddressBox.Text.Trim();
        if (url.Length == 0) url = "https://www.google.com";
        var win = new ForensicsWindow(url, js => ActiveBridge.EvalAsync(js),
            async u =>
            {
                try
                {
                    var cookies = await Cef.GetGlobalCookieManager().VisitUrlCookiesAsync(u, true);
                    return cookies.Select(c => (c.Name, c.Value)).ToList();
                }
                catch
                {
                    return new List<(string, string)>();
                }
            });
        win.Owner = this;
        win.ShowDialog();
        foreach (var t in _tabs) t.Bridge.RefreshInjectionScript();
    }

    // --- Tab AI (slice 5): chat OpenAI-compatible + sesi tersimpan ---
    private AiSettings _aiSettings = new();
    private List<AiSession> _aiSessions = new();
    private AiSession? _aiCurrent;
    private AiAttachment? _aiAttachment;
    /// <summary>Teks lampiran video/ZIP (v0.6.0): transkrip video / isi teks ZIP, dikirim bersama pesan.</summary>
    private string? _aiAttachmentText;
    private bool _aiBusy;
    private readonly VoiceInput _voiceInput = new();

    private void InitAi()
    {
        _aiSettings = AiSettings.Load();
        _aiSessions = AiSessionStore.Load();
        _aiCurrent = _aiSessions.Count > 0 ? _aiSessions[0] : NewAiSession(add: true);
        AiAgentCheck.IsChecked = MdmSettings.Load().AiAgentEnabled;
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
        AiSessionBox.ItemsSource = null;
        AiSessionBox.ItemsSource = _aiSessions.Select(s => s.Title).ToList();
        AiSessionBox.SelectedIndex = _aiCurrent == null ? -1 : _aiSessions.IndexOf(_aiCurrent);
    }

    private void RenderAiMessages()
    {
        AiMessages.Children.Clear();
        var messages = _aiCurrent?.Messages ?? new List<AiMessage>();
        if (messages.Count == 0)
        {
            AiMessages.Children.Add(new TextBlock
            {
                Text = "Tanya apa saja.\nLampirkan 1 foto/file per pertanyaan.",
                Foreground = System.Windows.Media.Brushes.Gray,
                TextWrapping = TextWrapping.Wrap,
                Margin = new Thickness(0, 24, 0, 0),
                TextAlignment = TextAlignment.Center,
            });
            return;
        }
        foreach (var m in messages)
        {
            var isUser = m.Role == "user";
            var border = new Border
            {
                Background = isUser
                    ? System.Windows.Media.Brushes.LightBlue
                    : System.Windows.Media.Brushes.WhiteSmoke,
                CornerRadius = new CornerRadius(10),
                Padding = new Thickness(12),
                Margin = new Thickness(0, 0, 0, 8),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                MaxWidth = 720,
            };
            var stack = new StackPanel();
            if (m.AttachmentName != null)
            {
                stack.Children.Add(new TextBlock
                {
                    Text = "📎 " + m.AttachmentName,
                    FontStyle = FontStyles.Italic,
                    FontSize = 12,
                    Foreground = System.Windows.Media.Brushes.Gray,
                });
            }
            stack.Children.Add(new TextBlock { Text = m.Content, TextWrapping = TextWrapping.Wrap });
            if (!isUser)
            {
                // v0.6.0: jawaban AI dirender sebagai Markdown.
                stack.Children.Clear();
                if (m.AttachmentName != null)
                {
                    stack.Children.Add(new TextBlock
                    {
                        Text = "📎 " + m.AttachmentName,
                        FontStyle = FontStyles.Italic,
                        FontSize = 12,
                        Foreground = System.Windows.Media.Brushes.Gray,
                    });
                }
                stack.Children.Add(BuildMarkdownPanel(m.Content));
            }
            if (!isUser && (m.PromptTokens != null || m.CompletionTokens != null))
            {
                stack.Children.Add(new TextBlock
                {
                    Text = $"Token: {m.PromptTokens?.ToString() ?? "?"} in / {m.CompletionTokens?.ToString() ?? "?"} out",
                    FontSize = 11,
                    Foreground = System.Windows.Media.Brushes.Gray,
                    Margin = new Thickness(0, 6, 0, 0),
                });
            }
            border.Child = stack;
            AiMessages.Children.Add(border);
        }
        if (_aiBusy)
        {
            AiMessages.Children.Add(new TextBlock
            {
                Text = "AI sedang mengetik…",
                Foreground = System.Windows.Media.Brushes.Gray,
                Margin = new Thickness(0, 4, 0, 0),
            });
        }
    }

    /// <summary>Render subset Markdown ke WPF (v0.6.0, port iOS): judul, paragraf
    /// (tebal/miring/kode/link), blok kode, daftar, kutipan, garis.</summary>
    private static StackPanel BuildMarkdownPanel(string markdown)
    {
        var panel = new StackPanel();
        foreach (var block in MarkdownParser.Parse(markdown))
        {
            switch (block)
            {
                case MarkdownParser.HeadingBlock h:
                    var ht = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 4) };
                    AddInlines(ht, h.Inlines);
                    ht.FontWeight = FontWeights.Bold;
                    ht.FontSize = h.Level == 1 ? 18 : h.Level == 2 ? 16 : 14;
                    panel.Children.Add(ht);
                    break;
                case MarkdownParser.ParagraphBlock p:
                    var pt = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6) };
                    AddInlines(pt, p.Inlines);
                    panel.Children.Add(pt);
                    break;
                case MarkdownParser.CodeBlock c:
                    panel.Children.Add(new TextBlock
                    {
                        Text = c.Code,
                        FontFamily = new System.Windows.Media.FontFamily("Consolas"),
                        Background = System.Windows.Media.Brushes.LightGray,
                        Padding = new Thickness(8),
                        TextWrapping = TextWrapping.Wrap,
                        Margin = new Thickness(0, 0, 0, 6),
                    });
                    break;
                case MarkdownParser.ListBlock l:
                    for (var i = 0; i < l.Items.Count; i++)
                    {
                        var lt = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(16, 0, 0, 2) };
                        lt.Inlines.Add(new Run(l.Ordered ? $"{i + 1}. " : "• "));
                        AddInlines(lt, l.Items[i]);
                        panel.Children.Add(lt);
                    }
                    break;
                case MarkdownParser.QuoteBlock q:
                    var qt = new TextBlock { TextWrapping = TextWrapping.Wrap, FontStyle = FontStyles.Italic, Margin = new Thickness(12, 0, 0, 6) };
                    AddInlines(qt, q.Inlines);
                    panel.Children.Add(qt);
                    break;
                case MarkdownParser.HrBlock:
                    panel.Children.Add(new Separator { Margin = new Thickness(0, 6, 0, 6) });
                    break;
            }
        }
        return panel;
    }

    private static void AddInlines(TextBlock tb, List<MarkdownParser.Inline> inlines)
    {
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case MarkdownParser.TextRun t:
                    tb.Inlines.Add(new Run(t.Text));
                    break;
                case MarkdownParser.BoldRun b:
                    var br = new Run(MarkdownParser.InlineText(b.Children)) { FontWeight = FontWeights.Bold };
                    tb.Inlines.Add(br);
                    break;
                case MarkdownParser.ItalicRun i:
                    var ir = new Run(MarkdownParser.InlineText(i.Children)) { FontStyle = FontStyles.Italic };
                    tb.Inlines.Add(ir);
                    break;
                case MarkdownParser.CodeRun c:
                    var cr = new Run(c.Code) { FontFamily = new System.Windows.Media.FontFamily("Consolas"), Background = System.Windows.Media.Brushes.LightGray };
                    tb.Inlines.Add(cr);
                    break;
                case MarkdownParser.LinkRun link:
                    var hl = new Hyperlink(new Run(link.Text)) { NavigateUri = new Uri(link.Url) };
                    hl.RequestNavigate += (_, e) =>
                    {
                        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); } catch { }
                    };
                    tb.Inlines.Add(hl);
                    break;
            }
        }
    }

    private async void AiSend_Click(object sender, RoutedEventArgs e) => await SendAiAsync();

    private async void AiInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SendAiAsync();
    }

    private async Task SendAiAsync()
    {
        var text = AiInput.Text.Trim();
        if ((text.Length == 0 && _aiAttachment == null && _aiAttachmentText == null) || _aiBusy) return;
        if (!new AiClient(_aiSettings).Configured)
        {
            ShowAiSettings();
            StatusText.Text = "Isi base URL + kunci API dulu (tab AI → Pengaturan).";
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
        AiInput.Text = "";
        _aiAttachment = null;
        _aiAttachmentText = null;
        AiAttachmentRow.Visibility = Visibility.Collapsed;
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
                reply = await agent.RunAsync(fullText.Length > 0 ? fullText : "Lampiran: " + (attachment?.Name ?? ""), session.Messages.Take(session.Messages.Count - 1).ToList());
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
        RenderAiMessages();
    }

    /// <summary>Alat mode agen (v0.6.0): hanya baca + antre/jeda/lanjut unduhan.</summary>
    /// <summary>Alat mode agen (v0.7.0 Batch B): 26 alat, port iOS AgentTool.all.</summary>
    private List<AiTool> BuildAiTools() => AiToolsFactory.Build(new WindowsAiToolContext(this)).ToList();

    /// <summary>Konfirmasi per panggilan alat (v0.6.0): MessageBox Ya/Tidak di UI thread.</summary>
    private Task<bool> ConfirmAiToolCallAsync(AiToolCall call)
    {
        var args = string.Join(", ", call.Args.Select(kv => $"{kv.Key}={kv.Value}"));
        var result = MessageBox.Show(
            $"Alat: {call.Name}\nArgumen: {args}\n\nIzinkan AI memakai alat ini?",
            "AI meminta izin memakai alat",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        return Task.FromResult(result == MessageBoxResult.Yes);
    }

    private void AiAgentCheck_Changed(object sender, RoutedEventArgs e)
    {
        var settings = MdmSettings.Load();
        settings.AiAgentEnabled = AiAgentCheck.IsChecked == true;
        settings.Save();
        StatusText.Text = settings.AiAgentEnabled
            ? "Mode agen aktif — tiap alat AI minta izin dulu."
            : "Mode agen mati.";
    }

    // --- Input suara (v0.6.0): rekam mic lewat ffmpeg, transkrip via Whisper ---

    private async void AiMic_Click(object sender, RoutedEventArgs e)
    {
        if (_voiceInput.IsRecording)
        {
            AiMicButton.Content = "🎙";
            StatusText.Text = "Mentranskrip rekaman…";
            var whisper = new WhisperClient(_aiSettings);
            var (text, error) = await _voiceInput.StopAndTranscribeAsync(whisper);
            if (error != null)
            {
                StatusText.Text = "Input suara gagal: " + error;
                return;
            }
            if (!string.IsNullOrWhiteSpace(text))
            {
                AiInput.Text = AiInput.Text.Length == 0 ? text : AiInput.Text + " " + text;
                AiInput.CaretIndex = AiInput.Text.Length;
            }
            StatusText.Text = "Transkrip selesai.";
            return;
        }
        if (!new AiClient(_aiSettings).Configured)
        {
            ShowAiSettings();
            StatusText.Text = "Isi base URL + kunci API dulu (tab AI → Pengaturan) — transkrip memakai provider yang sama.";
            return;
        }
        var (ok, startError) = await _voiceInput.StartRecordingAsync();
        if (!ok)
        {
            StatusText.Text = "Input suara gagal: " + startError;
            return;
        }
        AiMicButton.Content = "⏹";
        StatusText.Text = "Merekam… ketuk ⏹ untuk berhenti dan transkrip.";
    }

    private async Task PersistAiAsync()
    {
        if (_aiCurrent == null) return;
        _aiCurrent.UpdatedAt = DateTime.Now;
        if (!_aiSessions.Any(s => s.Id == _aiCurrent.Id)) _aiSessions.Insert(0, _aiCurrent);
        _aiSessions.Sort((a, b) => b.UpdatedAt.CompareTo(a.UpdatedAt));
        await Task.Run(() => AiSessionStore.Save(_aiSessions));
    }

    private async void AiAttach_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Lampirkan foto/file",
            Filter = "Semua file|*.*|Gambar|*.jpg;*.jpeg;*.png;*.webp;*.heic|Video|*.mp4;*.mov;*.webm;*.mkv;*.m4v|ZIP|*.zip|Teks|*.txt;*.md;*.json;*.csv;*.log;*.dart;*.swift;*.py;*.js",
        };
        if (dlg.ShowDialog() != true) return;
        var ext = Path.GetExtension(dlg.FileName).ToLowerInvariant();
        try
        {
            // v0.6.0: lampiran video (frame kunci + transkrip) / ZIP (teks dari entri).
            if (ext is ".mp4" or ".mov" or ".webm" or ".mkv" or ".m4v")
            {
                AiAttachmentName.Text = "📎 " + Path.GetFileName(dlg.FileName) + " — memproses video…";
                AiAttachmentRow.Visibility = Visibility.Visible;
                var whisper = new WhisperClient(_aiSettings);
                var prepared = await AttachmentProcessor.PrepareVideoAsync(dlg.FileName, whisper);
                _aiAttachment = prepared.Images.FirstOrDefault();
                _aiAttachmentText = prepared.TextContent;
                AiAttachmentName.Text = "📎 " + Path.GetFileName(dlg.FileName) + $" ({prepared.Images.Count} frame" +
                    (prepared.TextContent != null ? " + transkrip)" : ")");
                if (_aiAttachment == null && _aiAttachmentText == null)
                    StatusText.Text = "Video tidak bisa diproses (butuh ffmpeg + Whisper).";
            }
            else if (ext == ".zip")
            {
                AiAttachmentName.Text = "📎 " + Path.GetFileName(dlg.FileName) + " — mengekstrak ZIP…";
                AiAttachmentRow.Visibility = Visibility.Visible;
                var prepared = await AttachmentProcessor.PrepareZipAsync(dlg.FileName);
                _aiAttachment = null;
                _aiAttachmentText = prepared.TextContent;
                AiAttachmentName.Text = "📎 " + Path.GetFileName(dlg.FileName) + " (teks ZIP)";
            }
            else
            {
                _aiAttachment = AiAttachment.Prepare(dlg.FileName);
                _aiAttachmentText = null;
                AiAttachmentName.Text = "📎 " + _aiAttachment.Name;
                AiAttachmentRow.Visibility = Visibility.Visible;
            }
        }
        catch (Exception ex)
        {
            StatusText.Text = "Gagal membaca lampiran: " + ex.Message;
        }
    }

    private void AiClearAttachment_Click(object sender, RoutedEventArgs e)
    {
        _aiAttachment = null;
        _aiAttachmentText = null;
        AiAttachmentRow.Visibility = Visibility.Collapsed;
    }

    private void AiSessionBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (AiSessionBox.SelectedIndex < 0 || AiSessionBox.SelectedIndex >= _aiSessions.Count) return;
        _aiCurrent = _aiSessions[AiSessionBox.SelectedIndex];
        RenderAiMessages();
    }

    private async void AiNewSession_Click(object sender, RoutedEventArgs e)
    {
        _aiCurrent = NewAiSession(add: true);
        RefreshAiSessionBox();
        RenderAiMessages();
        await PersistAiAsync();
    }

    private async void AiDeleteSession_Click(object sender, RoutedEventArgs e)
    {
        if (_aiCurrent == null) return;
        _aiSessions.RemoveAll(s => s.Id == _aiCurrent.Id);
        _aiCurrent = _aiSessions.Count > 0 ? _aiSessions[0] : null;
        RefreshAiSessionBox();
        RenderAiMessages();
        await Task.Run(() => AiSessionStore.Save(_aiSessions));
    }

    private void AiSettings_Click(object sender, RoutedEventArgs e) => ShowAiSettings();

    private void ShowAiSettings()
    {
        var win = new Window
        {
            Title = "Pengaturan AI",
            Width = 520,
            Height = 340,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new StackPanel { Margin = new Thickness(16) },
        };
        var panel = (StackPanel)win.Content;
        panel.Children.Add(new TextBlock { Text = "Base URL (OpenAI-compatible):" });
        var baseBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = _aiSettings.BaseUrl };
        panel.Children.Add(baseBox);
        panel.Children.Add(new TextBlock { Text = "Kunci API:" });
        var keyBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = _aiSettings.ApiKey };
        panel.Children.Add(keyBox);
        panel.Children.Add(new TextBlock { Text = "Model (mis. gpt-4o-mini):" });
        var modelBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = _aiSettings.Model };
        panel.Children.Add(modelBox);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var loadBtn = new Button { Content = "Muat daftar model", Padding = new Thickness(12, 4, 12, 4) };
        var saveBtn = new Button { Content = "Simpan", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        row.Children.Add(loadBtn);
        row.Children.Add(saveBtn);
        panel.Children.Add(row);
        var msg = new TextBlock { Margin = new Thickness(0, 12, 0, 0), Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap };
        panel.Children.Add(msg);
        loadBtn.Click += async (_, _) =>
        {
            var tmp = new AiSettings { BaseUrl = baseBox.Text.Trim(), ApiKey = keyBox.Text.Trim(), Model = modelBox.Text.Trim() };
            using var client = new AiClient(tmp);
            var models = await client.ListModelsAsync();
            if (models.Count == 0)
            {
                msg.Text = "Tidak bisa memuat daftar model — isi model manual.";
                return;
            }
            var pick = new Window
            {
                Title = "Pilih model",
                Width = 420,
                Height = 400,
                WindowStartupLocation = WindowStartupLocation.CenterOwner,
                Owner = win,
            };
            var list = new ListBox { Margin = new Thickness(8) };
            foreach (var m in models) list.Items.Add(m);
            list.MouseDoubleClick += (_, _) =>
            {
                if (list.SelectedItem is string s) modelBox.Text = s;
                pick.Close();
            };
            pick.Content = list;
            pick.ShowDialog();
        };
        saveBtn.Click += (_, _) =>
        {
            _aiSettings = new AiSettings
            {
                BaseUrl = baseBox.Text.Trim(),
                ApiKey = keyBox.Text.Trim(),
                Model = modelBox.Text.Trim(),
            };
            _aiSettings.Save();
            win.Close();
            StatusText.Text = "Pengaturan AI disimpan.";
        };
        panel.Children.Add(new TextBlock
        {
            Text = "Kunci disimpan aman di perangkat. Provider tidak dibundel — pakai kunci API sendiri.",
            FontSize = 12,
            Foreground = System.Windows.Media.Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
        });
        win.ShowDialog();
    }

    // --- Tab Tools: workspace kategori + kartu (paritas v1.1.20 MacToolsView) ---
    private static readonly (string Name, string Note)[] PlatformNotesData =
    {
        ("Terabox", "Daftar file butuh login. Isi cookie ndus sekali di bawah ini; tanpa login, unduhan video masih bisa lewat segmen HLS."),
        ("MEGA", "Link publik saja (tanpa akun). File dan folder di-resolve lalu diunduh dengan dekripsi AES-128-CTR; kuota gratis 509 menghentikan unduhan dengan pesan jelas."),
        ("YouTube", "Video + audio diunduh lalu digabung jadi satu .mp4 (H.264). Baris made-for-kids tidak bisa diambil tanpa login."),
        ("Facebook / Instagram / Threads / X / TikTok", "Diambil lewat server Cobalt. Kalau server bawaan mati, ganti instansinya di bawah ini."),
        ("Dropbox / Google Drive / MediaFire / PixelDrain / GoFile", "Link file langsung di-resolve ke URL unduhan final, termasuk token konfirmasi Google Drive."),
        ("Short link", "bit.ly, ouo.io, linkvertise, dan pemendek lain di-follow sampai ke link final sebelum diunduh."),
    };

    /// <summary>Satu kartu workspace. Hanya tujuan yang BENAR-BENAR ada yang ditampilkan (aturan iOS: tanpa placeholder) — Musik (slice 4 parkir) dan Tambah Torrent (tidak ada UI tambah torrent) tidak ada di sini.</summary>
    private sealed record ToolCard(string Icon, string Title, string Subtitle, string Category, string? Pill, Action OnClick);

    private readonly Dictionary<DebridService, TextBox> _debridKeyBoxes = new();

    private List<ToolCard> BuildToolCards()
    {
        var s = MdmSettings.Load();
        var debridCount = Enum.GetValues<DebridService>().Count(svc => s.GetDebridKey(svc) != null);
        return new()
        {
            new("🎬", "Video Grabber", "Deteksi media di halaman → unduh.", "Unduhan", null, () => ShowPage("Browser")),
            new("☁️", "Terabox", "Tempel link → resolve → unduh.", "Unduhan", null, ShowDownloadsWithLinkFocus),
            new("▶️", "YouTube", "Tempel link video → unduh .mp4.", "Unduhan", null, ShowDownloadsWithLinkFocus),
            new("🔶", "MEGA", "Tempel link publik → dekripsi + unduh.", "Unduhan", null, ShowDownloadsWithLinkFocus),
            new("🔗", "Debrid", "Kunci API layanan debrid.", "Unduhan", $"{debridCount}/5 Key", () => _debridKeyBoxes[DebridService.RealDebrid].Focus()),
            new("📋", "Log Diagnostik", "Rekaman jaringan + ekspor HAR / JSON / HTML.", "Developer", null, () => Forensics_Click(this, new RoutedEventArgs())),
            new("🔲", "Pindai QR", "Ketik teks jadi QR, atau pindai dari gambar PNG.", "Developer", null, () =>
            {
                var win = new QrWindow(url => ActiveBrowser.Load(url));
                win.Owner = this;
                win.ShowDialog();
            }),
            new("🧪", "API Tester", "Kirim request HTTP, simpan + lihat respons.", "Developer", null, () =>
            {
                var win = new ApiTesterWindow();
                win.Owner = this;
                win.ShowDialog();
            }),
            new("🛠️", "DevTools", "Console + REPL, inspect elemen, network, storage.", "Developer", null, () =>
            {
                var win = new DevToolsWindow(() => _activeTab);
                win.Owner = this;
                win.Show();
            }),
            new("💾", "Backup & Restore", "Satu file .tgz terenkripsi passphrase berisi semua data app.", "Data", null, () =>
            {
                var tabs = _tabs
                    .Where(t => !t.IsStartPage && !t.IsIncognito && !string.IsNullOrEmpty(t.Browser.Address) && t.Browser.Address != "about:blank")
                    .Select(t => new BackupTab(t.Id.ToString(), t.Title, t.Browser.Address, t.GroupId))
                    .ToList();
                var win = new BackupRestoreWindow(tabs, restoredTabs =>
                {
                    foreach (var t in restoredTabs) NewTab(t.Url, groupId: t.GroupId);
                });
                win.Owner = this;
                win.ShowDialog();
            }),
            new("🚧", "Intercept", "Aturan intercept + breakpoint request fetch/XHR.", "Developer", null, () =>
            {
                var win = new InterceptRulesWindow(_interceptRules, () =>
                {
                    var tab = _activeTab;
                    if (tab != null) tab.Browser.GetMainFrame()?.ExecuteJavaScriptAsync(_interceptRules.BuildPushScript());
                });
                win.Owner = this;
                win.ShowDialog();
            }),
            new("🛡️", "AdBlock & Ekstensi", "Saklar script + impor .js.", "Privasi", null, () =>
            {
                var win = new UserscriptsWindow();
                win.Owner = this;
                win.ShowDialog();
                foreach (var t in _tabs) t.Bridge.RefreshInjectionScript();
            }),
            new("🔑", "Kata Sandi", "Simpan + isi otomatis di browser.", "Privasi", null, () =>
            {
                var win = new PasswordsWindow();
                win.Owner = this;
                win.ShowDialog();
            }),
            new("📶", "Berbagi Berkas", "Server file LAN + kode QR untuk perangkat lain.", "Jaringan", null, () =>
            {
                var win = new FileSharingWindow(new DownloadManagerRemoteControl(_downloads));
                win.Owner = this;
                win.ShowDialog();
            }),
            new("🎛️", "Remote Control", "Tambah / jeda / lanjut unduhan dari perangkat lain di WiFi yang sama.", "Jaringan", null, () =>
            {
                var win = new FileSharingWindow(new DownloadManagerRemoteControl(_downloads));
                win.Owner = this;
                win.ShowDialog();
            }),
            new("🧩", "Ekstensi Chrome", "Pasang ekstensi dari Chrome Web Store + Load Unpacked.", "Browser", null, () =>
            {
                var win = new ExtensionsWindow(CefProfileDir, () =>
                    _activeTab?.Browser.GetBrowser().GetHost().RequestContext);
                win.Owner = this;
                win.ShowDialog();
            }),
            new("🎬", "Widevine (DRM)", "Status CDM + pasang untuk video ber-DRM (Spotify, dll.).", "Browser", null, () =>
            {
                var win = new WidevineWindow(CefProfileDir, url => NewTab(url));
                win.Owner = this;
                win.ShowDialog();
            }),
            new("🌐", "Proxy & DNS", "Proxy HTTP/SOCKS5 + DNS kustom (tersimpan).", "Jaringan", null, () =>
            {
                var win = new ProxyWindow();
                win.Owner = this;
                win.ShowDialog();
            }),
        };
    }

    private void BuildToolsPage()
    {
        foreach (var n in new[] { 8, 16, 32, 48, 60 })
        {
            var b = new Button
            {
                Content = n.ToString(),
                Padding = new Thickness(16, 4, 16, 4),
                Margin = new Thickness(0, 0, 8, 0),
            };
            var value = n;
            b.Click += (_, _) =>
            {
                var s = MdmSettings.Load();
                s.Connections = value;
                s.Save();
                _downloads.Connections = value;
                RefreshToolsPage();
                StatusText.Text = "Koneksi paralel: " + value;
            };
            ConnectionsRow.Children.Add(b);
        }
        foreach (var (name, note) in PlatformNotesData)
        {
            PlatformNotes.Children.Add(new TextBlock
            {
                Text = name,
                FontWeight = FontWeights.Bold,
                Margin = new Thickness(0, 8, 0, 0),
            });
            PlatformNotes.Children.Add(new TextBlock
            {
                Text = note,
                TextWrapping = TextWrapping.Wrap,
                Foreground = System.Windows.Media.Brushes.Gray,
            });
        }
        foreach (var svc in Enum.GetValues<DebridService>())
        {
            DebridKeysBox.Children.Add(new TextBlock { Text = svc.Label(), Margin = new Thickness(0, 8, 0, 0) });
            var box = new TextBox { Margin = new Thickness(0, 4, 0, 0) };
            _debridKeyBoxes[svc] = box;
            DebridKeysBox.Children.Add(box);
        }
        ToolsAbout.Text = "Mister Download Manager v0.7.0 — port native (Windows WPF, Linux GTK, Android Kotlin) dari MDM iOS (Swift/SwiftUI).\n\nYang sudah ada: browser + downloader (YouTube, MEGA, Terabox, sosial via Cobalt, cloud, short-link resolver) + riwayat unduhan + AI + kata sandi + QR + forensik + berbagi file WiFi.\n\nYang belum di-port: pemutar media / musik (slice 4, ditunda atas arahan Ruslim).";
        RefreshToolsCards();
        RefreshToolsPage();
    }

    private void ToolsCategory_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshToolsCards();
    }

    private void ToolsSearch_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (!IsLoaded) return;
        RefreshToolsCards();
    }

    private void RefreshToolsCards()
    {
        var category = ToolsCategoryList.SelectedIndex switch
        {
            1 => "Unduhan",
            2 => "Developer",
            3 => "Privasi",
            4 => "Jaringan",
            _ => null,
        };
        var q = ToolsSearchBox.Text.Trim();
        ToolsCardGrid.Children.Clear();
        foreach (var card in BuildToolCards())
        {
            if (category != null && card.Category != category) continue;
            if (q.Length > 0
                && !card.Title.Contains(q, StringComparison.OrdinalIgnoreCase)
                && !card.Subtitle.Contains(q, StringComparison.OrdinalIgnoreCase)) continue;
            var b = new Button
            {
                Width = 220,
                Margin = new Thickness(0, 0, 12, 12),
                Padding = new Thickness(12, 10, 12, 10),
                HorizontalContentAlignment = HorizontalAlignment.Left,
            };
            var stack = new StackPanel();
            var head = new StackPanel { Orientation = Orientation.Horizontal };
            head.Children.Add(new TextBlock { Text = card.Icon, FontSize = 18, Margin = new Thickness(0, 0, 8, 0) });
            head.Children.Add(new TextBlock { Text = card.Title, FontWeight = FontWeights.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
            stack.Children.Add(head);
            stack.Children.Add(new TextBlock { Text = card.Subtitle, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
            if (card.Pill != null)
                stack.Children.Add(new TextBlock { Text = card.Pill, Foreground = System.Windows.Media.Brushes.DodgerBlue, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
            b.Content = stack;
            b.Click += (_, _) => card.OnClick();
            ToolsCardGrid.Children.Add(b);
        }
    }

    private void ShowPage(string tag)
    {
        foreach (var item in NavList.Items)
        {
            if (item is ListBoxItem lbi && lbi.Tag?.ToString() == tag)
            {
                NavList.SelectedItem = lbi;
                break;
            }
        }
    }

    private void ShowDownloadsWithLinkFocus()
    {
        ShowPage("Downloads");
        LinkInput.Focus();
    }

    private void RefreshToolsPage()
    {
        var s = MdmSettings.Load();
        ToolsNdusBox.Text = s.TeraboxNdus ?? "";
        ToolsCobaltBox.Text = s.CobaltInstance;
        foreach (var (svc, box) in _debridKeyBoxes) box.Text = s.GetDebridKey(svc) ?? "";
        var count = HistoryStore.Load().Count;
        ToolsClearHistoryBtn.Content = "Hapus semua riwayat (" + count + ")";
        ToolsClearHistoryBtn.IsEnabled = count > 0;
        // v0.7.0: mesin pencari + seksi halaman awal.
        ToolsSearchEngineBox.SelectedIndex = Math.Max(0, Array.IndexOf(SearchEngine.All, s.SearchEngine));
        StartPageSectionsBox.Children.Clear();
        foreach (var section in s.StartPageSections)
        {
            var title = StartPageSections.Titles.TryGetValue(section.Id, out var t) ? t : section.Id;
            var check = new CheckBox { Content = title, IsChecked = section.Visible, Margin = new Thickness(0, 0, 0, 4) };
            var id = section.Id;
            check.Checked += (_, _) => SetStartPageSectionVisible(id, true);
            check.Unchecked += (_, _) => SetStartPageSectionVisible(id, false);
            StartPageSectionsBox.Children.Add(check);
        }
        var bhCount = BrowserHistoryStore.Load().Count;
        ToolsClearBrowserHistoryBtn.Content = "Hapus riwayat browser (" + bhCount + ")";
        ToolsClearBrowserHistoryBtn.IsEnabled = bhCount > 0;
        foreach (var child in ConnectionsRow.Children)
        {
            if (child is Button b && int.TryParse(b.Content.ToString(), out var n))
            {
                b.FontWeight = n == s.Connections ? FontWeights.Bold : FontWeights.Normal;
            }
        }
    }

    private void SetStartPageSectionVisible(string id, bool visible)
    {
        var s = MdmSettings.Load();
        var idx = s.StartPageSections.FindIndex(x => x.Id == id);
        if (idx < 0) return;
        s.StartPageSections[idx] = s.StartPageSections[idx] with { Visible = visible };
        s.Save();
        if (_activeTab?.IsStartPage == true) BuildStartPage();
    }

    private void ToolsSave_Click(object sender, RoutedEventArgs e)
    {
        var s = MdmSettings.Load();
        s.TeraboxNdus = string.IsNullOrWhiteSpace(ToolsNdusBox.Text) ? null : ToolsNdusBox.Text.Trim();
        s.CobaltInstance = string.IsNullOrWhiteSpace(ToolsCobaltBox.Text) ? "api.cobalt.tools" : ToolsCobaltBox.Text.Trim();
        foreach (var (svc, box) in _debridKeyBoxes) s.SetDebridKey(svc, box.Text);
        if (ToolsSearchEngineBox.SelectedItem is ComboBoxItem engineItem)
            s.SearchEngine = engineItem.Content?.ToString() ?? "Google";
        s.Save();
        RefreshToolsCards();
        StatusText.Text = "Pengaturan disimpan.";
    }

    private void ToolsClearBrowserHistory_Click(object sender, RoutedEventArgs e)
    {
        BrowserHistoryStore.Clear();
        RefreshToolsPage();
        if (_activeTab?.IsStartPage == true) BuildStartPage();
        StatusText.Text = "Riwayat browser dihapus.";
    }

    private void ToolsClearHistory_Click(object sender, RoutedEventArgs e)
    {
        HistoryStore.Clear();
        RefreshHistory();
        RefreshToolsPage();
    }

    protected override void OnClosed(EventArgs e)
    {
        Cef.Shutdown();
        base.OnClosed(e);
    }
}
