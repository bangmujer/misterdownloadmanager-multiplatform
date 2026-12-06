using System.Diagnostics;
using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CefSharp;
using CefSharp.Wpf;
using Mdm.Core;

namespace Mdm.Windows;

public partial class MainWindow : Window
{
    private readonly BrowserBridge _bridge;
    private readonly DownloadManager _downloads = new();
    private string _lastMediaJson = string.Empty;

    public MainWindow()
    {
        InitializeComponent();
        // CefSharp butuh Cef.Initialize sekali sebelum browser dipakai.
        // Dipanggil di sini karena XAML membuat ChromiumWebBrowser saat load.
        var settings = new CefSettings
        {
            // Cache + cookies persisten di %LocalAppData%\MisterDownloadManager
            CachePath = System.IO.Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "MisterDownloadManager", "cef-cache"),
            PersistSessionCookies = true,
        };
        if (Cef.IsInitialized != true)
        {
            Cef.Initialize(settings);
        }
        // Antrean unduhan (Mdm.Core): pulihkan antrean yang belum selesai.
        var mdmSettings = MdmSettings.Load();
        _downloads.Connections = mdmSettings.Connections;
        _downloads.Load();
        _downloads.JobsChanged += () =>
            Dispatcher.Invoke(() => { RefreshDownloads(); RefreshHistory(); });
        // Bridge JS → C# (MdmLog/MdmMedia/MdmShare) didaftarkan SEBELUM
        // navigasi pertama; URL awal dimuat dari kode, bukan Address XAML.
        _bridge = new BrowserBridge(Browser);
        _bridge.MediaFound += json =>
            Dispatcher.Invoke(() =>
            {
                _lastMediaJson = json;
                StatusText.Text = "Media ditemukan: " + json;
            });
        _bridge.ShareRequested += json =>
            Dispatcher.Invoke(() => StatusText.Text = "Share Terabox: " + json);
        _bridge.LogMessage += msg =>
            Dispatcher.Invoke(() => StatusText.Text = msg);
        Browser.AddressChanged += (_, e) =>
            Dispatcher.Invoke(() => AddressBox.Text = e.NewValue as string ?? string.Empty);
        Browser.StatusMessage += (_, e) =>
            Dispatcher.Invoke(() => StatusText.Text = e.Value ?? string.Empty);
        Browser.LoadingStateChanged += (_, e) =>
            Dispatcher.Invoke(() => StatusText.Text = e.IsLoading ? "Memuat…" : "Selesai");
        Browser.Load("https://www.google.com");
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
    private void Back_Click(object sender, RoutedEventArgs e) { if (Browser.CanGoBack) Browser.Back(); }
    private void Forward_Click(object sender, RoutedEventArgs e) { if (Browser.CanGoForward) Browser.Forward(); }
    private void Reload_Click(object sender, RoutedEventArgs e) => Browser.Reload();

