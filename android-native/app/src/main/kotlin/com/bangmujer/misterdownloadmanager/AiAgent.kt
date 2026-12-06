package com.bangmujer.misterdownloadmanager

import org.json.JSONObject

/** Satu alat yang bisa dipanggil AI (port iOS: agent mode; padanan C# AiTool). */
data class AiTool(
    val name: String,
    val description: String,
    val execute: (Map<String, String>) -> String
)

/** Satu panggilan alat yang diminta model (untuk ditampilkan ke user sebelum dijalankan). */
data class AiToolCall(val name: String, val args: Map<String, String>)

/**
 * Mode agen AI (port iOS: agent mode — alat dipanggil model, tiap alat minta
 * persetujuan user dulu, maks 5 putaran; padanan C# AiAgent).
 * [confirm] dipanggil dari thread pekerja dan harus mengembalikan jawaban user
 * (pemanggil menahan thread sampai dialog dijawab — mis. CountDownLatch).
 * Semua aksi alat hanya baca + antre/jeda/lanjut unduhan.
 */
class AiAgent(
    private val client: AiClient,
    private val tools: List<AiTool>,
    private val confirm: (AiToolCall) -> Boolean
) {
    /** Batas putaran alat (port iOS: 5). */
    var maxRounds: Int = 5

    val systemPrompt: String
        get() {
            val lines = tools.joinToString("\n") { "- ${it.name}: ${it.description} (argumen JSON: string)" }
            return "Kamu asisten di dalam app Mister Download Manager. " +
                "Kamu boleh memakai alat berikut bila perlu. " +
                "Untuk memakai alat, balas HANYA dengan satu objek JSON: " +
                "{\"tool\": \"nama_alat\", \"args\": {\"kunci\": \"nilai\"}}. " +
                "Jangan tulis teks lain di luar JSON itu. Kalau tidak butuh alat, jawab langsung dengan teks biasa.\n" +
                "Alat yang tersedia:\n$lines"
        }

    /** Jalankan satu prompt lewat loop alat; kembalikan jawaban akhir model. */
    fun run(prompt: String, history: List<AiMessage>): String {
        val convo = history.toMutableList()
        convo.add(AiMessage(role = "user", content = prompt))
        for (round in 0 until maxRounds) {
            val result = client.chat(convo, systemPrompt = systemPrompt)
            val call = tryParseToolCall(result.text) ?: return result.text
            convo.add(AiMessage(role = "assistant", content = result.text))
            val tool = tools.firstOrNull { it.name == call.name }
            if (tool == null) {
                convo.add(AiMessage(role = "user", content =
                    "Alat '${call.name}' tidak ada. Alat yang tersedia: ${tools.joinToString(", ") { it.name }}."))
                continue
            }
            if (!confirm(call)) {
                convo.add(AiMessage(role = "user", content =
                    "Pengguna menolak menjalankan alat '${call.name}'. Lanjutkan tanpa alat itu, atau jawab dari yang sudah kamu ketahui."))
                continue
            }
            val output = runCatching { tool.execute(call.args) }.getOrElse { "Alat gagal: ${it.message}" }
            convo.add(AiMessage(role = "user", content = "Hasil alat '${call.name}':\n$output"))
        }
        return "Mode agen mencapai batas 5 putaran — coba pertanyaan yang lebih spesifik."
    }

    companion object {
        /** Parse balasan model sebagai panggilan alat (JSON {"tool": ..., "args": {...}}). */
        fun tryParseToolCall(text: String): AiToolCall? {
            val trimmed = text.trim()
            if (!trimmed.startsWith("{")) return null
            return try {
                val obj = JSONObject(trimmed)
                val name = obj.optString("tool", "")
                if (name.isBlank()) return null
                val args = mutableMapOf<String, String>()
                val argsObj = obj.optJSONObject("args")
                if (argsObj != null) {
                    val keys = argsObj.keys()
                    while (keys.hasNext()) {
                        val key = keys.next()
                        args[key] = argsObj.optString(key, "")
                    }
                }
                AiToolCall(name, args)
            } catch (_: Exception) {
                null
            }
        }
    }
}
