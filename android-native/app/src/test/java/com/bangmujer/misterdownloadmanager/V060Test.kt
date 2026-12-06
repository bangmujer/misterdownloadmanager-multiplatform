package com.bangmujer.misterdownloadmanager

import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.util.Calendar
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

/**
 * Unit test v0.6.0 Batch 1 Unduhan (JVM murni — tanpa Android runtime):
 * DownloadCategory, ChecksumVerifier, ArchiveExtractor (ZIP + TAR + zip-slip),
 * DownloadScheduler, TempCleaner, ClipboardLinkWatcher, filter kategori di
 * DownloadTableQuery. MediaMerger TIDAK diuji di sini (butuh android.media
 * MediaMuxer — hanya jalan di device/emulator); logikanya cerminan C# ffmpeg
 * yang jalurnya sudah teruji lewat MediaMerger.merge di device.
 */
class V060Test {

    // --- DownloadCategory ---

    @Test fun categoryByExtension() {
        assertEquals(DownloadCategory.VIDEO, DownloadCategoryHelper.classify("film.mp4"))
        assertEquals(DownloadCategory.MUSIC, DownloadCategoryHelper.classify("lagu.mp3"))
        assertEquals(DownloadCategory.COMPRESSED, DownloadCategoryHelper.classify("data.zip"))
        assertEquals(DownloadCategory.DOCUMENTS, DownloadCategoryHelper.classify("doc.pdf"))
        assertEquals(DownloadCategory.PROGRAMS, DownloadCategoryHelper.classify("setup.exe"))
        assertEquals(DownloadCategory.IMAGES, DownloadCategoryHelper.classify("foto.jpg"))
        assertEquals(DownloadCategory.TORRENTS, DownloadCategoryHelper.classify("x.torrent"))
        assertEquals(DownloadCategory.OTHER, DownloadCategoryHelper.classify("aneh.xyz"))
    }

    @Test fun categoryByMime() {
        assertEquals(DownloadCategory.VIDEO, DownloadCategoryHelper.classify("tanpa-ext", "video/mp4"))
        assertEquals(DownloadCategory.MUSIC, DownloadCategoryHelper.classify("tanpa-ext", "audio/mpeg"))
    }

    @Test fun tableQueryCategoryFilter() {
        val jobs = listOf(
            DownloadJob(title = "a.mp4", ext = "mp4"),
            DownloadJob(title = "b.zip", ext = "zip"),
            DownloadJob(title = "c.mp4", ext = "mp4")
        )
        val video = DownloadTableQuery.apply(jobs, DownloadFilter.ALL, null, DownloadSort.NEWEST, DownloadCategory.VIDEO)
        assertEquals(2, video.size)
        val music = DownloadTableQuery.apply(jobs, DownloadFilter.ALL, null, DownloadSort.NEWEST, DownloadCategory.MUSIC)
        assertEquals(0, music.size)
    }

    // --- ChecksumVerifier (hash "abc" sudah dikenal) ---

    @Test fun checksumKnownHashes() {
        val f = File.createTempFile("abc", ".txt")
        f.writeText("abc")
        assertEquals("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad",
            ChecksumVerifier.compute(f.path, "SHA256"))
        assertEquals("900150983cd24fb0d6963f7d28e17f72", ChecksumVerifier.compute(f.path, "MD5"))
        assertTrue(ChecksumVerifier.verify(f.path, "SHA256",
            "BA7816BF8F01CFEA414140DE5DAE2223B00361A396177A9CB410FF61F20015AD"))
        assertFalse(ChecksumVerifier.verify(f.path, "SHA256",
            "0000000000000000000000000000000000000000000000000000000000000000"))
        f.delete()
    }

    // --- ArchiveExtractor ---

