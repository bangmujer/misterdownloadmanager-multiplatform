package com.bangmujer.misterdownloadmanager

import android.content.Context
import java.net.URI
import java.net.URLEncoder
import org.json.JSONArray
import org.json.JSONObject
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.UUID

/**
 * Halaman awal browser (port iOS StartPageView + SearchEngine +
 * ReadingListItem + browserHistory, v0.7.0 Batch A). Mirror dari
 * native/src/Mdm.Core/StartPage.cs — perilaku harus sama.
 */
object SearchEngine {
    val ALL = listOf("Google", "DuckDuckGo", "Bing", "Yahoo", "Ecosia", "Brave")
    const val DEFAULT = "Google"

    fun searchUrl(engine: String, query: String): String {
        val q = URLEncoder.encode(query, "UTF-8").replace("+", "%20")
        return when (engine) {
            "DuckDuckGo" -> "https://duckduckgo.com/?q=$q"
            "Bing" -> "https://www.bing.com/search?q=$q"
            "Yahoo" -> "https://search.yahoo.com/search?p=$q"
            "Ecosia" -> "https://www.ecosia.org/search?q=$q"
            "Brave" -> "https://search.brave.com/search?q=$q"
            else -> "https://www.google.com/search?q=$q"
        }
    }

    /** Resolusi input address bar (port iOS resolveAddressInput). */
    fun resolveAddressInput(raw: String, engine: String): String? {
        val text = raw.trim()
        if (text.isEmpty()) return null
        val lower = text.lowercase()
        val looksLikeHost = text.contains('.') || lower.startsWith("localhost")
        if (!looksLikeHost) return searchUrl(engine, text)
        if (text.startsWith("http://", ignoreCase = true) || text.startsWith("https://", ignoreCase = true)) return text
        val hostPart = lower.split('/')[0]
        val host = hostPart.split(':')[0]
        val octets = host.split('.')
        val isIpLiteral = octets.size == 4 && octets.all { it.toIntOrNull() != null }
        val isLocal = isIpLiteral || host == "localhost" || host.endsWith(".local")
        return (if (isLocal) "http://" else "https://") + text
    }
}

/** Satu bookmark / favorit halaman awal (port iOS BrowserBookmark). */
data class Bookmark(val id: String, val title: String, val url: String) {
    fun toJson() = JSONObject().put("Id", id).put("Title", title).put("Url", url)
    companion object {
        fun fromJson(o: JSONObject) = Bookmark(
            o.optString("Id", UUID.randomUUID().toString()),
            o.optString("Title", ""),
            o.optString("Url", "")
        )
        fun listFromJson(json: String): MutableList<Bookmark> {
            val list = mutableListOf<Bookmark>()
            try {
                val arr = JSONArray(json)
                for (i in 0 until arr.length()) list.add(fromJson(arr.getJSONObject(i)))
            } catch (e: Exception) { }
            return list
        }
        fun listToJson(list: List<Bookmark>): String {
            val arr = JSONArray()
            for (b in list) arr.put(b.toJson())
            return arr.toString()
        }
    }
}

/** Konfigurasi satu seksi halaman awal (port iOS StartPageSectionConfig). */
data class StartPageSectionConfig(val id: String, val visible: Boolean = true) {
    fun toJson() = JSONObject().put("Id", id).put("Visible", visible)
    companion object {
        fun fromJson(o: JSONObject) = StartPageSectionConfig(
            o.optString("Id", ""), o.optBoolean("Visible", true)
        )
        fun defaults(): List<StartPageSectionConfig> =
            StartPageSections.ORDER.map { StartPageSectionConfig(it) }
        fun listFromJson(json: String): MutableList<StartPageSectionConfig> {
            val list = mutableListOf<StartPageSectionConfig>()
            try {
                val arr = JSONArray(json)
                for (i in 0 until arr.length()) list.add(fromJson(arr.getJSONObject(i)))
            } catch (e: Exception) { }
            if (list.isEmpty()) return defaults().toMutableList()
            return list
        }
        fun listToJson(list: List<StartPageSectionConfig>): String {
            val arr = JSONArray()
            for (s in list) arr.put(s.toJson())
            return arr.toString()
        }
    }
}

object StartPageSections {
    val ORDER = listOf("favorites", "privacy", "reading", "recent", "frequent", "recommended")
    val TITLES = mapOf(
        "favorites" to "Situs Favorit",
        "privacy" to "Laporan Privasi",
        "reading" to "Daftar Bacaan",
        "recent" to "Terakhir Dikunjungi",
        "frequent" to "Sering Dikunjungi",
        "recommended" to "Rekomendasi"
    )
}

