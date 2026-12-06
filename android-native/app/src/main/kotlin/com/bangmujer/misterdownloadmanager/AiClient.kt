package com.bangmujer.misterdownloadmanager

import android.content.Context
import android.webkit.CookieManager
import android.webkit.WebView
import org.json.JSONArray
import org.json.JSONObject
import java.net.URL
import java.net.HttpURLConnection
import java.util.Locale

/**
 * Klien AI (slice 5): chat OpenAI-compatible (kunci sendiri, provider
 * TIDAK dibundel) + sesi tersimpan. Port AiClient/AiSessionStore Dart.
 *
 * Lampiran: SATU per pertanyaan — gambar didecode, diperkecil ke
 * ≤1600px, di-encode ulang JPEG q85 (buang EXIF), lalu dikirim sebagai
 * image_url data-URI (sama persis seperti Dart). File teks kecil
 * (≤200 KB) di-inline sebagai teks; selain itu hanya nama.
 */
data class AiAttachment(
    val name: String,
    val mime: String,
    val b64: String? = null,
    val text: String? = null
) {
    companion object {
        private val IMAGE_EXTS = setOf("jpg", "jpeg", "png", "webp", "heic")
        private val TEXT_EXTS = setOf("txt", "md", "json", "csv", "log", "dart", "swift", "py", "js")

        fun prepare(file: java.io.File): AiAttachment {
            val ext = file.extension.lowercase(Locale.US)
            return when {
                ext in IMAGE_EXTS -> prepareImage(file, ext)
                ext in TEXT_EXTS -> {
                    if (file.length() > 200 * 1024) {
                        AiAttachment(file.name, mimeFor(ext))
                    } else {
                        AiAttachment(file.name, mimeFor(ext), text = file.readText())
                    }
                }
                else -> AiAttachment(file.name, mimeFor(ext))
            }
        }

        private fun prepareImage(file: java.io.File, ext: String): AiAttachment {
            // Tanpa ImageSharp di sini: pakai android.graphics (hanya ada
            // di runtime Android — unit test JVM tidak memanggil ini).
            val bytes = file.readBytes()
            val bmp = android.graphics.BitmapFactory.decodeByteArray(bytes, 0, bytes.size)
                ?: return AiAttachment(file.name, mimeFor(ext))
            val maxSide = maxOf(bmp.width, bmp.height)
            val scaled = if (maxSide > 1600) {
                val scale = 1600.0 / maxSide
                android.graphics.Bitmap.createScaledBitmap(
                    bmp, (bmp.width * scale).toInt(), (bmp.height * scale).toInt(), true)
            } else bmp
            val out = java.io.ByteArrayOutputStream()
            scaled.compress(android.graphics.Bitmap.CompressFormat.JPEG, 85, out)
            val b64 = android.util.Base64.encodeToString(out.toByteArray(), android.util.Base64.NO_WRAP)
            return AiAttachment(file.name, "image/jpeg", b64 = b64)
        }

        private fun mimeFor(ext: String): String = when (ext) {
            "jpg", "jpeg" -> "image/jpeg"
            "png" -> "image/png"
            "webp" -> "image/webp"
            "heic" -> "image/heic"
            "txt" -> "text/plain"
            "md" -> "text/markdown"
            "json" -> "application/json"
            "csv" -> "text/csv"
            "log" -> "text/plain"
            else -> "application/octet-stream"
        }
    }
}

