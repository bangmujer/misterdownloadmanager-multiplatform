package com.bangmujer.mjrbrowser

import java.io.File
import java.net.Inet4Address
import java.net.InetAddress
import java.net.NetworkInterface
import java.net.ServerSocket
import java.net.Socket
import java.net.URLDecoder
import java.security.SecureRandom
import java.util.concurrent.Executors

/**
 * Server berbagi file WiFi (slice 5): server HTTP mentah di folder
 * Unduhan + token pairing. Port FileSharingServer C#.
 *
 * - Token = 8 karakter hex (4 byte acak), dibuat baru tiap start.
 * - Setiap request wajib membawa ?token=... (kalau tidak: 403).
 * - Segmen path dengan ".." atau "/" → 403.
 * - Folder → daftar HTML (tautan [unduh]); file → isi file + header
 *   Content-Disposition attachment; DELETE → hapus file (200 "Dihapus.").
 * - Metode lain → 405.
 * - Berhenti saat halaman ditutup (foreground-only, seperti sumbernya).
 */
class FileSharingServer(private val root: File, private val remote: RemoteControl? = null) {
    val token: String = buildString {
        val bytes = ByteArray(4)
        SecureRandom().nextBytes(bytes)
        for (b in bytes) append(String.format("%02x", b.toInt() and 0xFF))
    }

    private var server: ServerSocket? = null
    private var running = false
    private val pool = Executors.newCachedThreadPool()
    var port = 0
        private set

    val isRunning: Boolean get() = running

    val url: String?
        get() {
            val ip = lanIp() ?: return null
            return "http://$ip:$port/?token=$token"
        }

    val fileCount: Int
        get() = root.walkTopDown().count { it.isFile }

    fun start(): String? {
        val s = ServerSocket(0)
        server = s
        port = s.localPort
        running = true
        pool.execute {
            while (running) {
                try {
                    val client = s.accept()
                    pool.execute { handle(client) }
                } catch (e: Exception) {
                    if (running) { /* accept gagal — abaikan */ }
                }
            }
        }
        return url
    }

    fun stop() {
        running = false
        try { server?.close() } catch (e: Exception) { }
        server = null
    }

    private fun lanIp(): String? {
        var fallback: String? = null
        for (iface in NetworkInterface.getNetworkInterfaces()) {
            for (addr in iface.inetAddresses) {
                if (addr !is Inet4Address || addr.isLoopbackAddress) continue
                val ip = addr.hostAddress ?: continue
                if (ip.startsWith("192.168.") || ip.startsWith("10.") ||
                    ip.startsWith("172.16.") || ip.startsWith("172.17.") ||
                    ip.startsWith("172.18.") || ip.startsWith("172.19.") ||
                    ip.startsWith("172.2") || ip.startsWith("172.30.") ||
                    ip.startsWith("172.31.")) return ip
                if (fallback == null) fallback = ip
            }
        }
        return fallback
    }

