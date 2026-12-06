using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;

namespace Mdm.Core;

/// <summary>
/// Server file via WiFi (port lib/src/files/file_sharing.dart).
///
/// Perangkat ini jadi server HTTP kecil di WiFi rumah: perangkat lain
/// di WiFi yang sama membuka URL (atau memindai QR) lalu bisa melihat +
/// mengunduh (+ menghapus) isi folder Unduhan. Setiap request WAJIB
/// membawa token pairing (`?token=...`) — tanpa token: 403.
/// Hanya jalan saat aplikasi terbuka; token dibuat baru tiap server
/// dinyalakan.
///
/// Implementasi memakai TcpListener mentah (bukan HttpListener):
/// HttpListener di Windows butuh reservasi URL ACL (admin) untuk
/// alamat non-localhost, sementara TcpListener tidak.
/// </summary>
public sealed class FileSharingServer : IDisposable
{
    private readonly string _root;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private IPAddress? _lanAddress;

    public FileSharingServer(string root) => _root = root;

    public string Token { get; private set; } = "";
    public bool Running => _listener != null;
    public int Port => _listener == null ? 0 : ((IPEndPoint)_listener.LocalEndpoint).Port;

    /// URL berbagi (`http://&lt;ip-lan&gt;:&lt;port&gt;/?token=...`), atau null bila
    /// tidak ada alamat LAN (mis. tidak terhubung WiFi).
    public string? Url
    {
        get
        {
            var ip = _lanAddress;
            if (_listener == null || ip == null) return null;
            return $"http://{ip}:{Port}/?token={Token}";
        }
    }

    public async Task<string?> StartAsync()
    {
        await StopAsync();
        Token = NewToken();
        _listener = new TcpListener(IPAddress.Any, 0);
        _listener.Start();
        _lanAddress = FindLanAddress();
        _cts = new CancellationTokenSource();
        _ = AcceptLoopAsync(_cts.Token);
        return Url;
    }

    public Task StopAsync()
    {
        try { _cts?.Cancel(); } catch { }
        try { _listener?.Stop(); } catch { }
        _listener = null;
        _cts = null;
        _lanAddress = null;
        return Task.CompletedTask;
    }

    public void Dispose() => _ = StopAsync();

