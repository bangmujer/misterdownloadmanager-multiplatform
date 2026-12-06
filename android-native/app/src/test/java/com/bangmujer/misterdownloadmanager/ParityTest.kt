package com.bangmujer.misterdownloadmanager

import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Unit test paritas v1.1.20 (JVM murni — tanpa Android runtime):
 * ClosedTabStack (stack 10 tab terakhir) + DownloadTableQuery
 * (filter/cari/sortir). Padanan C#-nya diuji harness paritytest (31/31).
 * pauseAll/resumeAll tidak bisa diuji di JVM murni (DownloadManager
 * butuh Context + Looper) — logikanya cerminan C# yang sudah teruji.
 */
class ParityTest {

    // --- ClosedTabStack ---

    @Test fun recordAndReopenLifo() {
        val s = ClosedTabStack()
        s.record("Google", "https://www.google.com")
        s.record("Terabox", "https://www.terabox.com")
        assertEquals(2, s.count)
        assertEquals("https://www.terabox.com", s.reopen()?.url)
        assertEquals("https://www.google.com", s.reopen()?.url)
        assertNull(s.reopen())
        assertEquals(0, s.count)
    }

    @Test fun emptyUrlNotRecorded() {
        val s = ClosedTabStack()
        s.record("", "")
        s.record("Start", "   ")
        assertEquals(0, s.count)
    }

    @Test fun capTenOldestDropped() {
        val s = ClosedTabStack()
        for (i in 1..12) s.record("T$i", "https://x/$i")
        assertEquals(10, s.count)
        assertEquals("https://x/3", s.all[0].url)
        assertEquals("https://x/12", s.all[9].url)
        assertEquals("https://x/12", s.reopen()?.url)
    }

    @Test fun clearEmptiesStack() {
        val s = ClosedTabStack()
        s.record("A", "https://a/")
        s.clear()
        assertEquals(0, s.count)
        assertNull(s.reopen())
    }

    // --- DownloadTableQuery ---

    private fun sampleJobs(): List<DownloadJob> {
        val t0 = System.currentTimeMillis()
        return listOf(
            DownloadJob(title = "Zebra.mp4", url = "https://mega.nz/f/zebra", platformLabel = "MEGA", status = DownloadStatus.DOWNLOADING, size = 500, received = 100, createdAt = t0 - 3 * 3600_000),
            DownloadJob(title = "apel.mp4", url = "https://terabox.com/f/apel", platformLabel = "Terabox", status = DownloadStatus.PAUSED, size = 900, received = 10, createdAt = t0 - 1 * 3600_000),
            DownloadJob(title = "Mangga.mp4", url = "https://youtube.com/watch?v=m", platformLabel = "YouTube", status = DownloadStatus.COMPLETED, size = 100, received = 100, createdAt = t0 - 2 * 3600_000),
            DownloadJob(title = "jeruk.mp4", url = "https://x/jeruk", platformLabel = "Link", status = DownloadStatus.FAILED, error = "404", size = 300, received = 0, createdAt = t0),
            DownloadJob(title = "anggur.mp4", url = "https://x/anggur", platformLabel = "Link", status = DownloadStatus.QUEUED, size = 700, received = 0, createdAt = t0 - 4 * 3600_000)
        )
    }

    @Test fun filterAll() {
        val jobs = sampleJobs()
        assertEquals(5, DownloadTableQuery.apply(jobs, DownloadFilter.ALL, null, DownloadSort.NEWEST).size)
    }

    @Test fun filterByStatus() {
        val jobs = sampleJobs()
        assertEquals("Zebra.mp4", DownloadTableQuery.apply(jobs, DownloadFilter.ACTIVE, null, DownloadSort.NEWEST).single().title)
        assertEquals("apel.mp4", DownloadTableQuery.apply(jobs, DownloadFilter.PAUSED, null, DownloadSort.NEWEST).single().title)
        assertEquals("Mangga.mp4", DownloadTableQuery.apply(jobs, DownloadFilter.COMPLETED, null, DownloadSort.NEWEST).single().title)
        assertEquals("jeruk.mp4", DownloadTableQuery.apply(jobs, DownloadFilter.FAILED, null, DownloadSort.NEWEST).single().title)
        assertEquals("anggur.mp4", DownloadTableQuery.apply(jobs, DownloadFilter.QUEUED, null, DownloadSort.NEWEST).single().title)
    }

    @Test fun searchTitleUrlPlatform() {
        val jobs = sampleJobs()
        assertEquals("Zebra.mp4", DownloadTableQuery.apply(jobs, DownloadFilter.ALL, "mega", DownloadSort.NEWEST).single().title)
        assertEquals("apel.mp4", DownloadTableQuery.apply(jobs, DownloadFilter.ALL, "APEL", DownloadSort.NEWEST).single().title)
        assertTrue(DownloadTableQuery.apply(jobs, DownloadFilter.ALL, "tidakada", DownloadSort.NEWEST).isEmpty())
    }

    @Test fun sortNewestOldest() {
        val jobs = sampleJobs()
        val newest = DownloadTableQuery.apply(jobs, DownloadFilter.ALL, null, DownloadSort.NEWEST)
        assertEquals("jeruk.mp4", newest[0].title)
        assertEquals("anggur.mp4", newest[4].title)
        val oldest = DownloadTableQuery.apply(jobs, DownloadFilter.ALL, null, DownloadSort.OLDEST)
        assertEquals("anggur.mp4", oldest[0].title)
        assertEquals("jeruk.mp4", oldest[4].title)
    }

    @Test fun sortNameLargest() {
        val jobs = sampleJobs()
        val byName = DownloadTableQuery.apply(jobs, DownloadFilter.ALL, null, DownloadSort.NAME)
        assertEquals("anggur.mp4", byName[0].title)
        assertEquals("Zebra.mp4", byName[4].title)
        val bySize = DownloadTableQuery.apply(jobs, DownloadFilter.ALL, null, DownloadSort.LARGEST)
        assertEquals("apel.mp4", bySize[0].title)
        assertEquals("Mangga.mp4", bySize[4].title)
    }

    @Test fun searchAndSortCombined() {
        val jobs = sampleJobs()
        val list = DownloadTableQuery.apply(jobs, DownloadFilter.ALL, "mp4", DownloadSort.LARGEST)
        assertEquals(5, list.size)
        assertEquals("apel.mp4", list[0].title)
    }

    @Test fun createdAtJsonRoundTrip() {
        val job = DownloadJob(title = "a.mp4", createdAt = 1234567890123L)
        val back = DownloadJob.fromJson(job.toJson())
        assertEquals(1234567890123L, back.createdAt)
        // Antrean lama tanpa createdAt: fallback ke id (millis saat dibuat).
        val legacy = DownloadJob.fromJson(
            org.json.JSONObject().apply {
                put("id", "1700000000000")
                put("title", "lama.mp4")
            }
        )
        assertEquals(1700000000000L, legacy.createdAt)
    }
}
