namespace Mdm.Core;

/// <summary>
/// Mode baca / reader mode (port iOS: reader mode). Ekstraksi artikel jalan
/// di JavaScript (shared-js/reader-extract.js — heuristik ringan ala
/// readability: cari <article>/<main> atau kontainer terpadat <p>, buang
/// script/style/nav/header/footer/aside/form); hasilnya JSON {title, text}
/// yang dirender native (tanpa iklan, tanpa layout situs).
/// </summary>
public static class ReaderMode
{
    /// <summary>Nama file script ekstraksi di shared-js (dibundel ke tiap platform).</summary>
    public const string ScriptFile = "reader-extract.js";

    public sealed record Article(string Title, string Text)
    {
        public int WordCount => Text.Split(new[] { ' ', '\n', '\r', '\t' },
            StringSplitOptions.RemoveEmptyEntries).Length;
    }

    /// <summary>Parse JSON hasil reader-extract.js ({title, text}).</summary>
    public static Article? ParseResult(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            var root = doc.RootElement;
            var title = root.TryGetProperty("title", out var t) ? t.GetString() ?? "" : "";
            var text = root.TryGetProperty("text", out var x) ? x.GetString() ?? "" : "";
            if (string.IsNullOrWhiteSpace(text)) return null;
            return new Article(title.Trim(), text.Trim());
        }
        catch
        {
            return null;
        }
    }
}
