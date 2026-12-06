using System.IO;
using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Manajer userscript (slice 5, port UserscriptManagerView Flutter):
/// saklar script bawaan (13 file shared-js) + script kustom (impor
/// file .js, saklar per script, hapus). Berlaku untuk halaman yang
/// dimuat berikutnya — browser memuat ulang skrip injeksi tiap
/// navigasi dari pengaturan terbaru.
/// </summary>
public sealed class UserscriptsWindow : Window
{
    private readonly UserscriptManager _manager = new();
    private readonly StackPanel _customList = new();

    public UserscriptsWindow()
    {
        Title = "Userscript";
        Width = 560;
        Height = 560;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _manager.Load();
        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = "Script bawaan",
            FontSize = 16,
            FontWeight = FontWeights.Bold,
        });
        var settings = MdmSettings.Load();
        foreach (var id in UserscriptManager.BuiltinIds)
        {
            var cb = new CheckBox
            {
                Content = id,
                IsChecked = settings.IsBuiltinEnabled(id),
                Margin = new Thickness(0, 6, 0, 0),
            };
            var scriptId = id;
            cb.Checked += (_, _) => { var s = MdmSettings.Load(); s.SetBuiltinEnabled(scriptId, true); s.Save(); };
            cb.Unchecked += (_, _) => { var s = MdmSettings.Load(); s.SetBuiltinEnabled(scriptId, false); s.Save(); };
            root.Children.Add(cb);
        }
        root.Children.Add(new TextBlock
        {
            Text = "Script kustom",
            FontSize = 16,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 16, 0, 4),
        });
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 220 };
        scroll.Content = _customList;
        root.Children.Add(scroll);
        var importBtn = new Button
        {
            Content = "📥 Impor file .js…",
            Margin = new Thickness(0, 12, 0, 0),
            Padding = new Thickness(12, 4, 12, 4),
            HorizontalAlignment = HorizontalAlignment.Left,
        };
        importBtn.Click += (_, _) =>
        {
            var dlg = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Impor userscript",
                Filter = "JavaScript|*.js",
            };
            if (dlg.ShowDialog() != true) return;
            try
            {
                _manager.Import(dlg.FileName);
                RenderCustom();
            }
            catch (Exception ex)
            {
                MessageBox.Show("Gagal mengimpor: " + ex.Message, "Userscript",
                    MessageBoxButton.OK, MessageBoxImage.Error);
            }
        };
        root.Children.Add(importBtn);
        root.Children.Add(new TextBlock
        {
            Text = "Matikan forensic-recorder.js untuk menghentikan perekaman forensik di halaman.",
            Foreground = System.Windows.Media.Brushes.Gray,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 16, 0, 0),
        });
        Content = new ScrollViewer { Content = root };
        RenderCustom();
    }

    private void RenderCustom()
    {
        _customList.Children.Clear();
        if (_manager.CustomScripts.Count == 0)
        {
            _customList.Children.Add(new TextBlock
            {
                Text = "Belum ada script kustom.",
                Foreground = System.Windows.Media.Brushes.Gray,
            });
            return;
        }
        foreach (var s in _manager.CustomScripts)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 0) };
            var cb = new CheckBox { IsChecked = s.Enabled, VerticalAlignment = VerticalAlignment.Center };
            var script = s;
            cb.Checked += (_, _) => _manager.SetCustomEnabled(script.Id, true);
            cb.Unchecked += (_, _) => _manager.SetCustomEnabled(script.Id, false);
            row.Children.Add(cb);
            row.Children.Add(new TextBlock { Text = s.Name, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis });
            var delBtn = new Button { Content = "🗑", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
            delBtn.Click += (_, _) => { _manager.DeleteCustom(script.Id); RenderCustom(); };
            row.Children.Add(delBtn);
            _customList.Children.Add(row);
        }
    }
}
