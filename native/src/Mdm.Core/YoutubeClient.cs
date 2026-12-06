using YoutubeExplode.Videos.Streams;

namespace Mdm.Core;

public sealed class YoutubeCandidate
{
    public YoutubeCandidate(string title, string quality, string ext, string url, long size)
    { Title = title; Quality = quality; Ext = ext; Url = url; Size = size; }
    public string Title { get; }
    public string Quality { get; }
    public string Ext { get; }
    public string Url { get; }
    public long Size { get; }
}

/// <summary>
/// YouTube (port Dart youtube_client.dart): stream muxed (video+audio)
/// + audio-only lewat YoutubeExplode (.NET — pustaka aslinya; versi Dart
/// adalah port dari pustaka ini). Urutan: muxed kualitas tertinggi dulu,
/// lalu satu audio terbaik. H.264-first + label codec + gabung video-only
/// + audio (ffmpeg) adalah urusan UI/pemutar — resolver hanya memberi
/// kandidat stream di sini, sama seperti Dart.
/// </summary>
public sealed class YoutubeClient
{
    public async Task<List<YoutubeCandidate>> CandidatesAsync(string url, CancellationToken token = default)
    {
        var yt = new YoutubeExplode.YoutubeClient();
        try
        {
            var video = await yt.Videos.GetAsync(url, token);
            var manifest = await yt.Videos.Streams.GetManifestAsync(url, token);
            var outp = new List<YoutubeCandidate>();
            foreach (var s in manifest.GetMuxedStreams()
                         .OrderByDescending(s => s.VideoQuality.MaxHeight)
                         .ThenByDescending(s => s.VideoQuality.Framerate))
            {
                outp.Add(new YoutubeCandidate(
                    video.Title,
                    $"{s.VideoQuality.Label} (video+audio)",
                    s.Container.Name,
                    s.Url,
                    s.Size.Bytes));
            }
            var audio = manifest.GetAudioOnlyStreams().OrderByDescending(s => s.Bitrate).FirstOrDefault();
            if (audio != null)
            {
                outp.Add(new YoutubeCandidate(
                    video.Title,
                    $"Audio saja ({audio.Bitrate.KiloBitsPerSecond:F0} kbps)",
                    audio.Container.Name,
                    audio.Url,
                    audio.Size.Bytes));
            }
            if (outp.Count == 0) throw new InvalidOperationException("Tidak ada stream yang bisa diunduh.");
            return outp;
        }
        finally
        {
            yt.Dispose();
        }
    }
}
