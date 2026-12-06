using System.IO;
using System.Windows;
using System.Windows.Controls;
using CefSharp;
using Mdm.Core;
using Microsoft.Win32;

namespace Mdm.Windows;

/// <summary>
/// Ekstensi Chrome (Batch F v0.7.0, port iOS v1.2.0 NativeExtensionsView).
/// Web Store: tempel URL toko / ID 32 huruf → ditulis ke "External Extensions"
/// profil CEF; Chromium mengunduh + memasang sendiri, aktif luncuran berikut.
/// Load unpacked: CefSharp 156 TIDAK punya API LoadExtension, jadi folder
/// yang dipilih disimpan di pengaturan dan dimuat saat start lewat flag
/// --load-extension (aktif luncuran berikut). Aktif/nonaktif lewat
/// RequestContext.SetPreference ("extensions.settings.&lt;id&gt;.state").
/// Hapus berlaku setelah app dibuka lagi.
/// </summary>
public sealed class ExtensionsWindow : Window
{
    private readonly string _profileDir;
    private readonly Func<IRequestContext?> _getContext;
    private readonly TextBox _idBox;
    private readonly StackPanel _list;
    private readonly TextBlock _status;

    public ExtensionsWindow(string profileDir, Func<IRequestContext?> getContext)
    {
        _profileDir = profileDir;
        _getContext = getContext;
        Title = "Ekstensi Chrome";
        Width = 560;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = "Ekstensi",
            FontSize = 20,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8),
        });

        var addRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
        _idBox = new TextBox
        {
            Width = 340,
            Margin = new Thickness(0, 0, 8, 0),
            ToolTip = "Tempel URL atau ID Chrome Web Store",
        };
        _idBox.Text = "";
        var addBtn = new Button { Content = "Tambah", Padding = new Thickness(16, 4, 16, 4) };
        addBtn.Click += (_, _) => AddFromStore();
        addRow.Children.Add(_idBox);
        addRow.Children.Add(addBtn);
        root.Children.Add(addRow);
        root.Children.Add(new TextBlock
        {
            Text = "Ekstensi dari Web Store diunduh Chromium di latar belakang dan aktif saat app dibuka lagi.",
            Foreground = System.Windows.Media.Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
        });

        var unpackedBtn = new Button
        {
            Content = "Load Unpacked…",
            Padding = new Thickness(16, 4, 16, 4),
            Margin = new Thickness(0, 0, 0, 12),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        unpackedBtn.Click += (_, _) => LoadUnpacked();
        root.Children.Add(unpackedBtn);

        var scroll = new ScrollViewer { Height = 300, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        _list = new StackPanel();
        scroll.Content = _list;
        root.Children.Add(scroll);

        _status = new TextBlock { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };
        root.Children.Add(_status);

        Content = root;
        RefreshList();
    }

    private void AddFromStore()
    {
        var id = ChromeExtensions.ParseWebStoreId(_idBox.Text);
        if (id == null)
        {
            _status.Text = "ID tidak valid — tempel URL Chrome Web Store atau ID 32 hurufnya.";
            return;
        }
        ChromeExtensions.WriteExternalExtension(_profileDir, id);
        var s = MdmSettings.Load();
        if (!s.WebStoreExtensionIds.Contains(id)) { s.WebStoreExtensionIds.Add(id); s.Save(); }
        _idBox.Text = "";
        _status.Text = "Ditambahkan. Ekstensi terpasang otomatis saat app dibuka lagi.";
        RefreshList();
    }

    private void LoadUnpacked()
    {
        var dlg = new OpenFileDialog
        {
            Title = "Pilih manifest.json di folder ekstensi",
            Filter = "manifest.json|manifest.json",
            CheckFileExists = true,
        };
        if (dlg.ShowDialog() != true || string.IsNullOrEmpty(dlg.FileName)) return;
        var dir = Path.GetDirectoryName(dlg.FileName) ?? "";
        if (!File.Exists(Path.Combine(dir, "manifest.json")))
        {
            _status.Text = "Folder itu tidak berisi manifest.json.";
            return;
        }
        var s = MdmSettings.Load();
        if (!s.UnpackedExtensionPaths.Contains(dir)) { s.UnpackedExtensionPaths.Add(dir); s.Save(); }
        _status.Text = "Ditambahkan. Ekstensi unpacked dimuat saat app dibuka lagi (CefSharp tidak punya muat-langsung).";
    }

    private void RefreshList()
    {
        _list.Children.Clear();
        var installed = ChromeExtensions.ListInstalled(_profileDir);
        if (installed.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "Belum ada ekstensi terpasang.",
                Foreground = System.Windows.Media.Brushes.Gray,
            });
            return;
        }
        var states = ChromeExtensions.ReadExtensionStates(_profileDir);
        foreach (var ext in installed)
        {
            var enabled = !states.TryGetValue(ext.Id, out var st) || st;
            var card = new Border
            {
                BorderBrush = System.Windows.Media.Brushes.LightGray,
                BorderThickness = new Thickness(1),
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 0, 6),
            };
            var col = new StackPanel();
            col.Children.Add(new TextBlock { Text = ext.Name, FontWeight = FontWeights.Bold });
            col.Children.Add(new TextBlock
            {
                Text = $"v{ext.Version} · {ext.Source} · {(enabled ? "Aktif" : "Nonaktif")}",
                Foreground = System.Windows.Media.Brushes.Gray,
            });
            if (!string.IsNullOrEmpty(ext.Description))
                col.Children.Add(new TextBlock { Text = ext.Description, TextWrapping = TextWrapping.Wrap });
            var btnRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 6, 0, 0) };
            var toggleBtn = new Button
            {
                Content = enabled ? "Nonaktifkan" : "Aktifkan",
                Padding = new Thickness(10, 2, 10, 2),
                Margin = new Thickness(0, 0, 8, 0),
            };
            var extId = ext.Id;
            var wantEnable = !enabled;
            toggleBtn.Click += (_, _) => ToggleExtension(extId, wantEnable);
            var removeBtn = new Button { Content = "Hapus", Padding = new Thickness(10, 2, 10, 2) };
            removeBtn.Click += (_, _) => RemoveExtension(ext);
            btnRow.Children.Add(toggleBtn);
            btnRow.Children.Add(removeBtn);
            col.Children.Add(btnRow);
            card.Child = col;
            _list.Children.Add(card);
        }
    }

    private void ToggleExtension(string id, bool enable)
    {
        var ctx = _getContext();
        if (ctx == null)
        {
            _status.Text = "Buka dulu satu tab browser.";
            return;
        }
        try
        {
            var ok = ctx.SetPreference("extensions.settings." + id + ".state", enable ? 1 : 0, out var err);
            _status.Text = ok
                ? (enable ? "Ekstensi diaktifkan." : "Ekstensi dinonaktifkan.")
                : "Gagal mengubah status: " + (err ?? "preferensi tidak bisa diubah");
        }
        catch (Exception ex)
        {
            _status.Text = "Gagal mengubah status: " + ex.Message;
        }
        RefreshList();
    }

    private void RemoveExtension(ChromeExtensions.ExtensionInfo ext)
    {
        if (ext.FromWebStore)
        {
            ChromeExtensions.RemoveExternalExtension(_profileDir, ext.Id);
            var s = MdmSettings.Load();
            s.WebStoreExtensionIds.Remove(ext.Id);
            s.Save();
        }
        ChromeExtensions.DeleteInstalledDir(_profileDir, ext.Id);
        _status.Text = "Ekstensi dihapus — berlaku penuh setelah app dibuka lagi.";
        RefreshList();
    }
}
