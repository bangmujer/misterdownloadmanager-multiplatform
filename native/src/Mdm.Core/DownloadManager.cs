using System.Text.Json;

namespace Mdm.Core;

public enum DownloadStatus { Queued, Downloading, Paused, Completed, Failed }

/// <summary>Satu pekerjaan unduhan (port Dart DownloadJob). JSON-nya kompatibel dengan antrean Flutter.</summary>
public sealed class DownloadJob
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Title { get; set; } = "file";
    public string Url { get; set; } = "";
    public string Ext { get; set; } = "";
    public long Size { get; set; }
    public string PlatformLabel { get; set; } = "";
    public string Quality { get; set; } = "";
    public bool IsMegaEncrypted { get; set; }
    public string? MegaNodeId { get; set; }

    /// <summary>Kunci MEGA (32 byte) sebagai base64 — tersimpan lokal di file antrean, sama seperti Flutter.</summary>
    public string? MegaKeyB64 { get; set; }
    public string? FilePath { get; set; }
    public long Received { get; set; }
    public DownloadStatus Status { get; set; } = DownloadStatus.Queued;
    public string? Error { get; set; }

    /// <summary>Waktu job dibuat (untuk sortir Terbaru/Terlama, paritas v1.1.20).</summary>
    public DateTime CreatedAt { get; set; } = DateTime.UtcNow;

    /// <summary>Kecepatan sesaat (byte/detik), dihitung dari jendela 500 ms.</summary>
    public long SpeedBps { get; set; }

    public double Progress => Size > 0 ? Math.Clamp((double)Received / Size, 0, 1) : 0;
}

/// <summary>
/// Antrean unduhan (port Dart DownloadManager):
/// maks 3 unduhan jalan bareng, sisanya antre. Jeda/lanjut memakai
/// Range-append ke file parsial (MEGA selalu mulai ulang dari 0 karena
/// cipher-nya bergantung pada offset byte; dekripsi AES-128-CTR-nya ada
/// di MegaCrypto/MegaClient, slice 3 Platform). Antrean yang belum selesai tersimpan di file
/// JSON lokal dan dipulihkan saat app dibuka lagi (status jalan → jeda).
/// UI-agnostik: beri tahu perubahan lewat event JobsChanged; UI yang
/// mengatur Dispatcher/Invoke-nya sendiri (WPF: Dispatcher, GTK: Application.Invoke).
/// </summary>
public sealed class DownloadManager
{
    private readonly DownloadEngine _engine = new();
    private readonly Dictionary<string, CancellationTokenSource> _tokens = new();
    private readonly HashSet<string> _pausing = new();
    private readonly HashSet<string> _cancelling = new();
    private readonly object _lock = new();
    private DateTime _lastNotify = DateTime.MinValue;

    public int MaxConcurrent { get; set; } = 3;
    public int Connections
    {
        get => _engine.Connections;
        set => _engine.Connections = value;
    }

    public List<DownloadJob> Jobs { get; } = new();

    /// <summary>Naik tiap ada perubahan status/progres (dibatasi 250 ms untuk progres).</summary>
    public event Action? JobsChanged;

    public void Load()
    {
        try
        {
            var file = DownloadPaths.QueueFile;
            if (!File.Exists(file)) return;
            var json = File.ReadAllText(file);
            var list = JsonSerializer.Deserialize<List<DownloadJob>>(json) ?? [];
            lock (_lock)
            {
                Jobs.Clear();
                foreach (var job in list)
                {
                    if (job.Status == DownloadStatus.Completed) continue;
                    // Status jalan saat app mati → jeda (pola Dart).
                    if (job.Status == DownloadStatus.Downloading) job.Status = DownloadStatus.Paused;
                    if (job.FilePath != null && job.Received > 0 && !File.Exists(job.FilePath))
                        job.Received = 0;
                    job.SpeedBps = 0;
                    Jobs.Add(job);
                }
            }
            Notify();
        }
        catch
        {
            // Antrean rusak bukan alasan app crash — mulai dari antrean kosong.
        }
    }

    private void Save()
    {
        try
        {
            List<DownloadJob> open;
            lock (_lock)
            {
                open = Jobs.Where(j => j.Status != DownloadStatus.Completed).ToList();
            }
            File.WriteAllText(DownloadPaths.QueueFile, JsonSerializer.Serialize(open));
        }
        catch
        {
            // Gagal simpan antrean bukan alasan app crash.
        }
    }

