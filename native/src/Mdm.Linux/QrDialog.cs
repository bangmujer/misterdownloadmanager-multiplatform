using Gtk;
using Mdm.Core;

namespace Mdm.Linux;

/// <summary>
/// Pindai QR (slice 5, port QrScannerScreen Flutter — tanpa kamera di
/// desktop): ketik teks jadi kode QR, atau pindai kode QR dari gambar.
/// Decode gambar di Windows/Linux hanya PNG (decoder minimal di
/// Mdm.Core; JPEG tidak didukung — pindai JPEG hanya ada di Android).
/// </summary>
public sealed class QrDialog : Dialog
{
    private readonly Action<string> _openUrl;
    private readonly Image _qrImage = new();
    private readonly Label _result = new() { Wrap = true, Halign = Align.Start };
    private readonly Box _root;

    public QrDialog(Action<string> openUrl, Window parent) : base("Pindai QR", parent, DialogFlags.Modal)
    {
        _openUrl = openUrl;
        SetDefaultSize(520, 560);
        _root = new Box(Orientation.Vertical, 8) { Margin = 16 };
        _root.PackStart(new Label("Buat kode QR dari teks, atau pindai kode QR dari gambar PNG.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        var row = new Box(Orientation.Horizontal, 8);
        var input = new Entry { Hexpand = true };
        row.PackStart(input, true, true, 0);
        var makeBtn = new Button("Buat QR");
        makeBtn.Clicked += (_, _) =>
        {
            var text = input.Text.Trim();
            if (text.Length == 0) return;
            ShowQr(QrCode.PngBytes(text));
            _result.Text = "Kode QR untuk: " + text;
        };
        row.PackStart(makeBtn, false, false, 0);
        _root.PackStart(row, false, false, 0);
        var pickBtn = new Button("📷 Pilih gambar PNG…");
        pickBtn.Clicked += (_, _) =>
        {
            var chooser = new FileChooserDialog("Pilih gambar kode QR", this, FileChooserAction.Open,
                "Batal", ResponseType.Cancel, "Pilih", ResponseType.Accept);
            var filter = new FileFilter { Name = "PNG" };
            filter.AddPattern("*.png");
            chooser.AddFilter(filter);
            if (chooser.Run() == (int)ResponseType.Accept)
            {
                try
                {
                    var value = QrCode.DecodeFromPngBytes(File.ReadAllBytes(chooser.Filename));
                    if (value == null)
                    {
                        _result.Text = "Tidak ada kode QR di gambar itu.";
                    }
                    else
                    {
                        _result.Text = "Hasil: " + value;
                        var btnRow = new Box(Orientation.Horizontal, 8);
                        var openBtn = new Button("Buka di browser");
                        openBtn.Clicked += (_, _) => { _openUrl(value); Respond(ResponseType.Close); };
                        btnRow.PackStart(openBtn, false, false, 0);
                        var copyBtn = new Button("Salin");
                        copyBtn.Clicked += (_, _) => Clipboard.Get(Gdk.Selection.Clipboard).Text = value;
                        btnRow.PackStart(copyBtn, false, false, 0);
                        _root.PackStart(btnRow, false, false, 0);
                        _root.ShowAll();
                    }
                }
                catch (Exception ex)
                {
                    _result.Text = "Gagal membaca gambar: " + ex.Message;
                }
            }
            chooser.Destroy();
        };
        _root.PackStart(pickBtn, false, false, 0);
        _root.PackStart(_qrImage, false, false, 0);
        _root.PackStart(_result, false, false, 0);
        ((Box)ContentArea).PackStart(_root, true, true, 0);
        AddButton("Tutup", ResponseType.Close);
        ShowAll();
    }

    private void ShowQr(byte[] png)
    {
        var loader = new Gdk.PixbufLoader();
        loader.Write(png, (ulong)png.Length);
        loader.Close();
        _qrImage.Pixbuf = loader.Pixbuf;
        _qrImage.Show();
    }
}
