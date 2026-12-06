package com.bangmujer.misterdownloadmanager

import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder

enum class DebridService {
    REAL_DEBRID, ALL_DEBRID, PREMIUMIZE, TORBOX, MEGA_DEBRID;

    val label: String
        get() = when (this) {
            REAL_DEBRID -> "Real-Debrid"
            ALL_DEBRID -> "AllDebrid"
            PREMIUMIZE -> "Premiumize"
            TORBOX -> "TorBox"
            MEGA_DEBRID -> "Mega-Debrid"
        }
}

/**
 * Debrid (port Kotlin dari Mdm.Core DebridClient): unrestrict lewat API
 * resmi tiap layanan, memakai API key milik pengguna (disimpan di secure
 * storage, tidak dikirim ke mana pun selain API layanan itu sendiri).
 */
class DebridClient(private val apiKey: String) {

    /** Kembalikan link unduhan langsung untuk [link] (tautan file-host atau magnet untuk TorBox). */
    fun unrestrict(link: String, service: DebridService): String {
        val key = apiKey.trim()
        if (key.isEmpty()) {
            throw IllegalStateException("Masukkan API key ${service.label} dulu di Pengaturan → Debrid.")
        }
        val url: String
        var method = "GET"
        var body: String? = null
        var bearer: String? = null
        when (service) {
            DebridService.REAL_DEBRID -> {
                url = "https://api.real-debrid.com/rest/1.0/unrestrict/link"
                method = "POST"
                body = "link=${URLEncoder.encode(link, "UTF-8")}"
                bearer = key
            }
            DebridService.ALL_DEBRID -> {
                url = "https://api.alldebrid.com/v4/link/unlock?agent=mdm-multiplatform" +
                    "&apikey=${URLEncoder.encode(key, "UTF-8")}&link=${URLEncoder.encode(link, "UTF-8")}"
            }
            DebridService.PREMIUMIZE -> {
                url = "https://www.premiumize.me/api/transfer/directdl?apikey=${URLEncoder.encode(key, "UTF-8")}" +
                    "&src=${URLEncoder.encode(link, "UTF-8")}"
            }
            DebridService.TORBOX -> {
                url = "https://api.torbox.app/v1/api/torrents/requestdl?token=${URLEncoder.encode(key, "UTF-8")}" +
                    "&magnet=${URLEncoder.encode(link, "UTF-8")}"
            }
            DebridService.MEGA_DEBRID -> {
                url = "https://www.mega-debrid.eu/api.php?action=getLink&token=${URLEncoder.encode(key, "UTF-8")}" +
                    "&link=${URLEncoder.encode(link, "UTF-8")}"
            }
        }
        val conn = URL(url).openConnection() as HttpURLConnection
        conn.requestMethod = method
        conn.connectTimeout = 30_000
        conn.readTimeout = 30_000
        if (bearer != null) conn.setRequestProperty("Authorization", "Bearer $bearer")
        if (body != null) {
            conn.doOutput = true
            conn.setRequestProperty("Content-Type", "application/x-www-form-urlencoded")
            conn.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
        }
        val code = conn.responseCode
        if (code >= 400) {
            conn.disconnect()
            throw IllegalStateException("Layanan debrid menolak permintaan (periksa key / kuota).")
        }
        val text = conn.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() }
        conn.disconnect()
        val json = try {
            JSONObject(text)
        } catch (_: Exception) {
            JSONObject()
        }
        for (k in listOf("download", "link", "location")) {
            val v = json.optString(k, "")
            if (v.isNotEmpty()) return v
        }
        val data = json.optJSONObject("data")
        if (data != null) {
            for (k in listOf("link", "download", "location", "directlink")) {
                val v = data.optString(k, "")
                if (v.isNotEmpty()) return v
            }
        }
        val msg = if (json.has("error")) json.optString("error", "")
        else json.optString("message", "")
        throw IllegalStateException(if (msg.isNotEmpty()) msg else "Respons debrid tidak dikenali.")
    }
}
