using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>Halaman awal native (v0.7.0, port iOS StartPageView + ReadingListView).</summary>
public partial class MainWindow : Window
{
    private bool _editingFavorites;
    private bool _showAllFavorites;

    /// <summary>Bangun ulang isi halaman awal dari bookmark + riwayat + daftar bacaan.</summary>
    private void BuildStartPage()
    {
        StartPageContent.Children.Clear();
        var settings = MdmSettings.Load();
        var history = BrowserHistoryStore.Load();
        var reading = ReadingListStore.Load();

        // --- Baris cari: kolom teks + mesin pencari + suara ---
        var searchRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 16) };
        var searchBox = new TextBox
        {
            MinWidth = 360,
            VerticalContentAlignment = VerticalAlignment.Center,
            ToolTip = "Cari dengan " + settings.SearchEngine + "…",
        };
        searchBox.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) StartPageSearch(searchBox.Text);
        };
        searchRow.Children.Add(searchBox);
        var engineBox = new ComboBox { Margin = new Thickness(8, 0, 0, 0), Width = 130 };
        foreach (var engine in SearchEngine.All) engineBox.Items.Add(engine);
        engineBox.SelectedItem = settings.SearchEngine;
        engineBox.SelectionChanged += (_, _) =>
        {
            var s = MdmSettings.Load();
            s.SearchEngine = engineBox.SelectedItem?.ToString() ?? "Google";
            s.Save();
            searchBox.ToolTip = "Cari dengan " + s.SearchEngine + "…";
        };
        searchRow.Children.Add(engineBox);
        var voiceBtn = new Button { Content = "🎙", Width = 36, Margin = new Thickness(8, 0, 0, 0), ToolTip = "Cari dengan suara" };
        voiceBtn.Click += async (_, _) => await StartPageVoiceSearchAsync(voiceBtn, searchBox);
        searchRow.Children.Add(voiceBtn);
        StartPageContent.Children.Add(searchRow);

        foreach (var section in settings.StartPageSections)
        {
            if (!section.Visible) continue;
            switch (section.Id)
            {
                case "favorites": BuildFavoritesSection(settings); break;
                case "privacy": BuildPrivacySection(settings, history); break;
                case "reading": BuildReadingSection(reading); break;
                case "recent": BuildHistorySection("Terakhir Dikunjungi", StartPageData.RecentItems(history), e => StartPageData.RelativeDayString(e.Date)); break;
                case "frequent":
                    var freq = StartPageData.FrequentItems(history);
                    BuildHistorySection("Sering Dikunjungi", freq.Select(x => x.Entry).ToList(), e => $"{freq.First(x => x.Entry.Id == e.Id).Count} kunjungan");
                    break;
                case "recommended": BuildRecommendedSection(); break;
            }
        }

        var hint = new TextBlock
        {
            Text = "Seksi halaman awal diatur di Tools → Browser.",
            Foreground = Brushes.Gray,
            Margin = new Thickness(0, 16, 0, 0),
        };
        StartPageContent.Children.Add(hint);
    }

    private void StartPageSearch(string query)
    {
        var url = SearchEngine.ResolveAddressInput(query, MdmSettings.Load().SearchEngine);
        if (url == null || _activeTab == null) return;
        _activeTab.IsStartPage = false;
        StartPagePanel.Visibility = Visibility.Collapsed;
        _activeTab.Browser.Load(url);
    }

    private async Task StartPageVoiceSearchAsync(Button voiceBtn, TextBox searchBox)
    {
        if (_voiceInput.IsRecording)
        {
            voiceBtn.Content = "🎙";
            StatusText.Text = "Mentranskrip rekaman…";
            var whisper = new WhisperClient(_aiSettings);
            var (text, error) = await _voiceInput.StopAndTranscribeAsync(whisper);
            if (error != null) { StatusText.Text = "Cari suara gagal: " + error; return; }
            if (!string.IsNullOrWhiteSpace(text)) { searchBox.Text = text; StartPageSearch(text); }
            return;
        }
        if (!new AiClient(_aiSettings).Configured)
        {
            StatusText.Text = "Isi base URL + kunci API dulu (tab AI → Pengaturan) — cari suara memakai provider yang sama.";
            return;
        }
        var (ok, startError) = await _voiceInput.StartRecordingAsync();
        if (!ok) { StatusText.Text = "Cari suara gagal: " + startError; return; }
        voiceBtn.Content = "⏹";
        StatusText.Text = "Merekam… ketuk ⏹ untuk berhenti dan mencari.";
    }

    private void BuildFavoritesSection(MdmSettings settings)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock { Text = "Situs Favorit", FontSize = 16, FontWeight = FontWeights.SemiBold });
        var editBtn = new Button { Content = _editingFavorites ? "Selesai" : "Edit", Margin = new Thickness(16, 0, 0, 0) };
        editBtn.Click += (_, _) => { _editingFavorites = !_editingFavorites; BuildStartPage(); };
        header.Children.Add(editBtn);
        StartPageContent.Children.Add(header);

        var visible = _showAllFavorites ? settings.Bookmarks : settings.Bookmarks.Take(8).ToList();
        var grid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 0, 0, 8) };
        foreach (var mark in visible)
        {
            var host = StartPageData.HostOf(mark.Url) ?? "";
            var tile = new Button { Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8) };
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
            stack.Children.Add(FaviconImage(host, 54));
            stack.Children.Add(new TextBlock
            {
                Text = mark.Title,
                HorizontalAlignment = HorizontalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxWidth = 110,
            });
            var m = mark;
            tile.Content = stack;
            tile.Click += (_, _) =>
            {
                if (_editingFavorites) return;
                StartPageSearch(m.Url);
            };
            if (_editingFavorites)
            {
                tile.ContextMenu = new ContextMenu();
                var del = new MenuItem { Header = "Hapus favorit" };
                del.Click += (_, _) =>
                {
                    var s = MdmSettings.Load();
                    s.Bookmarks.RemoveAll(b => b.Id == m.Id);
                    s.Save();
                    BuildStartPage();
                };
                tile.ContextMenu.Items.Add(del);
            }
            grid.Children.Add(tile);
        }
        var addTile = new Button { Content = "＋ Tambah", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(8) };
        addTile.Click += (_, _) => ShowAddBookmarkDialog();
        grid.Children.Add(addTile);
        StartPageContent.Children.Add(grid);
        if (settings.Bookmarks.Count > 8)
        {
            var moreBtn = new Button
            {
                Content = _showAllFavorites ? "Lebih Sedikit" : $"Lihat Semua ({settings.Bookmarks.Count})",
                HorizontalAlignment = HorizontalAlignment.Left,
                Margin = new Thickness(0, 0, 0, 16),
            };
            moreBtn.Click += (_, _) => { _showAllFavorites = !_showAllFavorites; BuildStartPage(); };
            StartPageContent.Children.Add(moreBtn);
        }
    }

    private void BuildPrivacySection(MdmSettings settings, List<BrowserHistoryEntry> history)
    {
        var hosts = StartPageData.DistinctHostsLast7Days(history);
        var adBlockOn = settings.IsBuiltinEnabled("adblock.js");
        var text = adBlockOn
            ? $"AdBlock aktif — iklan disembunyikan di halaman (permintaan iklan tetap dimuat di latar). Dalam tujuh hari terakhir kamu mengunjungi {hosts} situs web."
            : $"Dalam tujuh hari terakhir kamu mengunjungi {hosts} situs web. AdBlock nonaktif — nyalakan untuk menyembunyikan iklan.";
        var card = new Border
        {
            BorderBrush = Brushes.Gray,
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(12),
            Padding = new Thickness(16),
            Margin = new Thickness(0, 0, 0, 16),
            Child = new TextBlock { Text = "🛡 " + text, TextWrapping = TextWrapping.Wrap },
        };
        StartPageContent.Children.Add(card);
    }

    private void BuildReadingSection(List<ReadingListItem> reading)
    {
        var header = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 8) };
        header.Children.Add(new TextBlock { Text = "Daftar Bacaan", FontSize = 16, FontWeight = FontWeights.SemiBold });
        var allBtn = new Button { Content = "Lihat semua", Margin = new Thickness(16, 0, 0, 0) };
        allBtn.Click += (_, _) => ShowReadingListDialog();
        header.Children.Add(allBtn);
        StartPageContent.Children.Add(header);
        if (reading.Count == 0)
        {
            StartPageContent.Children.Add(new TextBlock { Text = "Belum ada — simpan halaman lewat tombol 📖 di address bar.", Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 16) });
            return;
        }
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        foreach (var item in reading.Take(4))
        {
            panel.Children.Add(ReadingRow(item));
        }
        StartPageContent.Children.Add(panel);
    }

    private Button ReadingRow(ReadingListItem item)
    {
        var host = StartPageData.HostOf(item.Url) ?? item.Url;
        var row = new Button { HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 2) };
        var stack = new StackPanel { Orientation = Orientation.Horizontal };
        stack.Children.Add(FaviconImage(host, 28));
        var texts = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
        texts.Children.Add(new TextBlock
        {
            Text = string.IsNullOrEmpty(item.Title) ? item.Url : item.Title,
            Foreground = item.Read ? Brushes.Gray : Brushes.Black,
            TextTrimming = TextTrimming.CharacterEllipsis,
            MaxWidth = 480,
        });
        texts.Children.Add(new TextBlock { Text = host, Foreground = Brushes.Gray, FontSize = 11 });
        stack.Children.Add(texts);
        row.Content = stack;
        var it = item;
        row.Click += (_, _) =>
        {
            ReadingListStore.MarkRead(it.Id, true);
            StartPageSearch(it.Url);
        };
        return row;
    }

    private void BuildHistorySection(string title, List<BrowserHistoryEntry> items, Func<BrowserHistoryEntry, string> footnote)
    {
        StartPageContent.Children.Add(new TextBlock { Text = title, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        if (items.Count == 0)
        {
            StartPageContent.Children.Add(new TextBlock { Text = "Belum ada riwayat.", Foreground = Brushes.Gray, Margin = new Thickness(0, 0, 0, 16) });
            return;
        }
        var grid = new UniformGrid { Columns = 2, Margin = new Thickness(0, 0, 0, 16) };
        foreach (var entry in items)
        {
            var host = StartPageData.HostOf(entry.Url) ?? entry.Url;
            var card = new Button { Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12), HorizontalContentAlignment = HorizontalAlignment.Left };
            var stack = new StackPanel();
            stack.Children.Add(FaviconImage(host, 44));
            stack.Children.Add(new TextBlock { Text = string.IsNullOrEmpty(entry.Title) ? host : entry.Title, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 300 });
            stack.Children.Add(new TextBlock { Text = host, Foreground = Brushes.Gray });
            stack.Children.Add(new TextBlock { Text = footnote(entry), Foreground = Brushes.Gray });
            card.Content = stack;
            var e = entry;
            card.Click += (_, _) => StartPageSearch(e.Url);
            grid.Children.Add(card);
        }
        StartPageContent.Children.Add(grid);
    }

    private void BuildRecommendedSection()
    {
        StartPageContent.Children.Add(new TextBlock { Text = "Rekomendasi", FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) });
        var panel = new StackPanel { Margin = new Thickness(0, 0, 0, 16) };
        foreach (var (title, host, url) in StartPageData.RecommendedSites)
        {
            var row = new Button { HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 6, 8, 6), Margin = new Thickness(0, 0, 0, 2) };
            var stack = new StackPanel { Orientation = Orientation.Horizontal };
            stack.Children.Add(FaviconImage(host, 28));
            var texts = new StackPanel { Margin = new Thickness(8, 0, 0, 0) };
            texts.Children.Add(new TextBlock { Text = title });
            texts.Children.Add(new TextBlock { Text = host, Foreground = Brushes.Gray, FontSize = 11 });
            stack.Children.Add(texts);
            row.Content = stack;
            var u = url;
            row.Click += (_, _) => StartPageSearch(u);
            panel.Children.Add(row);
        }
        StartPageContent.Children.Add(panel);
    }

    /// <summary>Ikon favicon via layanan Google s2 (port iOS FaviconView); gagal muat = globe.</summary>
    private static UIElement FaviconImage(string host, int size)
    {
        var grid = new Grid { Width = size, Height = size };
        grid.Children.Add(new TextBlock { Text = "🌐", FontSize = size * 0.6, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center });
        if (!string.IsNullOrEmpty(host))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.UriSource = new Uri(StartPageData.FaviconUrl(host));
                bmp.DecodePixelWidth = size;
                bmp.EndInit();
                grid.Children.Add(new Image { Source = bmp, Width = size, Height = size });
            }
            catch { }
        }
        return grid;
    }

    private void ShowAddBookmarkDialog()
    {
        var win = new Window
        {
            Title = "Tambah favorit",
            Width = 420,
            Height = 220,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
            Content = new StackPanel { Margin = new Thickness(16) },
        };
        var panel = (StackPanel)win.Content;
        panel.Children.Add(new TextBlock { Text = "Judul:" });
        var titleBox = new TextBox { Margin = new Thickness(0, 4, 0, 8) };
        panel.Children.Add(titleBox);
        panel.Children.Add(new TextBlock { Text = "URL:" });
        var urlBox = new TextBox { Margin = new Thickness(0, 4, 0, 12), Text = _activeTab?.IsStartPage == true ? "" : (_activeTab?.Browser.Address ?? "") };
        panel.Children.Add(urlBox);
        var saveBtn = new Button { Content = "Simpan", Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Left };
        saveBtn.Click += (_, _) =>
        {
            var url = urlBox.Text.Trim();
            if (url.Length == 0) return;
            if (!url.StartsWith("http", StringComparison.OrdinalIgnoreCase)) url = "https://" + url;
            var s = MdmSettings.Load();
            if (s.Bookmarks.Any(b => b.Url == url)) { StatusText.Text = "Sudah ada di favorit."; win.Close(); return; }
            s.Bookmarks.Add(new Bookmark(Guid.NewGuid().ToString(), string.IsNullOrWhiteSpace(titleBox.Text) ? url : titleBox.Text.Trim(), url));
            s.Save();
            win.Close();
            BuildStartPage();
        };
        panel.Children.Add(saveBtn);
        win.ShowDialog();
    }

    // --- Daftar bacaan (dialog penuh, port iOS ReadingListView) ---
    private void ReadingList_Click(object sender, RoutedEventArgs e) => ShowReadingListDialog();

    private void ShowReadingListDialog()
    {
        var win = new Window
        {
            Title = "Daftar Bacaan",
            Width = 560,
            Height = 480,
            WindowStartupLocation = WindowStartupLocation.CenterOwner,
            Owner = this,
        };
        var root = new Grid();
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        win.Content = root;
        var top = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 12, 16, 0) };
        var addBtn = new Button { Content = "＋ Simpan halaman ini", Padding = new Thickness(12, 4, 12, 4) };
        addBtn.Click += (_, _) =>
        {
            var url = _activeTab?.Browser.Address;
            if (string.IsNullOrWhiteSpace(url) || _activeTab?.IsStartPage == true)
            {
                StatusText.Text = "Buka dulu halaman web untuk disimpan ke daftar bacaan.";
                return;
            }
            if (ReadingListStore.Add(_activeTab!.Title, url)) { StatusText.Text = "Disimpan ke daftar bacaan."; RefreshReadingDialog(win); }
            else StatusText.Text = "Sudah ada di daftar bacaan.";
        };
        top.Children.Add(addBtn);
        var clearBtn = new Button { Content = "Hapus yang sudah dibaca", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(12, 4, 12, 4) };
        clearBtn.Click += (_, _) => { ReadingListStore.ClearRead(); RefreshReadingDialog(win); };
        top.Children.Add(clearBtn);
        root.Children.Add(top);
        var scroll = new ScrollViewer { Margin = new Thickness(16, 12, 16, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        Grid.SetRow(scroll, 1);
        var list = new StackPanel();
        scroll.Content = list;
        root.Children.Add(scroll);
        var closeBtn = new Button { Content = "Tutup", Margin = new Thickness(16, 12, 16, 12), Padding = new Thickness(16, 4, 16, 4), HorizontalAlignment = HorizontalAlignment.Right };
        closeBtn.Click += (_, _) => win.Close();
        Grid.SetRow(closeBtn, 2);
        root.Children.Add(closeBtn);
        win.Tag = list;
        RefreshReadingDialog(win);
        win.ShowDialog();
        if (_activeTab?.IsStartPage == true) BuildStartPage();
    }

    private void RefreshReadingDialog(Window win)
    {
        if (win.Tag is not StackPanel list) return;
        list.Children.Clear();
        var items = ReadingListStore.Load().OrderByDescending(i => i.Date).ToList();
        if (items.Count == 0)
        {
            list.Children.Add(new TextBlock { Text = "Daftar bacaan kosong.", Foreground = Brushes.Gray });
            return;
        }
        foreach (var item in items)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 4) };
            var openBtn = new Button { Content = (string.IsNullOrEmpty(item.Title) ? item.Url : item.Title) + (item.Read ? " ✓" : ""), HorizontalAlignment = HorizontalAlignment.Left, MaxWidth = 360 };
            var it = item;
            openBtn.Click += (_, _) =>
            {
                ReadingListStore.MarkRead(it.Id, true);
                win.Close();
                StartPageSearch(it.Url);
            };
            row.Children.Add(openBtn);
            var readBtn = new Button { Content = item.Read ? "Belum dibaca" : "Sudah dibaca", Margin = new Thickness(8, 0, 0, 0) };
            readBtn.Click += (_, _) => { ReadingListStore.MarkRead(it.Id, !it.Read); RefreshReadingDialog(win); };
            row.Children.Add(readBtn);
            var delBtn = new Button { Content = "🗑", Margin = new Thickness(8, 0, 0, 0) };
            delBtn.Click += (_, _) => { ReadingListStore.Remove(it.Id); RefreshReadingDialog(win); };
            row.Children.Add(delBtn);
            list.Children.Add(row);
        }
    }
}
