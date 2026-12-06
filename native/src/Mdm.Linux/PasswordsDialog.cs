using Gtk;
using Mdm.Core;

namespace Mdm.Linux;

/// <summary>
/// Manajer kata sandi (slice 5, port PasswordManagerView Flutter):
/// daftar + cari + tambah/ubah/hapus + tampilkan/salin + buat acak.
/// Disimpan terenkripsi di perangkat ini saja (SecretStore).
/// </summary>
public sealed class PasswordsDialog : Dialog
{
    private List<PasswordEntry> _entries = new();
    private string _query = "";
    private readonly HashSet<string> _shown = new();
    private readonly Box _list = new(Orientation.Vertical, 6);

    public PasswordsDialog(Window parent) : base("Kata Sandi", parent, DialogFlags.Modal)
    {
        SetDefaultSize(620, 520);
        var root = new Box(Orientation.Vertical, 8) { Margin = 16 };
        var top = new Box(Orientation.Horizontal, 8);
        var search = new Entry { PlaceholderText = "Cari situs / pengguna…", Hexpand = true };
        search.Changed += (_, _) => { _query = search.Text.Trim(); Render(); };
        top.PackStart(search, true, true, 0);
        var addBtn = new Button("＋ Tambah");
        addBtn.Clicked += (_, _) => EditEntry(null);
        top.PackStart(addBtn, false, false, 0);
        root.PackStart(top, false, false, 0);
        var scroll = new ScrolledWindow();
        scroll.Add(_list);
        root.PackStart(scroll, true, true, 0);
        ((Box)ContentArea).PackStart(root, true, true, 0);
        AddButton("Tutup", ResponseType.Close);
        _entries = PasswordStore.Load();
        Render();
        ShowAll();
    }

    private void Render()
    {
        foreach (var child in _list.Children.ToArray()) _list.Remove(child);
        var visible = _entries.Where(e =>
            _query.Length == 0 ||
            e.Site.Contains(_query, StringComparison.OrdinalIgnoreCase) ||
            e.Username.Contains(_query, StringComparison.OrdinalIgnoreCase)).ToList();
        if (visible.Count == 0)
        {
            _list.PackStart(new Label("Belum ada kata sandi tersimpan.\nDisimpan terenkripsi di perangkat ini saja.") { Halign = Align.Start }, false, false, 0);
            _list.ShowAll();
            return;
        }
        foreach (var e in visible)
        {
            var shown = _shown.Contains(e.Id);
            var frame = new Frame();
            var grid = new Box(Orientation.Horizontal, 8) { Margin = 8 };
            var text = new Box(Orientation.Vertical, 2);
            text.PackStart(new Label(e.Site) { Halign = Align.Start }, false, false, 0);
            text.PackStart(new Label(e.Username) { Halign = Align.Start }, false, false, 0);
            text.PackStart(new Label(shown ? e.Password : "••••••••") { Halign = Align.Start }, false, false, 0);
            grid.PackStart(text, true, true, 0);
            var btns = new Box(Orientation.Horizontal, 4);
            var showBtn = new Button(shown ? "🙈" : "👁");
            showBtn.Clicked += (_, _) =>
            {
                if (shown) _shown.Remove(e.Id); else _shown.Add(e.Id);
                Render();
            };
            btns.PackStart(showBtn, false, false, 0);
            var copyBtn = new Button("📋");
            copyBtn.Clicked += (_, _) => Clipboard.Get(Gdk.Selection.Clipboard).Text = e.Password;
            btns.PackStart(copyBtn, false, false, 0);
            var editBtn = new Button("✏️");
            editBtn.Clicked += (_, _) => EditEntry(e);
            btns.PackStart(editBtn, false, false, 0);
            var delBtn = new Button("🗑");
            delBtn.Clicked += (_, _) =>
            {
                _entries.RemoveAll(x => x.Id == e.Id);
                PasswordStore.Save(_entries);
                Render();
            };
            btns.PackStart(delBtn, false, false, 0);
            grid.PackStart(btns, false, false, 0);
            frame.Add(grid);
            _list.PackStart(frame, false, false, 0);
        }
        _list.ShowAll();
    }

    private void EditEntry(PasswordEntry? existing)
    {
        var win = new Dialog(existing == null ? "Tambah kata sandi" : "Ubah kata sandi", this, DialogFlags.Modal);
        win.SetDefaultSize(420, 330);
        var panel = (Box)win.ContentArea;
        panel.PackStart(new Label("Situs / host (mis. github.com)") { Halign = Align.Start }, false, false, 4);
        var siteBox = new Entry { Text = existing?.Site ?? "" };
        panel.PackStart(siteBox, false, false, 4);
        panel.PackStart(new Label("Nama pengguna / email") { Halign = Align.Start }, false, false, 4);
        var userBox = new Entry { Text = existing?.Username ?? "" };
        panel.PackStart(userBox, false, false, 4);
        panel.PackStart(new Label("Kata sandi") { Halign = Align.Start }, false, false, 4);
        var passBox = new Entry { Text = existing?.Password ?? "" };
        panel.PackStart(passBox, false, false, 4);
        var genBtn = new Button("🎲 Buat kata sandi acak");
        genBtn.Clicked += (_, _) => passBox.Text = PasswordGenerator.Generate();
        panel.PackStart(genBtn, false, false, 4);
        win.AddButton("Batal", ResponseType.Cancel);
        win.AddButton("Simpan", ResponseType.Accept);
        win.ShowAll();
        if (win.Run() == (int)ResponseType.Accept)
        {
            var site = siteBox.Text.Trim();
            if (site.Length > 0)
            {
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
                Render();
            }
        }
        win.Destroy();
    }
}
