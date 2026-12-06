using Gtk;
using Mdm.Core;

namespace Mdm.Linux;

/// <summary>
/// Manajer userscript (slice 5, port UserscriptManagerView Flutter):
/// saklar script bawaan (13 file shared-js) + script kustom (impor
/// file .js, saklar per script, hapus). Berlaku untuk halaman yang
/// dimuat berikutnya.
/// </summary>
public sealed class UserscriptsDialog : Dialog
{
    private readonly UserscriptManager _manager = new();
    private readonly Box _customList = new(Orientation.Vertical, 4);

    public UserscriptsDialog(Window parent) : base("Userscript", parent, DialogFlags.Modal)
    {
        SetDefaultSize(560, 560);
        _manager.Load();
        var root = new Box(Orientation.Vertical, 8) { Margin = 16 };
        root.PackStart(new Label("Script bawaan") { Halign = Align.Start }, false, false, 0);
        var settings = MdmSettings.Load();
        foreach (var id in UserscriptManager.BuiltinIds)
        {
            var cb = new CheckButton(id) { Active = settings.IsBuiltinEnabled(id) };
            var scriptId = id;
            cb.Toggled += (_, _) =>
            {
                var s = MdmSettings.Load();
                s.SetBuiltinEnabled(scriptId, cb.Active);
                s.Save();
            };
            root.PackStart(cb, false, false, 0);
        }
        root.PackStart(new Label("Script kustom") { Halign = Align.Start }, false, false, 0);
        var scroll = new ScrolledWindow { HeightRequest = 220 };
        scroll.Add(_customList);
        root.PackStart(scroll, false, false, 0);
        var importBtn = new Button("📥 Impor file .js…");
        importBtn.Clicked += (_, _) =>
        {
            var chooser = new FileChooserDialog("Impor userscript", this, FileChooserAction.Open,
                "Batal", ResponseType.Cancel, "Pilih", ResponseType.Accept);
            var filter = new FileFilter { Name = "JavaScript" };
            filter.AddPattern("*.js");
            chooser.AddFilter(filter);
            if (chooser.Run() == (int)ResponseType.Accept)
            {
                try
                {
                    _manager.Import(chooser.Filename);
                    RenderCustom();
                }
                catch (Exception ex)
                {
                    var err = new MessageDialog(this, DialogFlags.Modal, MessageType.Error,
                        ButtonsType.Ok, "Gagal mengimpor: " + ex.Message);
                    err.Run();
                    err.Destroy();
                }
            }
            chooser.Destroy();
        };
        root.PackStart(importBtn, false, false, 0);
        root.PackStart(new Label("Matikan forensic-recorder.js untuk menghentikan perekaman forensik di halaman.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        ((Box)ContentArea).PackStart(root, true, true, 0);
        AddButton("Tutup", ResponseType.Close);
        RenderCustom();
        ShowAll();
    }

    private void RenderCustom()
    {
        foreach (var child in _customList.Children.ToArray()) _customList.Remove(child);
        if (_manager.CustomScripts.Count == 0)
        {
            _customList.PackStart(new Label("Belum ada script kustom.") { Halign = Align.Start }, false, false, 0);
            _customList.ShowAll();
            return;
        }
        foreach (var s in _manager.CustomScripts)
        {
            var row = new Box(Orientation.Horizontal, 8);
            var cb = new CheckButton { Active = s.Enabled };
            var script = s;
            cb.Toggled += (_, _) => _manager.SetCustomEnabled(script.Id, cb.Active);
            row.PackStart(cb, false, false, 0);
            row.PackStart(new Label(s.Name) { Halign = Align.Start }, false, false, 0);
            var delBtn = new Button("🗑");
            delBtn.Clicked += (_, _) => { _manager.DeleteCustom(script.Id); RenderCustom(); };
            row.PackStart(delBtn, false, false, 0);
            _customList.PackStart(row, false, false, 0);
        }
        _customList.ShowAll();
    }
}
