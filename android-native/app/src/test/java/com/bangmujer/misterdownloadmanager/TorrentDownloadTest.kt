package com.bangmujer.misterdownloadmanager

import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.security.MessageDigest

/**
 * Tes end-to-end JVM: TorrentDownload (Kotlin) mengunduh file 5 MB dari
 * seeder MonoTorrent (C#) yang jalan terpisah di port 50001, lewat tracker
 * mini [::1]:6969. Jalankan dulu: python3 ~/mdm-test/torrent/tracker.py
 * dan dotnet run di ~/tmp-dotnet/torrentseed (seeder hidup 150 detik).
 */
class TorrentDownloadTest {

    @Test(timeout = 120_000)
    fun downloadFromRealSeeder() {
        val torrentBytes = File("/home/hatch/mdm-test/torrent/test.torrent").readBytes()
        val meta = TorrentClient.parseTorrentBytes(torrentBytes)
        assertEquals("testfile.bin", meta.name)
        assertEquals(5L * 1024 * 1024, meta.totalSize)
        val dir = createTempDir("torrent-leech")
        val dl = TorrentDownload(meta, dir.absolutePath)
        dl.startFromTorrent(torrentBytes)
        val start = System.currentTimeMillis()
        while (dl.progress < 1.0 && System.currentTimeMillis() - start < 90_000) {
            Thread.sleep(500)
        }
        assertEquals(1.0, dl.progress, 0.001)
        val file = File(dir, "testfile.bin")
        assertTrue("file hasil unduhan tidak ada", file.exists())
        val sha = MessageDigest.getInstance("SHA-256").digest(file.readBytes())
            .joinToString("") { "%02x".format(it) }
        assertEquals("a083eacfb6151428822ae1acacfc2310cfbed798448c56190e9d0fa88a5e0404", sha)
    }
}
