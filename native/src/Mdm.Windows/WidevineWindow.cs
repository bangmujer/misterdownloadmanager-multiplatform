using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Widevine (DRM) (Batch F v0.7.0, port iOS v1.2.0 NativeWidevineView).
/// CEF mengunduh CDM lewat component updater saat ada konten EME yang
/// memintanya — tidak ada API "pasang sekarang" di CefSharp; tombol pasang
/// membuka halaman uji EME di tab baru, yang memicu unduhan CDM.
/// Catatan jujur: CDM software (L3) di host yang tidak terverifikasi —
/// layanan yang minta Verified Media Path bisa menolak atau membatasi
/// kualitas (mis. maks. 720p); penentu akhirnya tes di mesin asli.
/// </summary>
public sealed class WidevineWindow : Window
{
    private readonly string _profileDir;
    private readonly Action<string> _openUrl;
    private readonly TextBlock _status;

    public WidevineWindow(string profileDir, Action<string> openUrl)
    {
        _profileDir = profileDir;
        _openUrl = openUrl;
        Title = "Widevine (DRM)";
        Width = 480;
        Height = 280;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = "Widevine (DRM)",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8),
        });
        _status = new TextBlock { Text = "Memeriksa…", Margin = new Thickness(0, 0, 0, 12) };
        root.Children.Add(_status);

        var installBtn = new Button
        {
            Content = "Pasang Widevine sekarang",
            Padding = new Thickness(16, 6, 16, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 8),
        };
        installBtn.Click += (_, _) =>
        {
            _openUrl(WidevineStatus.TestPageUrl);
            _status.Text = "Membuka halaman uji EME — CDM diunduh Chromium di latar belakang bila belum ada.";
        };
        root.Children.Add(installBtn);

        var refreshBtn = new Button
        {
            Content = "Periksa lagi",
            Padding = new Thickness(16, 6, 16, 6),
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(0, 0, 0, 12),
        };
        refreshBtn.Click += (_, _) => RefreshStatus();
        root.Children.Add(refreshBtn);

        root.Children.Add(new TextBlock
        {
            Text = "Widevine membuat video ber-DRM (Spotify, dll.) bisa diputar. CDM yang dipakai software (L3) di host yang tidak terverifikasi — sebagian layanan membatasi kualitas atau menolak; tes di mesin asli yang menentukan.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.Gray,
        });

        Content = root;
        RefreshStatus();
    }

    private void RefreshStatus()
    {
        _status.Text = "Status: " + WidevineStatus.Describe(_profileDir).Text;
    }
}