/** Satu item daftar bacaan (port iOS ReadingListItem). date = epoch millis. */
data class ReadingListItem(val id: String, val title: String, val url: String, val date: Long, val read: Boolean) {
    fun toJson() = JSONObject().put("Id", id).put("Title", title).put("Url", url).put("Date", date).put("Read", read)
    companion object {
        fun fromJson(o: JSONObject) = ReadingListItem(
            o.optString("Id", UUID.randomUUID().toString()),
            o.optString("Title", ""),
            o.optString("Url", ""),
            o.optLong("Date", 0L),
            o.optBoolean("Read", false)
        )
    }
}

/** Daftar bacaan (port iOS DownloadStore.readingList): JSON di filesDir. */
object ReadingListStore {
    private const val FILE = "mdm-reading-list.json"

    fun load(context: Context): MutableList<ReadingListItem> {
        val f = java.io.File(context.filesDir, FILE)
        if (!f.exists()) return mutableListOf()
        return try {
            val arr = JSONArray(f.readText())
            val list = mutableListOf<ReadingListItem>()
            for (i in 0 until arr.length()) list.add(ReadingListItem.fromJson(arr.getJSONObject(i)))
            list
        } catch (e: Exception) { mutableListOf() }
    }

    fun save(context: Context, items: List<ReadingListItem>) {
        try {
            val arr = JSONArray()
            for (item in items) arr.put(item.toJson())
            java.io.File(context.filesDir, FILE).writeText(arr.toString())
        } catch (e: Exception) { }
    }

    /** Tambah item; false bila URL sudah ada. */
    fun add(context: Context, title: String, url: String): Boolean {
        val items = load(context)
        if (items.any { it.url == url }) return false
        items.add(ReadingListItem(UUID.randomUUID().toString(), title, url, System.currentTimeMillis(), false))
        save(context, items)
        return true
    }

    fun remove(context: Context, id: String) {
        val items = load(context)
        items.removeAll { it.id == id }
        save(context, items)
    }

    fun markRead(context: Context, id: String, read: Boolean) {
        val items = load(context)
        val idx = items.indexOfFirst { it.id == id }
        if (idx < 0) return
        items[idx] = items[idx].copy(read = read)
        save(context, items)
    }

    /** Hapus semua item yang sudah dibaca; kembalikan jumlah yang dihapus. */
    fun clearRead(context: Context): Int {
        val items = load(context)
        val n = items.count { it.read }
        if (n > 0) {
            items.removeAll { it.read }
            save(context, items)
        }
        return n
    }
}

/** Satu entri riwayat browser (port iOS BrowserHistoryEntry). date = epoch millis. */
data class BrowserHistoryEntry(val id: String, val title: String, val url: String, val date: Long) {
    fun toJson() = JSONObject().put("Id", id).put("Title", title).put("Url", url).put("Date", date)
    companion object {
        fun fromJson(o: JSONObject) = BrowserHistoryEntry(
            o.optString("Id", UUID.randomUUID().toString()),
            o.optString("Title", ""),
            o.optString("Url", ""),
            o.optLong("Date", 0L)
        )
    }
}

/** Riwayat browser (port iOS DownloadStore.browserHistory): JSON di filesDir, maks 500. */
object BrowserHistoryStore {
    const val MAX_ENTRIES = 500
    private const val FILE = "mdm-browser-history.json"

    fun load(context: Context): MutableList<BrowserHistoryEntry> {
        val f = java.io.File(context.filesDir, FILE)
        if (!f.exists()) return mutableListOf()
        return try {
            val arr = JSONArray(f.readText())
            val list = mutableListOf<BrowserHistoryEntry>()
            for (i in 0 until arr.length()) list.add(BrowserHistoryEntry.fromJson(arr.getJSONObject(i)))
            list
        } catch (e: Exception) { mutableListOf() }
    }

    fun save(context: Context, items: List<BrowserHistoryEntry>) {
        try {
            val trimmed = items.takeLast(MAX_ENTRIES)
            val arr = JSONArray()
            for (item in trimmed) arr.put(item.toJson())
            java.io.File(context.filesDir, FILE).writeText(arr.toString())
        } catch (e: Exception) { }
    }

