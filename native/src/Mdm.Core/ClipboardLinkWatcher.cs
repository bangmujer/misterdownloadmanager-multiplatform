using System.Text.RegularExpressions;

namespace Mdm.Core;

/// <summary>
/// Deteksi link dari clipboard (port iOS: clipboard link detection — setiap
/// link ditawarkan SEKALI). Platform menyuntikkan cara baca clipboard
/// (WPF: Clipboard.GetText, GTK: Clipboard, Android: ClipboardManager)
/// lewat <paramref name="readClipboard"/>; logika ekstrak + sekali-tawar
/// di sini supaya bisa diuji tanpa UI. Daftar link yang sudah ditawarkan
/// bertahan antar sesi (disimpan di settings) dengan batas 500 entri.
/// </summary>
public sealed class ClipboardLinkWatcher
{
    private static readonly Regex UrlRegex = new(
        @"https?://[^\s""'<>]+", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly Func<string?> _readClipboard;
    private readonly HashSet<string> _offered;
    private string _lastSeen = "";

    public ClipboardLinkWatcher(Func<string?> readClipboard, IEnumerable<string>? offeredBefore = null)
    {
        _readClipboard = readClipboard;
        _offered = new HashSet<string>(offeredBefore ?? [], StringComparer.OrdinalIgnoreCase);
    }

    /// <summary>Link yang sudah pernah ditawarkan (untuk disimpan ke settings).</summary>
    public IReadOnlyCollection<string> Offered => _offered;

    public event Action<string>? LinkDetected;

    /// <summary>
    /// Satu putaran cek (dipanggil timer ~2 detik). Kembalikan link baru yang
    /// ditawarkan, atau null bila tidak ada. Link yang sama dengan isi
    /// clipboard sebelumnya tidak dicek ulang.
    /// </summary>
    public string? Poll()
    {
        string? text;
        try { text = _readClipboard(); }
        catch { return null; }
        if (string.IsNullOrWhiteSpace(text) || text == _lastSeen) return null;
        _lastSeen = text;
        foreach (Match m in UrlRegex.Matches(text))
        {
            var url = m.Value.TrimEnd('.', ',', ')', ']', '!', '?');
            if (_offered.Contains(url)) continue;
            _offered.Add(url);
            if (_offered.Count > 500)
            {
                // Buang yang paling lama — HashSet tidak berurutan, jadi
                // rebuild dari 500 terakhir yang masih diingat pemanggil
                // tidak dimungkinkan; cukup potong acak dengan membuat ulang.
                var keep = _offered.Take(400).ToList();
                _offered.Clear();
                foreach (var k in keep) _offered.Add(k);
            }
            LinkDetected?.Invoke(url);
            return url;
        }
        return null;
    }

    /// <summary>Ekstrak semua URL dari teks (untuk tes + pemakaian langsung).</summary>
    public static List<string> ExtractUrls(string text)
    {
        var urls = new List<string>();
        foreach (Match m in UrlRegex.Matches(text))
            urls.Add(m.Value.TrimEnd('.', ',', ')', ']', '!', '?'));
        return urls;
    }
}
