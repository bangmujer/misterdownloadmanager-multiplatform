namespace Mdm.Core;

/// <summary>Satu unduhan untuk halaman Remote Control (port iOS RemoteServer).</summary>
public sealed record RemoteDownload(
    string Id,
    string FileName,
    string Url,
    string State,
    double Progress,
    long Downloaded,
    long Total);

/// <summary>
/// Kendali unduhan jarak jauh (port iOS RemoteServer): tambah link,
/// jeda, lanjut — dipakai FileSharingServer di atas listener yang sama.
/// </summary>
public interface IRemoteControl
{
    IReadOnlyList<RemoteDownload> Downloads { get; }
    Task<bool> AddDownloadAsync(string url);
    bool PauseDownload(string id);
    bool ResumeDownload(string id);
}

/// <summary>Adapter IRemoteControl ke DownloadManager (core).</summary>
public sealed class DownloadManagerRemoteControl(DownloadManager manager) : IRemoteControl
{
    public IReadOnlyList<RemoteDownload> Downloads =>
        manager.Jobs.Select(j => new RemoteDownload(
            j.Id, j.Title, j.Url, j.Status.ToString(), j.Progress, j.Received, j.Size)).ToList();

    public async Task<bool> AddDownloadAsync(string url)
    {
        var settings = MdmSettings.Load();
        ResolveResult result;
        try
        {
            result = await LinkResolver.ResolveLinkAsync(url, settings.TeraboxNdus, settings.CobaltInstance);
        }
        catch
        {
            return false;
        }
        var c = result.Candidates.FirstOrDefault();
        if (c == null) return false;
        if (c.AudioUrl != null && c.IsVideoOnly)
        {
            manager.EnqueueMergePair(c.Title, c.Url, c.AudioUrl,
                LinkResolver.PlatformLabel(result.Platform), c.Quality);
            return true;
        }
        if (c.IsMegaEncrypted && c.MegaLink != null)
        {
            manager.Enqueue(c.Title, c.Url, c.Ext, c.Size, "MEGA", c.Quality,
                isMegaEncrypted: true, megaNodeId: c.MegaLink.NodeId,
                megaKeyB64: Convert.ToBase64String(c.MegaLink.Key));
        }
        else
        {
            manager.Enqueue(c.Title, c.Url, c.Ext, c.Size,
                LinkResolver.PlatformLabel(result.Platform), c.Quality);
        }
        return true;
    }

    private DownloadJob? Find(string id) =>
        manager.Jobs.FirstOrDefault(j => j.Id == id
            || j.Id.StartsWith(id, StringComparison.OrdinalIgnoreCase));

    public bool PauseDownload(string id)
    {
        var job = Find(id);
        if (job == null) return false;
        manager.Pause(job);
        return true;
    }

    public bool ResumeDownload(string id)
    {
        var job = Find(id);
        if (job == null) return false;
        manager.Resume(job);
        return true;
    }
}
