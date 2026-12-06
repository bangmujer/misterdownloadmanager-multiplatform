package com.bangmujer.misterdownloadmanager

import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.TimeUnit
import org.json.JSONObject

/** Satu unduhan untuk alat agen (DTO agar logika alat bisa dites tanpa UI). */
data class AiDownloadInfo(
    val id: String, val title: String, val status: String,
    val progress: Double, val received: Long, val total: Long, val url: String
)

/** Satu tab browser untuk alat agen. */
data class AiTabInfo(
    val id: String, val title: String, val url: String,
    val isActive: Boolean, val isIncognito: Boolean
)

/** Satu bookmark untuk alat agen. */
data class AiBookmarkInfo(val title: String, val url: String)

/** Satu entri riwayat browser untuk alat agen. */
data class AiHistoryInfo(val title: String, val url: String)

/**
 * API Tester untuk alat agen (Batch C): hanya request yang sudah tersimpan
 * yang bisa dibaca/dikirim — AI tidak bisa membuat URL baru.
 */
interface IApiTester {
    fun listRequests(): String
    fun readRequest(query: String): String
    fun sendRequest(query: String): String
}

/**
 * Konteks yang dibutuhkan 26 alat agen (port iOS AgentToolRunner).
 * Diimplementasikan oleh AiFragment (punya akses ke tab, WebView,
 * DownloadManager, dan file app). Semua yang bisa murni (format,
 * sandbox path, batas potong) tinggal di factory agar bisa dites.
 * Semua metode dipanggil dari thread pekerja AiAgent — [evalPage]
 * boleh memblokir (CountDownLatch) sampai hasil JS kembali.
 */
interface IAiToolContext {
    val documentsDir: File
    val downloadsDir: File
    val version: String
    val downloads: List<AiDownloadInfo>
    val tabs: List<AiTabInfo>
    val bookmarks: List<AiBookmarkInfo>
    val browserHistory: List<AiHistoryInfo>
    val apiTester: IApiTester?

    fun manageDownload(job: AiDownloadInfo, action: String): String
    fun addDownload(url: String, fileName: String?): String
    fun openUrl(url: String): String
    fun closeTab(tabId: String): String
    fun switchTab(tabId: String): String
    fun appInfo(): String

    /** Evaluasi JS di tab aktif; kembalikan hasil sebagai string ("" bila gagal). */
    fun evalPage(script: String): String

    /** Log console tab aktif (diisi bridge DevTools Batch C; kosong bila belum ada). */
    fun consoleLogs(): String

    /** Request jaringan terekam tab aktif (dari ForensicStore). */
    fun networkRequests(limit: Int): String

    /**
     * Cookie tab aktif: HANYA nama, domain, path, dan masa berlaku —
     * nilai cookie TIDAK PERNAH dikembalikan (aturan iOS: token sesi
     * tidak boleh sampai ke model).
     */
    fun getCookies(): String
}

/**
 * Log console halaman (port iOS BrowserSession.consoleLogs): ring buffer
 * 50 entri terakhir per scope (id tab / host). Diisi bridge DevTools
 * (Batch C); alat agen get_console_logs membacanya dari sini.
 */
object DevToolsLog {
    data class Entry(val timeMs: Long, val level: String, val text: String)

    private val byScope = mutableMapOf<String, MutableList<Entry>>()

    @Synchronized
    fun record(scope: String, level: String, text: String) {
        val list = byScope.getOrPut(scope) { mutableListOf() }
        list.add(Entry(System.currentTimeMillis(), level, text))
        while (list.size > 50) list.removeAt(0)
    }

    @Synchronized
    fun recent(scope: String): List<Entry> = byScope[scope]?.toList() ?: emptyList()

    @Synchronized
    fun clear(scope: String) {
        byScope.remove(scope)
    }
}

/**
 * File di dalam sandbox app untuk alat agen (port iOS resolvedPath):
 * path relatif terhadap documentsDir; segmen pertama "Downloads"
 * dialihkan ke folder unduhan. Path yang keluar dari sandbox ditolak.
 */