    private void Notify() => JobsChanged?.Invoke();

    private void NotifyThrottled()
    {
        var now = DateTime.UtcNow;
        if ((now - _lastNotify).TotalMilliseconds < 250) return;
        _lastNotify = now;
        Notify();
    }

    public DownloadJob Enqueue(
        string title,
        string url,
        string ext = "",
        long size = 0,
        string platformLabel = "",
        string quality = "",
        bool isMegaEncrypted = false,
        string? megaNodeId = null,
        string? megaKeyB64 = null)
    {
        var job = new DownloadJob
        {
            Id = DateTime.UtcNow.Ticks.ToString(),
            Title = title,
            Url = url,
            Ext = ext,
            Size = size,
            PlatformLabel = platformLabel,
            Quality = quality,
            IsMegaEncrypted = isMegaEncrypted,
            MegaNodeId = megaNodeId,
            MegaKeyB64 = megaKeyB64,
        };
        lock (_lock) Jobs.Insert(0, job);
        Save();
        Notify();
        Pump();
        return job;
    }

    public void Pause(DownloadJob job)
    {
        if (job.Status != DownloadStatus.Downloading) return;
        _pausing.Add(job.Id);
        if (_tokens.TryGetValue(job.Id, out var cts)) cts.Cancel();
    }

    public void Resume(DownloadJob job)
    {
        if (job.Status != DownloadStatus.Paused && job.Status != DownloadStatus.Failed) return;
        if (job.IsMegaEncrypted)
        {
            // MEGA: cipher bergantung pada offset — mulai ulang dari 0.
            job.Received = 0;
            job.FilePath = null;
        }
        job.Error = null;
        job.Status = DownloadStatus.Queued;
        Save();
        Notify();
        Pump();
    }

    public void Cancel(DownloadJob job)
    {
        if (job.Status == DownloadStatus.Downloading)
        {
            _cancelling.Add(job.Id);
            if (_tokens.TryGetValue(job.Id, out var cts)) cts.Cancel();
            return;
        }
        RemoveJob(job);
    }

    private void RemoveJob(DownloadJob job)
    {
        lock (_lock) Jobs.Remove(job);
        if (job.FilePath != null)
        {
            TryDelete(job.FilePath);
            TryDelete(job.FilePath + ".enc");
        }
        Save();
        Notify();
    }

    /// <summary>Jeda semua unduhan yang sedang berjalan (paritas v1.1.20: Jeda Semua).</summary>
    public void PauseAll()
    {
        List<DownloadJob> running;
        lock (_lock) running = Jobs.Where(j => j.Status == DownloadStatus.Downloading).ToList();
        foreach (var job in running) Pause(job);
    }

    /// <summary>Lanjutkan semua yang dijeda + coba lagi semua yang gagal (paritas v1.1.20: Lanjutkan Semua).</summary>
    public void StartAll()
    {
        List<DownloadJob> stalled;
        lock (_lock) stalled = Jobs.Where(j => j.Status == DownloadStatus.Paused || j.Status == DownloadStatus.Failed).ToList();
        foreach (var job in stalled) Resume(job);
    }

    public void ClearCompleted()
    {
        lock (_lock) Jobs.RemoveAll(j => j.Status == DownloadStatus.Completed);
        Save();
        Notify();
    }

    private void Pump()
    {
        int running;
        DownloadJob? next;
        lock (_lock)
        {
            running = Jobs.Count(j => j.Status == DownloadStatus.Downloading);
            next = Jobs.FirstOrDefault(j => j.Status == DownloadStatus.Queued);
        }
        if (running >= MaxConcurrent || next == null) return;
        _ = RunAsync(next);
    }

