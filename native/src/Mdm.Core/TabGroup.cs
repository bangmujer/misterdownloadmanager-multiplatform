namespace Mdm.Core;

/// <summary>
/// Grup tab browser (port iOS: tab groups — nama + warna + ikon dari favicon).
/// Satu grup menampung beberapa tab; tab bisa dipindah antar grup dari menu
/// konteks strip tab. Grup + penugasan tab tersimpan di settings.
/// </summary>
public sealed class TabGroup
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Name { get; set; } = "Grup";
    /// <summary>Warna grup (hex, mis. "#0078D4").</summary>
    public string Color { get; set; } = "#0078D4";

    public TabGroup() { }
    public TabGroup(string name, string color) { Name = name; Color = color; }
}

/// <summary>Warna bawaan grup (palet iOS: biru, hijau, oranye, merah, ungu, pink).</summary>
public static class TabGroupColors
{
    public static readonly string[] Palette =
        { "#0078D4", "#107C10", "#D83B01", "#E81123", "#5C2D91", "#B4009E", "#008575", "#986F0B" };
}
