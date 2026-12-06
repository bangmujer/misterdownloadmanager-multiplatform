using System.IO;
using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using Mdm.Core;

namespace Mdm.Windows;

/// <summary>
/// Forensik web (slice 5, port showForensicsSheet Flutter):
/// info halaman, header HTTP, cookie, skrip, localStorage, probe sidik
/// jari, rekaman jaringan/WebSocket/JWT/DRM/crypto, snapshot + diff
/// storage, pindai rahasia di skrip, ekspor HAR / cURL / JSON / HTML.
///
/// Jujur seperti sumbernya: perekam hanya MENGAMATI — WebView tidak
/// menyediakan API intersepsi request, jadi tidak ada ubah request /
/// breakpoint, dan tidak ada tangkapan PDF halaman penuh.
/// </summary>
public sealed class ForensicsWindow : Window
{
    private readonly string _url;
    private readonly Func<string, Task<string>> _eval;
    private readonly Func<string, Task<List<(string Name, string Value)>>> _cookies;
    private readonly StackPanel _body = new();
    private StorageSnapshot? _prevSnapshot;
    private string _storageDiff = "";
    private List<SecretHit> _secretHits = new();
    private bool _scanningSecrets;
    private string _exportMsg = "";
    private List<ForensicEvent>? _diffBaseline;
    private string _diffText = "";
    private string _title = "";
    private List<string> _scripts = new();
    private List<string> _storageKeys = new();
    private Dictionary<string, string> _probes = new();
    private string _headStatus = "-";
    private string _headType = "-";
    private string _headServer = "-";
    private List<(string Name, string Value)> _cookiesList = new();
    private bool _loaded;

    public ForensicsWindow(string url, Func<string, Task<string>> eval,
        Func<string, Task<List<(string Name, string Value)>>> cookies)
    {
        _url = url;
        _eval = eval;
        _cookies = cookies;
        Title = "Forensik Web";
        Width = 760;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        var scroll = new ScrollViewer { VerticalScrollBarVisibility = ScrollBarVisibility.Auto };
        scroll.Content = _body;
        Content = scroll;
        ForensicStore.Instance.Changed += OnStoreChanged;
        Closed += (_, _) => ForensicStore.Instance.Changed -= OnStoreChanged;
        _ = LoadAsync();
    }

    private void OnStoreChanged() => Dispatcher.Invoke(Render);

    private static string UnwrapJsString(string raw)
    {
        var s = raw;
        if (s.Length >= 2 && s.StartsWith('"') && s.EndsWith('"'))
        {
            s = s[1..^1].Replace("\\\"", "\"");
        }
        return s;
    }

    private static List<string> ParseStringList(string raw)
    {
        if (raw.Length == 0) return new List<string>();
        try
        {
            var decoded = JsonNode.Parse(UnwrapJsString(raw));
            if (decoded is JsonArray arr)
            {
                return arr.Select(n => n?.GetValue<string>() ?? "").ToList();
            }
        }
        catch { }
        return new List<string>();
    }

    private static Dictionary<string, string> ParseStringMap(string raw)
    {
        if (raw.Length == 0) return new Dictionary<string, string>();
        try
        {
            var decoded = JsonNode.Parse(UnwrapJsString(raw));
            if (decoded is JsonObject obj)
            {
                return obj.ToDictionary(kv => kv.Key, kv => kv.Value?.GetValue<string>() ?? "");
            }
        }
        catch { }
        return new Dictionary<string, string>();
    }

