using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Pindai QR (slice 5, port QrScannerScreen Flutter — tanpa kamera di
/// desktop): ketik teks jadi kode QR, atau pindai kode QR dari gambar.
/// Decode gambar di Windows/Linux hanya PNG (decoder minimal di
/// Mdm.Core; JPEG tidak didukung — pindai JPEG hanya ada di Android).
/// Hasil pindaian bisa dibuka di browser atau disalin.
/// </summary>
public sealed class QrWindow : Window
{
    private readonly Action<string> _openUrl;
    private readonly Image _qrImage = new() { Width = 240, Height = 240, Margin = new Thickness(0, 12, 0, 0) };
    private readonly TextBlock _result = new() { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };

    public QrWindow(Action<string> openUrl)
    {
        _openUrl = openUrl;
        Title = "Pindai QR";
        Width = 520;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = "Buat kode QR dari teks, atau pindai kode QR dari gambar PNG.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.Gray,
        });
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var input = new TextBox { Width = 300 };
        row.Children.Add(input);
        var makeBtn = new Button { Content = "Buat QR", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        makeBtn.Click += (_, _) =>
        {
            var text = input.Text.Trim();
            if (text.Length == 0) return;
            ShowQr(QrCode.PngBytes(text));
            _result.Text = "Kode QR untuk: " + text;
        };
        row.Children.Add(makeBtn);
        root.Children.Add(row);
        var pickBtn = new Button
        {
            Content = "📷 Pilih gambar PNG…",
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(12, 4, 12, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        pickBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Pilih gambar kode QR",
                Filter = "PNG|*.png",
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                var value = QrCode.DecodeFromPngBytes(File.ReadAllBytes(dlg.FileName));
                if (value == null)
                {
                    _result.Text = "Tidak ada kode QR di gambar itu.";
                    return;
                }
                _result.Text = "Hasil: " + value;
                var openBtn = new Button { Content = "Buka di browser", Margin = new Thickness(0, 8, 8, 0), Padding = new Thickness(12, 4, 12, 4) };
                openBtn.Click += (_, _) => { _openUrl(value); Close(); };
                var copyBtn = new Button { Content = "Salin", Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
                copyBtn.Click += (_, _) => Clipboard.SetText(value);
                var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
                btnRow.Children.Add(openBtn);
                btnRow.Children.Add(copyBtn);
                root.Children.Add(btnRow);
            }
            catch (Exception ex)
            {
                _result.Text = "Gagal membaca gambar: " + ex.Message;
            }
        };
        root.Children.Add(pickBtn);
        root.Children.Add(_qrImage);
        root.Children.Add(_result);
        Content = root;
    }

    private void ShowQr(byte[] png)
    {
        using var ms = new MemoryStream(png);
        var img = new BitmapImage();
        img.BeginInit();
        img.CacheOption = BitmapCacheOption.OnLoad;
        img.StreamSource = ms;
        img.EndInit();
        img.Freeze();
        _qrImage.Source = img;
    }
}
