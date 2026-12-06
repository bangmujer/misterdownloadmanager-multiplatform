package com.bangmujer.misterdownloadmanager

/**
 * Parser Markdown minimal (port iOS: jawaban AI Markdown; padanan C# MarkdownParser).
 * Blok: Heading (1-3), Paragraf, CodeBlock (```), List (• dan 1.),
 * Quote (>), Hr. Inline: **tebal**, *miring*, `kode`, [teks](url).
 * Parser murni — rendernya di AiFragment (Html.fromHtml dari toHtml()).
 * Bukan renderer Markdown penuh: tabel, footnote, dan HTML mentah tampil
 * sebagai teks biasa.
 */
object MarkdownParser {

    sealed interface Inline
    data class TextRun(val text: String) : Inline
    data class BoldRun(val children: List<Inline>) : Inline
    data class ItalicRun(val children: List<Inline>) : Inline
    data class CodeRun(val code: String) : Inline
    data class LinkRun(val text: String, val url: String) : Inline

    sealed interface Block
    data class HeadingBlock(val level: Int, val inlines: List<Inline>) : Block
    data class ParagraphBlock(val inlines: List<Inline>) : Block
    data class CodeBlock(val code: String, val language: String?) : Block
    data class ListBlock(val ordered: Boolean, val items: List<List<Inline>>) : Block
    data class QuoteBlock(val inlines: List<Inline>) : Block
    object HrBlock : Block

    fun parse(markdown: String): List<Block> {
        val blocks = mutableListOf<Block>()
        val lines = markdown.replace("\r\n", "\n").split("\n")
        var i = 0
        while (i < lines.size) {
            val line = lines[i]
            if (line.isBlank()) { i++; continue }
            if (line.startsWith("```")) {
                val lang = line.drop(3).trim()
                val code = mutableListOf<String>()
                i++
                while (i < lines.size && !lines[i].startsWith("```")) { code.add(lines[i]); i++ }
                i++
                blocks.add(CodeBlock(code.joinToString("\n"), lang.ifEmpty { null }))
                continue
            }
            if (line.startsWith("### ")) { blocks.add(HeadingBlock(3, parseInlines(line.drop(4)))); i++; continue }
            if (line.startsWith("## ")) { blocks.add(HeadingBlock(2, parseInlines(line.drop(3)))); i++; continue }
            if (line.startsWith("# ")) { blocks.add(HeadingBlock(1, parseInlines(line.drop(2)))); i++; continue }
            if (line.trim() in setOf("---", "***", "___")) { blocks.add(HrBlock); i++; continue }
            if (line.startsWith("> ")) { blocks.add(QuoteBlock(parseInlines(line.drop(2)))); i++; continue }
            if (line.startsWith("- ") || line.startsWith("* ")) {
                val items = mutableListOf<List<Inline>>()
                while (i < lines.size && (lines[i].startsWith("- ") || lines[i].startsWith("* "))) {
                    items.add(parseInlines(lines[i].drop(2))); i++
                }
                blocks.add(ListBlock(false, items))
                continue
            }
            if (Regex("^\\d+\\.\\s").containsMatchIn(line)) {
                val items = mutableListOf<List<Inline>>()
                while (i < lines.size && Regex("^\\d+\\.\\s").containsMatchIn(lines[i])) {
                    val dot = lines[i].indexOf('.')
                    items.add(parseInlines(lines[i].drop(dot + 2))); i++
                }
                blocks.add(ListBlock(true, items))
                continue
            }
            val parts = mutableListOf<String>()
            while (i < lines.size && lines[i].isNotBlank()
                && !lines[i].startsWith("#") && !lines[i].startsWith("```")
                && !lines[i].startsWith("- ") && !lines[i].startsWith("> ")) {
                parts.add(lines[i].trim()); i++
            }
            blocks.add(ParagraphBlock(parseInlines(parts.joinToString(" "))))
        }
        return blocks
    }

