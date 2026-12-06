package com.bangmujer.misterdownloadmanager

import org.json.JSONObject

/**
 * Mode baca / reader mode (port iOS: reader mode; padanan C# ReaderMode).
 * Ekstraksi artikel jalan di JavaScript (shared-js/reader-extract.js);
 * hasilnya JSON {title, text} yang dirender native.
 */
object ReaderMode {
    /** Nama file script ekstraksi di shared-js (dibundel ke tiap platform). */
    const val SCRIPT_FILE = "reader-extract.js"

    data class Article(val title: String, val text: String) {
        val wordCount: Int get() = text.split(Regex("\\s+")).count { it.isNotEmpty() }
    }

    /** Parse JSON hasil reader-extract.js ({title, text}). */
    fun parseResult(json: String?): Article? {
        if (json.isNullOrBlank()) return null
        return try {
            val obj = JSONObject(json)
            val title = obj.optString("title", "").trim()
            val text = obj.optString("text", "").trim()
            if (text.isBlank()) null else Article(title, text)
        } catch (_: Exception) {
            null
        }
    }
}
