package com.bangmujer.misterdownloadmanager

import com.google.zxing.BarcodeFormat
import com.google.zxing.BinaryBitmap
import com.google.zxing.DecodeHintType
import com.google.zxing.MultiFormatReader
import com.google.zxing.RGBLuminanceSource
import com.google.zxing.common.HybridBinarizer
import com.google.zxing.qrcode.QRCodeWriter
import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.net.HttpURLConnection
import java.net.URL

/**
 * Unit test slice 5 (JVM murni — tanpa Android runtime):
 * generator kata sandi, skrip autofill, forensik (rekam/ekspor/pindai
 * rahasia/diff storage), QR encode→decode (zxing), sesi AI (JSON),
 * server berbagi file (socket [::1] — JVM ke 127.0.0.1 diblokir sandbox).
 */
class Slice5Test {

    // --- Kata sandi ---
    @Test fun generatePasswordLengthAndClasses() {
        repeat(100) {
            val pw = PasswordGenerator.generate()
            assertEquals(16, pw.length)
            assertTrue(pw.any { it.isLowerCase() })
            assertTrue(pw.any { it.isUpperCase() })
            assertTrue(pw.any { it.isDigit() })
            assertTrue(pw.any { "!@#$%^&*".contains(it) })
        }
        assertEquals(20, PasswordGenerator.generate(20).length)
    }

    @Test fun autofillScriptContainsCredentials() {
        val entry = PasswordEntry("1", "github.com", "bangmujer", "rahasia123")
        val js = AutofillScript.build(entry)
        assertTrue(js.contains("bangmujer"))
        assertTrue(js.contains("rahasia123"))
        assertTrue(js.contains("'filled'"))
        assertTrue(js.contains("'no-password-field'"))
        assertTrue(js.contains("input[type=password]"))
    }

    @Test fun passwordStoreEmptyWithoutInit() {
        // SecretStore belum init di JVM → load kosong, tidak crash.
        assertTrue(PasswordStore.load().isEmpty())
        assertTrue(PasswordStore.forHost("github.com").isEmpty())
    }

