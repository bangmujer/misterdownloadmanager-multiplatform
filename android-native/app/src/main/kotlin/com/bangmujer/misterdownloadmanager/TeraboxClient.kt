package com.bangmujer.misterdownloadmanager

import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.net.URLEncoder

data class TeraboxFile(val name: String, val size: Long, val fsId: Long, val isDir: Boolean)

/**
 * Terabox (port Kotlin dari Mdm.Core TeraboxClient): butuh cookie login
 * `ndus` (diisi pengguna di Pengaturan; tanpa login, daftar file ditolak).
 * Alur: halaman WAP (jsToken + cookie sesi) → shorturlinfo →
 * share/download → dlink → HEAD (Location = link final).
 */
class TeraboxClient(private val ndus: String) {
    private val cookies = HashMap<String, String>()

    private fun apiHost(shareHost: String): String {
        val h = shareHost.lowercase()
        return if (h == "terabox.app" || h.endsWith(".terabox.app")) "www.terabox.app"
        else "www.terabox.com"
    }

    private fun surlFrom(uri: URI): String {
        val q = getQuery(uri, "surl")
        if (!q.isNullOrEmpty()) return q
        val segs = uri.path.split("/").filter { it.isNotEmpty() }
        if (segs.size >= 2 && segs[0] == "s") return segs[1]
        if (segs.isNotEmpty()) return segs.last()
        return ""
    }

    private fun getQuery(uri: URI, key: String): String? {
        val q = uri.query ?: return null
        for (part in q.split("&")) {
            val kv = part.split("=", limit = 2)
            if (kv.size == 2 && java.net.URLDecoder.decode(kv[0], "UTF-8") == key) {
                return java.net.URLDecoder.decode(kv[1], "UTF-8")
            }
        }
        return null
    }

    private fun open(url: String, referer: String, method: String = "GET"): HttpURLConnection {
        val conn = URL(url).openConnection() as HttpURLConnection
        conn.requestMethod = method
        conn.connectTimeout = 30_000
        conn.readTimeout = 30_000
        conn.instanceFollowRedirects = method != "HEAD"
        conn.setRequestProperty(
            "User-Agent",
            "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1"
        )
        conn.setRequestProperty("Referer", referer)
        conn.setRequestProperty("Cookie", "ndus=$ndus")
        if (cookies.isNotEmpty()) {
            conn.setRequestProperty("Cookie", cookies.entries.joinToString("; ") { "${it.key}=${it.value}" })
        }
        return conn
    }

    private fun storeCookies(conn: HttpURLConnection) {
        val set = conn.headerFields["Set-Cookie"] ?: return
        for (c in set) {
            val kv = c.split(";")[0].split("=", limit = 2)
            if (kv.size == 2) cookies[kv[0].trim()] = kv[1].trim()
        }
    }

    private fun readText(conn: HttpURLConnection): String {
        val stream = if (conn.responseCode in 200..299) conn.inputStream else conn.errorStream
        return stream?.bufferedReader(Charsets.UTF_8)?.use { it.readText() } ?: ""
    }

    /** Daftar file share (dirFsId > 0 = buka subfolder). */
    fun listFiles(shareUri: URI, dirFsId: Long = 0): List<TeraboxFile> {
        val surl = surlFrom(shareUri)
        if (surl.isEmpty()) throw IllegalStateException("Tidak bisa membaca kode share.")
        val apiHost = apiHost(shareUri.host.lowercase())
        val base = "https://$apiHost"
        val referer = "$base/s/$surl"
        var jsToken = ""
        val wap = open("$base/wap/share/filelist?surl=${URLEncoder.encode(surl, "UTF-8")}", referer)
        try {
            val body = readText(wap)
            storeCookies(wap)
            val m = Regex("""jsToken\s*[:=]\s*['"]([^'"]+)""").find(body)
            if (m != null) jsToken = m.groupValues[1]
        } finally {
            wap.disconnect()
        }
        val infoUrl = "$base/api/shorturlinfo?app_id=250528&shorturl=${URLEncoder.encode(surl, "UTF-8")}" +
            (if (dirFsId == 0L) "&root=1" else "&root=0&dir=$dirFsId") +
            (if (jsToken.isNotEmpty()) "&jsToken=${URLEncoder.encode(jsToken, "UTF-8")}" else "")
        val info = open(infoUrl, referer)
        try {
            val text = readText(info)
            storeCookies(info)
            val root = JSONObject(text)
            val errno = root.optLong("errno", -1)
            if (errno != 0L) {
                throw IllegalStateException(
                    "Terabox menolak (errno $errno). Cookie login mungkin kedaluwarsa — perbarui di Pengaturan."
                )
            }
            val files = ArrayList<TeraboxFile>()
            val list = root.optJSONArray("list")
            if (list != null) {
                for (i in 0 until list.length()) {
                    val item = list.getJSONObject(i)
                    val name = if (item.has("server_filename")) item.optString("server_filename")
                    else item.optString("filename", "file")
                    files.add(
                        TeraboxFile(
                            name.ifEmpty { "file" }, item.optLong("size", 0),
                            item.optLong("fs_id", 0), item.optInt("isdir", 0) == 1
                        )
                    )
                }
            }
            return files
        } finally {
            info.disconnect()
        }
    }

    /** Link langsung bertanda tangan untuk satu file, diresolusi ke URL final. */
    fun directLink(shareUri: URI, file: TeraboxFile): String {
        val surl = surlFrom(shareUri)
        val apiHost = apiHost(shareUri.host.lowercase())
        val base = "https://$apiHost"
        val referer = "$base/s/$surl"
        val dlUrl = "$base/share/download?app_id=250528&surl=${URLEncoder.encode(surl, "UTF-8")}&fid_list=[${file.fsId}]"
        val resp = open(dlUrl, referer)
        val text = try {
            readText(resp)
        } finally {
            resp.disconnect()
        }
        val json = JSONObject(text)
        var dlink: String? = null
        if (json.has("dlink")) {
            val d = json.get("dlink")
            if (d is org.json.JSONArray && d.length() > 0) {
                val first = d.get(0)
                dlink = if (first is JSONObject) first.optString("dlink", "") else first.toString()
            } else if (d is String) {
                dlink = d
            }
        }
        if (dlink.isNullOrEmpty()) throw IllegalStateException("Terabox tidak memberi link unduhan.")
        val head = open(dlink, referer, "HEAD")
        try {
            val loc = head.getHeaderField("Location")
            if (!loc.isNullOrEmpty()) return loc
            return dlink
        } finally {
            head.disconnect()
        }
    }
}
