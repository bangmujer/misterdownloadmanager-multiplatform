using Gtk;
using Mdm.Core;

namespace Mdm.Linux;

/// <summary>
/// Shell Linux native: GTK3 (GtkSharp) + Adwaita dari tema sistem.
/// Browser Chromium (CEF via CefGlue) di-embed di tab Browser pada slice berikutnya;
/// shell + navigasi 6 tab sudah jalan di slice scaffold ini.
/// </summary>
public static class Program
{
    public static void Main(string[] args)
    {
        Application.Init();
        var win = new MainWindow();
        win.ShowAll();
        Application.Run();
    }
}

public sealed class MainWindow : Window
{
    private readonly Notebook _notebook;
    private readonly Entry _addressEntry;
    private readonly Label _statusLabel;

    public MainWindow() : base("Mister Download Manager")
    {
        SetDefaultSize(1280, 800);
        SetPosition(WindowPosition.Center);

        var vbox = new Box(Orientation.Vertical, 0);

        // Header bar ala Adwaita
        var header = new HeaderBar { Title = "Mister Download Manager", Subtitle = "v0.4.0 — native GTK", ShowCloseButton = true };
        Titlebar = header;

        // Address bar (Browser)
        var toolbar = new Box(Orientation.Horizontal, 6) { Margin = 8 };
        var backBtn = new Button("←");
        var fwdBtn = new Button("→");
        var reloadBtn = new Button("⟳");
        _addressEntry = new Entry { Text = "https://www.google.com", Hexpand = true };
        var goBtn = new Button("Buka");
        goBtn.Clicked += (_, _) => Navigate();
        _addressEntry.Activated += (_, _) => Navigate();
        toolbar.PackStart(backBtn, false, false, 0);
        toolbar.PackStart(fwdBtn, false, false, 0);
        toolbar.PackStart(reloadBtn, false, false, 0);
        toolbar.PackStart(_addressEntry, true, true, 0);
        toolbar.PackStart(goBtn, false, false, 0);
        vbox.PackStart(toolbar, false, false, 0);

        // 6 tab (sama seperti Flutter: Browser, Unduh, Riwayat, Musik, AI, Tools)
        _notebook = new Notebook();
        _notebook.AppendPage(BrowserPage(), new Label("🌐 Browser"));
        _notebook.AppendPage(PlaceholderPage("Unduh", "Antrean + progres unduhan (Mdm.Core DownloadEngine)."), new Label("⬇ Unduh"));
        _notebook.AppendPage(PlaceholderPage("Riwayat", "Riwayat unduhan + File Saya."), new Label("🕘 Riwayat"));
        _notebook.AppendPage(PlaceholderPage("Musik", "Pemutar musik + shuffle/repeat."), new Label("🎵 Musik"));
        _notebook.AppendPage(PlaceholderPage("AI", "Asisten AI + lampiran."), new Label("🤖 AI"));
        _notebook.AppendPage(PlaceholderPage("Tools", "QR, kata sandi, berbagi file WiFi, forensik."), new Label("🧰 Tools"));
        vbox.PackStart(_notebook, true, true, 0);

        _statusLabel = new Label("Chromium (CEF) — dihubungkan di slice berikutnya") { Halign = Align.Start, Margin = 8 };
        vbox.PackStart(_statusLabel, false, false, 0);

        Add(vbox);
        DeleteEvent += (_, _) => Application.Quit();
    }

    private Widget BrowserPage()
    {
        var label = new Label(
            "Browser Chromium (CEF via CefGlue) dipasang di sini pada slice berikutnya.\n" +
            "Address bar di atas sudah tersambung ke navigasi.")
        { Halign = Align.Center, Valign = Align.Center };
        return label;
    }

    private static Widget PlaceholderPage(string title, string desc)
    {
        var box = new Box(Orientation.Vertical, 8) { Margin = 16 };
        box.PackStart(new Label(title) { Halign = Align.Start }, false, false, 0);
        box.PackStart(new Label(desc) { Halign = Align.Start }, false, false, 0);
        return box;
    }

    private void Navigate()
    {
        var url = _addressEntry.Text.Trim();
        if (url.Length == 0) return;
        if (!url.StartsWith("http://") && !url.StartsWith("https://")) url = "https://" + url;
        _addressEntry.Text = url;
        _statusLabel.Text = "Menavigasi ke " + url + " (browser CEF menyusul)";
    }
}
