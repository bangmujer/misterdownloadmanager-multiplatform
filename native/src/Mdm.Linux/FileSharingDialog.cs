using Gtk;
using Mdm.Core;

namespace Mdm.Linux;

/// <summary>
/// Bagikan via WiFi (slice 5, port FileSharingView Flutter): server
/// file LAN di folder Unduhan + kode QR + URL + jumlah berkas.
/// Token pairing baru tiap server dinyalakan; server berhenti saat
/// dialog ditutup (foreground-only, seperti sumbernya).
/// </summary>
public sealed class FileSharingDialog : Dialog
{
    private readonly FileSharingServer _server;
    private readonly Image _qrImage = new();
    private readonly Label _status = new() { Wrap = true, Halign = Align.Center };
    private readonly Entry _urlBox = new() { IsEditable = false, Halign = Align.Center };

    public FileSharingDialog(Window parent, IRemoteControl? remote = null) : base("Bagikan via WiFi", parent, DialogFlags.Modal)
    {
        _server = new FileSharingServer(DownloadPaths.DownloadFolder, remote);
        SetDefaultSize(520, 600);
        var root = new Box(Orientation.Vertical, 8) { Margin = 20 };
        root.PackStart(_status, false, false, 0);
        root.PackStart(_qrImage, false, false, 0);
        root.PackStart(_urlBox, false, false, 0);
        var copyBtn = new Button("Salin URL");
        copyBtn.Clicked += (_, _) =>
        {
            if (_urlBox.Text.Length > 0) Clipboard.Get(Gdk.Selection.Clipboard).Text = _urlBox.Text;
        };
        root.PackStart(copyBtn, false, false, 0);
        root.PackStart(new Label("Pindai kode QR di atas dari perangkat tujuan, atau buka URL di atas dari peramban di perangkat lain yang terhubung ke WiFi yang sama.") { Halign = Align.Center, Wrap = true }, false, false, 0);
        root.PackStart(new Label("Hanya WiFi rumah yang dipercaya, dan hanya selama aplikasi terbuka. Setiap request wajib membawa token pairing.") { Halign = Align.Center, Wrap = true }, false, false, 0);
        ((Box)ContentArea).PackStart(root, true, true, 0);
        AddButton("Tutup", ResponseType.Close);
        Response += async (_, _) => await _server.StopAsync();
        ShowAll();
        _ = StartAsync();
    }

    private async Task StartAsync()
    {
        try
        {
            var url = await _server.StartAsync();
            if (url == null)
            {
                _status.Text = "Perangkat ini belum terhubung ke WiFi, jadi tidak ada alamat berbagi. Hubungkan perangkat ini ke WiFi yang sama dengan perangkat tujuan, lalu tutup dan buka lagi halaman ini agar alamat berbagi diperbarui.";
                return;
            }
            _urlBox.Text = url;
            _status.Text = _server.FileCount + " berkas dibagikan dari folder Unduhan.";
            var loader = new Gdk.PixbufLoader();
            var png = QrCode.PngBytes(url);
            loader.Write(png, (ulong)png.Length);
            loader.Close();
            _qrImage.Pixbuf = loader.Pixbuf;
            _qrImage.Show();
        }
        catch (Exception ex)
        {
            _status.Text = "Gagal menyalakan server: " + ex.Message;
        }
    }
}
