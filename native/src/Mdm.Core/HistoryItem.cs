namespace Mdm.Core;

/// <summary>Satu entri riwayat unduhan. Disimpan sebagai JSON di folder unduhan.</summary>
public sealed record HistoryItem(
    string Title,
    string Url,
    string Path,
    long Size,
    DateTime Date,
    string Platform);