    fun add(context: Context, title: String, url: String) {
        val items = load(context)
        if (items.isNotEmpty() && items.last().url == url) return
        items.add(BrowserHistoryEntry(UUID.randomUUID().toString(), title, url, System.currentTimeMillis()))
        save(context, items)
    }

    fun remove(context: Context, id: String) {
        val items = load(context)
        items.removeAll { it.id == id }
        save(context, items)
    }

    fun clear(context: Context) {
        try { java.io.File(context.filesDir, FILE).delete() } catch (e: Exception) { }
    }
}

/** Data turunan halaman awal dari riwayat browser (port iOS StartPageView). */
object StartPageData {
    /** Host bersih untuk favicon + pengelompokan (huruf kecil, tanpa www.). */
    fun hostOf(url: String?): String? {
        return try {
            val uri = URI(url)
            var host = (uri.host ?: return null).lowercase()
            if (host.startsWith("www.")) host = host.substring(4)
            if (host.isEmpty()) null else host
        } catch (e: Exception) { null }
    }

    /** URL favicon (port iOS FaviconView — layanan Google s2). */
    fun faviconUrl(host: String): String =
        "https://www.google.com/s2/favicons?domain=${URLEncoder.encode(host, "UTF-8")}&sz=64"

    /** Entri terbaru per host (maks 4), terbaru dulu. */
    fun recentItems(history: List<BrowserHistoryEntry>, count: Int = 4): List<BrowserHistoryEntry> {
        val latestByHost = linkedMapOf<String, BrowserHistoryEntry>()
        for (entry in history) {
            val host = hostOf(entry.url) ?: continue
            val cur = latestByHost[host]
            if (cur == null || entry.date > cur.date) latestByHost[host] = entry
        }
        return latestByHost.values.sortedByDescending { it.date }.take(count)
    }

    /** Host paling sering dikunjungi (maks 4): jumlah kunjungan desc, lalu terbaru. */
    fun frequentItems(history: List<BrowserHistoryEntry>, count: Int = 4): List<Pair<BrowserHistoryEntry, Int>> {
        val latestByHost = linkedMapOf<String, BrowserHistoryEntry>()
        val counts = mutableMapOf<String, Int>()
        for (entry in history) {
            val host = hostOf(entry.url) ?: continue
            counts[host] = (counts[host] ?: 0) + 1
            val cur = latestByHost[host]
            if (cur == null || entry.date > cur.date) latestByHost[host] = entry
        }
        return latestByHost.map { (host, entry) -> entry to (counts[host] ?: 0) }
            .sortedWith(compareByDescending<Pair<BrowserHistoryEntry, Int>> { it.second }.thenByDescending { it.first.date })
            .take(count)
    }

    /** Jumlah host berbeda yang dikunjungi 7 hari terakhir (kartu privasi). */
    fun distinctHostsLast7Days(history: List<BrowserHistoryEntry>): Int {
        val cutoff = System.currentTimeMillis() - 7L * 24 * 60 * 60 * 1000
        return history.filter { it.date >= cutoff }.mapNotNull { hostOf(it.url) }.distinct().size
    }

    /** Footnote tanggal relatif (ala iOS relativeDayString). */
    fun relativeDayString(dateMs: Long): String {
        val days = ((System.currentTimeMillis() - dateMs) / (24 * 60 * 60 * 1000)).toInt()
        return when {
            days <= 0 -> "Hari ini"
            days == 1 -> "Kemarin"
            days <= 7 -> "$days hari lalu"
            else -> SimpleDateFormat("d MMM yyyy", Locale("id", "ID")).format(Date(dateMs))
        }
    }

    /** Daftar kurasi bawaan (port iOS StartPageView.recommendedSites): saran statis. */
    val RECOMMENDED_SITES = listOf(
        Triple("Wikipedia", "id.wikipedia.org", "https://id.wikipedia.org"),
        Triple("YouTube", "www.youtube.com", "https://www.youtube.com"),
        Triple("GitHub", "github.com", "https://github.com"),
        Triple("Stack Overflow", "stackoverflow.com", "https://stackoverflow.com"),
        Triple("MDN Web Docs", "developer.mozilla.org", "https://developer.mozilla.org"),
        Triple("Kompas", "www.kompas.com", "https://www.kompas.com"),
        Triple("detikcom", "www.detik.com", "https://www.detik.com"),
        Triple("Tokopedia", "www.tokopedia.com", "https://www.tokopedia.com")
    )
}
