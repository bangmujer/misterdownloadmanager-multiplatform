package com.bangmujer.misterdownloadmanager

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File

/**
 * Batch D v0.7.0 — intercept rules, breakpoint/intercept kinds,
 * ForensicDiff, laporan DRM (mirror harness C#).
 */
class V070DTest {

    @Test
    fun interceptRuleRoundTrip() {
        val rule = InterceptRule(
            id = "r1", name = "Blokir iklan", match = "doubleclick",
            mode = InterceptMode.INTERCEPT, action = InterceptAction.BLOCK)
        val back = InterceptRule.fromJsObject(rule.toJsObject())
        assertEquals("Blokir iklan", back?.name)
        assertEquals("doubleclick", back?.match)
        assertEquals(InterceptMode.INTERCEPT, back?.mode)
        assertEquals(InterceptAction.BLOCK, back?.action)
        val bp = InterceptRule(mode = InterceptMode.BREAKPOINT, action = InterceptAction.REPLACE_RESPONSE)
        assertEquals("breakpoint", bp.toJsObject().optString("mode"))
        assertEquals("replaceResponse", bp.toJsObject().optString("action"))
    }

    @Test
    fun interceptStoreSaveLoadAndScripts() {
        val dir = File.createTempFile("mdm-test", "").let { it.delete(); it.mkdir(); it }
        try {
            val store = InterceptRuleStore(dir)
            store.rules.add(InterceptRule(id = "r1", name = "Blokir iklan", match = "doubleclick"))
            store.rules.add(InterceptRule(id = "r2", name = "Jeda API", match = "/api/login", mode = InterceptMode.BREAKPOINT))
            store.save()
            val loaded = InterceptRuleStore(dir).also { it.load() }
            assertEquals(2, loaded.rules.size)
            assertEquals("Jeda API", loaded.rules[1].name)
            assertEquals(InterceptMode.BREAKPOINT, loaded.rules[1].mode)
            val push = loaded.buildPushScript()
            assertTrue(push.contains("__mdmInterceptRules"))
            assertTrue(push.contains("doubleclick"))
            assertTrue(push.contains("\"mode\":\"breakpoint\""))
            assertTrue(push.contains("__mdmInterceptOn = true"))
            val resolve = InterceptRuleStore.buildResolveScript(
                "bp1_x", "continue", "https://a.test/b",
                mapOf("X-A" to "1"), "body-baru")
            assertTrue(resolve.contains("__mdmBreakpointResolve"))
            assertTrue(resolve.contains("bp1_x"))
            assertTrue(resolve.contains("https://a.test/b"))
            assertTrue(resolve.contains("X-A"))
            val cancel = InterceptRuleStore.buildResolveScript("bp1_x", "cancel", null, null, null)
            assertTrue(cancel.contains("\"cancel\""))
        } finally {
            dir.deleteRecursively()
        }
    }

    @Test
    fun breakpointEventTriggersCallback() {
        var scopeSeen: String? = null
        var evSeen: ForensicEvent? = null
        ForensicStore.onBreakpoint = { scope, ev -> scopeSeen = scope; evSeen = ev }
        try {
            val ok = ForensicStore.recordFromJson(
                """{"mdmForensic":true,"kind":"breakpoint","bpId":"bp9_1","method":"POST","url":"https://a.test/api/login","reqHeaders":{"X-A":"1"},"reqBody":"{\"u\":1}","message":"Jeda API"}""",
                "tab-7")
            assertTrue(ok)
            assertEquals("tab-7", scopeSeen)
            assertEquals("breakpoint", evSeen?.kind)
            assertEquals("bp9_1", evSeen?.detail?.optString("bpId"))
            val ib = ForensicStore.recordFromJson(
                """{"mdmForensic":true,"kind":"intercept","method":"GET","url":"https://doubleclick.test/x","status":403,"message":"Rule Blokir iklan: diblokir"}""")
            assertTrue(ib)
            assertTrue(ForensicStore.events.any { it.kind == "intercept" })
        } finally {
            ForensicStore.onBreakpoint = null
            ForensicStore.clear()
        }
    }

    @Test
    fun forensicDiff() {
        fun net(url: String, method: String, cookies: List<String>): ForensicEvent {
            val d = JSONObject()
            d.put("method", method)
            val arr = org.json.JSONArray()
            for (c in cookies) arr.put(c)
            d.put("cookieNames", arr)
            return ForensicEvent("net", System.currentTimeMillis(), url, "$method $url", d)
        }
        val base = listOf(
            net("https://a.test/api/a", "GET", listOf("sess")),
            ForensicEvent("jwt", System.currentTimeMillis(), "https://a.test/",
                "JWT", JSONObject().put("token", "abc.123…"))
        )
        val cur = base + listOf(
            net("https://a.test/api/b", "POST", listOf("sess", "baru")),
            ForensicEvent("crypto", System.currentTimeMillis(), "https://a.test/",
                "crypto", JSONObject().put("op", "sign").put("alg", "ECDSA"))
        )
        val diff = ForensicDiff.compute(base, cur)
        assertEquals(1, diff.endpointsAdded.size)
        assertTrue(diff.endpointsAdded[0].contains("/api/b"))
        assertTrue(diff.tokensAdded.isEmpty())
        assertEquals(listOf("baru"), diff.cookiesAdded)
        assertEquals(listOf("sign ECDSA"), diff.hmacAdded)
        assertFalse(diff.isEmpty)
        assertTrue(ForensicDiff.compute(base, base).isEmpty)
    }

    @Test
    fun drmReport() {
        val events = listOf(
            ForensicEvent("eme", System.currentTimeMillis(), "https://video.test/", "EME",
                JSONObject().put("keySystem", "com.widevine.alpha").put("initDataType", "cenc")),
            ForensicEvent("net", System.currentTimeMillis(), "https://lic.test/license", "POST",
                JSONObject().put("method", "POST"))
        )
        val html = DrmReport.buildHtml("video.test", events)
        assertTrue(html.contains("Laporan DRM"))
        assertTrue(html.contains("com.widevine.alpha"))
        assertTrue(html.contains("request lisensi: 1"))
        val empty = DrmReport.buildHtml("x.test", emptyList())
        assertTrue(empty.contains("tidak memakai EME"))
    }
}
