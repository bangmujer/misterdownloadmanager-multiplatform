package com.bangmujer.misterdownloadmanager

import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.OutputStream
import java.net.InetAddress
import java.net.ServerSocket

/**
 * Batch F v0.7.0 — PageTranslate (port iOS v1.2.0 NativeTranslate.swift).
 * Server lokal bind ::1 (loopback IPv4 diblokir untuk JVM di sandbox).
 */
class V070FTest {

    @Test fun languagesCountAndOrder() {
        assertEquals(20, PageTranslate.languages.size)
        assertEquals("id", PageTranslate.languages.first().code)
        assertEquals("uk", PageTranslate.languages.last().code)
        assertEquals("Indonesia", PageTranslate.languages.first().name)
    }

    @Test fun parsePair() {
        val out = PageTranslate.parseResponse(
            "[[[\"Halo dunia\",\"Hello world\",null,null,1]],null,\"en\"]", 1)
        assertEquals(listOf("Halo dunia"), out)
    }

    @Test fun parseGroup() {
        val out = PageTranslate.parseResponse(
            "[[[[\"Halo \",\"Hello \",null,null,1],[\"dunia\",\"world\",null,null,1]]],null,\"en\"]", 1)
        assertEquals(listOf("Halo dunia"), out)
    }

    @Test fun parseMulti() {
        val out = PageTranslate.parseResponse(
            "[[[\"Satu\",\"One\",null,null,1],[\"Dua\",\"Two\",null,null,1]],null,\"en\"]", 2)
        assertEquals(listOf("Satu", "Dua"), out)
    }

    @Test fun parseCountMismatchThrows() {
        assertThrows(PageTranslate.TranslateException::class.java) {
            PageTranslate.parseResponse("[[[\"Satu\",\"One\"]],null,\"en\"]", 2)
        }
    }

    @Test fun parseEmptyThrows() {
        assertThrows(PageTranslate.TranslateException::class.java) {
            PageTranslate.parseResponse("[]", 1)
        }
    }

    @Test fun collectScriptHasGuards() {
        assertTrue(PageTranslate.COLLECT_SCRIPT.contains("__mjrNodes"))
        assertTrue(PageTranslate.COLLECT_SCRIPT.contains("SCRIPT"))
        assertTrue(PageTranslate.RESTORE_SCRIPT.contains("isConnected"))
    }

    @Test fun applyScriptEscapesQuotes() {
        val js = PageTranslate.applyScript(listOf("Halo \"dunia\"\nbaru", "Kedua"))
        assertTrue(js.contains("\\\"dunia\\\""))
        assertTrue(js.contains("\\n"))
        assertTrue(js.contains("return n;"))
    }

    @Test fun translateCollectedEmptyKeepsOriginal() {
        val out = PageTranslate.translateCollected(
            "[\"Hello\",\"\"]", "id",
            translateFn = { texts, _ -> texts.map { if (it.isEmpty()) "" else "Halo" } },
        )
        assertEquals(listOf("Halo", ""), out)
    }

    @Test fun translateTextsViaLocalServer() {
        val server = ServerSocket(0, 0, InetAddress.getByName("::1"))
        val port = server.localPort
        val served = Thread {
            val socket = server.accept()
            val input = socket.getInputStream()
            val buf = ByteArray(4096)
            input.read(buf) // abaikan isi request
            val body = "[[[\"Halo\",\"Hello\",null,null,1]],null,\"en\"]"
            val out: OutputStream = socket.getOutputStream()
            out.write(
                ("HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: " +
                    body.toByteArray(Charsets.UTF_8).size + "\r\nConnection: close\r\n\r\n" + body)
                    .toByteArray(Charsets.UTF_8),
            )
            out.flush()
            socket.close()
            server.close()
        }
        served.start()
        val out = PageTranslate.translateTexts(
            listOf("Hello"), "id", baseUrl = "http://[::1]:$port")
        assertEquals(listOf("Halo"), out)
        served.join(5000)
    }
}
