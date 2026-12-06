package com.bangmujer.misterdownloadmanager

import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.net.URLEncoder

/**
 * Cloud file-host (port Kotlin dari Mdm.Core CloudClients): Dropbox
 * (ubah dl=0 jadi dl=1), Google Drive (export + token confirm),
 * MediaFire (cari tombol unduhan di halaman), PixelDrain (API info),
 * GoFile (token tamu + contents API).
 */
object CloudClients {
    private const val UA =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1"

    private fun get(url: String, followRedirects: Boolean = true): HttpURLConnection {
        val conn = URL(url).openConnection() as HttpURLConnection
        conn.requestMethod = "GET"
        conn.connectTimeout = 30_000
        conn.readTimeout = 30_000
        conn.instanceFollowRedirects = followRedirects
        conn.setRequestProperty("User-Agent", UA)
        return conn
    }

    private fun readText(conn: HttpURLConnection): String {
        val stream = if (conn.responseCode in 200..299) conn.inputStream else conn.errorStream
        return stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() } ?: ""
    }

    /** Dropbox share link → direct download link. */
    fun dropboxDirect(uri: URI): String {
        if (uri.host.equals("dl.dropboxusercontent.com", ignoreCase = true)) return uri.toString()
        val q = LinkedHashMap<String, String>()
        val raw = uri.query ?: ""
        for (part in raw.split("&")) {
            if (part.isEmpty()) continue
            val kv = part.split("=", limit = 2)
            if (kv.size == 2) q[java.net.URLDecoder.decode(kv[0], "UTF-8")] = java.net.URLDecoder.decode(kv[1], "UTF-8")
        }
        q["dl"] = "1"
        val qs = q.entries.joinToString("&") { "${URLEncoder.encode(it.key, "UTF-8")}=${URLEncoder.encode(it.value, "UTF-8")}" }
        val base = uri.toString().substringBefore("?")
        return "$base?$qs"
    }

    /** Google Drive share link → export-download link (confirm token diulang maks 3x). */
    fun googleDriveDirect(uri: URI): String {
        var id: String? = null
        val segs = uri.path.split("/").filter { it.isNotEmpty() }
        val dIdx = segs.indexOf("d")
        if (dIdx >= 0 && dIdx + 1 < segs.size) id = segs[dIdx + 1]
        if (id == null) {
            val q = uri.query ?: ""
            for (part in q.split("&")) {
                val kv = part.split("=", limit = 2)
                if (kv.size == 2 && kv[0] == "id") id = java.net.URLDecoder.decode(kv[1], "UTF-8")
            }
        }
        if (id.isNullOrEmpty()) throw IllegalStateException("Link Google Drive tidak dikenali (id file hilang).")
        var url = "https://drive.google.com/uc?export=download&id=${URLEncoder.encode(id, "UTF-8")}"
        for (attempt in 0 until 3) {
            val conn = get(url, followRedirects = false)
            try {
                val loc = conn.getHeaderField("Location")
                val type = conn.contentType ?: ""
                if (!loc.isNullOrEmpty()) {
                    url = URL(URL(url), loc).toString()
                    if (!url.contains("drive") && !url.contains("google")) return url
                    continue
                }
                if (type.contains("text/html")) {
                    val body = readText(conn)
                    val confirm = Regex("""confirm=([0-9A-Za-z_\-]+)""").find(body)?.groupValues?.get(1)
                    val uuid = Regex("""uuid=([0-9A-Za-z_\-]+)""").find(body)?.groupValues?.get(1)
                    if (!confirm.isNullOrEmpty()) {
                        url = "https://drive.google.com/uc?export=download&confirm=$confirm&id=${URLEncoder.encode(id, "UTF-8")}" +
                            (if (!uuid.isNullOrEmpty()) "&uuid=$uuid" else "")
                        continue
                    }
                    return url
                }
                return url
            } finally {
                conn.disconnect()
            }
        }
        return url
    }

    /** MediaFire share page → link tombol unduhan (best effort). */
    fun mediafireDirect(uri: URI): String {
        val conn = get(uri.toString())
        try {
            val body = readText(conn)
            val m = Regex("""href="(https?://download[0-9]*\.[^"]+)"""").find(body)
            if (m != null) return m.groupValues[1]
            val m2 = Regex(""""(https?://[^"]*download[^"]*)"""").find(body)
            if (m2 != null) return m2.groupValues[1]
            throw IllegalStateException("MediaFire tidak memberi link unduhan (halaman berubah / butuh tunggu).")
        } finally {
            conn.disconnect()
        }
    }

    data class PixeldrainInfo(val name: String, val size: Long, val directUrl: String)

    /** PixelDrain share link → API info + direct download link. */
    fun pixeldrainInfo(uri: URI): PixeldrainInfo {
        val segs = uri.path.split("/").filter { it.isNotEmpty() }
        if (segs.isEmpty()) throw IllegalStateException("Link PixelDrain tidak dikenali.")
        val id = segs.last()
        val conn = get("https://pixeldrain.com/api/file/$id/info")
        try {
            val root = JSONObject(readText(conn))
            if (root.optBoolean("success", true) == false) {
                throw IllegalStateException("PixelDrain: ${root.optString("value", "file tidak ditemukan")}")
            }
            return PixeldrainInfo(
                root.optString("name", "file"), root.optLong("size", 0),
                "https://pixeldrain.com/api/file/$id"
            )
        } finally {
            conn.disconnect()
        }
    }

    data class GofileFile(val name: String, val size: Long, val link: String)

    /** GoFile share link → token tamu + contents API → direct links. */
    fun gofileFiles(uri: URI): List<GofileFile> {
        val segs = uri.path.split("/").filter { it.isNotEmpty() }
        if (segs.isEmpty()) throw IllegalStateException("Link GoFile tidak dikenali.")
        val contentId = segs.last()
        val acc = URL("https://api.gofile.io/accounts").openConnection() as HttpURLConnection
        acc.requestMethod = "POST"
        acc.connectTimeout = 30_000
        acc.readTimeout = 30_000
        acc.doOutput = true
        acc.setRequestProperty("Content-Type", "application/json")
        acc.outputStream.use { it.write("{}".toByteArray(Charsets.UTF_8)) }
        val accText = readText(acc)
        acc.disconnect()
        val accToken = JSONObject(accText).optJSONObject("data")?.optString("token", "") ?: ""
        if (accToken.isEmpty()) throw IllegalStateException("GoFile menolak (tidak dapat token tamu).")
        val conn = get(
            "https://api.gofile.io/contents?contentId=${URLEncoder.encode(contentId, "UTF-8")}" +
                "&token=$accToken&wt=4fd6sg89d7s6"
        )
        try {
            val data = JSONObject(readText(conn))
            val contents = data.optJSONObject("data")?.optJSONObject("contents")
                ?: throw IllegalStateException("GoFile: folder kosong / link mati.")
            val out = ArrayList<GofileFile>()
            val keys = contents.keys()
            while (keys.hasNext()) {
                val entry = contents.getJSONObject(keys.next())
                if (entry.optString("type", "") == "file") {
                    out.add(
                        GofileFile(
                            entry.optString("name", "file"), entry.optLong("size", 0),
                            entry.optString("link", "")
                        )
                    )
                }
            }
            if (out.isEmpty()) throw IllegalStateException("GoFile: tidak ada file di share ini.")
            return out
        } finally {
            conn.disconnect()
        }
    }
}
