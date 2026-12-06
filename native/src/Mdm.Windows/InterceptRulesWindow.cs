using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Editor aturan intercept / breakpoint (Batch D v0.7.0).
/// Aturan disimpan ke mdm-intercept-rules.json dan di-push ke halaman
/// aktif lewat InterceptRuleStore.BuildPushScript().
/// </summary>
public sealed class InterceptRulesWindow : Window
{
    private readonly InterceptRuleStore _store;
    private readonly Action _onSaved;
    private readonly ListBox _list = new() { Height = 260 };
    private readonly CheckBox _enabledBox = new() { Content = "Aktifkan intercept (master switch)", Margin = new Thickness(0, 0, 0, 8) };

    public InterceptRulesWindow(InterceptRuleStore store, Action onSaved)
    {
        _store = store;
        _onSaved = onSaved;
        Title = "Intercept & Breakpoint";
        Width = 680;
        Height = 480;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        _enabledBox.IsChecked = _store.Enabled;
        _enabledBox.Checked += (_, _) => { _store.Enabled = true; SaveAndNotify(); };
        _enabledBox.Unchecked += (_, _) => { _store.Enabled = false; SaveAndNotify(); };
        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(new TextBlock
        {
            Text = "Aturan dicocokkan dengan substring URL (aturan pertama yang cocok menang). Mode Intercept jalan diam-diam; Breakpoint menahan request sampai user memilih. Hanya fetch/XHR yang bisa di-intercept — navigasi, gambar, dan WebSocket tidak.",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 8),
            Opacity = 0.8,
        });
        root.Children.Add(_enabledBox);
        root.Children.Add(_list);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var addBtn = new Button { Content = "＋ Tambah", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        addBtn.Click += (_, _) => { var r = EditRuleDialog(null); if (r != null) { _store.Rules.Add(r); SaveAndNotify(); RefreshList(); } };
        var editBtn = new Button { Content = "Edit", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        editBtn.Click += (_, _) =>
        {
            if (_list.SelectedItem is InterceptRule sel)
            {
                var r = EditRuleDialog(sel);
                if (r != null) { var i = _store.Rules.IndexOf(sel); _store.Rules[i] = r; SaveAndNotify(); RefreshList(); }
            }
        };
        var delBtn = new Button { Content = "Hapus", Padding = new Thickness(12, 4, 12, 4) };
        delBtn.Click += (_, _) =>
        {
            if (_list.SelectedItem is InterceptRule sel) { _store.Rules.Remove(sel); SaveAndNotify(); RefreshList(); }
        };
        row.Children.Add(addBtn);
        row.Children.Add(editBtn);
        row.Children.Add(delBtn);
        root.Children.Add(row);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.Content = root;
        Content = scroll;
        RefreshList();
    }

    private void RefreshList()
    {
        _list.Items.Clear();
        foreach (var r in _store.Rules)
        {
            _list.Items.Add(r);
        }
        _list.DisplayMemberPath = null;
        _list.ItemTemplate = null;
    }

    private void SaveAndNotify()
    {
        _store.Save();
        _onSaved();
    }

    /// <summary>Dialog tambah/edit satu aturan. null = batal.</summary>
    private InterceptRule? EditRuleDialog(InterceptRule? existing)
    {
        var dialog = new Window
        {
            Title = existing == null ? "Tambah aturan" : "Edit aturan",
            Width = 480,
            Height = 430,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
        };
        var nameBox = new TextBox { Text = existing?.Name ?? "" };
        var matchBox = new TextBox { Text = existing?.Match ?? "" };
        var modeBox = new ComboBox { ItemsSource = new[] { "Intercept", "Breakpoint" }, SelectedIndex = existing?.Mode == InterceptMode.Breakpoint ? 1 : 0 };
        var actionBox = new ComboBox
        {
            ItemsSource = new[] { "Blokir request", "Ganti URL", "Set header", "Ganti body", "Ganti respons" },
            SelectedIndex = existing?.Action switch
            {
                InterceptAction.ReplaceUrl => 1,
                InterceptAction.SetHeader => 2,
                InterceptAction.ReplaceBody => 3,
                InterceptAction.ReplaceResponse => 4,
                _ => 0,
            },
        };
        var valueBox = new TextBox { Text = existing?.Value ?? "", AcceptsReturn = true, Height = 70 };
        var headerBox = new TextBox { Text = existing?.Header ?? "" };
        var enabledBox = new CheckBox { Content = "Aktif", IsChecked = existing?.Enabled ?? true };
        InterceptRule? result = null;
        var root = new StackPanel { Margin = new Thickness(12) };
        void AddField(string label, Control control)
        {
            root.Children.Add(new TextBlock { Text = label });
            control.Margin = new Thickness(0, 2, 0, 8);
            root.Children.Add(control);
        }
        AddField("Nama:", nameBox);
        AddField("Match (substring URL):", matchBox);
        AddField("Mode:", modeBox);
        AddField("Aksi:", actionBox);
        AddField("Nilai (URL pengganti / nilai header / body / respons):", valueBox);
        AddField("Nama header (hanya untuk aksi Set header):", headerBox);
        root.Children.Add(enabledBox);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 12, 0, 0) };
        var okBtn = new Button { Content = "Simpan", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        okBtn.Click += (_, _) =>
        {
            if (string.IsNullOrWhiteSpace(matchBox.Text)) { MessageBox.Show("Match tidak boleh kosong.", "Intercept", MessageBoxButton.OK, MessageBoxImage.Warning); return; }
            result = new InterceptRule
            {
                Id = existing?.Id ?? Guid.NewGuid().ToString("N")[..8],
                Name = nameBox.Text.Trim().Length > 0 ? nameBox.Text.Trim() : matchBox.Text.Trim(),
                Match = matchBox.Text.Trim(),
                Mode = modeBox.SelectedIndex == 1 ? InterceptMode.Breakpoint : InterceptMode.Intercept,
                Action = actionBox.SelectedIndex switch
                {
                    1 => InterceptAction.ReplaceUrl,
                    2 => InterceptAction.SetHeader,
                    3 => InterceptAction.ReplaceBody,
                    4 => InterceptAction.ReplaceResponse,
                    _ => InterceptAction.Block,
                },
                Value = valueBox.Text,
                Header = headerBox.Text.Trim(),
                Enabled = enabledBox.IsChecked == true,
            };
            dialog.Close();
        };
        var cancelBtn = new Button { Content = "Batal", Padding = new Thickness(12, 4, 12, 4) };
        cancelBtn.Click += (_, _) => dialog.Close();
        row.Children.Add(okBtn);
        row.Children.Add(cancelBtn);
        root.Children.Add(row);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.Content = root;
        dialog.Content = scroll;
        dialog.ShowDialog();
        return result;
    }
}
