package com.bangmujer.misterdownloadmanager

import android.content.Context
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.util.UUID

/**
 * Transkripsi suara via endpoint OpenAI-compatible /audio/transcriptions
 * (Whisper; padanan C# WhisperClient). Dipakai transkrip 90 detik pertama
 * lampiran video. Input suara langsung di Android memakai SpeechRecognizer
 * (sistem), bukan endpoint ini. Tidak semua provider menyediakan endpoint
 * ini — bila 404, kembalikan pesan yang jelas, bukan crash.
 */
class WhisperClient(private val context: Context) {
    private val settings = MdmSettings(context)

    val configured: Boolean
        get() = (SecretStore.get("mdm_ai_key") ?: "").isNotEmpty()

    /** Transkrip file audio; kembalikan (teks, error) — salah satunya null. */
    fun transcribe(audioPath: String, model: String = "whisper-1"): Pair<String?, String?> {
        val key = SecretStore.get("mdm_ai_key") ?: return null to "Kunci API belum diisi."
        val file = File(audioPath)
        if (!file.exists()) return null to "File audio tidak ada."
        return try {
            val boundary = "----mdm${UUID.randomUUID()}"
            val url = URL(settings.aiBaseUrl.trimEnd('/') + "/audio/transcriptions")
            val conn = url.openConnection() as HttpURLConnection
            conn.requestMethod = "POST"
            conn.setRequestProperty("Authorization", "Bearer $key")
            conn.setRequestProperty("Content-Type", "multipart/form-data; boundary=$boundary")
            conn.doOutput = true
            conn.connectTimeout = 15000
            conn.readTimeout = 120000
            conn.outputStream.use { out ->
                fun partHeaders(name: String, filename: String? = null, contentType: String? = null) {
                    out.write("--$boundary\r\n".toByteArray())
                    var disp = "Content-Disposition: form-data; name=\"$name\""
                    if (filename != null) disp += "; filename=\"$filename\""
                    out.write("$disp\r\n".toByteArray())
                    if (contentType != null) out.write("Content-Type: $contentType\r\n".toByteArray())
                    out.write("\r\n".toByteArray())
                }
                partHeaders("file", file.name, "audio/wav")
                file.inputStream().use { it.copyTo(out) }
                out.write("\r\n".toByteArray())
                partHeaders("model")
                out.write("$model\r\n".toByteArray())
                out.write("--$boundary--\r\n".toByteArray())
            }
            val code = conn.responseCode
            if (code == 404) return null to "Provider AI ini tidak menyediakan transkripsi suara (/audio/transcriptions)."
            val body = if (code in 200..299) {
                conn.inputStream.bufferedReader().use { it.readText() }
            } else {
                conn.errorStream?.bufferedReader()?.use { it.readText() } ?: ""
            }
            if (code !in 200..299) return null to "Transkripsi gagal (HTTP $code): ${body.take(200)}"
            val text = JSONObject(body).optString("text", "").trim()
            if (text.isBlank()) null to "Transkripsi kosong." else text to null
        } catch (e: Exception) {
            null to "Transkripsi gagal: ${e.message}"
        }
    }
}
