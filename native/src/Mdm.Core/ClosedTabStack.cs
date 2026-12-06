namespace Mdm.Core;

/// <summary>
/// Tumpukan tab browser yang baru ditutup (paritas iOS v1.1.20 Fase 9,
/// Cmd+Shift+T): 10 terakhir yang punya URL asli; tab start-page
/// (URL kosong) tidak pernah dicatat. Di desktop belum ada tab
/// inkognito — saat ada, jangan catat tab itu juga (seperti iOS).
/// UI-agnostik: WPF/GTK/Android masing-masing memanggil Record saat
/// menutup tab dan Reopen saat Ctrl+Shift+T / "Buka tab yang ditutup".
/// </summary>
public sealed class ClosedTabStack
{
    public const int MaxKept = 10;

    public sealed record ClosedTab(string Title, string Url, DateTime ClosedAt);

    private readonly List<ClosedTab> _items = new();

    public int Count => _items.Count;
    public IReadOnlyList<ClosedTab> Items => _items;

    /// <summary>Catat tab yang ditutup. Abaikan URL kosong (start page).</summary>
    public void Record(string title, string url)
    {
        if (string.IsNullOrWhiteSpace(url)) return;
        _items.Add(new ClosedTab(title, url, DateTime.UtcNow));
        if (_items.Count > MaxKept) _items.RemoveRange(0, _items.Count - MaxKept);
    }

    /// <summary>Ambil tab yang paling baru ditutup (LIFO). Null bila kosong.</summary>
    public ClosedTab? Reopen()
    {
        if (_items.Count == 0) return null;
        var last = _items[^1];
        _items.RemoveAt(_items.Count - 1);
        return last;
    }

    public void Clear() => _items.Clear();
}
