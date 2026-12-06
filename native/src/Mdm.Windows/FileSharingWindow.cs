using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Bagikan via WiFi (slice 5, port FileSharingView Flutter): server
/// file LAN di folder Unduhan + kode QR + URL + jumlah berkas.
/// Token pairing baru tiap server dinyalakan; server berhenti saat
/// jendela ditutup (foreground-only, seperti sumbernya).
/// </summary>
public sealed class FileSharingWindow : Window
{
    private readonly FileSharingServer _server;
    private readonly Image _qrImage = new() { Width = 240, Height = 240, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _status = new() { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center };
    private readonly TextBox _urlBox = new() { IsReadOnly = true, Margin = new Thickness(0, 12, 0, 0), TextAlignment = TextAlignment.Center, FontFamily = new System.Windows.Media.FontFamily("Consolas") };

    public FileSharingWindow(IRemoteControl? remote = null)
    {
        _server = new FileSharingServer(DownloadPaths.DownloadFolder, remote);
        Title = "Bagikan via WiFi";
        Width = 520;
        Height = 600;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(20), HorizontalAlignment = HorizontalAlignment.Center };
        root.Children.Add(_status);
        root.Children.Add(_qrImage);
        root.Children.Add(_urlBox);
        var copyBtn = new Button { Content = "Salin URL", Margin = new Thickness(0, 12, 0, 0), Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Center };
        copyBtn.Click += (_, _) =>
        {
            if (_urlBox.Text.Length > 0) Clipboard.SetText(_urlBox.Text);
        };
        root.Children.Add(copyBtn);
        root.Children.Add(new TextBlock
        {
            Text = "Pindai kode QR di atas dari perangkat tujuan, atau buka URL di atas dari peramban di perangkat lain yang terhubung ke WiFi yang sama.",
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 16, 0, 0),
        });
        root.Children.Add(new TextBlock
        {
            Text = "Hanya WiFi rumah yang dipercaya, dan hanya selama aplikasi terbuka. Setiap request wajib membawa token pairing.",
            Foreground = System.Windows.Media.Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Margin = new Thickness(0, 8, 0, 0),
        });
        Content = new ScrollViewer { Content = root };
        Closed += async (_, _) => await _server.StopAsync();
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var url = await _server.StartAsync();
            if (url == null)
            {
                _status.Text = "Perangkat ini belum terhubung ke WiFi, jadi tidak ada alamat berbagi. Hubungkan perangkat ini ke WiFi yang sama dengan perangkat tujuan, lalu tutup dan buka lagi halaman ini agar alamat berbagi diperbarui.";
                return;
            }
            _urlBox.Text = url;
            _status.Text = _server.FileCount + " berkas dibagikan dari folder Unduhan.";
            using var ms = new MemoryStream(QrCode.PngBytes(url));
            var img = new BitmapImage();
            img.BeginInit();
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.StreamSource = ms;
            img.EndInit();
            img.Freeze();
            _qrImage.Source = img;
        }
        catch (Exception ex)
        {
            _status.Text = "Gagal menyalakan server: " + ex.Message;
        }
    }
}