data class AiMessage(
    val role: String,
    var content: String,
    val attachmentName: String? = null,
    val attachmentMime: String? = null,
    val attachmentB64: String? = null,
    var promptTokens: Int? = null,
    var completionTokens: Int? = null
) {
    fun toApiJson(): JSONObject {
        val parts = JSONArray()
        val text = StringBuilder(content)
        parts.put(JSONObject().put("type", "text").put("text", content))
        if (attachmentB64 != null && attachmentMime != null) {
            parts.put(JSONObject().put("type", "image_url")
                .put("image_url", JSONObject()
                    .put("url", "data:$attachmentMime;base64,$attachmentB64")))
        }
        return JSONObject().put("role", role).put("content", parts)
    }

    fun toJson(): JSONObject {
        val o = JSONObject()
        o.put("role", role)
        o.put("content", content)
        attachmentName?.let { o.put("attachmentName", it) }
        attachmentMime?.let { o.put("attachmentMime", it) }
        attachmentB64?.let { o.put("attachmentB64", it) }
        promptTokens?.let { o.put("promptTokens", it) }
        completionTokens?.let { o.put("completionTokens", it) }
        return o
    }

    companion object {
        fun fromJson(o: JSONObject): AiMessage = AiMessage(
            role = o.optString("role", "user"),
            content = o.optString("content", ""),
            attachmentName = if (o.has("attachmentName")) o.optString("attachmentName") else null,
            attachmentMime = if (o.has("attachmentMime")) o.optString("attachmentMime") else null,
            attachmentB64 = if (o.has("attachmentB64")) o.optString("attachmentB64") else null,
            promptTokens = if (o.has("promptTokens")) o.optInt("promptTokens") else null,
            completionTokens = if (o.has("completionTokens")) o.optInt("completionTokens") else null
        )
    }
}

data class AiSession(
    var id: String,
    var title: String,
    var messages: MutableList<AiMessage> = mutableListOf(),
    var updatedAt: Long = System.currentTimeMillis()
) {
    fun toJson(): JSONObject {
        val o = JSONObject()
        o.put("id", id)
        o.put("title", title)
        o.put("updatedAt", updatedAt)
        val arr = JSONArray()
        for (m in messages) arr.put(m.toJson())
        o.put("messages", arr)
        return o
    }

    companion object {
        fun fromJson(o: JSONObject): AiSession {
            val msgs = mutableListOf<AiMessage>()
            val arr = o.optJSONArray("messages")
            if (arr != null) for (i in 0 until arr.length()) msgs.add(AiMessage.fromJson(arr.getJSONObject(i)))
            return AiSession(
                id = o.optString("id", System.currentTimeMillis().toString()),
                title = o.optString("title", "Percakapan"),
                messages = msgs,
                updatedAt = o.optLong("updatedAt", System.currentTimeMillis())
            )
        }
    }
}

data class AiChatResult(val text: String, val promptTokens: Int?, val completionTokens: Int?)

class AiClient(private val context: Context) {
    private val settings = MdmSettings(context)
    val configured: Boolean
        get() = (SecretStore.get("mdm_ai_key") ?: "").isNotEmpty()

    fun listModels(): List<String> {
        val key = SecretStore.get("mdm_ai_key") ?: return emptyList()
        return try {
            val url = URL(settings.aiBaseUrl.trimEnd('/') + "/models")
            val conn = url.openConnection() as HttpURLConnection
            conn.requestMethod = "GET"
            conn.setRequestProperty("Authorization", "Bearer $key")
            conn.connectTimeout = 15000
            conn.readTimeout = 30000
            if (conn.responseCode != 200) return emptyList()
            val body = conn.inputStream.bufferedReader().use { it.readText() }
            val data = JSONObject(body).optJSONArray("data") ?: return emptyList()
            val ids = mutableListOf<String>()
            for (i in 0 until data.length()) ids.add(data.getJSONObject(i).optString("id", ""))
            ids.filter { it.isNotEmpty() }.sorted()
        } catch (e: Exception) {
            emptyList()
        }
    }