    private fun handle(client: Socket) {
        try {
            client.soTimeout = 10000
            val input = client.getInputStream().bufferedReader(Charsets.UTF_8)
            val output = client.getOutputStream()
            val requestLine = input.readLine() ?: return
            val parts = requestLine.split(" ")
            if (parts.size < 2) return
            val method = parts[0]
            val rawTarget = parts[1]
            var contentLength = 0
            var authHeader: String? = null
            while (true) {
                val line = input.readLine() ?: break
                if (line.isEmpty()) break
                if (line.startsWith("Content-Length:", ignoreCase = true)) {
                    contentLength = line.substringAfter(":").trim().toIntOrNull() ?: 0
                }
                if (line.startsWith("Authorization:", ignoreCase = true)) {
                    authHeader = line.substringAfter(":").trim()
                }
            }
            if (contentLength > 0) {
                val buf = CharArray(contentLength)
                var read = 0
                while (read < contentLength) {
                    val n = input.read(buf, read, contentLength - read)
                    if (n < 0) break
                    read += n
                }
            }
            val target = rawTarget.substringBefore("?")
            val query = rawTarget.substringAfter("?", "")
            val params = query.split("&").mapNotNull {
                val eq = it.indexOf('=')
                if (eq < 0) null else it.substring(0, eq) to URLDecoder.decode(it.substring(eq + 1), "UTF-8")
            }.toMap()
            // Token lewat ?token= ATAU header Authorization: Bearer (port iOS).
            val tokenOk = params["token"] == token ||
                (authHeader != null && authHeader.startsWith("Bearer ", ignoreCase = true) &&
                    authHeader.substring("Bearer ".length).trim() == token)
            if (!tokenOk) {
                respond(output, 403, "text/plain", "Token tidak valid.".toByteArray())
                return
            }
            val segments = target.trim('/').split("/").filter { it.isNotEmpty() }
                .map { URLDecoder.decode(it, "UTF-8") }
            if (segments.any { it.contains("..") || it.contains("/") || it.contains("\\") }) {
                respond(output, 403, "text/plain", "Jalur tidak diizinkan.".toByteArray())
                return
            }
            // --- Remote Control (Batch C, port iOS RemoteServer) ---
            if (remote != null && segments.isNotEmpty()) {
                val action = segments[0].lowercase()
                if (action == "add" && method == "GET") {
                    val addUrl = params["url"]
                    if (addUrl.isNullOrBlank()) {
                        respond(output, 400, "text/plain", "Parameter url wajib diisi.".toByteArray())
                        return
                    }
                    val ok = try { remote.addDownload(addUrl) } catch (_: Exception) { false }
                    if (!ok) {
                        respond(output, 400, "text/plain", "Link tidak bisa di-resolve / tidak ada kandidat unduhan.".toByteArray())
                        return
                    }
                    respondRedirect(output, "/?token=$token")
                    return
                }
                if ((action == "pause" || action == "resume") && method == "GET" && segments.size == 2) {
                    val ok = if (action == "pause") remote.pauseDownload(segments[1]) else remote.resumeDownload(segments[1])
                    if (!ok) {
                        respond(output, 404, "text/plain", "Unduhan tidak ditemukan.".toByteArray())
                        return
                    }
                    respondRedirect(output, "/?token=$token")
                    return
                }
            }
            // File sharing tinggal di /files (dan /files/<nama>); halaman
            // akar menampilkan kendali unduhan + daftar file sekaligus.
            val fileSegments = if (segments.isNotEmpty() && segments[0].equals("files", ignoreCase = true)) segments.drop(1) else segments
            var file = root
            for (seg in fileSegments) file = File(file, seg)
            when (method) {
                "GET", "HEAD" -> {
                    if (file.isDirectory) {
                        respond(output, 200, "text/html; charset=utf-8", rootHtml(fileSegments, file).toByteArray(Charsets.UTF_8))
                    } else if (file.isFile) {
                        val bytes = if (method == "HEAD") ByteArray(0) else file.readBytes()
                        respond(output, 200, contentTypeFor(file.name), bytes,
                            "Content-Disposition: attachment; filename=\"${file.name.replace("\"", "")}\"\r\n" +
                            "Content-Length: ${file.length()}\r\n")
                    } else {
                        respond(output, 404, "text/plain", "Tidak ditemukan.".toByteArray())
                    }
                }
                "DELETE" -> {
                    if (file.isFile && file.delete()) {
                        respond(output, 200, "text/plain", "Dihapus.".toByteArray())
                    } else {
                        respond(output, 404, "text/plain", "Tidak ditemukan.".toByteArray())
                    }
                }
                else -> respond(output, 405, "text/plain", "Metode tidak didukung.".toByteArray())
            }
        } catch (e: Exception) {
            // Koneksi putus / request rusak — abaikan.
        } finally {
            try { client.close() } catch (e: Exception) { }
        }
    }

    /** Halaman akar: kendali unduhan (Remote Control) + daftar file. */
    private fun rootHtml(segments: List<String>, dir: File): String {
        val sb = StringBuilder()
        sb.append("<!doctype html><html><head><meta charset=utf-8><title>MJR Browser — Remote Control</title></head><body>")
        sb.append("<h1>MJR Browser — Remote Control</h1>")
        if (remote != null) {
            sb.append("<h2>Unduhan</h2>")
            sb.append("<form action=\"/add\" method=\"get\">")
            sb.append("<input type=\"hidden\" name=\"token\" value=\"").append(token).append("\">")
            sb.append("<input name=\"url\" size=\"60\" placeholder=\"Tempel link di sini\"> ")
            sb.append("<button type=\"submit\">Tambah unduhan</button></form>")
            val downloads = remote.downloads
            if (downloads.isEmpty()) {
                sb.append("<p>Belum ada unduhan.</p>")
            } else {
                sb.append("<table border=\"1\" cellpadding=\"6\"><tr><th>File</th><th>Status</th><th>Progres</th><th></th></tr>")
                for (d in downloads) {
                    val pct = (d.progress * 100).toInt()
                    sb.append("<tr><td>").append(htmlEscape(d.fileName)).append("</td><td>").append(htmlEscape(d.state))
                        .append("</td><td>").append(pct).append("% (").append(d.downloaded).append(" / ").append(d.total).append(" B)</td><td>")
                    if (d.state == "DOWNLOADING" || d.state == "QUEUED") {
                        sb.append("<a href=\"/pause/").append(java.net.URLEncoder.encode(d.id, "UTF-8")).append("?token=").append(token).append("\">Jeda</a>")
                    } else if (d.state == "PAUSED" || d.state == "FAILED") {
                        sb.append("<a href=\"/resume/").append(java.net.URLEncoder.encode(d.id, "UTF-8")).append("?token=").append(token).append("\">Lanjut</a>")
                    }
                    sb.append("</td></tr>")
                }
                sb.append("</table>")
            }
        }
        sb.append("<h2>Berkas</h2>")
        val path = segments.joinToString("/")
        sb.append("<p>").append(if (path.isEmpty()) "/" else "/$path").append("</p>")
        if (segments.isNotEmpty()) {
            val up = segments.dropLast(1).joinToString("/")
            sb.append("<p><a href=\"/files/").append(up).append("?token=").append(token).append("\">.. naik</a></p>")
        }
        sb.append("<ul>")
        val entries = dir.listFiles()?.sortedWith(compareBy({ !it.isDirectory }, { it.name.lowercase() })) ?: emptyList()
        for (entry in entries) {
            val rel = (segments + entry.name).joinToString("/")
            val href = "/files/" + rel.split("/").joinToString("/") { java.net.URLEncoder.encode(it, "UTF-8").replace("+", "%20") } + "?token=$token"
            val label = if (entry.isDirectory) entry.name + "/" else entry.name + " (" + DownloadEngine.formatBytes(entry.length()) + ")"
            sb.append("<li><a href=\"").append(href).append("\">").append(htmlEscape(label)).append("</a>")
            if (!entry.isDirectory) sb.append(" <a href=\"").append(href).append("\">[unduh]</a>")
            sb.append("</li>")
        }
        sb.append("</ul></body></html>")
        return sb.toString()
    }

    private fun contentTypeFor(name: String): String {
        val ext = name.substringAfterLast('.', "").lowercase()
        return when (ext) {
            "mp4" -> "video/mp4"
            "webm" -> "video/webm"
            "mkv" -> "video/x-matroska"
            "mp3" -> "audio/mpeg"
            "m4a" -> "audio/mp4"
            "flac" -> "audio/flac"
            "wav" -> "audio/wav"
            "ogg" -> "audio/ogg"
            "jpg", "jpeg" -> "image/jpeg"
            "png" -> "image/png"
            "gif" -> "image/gif"
            "pdf" -> "application/pdf"
            "zip" -> "application/zip"
            "txt" -> "text/plain"
            else -> "application/octet-stream"
        }
    }

    private fun htmlEscape(s: String): String = s
        .replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
        .replace("\"", "&quot;")

    private fun respondRedirect(out: java.io.OutputStream, location: String) {
        val head = "HTTP/1.1 302 Found\r\nLocation: $location\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"
        out.write(head.toByteArray(Charsets.UTF_8))
        out.flush()
    }

    private fun respond(out: java.io.OutputStream, code: Int, contentType: String, body: ByteArray, extraHeaders: String = "") {
        val status = when (code) {
            200 -> "OK"
            302 -> "Found"
            400 -> "Bad Request"
            403 -> "Forbidden"
            404 -> "Not Found"
            405 -> "Method Not Allowed"
            else -> "OK"
        }
        val lengthHeader = if (extraHeaders.contains("Content-Length", ignoreCase = true)) "" else "Content-Length: ${body.size}\r\n"
        val head = "HTTP/1.1 $code $status\r\nContent-Type: $contentType\r\n${extraHeaders}$lengthHeader" +
            "Connection: close\r\n\r\n"
        out.write(head.toByteArray(Charsets.UTF_8))
        out.write(body)
        out.flush()
    }
}
