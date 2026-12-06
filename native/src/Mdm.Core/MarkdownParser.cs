namespace Mdm.Core;

/// <summary>
/// Parser Markdown minimal (port iOS: jawaban AI Markdown — iOS merender
/// Markdown penuh; di sini subset yang paling sering muncul di jawaban AI).
/// Blok: Heading (1-3), Paragraf, CodeBlock (```), List (• dan 1.),
/// Quote (&gt;), Hr. Inline: **tebal**, *miring*, `kode`, [teks](url).
/// Parser murni — rendernya per platform (WPF: FlowDocument, GTK: Pango,
/// Android: HTML). Bukan renderer Markdown penuh: tabel, footnote, dan
/// HTML mentah tidak didukung — tampil sebagai teks biasa.
/// </summary>
public static class MarkdownParser
{
    public abstract record Inline;
    public sealed record TextRun(string Text) : Inline;
    public sealed record BoldRun(List<Inline> Children) : Inline;
    public sealed record ItalicRun(List<Inline> Children) : Inline;
    public sealed record CodeRun(string Code) : Inline;
    public sealed record LinkRun(string Text, string Url) : Inline;

    public abstract record Block;
    public sealed record HeadingBlock(int Level, List<Inline> Inlines) : Block;
    public sealed record ParagraphBlock(List<Inline> Inlines) : Block;
    public sealed record CodeBlock(string Code, string? Language) : Block;
    public sealed record ListBlock(bool Ordered, List<List<Inline>> Items) : Block;
    public sealed record QuoteBlock(List<Inline> Inlines) : Block;
    public sealed record HrBlock : Block;

    public static List<Block> Parse(string markdown)
    {
        var blocks = new List<Block>();
        var lines = markdown.Replace("\r\n", "\n").Split('\n');
        var i = 0;
        while (i < lines.Length)
        {
            var line = lines[i];
            if (string.IsNullOrWhiteSpace(line)) { i++; continue; }
            if (line.StartsWith("```"))
            {
                var lang = line[3..].Trim();
                var code = new List<string>();
                i++;
                while (i < lines.Length && !lines[i].StartsWith("```")) { code.Add(lines[i]); i++; }
                i++; // Lewati penutup ```
                blocks.Add(new CodeBlock(string.Join("\n", code), string.IsNullOrEmpty(lang) ? null : lang));
                continue;
            }
            if (line.StartsWith("### ")) { blocks.Add(new HeadingBlock(3, ParseInlines(line[4..]))); i++; continue; }
            if (line.StartsWith("## ")) { blocks.Add(new HeadingBlock(2, ParseInlines(line[3..]))); i++; continue; }
            if (line.StartsWith("# ")) { blocks.Add(new HeadingBlock(1, ParseInlines(line[2..]))); i++; continue; }
            if (line.Trim() is "---" or "***" or "___") { blocks.Add(new HrBlock()); i++; continue; }
            if (line.StartsWith("> ")) { blocks.Add(new QuoteBlock(ParseInlines(line[2..]))); i++; continue; }
            if (line.StartsWith("- ") || line.StartsWith("* "))
            {
                var items = new List<List<Inline>>();
                while (i < lines.Length && (lines[i].StartsWith("- ") || lines[i].StartsWith("* ")))
                {
                    items.Add(ParseInlines(lines[i][2..]));
                    i++;
                }
                blocks.Add(new ListBlock(false, items));
                continue;
            }
            var ordered = System.Text.RegularExpressions.Regex.IsMatch(line, @"^\d+\.\s");
            if (ordered)
            {
                var items = new List<List<Inline>>();
                while (i < lines.Length && System.Text.RegularExpressions.Regex.IsMatch(lines[i], @"^\d+\.\s"))
                {
                    var dot = lines[i].IndexOf('.');
                    items.Add(ParseInlines(lines[i][(dot + 2)..]));
                    i++;
                }
                blocks.Add(new ListBlock(true, items));
                continue;
            }
            // Paragraf: gabung baris berurutan sampai baris kosong.
            var parts = new List<string>();
            while (i < lines.Length && !string.IsNullOrWhiteSpace(lines[i])
                && !lines[i].StartsWith("#") && !lines[i].StartsWith("```")
                && !lines[i].StartsWith("- ") && !lines[i].StartsWith("> "))
            {
                parts.Add(lines[i].Trim());
                i++;
            }
            blocks.Add(new ParagraphBlock(ParseInlines(string.Join(" ", parts))));
        }
        return blocks;
    }

    public static List<Inline> ParseInlines(string text)
    {
        var outList = new List<Inline>();
        var i = 0;
        var buf = new System.Text.StringBuilder();
        void Flush()
        {
            if (buf.Length > 0) { outList.Add(new TextRun(buf.ToString())); buf.Clear(); }
        }
        while (i < text.Length)
        {
            if (text[i] == '`')
            {
                var end = text.IndexOf('`', i + 1);
                if (end > i) { Flush(); outList.Add(new CodeRun(text[(i + 1)..end])); i = end + 1; continue; }
            }
            if (i + 1 < text.Length && text[i] == '*' && text[i + 1] == '*')
            {
                var end = text.IndexOf("**", i + 2, StringComparison.Ordinal);
                if (end > i) { Flush(); outList.Add(new BoldRun(ParseInlines(text[(i + 2)..end]))); i = end + 2; continue; }
            }
            if (text[i] == '*' || text[i] == '_')
            {
                var end = text.IndexOf(text[i], i + 1);
                if (end > i) { Flush(); outList.Add(new ItalicRun(ParseInlines(text[(i + 1)..end]))); i = end + 1; continue; }
            }
            if (text[i] == '[')
            {
                var close = text.IndexOf(']', i + 1);
                if (close > i && close + 1 < text.Length && text[close + 1] == '(')
                {
                    var paren = text.IndexOf(')', close + 2);
                    if (paren > close)
                    {
                        Flush();
                        outList.Add(new LinkRun(text[(i + 1)..close], text[(close + 2)..paren]));
                        i = paren + 1;
                        continue;
                    }
                }
            }
            buf.Append(text[i]);
            i++;
        }
        Flush();
        return outList;
    }

    /// <summary>Teks polos dari blok (untuk GTK/Pango yang tidak butuh struktur penuh).</summary>
    public static string ToPlainText(List<Block> blocks)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var b in blocks)
        {
            switch (b)
            {
                case HeadingBlock h: sb.AppendLine(InlineText(h.Inlines)); break;
                case ParagraphBlock p: sb.AppendLine(InlineText(p.Inlines)); break;
                case CodeBlock c: sb.AppendLine(c.Code); break;
                case ListBlock l:
                    foreach (var item in l.Items) sb.AppendLine("• " + InlineText(item));
                    break;
                case QuoteBlock q: sb.AppendLine(InlineText(q.Inlines)); break;
                case HrBlock: sb.AppendLine("—"); break;
            }
        }
        return sb.ToString().TrimEnd();
    }

    public static string InlineText(List<Inline> inlines)
    {
        var sb = new System.Text.StringBuilder();
        foreach (var inline in inlines)
        {
            switch (inline)
            {
                case TextRun t: sb.Append(t.Text); break;
                case CodeRun c: sb.Append(c.Code); break;
                case LinkRun l: sb.Append(l.Text); break;
                case BoldRun b: sb.Append(InlineText(b.Children)); break;
                case ItalicRun it: sb.Append(InlineText(it.Children)); break;
            }
        }
        return sb.ToString();
    }
}
