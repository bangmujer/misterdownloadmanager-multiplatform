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
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not ListBoxItem item) return;
        var tag = item.Tag?.ToString() ?? "Browser";
        BrowserPage.Visibility = tag == "Browser" ? Visibility.Visible : Visibility.Collapsed;
        DownloadsPage.Visibility = tag == "Downloads" ? Visibility.Visible : Visibility.Collapsed;
        HistoryPage.Visibility = tag == "History" ? Visibility.Visible : Visibility.Collapsed;
        var isOther = tag is not ("Browser" or "Downloads" or "History");
        OtherPage.Visibility = isOther ? Visibility.Visible : Visibility.Collapsed;
        if (tag == "History") RefreshHistory();
        if (tag == "Downloads") RefreshDownloads();
        OtherTitle.Text = tag switch
        {
            "Music" => "Musik",
            "Ai" => "AI",
            "Tools" => "Tools",
            _ => "",
        };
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

        MyFilesList.Children.Clear();
        var dir = DownloadPaths.DownloadFolder;
        var files = Directory.Exists(dir)
            ? Directory.GetFiles(dir).OrderByDescending(f => new FileInfo(f).LastWriteTime).ToList()
            : [];
        if (files.Count == 0)
        {
            MyFilesList.Children.Add(new TextBlock
            {
                Text = "Folder unduhan masih kosong.",
                Foreground = System.Windows.Media.Brushes.Gray,
            });
        }
        foreach (var file in files)
        {
            var info = new FileInfo(file);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            row.Children.Add(new TextBlock
            {
                Text = $"{info.Name} • {DownloadEngine.FormatBytes(info.Length)}",
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 640,
            });
            var path = file;
            row.Children.Add(MakeJobButton("Buka", () => OpenPath(path)));
            MyFilesList.Children.Add(row);
        }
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

    protected override void OnClosed(EventArgs e)
    {
        Cef.Shutdown();
        base.OnClosed(e);
    }
}
