using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Dialog jeda breakpoint (port iOS breakpoint sheet, Batch D v0.7.0):
/// request ditahan di halaman sampai user memilih. Tutup lewat X =
/// lanjutkan apa adanya (JS juga auto-lanjut setelah 60 dtk).
/// </summary>
public sealed class BreakpointDialog : Window
{
    public BreakpointDialog(string ruleName, string method, string url,
        Dictionary<string, string> headers, string body,
        Action<string, string?, Dictionary<string, string>?, string?> resolve)
    {
        Title = "Breakpoint: " + ruleName;
        Width = 640;
        Height = 520;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var done = false;
        void Finish(string action, string? newUrl, Dictionary<string, string>? newHeaders, string? newBody)
        {
            if (done) return;
            done = true;
            try { resolve(action, newUrl, newHeaders, newBody); } catch { }
            Close();
        }

        var root = new StackPanel { Margin = new Thickness(12) };
        root.Children.Add(new TextBlock
        {
            Text = method + " " + url,
            TextWrapping = TextWrapping.Wrap,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(0, 0, 0, 8),
        });
        root.Children.Add(new TextBlock { Text = "URL (bisa diedit):" });
        var urlBox = new TextBox { Text = url, Margin = new Thickness(0, 2, 0, 8) };
        root.Children.Add(urlBox);
        root.Children.Add(new TextBlock { Text = "Header (satu per baris, format nama: nilai):" });
        var headersBox = new TextBox
        {
            Text = string.Join("\n", headers.Select(kv => kv.Key + ": " + kv.Value)),
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 110,
            Margin = new Thickness(0, 2, 0, 8),
        };
        root.Children.Add(headersBox);
        root.Children.Add(new TextBlock { Text = "Body:" });
        var bodyBox = new TextBox
        {
            Text = body,
            AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
            Height = 110,
            Margin = new Thickness(0, 2, 0, 12),
        };
        root.Children.Add(bodyBox);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        var continueBtn = new Button { Content = "Lanjutkan", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        continueBtn.Click += (_, _) => Finish("continue", null, null, null);
        var editBtn = new Button { Content = "Lanjutkan dengan edit", Padding = new Thickness(12, 4, 12, 4), Margin = new Thickness(0, 0, 8, 0) };
        editBtn.Click += (_, _) =>
        {
            var newHeaders = ParseHeaders(headersBox.Text);
            Finish("continue", urlBox.Text, newHeaders, bodyBox.Text);
        };
        var cancelBtn = new Button { Content = "Batalkan request", Padding = new Thickness(12, 4, 12, 4) };
        cancelBtn.Click += (_, _) => Finish("cancel", null, null, null);
        row.Children.Add(continueBtn);
        row.Children.Add(editBtn);
        row.Children.Add(cancelBtn);
        root.Children.Add(row);
        var note = new TextBlock
        {
            Text = "Request ini ditahan di halaman. Kalau dialog ditutup tanpa memilih, request dilanjutkan apa adanya (atau otomatis setelah 60 detik).",
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 10, 0, 0),
            Opacity = 0.7,
        };
        root.Children.Add(note);
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.Content = root;
        Content = scroll;
        Closed += (_, _) => Finish("continue", null, null, null);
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