object AiToolFiles {
    fun resolve(documentsDir: File, downloadsDir: File, path: String): File? {
        val base = documentsDir.canonicalFile
        val parts = path.replace('\\', '/').split('/').filter { it.isNotEmpty() }
        val target: File
        val root: File
        if (parts.isNotEmpty() && parts[0].equals("Downloads", ignoreCase = true)) {
            root = downloadsDir.canonicalFile
            target = if (parts.size == 1) root else File(root, parts.drop(1).joinToString(File.separator))
        } else {
            root = base
            target = if (parts.isEmpty()) base else File(base, parts.joinToString(File.separator))
        }
        val canon = target.canonicalFile
        if (canon != root && !canon.path.startsWith(root.path + File.separator)) return null
        return canon
    }

    fun listFiles(documentsDir: File, downloadsDir: File, path: String): String {
        val dir = resolve(documentsDir, downloadsDir, path)
            ?: return "Path tidak valid atau keluar dari folder aplikasi."
        if (!dir.isDirectory) return "Folder tidak ditemukan: ${if (path.isEmpty()) "(utama)" else path}."
        val entries = dir.listFiles()?.toList() ?: return "Folder tidak bisa dibaca: $path."
        if (entries.isEmpty()) return "Folder kosong."
        return entries.sortedBy { it.name.lowercase() }.take(100).joinToString("\n") { f ->
            if (f.isDirectory) "${f.name}/" else "${f.name} (${formatBytes(f.length())})"
        }
    }

    fun readFile(documentsDir: File, downloadsDir: File, path: String): String {
        if (path.isBlank()) return "Path tidak valid."
        val file = resolve(documentsDir, downloadsDir, path)
            ?: return "Path tidak valid atau keluar dari folder aplikasi."
        if (!file.isFile) return "File tidak ditemukan: $path."
        val bytes = try {
            file.readBytes()
        } catch (_: Exception) {
            return "File tidak bisa dibaca: $path."
        }
        if (bytes.size > 64 * 1024) return "File terlalu besar (${formatBytes(bytes.size.toLong())}, maks 64 KB)."
        val text = String(bytes, Charsets.UTF_8)
        if (text.contains('\u0000')) return "File bukan teks yang bisa dibaca: $path."
        return if (text.isEmpty()) "(File kosong.)" else text
    }

    fun writeFile(documentsDir: File, downloadsDir: File, path: String, content: String): String {
        if (path.isBlank()) return "Path tidak valid."
        val file = resolve(documentsDir, downloadsDir, path)
            ?: return "Path tidak valid atau keluar dari folder aplikasi."
        return try {
            file.parentFile?.mkdirs()
            file.writeText(content, Charsets.UTF_8)
            "Ditulis $path (${content.toByteArray(Charsets.UTF_8).size} byte)."
        } catch (e: Exception) {
            "Gagal menulis $path: ${e.message}"
        }
    }

    fun formatBytes(n: Long): String = when {
        n < 1024 -> "$n B"
        n < 1024 * 1024 -> "${"%.0f".format(n / 1024.0)} KB"
        else -> "${"%.1f".format(n / 1024.0 / 1024.0)} MB"
    }
}

/**
 * 26 alat agen AI (port iOS AgentTool.all): 5 yang sudah ada diganti
 * namanya ke nama iOS (page_info → get_page_info, pause/resume →
 * manage_download, enqueue_link → add_download) + 21 baru. Semua aksi
 * hanya baca + antre/jeda/lanjut unduhan — tidak ada hapus file, tidak
 * ada kirim data keluar tanpa konfirmasi per alat (AiAgent).
 * Nilai cookie TIDAK PERNAH dikirim ke model (hanya nama/domain/path/
 * masa berlaku); token/password/API key di API Tester disembunyikan.
 */
object AiToolsFactory {
    // --- Skrip JS bersama (port iOS DevToolsBridge + AgentToolRunner) ---
    internal const val PAGE_TEXT_SCRIPT =
        "(function(){ try { return (document.body ? (document.body.innerText || '') : ''); } catch (e) { return 'Error: ' + e.message; } })()"

    internal const val PAGE_HTML_SCRIPT =
        "(function(){ try { return document.documentElement.outerHTML || ''; } catch (e) { return 'Error: ' + e.message; } })()"

