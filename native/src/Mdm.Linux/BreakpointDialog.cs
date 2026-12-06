using Gtk;
using Mdm.Core;
using System.Text.Json.Nodes;

namespace Mdm.Linux;

/// <summary>
/// Dialog jeda breakpoint (port iOS breakpoint sheet, Batch D v0.7.0):
/// request ditahan di halaman sampai user memilih. Tutup lewat X =
/// lanjutkan apa adanya (JS juga auto-lanjut setelah 60 dtk).
/// </summary>
public sealed class BreakpointDialog : Dialog
{
    public BreakpointDialog(Window parent, string ruleName, string method, string url,
        Dictionary<string, string> headers, string body,
        Action<string, string?, Dictionary<string, string>?, string?> resolve)
        : base("Breakpoint: " + ruleName, parent, DialogFlags.Modal)
    {
        SetDefaultSize(640, 520);
        var done = false;
        void Finish(string action, string? newUrl, Dictionary<string, string>? newHeaders, string? newBody)
        {
            if (done) return;
            done = true;
            try { resolve(action, newUrl, newHeaders, newBody); } catch { }
            Respond(ResponseType.Close);
        }

        var root = new VBox(false, 6);
        root.BorderWidth = 12;
        var head = new Label(method + " " + url) { Xalign = 0, Wrap = true };
        root.Add(head);
        root.Add(new Label("URL (bisa diedit):") { Xalign = 0 });
        var urlEntry = new Entry(url);
        root.Add(urlEntry);
        root.Add(new Label("Header (satu per baris, format nama: nilai):") { Xalign = 0 });
        var headersView = new TextView { HeightRequest = 110 };
        headersView.Buffer.Text = string.Join("\n", headers.Select(kv => kv.Key + ": " + kv.Value));
        root.Add(new ScrolledWindow { Child = headersView });
        root.Add(new Label("Body:") { Xalign = 0 });
        var bodyView = new TextView { HeightRequest = 110 };
        bodyView.Buffer.Text = body;
        root.Add(new ScrolledWindow { Child = bodyView });
        var row = new HBox(false, 8);
        var continueBtn = new Button("Lanjutkan");
        continueBtn.Clicked += (_, _) => Finish("continue", null, null, null);
        var editBtn = new Button("Lanjutkan dengan edit");
        editBtn.Clicked += (_, _) =>
        {
            var newHeaders = ParseHeaders(headersView.Buffer.Text);
            Finish("continue", urlEntry.Text, newHeaders, bodyView.Buffer.Text);
        };
        var cancelBtn = new Button("Batalkan request");
        cancelBtn.Clicked += (_, _) => Finish("cancel", null, null, null);
        row.Add(continueBtn);
        row.Add(editBtn);
        row.Add(cancelBtn);
        root.Add(row);
        var note = new Label("Request ini ditahan di halaman. Kalau dialog ditutup tanpa memilih, request dilanjutkan apa adanya (atau otomatis setelah 60 detik).") { Xalign = 0, Wrap = true };
        root.Add(note);
        ContentArea.Add(root);
        ShowAll();
        DeleteEvent += (_, _) => Finish("continue", null, null, null);
    }

    private static Dictionary<string, string> ParseHeaders(string text)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var line in text.Split('\n'))
        {
            var i = line.IndexOf(':');
            if (i <= 0) continue;
            var k = line[..i].Trim();
            if (k.Length == 0) continue;
            map[k] = line[(i + 1)..].Trim();
        }
        return map;
    }
}
