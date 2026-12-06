using Gtk;
using Mdm.Core;

namespace Mdm.Linux;

/// <summary>
/// DevTools penuh (Batch C, port iOS DevToolsView): Console + REPL,
/// Elements (tap-to-inspect), Network (daftar + detail + resource),
/// Storage (dump + hapus). Data dari devtools-bridge.js lewat channel
/// MdmDevTools → DevToolsStore (per tab aktif).
/// </summary>
public sealed class DevToolsDialog : Dialog
{
    private readonly Func<BrowserTab?> _getActiveTab;
    private readonly Func<string, Task<string>> _eval;
    private readonly TextView _consoleView = new() { Editable = false, HeightRequest = 300 };
    private readonly Entry _replEntry = new();
    private readonly TextView _replOut = new() { Editable = false, HeightRequest = 80 };
    private readonly Label _inspectLabel = new() { Halign = Align.Start, Wrap = true };
    private readonly ListBox _netList = new();
    private readonly TextView _netDetail = new() { Editable = false, HeightRequest = 160 };
    private readonly ListBox _resList = new();
    private readonly TextView _storageView = new() { Editable = false, HeightRequest = 240 };
    private readonly Label _pageInfoLabel = new() { Halign = Align.Start, Wrap = true };

    public DevToolsDialog(Window parent, Func<BrowserTab?> getActiveTab, Func<string, Task<string>> eval)
        : base("DevTools", parent, DialogFlags.Modal)
    {
        _getActiveTab = getActiveTab;
        _eval = eval;
        SetDefaultSize(860, 640);
        var content = (Box)ContentArea;
        var notebook = new Notebook();

        // --- Console + REPL ---
        var consoleBox = new Box(Orientation.Vertical, 6) { Margin = 8 };
        consoleBox.PackStart(new Label("Console halaman aktif (50 terakhir)") { Halign = Align.Start }, false, false, 0);
        var consoleScroll = new ScrolledWindow { Vexpand = true };
        consoleScroll.Add(_consoleView);
        consoleBox.PackStart(consoleScroll, true, true, 0);
        var replRow = new Box(Orientation.Horizontal, 8);
        replRow.PackStart(_replEntry, true, true, 0);
        var runBtn = new Button("Jalankan");
        runBtn.Clicked += async (_, _) => await RunReplAsync();
        replRow.PackStart(runBtn, false, false, 0);
        consoleBox.PackStart(replRow, false, false, 0);
        var replScroll = new ScrolledWindow { Vexpand = false };
        replScroll.Add(_replOut);
        consoleBox.PackStart(replScroll, false, false, 0);
        var clearBtn = new Button("Bersihkan console");
        clearBtn.Clicked += (_, _) =>
        {
            var t = _getActiveTab();
            if (t != null) { DevToolsStore.Instance.ClearTab(t.Id.ToString()); Refresh(); }
        };
        consoleBox.PackStart(clearBtn, false, false, 0);
        notebook.AppendPage(consoleBox, new Label("Console"));

        // --- Elements ---
        var elBox = new Box(Orientation.Vertical, 6) { Margin = 8 };
        elBox.PackStart(new Label("Tap-to-inspect: arahkan kursor ke elemen, klik untuk melihat detailnya.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        var inspectRow = new Box(Orientation.Horizontal, 8);
        var startBtn = new Button("Mulai inspect");
        startBtn.Clicked += async (_, _) => { await _eval(BrowserScripts.Load("devtools-inspect-start.js")); _replOut.Buffer.Text = "Mode inspect aktif — klik elemen di halaman."; };
        var stopBtn = new Button("Berhenti");
        stopBtn.Clicked += async (_, _) => { await _eval(BrowserScripts.Load("devtools-inspect-stop.js")); _replOut.Buffer.Text = "Inspect berhenti."; };
        inspectRow.PackStart(startBtn, false, false, 0);
        inspectRow.PackStart(stopBtn, false, false, 0);
        elBox.PackStart(inspectRow, false, false, 0);
        elBox.PackStart(_inspectLabel, false, false, 0);
        notebook.AppendPage(elBox, new Label("Elements"));

        // --- Network ---
        var netBox = new Box(Orientation.Vertical, 6) { Margin = 8 };
        netBox.PackStart(new Label("Request fetch/XHR halaman aktif (100 terakhir)") { Halign = Align.Start }, false, false, 0);
        var netScroll = new ScrolledWindow { Vexpand = true };
        netScroll.Add(_netList);
        netBox.PackStart(netScroll, true, true, 0);
        _netList.RowSelected += (_, e) => ShowNetDetail(e.Row?.Data["entry"] as DevNetworkEntry);
        var netDetailScroll = new ScrolledWindow { Vexpand = false };
        netDetailScroll.Add(_netDetail);
        netBox.PackStart(netDetailScroll, false, false, 0);
        var resBtn = new Button("Muat resource timing");
        resBtn.Clicked += async (_, _) =>
        {
            var json = await _eval(BrowserScripts.Load("devtools-resources.js"));
            var t = _getActiveTab();
            if (t != null) DevToolsStore.Instance.SetResources(t.Id.ToString(), DevToolsStore.ParseResources(json));
        };
        netBox.PackStart(resBtn, false, false, 0);
        var resScroll = new ScrolledWindow { Vexpand = true };
        resScroll.Add(_resList);
        netBox.PackStart(resScroll, true, true, 0);
        notebook.AppendPage(netBox, new Label("Network"));

        // --- Storage ---
        var stBox = new Box(Orientation.Vertical, 6) { Margin = 8 };
        stBox.PackStart(new Label("Cookie + localStorage + sessionStorage halaman aktif") { Halign = Align.Start }, false, false, 0);
        var stRow = new Box(Orientation.Horizontal, 8);
        var loadBtn = new Button("Muat storage");
        loadBtn.Clicked += async (_, _) =>
        {
            var json = await _eval(BrowserScripts.Load("devtools-storage.js"));
            var t = _getActiveTab();
            if (t != null) DevToolsStore.Instance.SetStorage(t.Id.ToString(), DevToolsStore.ParseStorage(json));
        };
        var clearStBtn = new Button("Hapus storage");
        clearStBtn.Clicked += async (_, _) =>
        {
            await _eval("try{localStorage.clear();sessionStorage.clear();}catch(e){} 'dihapus';");
            var t = _getActiveTab();
            if (t != null) DevToolsStore.Instance.SetStorage(t.Id.ToString(), new DevStorageDump("", new Dictionary<string, string>(), new Dictionary<string, string>()));
        };
        stRow.PackStart(loadBtn, false, false, 0);
        stRow.PackStart(clearStBtn, false, false, 0);
        stBox.PackStart(stRow, false, false, 0);
        var stScroll = new ScrolledWindow { Vexpand = true };
        stScroll.Add(_storageView);
        stBox.PackStart(stScroll, true, true, 0);
        var infoBtn = new Button("Muat info halaman");
        infoBtn.Clicked += async (_, _) =>
        {
            var json = await _eval(BrowserScripts.Load("devtools-pageinfo.js"));
            var t = _getActiveTab();
            if (t != null) DevToolsStore.Instance.SetPageInfo(t.Id.ToString(), json);
        };
        stBox.PackStart(infoBtn, false, false, 0);
        stBox.PackStart(_pageInfoLabel, false, false, 0);
        notebook.AppendPage(stBox, new Label("Storage"));

        content.PackStart(notebook, true, true, 0);
        AddButton("Tutup", ResponseType.Close);
        DevToolsStore.Instance.Changed += OnStoreChanged;
        Response += (_, _) => DevToolsStore.Instance.Changed -= OnStoreChanged;
        ShowAll();
        Refresh();
    }

    private void OnStoreChanged(string tabId)
    {
        var t = _getActiveTab();
        if (t == null || t.Id.ToString() != tabId) return;
        Application.Invoke((_, _) => Refresh());
    }

    private async Task RunReplAsync()
    {
        var code = _replEntry.Text;
        if (string.IsNullOrWhiteSpace(code)) return;
        var wrapped = "(function(){ try { var r = eval(" + System.Text.Json.JsonSerializer.Serialize(code) + "); " +
            "if (r === undefined) return 'undefined'; if (typeof r === 'function') return '[function ' + (r.name||'') + ']'; " +
            "try { return JSON.stringify(r); } catch(e) { return String(r); } } catch(e) { return 'Error: ' + e.message; } })()";
        var result = await _eval(wrapped);
        _replOut.Buffer.Text = result.Length > 8000 ? result[..8000] + "\n…(dipotong)" : result;
    }

    private void Refresh()
    {
        var t = _getActiveTab();
        if (t == null) return;
        var tabId = t.Id.ToString();
        var store = DevToolsStore.Instance;
        _consoleView.Buffer.Text = string.Join("\n", DevToolsLog.Recent(tabId)
            .Select(e => $"[{e.Time:HH:mm:ss}] [{e.Level}] {e.Text}"));
        var el = store.Inspected(tabId);
        _inspectLabel.Text = el == null
            ? "Belum ada elemen yang dipilih."
            : $"<{el.Tag}> id=\"{el.Id}\" class=\"{el.Classes}\"\n{el.Rect}\nTeks: {el.Text}\n" +
              $"Style: {string.Join(", ", el.Style.Select(kv => $"{kv.Key}: {kv.Value}"))}\nHTML: {el.Html}";
        foreach (var c in _netList.Children.ToArray()) _netList.Remove(c);
        foreach (var n in store.Network(tabId))
        {
            var row = new ListBoxRow();
            row.Add(new Label($"{n.Method} {n.Status} {n.Url} ({n.DurationMs} ms)") { Halign = Align.Start, Margin = 4 });
            row.Data["entry"] = n;
            _netList.Add(row);
        }
        _netList.ShowAll();
        foreach (var c in _resList.Children.ToArray()) _resList.Remove(c);
        foreach (var r in store.Resources(tabId))
        {
            var row = new ListBoxRow();
            row.Add(new Label($"{r.Type} {r.Name} ({r.Duration} ms, {r.Size} B)") { Halign = Align.Start, Margin = 4 });
            _resList.Add(row);
        }
        _resList.ShowAll();
        var dump = store.Storage(tabId);
        _storageView.Buffer.Text = dump == null
            ? "Belum dimuat — klik \"Muat storage\"."
            : "Cookie: " + dump.Cookie + "\n\nlocalStorage:\n" +
              string.Join("\n", dump.Local.Select(kv => $"{kv.Key} = {kv.Value}")) +
              "\n\nsessionStorage:\n" + string.Join("\n", dump.Session.Select(kv => $"{kv.Key} = {kv.Value}"));
        _pageInfoLabel.Text = store.PageInfo(tabId) is { } info ? "Info halaman: " + info : "";
    }

    private void ShowNetDetail(DevNetworkEntry? n)
    {
        if (n == null) return;
        var sb = new System.Text.StringBuilder();
        sb.AppendLine($"{n.Method} {n.Url}");
        sb.AppendLine($"Status: {n.Status} • {n.DurationMs} ms • {n.MimeType}");
        sb.AppendLine("Request headers:");
        foreach (var kv in n.RequestHeaders) sb.AppendLine($"  {kv.Key}: {kv.Value}");
        if (n.RequestBody.Length > 0) sb.AppendLine("Request body:\n" + n.RequestBody[..Math.Min(n.RequestBody.Length, 4000)]);
        sb.AppendLine("Response headers:");
        foreach (var kv in n.ResponseHeaders) sb.AppendLine($"  {kv.Key}: {kv.Value}");
        if (n.ResponseBody.Length > 0) sb.AppendLine("Response body:\n" + n.ResponseBody[..Math.Min(n.ResponseBody.Length, 8000)]);
        _netDetail.Buffer.Text = sb.ToString();
    }
}
