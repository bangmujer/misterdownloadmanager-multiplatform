using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Proxy &amp; DNS (Batch C, port iOS Models.swift): proxy HTTP/SOCKS5 +
/// DNS kustom. Proxy diterapkan saat CEF start — ubah di sini lalu
/// restart aplikasi. DNS kustom HANYA tersimpan (CEF memakai DNS sistem,
/// tidak bisa di-override per aplikasi — batas jujur, sama seperti iOS).
/// </summary>
public sealed class ProxyWindow : Window
{
    public ProxyWindow()
    {
        Title = "Proxy & DNS";
        Width = 480;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var proxy = MdmSettings.Load().Proxy.Clone();
        var root = new StackPanel { Margin = new Thickness(20) };

        var enableCheck = new CheckBox { Content = "Pakai proxy", IsChecked = proxy.Enabled, Margin = new Thickness(0, 0, 0, 8) };
        root.Children.Add(enableCheck);
        root.Children.Add(new TextBlock { Text = "Host proxy", FontWeight = FontWeights.Bold });
        var hostBox = new TextBox { Text = proxy.Host, Margin = new Thickness(0, 4, 0, 0) };
        root.Children.Add(hostBox);
        root.Children.Add(new TextBlock { Text = "Port", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        var portBox = new TextBox { Text = proxy.Port.ToString(), Margin = new Thickness(0, 4, 0, 0) };
        root.Children.Add(portBox);
        root.Children.Add(new TextBlock { Text = "Jenis", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        var typeBox = new ComboBox { Margin = new Thickness(0, 4, 0, 0), Width = 140 };
        typeBox.Items.Add("HTTP");
        typeBox.Items.Add("SOCKS5");
        typeBox.SelectedIndex = (int)proxy.Type;
        root.Children.Add(typeBox);
        root.Children.Add(new TextBlock { Text = "DNS kustom (pisah koma, mis. 1.1.1.1, 8.8.8.8)", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 8, 0, 0) });
        var dnsBox = new TextBox { Text = proxy.CustomDns, Margin = new Thickness(0, 4, 0, 0) };
        root.Children.Add(dnsBox);
        root.Children.Add(new TextBlock
        {
            Text = "Proxy diterapkan saat browser (CEF) dinyalakan — simpan lalu restart aplikasi agar berlaku.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 12, 0, 0),
        });
        root.Children.Add(new TextBlock
        {
            Text = "DNS kustom hanya tersimpan di perangkat; browser memakai DNS sistem dan tidak bisa di-override per aplikasi.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 8, 0, 0),
        });
        var status = new TextBlock { Margin = new Thickness(0, 12, 0, 0), TextWrapping = TextWrapping.Wrap };
        root.Children.Add(status);
        var saveBtn = new Button { Content = "Simpan", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(0, 12, 0, 0) };
        saveBtn.Click += (_, _) =>
        {
            if (!int.TryParse(portBox.Text.Trim(), out var port) || port <= 0 || port > 65535)
            {
                status.Text = "Port harus angka 1–65535.";
                return;
            }
            var s = MdmSettings.Load();
            s.Proxy.Enabled = enableCheck.IsChecked == true;
            s.Proxy.Host = hostBox.Text.Trim();
            s.Proxy.Port = port;
            s.Proxy.Type = (ProxyType)typeBox.SelectedIndex;
            s.Proxy.CustomDns = dnsBox.Text.Trim();
            s.Save();
            status.Text = s.Proxy.ProxyServerArg == null
                ? "Tersimpan. Proxy mati (tidak diaktifkan / host kosong)."
                : "Tersimpan. Proxy " + s.Proxy.ProxyServerArg + " berlaku setelah restart aplikasi.";
        };
        root.Children.Add(saveBtn);
        Content = new ScrollViewer { Content = root };
    }
}
