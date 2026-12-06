package com.bangmujer.misterdownloadmanager

import java.io.File
import java.nio.file.Files
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Unit test v0.7.0 Batch B AI (JVM murni — tanpa Android runtime):
 * 26 alat agen dengan konteks fake. Logika file diuji terhadap direktori
 * sementara; eval JS dijawab fake (skrip dikenali dari isinya).
 */
class V070BTest {

    private class FakeApiTester : IApiTester {
        override fun listRequests() = "1. GET Test API — https://api.test/x (terakhir: 200)"
        override fun readRequest(query: String) =
            if (query == "1" || query.contains("Test", ignoreCase = true))
                "GET Test API\nURL: https://api.test/x\nAuth: None\nBelum pernah dikirim."
            else "Request API tidak ditemukan: $query."
        override fun sendRequest(query: String) =
            if (query == "1") "Terkirim: GET Test API\nRespons: 200 OK • 12 ms • 4 byte\nBody:\n{}"
            else "Request API tidak ditemukan: $query."
    }

    private class FakeCtx(
        override val documentsDir: File,
        override val downloadsDir: File
    ) : IAiToolContext {
        override val version = "0.7.0-test"
        override val downloads = listOf(
            AiDownloadInfo("abc123456789", "video.mp4", "Downloading", 0.5, 512, 1024, "https://dl.test/v.mp4"),
            AiDownloadInfo("def987654321", "doc.pdf", "Completed", 1.0, 2048, 2048, "https://dl.test/d.pdf")
        )
        override val tabs = listOf(
            AiTabInfo("tab-111", "Google", "https://www.google.com", true, false),
            AiTabInfo("tab-222", "YouTube", "https://www.youtube.com", false, false)
        )
        override val bookmarks = listOf(AiBookmarkInfo("GitHub", "https://github.com"))
        override val browserHistory = listOf(AiHistoryInfo("A", "https://a.test/"))
        override val apiTester: IApiTester = FakeApiTester()

        override fun manageDownload(job: AiDownloadInfo, action: String) = when (action) {
            "start" -> "${job.title}: Queued."
            "pause" -> "Dijeda: ${job.title}"
            "retry" -> "${job.title}: Queued."
            "remove" -> "Download ${job.title} dihapus dari daftar (file-nya tetap ada)."
            else -> "Aksi tidak dikenal: $action"
        }
        override fun addDownload(url: String, fileName: String?) = "Diantre: ${fileName ?: "file"} ($url)"
        override fun openUrl(url: String) = "Dibuka di tab baru: $url"
        override fun closeTab(tabId: String) = "Tab ditutup: $tabId."
        override fun switchTab(tabId: String) = "Pindah ke tab: $tabId."
        override fun appInfo() = "MDM v0.7.0-test. Download: 2 total. Tab browser terbuka: 2."
        override fun evalPage(script: String) = when {
            script.contains("innerText") -> "Halo dunia"
            script.contains("outerHTML") -> "<html></html>"
            script.contains("localStorage") -> "{\"local\": {\"k\": \"v\"}, \"session\": {}}"
            script.contains("navigator.userAgent") ->
                "{\"ua\": \"TestUA\", \"width\": 800, \"height\": 600, \"dpr\": 1, \"charset\": \"UTF-8\", \"title\": \"T\", \"nav\": {\"duration\": 123}}"
            else -> "eval-ok"
        }
        override fun consoleLogs() = "[log] halo\n[error] boom"
        override fun networkRequests(limit: Int) = "GET 200 https://a.test/api (12 ms, fetch/xhr)"
        override fun getCookies() =
            "sesi — example.com/ (cookie sesi, httpOnly)\ntema — example.com/ (berlaku s.d. 2027-01-01)"
    }

    private fun tools(): Map<String, AiTool> {
        val tmp = Files.createTempDirectory("v070b").toFile()
        val ctx = FakeCtx(tmp, File(tmp, "Downloads").apply { mkdirs() })
        return AiToolsFactory.build(ctx).associateBy { it.name }
    }

    private fun run(tools: Map<String, AiTool>, name: String, args: Map<String, String> = emptyMap()) =
        tools.getValue(name).execute(args)

    @Test fun twentySixToolsWithIosNames() {
        val t = tools()
        assertEquals(26, t.size)
        val expected = setOf(
            "list_files", "read_file", "write_file", "list_downloads", "manage_download",
            "add_download", "list_tabs", "open_url", "get_page_text", "fetch_url", "app_info",
            "close_tab", "switch_tab", "search_downloads", "list_bookmarks", "list_history",
            "run_javascript", "get_page_html", "get_console_logs", "get_network_requests",
            "get_cookies", "get_storage", "get_page_info", "list_api_requests",
            "read_api_request", "send_api_request"
        )
        assertEquals(expected, t.keys)
    }

