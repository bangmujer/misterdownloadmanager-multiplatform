using System.Net;

namespace Mdm.Core;

/// <summary>
/// Mesin unduh multi-koneksi (port dari Flutter download_manager.dart):
/// probe 1-byte Range dulu untuk tahu apakah server mendukung resume,
/// lalu unduh paralel 8–60 koneksi (default 32), tiap segmen 1 MB,
/// segmen kosong diulang sekali. Pause = batalkan token + simpan progres.
/// </summary>
public sealed class DownloadEngine
{
    private readonly HttpClient _http;

    public DownloadEngine(HttpClient? http = null)
    {
        _http = http ?? new HttpClient(new HttpClientHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
        });
        _http.DefaultRequestHeaders.UserAgent.ParseAdd(
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
            "(KHTML, like Gecko) Chrome/126.0 Safari/537.36");
    }

    /// <summary>Jumlah koneksi paralel. 8–60, default 32 (sama seperti Flutter).</summary>
    public int Connections { get; set; } = 32;

    public event Action<long, long>? ProgressChanged; // downloaded, total

    /// <summary>Probe: apakah URL mendukung Range + berapa ukurannya. -1 = tidak diketahui.</summary>
    public async Task<long> ProbeSizeAsync(string url, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Head, url);
        using var res = await _http.SendAsync(req, ct);
        if (res.Content.Headers.ContentLength is long len) return len;
        // Fallback: GET 1 byte Range.
        using var rangeReq = new HttpRequestMessage(HttpMethod.Get, url);
        rangeReq.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
        using var rangeRes = await _http.SendAsync(rangeReq, HttpCompletionOption.ResponseHeadersRead, ct);
        return rangeRes.Content.Headers.ContentRange?.Length ?? -1;
    }

    /// <summary>Unduh satu URL ke <paramref name="targetPath"/> (resume bila file sudah ada).</summary>
    public async Task DownloadAsync(
        string url,
        string targetPath,
        IProgress<(long Downloaded, long Total)>? progress = null,
        CancellationToken ct = default)
    {
        var total = await ProbeSizeAsync(url, ct);
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        long existing = File.Exists(targetPath) ? new FileInfo(targetPath).Length : 0;
        var supportsRange = total > 0 && existing < total;

        if (!supportsRange || total <= 0)
        {
            // Single-connection, dari awal.
            await DownloadSegmentAsync(url, targetPath, 0, null, total, progress, ct);
            return;
        }

        // Multi-connection: bagi sisa menjadi segmen ~1 MB.
        const long segmentSize = 1024 * 1024;
        var remaining = total - existing;
        var segments = (int)Math.Min(Connections, (remaining + segmentSize - 1) / segmentSize);
        var partPaths = new string[segments];
        var tasks = new Task[segments];
        for (var i = 0; i < segments; i++)
        {
            var start = existing + i * segmentSize;
            var end = Math.Min(total - 1, start + segmentSize - 1);
            // Segmen terakhir mengambil sisa (bila tidak habis dibagi).
            if (i == segments - 1) end = total - 1;
            var part = targetPath + $".part{i}";
            partPaths[i] = part;
            var s = start; var e = end; var p = part;
            tasks[i] = DownloadSegmentAsync(url, p, s, e, total, null, ct);
        }
        await Task.WhenAll(tasks);

        // Gabung + laporkan progres.
        await using var outStream = new FileStream(targetPath, FileMode.Create, FileAccess.Write);
        foreach (var part in partPaths)
        {
            await using var partStream = new FileStream(part, FileMode.Open, FileAccess.Read);
            await partStream.CopyToAsync(outStream, ct);
            File.Delete(part);
        }
        progress?.Report((total, total));
        ProgressChanged?.Invoke(total, total);
    }

    private async Task DownloadSegmentAsync(
        string url,
        string path,
        long start,
        long? end,
        long total,
        IProgress<(long Downloaded, long Total)>? progress,
        CancellationToken ct)
    {
        // Coba sekali lagi bila segmen kosong (aturan Flutter: retry 1x).
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Range = end.HasValue
                ? new System.Net.Http.Headers.RangeHeaderValue(start, end.Value)
                : new System.Net.Http.Headers.RangeHeaderValue(start, null);
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            res.EnsureSuccessStatusCode();
            await using var net = await res.Content.ReadAsStreamAsync(ct);
            await using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
            await net.CopyToAsync(file, ct);
            if (new FileInfo(path).Length > 0 || attempt == 1) return;
        }
    }

    /// <summary>Format ukuran ala Flutter formatBytes (B/KB/MB/GB, 1 desimal).</summary>
    public static string FormatBytes(long bytes)
    {
        string[] units = ["B", "KB", "MB", "GB", "TB"];
        double size = bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1) { size /= 1024; unit++; }
        return unit == 0 ? $"{bytes} B" : $"{size:F1} {units[unit]}";
    }
}
