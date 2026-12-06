package com.bangmujer.misterdownloadmanager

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
class FileSharingServer(private val root: File) {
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
            while (true) {
                val line = input.readLine() ?: break
                if (line.isEmpty()) break
                if (line.startsWith("Content-Length:", ignoreCase = true)) {
                    contentLength = line.substringAfter(":").trim().toIntOrNull() ?: 0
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
                if (eq < 0) null else it.substring(0, eq) to it.substring(eq + 1)
            }.toMap()
            if (params["token"] != token) {
                respond(output, 403, "text/plain", "Token tidak valid.".toByteArray())
                return
            }
            val segments = target.trim('/').split("/").filter { it.isNotEmpty() }
                .map { URLDecoder.decode(it, "UTF-8") }
            if (segments.any { it.contains("..") || it.contains("/") || it.contains("\\") }) {
                respond(output, 403, "text/plain", "Jalur tidak diizinkan.".toByteArray())
                return
            }
            var file = root
            for (seg in segments) file = File(file, seg)
            when (method) {
                "GET", "HEAD" -> {
                    if (file.isDirectory) {
                        respond(output, 200, "text/html; charset=utf-8", listingHtml(segments, file).toByteArray(Charsets.UTF_8))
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

    private fun listingHtml(segments: List<String>, dir: File): String {
        val sb = StringBuilder()
        sb.append("<!doctype html><html><head><meta charset=utf-8><title>MDM — Berbagi File</title></head><body>")
        sb.append("<h1>MDM — Berbagi File</h1>")
        val path = segments.joinToString("/")
        sb.append("<p>").append(if (path.isEmpty()) "/" else "/$path").append("</p>")
        if (segments.isNotEmpty()) {
            val up = segments.dropLast(1).joinToString("/")
            sb.append("<p><a href=\"/").append(up).append("?token=").append(token).append("\">.. naik</a></p>")
        }
        sb.append("<ul>")
        val entries = dir.listFiles()?.sortedWith(compareBy({ !it.isDirectory }, { it.name.lowercase() })) ?: emptyList()
        for (entry in entries) {
            val rel = (segments + entry.name).joinToString("/")
            val href = "/" + rel.split("/").joinToString("/") { java.net.URLEncoder.encode(it, "UTF-8").replace("+", "%20") } + "?token=$token"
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

    private fun respond(out: java.io.OutputStream, code: Int, contentType: String, body: ByteArray, extraHeaders: String = "") {
        val status = when (code) {
            200 -> "OK"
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
