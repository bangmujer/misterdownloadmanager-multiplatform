using System.Diagnostics;

namespace Mdm.Core;

/// <summary>Hasil penyiapan lampiran video/ZIP (port iOS: lampiran video + ZIP).</summary>
public sealed class PreparedAttachment
{
    /// <summary>Frame kunci video sebagai lampiran gambar (maks 3, 0/30/60 detik).</summary>
    public List<AiAttachment> Images { get; } = new();
    /// <summary>Transkrip 90 detik pertama video, atau teks hasil ekstrak ZIP.</summary>
    public string? TextContent { get; set; }
}

/// <summary>
/// Lampiran video + ZIP untuk AI (port iOS: video attachments — frame kunci +
/// transkrip 90 detik pertama, tanpa pemutaran video di chat; ZIP — ekstrak
/// teks dari entri). Video butuh ffmpeg (desktop) + endpoint Whisper untuk
/// transkrip; bila salah satu tidak ada, frame/transkrip dilewati dengan
/// catatan jujur di TextContent, bukan gagal total.
/// </summary>
public static class AttachmentProcessor
{
    private const int MaxTextPerFile = 100 * 1024;
    private const int MaxTextTotal = 500 * 1024;
    private static readonly string[] TextExtensions =
        { ".txt", ".md", ".json", ".csv", ".log", ".py", ".js", ".dart", ".swift", ".xml", ".html", ".css" };

    /// <summary>Siapkan video: 3 frame kunci + transkrip 90 detik pertama (bila Whisper tersedia).</summary>
    public static async Task<PreparedAttachment> PrepareVideoAsync(
        string path, WhisperClient? whisper = null, CancellationToken token = default)
    {
        var result = new PreparedAttachment();
        var tmp = Path.Combine(Path.GetTempPath(), "mdm-vid-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(tmp);
        try
        {
            if (MediaMerger.IsAvailable())
            {
                // 3 frame: 0, 30, 60 detik.
                for (var i = 0; i < 3; i++)
                {
                    var frame = Path.Combine(tmp, $"frame{i}.jpg");
                    var ok = await RunFfmpegAsync(
                        $"-y -ss {i * 30} -i \"{path}\" -frames:v 1 -q:v 4 \"{frame}\"", token);
                    if (ok && File.Exists(frame))
                    {
                        result.Images.Add(new AiAttachment
                        {
                            Name = $"frame-{i * 30}s.jpg",
                            Mime = "image/jpeg",
                            B64 = Convert.ToBase64String(await File.ReadAllBytesAsync(frame, token)),
                        });
                    }
                }
                if (whisper != null && whisper.Configured)
                {
                    var audio = Path.Combine(tmp, "audio.wav");
                    var ok = await RunFfmpegAsync(
                        $"-y -t 90 -i \"{path}\" -vn -ac 1 -ar 16000 \"{audio}\"", token);
                    if (ok && File.Exists(audio))
                    {
                        var (text, error) = await whisper.TranscribeAsync(audio, token: token);
                        if (text != null) result.TextContent = "Transkrip 90 detik pertama video:\n" + text;
                        else result.TextContent = "Transkrip video tidak tersedia: " + error;
                    }
                }
                else if (result.Images.Count == 0)
                {
                    result.TextContent = "Video tidak bisa diproses (ffmpeg tidak ditemukan).";
                }
            }
            else
            {
                result.TextContent = "Video tidak bisa diproses — install ffmpeg dulu untuk frame + transkrip.";
            }
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
        return result;
    }

    /// <summary>Siapkan ZIP: ekstrak teks dari entri teks (maks 100 KB/file, 500 KB total).</summary>
    public static async Task<PreparedAttachment> PrepareZipAsync(string path, CancellationToken token = default)
    {
        var result = new PreparedAttachment();
        var tmp = Path.Combine(Path.GetTempPath(), "mdm-zip-" + Guid.NewGuid().ToString("N")[..8]);
        try
        {
            var files = ArchiveExtractor.Extract(path, tmp);
            var sb = new System.Text.StringBuilder();
            var total = 0;
            foreach (var file in files.OrderBy(f => f))
            {
                token.ThrowIfCancellationRequested();
                var ext = Path.GetExtension(file).ToLowerInvariant();
                if (!TextExtensions.Contains(ext)) continue;
                var info = new FileInfo(file);
                if (info.Length > MaxTextPerFile) continue;
                var text = await File.ReadAllTextAsync(file, token);
                if (total + text.Length > MaxTextTotal) break;
                total += text.Length;
                sb.AppendLine($"=== {Path.GetFileName(file)} ===");
                sb.AppendLine(text);
            }
            result.TextContent = sb.Length > 0
                ? $"Isi teks dari {Path.GetFileName(path)}:\n{sb}"
                : "ZIP tidak berisi file teks yang bisa dibaca (atau semuanya di atas 100 KB).";
        }
        catch (Exception ex)
        {
            result.TextContent = "ZIP tidak bisa dibaca: " + ex.Message;
        }
        finally
        {
            try { Directory.Delete(tmp, recursive: true); } catch { }
        }
        return result;
    }

    private static async Task<bool> RunFfmpegAsync(string args, CancellationToken token)
    {
        try
        {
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
            p.Start();
            await p.WaitForExitAsync(token);
            return p.ExitCode == 0;
        }
        catch
        {
            return false;
        }
    }
}