    private async Task RunAsync(DownloadJob job)
    {
        job.Status = DownloadStatus.Downloading;
        job.Error = null;
        var cts = new CancellationTokenSource();
        _tokens[job.Id] = cts;
        Notify();

        var startedAt = DateTime.UtcNow;
        var lastReceived = job.Received;
        var lastAt = startedAt;
        void OnProgress(long received, long total)
        {
            job.Received = received;
            if (total > 0) job.Size = total;
            var now = DateTime.UtcNow;
            var dt = (now - lastAt).TotalMilliseconds;
            if (dt > 500)
            {
                job.SpeedBps = (long)((received - lastReceived) * 1000 / dt);
                lastReceived = received;
                lastAt = now;
            }
            NotifyThrottled();
        }
        var progress = new Progress<(long Downloaded, long Total)>(
            t => OnProgress(t.Downloaded, t.Total));

        try
        {
            if (job.IsMegaEncrypted)
            {
                // MEGA (slice 3): minta link langsung + nama asli dari API,
                // unduh ciphertext, lalu dekripsi AES-128-CTR ke file final.
                await DownloadMegaAsync(job, progress, cts.Token);
                if (job.Status == DownloadStatus.Downloading) MarkCompleted(job);
                return;
            }
            job.FilePath ??= TargetPathFor(job);
            if (job.Received > 0 && job.Size > 0 && File.Exists(job.FilePath))
            {
                // Sinkronkan dengan ukuran file di disk (sumber kebenaran
                // setelah app mati mendadak di tengah tulis).
                job.Received = new FileInfo(job.FilePath).Length;
                if (job.Received >= job.Size)
                {
                    MarkCompleted(job);
                    return;
                }
            }
            // DownloadEngine menangani sendiri server yang berbohong soal Range
            // (probe bilang dukung, segmen dijawab 200): mulai ulang single-connection.
            await _engine.DownloadAsync(job.Url, job.FilePath!, progress, cts.Token);
            if (job.Status == DownloadStatus.Downloading) MarkCompleted(job);
        }
        catch (OperationCanceledException)
        {
            if (_cancelling.Remove(job.Id))
            {
                RemoveJob(job);
                Pump();
                return;
            }
            _pausing.Remove(job.Id);
            job.Status = job.Received > 0 ? DownloadStatus.Paused : DownloadStatus.Queued;
            job.SpeedBps = 0;
        }
        catch (Exception ex)
        {
            job.Status = DownloadStatus.Failed;
            job.Error = ex.Message;
            job.SpeedBps = 0;
        }
        finally
        {
            _tokens.Remove(job.Id);
            Save();
            Notify();
            Pump();
        }
    }

    private async Task DownloadMegaAsync(
        DownloadJob job, IProgress<(long Downloaded, long Total)> progress, CancellationToken token)
    {
        byte[] key;
        string nodeId;
        if (!string.IsNullOrEmpty(job.MegaKeyB64) && !string.IsNullOrEmpty(job.MegaNodeId))
        {
            key = Convert.FromBase64String(job.MegaKeyB64);
            nodeId = job.MegaNodeId;
        }
        else
        {
            var link = MegaClient.ParseLink(new Uri(job.Url))
                ?? throw new InvalidOperationException("Link MEGA tidak dikenali (id / kunci hilang).");
            key = link.Key;
            nodeId = link.NodeId;
        }
        var info = await MegaClient.FileInfoAsync(new MegaLink(nodeId, key), token);
        job.Title = info.Name;
        job.Size = info.Size;
        job.FilePath ??= TargetPathFor(job);
        var encPath = job.FilePath + ".enc";
        // Ciphertext boleh multi-koneksi — dekripsi jalan terpisah di file lengkap.
        await _engine.DownloadAsync(info.DownloadUrl, encPath, progress, token);
        await MegaClient.DecryptFileAsync(encPath, job.FilePath, key, null, token);
        try { File.Delete(encPath); } catch { }
        job.Received = info.Size > 0 ? info.Size : new FileInfo(job.FilePath).Length;
    }

    private void MarkCompleted(DownloadJob job)
    {
        job.Status = DownloadStatus.Completed;
        job.SpeedBps = 0;
        var size = job.Size > 0 ? job.Size : job.Received;
        HistoryStore.Add(new HistoryItem(
            job.Title, job.Url, job.FilePath ?? "", size, DateTime.Now, job.PlatformLabel));
    }

    private string TargetPathFor(DownloadJob job)
    {
        var name = DownloadPaths.SanitizeName(job.Title);
        if (!name.EndsWith("." + job.Ext, StringComparison.OrdinalIgnoreCase)
            && job.Ext.Length > 0 && job.Ext != "bin")
        {
            name = $"{name}.{job.Ext}";
        }
        return DownloadPaths.UniqueTargetPath(name);
    }

    private static void TryDelete(string path)
    {
        try
        {
            if (File.Exists(path)) File.Delete(path);
        }
        catch
        {
            // File terkunci/hilang bukan alasan antrean berhenti.
        }
    }
}