    private void AddressBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) Navigate();
    }

    private void Navigate()
    {
        var url = AddressBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(url)) return;
        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            url = "https://" + url;
        }
        Browser.Load(url);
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
            foreach (var listItem in NavList.Items)
            {
                if (listItem is ListBoxItem lbi && lbi.Tag?.ToString() == "Downloads")
                {
                    NavList.SelectedItem = lbi;
                    break;
                }
            }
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

    // --- Tab Unduh: daftar pekerjaan dibangun ulang tiap JobsChanged. ---
    // Pekerjaan sedikit (antrean maks puluhan), rebuild penuh tiap 250 ms
    // lebih sederhana dan aman daripada binding INotifyPropertyChanged.
    private void RefreshDownloads()
    {
        DownloadsList.Children.Clear();
        var jobs = _downloads.Jobs.ToList();
        var running = jobs.Count(j => j.Status == DownloadStatus.Downloading);
        var queued = jobs.Count(j => j.Status == DownloadStatus.Queued);
        DownloadsSummary.Text = jobs.Count == 0
            ? "Belum ada unduhan. Buka halaman video, lalu tekan “Unduh video”."
            : $"{running} berjalan, {queued} antre, {jobs.Count} total";
        foreach (var job in jobs)
        {
            var border = new Border
            {
                BorderBrush = System.Windows.Media.Brushes.LightGray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 8),
            };
            var stack = new StackPanel();
            stack.Children.Add(new TextBlock
            {
                Text = job.Title,
                FontWeight = FontWeights.Bold,
                TextTrimming = TextTrimming.CharacterEllipsis,
            });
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
            stack.Children.Add(new TextBlock { Text = status, Foreground = System.Windows.Media.Brushes.Gray });
            if (job.Status is DownloadStatus.Downloading or DownloadStatus.Paused or DownloadStatus.Queued)
            {
                stack.Children.Add(new ProgressBar
                {
                    Minimum = 0,
                    Maximum = 1,
                    Value = job.Progress,
                    Height = 8,
                    Margin = new Thickness(0, 4, 0, 4),
                });
            }
            var buttons = new StackPanel { Orientation = Orientation.Horizontal };
            if (job.Status == DownloadStatus.Downloading)
            {
                buttons.Children.Add(MakeJobButton("Jeda", () => _downloads.Pause(job)));
            }
            if (job.Status is DownloadStatus.Paused or DownloadStatus.Failed)
            {
                buttons.Children.Add(MakeJobButton("Lanjut", () => _downloads.Resume(job)));
            }
            if (job.Status != DownloadStatus.Completed)
            {
                buttons.Children.Add(MakeJobButton("Batal", () => _downloads.Cancel(job)));
            }
            if (job.Status == DownloadStatus.Completed && job.FilePath != null)
            {
                var path = job.FilePath;
                buttons.Children.Add(MakeJobButton("Buka file", () => OpenPath(path)));
            }
            if (buttons.Children.Count > 0) stack.Children.Add(buttons);
            border.Child = stack;
            DownloadsList.Children.Add(border);
        }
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
        DownloadsList.Children.Clear();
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
            var btn = new Button { Content = "Unduh", Margin = new Thickness(0, 4, 0, 0), Padding = new Thickness(16, 4, 16, 4) };
            btn.Click += (_, _) =>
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
                    job = _downloads.Enqueue(c.Title, c.Url, c.Ext, c.Size, LinkResolver.PlatformLabel(result.Platform), c.Quality);
                }
                StatusText.Text = "Ditambahkan ke antrean: " + job.Title;
                LinkInput.Text = "";
                ResolveStatus.Text = "";
                RefreshDownloads();
            };
            panel.Children.Add(btn);
            DownloadsList.Children.Add(panel);
        }
        RefreshDownloads();
    }

    /// <summary>Pengaturan minimal: cookie ndus Terabox + instance Cobalt.</summary>
    private void Settings_Click(object sender, RoutedEventArgs e)
    {
        var settings = MdmSettings.Load();
        var win = new Window
        {
            Title = "Pengaturan",
            Width = 480,
            Height = 260,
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
        var saveBtn = new Button { Content = "Simpan", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left };
        saveBtn.Click += (_, _) =>
        {
            settings.TeraboxNdus = string.IsNullOrWhiteSpace(ndusBox.Text) ? null : ndusBox.Text.Trim();
            settings.CobaltInstance = string.IsNullOrWhiteSpace(cobaltBox.Text) ? "api.cobalt.tools" : cobaltBox.Text.Trim();
            settings.Save();
            win.Close();
            StatusText.Text = "Pengaturan disimpan.";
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
        var site = _bridge.AutofillForCurrentHost();
        StatusText.Text = site == null
            ? "Tidak ada kata sandi tersimpan untuk situs ini."
            : "Kata sandi diisi untuk " + site + ".";
    }

    private void Forensics_Click(object sender, RoutedEventArgs e)
    {
        var url = AddressBox.Text.Trim();
        if (url.Length == 0) url = "https://www.google.com";
        var win = new ForensicsWindow(url, js => _bridge.EvalAsync(js),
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
        _bridge.RefreshInjectionScript();
    }

    // --- Tab AI (slice 5): chat OpenAI-compatible + sesi tersimpan ---
    private AiSettings _aiSettings = new();
    private List<AiSession> _aiSessions = new();
    private AiSession? _aiCurrent;
    private AiAttachment? _aiAttachment;
    private bool _aiBusy;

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

    private async void AiSend_Click(object sender, RoutedEventArgs e) => await SendAiAsync();

    private async void AiInput_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter) await SendAiAsync();
    }

    private async Task SendAiAsync()
    {
        var text = AiInput.Text.Trim();
        if ((text.Length == 0 && _aiAttachment == null) || _aiBusy) return;
        if (!new AiClient(_aiSettings).Configured)
        {
            ShowAiSettings();
            StatusText.Text = "Isi base URL + kunci API dulu (tab AI → Pengaturan).";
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
        AiInput.Text = "";
        _aiAttachment = null;
        AiAttachmentRow.Visibility = Visibility.Collapsed;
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
        RenderAiMessages();
    }

    private async Task PersistAiAsync()
    {
        if (_aiCurrent == null) return;
        _aiCurrent.UpdatedAt = DateTime.Now;
        if (!_aiSessions.Any(s => s.Id == _aiCurrent.Id)) _aiSessions.Insert(0, _aiCurrent);
        _aiSessions.Sort((a, b) => b.UpdatedAt.CompareTo(a.UpdatedAt));
        await Task.Run(() => AiSessionStore.Save(_aiSessions));
    }

    private void AiAttach_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Lampirkan foto/file",
            Filter = "Semua file|*.*|Gambar|*.jpg;*.jpeg;*.png;*.webp;*.heic|Teks|*.txt;*.md;*.json;*.csv;*.log;*.dart;*.swift;*.py;*.js",
        };
        if (dlg.ShowDialog() != true) return;
        try
        {
            _aiAttachment = AiAttachment.Prepare(dlg.FileName);
            AiAttachmentName.Text = "📎 " + _aiAttachment.Name;
            AiAttachmentRow.Visibility = Visibility.Visible;
        }
        catch (Exception ex)
        {
            StatusText.Text = "Gagal membaca lampiran: " + ex.Message;
        }
    }

    private void AiClearAttachment_Click(object sender, RoutedEventArgs e)
    {
        _aiAttachment = null;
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
        AddToolRow("🔑 Kata Sandi", "Simpan + isi otomatis di browser.", () =>
        {
            var win = new PasswordsWindow();
            win.Owner = this;
            win.ShowDialog();
        });
        AddToolRow("🔲 Pindai QR", "Ketik teks jadi QR, atau pindai dari gambar PNG.", () =>
        {
            var win = new QrWindow(url => Browser.Load(url));
            win.Owner = this;
            win.ShowDialog();
        });
        AddToolRow("📜 Userscript", "Saklar script + impor file .js.", () =>
        {
            var win = new UserscriptsWindow();
            win.Owner = this;
            win.ShowDialog();
            _bridge.RefreshInjectionScript();
        });
        AddToolRow("🔍 Forensik Web", "Rekaman jaringan halaman ini + ekspor HAR / JSON / HTML.", () => Forensics_Click(this, new RoutedEventArgs()));
        AddToolRow("📶 Bagikan via WiFi", "Server file LAN + kode QR untuk perangkat lain.", () =>
        {
            var win = new FileSharingWindow();
            win.Owner = this;
            win.ShowDialog();
        });
        ToolsAbout.Text = "Mister Download Manager v0.4.0 — port native (Windows WPF, Linux GTK, Android Kotlin) dari MDM iOS (Swift/SwiftUI).\n\nYang sudah ada: browser + downloader (YouTube, MEGA, Terabox, sosial via Cobalt, cloud, short-link resolver) + riwayat unduhan + AI + kata sandi + QR + forensik + berbagi file WiFi.\n\nYang belum di-port: pemutar media / musik (slice 4, ditunda atas arahan Ruslim).";
        RefreshToolsPage();
    }

    private void AddToolRow(string title, string subtitle, Action onClick)
    {
        var b = new Button
        {
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 6, 0, 0),
            Padding = new Thickness(12, 8, 12, 8),
        };
        var stack = new StackPanel();
        stack.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold });
        stack.Children.Add(new TextBlock { Text = subtitle, Foreground = System.Windows.Media.Brushes.Gray });
        b.Content = stack;
        b.Click += (_, _) => onClick();
        ToolsList.Children.Add(b);
    }

    private void RefreshToolsPage()
    {
        var s = MdmSettings.Load();
        ToolsNdusBox.Text = s.TeraboxNdus ?? "";
        ToolsCobaltBox.Text = s.CobaltInstance;
        var count = HistoryStore.Load().Count;
        ToolsClearHistoryBtn.Content = "Hapus semua riwayat (" + count + ")";
        ToolsClearHistoryBtn.IsEnabled = count > 0;
        foreach (var child in ConnectionsRow.Children)
        {
            if (child is Button b && int.TryParse(b.Content.ToString(), out var n))
            {
                b.FontWeight = n == s.Connections ? FontWeights.Bold : FontWeights.Normal;
            }
        }
    }

    private void ToolsSave_Click(object sender, RoutedEventArgs e)
    {
        var s = MdmSettings.Load();
        s.TeraboxNdus = string.IsNullOrWhiteSpace(ToolsNdusBox.Text) ? null : ToolsNdusBox.Text.Trim();
        s.CobaltInstance = string.IsNullOrWhiteSpace(ToolsCobaltBox.Text) ? "api.cobalt.tools" : ToolsCobaltBox.Text.Trim();
        s.Save();
        StatusText.Text = "Pengaturan disimpan.";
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
