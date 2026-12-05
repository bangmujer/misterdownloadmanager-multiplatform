using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using CefSharp;
using CefSharp.Wpf;

namespace Mdm.Windows;

public partial class MainWindow : Window
{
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
        Browser.AddressChanged += (_, e) =>
            Dispatcher.Invoke(() => AddressBox.Text = e.NewValue as string ?? string.Empty);
        Browser.StatusMessage += (_, e) =>
            Dispatcher.Invoke(() => StatusText.Text = e.Value ?? string.Empty);
        Browser.LoadingStateChanged += (_, e) =>
            Dispatcher.Invoke(() => StatusText.Text = e.IsLoading ? "Memuat…" : "Selesai");
    }

    private void NavList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (NavList.SelectedItem is not ListBoxItem item) return;
        var tag = item.Tag?.ToString() ?? "Browser";
        var isBrowser = tag == "Browser";
        BrowserPage.Visibility = isBrowser ? Visibility.Visible : Visibility.Collapsed;
        OtherPage.Visibility = isBrowser ? Visibility.Collapsed : Visibility.Visible;
        OtherTitle.Text = tag switch
        {
            "Downloads" => "Unduh",
            "History" => "Riwayat",
            "Music" => "Musik",
            "Ai" => "AI",
            "Tools" => "Tools",
            _ => "Browser",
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
        // Slice berikutnya: kirim URL halaman/video ke Mdm.Core DownloadEngine.
        StatusText.Text = "Unduh video: belum diimplementasikan di slice scaffold.";
    }

    protected override void OnClosed(EventArgs e)
    {
        Cef.Shutdown();
        base.OnClosed(e);
    }
}
