package com.bangmujer.misterdownloadmanager

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Unit test v0.7.0 Batch A Browser (JVM murni — tanpa Android runtime):
 * SearchEngine, SiteZoom, StartPageData, JSON round-trip model.
 * ReadingListStore/BrowserHistoryStore butuh Context (filesDir) — tidak
 * diuji di JVM; logika file-nya cerminan C# yang sudah teruji di harness
 * (dedupe, tandai dibaca, hapus yang dibaca, cap 500, anti-duplikasi
 * kunjungan beruntun).
 */
class V070Test {

    // --- SearchEngine ---

    @Test fun searchUrls() {
        assertEquals("https://www.google.com/search?q=tes%20kucing", SearchEngine.searchUrl("Google", "tes kucing"))
        assertEquals("https://duckduckgo.com/?q=a%26b", SearchEngine.searchUrl("DuckDuckGo", "a&b"))
        assertEquals("https://www.bing.com/search?q=x", SearchEngine.searchUrl("Bing", "x"))
        assertEquals("https://search.yahoo.com/search?p=x", SearchEngine.searchUrl("Yahoo", "x"))
        assertEquals("https://www.ecosia.org/search?q=x", SearchEngine.searchUrl("Ecosia", "x"))
        assertEquals("https://search.brave.com/search?q=x", SearchEngine.searchUrl("Brave", "x"))
        assertEquals("https://www.google.com/search?q=x", SearchEngine.searchUrl("TidakAda", "x"))
    }

    @Test fun resolveAddressInput() {
        assertEquals("https://www.google.com/search?q=kucing%20lucu", SearchEngine.resolveAddressInput("kucing lucu", "Google"))
        assertEquals("https://example.com", SearchEngine.resolveAddressInput("example.com", "Google"))
        assertEquals("http://x.test/a", SearchEngine.resolveAddressInput("http://x.test/a", "Google"))
        assertEquals("http://192.168.1.1:8080", SearchEngine.resolveAddressInput("192.168.1.1:8080", "Google"))
        assertEquals("http://localhost:3000", SearchEngine.resolveAddressInput("localhost:3000", "Google"))
        assertNull(SearchEngine.resolveAddressInput("   ", "Google"))
    }

    // --- SiteZoom ---

    @Test fun zoomLookup() {
        val map = mapOf("example.com" to 1.5, "sub.x.com" to 0.8)
        assertEquals(1.5, SiteZoom.zoomScaleFor("example.com", map), 0.0)
        assertEquals(1.5, SiteZoom.zoomScaleFor("www.example.com", map), 0.0)
        assertEquals(0.8, SiteZoom.zoomScaleFor("deep.sub.x.com", map), 0.0)
        assertEquals(1.0, SiteZoom.zoomScaleFor("lain.com", map), 0.0)
        assertEquals(1.0, SiteZoom.zoomScaleFor("", map), 0.0)
        assertEquals(1.0, SiteZoom.zoomScaleFor(null, map), 0.0)
    }

    @Test fun zoomAdjust() {
        assertEquals(2.0, SiteZoom.adjust(1.9, 0.1), 0.0)
        assertEquals(0.5, SiteZoom.adjust(0.5, -0.1), 0.0)
        assertEquals(1.1, SiteZoom.adjust(1.0, 0.1), 0.0)
    }

    @Test fun zoomScript() {
        assertTrue(SiteZoom.applyZoomScript(1.0).contains("style.zoom=''"))
        assertTrue(SiteZoom.applyZoomScript(1.5).contains("style.zoom='1.5'"))
    }

    @Test fun zoomMapJson() {
        val map = mapOf("a.com" to 1.5, "b.com" to 0.8)
        val back = SiteZoom.mapFromJson(SiteZoom.mapToJson(map))
        assertEquals(1.5, back["a.com"] ?: 0.0, 0.0)
        assertEquals(0.8, back["b.com"] ?: 0.0, 0.0)
    }

    // --- StartPageData ---

    @Test fun hostAndFavicon() {
        assertEquals("example.com", StartPageData.hostOf("https://WWW.Example.COM/a?x=1"))
        assertNull(StartPageData.hostOf("bukan url"))
        assertEquals(
            "https://www.google.com/s2/favicons?domain=example.com&sz=64",
            StartPageData.faviconUrl("example.com")
        )
    }

    @Test fun recentAndFrequent() {
        val now = System.currentTimeMillis()
        val h = 60 * 60 * 1000L
        val hist = listOf(
            BrowserHistoryEntry("1", "A", "https://a.com/1", now - 5 * h),
            BrowserHistoryEntry("2", "B", "https://b.com/x", now - 4 * h),
            BrowserHistoryEntry("3", "A2", "https://a.com/2", now - 3 * h),
            BrowserHistoryEntry("4", "C", "https://c.com/", now - 2 * h),
            BrowserHistoryEntry("5", "B2", "https://b.com/y", now - 1 * h)
        )
        val recent = StartPageData.recentItems(hist)
        assertEquals(3, recent.size)
        assertEquals("https://b.com/y", recent[0].url)
        assertEquals("https://c.com/", recent[1].url)
        val freq = StartPageData.frequentItems(hist)
        assertEquals(3, freq.size)
        assertEquals(2, freq[0].second)
        assertEquals(3, StartPageData.distinctHostsLast7Days(hist))
        assertEquals(8, StartPageData.RECOMMENDED_SITES.size)
    }

    @Test fun relativeDay() {
        val now = System.currentTimeMillis()
        assertEquals("Hari ini", StartPageData.relativeDayString(now))
        assertEquals("Kemarin", StartPageData.relativeDayString(now - 24 * 60 * 60 * 1000L))
        assertEquals("3 hari lalu", StartPageData.relativeDayString(now - 3 * 24 * 60 * 60 * 1000L))
    }

    // --- JSON round-trip model ---

    @Test fun bookmarkJson() {
        val b = Bookmark("id1", "Judul", "https://x.test/")
        val back = Bookmark.fromJson(b.toJson())
        assertEquals(b, back)
        val list = Bookmark.listFromJson(Bookmark.listToJson(listOf(b)))
        assertEquals(1, list.size)
        assertEquals("https://x.test/", list[0].url)
    }

    @Test fun readingItemJson() {
        val item = ReadingListItem("r1", "T", "https://baca.test/a", 123456789L, true)
        val back = ReadingListItem.fromJson(item.toJson())
        assertEquals(item, back)
    }

    @Test fun historyEntryJson() {
        val e = BrowserHistoryEntry("h1", "T", "https://h.test/1", 123456789L)
        assertEquals(e, BrowserHistoryEntry.fromJson(e.toJson()))
    }

    @Test fun sectionDefaults() {
        val defs = StartPageSectionConfig.defaults()
        assertEquals(6, defs.size)
        assertEquals("favorites", defs[0].id)
        assertEquals("recommended", defs[5].id)
        assertTrue(defs.all { it.visible })
        val back = StartPageSectionConfig.listFromJson(StartPageSectionConfig.listToJson(defs))
        assertEquals(6, back.size)
        val empty = StartPageSectionConfig.listFromJson("[]")
        assertEquals(6, empty.size)
    }
}
