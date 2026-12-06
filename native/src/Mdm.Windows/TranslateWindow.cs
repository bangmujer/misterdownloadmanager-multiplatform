using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Terjemah halaman in-place (Batch F v0.7.0, port iOS v1.2.0):
/// pilih bahasa target → terjemahkan teks halaman tanpa reload;
/// "Tampilkan asli" mengembalikan teks asli (tanpa reload).
/// Logika eval + HTTP ada di MainWindow (TranslateActiveTabAsync /
/// RestoreActiveTabAsync); window ini hanya UI.
/// </summary>
public sealed class TranslateWindow : Window
{
    private readonly Func<string, Task<string>> _translate;
    private readonly Func<Task<string>> _restore;
    private readonly ComboBox _langBox;
    private readonly TextBlock _status;

    public TranslateWindow(Func<string, Task<string>> translate, Func<Task<string>> restore,
        string currentLang)
    {
        _translate = translate;
        _restore = restore;
        Title = "Terjemahkan halaman";
        Width = 420;
        Height = 260;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ResizeMode = ResizeMode.NoResize;

        var root = new StackPanel { Margin = new Thickness(16) };
        root.Children.Add(new TextBlock
        {
            Text = "Terjemahkan halaman ini (in-place — teks asli tersimpan di halaman, tanpa reload).",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 0, 0, 12),
        });

        _langBox = new ComboBox { Margin = new Thickness(0, 0, 0, 12) };
        foreach (var lang in PageTranslate.Languages)
            _langBox.Items.Add($"{lang.Name} ({lang.Code})");
        var currentIdx = Array.FindIndex(PageTranslate.Languages, l => l.Code == currentLang);
        _langBox.SelectedIndex = currentIdx >= 0 ? currentIdx : 0;
        root.Children.Add(_langBox);

        var btnRow = new StackPanel { Orientation = Orientation.Horizontal };
        _status = new TextBlock
        {
            Text = "",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 12, 0, 0),
        };
        var translateBtn = new Button
        {
            Content = "Terjemahkan",
            Padding = new Thickness(16, 6, 16, 6),
            Margin = new Thickness(0, 0, 8, 0),
        };
        translateBtn.Click += async (_, _) =>
        {
            translateBtn.IsEnabled = false;
            _status.Text = "Menerjemahkan…";
            var lang = PageTranslate.Languages[_langBox.SelectedIndex >= 0 ? _langBox.SelectedIndex : 0];
            _status.Text = await _translate(lang.Code);
            translateBtn.IsEnabled = true;
        };
        var restoreBtn = new Button
        {
            Content = "Tampilkan asli",
            Padding = new Thickness(16, 6, 16, 6),
            Margin = new Thickness(0, 0, 8, 0),
        };
        restoreBtn.Click += async (_, _) =>
        {
            restoreBtn.IsEnabled = false;
            _status.Text = "Mengembalikan teks asli…";
            _status.Text = await _restore();
            restoreBtn.IsEnabled = true;
        };
        var closeBtn = new Button { Content = "Tutup", Padding = new Thickness(16, 6, 16, 6) };
        closeBtn.Click += (_, _) => Close();
        btnRow.Children.Add(translateBtn);
        btnRow.Children.Add(restoreBtn);
        btnRow.Children.Add(closeBtn);
        root.Children.Add(btnRow);

        root.Children.Add(_status);

        root.Children.Add(new TextBlock
        {
            Text = "Endpoint Google Translate (tanpa API key, tidak resmi — bisa diganti). Terjemahan per tab; pindah tab / muat ulang = kembali ke teks asli.",
            TextWrapping = TextWrapping.Wrap,
            Foreground = System.Windows.Media.Brushes.Gray,
            Margin = new Thickness(0, 12, 0, 0),
        });

        Content = root;
    }
}