    internal const val STORAGE_DUMP_SCRIPT =
        "(function(){ var ls = {}, ss = {}; try { for (var i = 0; i < localStorage.length; i++) { var k = localStorage.key(i); ls[k] = String(localStorage.getItem(k)).slice(0, 300); } } catch (e) {} try { for (var j = 0; j < sessionStorage.length; j++) { var k2 = sessionStorage.key(j); ss[k2] = String(sessionStorage.getItem(k2)).slice(0, 300); } } catch (e2) {} return JSON.stringify({cookie: document.cookie || '', local: ls, session: ss}); })()"

    internal const val PAGE_INFO_SCRIPT =
        "(function(){ var nav = {}; try { var n = performance.getEntriesByType('navigation')[0]; if (n) nav = {duration: Math.round(n.duration), domContentLoaded: Math.round(n.domContentLoadedEventEnd), load: Math.round(n.loadEventEnd)}; } catch (e) {} return JSON.stringify({ua: navigator.userAgent, width: window.innerWidth, height: window.innerHeight, dpr: window.devicePixelRatio || 1, charset: document.characterSet || '', title: document.title || '', nav: nav}); })()"

    /** Bungkus script agar hasilnya selalu string (port iOS runJavaScript). */
    internal fun wrapRunJavascript(script: String): String {
        val encoded = JSONObject.quote(script)
        return "(function(){ try { const __mdmR = eval($encoded); if (__mdmR === undefined) return 'undefined'; if (typeof __mdmR === 'function') return '[function ' + (__mdmR.name || 'anonymous') + ']'; try { const __mdmJ = JSON.stringify(__mdmR); if (__mdmJ !== undefined) return __mdmJ; } catch (__mdmE) {} return String(__mdmR); } catch (__mdmE) { return 'Error: ' + (__mdmE && __mdmE.message ? __mdmE.message : String(__mdmE)); } })()"
    }

    internal fun truncate(text: String, max: Int, note: String? = null): String {
        if (text.length <= max) return text
        return text.substring(0, max) + (note ?: "\n…(dipotong, total ${text.length} karakter)")
    }

    /** Cari item by nomor urut (1-based), awalan id, atau kata kunci judul. */
    internal fun <T> findByQuery(
        items: List<T>, query: String, id: (T) -> String, title: (T) -> String
    ): T? {
        val needle = query.trim()
        if (needle.isEmpty()) return null
        val n = needle.toIntOrNull()
        if (n != null && n in 1..items.size) return items[n - 1]
        val lower = needle.lowercase()
        return items.firstOrNull { id(it).lowercase().startsWith(lower) }
            ?: items.firstOrNull { title(it).lowercase().contains(lower) }
    }

    private fun formatDownload(j: AiDownloadInfo, index: Int? = null): String {
        val total = if (j.total > 0) AiToolFiles.formatBytes(j.total) else "?"
        val prefix = if (index != null) "$index. " else ""
        val shortId = j.id.take(8)
        return "$prefix[$shortId] ${j.title} — ${j.status}, ${(j.progress * 100).toInt()}%, " +
            "${AiToolFiles.formatBytes(j.received)}/$total — ${j.url}"
    }

