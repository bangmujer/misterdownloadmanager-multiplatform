package com.bangmujer.misterdownloadmanager

import java.io.File
import java.net.ServerSocket
import java.nio.file.Files
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

/**
 * Unit test v0.7.0 Batch C API Tester (JVM murni): store (secret tidak
 * pernah di JSON), PrettyBody kunci terurut, sender ke server lokal
 * loopback (header user menang atas auth, query ditempel).
 */
class V070CTest {

    private class MemSecrets : ApiSecrets {
        val map = mutableMapOf<String, String>()
        override fun get(key: String) = map[key]
        override fun set(key: String, value: String) { map[key] = value }
        override fun delete(key: String) { map.remove(key) }
    }

    private fun store(): Pair<ApiTesterStore, File> {
        val tmp = Files.createTempDirectory("v070c").toFile()
        return ApiTesterStore(tmp, MemSecrets()) to tmp
    }

    @Test fun storeRoundTripSecretsNotInJson() {
        val (s, tmp) = store()
        val req = ApiRequest.fresh(s.nextNumber())
        req.method = ApiMethod.POST
        req.url = "https://api.test/contoh"
        req.auth = ApiAuth(ApiAuthKind.BASIC, username = "user1", password = "rahasia123")
        req.headers.add(ApiKeyValue("h1", true, "Authorization", "Bearer jangan-tampil"))
        req.headers.add(ApiKeyValue("h2", true, "X-Custom", "nilai"))
        req.body = "{\"b\":1,\"a\":2}"
        s.upsert(req)
        assertEquals(2, s.nextNumber())
        val json = File(tmp, "mdm-api-requests.json").readText()
        assertFalse(json.contains("rahasia123"))
        val reloaded = s.load()
        assertEquals(1, reloaded.size)
        assertEquals("rahasia123", reloaded[0].auth.password)
        assertEquals("user1", reloaded[0].auth.username)
        s.remove(req.id)
        assertEquals(0, s.load().size)
    }

    @Test fun prettyBodySortedKeys() {
        val pretty = ApiTesterSender.prettyBody("{\"b\":1,\"a\":2}".toByteArray())
        assertTrue(pretty.indexOf("\"a\"") < pretty.indexOf("\"b\""))
        assertTrue(ApiTesterSender.prettyBody(byteArrayOf(0, 1, 2)).startsWith("(respons biner"))
        assertTrue(ApiTesterSender.prettyBody(ByteArray(201 * 1024)).contains("dipotong"))
        assertEquals("\"halo\"", ApiTesterSender.prettyBody("\"halo\"".toByteArray()))
    }

    @Test fun sensitiveHeaders() {
        assertTrue(ApiTesterSender.isSensitiveHeader("Authorization"))
        assertTrue(ApiTesterSender.isSensitiveHeader("X-Api-Key"))
        assertTrue(ApiTesterSender.isSensitiveHeader("Cookie"))
        assertTrue(ApiTesterSender.isSensitiveHeader("X-Token-Whatever"))
        assertFalse(ApiTesterSender.isSensitiveHeader("X-Custom"))
    }

    @Test fun adapterHidesSecrets() {
        val (s, _) = store()
        val req = ApiRequest.fresh(1)
        req.url = "https://api.test/x"
        req.auth = ApiAuth(ApiAuthKind.BASIC, username = "user1", password = "rahasia123")
        req.headers.add(ApiKeyValue("h1", true, "Authorization", "Bearer jangan-tampil"))
        req.headers.add(ApiKeyValue("h2", true, "X-Custom", "nilai"))
        s.upsert(req)
        val adapter = ApiTesterToolAdapter(s)
        assertTrue(adapter.listRequests().contains("GET New Request 1"))
        val read = adapter.readRequest("New Request")
        assertTrue(read.contains("Auth: Basic (username: user1)"))
        assertTrue(read.contains("Authorization: (disembunyikan)"))
        assertTrue(read.contains("X-Custom: nilai"))
        assertFalse(read.contains("rahasia123"))
        assertFalse(read.contains("jangan-tampil"))
        assertTrue(adapter.readRequest("tidak-ada").contains("tidak ditemukan"))
    }

    @Test fun devToolsStore() {
        DevToolsStore.recordFromJson("tab1", "{\"kind\":\"console\",\"level\":\"error\",\"text\":\"boom\"}")
        assertEquals(1, DevToolsLog.recent("tab1").size)
        assertEquals("boom", DevToolsLog.recent("tab1")[0].text)
        DevToolsStore.recordFromJson("tab1", "{\"kind\":\"network\",\"method\":\"POST\",\"url\":\"https://a.test/api\",\"status\":201,\"duration\":42,\"reqHeaders\":{\"X-A\":\"1\"},\"reqBody\":\"{}\",\"resHeaders\":{\"Content-Type\":\"application/json\"},\"resBody\":\"{\\\"ok\\\":true}\",\"mime\":\"application/json\"}")
        val net = DevToolsStore.network("tab1")
        assertEquals(1, net.size)
        assertEquals(201, net[0].status)
        assertEquals("1", net[0].requestHeaders["X-A"])
        assertTrue(net[0].responseBody.contains("ok"))
        DevToolsStore.recordFromJson("tab1", "{\"kind\":\"inspect\",\"tag\":\"button\",\"id\":\"go\",\"classes\":\"btn\",\"text\":\"Kirim\",\"html\":\"<button>...</button>\",\"rect\":\"x 10, y 20, 100 x 30\",\"style\":{\"color\":\"rgb(0, 0, 0)\"}}")
        assertEquals("button", DevToolsStore.inspected("tab1")?.tag)
        val res = DevToolsStore.parseResources("[{\"name\":\"https://a.test/x.js\",\"type\":\"script\",\"duration\":120,\"size\":4500,\"start\":10}]")
        assertEquals(1, res.size)
        assertEquals("script", res[0].type)
        assertEquals(4500, res[0].size)
        val dump = DevToolsStore.parseStorage("{\"cookie\":\"a=1\",\"local\":{\"k\":\"v\"},\"session\":{}}")
        assertEquals("a=1", dump.cookie)
        assertEquals("v", dump.local["k"])
        DevToolsStore.recordFromJson("tab1", "bukan json")
        assertEquals(1, DevToolsStore.network("tab1").size)
        DevToolsStore.clearTab("tab1")
        assertEquals(0, DevToolsStore.network("tab1").size)
        assertEquals(0, DevToolsLog.recent("tab1").size)
    }

