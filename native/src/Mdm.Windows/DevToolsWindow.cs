using System.Windows;
using System.Windows.Controls;
using CefSharp;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// DevTools penuh (Batch C, port iOS DevToolsView): Console + REPL,
/// Elements (tap-to-inspect), Network (daftar + detail + resource),
/// Storage (dump + hapus). Data datang dari devtools-bridge.js lewat
/// channel MdmDevTools → DevToolsStore (per tab aktif).
/// </summary>
public sealed class DevToolsWindow : Window
{
    private readonly Func<BrowserTab?> _getActiveTab;
    private readonly ListBox _consoleList = new();
    private readonly TextBox _replBox = new() { Margin = new Thickness(0, 4, 0, 0), FontFamily = new System.Windows.Media.FontFamily("Consolas") };
    private readonly TextBox _replOut = new() { IsReadOnly = true, AcceptsReturn = true, Height = 80, Margin = new Thickness(0, 4, 0, 0), FontFamily = new System.Windows.Media.FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _inspectInfo = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ListBox _netList = new();
    private readonly TextBox _netDetail = new() { IsReadOnly = true, AcceptsReturn = true, Height = 160, Margin = new Thickness(0, 4, 0, 0), FontFamily = new System.Windows.Media.FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly ListBox _resList = new();
    private readonly TextBox _storageBox = new() { IsReadOnly = true, AcceptsReturn = true, Margin = new Thickness(0, 4, 0, 0), FontFamily = new System.Windows.Media.FontFamily("Consolas"), TextWrapping = TextWrapping.Wrap, VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
    private readonly TextBlock _pageInfoText = new() { TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 8, 0, 0) };

    public DevToolsWindow(Func<BrowserTab?> getActiveTab)
    {
        _getActiveTab = getActiveTab;
        Title = "DevTools";
        Width = 860;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var tabs = new TabControl { Margin = new Thickness(12) };

        // --- Console + REPL ---
        var consolePanel = new StackPanel { Margin = new Thickness(8) };
        consolePanel.Children.Add(new TextBlock { Text = "Console halaman aktif (50 terakhir)", FontWeight = FontWeights.Bold });
        consolePanel.Children.Add(_consoleList);
        var replRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        _replBox.Width = 560;
        replRow.Children.Add(_replBox);
        var runBtn = new Button { Content = "Jalankan", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        runBtn.Click += async (_, _) => await RunReplAsync();
        replRow.Children.Add(runBtn);
        consolePanel.Children.Add(replRow);
        consolePanel.Children.Add(_replOut);
        var clearBtn = new Button { Content = "Bersihkan console", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        clearBtn.Click += (_, _) => { var t = _getActiveTab(); if (t != null) { DevToolsStore.Instance.ClearTab(t.Id.ToString()); Refresh(); } };
        consolePanel.Children.Add(clearBtn);
        tabs.Items.Add(new TabItem { Header = "Console", Content = new ScrollViewer { Content = consolePanel } });

        // --- Elements ---
        var elPanel = new StackPanel { Margin = new Thickness(8) };
        elPanel.Children.Add(new TextBlock { Text = "Tap-to-inspect: arahkan kursor ke elemen, klik untuk melihat detailnya.", TextWrapping = TextWrapping.Wrap, FontWeight = FontWeights.Bold });
        var inspectRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var startBtn = new Button { Content = "Mulai inspect", Padding = new Thickness(16, 4, 16, 4) };
        startBtn.Click += async (_, _) => { await EvalAsync(BrowserScripts.Load("devtools-inspect-start.js")); Status("Mode inspect aktif — klik elemen di halaman."); };
        var stopBtn = new Button { Content = "Berhenti", Padding = new Thickness(16, 4, 16, 4), Margin = new Thickness(8, 0, 0, 0) };
        stopBtn.Click += async (_, _) => { await EvalAsync(BrowserScripts.Load("devtools-inspect-stop.js")); Status("Inspect berhenti."); };
        inspectRow.Children.Add(startBtn);
        inspectRow.Children.Add(stopBtn);
        elPanel.Children.Add(inspectRow);
        elPanel.Children.Add(_inspectInfo);
        tabs.Items.Add(new TabItem { Header = "Elements", Content = new ScrollViewer { Content = elPanel } });

        // --- Network ---
        var netPanel = new StackPanel { Margin = new Thickness(8) };
        netPanel.Children.Add(new TextBlock { Text = "Request fetch/XHR halaman aktif (100 terakhir)", FontWeight = FontWeights.Bold });
        _netList.SelectionChanged += (_, _) => ShowNetDetail();
        netPanel.Children.Add(_netList);
        netPanel.Children.Add(_netDetail);
        var resBtn = new Button { Content = "Muat resource timing", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        resBtn.Click += async (_, _) =>
        {
            var json = await EvalAsync(BrowserScripts.Load("devtools-resources.js"));
            var t = _getActiveTab();
            if (t != null) DevToolsStore.Instance.SetResources(t.Id.ToString(), DevToolsStore.ParseResources(json));
        };
        netPanel.Children.Add(resBtn);
        netPanel.Children.Add(_resList);
        tabs.Items.Add(new TabItem { Header = "Network", Content = new ScrollViewer { Content = netPanel } });

        // --- Storage ---
        var stPanel = new StackPanel { Margin = new Thickness(8) };
        stPanel.Children.Add(new TextBlock { Text = "Cookie + localStorage + sessionStorage halaman aktif", FontWeight = FontWeights.Bold });
        var stRow = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 8, 0, 0) };
        var loadBtn = new Button { Content = "Muat storage", Padding = new Thickness(12, 4, 12, 4) };
        loadBtn.Click += async (_, _) =>
        {
            var json = await EvalAsync(BrowserScripts.Load("devtools-storage.js"));
            var t = _getActiveTab();
            if (t != null) DevToolsStore.Instance.SetStorage(t.Id.ToString(), DevToolsStore.ParseStorage(json));
        };
        var clearStBtn = new Button { Content = "Hapus storage", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(8, 0, 0, 0) };
        clearStBtn.Click += async (_, _) =>
        {
            await EvalAsync("try{localStorage.clear();sessionStorage.clear();}catch(e){} 'dihapus';");
            var t = _getActiveTab();
            if (t != null) DevToolsStore.Instance.SetStorage(t.Id.ToString(), new DevStorageDump("", new Dictionary<string, string>(), new Dictionary<string, string>()));
        };
        stRow.Children.Add(loadBtn);
        stRow.Children.Add(clearStBtn);
        stPanel.Children.Add(stRow);
        stPanel.Children.Add(_storageBox);
        stPanel.Children.Add(_pageInfoText);
        var infoBtn = new Button { Content = "Muat info halaman", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
        infoBtn.Click += async (_, _) =>
        {
            var json = await EvalAsync(BrowserScripts.Load("devtools-pageinfo.js"));
            var t = _getActiveTab();
            if (t != null) DevToolsStore.Instance.SetPageInfo(t.Id.ToString(), json);
        };
        stPanel.Children.Add(infoBtn);
        tabs.Items.Add(new TabItem { Header = "Storage", Content = new ScrollViewer { Content = stPanel } });

        Content = tabs;
        DevToolsStore.Instance.Changed += OnStoreChanged;
        Closed += (_, _) => DevToolsStore.Instance.Changed -= OnStoreChanged;
        Refresh();
    }

    private void OnStoreChanged(string tabId)
    {
        var t = _getActiveTab();
        if (t == null || t.Id.ToString() != tabId) return;
        Dispatcher.Invoke(Refresh);
    }

    private void Status(string text) => _replOut.Text = text;

    private async Task<string> EvalAsync(string script)
    {
        var t = _getActiveTab();
        if (t == null) return "";
        var resp = await t.Browser.GetMainFrame().EvaluateScriptAsync(script);
        return resp.Success ? resp.Result?.ToString() ?? "" : "Error: " + resp.Message;
    }

    private async Task RunReplAsync()
    {
        var code = _replBox.Text;
        if (string.IsNullOrWhiteSpace(code)) return;
        // Bungkus seperti alat agen run_javascript (iOS): hasil di-stringify, cap 8000.
        var wrapped = "(function(){ try { var r = eval(" + System.Text.Json.JsonSerializer.Serialize(code) + "); " +
            "if (r === undefined) return 'undefined'; if (typeof r === 'function') return '[function ' + (r.name||'') + ']'; " +
            "try { return JSON.stringify(r); } catch(e) { return String(r); } } catch(e) { return 'Error: ' + e.message; } })()";
        var result = await EvalAsync(wrapped);
        _replOut.Text = result.Length > 8000 ? result[..8000] + "\n…(dipotong)" : result;
    }

    private void Refresh()
    {
        var t = _getActiveTab();
        if (t == null) return;
        var tabId = t.Id.ToString();
        var store = DevToolsStore.Instance;
        _consoleList.Items.Clear();
        foreach (var e in DevToolsLog.Recent(tabId))
            _consoleList.Items.Add($"[{e.Time:HH:mm:ss}] [{e.Level}] {e.Text}");
        var el = store.Inspected(tabId);
        _inspectInfo.Text = el == null
            ? "Belum ada elemen yang dipilih."
            : $"<{el.Tag}> id=\"{el.Id}\" class=\"{el.Classes}\"\n{el.Rect}\nTeks: {el.Text}\n" +
              $"Style: {string.Join(", ", el.Style.Select(kv => $"{kv.Key}: {kv.Value}"))}\nHTML: {el.Html}";
        _netList.Items.Clear();
        foreach (var n in store.Network(tabId))
            _netList.Items.Add($"{n.Method} {n.Status} {n.Url} ({n.DurationMs} ms)");
        _resList.Items.Clear();
        foreach (var r in store.Resources(tabId))
            _resList.Items.Add($"{r.Type} {r.Name} ({r.Duration} ms, {r.Size} B)");
        var dump = store.Storage(tabId);
        _storageBox.Text = dump == null
            ? "Belum dimuat — klik \"Muat storage\"."
            : "Cookie: " + dump.Cookie + "\n\nlocalStorage:\n" +
              string.Join("\n", dump.Local.Select(kv => $"{kv.Key} = {kv.Value}")) +
              "\n\nsessionStorage:\n" + string.Join("\n", dump.Session.Select(kv => $"{kv.Key} = {kv.Value}"));
        _pageInfoText.Text = store.PageInfo(tabId) is { } info ? "Info halaman: " + info : "";
    }

    private void ShowNetDetail()
    {
        var t = _getActiveTab();
        if (t == null || _netList.SelectedIndex < 0) return;
        var n = DevToolsStore.Instance.Network(t.Id.ToString())[_netList.SelectedIndex];
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{n.Method} {n.Url}");
        sb.AppendLine($"Status: {n.Status} • {n.DurationMs} ms • {n.MimeType}");
        sb.AppendLine("Request headers:");
        foreach (var kv in n.RequestHeaders) sb.AppendLine($"  {kv.Key}: {kv.Value}");
        if (n.RequestBody.Length > 0) sb.AppendLine("Request body:\n" + n.RequestBody[..Math.Min(n.RequestBody.Length, 4000)]);
        sb.AppendLine("Response headers:");
        foreach (var kv in n.ResponseHeaders) sb.AppendLine($"  {kv.Key}: {kv.Value}");
        if (n.ResponseBody.Length > 0) sb.AppendLine("Response body:\n" + n.ResponseBody[..Math.Min(n.ResponseBody.Length, 8000)]);
        _netDetail.Text = sb.ToString();
    }
}