    fun build(ctx: IAiToolContext): List<AiTool> = listOf(
        AiTool("list_files",
            "Lihat isi folder di dalam aplikasi. Folder download ada di path \"Downloads\".",
            { args -> AiToolFiles.listFiles(ctx.documentsDir, ctx.downloadsDir, args["path"] ?: "") }),

        AiTool("read_file",
            "Baca file teks di dalam folder dokumen aplikasi (maks 64 KB). File biner tidak bisa dibaca.",
            { args -> AiToolFiles.readFile(ctx.documentsDir, ctx.downloadsDir, args["path"] ?: "") }),

        AiTool("write_file",
            "Tulis file teks baru atau timpa file teks di dalam folder dokumen aplikasi. Path tidak boleh keluar dari folder aplikasi.",
            { args -> AiToolFiles.writeFile(ctx.documentsDir, ctx.downloadsDir, args["path"] ?: "", args["content"] ?: "") }),

        AiTool("list_downloads",
            "Lihat semua download beserta status, progres, dan ukurannya.",
            {
                if (ctx.downloads.isEmpty()) "Belum ada download."
                else ctx.downloads.mapIndexed { i, j -> formatDownload(j, i + 1) }.take(30).joinToString("\n")
            }),

        AiTool("manage_download",
            "Mulai, jeda, ulangi, atau hapus satu download. remove tidak menghapus file yang sudah selesai.",
            { args ->
                val id = args["id"] ?: ""
                val action = args["action"] ?: ""
                val job = findByQuery(ctx.downloads, id, { it.id }, { it.title })
                    ?: return@AiTool "Download tidak ditemukan: $id. Lihat dulu list_downloads."
                if (action !in listOf("start", "pause", "retry", "remove"))
                    return@AiTool "Aksi tidak dikenal: $action. Pakai start, pause, retry, atau remove."
                ctx.manageDownload(job, action)
            }),

        AiTool("add_download",
            "Tambah download baru dari sebuah URL.",
            { args ->
                val url = args["url"] ?: ""
                if (url.isBlank()) "URL tidak valid atau ditolak: (kosong)."
                else ctx.addDownload(url, args["fileName"]?.takeIf { it.isNotBlank() })
            }),

        AiTool("list_tabs",
            "Lihat tab browser yang sedang terbuka beserta judul dan URL-nya.",
            {
                if (ctx.tabs.isEmpty()) "Tidak ada tab."
                else ctx.tabs.mapIndexed { i, t ->
                    "${i + 1}. ${t.title} — ${if (t.url.isEmpty()) "(tab baru)" else t.url}" +
                        (if (t.isActive) " [aktif]" else "") + (if (t.isIncognito) " [incognito]" else "")
                }.joinToString("\n")
            }),

        AiTool("open_url",
            "Buka URL di tab browser baru.",
            { args ->
                val url = args["url"] ?: ""
                val ok = try {
                    val u = java.net.URI(url)
                    (u.scheme == "http" || u.scheme == "https") && u.host != null
                } catch (_: Exception) {
                    false
                }
                if (!ok) "URL tidak valid: $url."
                else ctx.openUrl(url)
            }),

        AiTool("get_page_text",
            "Baca teks halaman yang sedang terbuka di tab browser aktif (dipotong 6000 karakter).",
            {
                val text = ctx.evalPage(PAGE_TEXT_SCRIPT).trim()
                if (text.isEmpty()) "Halaman aktif tidak punya teks yang bisa dibaca."
                else truncate(text, 6000)
            }),

        AiTool("fetch_url",
            "Ambil isi sebuah URL lewat jaringan dan kembalikan sebagai teks (tag HTML dibersihkan, dipotong 8000 karakter).",
            { args -> fetchUrl(args["url"] ?: "") }),

        AiTool("app_info",
            "Info aplikasi: versi, jumlah download per status, jumlah file, dan jumlah tab browser.",
            { ctx.appInfo() }),

        AiTool("close_tab",
            "Tutup satu tab browser. Tab terakhir tidak ditutup, tapi dikembalikan ke halaman awal.",
            { args ->
                val id = args["id"] ?: ""
                val tab = findByQuery(ctx.tabs, id, { it.id }, { it.title })
                    ?: return@AiTool "Tab tidak ditemukan: $id. Lihat dulu list_tabs."
                ctx.closeTab(tab.id)
            }),

        AiTool("switch_tab",
            "Pindah ke tab browser lain dan jadikan tab aktif.",
            { args ->
                val id = args["id"] ?: ""
                val tab = findByQuery(ctx.tabs, id, { it.id }, { it.title })
                    ?: return@AiTool "Tab tidak ditemukan: $id. Lihat dulu list_tabs."
                ctx.switchTab(tab.id)
            }),

        AiTool("search_downloads",
            "Cari download berdasarkan nama file (tidak peduli huruf besar/kecil).",
            { args ->
                val q = (args["query"] ?: "").trim().lowercase()
                val matches = ctx.downloads.filter { q.isEmpty() || it.title.lowercase().contains(q) }
                if (matches.isEmpty()) "Tidak ada download yang cocok dengan \"${args["query"] ?: ""}\"."
                else matches.take(20).mapIndexed { i, j -> formatDownload(j, i + 1) }.joinToString("\n")
            }),

        AiTool("list_bookmarks",
            "Lihat bookmark browser yang tersimpan beserta URL-nya.",
            {
                if (ctx.bookmarks.isEmpty()) "Belum ada bookmark."
                else ctx.bookmarks.mapIndexed { i, b -> "${i + 1}. ${b.title} — ${b.url}" }.joinToString("\n")
            }),

        AiTool("list_history",
            "Lihat 30 entri riwayat browser terbaru beserta judul dan URL-nya.",
            {
                if (ctx.browserHistory.isEmpty()) "Riwayat browser kosong."
                else ctx.browserHistory.take(30).joinToString("\n") { e ->
                    "${if (e.title.isEmpty()) e.url else e.title} — ${e.url}"
                }
            }),

        AiTool("run_javascript",
            "Jalankan JavaScript di tab browser aktif dan kembalikan hasilnya. Ini console DevTools-nya: baca document.scripts, query DOM, panggil fetch, periksa localStorage — semua dari konteks halaman itu sendiri.",
            { args ->
                val script = (args["script"] ?: "").trim()
                if (script.isEmpty()) "Script kosong."
                else truncate(ctx.evalPage(wrapRunJavascript(script)), 8000)
            }),

        AiTool("get_page_html",
            "Ambil HTML mentah (outerHTML) tab browser aktif, dipotong 8000 karakter.",
            {
                val html = ctx.evalPage(PAGE_HTML_SCRIPT)
                if (html.isEmpty() || html == "null") "Tab aktif belum memuat halaman."
                else truncate(html, 8000, "\n…(HTML dipotong, total ${html.length} karakter)")
            }),

        AiTool("get_console_logs",
            "Lihat 50 log console terakhir tab browser aktif (console.log/warn/error dan error JavaScript halaman). Log direkam sejak halaman dimuat.",
            { ctx.consoleLogs() }),

        AiTool("get_network_requests",
            "Lihat request jaringan yang terekam di tab browser aktif: navigasi plus fetch/XHR beserta method, status, durasi, dan cuplikan isi respons.",
            { args ->
                val limit = (args["limit"]?.toIntOrNull() ?: 20).coerceIn(1, 30)
                ctx.networkRequests(limit)
            }),

        AiTool("get_cookies",
            "Lihat cookie tab browser aktif: hanya nama, domain, path, dan masa berlaku. Nilai cookie TIDAK PERNAH dikirim ke model.",
            { ctx.getCookies() }),

        AiTool("get_storage",
            "Baca localStorage dan sessionStorage tab browser aktif (nilai dipotong 300 karakter).",
            {
                val json = ctx.evalPage(STORAGE_DUMP_SCRIPT)
                if (json.isEmpty()) "Info storage tidak tersedia."
                else try {
                    val root = JSONObject(json)
                    val parts = mutableListOf<String>()
                    fun addSection(name: String, key: String) {
                        val obj = root.optJSONObject(key)
                        if (obj == null || obj.length() == 0) {
                            parts.add("$name: (kosong)")
                            return
                        }
                        parts.add("$name:")
                        val keys = obj.keys().asSequence().toList().sorted()
                        for (k in keys) parts.add("  $k = ${obj.optString(k, "")}")
                    }
                    addSection("localStorage", "local")
                    addSection("sessionStorage", "session")
                    truncate(parts.joinToString("\n"), 8000)
                } catch (_: Exception) {
                    "Info storage tidak bisa dibaca."
                }
            }),

        AiTool("get_page_info",
            "Info halaman tab browser aktif: URL, judul, user-agent, ukuran viewport, charset, dan waktu muat.",
            {
                val json = ctx.evalPage(PAGE_INFO_SCRIPT)
                if (json.isEmpty()) "Info halaman tidak tersedia."
                else try {
                    val root = JSONObject(json)
                    val lines = mutableListOf<String>()
                    root.optString("title", "").takeIf { it.isNotEmpty() }?.let { lines.add("Judul: $it") }
                    root.optString("ua", "").takeIf { it.isNotEmpty() }?.let { lines.add("User-Agent: $it") }
                    if (root.has("width") && root.has("height"))
                        lines.add("Viewport: ${root.optInt("width")}×${root.optInt("height")}")
                    if (root.has("dpr")) lines.add("DPR: ${root.optDouble("dpr")}")
                    root.optString("charset", "").takeIf { it.isNotEmpty() }?.let { lines.add("Charset: $it") }
                    val nav = root.optJSONObject("nav")
                    if (nav != null && nav.has("duration")) {
                        var timing = "Waktu muat: ${nav.optInt("duration")} ms"
                        if (nav.has("domContentLoaded")) timing += ", DOMContentLoaded ${nav.optInt("domContentLoaded")} ms"
                        if (nav.has("load")) timing += ", load ${nav.optInt("load")} ms"
                        lines.add(timing)
                    }
                    if (lines.isEmpty()) "Info halaman tidak tersedia." else lines.joinToString("\n")
                } catch (_: Exception) {
                    "Info halaman tidak bisa dibaca."
                }
            }),

        AiTool("list_api_requests",
            "Daftar request API yang tersimpan di API Tester: nama, method, URL, dan status terakhir.",
            { ctx.apiTester?.listRequests() ?: "Belum ada request API tersimpan. Buka tab API untuk membuatnya." }),

        AiTool("read_api_request",
            "Baca detail satu request API tersimpan (method, URL, query, header, jenis auth, body) beserta respons terakhirnya. Nilai token, password, dan API key TIDAK PERNAH ditampilkan.",
            { args -> ctx.apiTester?.readRequest(args["request"] ?: "") ?: "Belum ada request API tersimpan. Buka tab API untuk membuatnya." }),

        AiTool("send_api_request",
            "Kirim satu request API yang sudah tersimpan di API Tester dan baca respons lengkapnya (status, header, body). Hanya request tersimpan yang bisa dikirim — AI tidak bisa membuat URL baru.",
            { args -> ctx.apiTester?.sendRequest(args["request"] ?: "") ?: "Belum ada request API tersimpan. Buka tab API untuk membuatnya." })
    )