    private async Task LoadAsync()
    {
        try { _title = await _eval("document.title"); } catch { }
        try
        {
            _scripts = ParseStringList(await _eval(
                "JSON.stringify(Array.from(document.scripts).map(s => s.src || '(inline)').slice(0, 50))"));
        }
        catch { }
        try
        {
            _storageKeys = ParseStringList(await _eval(
                "JSON.stringify(Object.keys(localStorage).slice(0, 50))"));
        }
        catch { }
        try
        {
            _probes = ParseStringMap(await _eval(
                "JSON.stringify({" +
                "'canvas': !!document.createElement('canvas').getContext('2d'), " +
                "'webgl': !!document.createElement('canvas').getContext('webgl'), " +
                "'plugins': navigator.plugins.length, " +
                "'bahasa': (navigator.languages || []).join(', '), " +
                "'layar': screen.width + 'x' + screen.height, " +
                "'cpu': navigator.hardwareConcurrency, " +
                "'memoriGB': navigator.deviceMemory || 'n/a', " +
                "'zonaWaktu': Intl.DateTimeFormat().resolvedOptions().timeZone" +
                "})"));
        }
        catch { }
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            using var req = new HttpRequestMessage(HttpMethod.Head, _url);
            using var res = await http.SendAsync(req);
            _headStatus = ((int)res.StatusCode).ToString();
            _headType = res.Content.Headers.ContentType?.ToString() ?? "-";
            _headServer = res.Headers.TryGetValues("Server", out var v) ? string.Join(",", v) : "-";
        }
        catch (Exception ex)
        {
            _headStatus = "gagal: " + ex.Message.Split('\n')[0];
        }
        try { _cookiesList = await _cookies(_url); } catch { }
        _loaded = true;
        Dispatcher.Invoke(Render);
    }

    private void Render()
    {
        _body.Children.Clear();
        var store = ForensicStore.Instance;
        var uri = new Uri(_url, UriKind.RelativeOrAbsolute);
        var host = uri.IsAbsoluteUri ? uri.Host : "";
        var isHttps = uri.IsAbsoluteUri && uri.Scheme == "https";
        _body.Children.Add(new TextBlock
        {
            Text = "Forensik Web",
            FontSize = 18,
            FontWeight = FontWeights.Bold,
            Margin = new Thickness(16, 16, 16, 0),
        });
        var content = new StackPanel { Margin = new Thickness(16, 0, 16, 16) };
        _body.Children.Add(content);
        void Section(string title, List<string> lines)
        {
            content.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 4) });
            foreach (var l in lines)
            {
                content.Children.Add(new TextBlock { Text = l, FontSize = 13, TextWrapping = TextWrapping.Wrap });
            }
        }
        Section("Halaman", new List<string>
        {
            "URL: " + _url,
            "Host: " + host,
            "Judul: " + (_title.Length == 0 ? "(kosong)" : _title),
            "HTTPS: " + (isHttps ? "ya" : "tidak"),
        });
        Section("Header HTTP (HEAD)", new List<string>
        {
            "Status: " + _headStatus,
            "Content-Type: " + _headType,
            "Server: " + _headServer,
        });
        var cookieLines = _cookiesList.Take(20)
            .Select(c => c.Name + " = " + (c.Value.Length > 40 ? c.Value[..40] + "…" : c.Value)).ToList();
        if (cookieLines.Count == 0) cookieLines.Add("(tidak ada cookie)");
        Section("Cookie (" + _cookiesList.Count + ")", cookieLines);
        var scriptLines = _scripts.ToList();
        if (scriptLines.Count == 0) scriptLines.Add(_loaded ? "(tidak ada <script>)" : "Memuat…");
        Section("Skrip (" + _scripts.Count + ")", scriptLines);
        var keyLines = _storageKeys.ToList();
        if (keyLines.Count == 0) keyLines.Add("(kosong)");
        Section("localStorage (" + _storageKeys.Count + " kunci)", keyLines);
        Section("Sidik jari (probe)", _probes.Select(e => e.Key + ": " + e.Value).ToList());
        var net = store.NetEvents;
        var netLines = net.Reverse().Take(15)
            .Select(e => (e.Method.Length == 0 ? "GET" : e.Method) + " " + e.Status + " — " + e.Url + " (" + e.Ms + " ms)"
                + (e.Summary.Length > 0 ? " — " + e.Summary : "")).ToList();
        if (netLines.Count == 0) netLines.Add("(belum ada request terekam — muat ulang halaman)");
        Section("Rekaman jaringan (" + net.Count + ")", netLines);
        var endpoints = store.ApiEndpoints.OrderByDescending(kv => kv.Value).Take(15)
            .Select(e => e.Key + " ×" + e.Value).ToList();
        if (endpoints.Count == 0) endpoints.Add("(belum ada)");
        Section("Endpoint API (" + store.ApiEndpoints.Count + ")", endpoints);
        var wsLines = store.WsEvents.Reverse().Take(15).Select(e => e.Summary + " — " + e.Url).ToList();
        if (wsLines.Count == 0) wsLines.Add("(tidak ada)");
        Section("WebSocket (" + store.WsEvents.Count + ")", wsLines);
        var jwtLines = store.JwtEvents.Select(e => e.Summary + " — " + e.Url + "\npayload: " +
            (e.Detail["payload"]?.ToJsonString() ?? "{}")).ToList();
        if (jwtLines.Count == 0) jwtLines.Add("(tidak ada token terlihat)");
        Section("JWT (" + store.JwtEvents.Count + ")", jwtLines);
        var drmLines = store.EmeEvents.Select(e => e.Summary).ToList();
        drmLines.AddRange(store.M3u8Events.Select(e => e.Summary + " — " + e.Url + "\nkunci: " +
            string.Join(", ", (e.Detail["keys"] as JsonArray ?? new JsonArray()).Select(k => k?.GetValue<string>() ?? ""))));
        if (drmLines.Count == 0) drmLines.Add("(tidak ada sinyal DRM)");
        drmLines.Add("Catatan: kunci konten tidak pernah keluar dari CDM — yang tercatat hanya jenis key system + baris #EXT-X-KEY.");
        Section("DRM (" + store.EmeEvents.Count + " EME, " + store.M3u8Events.Count + " m3u8)", drmLines);
        var cryptoLines = store.CryptoEvents.Select(e => e.Summary).ToList();
        if (cryptoLines.Count == 0) cryptoLines.Add("(tidak ada)");
        Section("crypto.subtle (" + store.CryptoEvents.Count + ")", cryptoLines);
        // v0.7.0 Batch D: intercept + breakpoint yang terekam.
        var ibLines = store.Events.Where(e => e.Kind == "intercept" || e.Kind == "breakpoint")
            .Reverse().Take(15).Select(e => e.Summary).ToList();
        if (ibLines.Count == 0) ibLines.Add("(tidak ada — buat aturan di Tools → Intercept)");
        Section("Intercept & breakpoint (" + store.Events.Count(e => e.Kind == "intercept" || e.Kind == "breakpoint") + ")", ibLines);

        content.Children.Add(new TextBlock { Text = "Snapshot storage", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 4) });
        var snapBtn = new Button { Content = "Ambil snapshot storage", Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left };
        snapBtn.Click += async (_, _) => { await SnapshotStorageAsync(); Render(); };
        content.Children.Add(snapBtn);
        if (_storageDiff.Length > 0)
        {
            content.Children.Add(new TextBlock { Text = _storageDiff, FontSize = 13, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap });
        }

        content.Children.Add(new TextBlock { Text = "Pindai rahasia di skrip", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 4) });
        var scanBtn = new Button { Content = _scanningSecrets ? "Memindai…" : "Pindai skrip halaman", Padding = new Thickness(12, 4, 12, 4), HorizontalAlignment = HorizontalAlignment.Left, IsEnabled = !_scanningSecrets };
        scanBtn.Click += async (_, _) => { await ScanSecretsAsync(); Render(); };
        content.Children.Add(scanBtn);
        if (_secretHits.Count > 0)
        {
            foreach (var h in _secretHits)
            {
                content.Children.Add(new TextBlock { Text = h.Pattern + " — " + h.Masked + " (baris " + h.Line + ")", FontSize = 13 });
            }
        }
        else if (!_scanningSecrets)
        {
            content.Children.Add(new TextBlock { Text = "Belum dipindai / tidak ada yang cocok. Cocok heuristik — bisa false positive.", FontSize = 13, Foreground = System.Windows.Media.Brushes.Gray, TextWrapping = TextWrapping.Wrap });
        }

        content.Children.Add(new TextBlock { Text = "Ekspor", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 4) });
        var exportRow = new WrapPanel();
        var harBtn = new Button { Content = "Salin HAR", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4), IsEnabled = net.Count > 0 };
        harBtn.Click += (_, _) => { Clipboard.SetText(store.ToHar().ToJsonString()); _exportMsg = "HAR tersalin."; Render(); };
        exportRow.Children.Add(harBtn);
        var curlBtn = new Button { Content = "Salin cURL", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4), IsEnabled = net.Count > 0 };
        curlBtn.Click += (_, _) => { Clipboard.SetText(ForensicStore.CurlFor(net[0])); _exportMsg = "cURL tersalin."; Render(); };
        exportRow.Children.Add(curlBtn);
        var jsonBtn = new Button { Content = "Simpan laporan JSON", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4) };
        jsonBtn.Click += (_, _) => { SaveReport("json"); Render(); };
        exportRow.Children.Add(jsonBtn);
        var htmlBtn = new Button { Content = "Simpan laporan HTML", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4) };
        htmlBtn.Click += (_, _) => { SaveReport("html"); Render(); };
        exportRow.Children.Add(htmlBtn);
        var drmBtn = new Button { Content = "Simpan laporan DRM", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4) };
        drmBtn.Click += (_, _) => { SaveReport("drm"); Render(); };
        exportRow.Children.Add(drmBtn);
        var clearBtn = new Button { Content = "Hapus rekaman", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4), IsEnabled = store.Events.Count > 0 };
        clearBtn.Click += (_, _) => { store.Clear(); _exportMsg = "Rekaman dihapus."; Render(); };
        exportRow.Children.Add(clearBtn);
        content.Children.Add(exportRow);
        if (_exportMsg.Length > 0)
        {
            content.Children.Add(new TextBlock { Text = _exportMsg, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        }
        // v0.7.0 Batch D: diff rekaman (baseline vs sekarang).
        content.Children.Add(new TextBlock { Text = "Diff rekaman", FontWeight = FontWeights.Bold, Margin = new Thickness(0, 16, 0, 4) });
        var diffRow = new WrapPanel();
        var baseBtn = new Button { Content = "Jadikan baseline", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4) };
        baseBtn.Click += (_, _) => { _diffBaseline = store.Events.ToList(); _diffText = "Baseline disimpan (" + _diffBaseline.Count + " event). Lakukan aksi di halaman, lalu bandingkan."; Render(); };
        diffRow.Children.Add(baseBtn);
        var cmpBtn = new Button { Content = "Bandingkan dengan sekarang", Margin = new Thickness(0, 0, 8, 8), Padding = new Thickness(12, 4, 12, 4), IsEnabled = _diffBaseline != null };
        cmpBtn.Click += (_, _) =>
        {
            if (_diffBaseline == null) return;
            var d = ForensicDiff.Compute(_diffBaseline, store.Events);
            if (d.IsEmpty) { _diffText = "Tidak ada perbedaan."; }
            else
            {
                var parts = new List<string>();
                if (d.EndpointsAdded.Count > 0) parts.Add("Endpoint baru: " + string.Join(", ", d.EndpointsAdded));
                if (d.EndpointsRemoved.Count > 0) parts.Add("Endpoint hilang: " + string.Join(", ", d.EndpointsRemoved));
                if (d.TokensAdded.Count > 0) parts.Add("Token baru: " + string.Join(", ", d.TokensAdded));
                if (d.CookiesAdded.Count > 0) parts.Add("Cookie baru: " + string.Join(", ", d.CookiesAdded));
                if (d.HmacAdded.Count > 0) parts.Add("Kripto baru: " + string.Join(", ", d.HmacAdded));
                _diffText = string.Join("\n", parts);
            }
            Render();
        };
        diffRow.Children.Add(cmpBtn);
        content.Children.Add(diffRow);
        if (_diffText.Length > 0)
        {
            content.Children.Add(new TextBlock { Text = _diffText, FontSize = 13, TextWrapping = TextWrapping.Wrap });
        }
        content.Children.Add(new TextBlock
        {
            Text = "Intercept & breakpoint hanya berlaku untuk fetch/XHR — navigasi, gambar, dan WebSocket tidak lewat aturan. Request di awal load (sebelum skrip terpasang) tidak kena aturan. Nama cookie di diff hanya dari header Cookie eksplisit — cookie HttpOnly/otomatis tidak terlihat dari JS.",
            Foreground = System.Windows.Media.Brushes.Gray,
            FontSize = 12,
            TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 16, 0, 0),
        });
    }

    private async Task SnapshotStorageAsync()
    {
        try
        {
            var js = BrowserScripts.Load("storage-snapshot.js");
            var raw = await _eval(js);
            var decoded = JsonNode.Parse(UnwrapJsString(raw)) as JsonObject;
            if (decoded == null) { _storageDiff = "Gagal mengambil snapshot."; return; }
            var snap = StorageSnapshot.FromJson(decoded);
            if (_prevSnapshot == null)
            {
                _storageDiff = "Snapshot pertama: " + snap.Local.Count + " localStorage, "
                    + snap.Session.Count + " sessionStorage, "
                    + (snap.Cookies.Length == 0 ? "tanpa cookie" : "cookie ada") + ".";
            }
            else
            {
                var d = StorageDiff.Diff(_prevSnapshot, snap);
                var parts = new List<string>();
                if (d.Added.Count > 0) parts.Add("bertambah: " + string.Join(", ", d.Added));
                if (d.Removed.Count > 0) parts.Add("hilang: " + string.Join(", ", d.Removed));
                if (d.Changed.Count > 0) parts.Add("berubah: " + string.Join(", ", d.Changed));
                _storageDiff = parts.Count == 0
                    ? "Tidak ada perubahan sejak snapshot sebelumnya."
                    : string.Join("\n", parts);
            }
            _prevSnapshot = snap;
        }
        catch
        {
            _storageDiff = "Gagal mengambil snapshot.";
        }
    }

    private async Task ScanSecretsAsync()
    {
        _scanningSecrets = true;
        _secretHits = new List<SecretHit>();
        Render();
        var hits = new List<SecretHit>();
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
        foreach (var src in _scripts)
        {
            if (src.Length == 0 || src == "(inline)") continue;
            if (hits.Count >= 50) break;
            try
            {
                var text = await http.GetStringAsync(src);
                hits.AddRange(SecretScanner.ScanSecrets(text));
            }
            catch { }
        }
        _secretHits = hits;
        _scanningSecrets = false;
    }

    private void SaveReport(string kind)
    {
        try
        {
            var store = ForensicStore.Instance;
            var dir = DownloadPaths.DownloadFolder;
            Directory.CreateDirectory(dir);
            var baseName = string.IsNullOrEmpty(store.Host) ? "forensik" : store.Host;
            var path = Path.Combine(dir, baseName + "-" + kind);
            if (kind == "json")
            {
                File.WriteAllText(path + ".json", store.ToJsonReport(_url, _title).ToJsonString());
                _exportMsg = "Tersimpan: " + path + ".json";
            }
            else if (kind == "drm")
            {
                File.WriteAllText(path + "-drm.html", DrmReport.BuildHtml(store.Host, store.Events));
                _exportMsg = "Tersimpan: " + path + "-drm.html";
            }
            else
            {
                File.WriteAllText(path + ".html", store.ToHtmlReport(_url, _title));
                _exportMsg = "Tersimpan: " + path + ".html";
            }
        }
        catch (Exception ex)
        {
            _exportMsg = "Gagal menyimpan: " + ex.Message;
        }
    }
}
