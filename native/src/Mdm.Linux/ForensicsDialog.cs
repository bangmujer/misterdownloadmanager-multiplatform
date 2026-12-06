using System.Net.Http;
using System.Text.Json;
using System.Text.Json.Nodes;
using Gtk;
using Mdm.Core;

namespace Mdm.Linux;

/// <summary>
/// Forensik web (slice 5, port showForensicsSheet Flutter):
/// info halaman, header HTTP, cookie (lewat document.cookie — cookie
/// HttpOnly tidak terlihat dari JS), skrip, localStorage, probe sidik
/// jari, rekaman jaringan/WebSocket/JWT/DRM/crypto, snapshot + diff
/// storage, pindai rahasia di skrip, ekspor HAR / cURL / JSON / HTML.
///
/// Jujur seperti sumbernya: perekam hanya MENGAMATI — WebView tidak
/// menyediakan API intersepsi request.
/// </summary>
public sealed class ForensicsDialog : Dialog
{
    private readonly string _url;
    private readonly Func<string, Task<string>> _eval;
    private readonly Box _body = new(Orientation.Vertical, 4);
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

    public ForensicsDialog(string url, Func<string, Task<string>> eval, Window parent)
        : base("Forensik Web", parent, DialogFlags.Modal)
    {
        _url = url;
        _eval = eval;
        SetDefaultSize(760, 640);
        var scroll = new ScrolledWindow();
        scroll.Add(_body);
        ((Box)ContentArea).PackStart(scroll, true, true, 0);
        AddButton("Tutup", ResponseType.Close);
        ForensicStore.Instance.Changed += OnStoreChanged;
        Response += (_, _) => ForensicStore.Instance.Changed -= OnStoreChanged;
        ShowAll();
        _ = LoadAsync();
    }