    @Test fun fileTools() {
        val tmp = Files.createTempDirectory("v070b-files").toFile()
        val ctx = FakeCtx(tmp, File(tmp, "Downloads").apply { mkdirs() })
        val t = AiToolsFactory.build(ctx).associateBy { it.name }
        File(tmp, "catatan.txt").writeText("isi catatan")
        assertTrue(run(t, "list_files").contains("catatan.txt"))
        assertEquals("isi catatan", run(t, "read_file", mapOf("path" to "catatan.txt")))
        assertTrue(run(t, "write_file", mapOf("path" to "sub/baru.txt", "content" to "baru")).startsWith("Ditulis sub/baru.txt"))
        assertEquals("baru", run(t, "read_file", mapOf("path" to "sub/baru.txt")))
        assertTrue(run(t, "read_file", mapOf("path" to "../keluar.txt")).contains("keluar dari folder aplikasi"))
        assertTrue(run(t, "read_file", mapOf("path" to "tidak-ada.txt")).contains("tidak ditemukan"))
        File(tmp, "besar.bin").writeBytes(ByteArray(70 * 1024))
        assertTrue(run(t, "read_file", mapOf("path" to "besar.bin")).contains("terlalu besar"))
    }

    @Test fun downloadTools() {
        val t = tools()
        val list = run(t, "list_downloads")
        assertTrue(list.contains("video.mp4") && list.contains("doc.pdf"))
        assertEquals("Dijeda: video.mp4", run(t, "manage_download", mapOf("id" to "1", "action" to "pause")))
        assertEquals(
            "Download video.mp4 dihapus dari daftar (file-nya tetap ada).",
            run(t, "manage_download", mapOf("id" to "abc123", "action" to "remove"))
        )
        assertTrue(run(t, "manage_download", mapOf("id" to "1", "action" to "hapus")).contains("Aksi tidak dikenal"))
        assertTrue(run(t, "manage_download", mapOf("id" to "99", "action" to "pause")).contains("tidak ditemukan"))
        assertTrue(run(t, "add_download", mapOf("url" to "https://x.test/f.mp4")).startsWith("Diantre:"))
        assertTrue(run(t, "search_downloads", mapOf("query" to "VIDEO")).contains("video.mp4"))
        assertTrue(run(t, "search_downloads", mapOf("query" to "zzz")).contains("Tidak ada download yang cocok"))
    }

    @Test fun tabTools() {
        val t = tools()
        val list = run(t, "list_tabs")
        assertTrue(list.contains("[aktif]") && list.contains("YouTube"))
        assertTrue(run(t, "open_url", mapOf("url" to "ftp://x")).contains("URL tidak valid"))
        assertEquals("Tab ditutup: tab-222.", run(t, "close_tab", mapOf("id" to "YouTube")))
        assertEquals("Pindah ke tab: tab-111.", run(t, "switch_tab", mapOf("id" to "tab-1")))
    }

    @Test fun pageTools() {
        val t = tools()
        assertEquals("Halo dunia", run(t, "get_page_text"))
        assertEquals("<html></html>", run(t, "get_page_html"))
        assertTrue(run(t, "get_storage").contains("k = v"))
        assertTrue(run(t, "get_page_info").contains("Waktu muat: 123 ms"))
        assertTrue(run(t, "get_console_logs").contains("[error] boom"))
        assertTrue(run(t, "get_network_requests").contains("GET 200"))
        val cookies = run(t, "get_cookies")
        assertTrue(cookies.contains("httpOnly"))
        assertFalse(cookies.contains("nilai-rahasia"))
        assertEquals("eval-ok", run(t, "run_javascript", mapOf("script" to "1+1")))
        assertTrue(run(t, "fetch_url", mapOf("url" to "nota-url")).contains("URL tidak valid"))
    }

    @Test fun miscAndApiTools() {
        val t = tools()
        assertTrue(run(t, "list_bookmarks").contains("GitHub"))
        assertTrue(run(t, "list_history").contains("https://a.test/"))
        assertTrue(run(t, "app_info").contains("Tab browser terbuka: 2"))
        assertTrue(run(t, "list_api_requests").contains("Test API"))
        assertTrue(run(t, "read_api_request", mapOf("request" to "Test")).contains("Auth: None"))
        assertTrue(run(t, "send_api_request", mapOf("request" to "1")).contains("Respons: 200 OK"))
        assertTrue(run(t, "read_api_request", mapOf("request" to "tidak-ada")).contains("tidak ditemukan"))
    }

    @Test fun devToolsLogScopeAndCap() {
        DevToolsLog.record("tab-1", "log", "halo")
        DevToolsLog.record("tab-1", "error", "boom")
        assertEquals(2, DevToolsLog.recent("tab-1").size)
        assertEquals(0, DevToolsLog.recent("tab-2").size)
        repeat(60) { DevToolsLog.record("tab-1", "log", "x$it") }
        assertEquals(50, DevToolsLog.recent("tab-1").size)
        DevToolsLog.clear("tab-1")
        assertEquals(0, DevToolsLog.recent("tab-1").size)
    }

    @Test fun resolveSandbox() {
        val tmp = Files.createTempDirectory("v070b-resolve").toFile()
        val dl = File(tmp, "Downloads").apply { mkdirs() }
        assertEquals(null, AiToolFiles.resolve(tmp, dl, "../keluar"))
        assertTrue(AiToolFiles.resolve(tmp, dl, "Downloads")?.canonicalPath?.startsWith(dl.canonicalPath) == true)
    }

    @Test fun stripHtmlAndTruncate() {
        // Tag diganti spasi (ala iOS stripHTML): </p><p> jadi dua spasi.
        assertEquals("Halo dunia  Baris dua", AiToolsFactory.stripHtml("<p>Halo dunia</p><p>Baris dua</p>"))
        assertEquals("abc\n…(dipotong, total 5 karakter)", AiToolsFactory.truncate("abcde", 3))
        assertEquals("abc", AiToolsFactory.truncate("abc", 3))
    }
}