    fun parseInlines(text: String): List<Inline> {
        val out = mutableListOf<Inline>()
        val buf = StringBuilder()
        var i = 0
        fun flush() {
            if (buf.isNotEmpty()) { out.add(TextRun(buf.toString())); buf.clear() }
        }
        while (i < text.length) {
            if (text[i] == '`') {
                val end = text.indexOf('`', i + 1)
                if (end > i) { flush(); out.add(CodeRun(text.substring(i + 1, end))); i = end + 1; continue }
            }
            if (i + 1 < text.length && text[i] == '*' && text[i + 1] == '*') {
                val end = text.indexOf("**", i + 2)
                if (end > i) { flush(); out.add(BoldRun(parseInlines(text.substring(i + 2, end)))); i = end + 2; continue }
            }
            if (text[i] == '*' || text[i] == '_') {
                val end = text.indexOf(text[i], i + 1)
                if (end > i) { flush(); out.add(ItalicRun(parseInlines(text.substring(i + 1, end)))); i = end + 1; continue }
            }
            if (text[i] == '[') {
                val close = text.indexOf(']', i + 1)
                if (close > i && close + 1 < text.length && text[close + 1] == '(') {
                    val paren = text.indexOf(')', close + 2)
                    if (paren > close) {
                        flush()
                        out.add(LinkRun(text.substring(i + 1, close), text.substring(close + 2, paren)))
                        i = paren + 1
                        continue
                    }
                }
            }
            buf.append(text[i])
            i++
        }
        flush()
        return out
    }

    fun inlineText(inlines: List<Inline>): String {
        val sb = StringBuilder()
        for (inline in inlines) {
            when (inline) {
                is TextRun -> sb.append(inline.text)
                is CodeRun -> sb.append(inline.code)
                is LinkRun -> sb.append(inline.text)
                is BoldRun -> sb.append(inlineText(inline.children))
                is ItalicRun -> sb.append(inlineText(inline.children))
            }
        }
        return sb.toString()
    }

    fun toPlainText(blocks: List<Block>): String {
        val sb = StringBuilder()
        for (b in blocks) {
            when (b) {
                is HeadingBlock -> sb.appendLine(inlineText(b.inlines))
                is ParagraphBlock -> sb.appendLine(inlineText(b.inlines))
                is CodeBlock -> sb.appendLine(b.code)
                is ListBlock -> for (item in b.items) sb.appendLine("• " + inlineText(item))
                is QuoteBlock -> sb.appendLine(inlineText(b.inlines))
                is HrBlock -> sb.appendLine("—")
            }
        }
        return sb.toString().trimEnd()
    }

    /** Render blok ke HTML sederhana (untuk Html.fromHtml di AiFragment). */
    fun toHtml(blocks: List<Block>): String {
        val sb = StringBuilder()
        fun esc(s: String): String = s.replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
        fun inlineHtml(inlines: List<Inline>): String {
            val out = StringBuilder()
            for (inline in inlines) {
                when (inline) {
                    is TextRun -> out.append(esc(inline.text))
                    is CodeRun -> out.append("<code>").append(esc(inline.code)).append("</code>")
                    is LinkRun -> out.append("<a href=\"").append(esc(inline.url)).append("\">")
                        .append(esc(inline.text)).append("</a>")
                    is BoldRun -> out.append("<b>").append(inlineHtml(inline.children)).append("</b>")
                    is ItalicRun -> out.append("<i>").append(inlineHtml(inline.children)).append("</i>")
                }
            }
            return out.toString()
        }
        for (b in blocks) {
            when (b) {
                is HeadingBlock -> sb.append("<h").append(b.level).append(">")
                    .append(inlineHtml(b.inlines)).append("</h").append(b.level).append(">")
                is ParagraphBlock -> sb.append("<p>").append(inlineHtml(b.inlines)).append("</p>")
                is CodeBlock -> sb.append("<pre>").append(esc(b.code)).append("</pre>")
                is ListBlock -> {
                    val tag = if (b.ordered) "ol" else "ul"
                    sb.append("<").append(tag).append(">")
                    for (item in b.items) sb.append("<li>").append(inlineHtml(item)).append("</li>")
                    sb.append("</").append(tag).append(">")
                }
                is QuoteBlock -> sb.append("<blockquote>").append(inlineHtml(b.inlines)).append("</blockquote>")
                is HrBlock -> sb.append("<hr/>")
            }
        }
        return sb.toString()
    }
}
