using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Manajer kata sandi (slice 5, port PasswordManagerView Flutter):
/// daftar + cari + tambah/ubah/hapus + tampilkan/salin + buat acak.
/// Disimpan terenkripsi di perangkat ini saja (SecretStore).
/// </summary>
public sealed class PasswordsWindow : Window
{
    private List<PasswordEntry> _entries = new();
    private string _query = "";
    private readonly HashSet<string> _shown = new();
    private readonly StackPanel _list = new();

    public PasswordsWindow()
    {
        Title = "Kata Sandi";
        Width = 620;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var root = new Grid { Margin = new Thickness(16) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var top = new StackPanel { Orientation = Orientation.Horizontal };
        var search = new TextBox { Width = 380 };
        search.TextChanged += (_, _) => { _query = search.Text.Trim(); Render(); };
        top.Children.Add(search);
        var addBtn = new Button { Content = "＋ Tambah", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        addBtn.Click += (_, _) => EditEntry(null);
        top.Children.Add(addBtn);
        Grid.SetRow(top, 0);
        root.Children.Add(top);
        var scroll = new ScrollViewer { Margin = new Thickness(0, 12, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.Content = _list;
        Grid.SetRow(scroll, 1);
        root.Children.Add(scroll);
        Content = root;
        _entries = PasswordStore.Load();
        Render();
    }

    private void Render()
    {
        _list.Children.Clear();
        var visible = _entries.Where(e =>
            _query.Length == 0 ||
            e.Site.Contains(_query, StringComparison.OrdinalIgnoreCase) ||
            e.Username.Contains(_query, StringComparison.OrdinalIgnoreCase)).ToList();
        if (visible.Count == 0)
        {
            _list.Children.Add(new TextBlock
            {
                Text = "Belum ada kata sandi tersimpan.\nDisimpan terenkripsi di perangkat ini saja.",
                Foreground = System.Windows.Media.Brushes.Gray,
                TextAlignment = TextAlignment.Center,
                Margin = new Thickness(0, 24, 0, 0),
            });
            return;
        }
        foreach (var e in visible)
        {
            var shown = _shown.Contains(e.Id);
            var border = new Border
            {
                BorderBrush = System.Windows.Media.Brushes.LightGray,
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(6),
                Padding = new Thickness(10),
                Margin = new Thickness(0, 0, 0, 8),
            };
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var text = new StackPanel();
            text.Children.Add(new TextBlock { Text = e.Site, FontWeight = FontWeights.Bold });
            text.Children.Add(new TextBlock { Text = e.Username, Foreground = System.Windows.Media.Brushes.Gray });
            text.Children.Add(new TextBlock { Text = shown ? e.Password : "••••••••", FontFamily = new System.Windows.Media.FontFamily("Consolas") });
            Grid.SetColumn(text, 0);
            grid.Children.Add(text);
            var btns = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
            var showBtn = new Button { Content = shown ? "🙈" : "👁", Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
            showBtn.Click += (_, _) =>
            {
                if (shown) _shown.Remove(e.Id); else _shown.Add(e.Id);
                Render();
            };
            btns.Children.Add(showBtn);
            var copyBtn = new Button { Content = "📋", Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2), ToolTip = "Salin kata sandi" };
            copyBtn.Click += (_, _) => Clipboard.SetText(e.Password);
            btns.Children.Add(copyBtn);
            var editBtn = new Button { Content = "✏️", Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
            editBtn.Click += (_, _) => EditEntry(e);
            btns.Children.Add(editBtn);
            var delBtn = new Button { Content = "🗑", Margin = new Thickness(4, 0, 0, 0), Padding = new Thickness(6, 2, 6, 2) };
            delBtn.Click += (_, _) =>
            {
                _entries.RemoveAll(x => x.Id == e.Id);
                PasswordStore.Save(_entries);
                Render();
            };
            btns.Children.Add(delBtn);
            Grid.SetColumn(btns, 1);
            grid.Children.Add(btns);
            border.Child = grid;
            _list.Children.Add(border);
        }
    }

    private void EditEntry(PasswordEntry? existing)
    {
        var win = new Window
        {
            Title = existing == null ? "Tambah kata sandi" : "Ubah kata sandi",
            Width = 420,
            Height = 330,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new StackPanel { Margin = new Thickness(16) },
        };
        var panel = (StackPanel)win.Content;
        panel.Children.Add(new TextBlock { Text = "Situs / host (mis. github.com)" });
        var siteBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = existing?.Site ?? "" };
        panel.Children.Add(siteBox);
        panel.Children.Add(new TextBlock { Text = "Nama pengguna / email" });
        var userBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = existing?.Username ?? "" };
        panel.Children.Add(userBox);
        panel.Children.Add(new TextBlock { Text = "Kata sandi" });
        var passBox = new TextBox { Margin = new Thickness(0, 4, 0, 8), Text = existing?.Password ?? "" };
        panel.Children.Add(passBox);
        var genBtn = new Button { Content = "🎲 Buat kata sandi acak", HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 0, 12) };
        genBtn.Click += (_, _) => passBox.Text = PasswordGenerator.Generate();
        panel.Children.Add(genBtn);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var cancelBtn = new Button { Content = "Batal", Padding = new Thickness(12, 4, 12, 4) };
        cancelBtn.Click += (_, _) => win.Close();
        row.Children.Add(cancelBtn);
        var saveBtn = new Button { Content = "Simpan", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        saveBtn.Click += (_, _) =>
        {
            var site = siteBox.Text.Trim();
            if (site.Length == 0) return;
            if (existing == null)
            {
                _entries.Add(new PasswordEntry
                {
                    Id = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString(),
                    Site = site,
                    Username = userBox.Text.Trim(),
                    Password = passBox.Text,
                });
            }
            else
            {
                var i = _entries.FindIndex(x => x.Id == existing.Id);
                if (i >= 0)
                {
                    _entries[i] = new PasswordEntry
                    {
                        Id = existing.Id,
                        Site = site,
                        Username = userBox.Text.Trim(),
                        Password = passBox.Text,
                    };
                }
            }
            PasswordStore.Save(_entries);
            win.Close();
            Render();
        };
        row.Children.Add(saveBtn);
        panel.Children.Add(row);
        win.ShowDialog();
    }
}
