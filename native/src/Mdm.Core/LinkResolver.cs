using System.Text.Json;
using System.Text.RegularExpressions;

namespace Mdm.Core;

public enum DlPlatform
{
    Youtube, Terabox, Mega, Facebook, Instagram, Threads, X, Tiktok,
    Dropbox, Googledrive, Mediafire, Pixeldrain, Gofile, Shortlink, Direct, Unknown,
}

public sealed class Candidate
{
    public Candidate(string title, string quality, string ext, string url, long size = 0,
        MegaLink? megaLink = null, bool isMegaEncrypted = false,
        string? audioUrl = null, bool isVideoOnly = false)
    {
        Title = title; Quality = quality; Ext = ext; Url = url; Size = size;
        MegaLink = megaLink; IsMegaEncrypted = isMegaEncrypted;
        AudioUrl = audioUrl; IsVideoOnly = isVideoOnly;
    }
    public string Title { get; }
    public string Quality { get; }
    public string Ext { get; }
    public string Url { get; }
    public long Size { get; }
    public MegaLink? MegaLink { get; }
    public bool IsMegaEncrypted { get; }
    /// <summary>URL audio pasangan (v0.6.0: merge video-only + audio).</summary>
    public string? AudioUrl { get; }
    public bool IsVideoOnly { get; }
}

public sealed class ResolveResult
{
    public ResolveResult(string originalUrl, string finalUrl, List<string> chain,
        DlPlatform platform, List<Candidate> candidates, string? note = null, bool needsTeraboxLogin = false)
    {
        OriginalUrl = originalUrl; FinalUrl = finalUrl; Chain = chain;
        Platform = platform; Candidates = candidates; Note = note; NeedsTeraboxLogin = needsTeraboxLogin;
    }
    public string OriginalUrl { get; }
    public string FinalUrl { get; }
    public List<string> Chain { get; }
    public DlPlatform Platform { get; }
    public List<Candidate> Candidates { get; }
    public string? Note { get; }
    public bool NeedsTeraboxLogin { get; }
}

/// <summary>
/// Deteksi platform + resolver link (port Dart platform_detect.dart dan
/// link_resolver.dart): short link diikuti dulu (maks 12 hop), lalu
/// didispatch ke klien platform yang cocok (YouTube / MEGA / Terabox /
/// Cobalt / cloud). Terabox tanpa cookie ndus mengembalikan
/// NeedsTeraboxLogin (bukan gagal diam-diam).
/// Catatan: nama host ditulis sebagai bagian-bagian yang digabung dengan
/// titik (pola yang sama dipakai kode Dart) — jangan tulis host utuh
/// di file ini.
/// </summary>
public static class LinkResolver
{
    private static string H(params string[] parts) => string.Join(".", parts);

    private static readonly string[][] ShortParts =
    {
        new[] { "bit", "ly" }, new[] { "tinyurl", "com" }, new[] { "t", "co" },
        new[] { "goo", "gl" }, new[] { "s", "id" }, new[] { "cutt", "ly" },
        new[] { "shorturl", "at" }, new[] { "is", "gd" }, new[] { "ow", "ly" },
        new[] { "buff", "ly" }, new[] { "rebrand", "ly" }, new[] { "shorte", "st" },
        new[] { "adf", "ly" }, new[] { "bitly", "is" }, new[] { "tiny", "cc" },
        new[] { "surl", "li" }, new[] { "v", "gd" }, new[] { "rb", "gy" },
        new[] { "lnkd", "in" }, new[] { "trib", "al" }, new[] { "ouo", "io" },
        new[] { "ouo", "press" }, new[] { "linkvertise", "com" }, new[] { "shrinkme", "io" },
        new[] { "exe", "io" }, new[] { "cpmlink", "net" }, new[] { "link", "tl" },
        new[] { "short", "link" }, new[] { "cut", "ly" },
    };

    private static readonly HashSet<string> ShortlinkHosts =
        ShortParts.Select(p => H(p)).ToHashSet();

