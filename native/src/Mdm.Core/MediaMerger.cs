using System.Diagnostics;

namespace Mdm.Core;

/// <summary>
/// Gabung trek video-only + audio-only jadi satu MP4 (port iOS: merge DASH
/// via AVFoundation passthrough — di sini via ffmpeg, tanpa re-encode).
/// ffmpeg TIDAK dibundel: dipakai yang sudah terpasang di sistem
/// (Windows: `ffmpeg` di PATH; Linux: paket ffmpeg). Kalau tidak ada,
/// IsAvailable() false dan UI menampilkan pesan install, bukan gagal diam-diam.
/// Android tidak memakai file ini — MediaMuxer (lihat MediaMerger.kt).
/// </summary>
public static class MediaMerger
{
    /// <summary>Cari ffmpeg di PATH (cek `ffmpeg -version` cepat, timeout 5 dtk).</summary>
    public static bool IsAvailable()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = "-version",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            if (p == null) return false;
            return p.WaitForExit(5000) && p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }

    /// <summary>
    /// Gabung <paramref name="videoPath"/> + <paramref name="audioPath"/> ke
    /// <paramref name="outputPath"/> (stream copy, tanpa re-encode).
    /// Kembalikan true bila sukses; bila gagal, <paramref name="error"/> berisi
    /// baris terakhir stderr ffmpeg.
    /// </summary>
    public static async Task<(bool Ok, string? Error)> MergeAsync(
        string videoPath, string audioPath, string outputPath, CancellationToken token = default)
    {
        if (!IsAvailable())
            return (false, "ffmpeg tidak ditemukan — install ffmpeg dulu untuk gabung video+audio.");
        var args = $"-y -i \"{videoPath}\" -i \"{audioPath}\" -c copy -movflags +faststart \"{outputPath}\"";
        using var p = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = args,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        try
        {
            p.Start();
            var stderr = await p.StandardError.ReadToEndAsync(token);
            await p.WaitForExitAsync(token);
            if (p.ExitCode != 0)
            {
                var last = stderr.Split('\n', StringSplitOptions.RemoveEmptyEntries).LastOrDefault()
                    ?? "ffmpeg gagal tanpa pesan.";
                return (false, last.Trim());
            }
            return File.Exists(outputPath) ? (true, null) : (false, "File hasil merge tidak terbentuk.");
        }
        catch (OperationCanceledException)
        {
            try { p.Kill(); } catch { }
            throw;
        }
    }
}
