using MonoTorrent;
using MonoTorrent.Client;

namespace Mdm.Core;

/// <summary>Metadata torrent: nama, ukuran total, daftar file, tracker, infohash.</summary>
public sealed class TorrentMeta
{
    public TorrentMeta(string name, long totalSize, List<(string Path, long Size)> files,
        List<string> announce, string infoHashHex)
    {
        Name = name; TotalSize = totalSize; Files = files; Announce = announce; InfoHashHex = infoHashHex;
    }
    public string Name { get; }
    public long TotalSize { get; }
    public List<(string Path, long Size)> Files { get; }
    public List<string> Announce { get; }
    public string InfoHashHex { get; }
}

/// <summary>
/// Torrent (port Dart torrent_client.dart) via MonoTorrent 2.0.7 — klien
/// BitTorrent penuh: banyak peer, DHT, uTP, magnet (metadata via DHT),
/// tracker HTTP + UDP. API 2.0.7 dibuktikan via reflection probe
/// (ClientEngine.AddAsync / DownloadMetadataAsync / Torrent.Load /
/// MagnetLink.Parse — namespace MonoTorrent, bukan MonoTorrent.Common).
/// </summary>
public static class TorrentClient
{
    public static TorrentMeta MetaFromTorrent(Torrent t)
    {
        var files = new List<(string Path, long Size)>();
        foreach (TorrentFile f in t.Files) files.Add((f.Path, f.Length));
        var announce = t.AnnounceUrls.SelectMany(tier => tier).ToList();
        return new TorrentMeta(t.Name, t.Size, files, announce, t.InfoHash.ToHex().ToLowerInvariant());
    }

    public static TorrentMeta ParseTorrentBytes(byte[] bytes)
        => MetaFromTorrent(Torrent.Load(bytes));

    /// <summary>Parse magnet: infoHash (hex 40 atau base32), nama, tracker.</summary>
    public static (string InfoHashHex, string? Name, List<string> Trackers)? ParseMagnet(string magnet)
    {
        if (!MagnetLink.TryParse(magnet, out var link) || link == null) return null;
        return (link.InfoHash.ToHex().ToLowerInvariant(), link.Name, link.AnnounceUrls.ToList());
    }
}

/// <summary>
/// Satu unduhan torrent (file .torrent atau magnet). Mesin MonoTorrent
/// dibuat per unduhan; progres dipoll tiap 500 ms (pola Dart).
/// </summary>
public sealed class TorrentDownload : IAsyncDisposable
{
    private readonly TorrentMeta _meta;
    private readonly string _saveDir;
    private ClientEngine? _engine;
    private TorrentManager? _manager;
    private Timer? _poll;
    private bool _disposed;

    public TorrentDownload(TorrentMeta meta, string saveDir)
    {
        _meta = meta;
        _saveDir = saveDir;
    }

    public TorrentMeta Meta => _meta;
    public double Progress { get; private set; }
    public long Downloaded { get; private set; }
    public double SpeedBps { get; private set; }
    public int Peers { get; private set; }
    public TorrentState State => _manager?.State ?? TorrentState.Stopped;
    public bool IsRunning => _manager != null && _manager.State == TorrentState.Downloading;

    /// <summary>Naik tiap ada perubahan progres (dipoll 500 ms).</summary>
    public event Action? ProgressChanged;

    private ClientEngine CreateEngine()
    {
        Directory.CreateDirectory(_saveDir);
        var cacheDir = Path.Combine(DownloadPaths.AppDataFolder, "torrent-cache");
        Directory.CreateDirectory(cacheDir);
        var engine = new ClientEngine(new EngineSettingsBuilder
        {
            ListenPort = 0,
            AllowPortForwarding = false,
            CacheDirectory = cacheDir,
        }.ToSettings());
        return engine;
    }

    private async Task StartDhtQuietlyAsync(ClientEngine engine)
    {
        try { await engine.DhtEngine.StartAsync(); }
        catch (Exception ex) { MdmDebug.Log("Torrent: DHT gagal start (" + ex.Message + ") — lanjut via tracker."); }
    }

    private void StartPolling()
    {
        _poll = new Timer(_ =>
        {
            var m = _manager;
            if (m == null) return;
            Progress = m.Progress;
            Downloaded = m.Monitor.DataBytesDownloaded;
            SpeedBps = m.Monitor.DownloadSpeed;
            Peers = m.Peers.Available;
            ProgressChanged?.Invoke();
        }, null, TimeSpan.Zero, TimeSpan.FromMilliseconds(500));
    }

    public async Task StartFromTorrentAsync(byte[] torrentBytes, CancellationToken token = default)
    {
        var engine = CreateEngine();
        _engine = engine;
        await StartDhtQuietlyAsync(engine);
        var torrent = Torrent.Load(torrentBytes);
        _manager = await engine.AddAsync(torrent, _saveDir);
        StartPolling();
        await _manager.StartAsync();
    }

    /// <summary>Ambil metadata torrent dari magnet lewat DHT (BEP 9). Melempar bila tidak ada peer yang menjawab dalam 3 menit.</summary>
    public async Task StartFromMagnetAsync(string magnet, CancellationToken token = default)
    {
        if (!MagnetLink.TryParse(magnet, out var link) || link == null)
            throw new InvalidOperationException("Link magnet tidak dikenali.");
        var engine = CreateEngine();
        _engine = engine;
        await StartDhtQuietlyAsync(engine);
        using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
        Torrent torrent;
        try
        {
            // DownloadMetadataAsync mengembalikan byte[] metadata mentah (BEP 9).
            var metadata = await engine.DownloadMetadataAsync(link, linked.Token);
            torrent = Torrent.Load(metadata);
        }
        catch (OperationCanceledException) when (timeout.IsCancellationRequested)
        {
            throw new TimeoutException("Tidak ada peer yang menjawab magnet ini dalam 3 menit.");
        }
        _manager = await engine.AddAsync(torrent, _saveDir);
        StartPolling();
        await _manager.StartAsync();
    }

    public Task PauseAsync() => _manager?.PauseAsync() ?? Task.CompletedTask;

    public Task ResumeAsync() => _manager?.StartAsync() ?? Task.CompletedTask;

    public async Task StopAsync()
    {
        _poll?.Dispose();
        _poll = null;
        if (_manager != null)
        {
            try { await _manager.StopAsync(); } catch { }
            _manager = null;
        }
        if (_engine != null)
        {
            try { await _engine.StopAllAsync(); } catch { }
            _engine.Dispose();
            _engine = null;
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed) return;
        _disposed = true;
        await StopAsync();
    }
}