    public int FileCount
    {
        get
        {
            try
            {
                return Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories).Count();
            }
            catch
            {
                return 0;
            }
        }
    }

    private static string NewToken()
    {
        var bytes = RandomNumberGenerator.GetBytes(4);
        return Convert.ToHexString(bytes).ToLowerInvariant();
    }

    private static IPAddress? FindLanAddress()
    {
        try
        {
            IPAddress? fallback = null;
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    if (IPAddress.IsLoopback(ua.Address)) continue;
                    fallback ??= ua.Address;
                    var ip = ua.Address.ToString();
                    if (ip.StartsWith("192.168.") || ip.StartsWith("10.")
                        || ip.StartsWith("172.16.") || ip.StartsWith("172.17.")
                        || ip.StartsWith("172.18.") || ip.StartsWith("172.19.")
                        || ip.StartsWith("172.2") || ip.StartsWith("172.30.")
                        || ip.StartsWith("172.31."))
                    {
                        return ua.Address;
                    }
                }
            }
            return fallback;
        }
        catch
        {
            return null;
        }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch
            {
                return;
            }
            _ = Task.Run(() => HandleAsync(client, token), token);
        }
    }

    private async Task HandleAsync(TcpClient client, CancellationToken token)
    {
        using (client)
        {
            try
            {
                var stream = client.GetStream();
                var requestLine = await ReadLineAsync(stream, token);
                if (string.IsNullOrEmpty(requestLine)) return;
                var parts = requestLine.Split(' ');
                if (parts.Length < 2) return;
                var method = parts[0].ToUpperInvariant();
                var rawTarget = parts[1];
                // Baca header (dan buang body bila ada Content-Length).
                var contentLength = 0;
                string? line;
                while (!string.IsNullOrEmpty(line = await ReadLineAsync(stream, token)))
                {
                    if (line.StartsWith("Content-Length:", StringComparison.OrdinalIgnoreCase)
                        && int.TryParse(line["Content-Length:".Length..].Trim(), out var cl))
                    {
                        contentLength = cl;
                    }
                }
                if (contentLength > 0)
                {
                    var buf = new byte[Math.Min(contentLength, 8192)];
                    var left = contentLength;
                    while (left > 0)
                    {
                        var n = await stream.ReadAsync(buf.AsMemory(0, Math.Min(buf.Length, left)), token);
                        if (n <= 0) break;
                        left -= n;
                    }
                }
                await RespondAsync(stream, method, rawTarget, token);
            }
            catch { /* koneksi putus di tengah — abaikan */ }
        }
    }

    private async Task RespondAsync(NetworkStream stream, string method, string rawTarget, CancellationToken token)
    {
        var uri = new Uri("http://x" + rawTarget);
        var query = ParseQuery(uri.Query);
        if (!query.TryGetValue("token", out var tokenValue) || tokenValue != Token)
        {
            await SendTextAsync(stream, 403, "Forbidden", "Token tidak valid.", token);
            return;
        }
        var segments = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries)
            .Select(s => Uri.UnescapeDataString(s)).ToList();
        if (segments.Any(s => s == ".." || s.Contains('/') || s.Contains('\\')))
        {
            await SendTextAsync(stream, 403, "Forbidden", "Jalur tidak diizinkan.", token);
            return;
        }
        var targetPath = Path.Combine(new[] { _root }.Concat(segments).ToArray());
        if (segments.Count == 0 || Directory.Exists(targetPath))
        {
            var dir = segments.Count == 0 ? _root : targetPath;
            var basePath = segments.Count == 0 ? "/" : "/" + string.Join("/", segments.Select(Uri.EscapeDataString)) + "/";
            await SendTextAsync(stream, 200, "OK", ListingHtml(dir, basePath), "text/html; charset=utf-8", token);
            return;
        }
        if (!File.Exists(targetPath))
        {
            await SendTextAsync(stream, 404, "Not Found", "Tidak ditemukan.", token);
            return;
        }
        if (method == "DELETE")
        {
            try { File.Delete(targetPath); } catch { }
            await SendTextAsync(stream, 200, "OK", "Dihapus.", token);
            return;
        }
        if (method != "GET" && method != "HEAD")
        {
            await SendTextAsync(stream, 405, "Method Not Allowed", "", token);
            return;
        }
        var name = segments[^1];
        var info = new FileInfo(targetPath);
        var headers = new Dictionary<string, string>
        {
            ["Content-Type"] = ContentType(name),
            ["Content-Disposition"] = "attachment; filename=\"" + Uri.EscapeDataString(name) + "\"",
            ["Content-Length"] = info.Length.ToString(),
        };
        await SendHeadersAsync(stream, 200, "OK", headers, token);
        if (method == "GET")
        {
            await using var fs = File.OpenRead(targetPath);
            await fs.CopyToAsync(stream, token);
        }
    }

    private string ListingHtml(string dir, string basePath)
    {
        var entries = new List<(string Name, bool IsDir, long Size)>();
        try
        {
            foreach (var d in Directory.EnumerateDirectories(dir))
                entries.Add((Path.GetFileName(d), true, 0));
            foreach (var f in Directory.EnumerateFiles(dir))
                entries.Add((Path.GetFileName(f), false, new FileInfo(f).Length));
        }
        catch { }
        entries.Sort((a, b) =>
        {
            if (a.IsDir != b.IsDir) return a.IsDir ? -1 : 1;
            return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
        });
        var esc = (string? s) => System.Net.WebUtility.HtmlEncode(s);
        var buf = new StringBuilder();
        buf.Append("<!doctype html><meta charset=\"utf-8\">");
        buf.Append("<title>MDM — Berbagi File</title>");
        buf.Append("<h1>MDM — Berbagi File</h1>");
        buf.Append("<p><a href=\"../?token=").Append(Token).Append("\">.. naik</a></p>");
        buf.Append("<ul>");
        foreach (var e in entries)
        {
            var href = basePath + Uri.EscapeDataString(e.Name) + "?token=" + Token;
            var size = e.IsDir ? " (folder)" : " (" + e.Size + " B)";
            buf.Append("<li><a href=\"").Append(href).Append("\">").Append(esc(e.Name)).Append("</a>").Append(size);
            if (!e.IsDir) buf.Append(" <a href=\"").Append(href).Append("\" download>[unduh]</a>");
            buf.Append("</li>");
        }
        buf.Append("</ul>");
        return buf.ToString();
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var map = new Dictionary<string, string>();
        if (query.StartsWith("?")) query = query[1..];
        foreach (var pair in query.Split('&', StringSplitOptions.RemoveEmptyEntries))
        {
            var eq = pair.IndexOf('=');
            if (eq < 0) map[Uri.UnescapeDataString(pair)] = "";
            else map[Uri.UnescapeDataString(pair[..eq])] = Uri.UnescapeDataString(pair[(eq + 1)..]);
        }
        return map;
    }

    private static string ContentType(string name)
    {
        var lower = name.ToLowerInvariant();
        if (lower.EndsWith(".mp4") || lower.EndsWith(".m4v")) return "video/mp4";
        if (lower.EndsWith(".webm")) return "video/webm";
        if (lower.EndsWith(".mkv")) return "video/x-matroska";
        if (lower.EndsWith(".mp3")) return "audio/mpeg";
        if (lower.EndsWith(".m4a")) return "audio/mp4";
        if (lower.EndsWith(".flac")) return "audio/flac";
        if (lower.EndsWith(".wav")) return "audio/wav";
        if (lower.EndsWith(".ogg") || lower.EndsWith(".opus")) return "audio/ogg";
        if (lower.EndsWith(".jpg") || lower.EndsWith(".jpeg")) return "image/jpeg";
        if (lower.EndsWith(".png")) return "image/png";
        if (lower.EndsWith(".gif")) return "image/gif";
        if (lower.EndsWith(".pdf")) return "application/pdf";
        if (lower.EndsWith(".zip")) return "application/zip";
        if (lower.EndsWith(".txt") || lower.EndsWith(".md")) return "text/plain";
        return "application/octet-stream";
    }

    private static async Task<string?> ReadLineAsync(NetworkStream stream, CancellationToken token)
    {
        var sb = new StringBuilder();
        var one = new byte[1];
        while (true)
        {
            var n = await stream.ReadAsync(one.AsMemory(0, 1), token);
            if (n <= 0) return sb.Length == 0 ? null : sb.ToString();
            var c = (char)one[0];
            if (c == '\n') break;
            if (c != '\r') sb.Append(c);
            if (sb.Length > 8192) return sb.ToString();
        }
        return sb.ToString();
    }

    private static async Task SendTextAsync(NetworkStream stream, int code, string reason, string body, CancellationToken token) =>
        await SendTextAsync(stream, code, reason, body, "text/plain; charset=utf-8", token);

    private static async Task SendTextAsync(NetworkStream stream, int code, string reason, string body, string contentType, CancellationToken token)
    {
        var bytes = Encoding.UTF8.GetBytes(body);
        await SendHeadersAsync(stream, code, reason, new Dictionary<string, string>
        {
            ["Content-Type"] = contentType,
            ["Content-Length"] = bytes.Length.ToString(),
        }, token);
        await stream.WriteAsync(bytes.AsMemory(0, bytes.Length), token);
    }

    private static async Task SendHeadersAsync(NetworkStream stream, int code, string reason, Dictionary<string, string> headers, CancellationToken token)
    {
        var sb = new StringBuilder();
        sb.Append("HTTP/1.1 ").Append(code).Append(' ').Append(reason).Append("\r\n");
        foreach (var kv in headers) sb.Append(kv.Key).Append(": ").Append(kv.Value).Append("\r\n");
        sb.Append("Connection: close\r\n\r\n");
        var bytes = Encoding.ASCII.GetBytes(sb.ToString());
        await stream.WriteAsync(bytes.AsMemory(0, bytes.Length), token);
    }
}