    /** Kirim riwayat + lampiran; kembalikan teks asisten + token. */
    fun chat(history: List<AiMessage>, attachment: AiAttachment? = null, systemPrompt: String? = null): AiChatResult {
        val key = SecretStore.get("mdm_ai_key")
            ?: throw IllegalStateException("Kunci API belum diisi. Buka tab AI → Pengaturan, lalu isi kunci API Anda.")
        val msgs = JSONArray()
        msgs.put(JSONObject().put("role", "system").put("content",
            systemPrompt ?: "Kamu adalah asisten di dalam Mister Download Manager."))
        for ((index, m) in history.withIndex()) {
            if (m.role == "system") continue
            val parts = JSONArray()
            val text = StringBuilder(m.content)
            if (attachment != null && index == history.lastIndex) {
                if (attachment.text != null) {
                    text.append("\n\n```\n${attachment.text}\n```")
                }
                if (attachment.b64 != null) {
                    parts.put(JSONObject().put("type", "image_url")
                        .put("image_url", JSONObject()
                            .put("url", "data:${attachment.mime};base64,${attachment.b64}")))
                }
            }
            parts.put(JSONObject().put("type", "text").put("text", text.toString()))
            if (m.attachmentB64 != null && m.attachmentMime != null) {
                parts.put(JSONObject().put("type", "image_url")
                    .put("image_url", JSONObject()
                        .put("url", "data:${m.attachmentMime};base64,${m.attachmentB64}")))
            }
            msgs.put(JSONObject().put("role", m.role).put("content", parts))
        }
        if (attachment != null && history.isEmpty()) {
            val parts = JSONArray()
            parts.put(JSONObject().put("type", "text").put("text", "Lampiran: ${attachment.name}"))
            if (attachment.b64 != null) {
                parts.put(JSONObject().put("type", "image_url")
                    .put("image_url", JSONObject()
                        .put("url", "data:${attachment.mime};base64,${attachment.b64}")))
            }
            msgs.put(JSONObject().put("role", "user").put("content", parts))
        }
        val body = JSONObject()
        body.put("model", settings.aiModel)
        body.put("messages", msgs)
        val url = URL(settings.aiBaseUrl.trimEnd('/') + "/chat/completions")
        val conn = url.openConnection() as HttpURLConnection
        conn.requestMethod = "POST"
        conn.setRequestProperty("Authorization", "Bearer $key")
        conn.setRequestProperty("Content-Type", "application/json")
        conn.doOutput = true
        conn.connectTimeout = 15000
        conn.readTimeout = 120000
        conn.outputStream.use { it.write(body.toString().toByteArray(Charsets.UTF_8)) }
        val code = conn.responseCode
        val text = if (code in 200..299) {
            conn.inputStream.bufferedReader().use { it.readText() }
        } else {
            conn.errorStream?.bufferedReader()?.use { it.readText() } ?: ""
        }
        if (code !in 200..299) throw IllegalStateException("AI error ($code): ${text.take(200)}")
        val json = JSONObject(text)
        val choices = json.optJSONArray("choices")
        val content = choices?.optJSONObject(0)?.optJSONObject("message")?.optString("content", "") ?: ""
        val usage = json.optJSONObject("usage")
        return AiChatResult(
            text = content,
            promptTokens = usage?.optInt("prompt_tokens"),
            completionTokens = usage?.optInt("completion_tokens")
        )
    }
}

object AiSessionStore {
    private const val FILE = "mdm_ai_sessions.json"

    fun load(context: Context): MutableList<AiSession> {
        val f = java.io.File(context.filesDir, FILE)
        if (!f.exists()) return mutableListOf()
        return try {
            val arr = JSONArray(f.readText())
            val list = mutableListOf<AiSession>()
            for (i in 0 until arr.length()) list.add(AiSession.fromJson(arr.getJSONObject(i)))
            list.sortByDescending { it.updatedAt }
            list
        } catch (e: Exception) {
            mutableListOf()
        }
    }

    fun save(context: Context, sessions: List<AiSession>) {
        try {
            val arr = JSONArray()
            for (s in sessions) arr.put(s.toJson())
            java.io.File(context.filesDir, FILE).writeText(arr.toString())
        } catch (e: Exception) { }
    }
}
