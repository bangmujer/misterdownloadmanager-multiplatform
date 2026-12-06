using System.Text.Json;

namespace Mdm.Core;

/// <summary>
/// Riwayat unduhan (port Dart loadHistory/saveHistory).
/// JSON di AppData, maks 200 entri, terbaru di atas. Format JSON sama
/// seperti Flutter (title/url/path/size/date/platform) supaya bisa dibaca
/// silang bila suatu hari dibuka dari app Flutter.
/// </summary>
public static class HistoryStore
{
    private static readonly JsonSerializerOptions JsonOptions = new();

    public static List<HistoryItem> Load()
    {
        try
        {
            var file = DownloadPaths.HistoryFile;
            if (!File.Exists(file)) return [];
            var json = File.ReadAllText(file);
            return JsonSerializer.Deserialize<List<HistoryItem>>(json, JsonOptions) ?? [];
        }
        catch
        {
            return [];
        }
    }

    public static void Save(List<HistoryItem> items)
    {
        var trimmed = items.Take(200).ToList();
        File.WriteAllText(
            DownloadPaths.HistoryFile,
            JsonSerializer.Serialize(trimmed, JsonOptions));
    }

    public static void Add(HistoryItem item)
    {
        var items = Load();
        items.Insert(0, item);
        Save(items);
    }

    public static void Clear()
    {
        try
        {
            var file = DownloadPaths.HistoryFile;
            if (File.Exists(file)) File.Delete(file);
        }
        catch
        {
            // Riwayat gagal dihapus bukan alasan app crash.
        }
    }
}