    @Test fun remoteControlServer() {
        val root = Files.createTempDirectory("v070c-share").toFile()
        File(root, "hello.txt").writeText("halo-berbagi")
        var addedUrl: String? = null
        var pausedId: String? = null
        var resumedId: String? = null
        val fake = object : RemoteControl {
            override val downloads = listOf(
                RemoteDownload("abc123", "video.mp4", "https://contoh.test/v.mp4", "DOWNLOADING", 0.5, 50, 100),
                RemoteDownload("def456", "dok.pdf", "https://contoh.test/d.pdf", "PAUSED", 0.25, 25, 100)
            )
            override fun addDownload(url: String): Boolean { addedUrl = url; return true }
            override fun pauseDownload(id: String): Boolean { pausedId = id; return id == "abc123" }
            override fun resumeDownload(id: String): Boolean { resumedId = id; return id == "def456" }
        }
        val srv = FileSharingServer(root, fake)
        srv.start()
        val base = "http://[::1]:${srv.port}"
        fun get(path: String, bearer: Boolean = false): Pair<Int, String> {
            val conn = java.net.URL(base + path).openConnection() as java.net.HttpURLConnection
            conn.instanceFollowRedirects = false
            if (bearer) conn.setRequestProperty("Authorization", "Bearer ${srv.token}")
            val code = conn.responseCode
            val stream = if (code in 200..399) conn.inputStream else conn.errorStream
            val body = stream?.readBytes()?.toString(Charsets.UTF_8) ?: ""
            conn.disconnect()
            return code to body
        }
        assertEquals(403, get("/").first)
        val (rootCode, rootHtml) = get("/?token=${srv.token}")
        assertEquals(200, rootCode)
        assertTrue(rootHtml.contains("video.mp4") && rootHtml.contains("dok.pdf") && rootHtml.contains("Tambah unduhan") && rootHtml.contains("hello.txt"))
        val (fileCode, fileBody) = get("/files/hello.txt", bearer = true)
        assertEquals(200, fileCode)
        assertEquals("halo-berbagi", fileBody)
        val (addCode, _) = get("/add?url=${java.net.URLEncoder.encode("https://contoh.test/baru.mp4", "UTF-8")}&token=${srv.token}")
        assertEquals(302, addCode)
        assertEquals("https://contoh.test/baru.mp4", addedUrl)
        assertEquals(302, get("/pause/abc123?token=${srv.token}").first)
        assertEquals("abc123", pausedId)
        assertEquals(302, get("/resume/def456?token=${srv.token}").first)
        assertEquals("def456", resumedId)
        assertEquals(404, get("/pause/tidak-ada?token=${srv.token}").first)
        assertEquals(400, get("/add?token=${srv.token}").first)
        srv.stop()
    }

    @Test fun sendToLocalServer() {
        // Loopback IPv4 diblokir sandbox untuk Java — pakai ::1 (sama
        // seperti harness C# dan daemon Gradle).
        val server = ServerSocket(0, 1, java.net.InetAddress.getByName("::1"))
        val port = server.localPort
        var captured = ""
        val t = Thread {
            val client = server.accept()
            val input = client.getInputStream()
            val buf = ByteArray(4096)
            val sb = StringBuilder()
            var n: Int
            while (input.read(buf).also { n = it } > 0) {
                sb.append(String(buf, 0, n, Charsets.UTF_8))
                if (sb.contains("\r\n\r\n")) break
            }
            captured = sb.toString()
            val body = "{\"z\":9,\"a\":1}"
            val resp = "HTTP/1.1 200 OK\r\nContent-Type: application/json\r\nContent-Length: ${body.toByteArray().size}\r\nConnection: close\r\n\r\n$body"
            client.getOutputStream().write(resp.toByteArray())
            client.getOutputStream().flush()
            client.close()
            server.close()
        }
        t.start()
        val (s, _) = store()
        val req = ApiRequest.fresh(99)
        req.url = "http://[::1]:$port/tes"
        req.method = ApiMethod.GET
        req.auth = ApiAuth(ApiAuthKind.BEARER, token = "tok-xyz")
        req.headers.add(ApiKeyValue("h1", true, "Authorization", "Custom-menang"))
        req.query.add(ApiKeyValue("q1", true, "q", "cari"))
        val resp = ApiTesterSender.send(req, s)
        t.join(10_000)
        assertEquals(200, resp.status)
        assertTrue(resp.bodyText.indexOf("\"a\"") < resp.bodyText.indexOf("\"z\""))
        assertTrue(captured.contains("Authorization: Custom-menang"))
        assertFalse(captured.contains("tok-xyz"))
        assertTrue(captured.contains("q=cari"))
        val after = s.load().firstOrNull { it.id == req.id }
        assertEquals(200, after?.lastResponse?.status)
    }
}