    /** Ambil isi URL lewat jaringan, bersihkan tag HTML (port iOS fetchURL/stripHTML). */
    internal fun fetchUrl(urlString: String): String {
        val uri = try {
            val u = java.net.URI(urlString)
            if (u.scheme != "http" && u.scheme != "https") return "URL tidak valid: $urlString."
            u
        } catch (_: Exception) {
            return "URL tidak valid: $urlString."
        }
        return try {
            val conn = URL(uri.toString()).openConnection() as HttpURLConnection
            conn.connectTimeout = 20_000
            conn.readTimeout = 20_000
            conn.setRequestProperty("User-Agent", "Mozilla/5.0")
            val code = conn.responseCode
            if (code !in 200..299) return "HTTP $code untuk $urlString."
            val bytes = conn.inputStream.readBytes()
            val capped = if (bytes.size > 100 * 1024) bytes.copyOf(100 * 1024) else bytes
            val text = stripHtml(String(capped, Charsets.UTF_8)).trim()
            if (text.isEmpty()) "(Tidak ada teks.)" else truncate(text, 8000)
        } catch (e: Exception) {
            "Gagal mengambil $urlString: ${e.message}"
        }
    }

    internal fun stripHtml(html: String): String {
        var out = html.replace(
            Regex("<script[^>]*>.*?</script>", setOf(RegexOption.DOT_MATCHES_ALL, RegexOption.IGNORE_CASE)), " ")
        out = out.replace(
            Regex("<style[^>]*>.*?</style>", setOf(RegexOption.DOT_MATCHES_ALL, RegexOption.IGNORE_CASE)), " ")
        out = out.replace(Regex("<[^>]+>"), " ")
        out = out.replace("&nbsp;", " ").replace("&amp;", "&").replace("&lt;", "<")
            .replace("&gt;", ">").replace("&quot;", "\"")
        return out.lines().map { it.trim() }.filter { it.isNotEmpty() }.joinToString("\n")
    }
}
