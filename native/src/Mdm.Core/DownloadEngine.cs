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

    /// <summary>
    /// Probe ala Dart probeUrl: GET 1-byte Range — membuktikan dukungan Range
    /// SEKALIGUS ukuran total. -1 = ukuran tidak diketahui.
    /// </summary>
    public async Task<(long Total, bool AcceptRanges)> ProbeAsync(string url, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.Range = new System.Net.Http.Headers.RangeHeaderValue(0, 0);
        using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
        var total = res.Content.Headers.ContentRange?.Length
            ?? res.Content.Headers.ContentLength ?? -1;
        var accept = res.StatusCode == HttpStatusCode.PartialContent
            || (res.Headers.TryGetValues("Accept-Ranges", out var values)
                && values.Any(v => v.Contains("bytes", StringComparison.OrdinalIgnoreCase)));
        return (total, accept);
    }

    /// <summary>Probe: apakah URL mendukung Range + berapa ukurannya. -1 = tidak diketahui.</summary>
    public async Task<long> ProbeSizeAsync(string url, CancellationToken ct = default)
    {
        var (total, _) = await ProbeAsync(url, ct);
        return total;
    }

    /// <summary>Unduh satu URL ke <paramref name="targetPath"/> (resume bila file sudah ada).</summary>
    public async Task DownloadAsync(
        string url,
        string targetPath,
        IProgress<(long Downloaded, long Total)>? progress = null,
        CancellationToken ct = default)
    {
        var (total, acceptRanges) = await ProbeAsync(url, ct);
        var dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        long existing = File.Exists(targetPath) ? new FileInfo(targetPath).Length : 0;
        var supportsRange = acceptRanges && total > 0 && existing < total;

        if (!supportsRange || total <= 0)
        {
            // Single-connection, dari awal (FileMode.Create menimpa file parsial bila ada).
            long singleReceived = 0;
            await DownloadSegmentAsync(
                url, targetPath, 0, null,
                b => progress?.Report((singleReceived += b, total)), ct);
            return;
        }

        // Multi-connection: bagi sisa menjadi segmen ~1 MB.
        const long segmentSize = 1024 * 1024;
        var remaining = total - existing;
        var segments = (int)Math.Min(Connections, (remaining + segmentSize - 1) / segmentSize);
        var partPaths = new string[segments];

        // Progres agregat: tiap segmen melaporkan byte-nya, manager melihat total berjalan.
        long receivedSoFar = existing;
        void OnSegmentBytes(long b)
        {
            var r = Interlocked.Add(ref receivedSoFar, b);
            progress?.Report((r, total));
        }

        try
        {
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
                tasks[i] = DownloadSegmentAsync(url, p, s, e, OnSegmentBytes, ct);
            }
            await Task.WhenAll(tasks);
        }
        catch (InvalidOperationException ex) when (ex.Message.Contains("Range diabaikan"))
        {
            // Server berbohong soal Range (probe bilang dukung, segmen dijawab 200
            // berisi file penuh): buang semua .part, unduh ulang single-connection
            // tanpa Range dari 0 (pola Dart: mulai ulang dari 0).
            foreach (var part in partPaths)
            {
                try { if (File.Exists(part)) File.Delete(part); } catch { }
            }
            // Hitung progres dari 0 lagi: single download menimpa file parsial.
            Interlocked.Exchange(ref receivedSoFar, 0);
            await DownloadSegmentAsync(url, targetPath, 0, null, OnSegmentBytes, ct);
            progress?.Report((total, total));
            ProgressChanged?.Invoke(total, total);
            return;
        }

        // Gabung: PERTAHANKAN prefix yang sudah ada (resume), lalu tempel tiap part.
        // (Sebelumnya: FileMode.Create menimpa target sehingga prefix hilang — bug resume.)
        await using var outStream = new FileStream(targetPath, FileMode.OpenOrCreate, FileAccess.Write);
        outStream.Seek(existing, SeekOrigin.Begin);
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
        Action<long>? onBytes,
        CancellationToken ct)
    {
        // Coba sekali lagi bila segmen kosong (aturan Flutter: retry 1x).
        for (var attempt = 0; attempt < 2; attempt++)
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            // Range HANYA bila memang resume/chunk (start > 0 atau end ditentukan).
            // Unduhan tunggal dari 0 tidak memakai Range — server yang tidak
            // mendukung Range menjawab 200 dengan isi penuh, itu sah di sini.
            var rangeRequested = end.HasValue || start > 0;
            if (rangeRequested)
            {
                req.Headers.Range = end.HasValue
                    ? new System.Net.Http.Headers.RangeHeaderValue(start, end.Value)
                    : new System.Net.Http.Headers.RangeHeaderValue(start, null);
            }
            using var res = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct);
            if (rangeRequested && res.StatusCode == HttpStatusCode.OK)
            {
                // Server mengabaikan Range (jawab 200, bukan 206): isi yang datang
                // adalah file penuh, bukan segmen — jangan tulis ke .part.
                // DownloadAsync menangkap ini dan mulai ulang single-connection dari 0.
                throw new InvalidOperationException("Range diabaikan server (HTTP 200, bukan 206).");
            }
            res.EnsureSuccessStatusCode();
            await using var net = await res.Content.ReadAsStreamAsync(ct);
            await using var file = new FileStream(path, FileMode.Create, FileAccess.Write);
            // Salin manual per chunk supaya progres bisa dilaporkan per byte masuk
            // (CopyToAsync tidak memberi callback per chunk).
            var buffer = new byte[81920];
            long landed = 0;
            int read;
            while ((read = await net.ReadAsync(buffer, ct)) > 0)
            {
                await file.WriteAsync(buffer.AsMemory(0, read), ct);
                landed += read;
                onBytes?.Invoke(read);
            }
            if (landed > 0 || attempt == 1) return;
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
