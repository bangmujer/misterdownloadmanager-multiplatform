using System.Diagnostics;

namespace Mdm.Core;

/// <summary>
/// Input suara desktop (port iOS: voice input). Rekam mikrofon lewat ffmpeg
/// (Windows: dshow, cari perangkat audio pertama; Linux: pulse lalu alsa),
/// lalu transkrip lewat Whisper (provider OpenAI-compatible yang sama dengan
/// chat AI). ffmpeg TIDAK dibundel — bila tidak ada, StartRecordingAsync
/// kembalikan error yang jelas. Android tidak memakai file ini (SpeechRecognizer).
/// </summary>
public sealed class VoiceInput
{
    private Process? _recorder;
    private string? _wavPath;

    public bool IsRecording => _recorder != null && !_recorder.HasExited;

    /// <summary>Mulai rekam ke file WAV sementara. Kembalikan (ok, error).</summary>
    public async Task<(bool Ok, string? Error)> StartRecordingAsync()
    {
        if (IsRecording) return (false, "Masih merekam.");
        if (!MediaMerger.IsAvailable())
            return (false, "ffmpeg tidak ditemukan — install ffmpeg dulu untuk input suara.");
        _wavPath = Path.Combine(Path.GetTempPath(), "mdm-voice-" + Guid.NewGuid().ToString("N")[..8] + ".wav");
        string args;
        if (OperatingSystem.IsWindows())
        {
            var device = await FindWindowsMicAsync();
            if (device == null)
                return (false, "Tidak ada mikrofon yang ditemukan (ffmpeg dshow).");
            args = $"-y -f dshow -i audio=\"{device}\" -ac 1 -ar 16000 \"{_wavPath}\"";
        }
        else
        {
            // Coba PulseAudio dulu, lalu ALSA.
            args = $"-y -f pulse -i default -ac 1 -ar 16000 \"{_wavPath}\"";
        }
        _recorder = new Process
        {
            StartInfo = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = args,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true,
            },
        };
        try
        {
            _recorder.Start();
            // Linux: bila pulse gagal (tidak ada server), ffmpeg keluar seketika — coba alsa.
            await Task.Delay(500);
            if (_recorder.HasExited && !OperatingSystem.IsWindows())
            {
                _recorder.Dispose();
                _recorder = new Process
                {
                    StartInfo = new ProcessStartInfo
                    {
                        FileName = "ffmpeg",
                        Arguments = $"-y -f alsa -i default -ac 1 -ar 16000 \"{_wavPath}\"",
                        RedirectStandardInput = true,
                        RedirectStandardError = true,
                        UseShellExecute = false,
                        CreateNoWindow = true,
                    },
                };
                _recorder.Start();
                await Task.Delay(500);
                if (_recorder.HasExited)
                    return (false, "Tidak bisa merekam mikrofon (pulse/alsa gagal) — cek mikrofon + ffmpeg.");
            }
            return (true, null);
        }
        catch (Exception ex)
        {
            return (false, "Gagal mulai rekam: " + ex.Message);
        }
    }

    /// <summary>Berhenti rekam + transkrip. Kembalikan (teks, error).</summary>
    public async Task<(string? Text, string? Error)> StopAndTranscribeAsync(
        WhisperClient whisper, CancellationToken token = default)
    {
        if (_recorder == null) return (null, "Tidak sedang merekam.");
        try
        {
            // 'q' di stdin = berhenti rapi (ffmpeg menulis trailer WAV).
            await _recorder.StandardInput.WriteLineAsync("q");
            var exited = _recorder.WaitForExit(3000);
            if (!exited) _recorder.Kill();
        }
        catch { try { _recorder.Kill(); } catch { } }
        finally { _recorder.Dispose(); _recorder = null; }
        if (_wavPath == null || !File.Exists(_wavPath))
            return (null, "Rekaman tidak terbentuk.");
        var result = await whisper.TranscribeAsync(_wavPath, token: token);
        try { File.Delete(_wavPath); } catch { }
        _wavPath = null;
        return result;
    }

    public void CancelRecording()
    {
        try { _recorder?.Kill(); } catch { }
        try { _recorder?.Dispose(); } catch { }
        _recorder = null;
        if (_wavPath != null) { try { File.Delete(_wavPath); } catch { } _wavPath = null; }
    }

    /// <summary>Cari perangkat audio pertama lewat `ffmpeg -f dshow -list_devices` (stderr).</summary>
    private static async Task<string?> FindWindowsMicAsync()
    {
        try
        {
            using var p = new Process
            {
                StartInfo = new ProcessStartInfo
                {
                    FileName = "ffmpeg",
                    Arguments = "-f dshow -list_devices true -i dummy",
                    RedirectStandardError = true,
                    UseShellExecute = false,
                    CreateNoWindow = true,
                },
            };
            p.Start();
            var stderr = await p.StandardError.ReadToEndAsync();
            await p.WaitForExitAsync();
            var inAudio = false;
            foreach (var line in stderr.Split('\n'))
            {
                if (line.Contains("DirectShow audio devices")) { inAudio = true; continue; }
                if (line.Contains("DirectShow video devices")) inAudio = false;
                if (inAudio && line.Contains('"'))
                {
                    var start = line.IndexOf('"') + 1;
                    var end = line.IndexOf('"', start);
                    if (end > start) return line[start..end];
                }
            }
            return null;
        }
        catch
        {
            return null;
        }
    }
}