    @Test fun zipRoundTrip() {
        val dir = createTempDir("mdm-zip")
        val zipPath = File(dir, "test.zip").path
        ZipOutputStream(File(zipPath).outputStream()).use { zip ->
            zip.putNextEntry(ZipEntry("a.txt")); zip.write("hello".toByteArray()); zip.closeEntry()
            zip.putNextEntry(ZipEntry("sub/b.txt")); zip.write("world".toByteArray()); zip.closeEntry()
        }
        val out = File(dir, "out")
        val files = ArchiveExtractor.extract(zipPath, out.path)
        assertEquals(2, files.size)
        assertEquals("hello", File(out, "a.txt").readText())
        assertEquals("world", File(out, "sub/b.txt").readText())
        assertTrue(ArchiveExtractor.isArchive("x.tar.gz"))
        assertFalse(ArchiveExtractor.isArchive("x.mp4"))
        dir.deleteRecursively()
    }

    @Test fun tarRoundTrip() {
        val dir = createTempDir("mdm-tar")
        val tarPath = File(dir, "test.tar")
        tarPath.outputStream().use { fs ->
            val header = ByteArray(512)
            "c.txt".toByteArray().copyInto(header)
            "00000000005\u0000".toByteArray().copyInto(header, 124)
            header[156] = '0'.code.toByte()
            fs.write(header)
            fs.write("tar!!".toByteArray())
            fs.write(ByteArray(512 - 5))
            fs.write(ByteArray(1024))
        }
        val out = File(dir, "out")
        val files = ArchiveExtractor.extract(tarPath.path, out.path)
        assertEquals(1, files.size)
        assertEquals("tar!!", File(out, "c.txt").readText())
        dir.deleteRecursively()
    }

    @Test fun zipSlipBlocked() {
        val dir = createTempDir("mdm-evil")
        val zipPath = File(dir, "evil.zip").path
        ZipOutputStream(File(zipPath).outputStream()).use { zip ->
            zip.putNextEntry(ZipEntry("../evil.txt")); zip.write("x".toByteArray()); zip.closeEntry()
        }
        var blocked = false
        try {
            ArchiveExtractor.extract(zipPath, File(dir, "out").path)
        } catch (_: IllegalStateException) {
            blocked = true
        }
        assertTrue(blocked)
        assertFalse(File(dir, "evil.txt").exists())
        dir.deleteRecursively()
    }

    // --- DownloadScheduler ---

    private fun millisAt(hour: Int): Long {
        val cal = Calendar.getInstance()
        cal.set(Calendar.HOUR_OF_DAY, hour)
        cal.set(Calendar.MINUTE, 0)
        cal.set(Calendar.SECOND, 0)
        cal.set(Calendar.MILLISECOND, 0)
        return cal.timeInMillis
    }

    @Test fun schedulerWindows() {
        assertTrue(DownloadScheduler(enabled = false).isWithinWindow(millisAt(3)))
        val night = DownloadScheduler(enabled = true, start = "22:00", end = "06:00")
        assertTrue(night.isWithinWindow(millisAt(23)))
        assertTrue(night.isWithinWindow(millisAt(5)))
        assertFalse(night.isWithinWindow(millisAt(12)))
        val day = DownloadScheduler(enabled = true, start = "09:00", end = "17:00")
        assertTrue(day.isWithinWindow(millisAt(10)))
        assertFalse(day.isWithinWindow(millisAt(18)))
    }

    // --- TempCleaner ---

    @Test fun tempCleanerKeepsLiveParts() {
        val dir = createTempDir("mdm-temp")
        File(dir, "orphan.part").writeText("x".repeat(100))
        File(dir, "live.part").writeText("y".repeat(50))
        File(dir, "film.mp4").writeText("z".repeat(10))
        assertEquals(150, TempCleaner.tempSize(dir))
        val orphans = TempCleaner.findOrphans(dir, listOf(File(dir, "live.part").path))
        assertEquals(1, orphans.size)
        assertTrue(orphans[0].name == "orphan.part")
        val (count, freed) = TempCleaner.cleanOrphans(dir, listOf(File(dir, "live.part").path))
        assertEquals(1, count)
        assertEquals(100, freed)
        assertTrue(File(dir, "live.part").exists())
        dir.deleteRecursively()
    }