    // --- Forensik ---
    @Test fun recordFromJsonAllKinds() {
        ForensicStore.clear()
        assertTrue(ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1000,"kind":"net","method":"GET","url":"https://a.test/x","status":200,"ms":12}"""))
        assertTrue(ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1001,"kind":"ws","url":"wss://a.test/s","event":"open"}"""))
        assertTrue(ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1002,"kind":"jwt","url":"https://a.test/y","token":"eyJhbGciOiJIUzI1NiJ9.eyJzdWIiOiIxMjMifQ.sig","payload":{"sub":"123"}}"""))
        assertTrue(ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1003,"kind":"eme","url":"https://a.test/z","keySystem":"com.widevine.alpha"}"""))
        assertTrue(ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1004,"kind":"crypto","url":"https://a.test/w","op":"digest"}"""))
        assertTrue(ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1005,"kind":"m3u8","url":"https://a.test/v.m3u8","keys":["sk-abc"],"segments":3}"""))
        assertEquals(6, ForensicStore.events.size)
        assertEquals(1, ForensicStore.netEvents.size)
        assertEquals(1, ForensicStore.wsEvents.size)
        assertEquals(1, ForensicStore.jwtEvents.size)
        assertEquals(1, ForensicStore.emeEvents.size)
        assertEquals(1, ForensicStore.cryptoEvents.size)
        assertEquals(1, ForensicStore.m3u8Events.size)
    }

    @Test fun recordFromJsonRejectsNonForensic() {
        ForensicStore.clear()
        assertFalse(ForensicStore.recordFromJson("""{"hello":"world"}"""))
        assertFalse(ForensicStore.recordFromJson("""not json"""))
        assertFalse(ForensicStore.recordFromJson("""{"mdmForensic":false,"kind":"net"}"""))
        assertFalse(ForensicStore.recordFromJson("""{"mdmForensic":true,"kind":"unknown"}"""))
        assertEquals(0, ForensicStore.events.size)
    }

    @Test fun hostChangeClearsEvents() {
        ForensicStore.clear()
        ForensicStore.setHost("https://a.test/page")
        ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1,"kind":"net","url":"https://a.test/x","status":200,"ms":1}""")
        assertEquals(1, ForensicStore.events.size)
        ForensicStore.setHost("https://a.test/lain")
        assertEquals(1, ForensicStore.events.size) // host sama → tidak kosong
        ForensicStore.setHost("https://b.test/page")
        assertEquals(0, ForensicStore.events.size)
        ForensicStore.clear()
    }

    @Test fun apiEndpointsAndCurl() {
        ForensicStore.clear()
        ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1,"kind":"net","method":"GET","url":"https://api.test/v1/a","status":200,"ms":5}""")
        ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":2,"kind":"net","method":"POST","url":"https://api.test/v1/a","status":201,"ms":7}""")
        ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":3,"kind":"net","method":"GET","url":"https://api.test/v1/b","status":200,"ms":3}""")
        val eps = ForensicStore.apiEndpoints
        assertEquals(2, eps["api.test/v1/a"])
        assertEquals(1, eps["api.test/v1/b"])
        val curl = ForensicStore.curlFor(ForensicStore.netEvents[0])
        assertTrue(curl.startsWith("curl -X GET 'https://api.test/v1/a'"))
        ForensicStore.clear()
    }

    @Test fun harAndReports() {
        ForensicStore.clear()
        ForensicStore.setHost("https://a.test/p")
        ForensicStore.recordFromJson(
            """{"mdmForensic":true,"t":1,"kind":"net","method":"GET","url":"https://a.test/x","status":200,"ms":5}""")
        val har = ForensicStore.toHar()
        assertEquals("1.2", har.getJSONObject("log").getString("version"))
        assertEquals(1, har.getJSONObject("log").getJSONArray("entries").length())
        val report = ForensicStore.toJsonReport("https://a.test/p", "Judul")
        assertEquals(1, report.getJSONArray("events").length())
        assertEquals("Judul", report.getString("title"))
        val html = ForensicStore.toHtmlReport("https://a.test/p", "Judul")
        assertTrue(html.contains("Judul"))
        assertTrue(html.contains("https://a.test/x"))
        ForensicStore.clear()
    }

    @Test fun secretScanHitsAndMasking() {
        val text = "key = ghp_abcdefghij1234567890\naws = AKIAIOSFODNN7EXAMPLE\nbersih"
        val hits = SecretScanner.scanSecrets(text)
        assertEquals(2, hits.size)
        assertTrue(hits.any { it.pattern == "GitHub Token" && it.masked.startsWith("ghp_ab") })
        assertTrue(hits.any { it.pattern == "AWS Access Key" && it.masked.startsWith("AKIAIO") })
        assertTrue(SecretScanner.scanSecrets("tidak ada rahasia di sini").isEmpty())
    }

    @Test fun storageDiff() {
        val a = StorageSnapshot(
            mapOf("k1" to "v1", "k2" to "v2"), mapOf("s1" to "a"), "")
        val b = StorageSnapshot(
            mapOf("k1" to "v1-baru", "k3" to "v3"), mapOf("s1" to "a"), "")
        val d = StorageDiff.diff(a, b)
        assertEquals(listOf("local:k3"), d.added)
        assertEquals(listOf("local:k2"), d.removed)
        assertEquals(listOf("local:k1"), d.changed)
    }

    @Test fun storageSnapshotFromJson() {
        val obj = JSONObject("""{"local":{"a":"1"},"session":{"b":"2"},"cookies":"x=y"}""")
        val snap = StorageSnapshot.fromJson(obj)
        assertEquals("1", snap.local["a"])
        assertEquals("2", snap.session["b"])
        assertEquals("x=y", snap.cookies)
    }

    // --- QR (zxing murni, tanpa Bitmap) ---
    // Render 8px per modul seperti QrCode.pngBytes — 1px per modul
    // terlalu kecil untuk HybridBinarizer (finder pattern tidak ketemu).
    @Test fun qrEncodeDecodeRoundTrip() {
        val content = "https://github.com/bangmujer"
        val matrix = QRCodeWriter().encode(content, BarcodeFormat.QR_CODE, 0, 0)
        val scale = 8
        val w = matrix.width * scale
        val h = matrix.height * scale
        val pixels = IntArray(w * h)
        for (y in 0 until h) for (x in 0 until w) {
            pixels[y * w + x] = if (matrix.get(x / scale, y / scale)) 0xFF000000.toInt() else 0xFFFFFFFF.toInt()
        }
        val source = RGBLuminanceSource(w, h, pixels)
        val reader = MultiFormatReader()
        reader.setHints(mapOf(
            DecodeHintType.TRY_HARDER to true,
            DecodeHintType.POSSIBLE_FORMATS to listOf(BarcodeFormat.QR_CODE)
        ))
        val result = reader.decodeWithState(BinaryBitmap(HybridBinarizer(source)))
        assertEquals(content, result.text)
    }

    // --- AI (JSON murni) ---
    @Test fun aiMessageApiJsonImagePart() {
        val msg = AiMessage("user", "apa ini?", attachmentName = "foto.png",
            attachmentMime = "image/jpeg", attachmentB64 = "aGVsbG8=")
        val api = msg.toApiJson()
        val parts = api.getJSONArray("content")
        assertEquals(2, parts.length())
        val img = parts.getJSONObject(1).getJSONObject("image_url").getString("url")
        assertTrue(img.startsWith("data:image/jpeg;base64,aGVsbG8="))
    }

    @Test fun aiSessionJsonRoundTrip() {
        val s = AiSession("1", "Sesi", mutableListOf(
            AiMessage("user", "halo"),
            AiMessage("assistant", "hai", promptTokens = 10, completionTokens = 5)
        ), updatedAt = 12345L)
        val restored = AiSession.fromJson(s.toJson())
        assertEquals("Sesi", restored.title)
        assertEquals(2, restored.messages.size)
        assertEquals(10, restored.messages[1].promptTokens)
        assertEquals(12345L, restored.updatedAt)
    }

    // --- Userscript (daftar bawaan) ---
    @Test fun builtinIdsContainRecorder() {
        assertEquals(11, UserscriptManager.builtinIds.size)
        assertTrue(UserscriptManager.builtinIds.contains("forensic-recorder"))
        assertTrue(UserscriptManager.builtinIds.contains("timer-bypass"))
    }

    // --- Server berbagi file (socket [::1]) ---
    @Test fun fileSharingServer() {
        val dir = File.createTempFile("mdm-share-", "").also { it.delete(); it.mkdir() }
        File(dir, "lagu.mp3").writeBytes(ByteArray(100) { 0x41 })
        val server = FileSharingServer(dir)
        val url = server.start()
        assertNotNull(url)
        try {
            val base = "http://[::1]:${server.port}"
            // Tanpa token → 403.
            assertEquals(403, get(base + "/").code)
            // Daftar dengan token → 200 + nama file.
            val listing = get("$base/?token=${server.token}")
            assertEquals(200, listing.code)
            assertTrue(listing.body.contains("lagu.mp3"))
            // GET file → isi + audio/mpeg.
            val file = get("$base/lagu.mp3?token=${server.token}")
            assertEquals(200, file.code)
            assertEquals(100, file.bytes.size)
            assertTrue(file.contentType.contains("audio/mpeg"))
            // Traversal → 403.
            assertEquals(403, get("$base/..%2Flain?token=${server.token}").code)
            // DELETE → file hilang.
            assertEquals(200, request("$base/lagu.mp3?token=${server.token}", "DELETE").code)
            assertFalse(File(dir, "lagu.mp3").exists())
            assertEquals(0, server.fileCount)
        } finally {
            server.stop()
            dir.deleteRecursively()
        }
    }

    private data class Resp(val code: Int, val body: String, val bytes: ByteArray, val contentType: String)

    private fun get(url: String): Resp = request(url, "GET")

    private fun request(url: String, method: String): Resp {
        val conn = URL(url).openConnection() as HttpURLConnection
        conn.requestMethod = method
        conn.connectTimeout = 5000
        conn.readTimeout = 5000
        val code = conn.responseCode
        val bytes = try { conn.inputStream.readBytes() } catch (e: Exception) { ByteArray(0) }
        return Resp(code, bytes.toString(Charsets.UTF_8), bytes, conn.contentType ?: "")
    }
}
