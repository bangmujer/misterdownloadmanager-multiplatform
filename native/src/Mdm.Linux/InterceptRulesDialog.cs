using Gtk;
using Mdm.Core;

namespace Mdm.Linux;

/// <summary>
/// Editor aturan intercept / breakpoint (Batch D v0.7.0).
/// Aturan disimpan ke mdm-intercept-rules.json dan di-push ke halaman
/// aktif lewat InterceptRuleStore.BuildPushScript().
/// </summary>
public sealed class InterceptRulesDialog : Dialog
{
    private readonly InterceptRuleStore _store;
    private readonly System.Action _onSaved;
    private readonly ListBox _list = new();

    public InterceptRulesDialog(Window parent, InterceptRuleStore store, System.Action onSaved)
        : base("Intercept & Breakpoint", parent, DialogFlags.Modal)
    {
        _store = store;
        _onSaved = onSaved;
        SetDefaultSize(680, 480);
        var root = new VBox(false, 6);
        root.BorderWidth = 12;
        var note = new Label("Aturan dicocokkan dengan substring URL (aturan pertama yang cocok menang). Mode Intercept jalan diam-diam; Breakpoint menahan request sampai user memilih. Hanya fetch/XHR yang bisa di-intercept — navigasi, gambar, dan WebSocket tidak.")
        { Xalign = 0, Wrap = true };
        root.Add(note);
        var enabledBox = new CheckButton("Aktifkan intercept (master switch)") { Active = _store.Enabled };
        enabledBox.Toggled += (_, _) => { _store.Enabled = enabledBox.Active; SaveAndNotify(); };
        root.Add(enabledBox);
        var scroll = new ScrolledWindow { HeightRequest = 260 };
        scroll.Add(_list);
        root.Add(scroll);
        var row = new HBox(false, 8);
        var addBtn = new Button("＋ Tambah");
        addBtn.Clicked += (_, _) =>
        {
            var r = EditRule(null);
            if (r != null) { _store.Rules.Add(r); SaveAndNotify(); RefreshList(); }
        };
        var editBtn = new Button("Edit");
        editBtn.Clicked += (_, _) =>
        {
            if (SelectedRule() is { } sel)
            {
                var r = EditRule(sel);
                if (r != null) { var i = _store.Rules.IndexOf(sel); _store.Rules[i] = r; SaveAndNotify(); RefreshList(); }
            }
        };
        var delBtn = new Button("Hapus");
        delBtn.Clicked += (_, _) =>
        {
            if (SelectedRule() is { } sel) { _store.Rules.Remove(sel); SaveAndNotify(); RefreshList(); }
        };
        row.Add(addBtn);
        row.Add(editBtn);
        row.Add(delBtn);
        root.Add(row);
        ContentArea.Add(root);
        ShowAll();
        RefreshList();
    }

    private InterceptRule? SelectedRule()
    {
        if (_list.SelectedRow is ListBoxRow row && row.Data["rule"] is InterceptRule r) return r;
        return null;
    }

    private void RefreshList()
    {
        foreach (var child in _list.Children) _list.Remove(child);
        foreach (var r in _store.Rules)
        {
            var row = new ListBoxRow();
            row.Data["rule"] = r;
            row.Add(new Label(r.ToString()) { Xalign = 0 });
            _list.Add(row);
        }
        _list.ShowAll();
    }

    private void SaveAndNotify()
    {
        _store.Save();
        _onSaved();
    }

    /// <summary>Dialog tambah/edit satu aturan. null = batal.</summary>
    private InterceptRule? EditRule(InterceptRule? existing)
    {
        var dialog = new Dialog(existing == null ? "Tambah aturan" : "Edit aturan", this, DialogFlags.Modal);
        dialog.SetDefaultSize(480, 430);
        var nameEntry = new Entry(existing?.Name ?? "");
        var matchEntry = new Entry(existing?.Match ?? "");
        var modeBox = new ComboBoxText();
        modeBox.AppendText("Intercept");
        modeBox.AppendText("Breakpoint");
        modeBox.Active = existing?.Mode == InterceptMode.Breakpoint ? 1 : 0;
        var actionBox = new ComboBoxText();
        foreach (var a in new[] { "Blokir request", "Ganti URL", "Set header", "Ganti body", "Ganti respons" }) actionBox.AppendText(a);
        actionBox.Active = existing?.Action switch
        {
            InterceptAction.ReplaceUrl => 1,
            InterceptAction.SetHeader => 2,
            InterceptAction.ReplaceBody => 3,
            InterceptAction.ReplaceResponse => 4,
            _ => 0,
        };
        var valueView = new TextView { HeightRequest = 70 };
        valueView.Buffer.Text = existing?.Value ?? "";
        var headerEntry = new Entry(existing?.Header ?? "");
        var enabledBox = new CheckButton("Aktif") { Active = existing?.Enabled ?? true };
        InterceptRule? result = null;
        var root = new VBox(false, 6);
        root.BorderWidth = 12;
        void AddField(string label, Widget control)
        {
            root.Add(new Label(label) { Xalign = 0 });
            root.Add(control);
        }
        AddField("Nama:", nameEntry);
        AddField("Match (substring URL):", matchEntry);
        AddField("Mode:", modeBox);
        AddField("Aksi:", actionBox);
        AddField("Nilai (URL pengganti / nilai header / body / respons):", new ScrolledWindow { Child = valueView });
        AddField("Nama header (hanya untuk aksi Set header):", headerEntry);
        root.Add(enabledBox);
        dialog.ContentArea.Add(root);
        dialog.AddButton("Batal", ResponseType.Cancel);
        dialog.AddButton("Simpan", ResponseType.Ok);
        dialog.ShowAll();
        if (dialog.Run() == (int)ResponseType.Ok)
        {
            if (string.IsNullOrWhiteSpace(matchEntry.Text))
            {
                var warn = new MessageDialog(this, DialogFlags.Modal, MessageType.Warning, ButtonsType.Ok, "Match tidak boleh kosong.");
                warn.Run();
                warn.Destroy();
                dialog.Destroy();
                return null;
            }
            result = new InterceptRule
            {
                Id = existing?.Id ?? Guid.NewGuid().ToString("N")[..8],
                Name = nameEntry.Text.Trim().Length > 0 ? nameEntry.Text.Trim() : matchEntry.Text.Trim(),
                Match = matchEntry.Text.Trim(),
                Mode = modeBox.Active == 1 ? InterceptMode.Breakpoint : InterceptMode.Intercept,
                Action = actionBox.Active switch
                {
                    1 => InterceptAction.ReplaceUrl,
                    2 => InterceptAction.SetHeader,
                    3 => InterceptAction.ReplaceBody,
                    4 => InterceptAction.ReplaceResponse,
                    _ => InterceptAction.Block,
                },
                Value = valueView.Buffer.Text,
                Header = headerEntry.Text.Trim(),
                Enabled = enabledBox.Active,
            };
        }
        dialog.Destroy();
        return result;
    }
}