    private void OnStoreChanged() => Application.Invoke((_, _) => Render());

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
        try
        {
            var cookieStr = await _eval("document.cookie");
            _cookiesList = cookieStr.Split(';', StringSplitOptions.RemoveEmptyEntries)
                .Select(p =>
                {
                    var eq = p.IndexOf('=');
                    return eq < 0
                        ? (p.Trim(), "")
                        : (p[..eq].Trim(), p[(eq + 1)..].Trim());
                }).ToList();
        }
        catch { }
        _loaded = true;
        Application.Invoke((_, _) => Render());
    }

    private void Render()
    {
        foreach (var child in _body.Children.ToArray()) _body.Remove(child);
        var store = ForensicStore.Instance;
        var uri = new Uri(_url, UriKind.RelativeOrAbsolute);
        var host = uri.IsAbsoluteUri ? uri.Host : "";
        var isHttps = uri.IsAbsoluteUri && uri.Scheme == "https";
        _body.PackStart(new Label("Forensik Web") { Halign = Align.Start }, false, false, 0);
        void Section(string title, List<string> lines)
        {
            _body.PackStart(new Label(title) { Halign = Align.Start }, false, false, 0);
            foreach (var l in lines)
            {
                _body.PackStart(new Label(l) { Halign = Align.Start, Wrap = true }, false, false, 0);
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
        if (cookieLines.Count == 0) cookieLines.Add("(tidak ada cookie — HttpOnly tidak terlihat lewat document.cookie)");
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

        _body.PackStart(new Label("Snapshot storage") { Halign = Align.Start }, false, false, 0);
        var snapBtn = new Button("Ambil snapshot storage");
        snapBtn.Clicked += async (_, _) => { await SnapshotStorageAsync(); Render(); };
        _body.PackStart(snapBtn, false, false, 0);
        if (_storageDiff.Length > 0)
        {
            _body.PackStart(new Label(_storageDiff) { Halign = Align.Start, Wrap = true }, false, false, 0);
        }

        _body.PackStart(new Label("Pindai rahasia di skrip") { Halign = Align.Start }, false, false, 0);
        var scanBtn = new Button(_scanningSecrets ? "Memindai…" : "Pindai skrip halaman") { Sensitive = !_scanningSecrets };
        scanBtn.Clicked += async (_, _) => { await ScanSecretsAsync(); Render(); };
        _body.PackStart(scanBtn, false, false, 0);
        if (_secretHits.Count > 0)
        {
            foreach (var h in _secretHits)
            {
                _body.PackStart(new Label(h.Pattern + " — " + h.Masked + " (baris " + h.Line + ")") { Halign = Align.Start }, false, false, 0);
            }
        }
        else if (!_scanningSecrets)
        {
            _body.PackStart(new Label("Belum dipindai / tidak ada yang cocok. Cocok heuristik — bisa false positive.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        }

        _body.PackStart(new Label("Ekspor") { Halign = Align.Start }, false, false, 0);
        var exportRow = new Box(Orientation.Horizontal, 8);
        var harBtn = new Button("Salin HAR") { Sensitive = net.Count > 0 };
        harBtn.Clicked += (_, _) => { Clipboard.Get(Gdk.Selection.Clipboard).Text = store.ToHar().ToJsonString(); _exportMsg = "HAR tersalin."; Render(); };
        exportRow.PackStart(harBtn, false, false, 0);
        var curlBtn = new Button("Salin cURL") { Sensitive = net.Count > 0 };
        curlBtn.Clicked += (_, _) => { Clipboard.Get(Gdk.Selection.Clipboard).Text = ForensicStore.CurlFor(net[0]); _exportMsg = "cURL tersalin."; Render(); };
        exportRow.PackStart(curlBtn, false, false, 0);
        var jsonBtn = new Button("Simpan laporan JSON");
        jsonBtn.Clicked += (_, _) => { SaveReport("json"); Render(); };
        exportRow.PackStart(jsonBtn, false, false, 0);
        var htmlBtn = new Button("Simpan laporan HTML");
        htmlBtn.Clicked += (_, _) => { SaveReport("html"); Render(); };
        exportRow.PackStart(htmlBtn, false, false, 0);
        var drmBtn = new Button("Simpan laporan DRM");
        drmBtn.Clicked += (_, _) => { SaveReport("drm"); Render(); };
        exportRow.PackStart(drmBtn, false, false, 0);
        var clearBtn = new Button("Hapus rekaman") { Sensitive = store.Events.Count > 0 };
        clearBtn.Clicked += (_, _) => { store.Clear(); _exportMsg = "Rekaman dihapus."; Render(); };
        exportRow.PackStart(clearBtn, false, false, 0);
        _body.PackStart(exportRow, false, false, 0);
        if (_exportMsg.Length > 0)
        {
            _body.PackStart(new Label(_exportMsg) { Halign = Align.Start, Wrap = true }, false, false, 0);
        }
        // v0.7.0 Batch D: diff rekaman (baseline vs sekarang).
        _body.PackStart(new Label("Diff rekaman") { Halign = Align.Start }, false, false, 0);
        var diffRow = new Box(Orientation.Horizontal, 8);
        var baseBtn = new Button("Jadikan baseline");
        baseBtn.Clicked += (_, _) => { _diffBaseline = store.Events.ToList(); _diffText = "Baseline disimpan (" + _diffBaseline.Count + " event). Lakukan aksi di halaman, lalu bandingkan."; Render(); };
        diffRow.PackStart(baseBtn, false, false, 0);
        var cmpBtn = new Button("Bandingkan dengan sekarang") { Sensitive = _diffBaseline != null };
        cmpBtn.Clicked += (_, _) =>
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
        diffRow.PackStart(cmpBtn, false, false, 0);
        _body.PackStart(diffRow, false, false, 0);
        if (_diffText.Length > 0)
        {
            _body.PackStart(new Label(_diffText) { Halign = Align.Start, Wrap = true }, false, false, 0);
        }
        _body.PackStart(new Label("Intercept & breakpoint hanya berlaku untuk fetch/XHR — navigasi, gambar, dan WebSocket tidak lewat aturan. Request di awal load (sebelum skrip terpasang) tidak kena aturan. Nama cookie di diff hanya dari header Cookie eksplisit — cookie HttpOnly/otomatis tidak terlihat dari JS.") { Halign = Align.Start, Wrap = true }, false, false, 0);
        _body.ShowAll();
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
            var path = System.IO.Path.Combine(dir, baseName + "-" + kind);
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
