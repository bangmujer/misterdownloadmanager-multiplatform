using System.Windows;
using System.Windows.Controls;
using CefSharp;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Fitur browser v0.6.0 (port iOS): grup tab, reader mode, terjemah halaman,
/// cari di halaman (Ctrl+F), pengaturan per situs.
/// </summary>
public partial class MainWindow : Window
{
    private const string DefaultDesktopUa =
        "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36";
    private const string DefaultMobileUa =
        "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36";

    private string _findText = "";

    // --- Grup tab ---

    private void ShowNewGroupDialog(BrowserTab? tab)
    {
        var settings = MdmSettings.Load();
        var win = new Window
        {
            Title = "Grup tab baru",
            Width = 360,
            Height = 200,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new StackPanel { Margin = new Thickness(16) },
        };
        var panel = (StackPanel)win.Content;
        panel.Children.Add(new TextBlock { Text = "Nama grup:" });
        var nameBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = "Grup " + (settings.TabGroups.Count + 1) };
        panel.Children.Add(nameBox);
        panel.Children.Add(new TextBlock { Text = "Warna:" });
        var colorBox = new ComboBox { Margin = new Thickness(0, 4, 0, 12) };
        foreach (var c in TabGroupColors.Palette) colorBox.Items.Add(c);
        colorBox.SelectedIndex = settings.TabGroups.Count % TabGroupColors.Palette.Length;
        panel.Children.Add(colorBox);
        var saveBtn = new Button { Content = "Buat grup", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left };
        saveBtn.Click += (_, _) =>
        {
            var g = new TabGroup { Name = string.IsNullOrWhiteSpace(nameBox.Text) ? "Grup" : nameBox.Text.Trim(), Color = (colorBox.SelectedItem as string) ?? TabGroupColors.Palette[0] };
            settings.TabGroups.Add(g);
            settings.Save();
            if (tab != null) tab.GroupId = g.Id;
            win.Close();
            RefreshTabStrip();
        };
        panel.Children.Add(saveBtn);
        win.ShowDialog();
    }

    private void ShowManageGroupsDialog()
    {
        var settings = MdmSettings.Load();
        var win = new Window
        {
            Title = "Kelola grup tab",
            Width = 420,
            Height = 400,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new StackPanel { Margin = new Thickness(16) },
        };
        var panel = (StackPanel)win.Content;
        foreach (var g in settings.TabGroups.ToList())
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
            var nameBox = new TextBox { Width = 220, Text = g.Name };
            nameBox.TextChanged += (_, _) => { g.Name = nameBox.Text; settings.Save(); RefreshTabStrip(); };
            row.Children.Add(nameBox);
            var delBtn = new Button { Content = "Hapus", Margin = new Thickness(8, 0, 0, 0) };
            delBtn.Click += (_, _) =>
            {
                settings.TabGroups.Remove(g);
                foreach (var t in _tabs) if (t.GroupId == g.Id) t.GroupId = null;
                settings.Save();
                win.Close();
                RefreshTabStrip();
            };
            row.Children.Add(delBtn);
            panel.Children.Add(row);
        }
        if (settings.TabGroups.Count == 0)
            panel.Children.Add(new TextBlock { Text = "Belum ada grup. Klik kanan tab → Grup baru…", Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap });
        var closeBtn = new Button { Content = "Tutup", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left };
        closeBtn.Click += (_, _) => win.Close();
        panel.Children.Add(closeBtn);
        win.ShowDialog();
    }

    // --- Reader mode ---

    private async void ReaderMode_Click(object sender, RoutedEventArgs e)
    {
        var url = _activeTab?.Browser.Address;
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http"))
        {
            StatusText.Text = "Buka dulu halaman web untuk mode baca.";
            return;
        }
        StatusText.Text = "Mengekstrak artikel…";
        try
        {
            var script = BrowserScripts.Load(ReaderMode.ScriptFile);
            var response = await ActiveBrowser.EvaluateScriptAsync(script);
            var article = response.Success ? ReaderMode.ParseResult(response.Result as string) : null;
            if (article == null)
            {
                StatusText.Text = "Tidak ada artikel yang bisa diekstrak dari halaman ini.";
                return;
            }
            ShowArticle(article);
            StatusText.Text = $"Mode baca: {article.WordCount} kata.";
        }
        catch (Exception ex)
        {
            StatusText.Text = "Mode baca gagal: " + ex.Message;
        }
    }

    private void ShowArticle(ReaderMode.Article article)
    {
        var win = new Window
        {
            Title = string.IsNullOrWhiteSpace(article.Title) ? "Mode baca" : article.Title,
            Width = 720,
            Height = 600,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new ScrollViewer
            {
                Content = new StackPanel
                {
                    Margin = new Thickness(24),
                    Children =
                    {
                        new TextBlock { Text = article.Title, FontSize = 22, FontWeight = FontWeights.Bold, TextWrapping = TextWrapping.Wrap },
                        new TextBlock { Text = $"{article.WordCount} kata", Foreground = System.Windows.Media.Brushes.Gray, Margin = new Thickness(0, 4, 0, 16) },
                        new TextBlock { Text = article.Text, FontSize = 15, TextWrapping = TextWrapping.Wrap, LineHeight = 24 },
                    },
                },
            },
        };
        win.Show();
    }

    // --- Terjemah halaman in-place (Batch F v0.7.0, port iOS v1.2.0) ---

    private void Translate_Click(object sender, RoutedEventArgs e)
    {
        var url = _activeTab?.Browser.Address;
        if (string.IsNullOrWhiteSpace(url) || !url.StartsWith("http"))
        {
            StatusText.Text = "Buka dulu halaman web untuk diterjemahkan.";
            return;
        }
        var win = new TranslateWindow(TranslateActiveTabAsync, RestoreActiveTabAsync,
            MdmSettings.Load().TranslateTargetLang);
        win.Owner = this;
        win.ShowDialog();
    }

    /// <summary>Terjemahkan tab aktif in-place; kembalikan pesan status untuk dialog.</summary>
    private async Task<string> TranslateActiveTabAsync(string target)
    {
        var tab = _activeTab;
        if (tab == null) return "Tidak ada tab aktif.";
        try
        {
            var resp = await tab.Browser.GetMainFrame()
                .EvaluateScriptAsync("JSON.stringify(" + PageTranslate.CollectScript + ")");
            if (!resp.Success) return "Evaluasi gagal: " + (resp.Message ?? "");
            var json = resp.Result?.ToString() ?? "";
            if (string.IsNullOrEmpty(json) || json == "[]")
                return "Tidak ada teks yang bisa diterjemahkan di halaman ini.";
            var translated = await PageTranslate.TranslateCollectedAsync(json, target);
            var apply = await tab.Browser.GetMainFrame()
                .EvaluateScriptAsync(PageTranslate.ApplyScript(translated));
            if (!apply.Success) return "Gagal menulis terjemahan: " + (apply.Message ?? "");
            var n = 0;
            if (apply.Result != null && !int.TryParse(apply.Result.ToString(), out n)
                && double.TryParse(apply.Result.ToString(), out var d))
                n = (int)d;
            if (n <= 0) return "Halaman berubah saat menerjemahkan, coba lagi.";
            var lang = PageTranslate.Languages.FirstOrDefault(l => l.Code == target);
            var s = MdmSettings.Load();
            s.TranslateTargetLang = target;
            s.Save();
            return $"Diterjemahkan ke {lang?.Name ?? target} ({n} teks).";
        }
        catch (PageTranslate.TranslateException ex) { return ex.Message; }
        catch (Exception ex) { return "Gagal: " + ex.Message; }
    }

    /// <summary>Kembalikan teks asli tab aktif (tanpa reload).</summary>
    private async Task<string> RestoreActiveTabAsync()
    {
        var tab = _activeTab;
        if (tab == null) return "Tidak ada tab aktif.";
        try
        {
            var resp = await tab.Browser.GetMainFrame()
                .EvaluateScriptAsync(PageTranslate.RestoreScript);
            var ok = resp.Success && resp.Result != null
                && bool.TryParse(resp.Result.ToString(), out var b) && b;
            return ok ? "Teks asli ditampilkan kembali."
                : "Halaman berubah saat menerjemahkan, coba lagi.";
        }
        catch (Exception ex) { return "Gagal: " + ex.Message; }
    }

    // --- Pengaturan per situs ---

    private void SiteSettings_Click(object sender, RoutedEventArgs e)
    {
        var url = _activeTab?.Browser.Address;
        var host = SiteSettingsStore.HostOf(url);
        if (string.IsNullOrWhiteSpace(host))
        {
            StatusText.Text = "Buka dulu halaman web untuk mengatur situs ini.";
            return;
        }
        var settings = MdmSettings.Load();
        var setting = SiteSettingsStore.GetForHost(settings.SiteSettings, host);
        var win = new Window
        {
            Title = "Pengaturan situs — " + host,
            Width = 420,
            Height = 440,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new StackPanel { Margin = new Thickness(16) },
        };
        var panel = (StackPanel)win.Content;
        panel.Children.Add(new TextBlock { Text = "Zoom halaman:" });
        var zoomRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 4, 0, 12) };
        var zoomLabel = new TextBlock { VerticalAlignment = VerticalAlignment.Center, Width = 60 };
        var zoomOutBtn = new Button { Content = "−", Width = 36 };
        var zoomInBtn = new Button { Content = "+", Width = 36, Margin = new Thickness(8, 0, 0, 0) };
        var zoomResetBtn = new Button { Content = "Reset 100%", Margin = new Thickness(8, 0, 0, 0) };
        void RefreshZoomLabel()
        {
            var scale = SiteZoom.ZoomScaleFor(host, MdmSettings.Load().SiteZoom);
            zoomLabel.Text = $"{scale * 100:0}%";
        }
        void SetZoom(double scale)
        {
            var s = MdmSettings.Load();
            if (scale == 1.0) s.SiteZoom.Remove(SiteZoom.CleanHost(host));
            else s.SiteZoom[SiteZoom.CleanHost(host)] = scale;
            s.Save();
            RefreshZoomLabel();
            // Zoom diterapkan langsung tanpa muat ulang (ala iOS skipNextReload).
            if (_activeTab != null) ApplyZoom(_activeTab);
        }
        zoomOutBtn.Click += (_, _) => SetZoom(SiteZoom.Adjust(SiteZoom.ZoomScaleFor(host, MdmSettings.Load().SiteZoom), -SiteZoom.Step));
        zoomInBtn.Click += (_, _) => SetZoom(SiteZoom.Adjust(SiteZoom.ZoomScaleFor(host, MdmSettings.Load().SiteZoom), SiteZoom.Step));
        zoomResetBtn.Click += (_, _) => SetZoom(1.0);
        zoomRow.Children.Add(zoomLabel);
        zoomRow.Children.Add(zoomOutBtn);
        zoomRow.Children.Add(zoomInBtn);
        zoomRow.Children.Add(zoomResetBtn);
        panel.Children.Add(zoomRow);
        RefreshZoomLabel();
        panel.Children.Add(new TextBlock { Text = "User-Agent:" });
        var uaBox = new ComboBox { Margin = new Thickness(0, 4, 0, 4) };
        uaBox.Items.Add("Bawaan browser");
        uaBox.Items.Add("Mobile");
        uaBox.Items.Add("Desktop");
        uaBox.Items.Add("Kustom");
        uaBox.SelectedIndex = setting.UserAgent switch
        {
            SiteUserAgent.Mobile => 1,
            SiteUserAgent.Desktop => 2,
            SiteUserAgent.Custom => 3,
            _ => 0,
        };
        panel.Children.Add(uaBox);
        var customBox = new TextBox { Margin = new Thickness(0, 0, 0, 12), Text = setting.CustomUserAgent };
        panel.Children.Add(customBox);
        var imgCheck = new CheckBox { Content = "Muat gambar", IsChecked = setting.ImagesEnabled, Margin = new Thickness(0, 0, 0, 4) };
        panel.Children.Add(imgCheck);
        var jsCheck = new CheckBox { Content = "Aktifkan JavaScript", IsChecked = setting.JavaScriptEnabled, Margin = new Thickness(0, 0, 0, 12) };
        panel.Children.Add(jsCheck);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var saveBtn = new Button { Content = "Simpan & muat ulang", Padding = new Thickness(16, 4, 16, 4) };
        saveBtn.Click += (_, _) =>
        {
            setting.UserAgent = uaBox.SelectedIndex switch
            {
                1 => SiteUserAgent.Mobile,
                2 => SiteUserAgent.Desktop,
                3 => SiteUserAgent.Custom,
                _ => SiteUserAgent.Default,
            };
            setting.CustomUserAgent = customBox.Text.Trim();
            setting.ImagesEnabled = imgCheck.IsChecked == true;
            setting.JavaScriptEnabled = jsCheck.IsChecked == true;
            SiteSettingsStore.SetForHost(settings.SiteSettings, host, setting);
            settings.Save();
            if (_activeTab != null) ApplySiteSettings(_activeTab);
            win.Close();
            ActiveBrowser.Reload();
            StatusText.Text = "Pengaturan situs disimpan.";
        };
        row.Children.Add(saveBtn);
        var resetBtn = new Button { Content = "Reset", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(16, 4, 16, 4) };
        resetBtn.Click += (_, _) =>
        {
            SiteSettingsStore.ResetForHost(settings.SiteSettings, host);
            settings.Save();
            if (_activeTab != null) ApplySiteSettings(_activeTab);
            win.Close();
            ActiveBrowser.Reload();
            StatusText.Text = "Pengaturan situs direset.";
        };
        row.Children.Add(resetBtn);
        panel.Children.Add(row);
        win.ShowDialog();
    }

    /// <summary>Terapkan pengaturan situs untuk tab (dipanggil tiap navigasi + setelah dialog disimpan).</summary>
    private void ApplySiteSettings(BrowserTab tab)
    {
        try
        {
            var host = SiteSettingsStore.HostOf(tab.Browser.Address);
            if (string.IsNullOrWhiteSpace(host)) return;
            var settings = MdmSettings.Load();
            var setting = SiteSettingsStore.GetForHost(settings.SiteSettings, host);
            var rc = tab.Browser.GetBrowserHost()?.RequestContext;
            if (rc == null) return;
            var ua = setting.EffectiveUserAgent(DefaultDesktopUa, DefaultMobileUa, DefaultDesktopUa);
            // Pref CEF: string kosong = kembali ke UA bawaan.
            rc.SetPreference("general.useragent_override", ua ?? "", out _);
            rc.SetPreference("webkit.webprefs.images_enabled", setting.ImagesEnabled, out _);
            rc.SetPreference("webkit.webprefs.javascript_enabled", setting.JavaScriptEnabled, out _);
        }
        catch { }
    }

    // --- Cari di halaman (Ctrl+F) ---
    // CefSharp 156 tidak lagi punya IWebBrowser.Find — pakai DevTools
    // FindInPage (highlight + next/prev) + hitung total via JS (innerText).

    private CefSharp.DevTools.FindInPage.FindInPageClient? _findClient;

    private void Find_Click(object sender, RoutedEventArgs e) => ShowFindBar();

    private void ShowFindBar()
    {
        FindBar.Visibility = Visibility.Visible;
        FindBox.Focus();
        FindBox.SelectAll();
    }

    private async void FindClose_Click(object sender, RoutedEventArgs e)
    {
        FindBar.Visibility = Visibility.Collapsed;
        _findText = "";
        try
        {
            _findClient ??= new CefSharp.DevTools.FindInPage.FindInPageClient(ActiveBrowser.GetDevToolsClient());
            await _findClient.StopAsync();
        }
        catch { }
    }

    private void FindBox_KeyDown(object sender, System.Windows.Input.KeyEventArgs e)
    {
        if (e.Key == System.Windows.Input.Key.Escape) { FindClose_Click(sender, e); e.Handled = true; }
        else if (e.Key == System.Windows.Input.Key.Enter)
        {
            _ = FindNextAsync();
            e.Handled = true;
        }
    }

    private void FindBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        _findText = FindBox.Text;
        if (_findText.Length == 0)
        {
            FindCount.Text = "0 cocok";
            _ = StopFindAsync();
            return;
        }
        _ = FindFirstAsync();
    }

    private void FindNext_Click(object sender, RoutedEventArgs e) => _ = FindNextAsync();
    private void FindPrev_Click(object sender, RoutedEventArgs e) => _ = FindPrevAsync();

    private async Task FindFirstAsync()
    {
        try
        {
            _findClient ??= new CefSharp.DevTools.FindInPage.FindInPageClient(ActiveBrowser.GetDevToolsClient());
            await _findClient.FindFirstAsync(_findText);
            await UpdateFindCountAsync();
        }
        catch { }
    }

    private async Task FindNextAsync()
    {
        if (_findText.Length == 0) return;
        try
        {
            _findClient ??= new CefSharp.DevTools.FindInPage.FindInPageClient(ActiveBrowser.GetDevToolsClient());
            await _findClient.FindNextAsync();
        }
        catch { }
    }

    private async Task FindPrevAsync()
    {
        if (_findText.Length == 0) return;
        try
        {
            _findClient ??= new CefSharp.DevTools.FindInPage.FindInPageClient(ActiveBrowser.GetDevToolsClient());
            await _findClient.FindPrevAsync();
        }
        catch { }
    }

    private async Task StopFindAsync()
    {
        try
        {
            _findClient ??= new CefSharp.DevTools.FindInPage.FindInPageClient(ActiveBrowser.GetDevToolsClient());
            await _findClient.StopAsync();
        }
        catch { }
    }

    private async Task UpdateFindCountAsync()
    {
        try
        {
            var q = System.Text.Json.JsonSerializer.Serialize(_findText);
            var js = "(function(q){var t=document.body?document.body.innerText:'';if(!q||!t)return 0;var n=0,i=0;q=q.toLowerCase();t=t.toLowerCase();while((i=t.indexOf(q,i))!==-1){n++;i+=q.length;}return n;})(" + q + ")";
            var r = await ActiveBrowser.EvaluateScriptAsync(js);
            if (r.Success && r.Result is long count)
                FindCount.Text = count == 0 ? "Tidak ketemu" : $"{count} cocok";
            else
                FindCount.Text = "";
        }
        catch { }
    }
}