    // --- ClipboardLinkWatcher ---

    @Test fun clipboardOfferedOnce() {
        var clipboard = "cek https://example.com/a dan http://x.test/b ya"
        val watcher = ClipboardLinkWatcher(readClipboard = { clipboard })
        assertEquals("https://example.com/a", watcher.poll())
        assertNull(watcher.poll())
        clipboard = "cek https://example.com/a lagi"
        assertNull(watcher.poll())
        clipboard = "baru https://baru.test/c"
        assertEquals("https://baru.test/c", watcher.poll())
        assertEquals(2, ClipboardLinkWatcher.extractUrls("a https://satu.test/1 b http://dua.test/2.").size)
    }

    // --- Batch 2: TranslateHelper + SiteSettings + ReaderMode ---

    @Test fun translateUrl() {
        assertEquals(
            "https://translate.google.com/translate?sl=auto&tl=id&u=https%3A%2F%2Fexample.com%2Fa%3Fx%3D1",
            TranslateHelper.buildUrl("https://example.com/a?x=1", "id")
        )
    }

    @Test fun siteSettingsPerHost() {
        val store = mutableMapOf<String, SiteSetting>()
        SiteSettingsStore.setForHost(store, "Example.COM",
            SiteSetting(userAgent = SiteUserAgent.DESKTOP, imagesEnabled = false))
        val got = SiteSettingsStore.getForHost(store, "example.com")
        assertTrue(got.desktopMode)
        assertFalse(got.imagesEnabled)
        assertEquals(SiteUserAgent.DEFAULT, SiteSettingsStore.getForHost(store, "lain.com").userAgent)
        assertTrue(SiteSettingsStore.resetForHost(store, "EXAMPLE.com"))
        assertEquals(0, store.size)
        assertEquals("sub.x.com", SiteSettingsStore.hostOf("https://sub.x.com/a"))
    }

    @Test fun readerParseResult() {
        val article = ReaderMode.parseResult("{\"title\": \"Judul\", \"text\": \"isi artikel dua kata\"}")
        assertEquals("Judul", article?.title)
        assertEquals(4, article?.wordCount)
        assertNull(ReaderMode.parseResult("{\"title\": \"\", \"text\": \"  \"}"))
        assertNull(ReaderMode.parseResult("bukan json"))
    }

    // --- Batch 3: MarkdownParser + AiAgent.tryParseToolCall ---

    @Test fun markdownParse() {
        val md = MarkdownParser.parse(
            "# Judul\n\nTeks **tebal** dan *miring* serta `kode` dan [tautan](https://x.test/).\n\n- satu\n- dua\n\n```\ncode()\n```"
        )
        assertEquals(4, md.size)
        val h = md[0] as MarkdownParser.HeadingBlock
        assertEquals(1, h.level)
        val p = md[1] as MarkdownParser.ParagraphBlock
        assertEquals("Teks tebal dan miring serta kode dan tautan.", MarkdownParser.inlineText(p.inlines))
        val l = md[2] as MarkdownParser.ListBlock
        assertEquals(2, l.items.size)
        assertFalse(l.ordered)
        val c = md[3] as MarkdownParser.CodeBlock
        assertEquals("code()", c.code)
        val plain = MarkdownParser.toPlainText(MarkdownParser.parse("## Sub\n\n- a\n- b"))
        assertTrue(plain.contains("Sub") && plain.contains("• a"))
    }

    @Test fun agentToolCallParsing() {
        val call = AiAgent.tryParseToolCall("{\"tool\": \"list_downloads\", \"args\": {\"filter\": \"active\"}}")
        assertEquals("list_downloads", call?.name)
        assertEquals("active", call?.args?.get("filter"))
        assertNull(AiAgent.tryParseToolCall("Halo, ini jawaban biasa."))
        assertNull(AiAgent.tryParseToolCall("{\"tool\": \"\"}"))
    }
}
