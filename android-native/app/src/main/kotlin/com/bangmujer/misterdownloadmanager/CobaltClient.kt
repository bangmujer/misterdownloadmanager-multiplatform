package com.bangmujer.misterdownloadmanager

import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL

data class CobaltResult(val filename: String, val url: String)

/**
 * Cobalt (port Kotlin dari Mdm.Core CobaltClient): extractor generik
 * untuk host sosial/video lewat API Cobalt terbuka. Satu POST
 * mengembalikan link media langsung (atau daftar picker).
 */
class CobaltClient(private val instance: String = "api.cobalt.tools") {

    fun resolve(url: String): List<CobaltResult> {
        val endpoint = "https://$instance/"
        val payload = JSONObject().apply {
            put("url", url)
            put("videoQuality", "720")
            put("filenameStyle", "basic")
            put("downloadMode", "auto")
        }.toString()
        val conn = URL(endpoint).openConnection() as HttpURLConnection
        conn.requestMethod = "POST"
        conn.connectTimeout = 30_000
        conn.readTimeout = 30_000
        conn.doOutput = true
        conn.setRequestProperty("Accept", "application/json")
        conn.setRequestProperty("Content-Type", "application/json")
        conn.outputStream.use { it.write(payload.toByteArray(Charsets.UTF_8)) }
        val text = conn.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() }
        conn.disconnect()
        val root = JSONObject(text)
        val status = root.optString("status", "")
        if (status == "error") {
            val err = root.optJSONObject("error")
            val code = err?.optString("code", "") ?: root.optString("text", "gagal")
            throw IllegalStateException(if (code.isNotEmpty()) code else "gagal")
        }
        val results = ArrayList<CobaltResult>()
        if (status == "redirect" || status == "tunnel") {
            val u = root.optString("url", "")
            val fn = root.optString("filename", "video.mp4")
            if (u.isNotEmpty()) results.add(CobaltResult(fn, u))
        } else if (status == "picker") {
            val picker = root.optJSONArray("picker")
            if (picker != null) {
                for (i in 0 until picker.length()) {
                    val item = picker.getJSONObject(i)
                    val u = item.optString("url", "")
                    if (u.isEmpty()) continue
                    results.add(CobaltResult(item.optString("type", "media") + ".mp4", u))
                }
            }
        }
        if (results.isEmpty()) throw IllegalStateException("Tidak ada media yang bisa diambil dari link ini.")
        return results
    }
}
