package com.bangmujer.misterdownloadmanager

import java.net.URLEncoder

/**
 * Terjemah halaman (port iOS: in-place translate; padanan C# TranslateHelper).
 * Buka versi terjemahan halaman itu di tab baru lewat proxy Google Translate
 * (bahasa target dari settings, default Indonesia). Tidak ada terjemah offline.
 */
object TranslateHelper {
    /** Bangun URL proxy terjemahan untuk [url] (target mis. "id"). */
    fun buildUrl(url: String, targetLang: String): String {
        val host = listOf("translate", "google", "com").joinToString(".")
        val lang = targetLang.trim().lowercase().ifEmpty { "id" }
        val enc = { s: String -> URLEncoder.encode(s, "UTF-8") }
        return "https://$host/translate?sl=auto&tl=${enc(lang)}&u=${enc(url)}"
    }
}