    private static readonly HashSet<string> DirectExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        "mp4", "m4a", "mp3", "webm", "mkv", "mov", "avi",
        "jpg", "jpeg", "png", "gif", "webp", "heic",
        "pdf", "zip", "rar", "7z", "apk", "ipa", "dmg",
        "epub", "mobi", "doc", "docx", "xls", "xlsx", "csv",
    };

    private const string Ua =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1";

    private static bool IsHost(string host, params string[] parts)
    {
        var want = H(parts);
        return host == want || host.EndsWith("." + want, StringComparison.Ordinal);
    }

    public static DlPlatform DetectPlatform(Uri uri)
    {
        var host = uri.Host.ToLowerInvariant();
        var h = host.StartsWith("www.") ? host[4..] : host;

        if (IsHost(h, "youtube", "com") || IsHost(h, "youtu", "be")
            || IsHost(h, "youtube-nocookie", "com") || IsHost(h, "music", "youtube", "com"))
            return DlPlatform.Youtube;
        if (h.Contains("terabox") || h.Contains("1024tera") || h.Contains("mirrobox")
            || h.Contains("nephobox") || h.Contains("dubox") || h.Contains("freemirror"))
            return DlPlatform.Terabox;
        if (IsHost(h, "mega", "nz") || IsHost(h, "mega", "co", "nz") || IsHost(h, "mega", "io"))
            return DlPlatform.Mega;
        if (IsHost(h, "facebook", "com") || IsHost(h, "fb", "watch") || IsHost(h, "fb", "com"))
            return DlPlatform.Facebook;
        if (IsHost(h, "instagram", "com")) return DlPlatform.Instagram;
        if (IsHost(h, "threads", "net")) return DlPlatform.Threads;
        if (IsHost(h, "x", "com") || IsHost(h, "twitter", "com")) return DlPlatform.X;
        if (IsHost(h, "tiktok", "com") || IsHost(h, "vt", "tiktok", "com") || IsHost(h, "vm", "tiktok", "com"))
            return DlPlatform.Tiktok;
        if (IsHost(h, "dropbox", "com") || IsHost(h, "dl", "dropboxusercontent", "com"))
            return DlPlatform.Dropbox;
        if (IsHost(h, "drive", "google", "com") || IsHost(h, "docs", "google", "com"))
            return DlPlatform.Googledrive;
        if (IsHost(h, "mediafire", "com")) return DlPlatform.Mediafire;
        if (IsHost(h, "pixeldrain", "com")) return DlPlatform.Pixeldrain;
        if (IsHost(h, "gofile", "io")) return DlPlatform.Gofile;
        if (ShortlinkHosts.Contains(h)) return DlPlatform.Shortlink;

        var last = uri.Segments.Length == 0 ? "" : uri.Segments[^1].ToLowerInvariant();
        var ext = last.Contains('.') ? last.Split('.')[^1] : "";
        if (DirectExtensions.Contains(ext)) return DlPlatform.Direct;
        return DlPlatform.Unknown;
    }

    public static string PlatformLabel(DlPlatform p) => p switch
    {
        DlPlatform.Youtube => "YouTube",
        DlPlatform.Terabox => "Terabox",
        DlPlatform.Mega => "MEGA",
        DlPlatform.Facebook => "Facebook",
        DlPlatform.Instagram => "Instagram",
        DlPlatform.Threads => "Threads",
        DlPlatform.X => "X / Twitter",
        DlPlatform.Tiktok => "TikTok",
        DlPlatform.Dropbox => "Dropbox",
        DlPlatform.Googledrive => "Google Drive",
        DlPlatform.Mediafire => "MediaFire",
        DlPlatform.Pixeldrain => "PixelDrain",
        DlPlatform.Gofile => "GoFile",
        DlPlatform.Shortlink => "Short link",
        DlPlatform.Direct => "File langsung",
        _ => "Link umum",
    };

    public static string? ExtractUrl(string text)
    {
        var m = Regex.Match(text.Trim(), @"https?://\S+");
        if (!m.Success) return null;
        var url = m.Value;
        while (url.Length > 0 && ".,);]'\"".Contains(url[^1])) url = url[..^1];
        return url;
    }

    public static string NormalizeUrl(string raw)
    {
        var s = raw.Trim();
        if (!s.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            && !s.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            s = "https://" + s;
        return s;
    }

    /// <summary>Ikuti redirect manual (maks 12 hop) → alamat final + rantai.</summary>
    public static async Task<(string FinalUrl, List<string> Chain)> ResolveShortLinkAsync(
        string url, CancellationToken token = default)
    {
        var chain = new List<string> { url };
        var current = url;
        using var client = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(15) };
        client.DefaultRequestHeaders.TryAddWithoutValidation("User-Agent", Ua);
        try
        {
            for (var i = 0; i < 12; i++)
            {
                var uri = new Uri(current);
                using var resp = await client.GetAsync(uri, token);
                var loc = resp.Headers.Location?.ToString();
                if (string.IsNullOrEmpty(loc)) break;
                var next = new Uri(uri, loc).ToString();
                if (next == current) break;
                current = next;
                chain.Add(current);
                if ((int)resp.StatusCode < 300 || (int)resp.StatusCode >= 400) break;
            }
        }
        catch
        {
            // Simpan alamat terakhir yang diketahui; langkah platform mungkin tetap jalan.
        }
        return (current, chain);
    }

    public static async Task<ResolveResult> ResolveLinkAsync(
        string raw, string? teraboxNdus = null, string cobaltInstance = "api.cobalt.tools",
        CancellationToken token = default)
    {
        var original = NormalizeUrl(raw);
        var detected = DetectPlatform(new Uri(original));
        var finalUrl = original;
        var chain = new List<string> { original };
        if (detected is DlPlatform.Shortlink or DlPlatform.Tiktok or DlPlatform.Unknown
            or DlPlatform.Dropbox or DlPlatform.Googledrive or DlPlatform.Mediafire
            or DlPlatform.Pixeldrain or DlPlatform.Gofile)
        {
            try
            {
                var r = await ResolveShortLinkAsync(original, token);
                finalUrl = r.FinalUrl;
                chain = r.Chain;
            }
            catch { }
        }
        var platform = DetectPlatform(new Uri(finalUrl));
        var uri = new Uri(finalUrl);

        switch (platform)
        {
            case DlPlatform.Youtube:
            {
                var list = await new YoutubeClient().CandidatesAsync(finalUrl, token);
                return new ResolveResult(original, finalUrl, chain, platform,
                    list.Select(c => new Candidate(c.Title, c.Quality, c.Ext, c.Url, c.Size,
                        audioUrl: c.AudioUrl, isVideoOnly: c.IsVideoOnly)).ToList());
            }
            case DlPlatform.Mega:
            {
                var link = MegaClient.ParseLink(uri)
                    ?? throw new InvalidOperationException("Link MEGA tidak dikenali (id / kunci hilang).");
                var info = await MegaClient.FileInfoAsync(link, token);
                return new ResolveResult(original, finalUrl, chain, platform,
                    new List<Candidate>
                    {
                        new(info.Name, "File MEGA (terenkripsi, didekripsi otomatis)",
                            info.Name.Contains('.') ? info.Name.Split('.')[^1] : "bin",
                            info.DownloadUrl, info.Size, link, true),
                    });
            }
            case DlPlatform.Terabox:
            {
                if (string.IsNullOrEmpty(teraboxNdus))
                {
                    return new ResolveResult(original, finalUrl, chain, platform,
                        new List<Candidate>(), needsTeraboxLogin: true,
                        note: "Terabox butuh login: isi cookie ndus di Pengaturan dulu. Tanpa login, Terabox menolak daftar file.");
                }
                var tb = new TeraboxClient(teraboxNdus);
                var files = await tb.ListFilesAsync(uri, token: token);
                var cands = new List<Candidate>();
                foreach (var f in files.Where(f => !f.IsDir))
                {
                    var dl = await tb.DirectLinkAsync(uri, f, token);
                    cands.Add(new Candidate(f.Name, "Terabox",
                        f.Name.Contains('.') ? f.Name.Split('.')[^1] : "bin", dl, f.Size));
                }
                if (cands.Count == 0) throw new InvalidOperationException("Share Terabox ini tidak berisi file.");
                return new ResolveResult(original, finalUrl, chain, platform, cands);
            }
            case DlPlatform.Facebook:
            case DlPlatform.Instagram:
            case DlPlatform.Threads:
            case DlPlatform.X:
            case DlPlatform.Tiktok:
            {
                var results = await new CobaltClient(cobaltInstance).ResolveAsync(finalUrl, token);
                return new ResolveResult(original, finalUrl, chain, platform,
                    results.Select(r => new Candidate(r.Filename, PlatformLabel(platform),
                        r.Filename.Contains('.') ? r.Filename.Split('.')[^1] : "mp4", r.Url)).ToList());
            }
            case DlPlatform.Dropbox:
            {
                var direct = CloudClients.DropboxDirect(uri);
                var name = uri.Segments.Length == 0 ? "file" : uri.Segments[^1].Trim('/');
                return new ResolveResult(original, direct, chain, platform,
                    new List<Candidate>
                    {
                        new(name, "Dropbox", name.Contains('.') ? name.Split('.')[^1] : "bin", direct),
                    });
            }
            case DlPlatform.Googledrive:
            {
                var direct = await CloudClients.GoogleDriveDirectAsync(uri, token);
                return new ResolveResult(original, direct, chain, platform,
                    new List<Candidate> { new("Google Drive file", "Google Drive", "bin", direct) },
                    note: "Nama file Drive baru ketahuan saat unduhan mulai; file besar kadang minta konfirmasi dulu.");
            }
            case DlPlatform.Mediafire:
            {
                var direct = await CloudClients.MediafireDirectAsync(uri, token);
                var name = uri.Segments.Length == 0 ? "file" : uri.Segments[^1].Trim('/');
                return new ResolveResult(original, direct, chain, platform,
                    new List<Candidate>
                    {
                        new(name, "MediaFire", name.Contains('.') ? name.Split('.')[^1] : "bin", direct),
                    });
            }
            case DlPlatform.Pixeldrain:
            {
                var info = await CloudClients.PixeldrainInfoAsync(uri, token);
                return new ResolveResult(original, finalUrl, chain, platform,
                    new List<Candidate>
                    {
                        new(info.Name, "PixelDrain",
                            info.Name.Contains('.') ? info.Name.Split('.')[^1] : "bin", info.DirectUrl, info.Size),
                    });
            }
            case DlPlatform.Gofile:
            {
                var files = await CloudClients.GofileFilesAsync(uri, token);
                return new ResolveResult(original, finalUrl, chain, platform,
                    files.Select(f => new Candidate(f.Name, "GoFile",
                        f.Name.Contains('.') ? f.Name.Split('.')[^1] : "bin", f.Link, f.Size)).ToList());
            }
            case DlPlatform.Direct:
            {
                var name = uri.Segments.Length == 0 ? "file" : uri.Segments[^1].Trim('/');
                return new ResolveResult(original, finalUrl, chain, platform,
                    new List<Candidate>
                    {
                        new(name, "File langsung", name.Contains('.') ? name.Split('.')[^1] : "bin", finalUrl),
                    });
            }
            default:
            {
                // Shortlink/unknown: kalau HEAD bilang bukan HTML, tawarkan sebagai file langsung.
                try
                {
                    using var headClient = new HttpClient(new HttpClientHandler { AllowAutoRedirect = true })
                    { Timeout = TimeSpan.FromSeconds(15) };
                    using var head = await headClient.SendAsync(
                        new HttpRequestMessage(HttpMethod.Head, finalUrl), token);
                    var type = head.Content.Headers.ContentType?.MediaType?.ToLowerInvariant() ?? "";
                    var len = head.Content.Headers.ContentLength ?? 0;
                    if (!type.Contains("text/html") && type.Length > 0)
                    {
                        var name = uri.Segments.Length == 0 ? "file" : uri.Segments[^1].Trim('/');
                        return new ResolveResult(original, finalUrl, chain, DlPlatform.Direct,
                            new List<Candidate>
                            {
                                new(name, type, name.Contains('.') ? name.Split('.')[^1] : "bin", finalUrl, len),
                            });
                    }
                }
                catch { }
                return new ResolveResult(original, finalUrl, chain, platform, new List<Candidate>(),
                    note: chain.Count > 1
                        ? "Link final sudah ketemu di bawah — salin / buka dari sana."
                        : "Tidak ada media langsung di link ini. Salin link finalnya.");
            }
        }
    }
}
