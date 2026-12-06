package com.bangmujer.misterdownloadmanager

import org.json.JSONArray
import java.net.HttpURLConnection
import java.net.URL
import java.net.URLEncoder

/**
 * Terjemah halaman in-place (Batch F v0.7.0, port iOS v1.2.0
 * NativeTranslate.swift — menggantikan pendekatan proxy TranslateHelper
 * yang membuka translate.google.com di tab baru). Baca teks halaman lewat
 * JS, terjemahkan via endpoint web Google Translate (tanpa API key),
 * tulis balik lewat JS. Teks asli disimpan di sisi JS
 * (window.__mjrOriginals) sehingga "Tampilkan asli" tidak perlu reload.
 */
object PageTranslate {
    data class Language(val code: String, val name: String)

    /** 20 bahasa, urutan sama dengan iOS (default target "id"). */
    val languages = listOf(
        Language("id", "Indonesia"), Language("en", "Inggris"),
        Language("zh-CN", "Mandarin"), Language("ja", "Jepang"),
        Language("ko", "Korea"), Language("ar", "Arab"),
        Language("de", "Jerman"), Language("fr", "Prancis"),
        Language("es", "Spanyol"), Language("pt", "Portugis"),
        Language("nl", "Belanda"), Language("ru", "Rusia"),
        Language("hi", "Hindi"), Language("th", "Thailand"),
        Language("vi", "Vietnam"), Language("ms", "Melayu"),
        Language("tl", "Filipina"), Language("it", "Italia"),
        Language("tr", "Turki"), Language("uk", "Ukraina"),
    )

    const val MAX_TEXTS = 400
    const val CHUNK_SIZE = 20

    /** JS: kumpulkan node teks yang terlihat, simpan node + aslinya, kembalikan aslinya. */
    const val COLLECT_SCRIPT = """(() => {
  window.__mjrNodes = [];
  window.__mjrOriginals = [];
  function walk(node) {
    for (var c = node.firstChild; c; c = c.nextSibling) {
      if (c.nodeType === 3) {
        var t = c.nodeValue;
        if (t && t.trim().length > 1) { window.__mjrNodes.push(c); window.__mjrOriginals.push(t); }
      } else if (c.nodeType === 1) {
        var tag = c.tagName;
        if (tag !== 'SCRIPT' && tag !== 'STYLE' && tag !== 'NOSCRIPT' && tag !== 'TEXTAREA' && tag !== 'SELECT' && tag !== 'INPUT' && tag !== 'IFRAME') { walk(c); }
      }
    }
  }
  if (!document.body) return [];
  walk(document.body);
  return window.__mjrOriginals;
})()"""

    /** JS: kembalikan node ke teks aslinya (tanpa reload). True bila ada yang dipulihkan. */
    const val RESTORE_SCRIPT = """(() => {
  if (!window.__mjrNodes) return false;
  var n = 0;
  for (var i = 0; i < window.__mjrOriginals.length && i < window.__mjrNodes.length; i++) {
    var node = window.__mjrNodes[i];
    if (node.isConnected) { node.nodeValue = window.__mjrOriginals[i]; n++; }
  }
  return n > 0;
})()"""

    /** JS: tulis terjemahan balik ke node (JSON-encode dulu supaya kutip aman). */
    fun applyScript(translated: List<String>): String {
        val json = JSONArray(translated).toString()
        return """(() => {
  var t = $json;
  var n = 0;
  for (var i = 0; i < t.length && i < window.__mjrNodes.length; i++) {
    var node = window.__mjrNodes[i];
    if (node.isConnected) { node.nodeValue = t[i]; n++; }
  }
  return n;
})()"""
    }

    class TranslateException(message: String) : Exception(message) {
        companion object {
            fun noText() = TranslateException("Tidak ada teks yang bisa diterjemahkan di halaman ini.")
            fun badResponse() = TranslateException("Layanan terjemah mengembalikan jawaban yang tidak dikenal.")
            fun pageChanged() = TranslateException("Halaman berubah saat menerjemahkan, coba lagi.")
        }
    }

    /**
     * Terjemahkan sekumpulan teks lewat endpoint web Google Translate (tanpa key).
     * baseUrl hanya untuk tes (server lokal); produksi memakai endpoint Google.
     */
    fun translateTexts(
        texts: List<String>,
        target: String,
        baseUrl: String = "https://translate.googleapis.com/translate_a/single",
    ): List<String> {
        val qs = StringBuilder("?client=gtx&sl=auto&tl=")
            .append(enc(target)).append("&dt=t")
        for (t in texts) qs.append("&q=").append(enc(t))
        val conn = URL(baseUrl + qs.toString()).openConnection() as HttpURLConnection
        conn.connectTimeout = 30000
        conn.readTimeout = 30000
        try {
            if (conn.responseCode !in 200..299) throw TranslateException.badResponse()
            val body = conn.inputStream.bufferedReader(Charsets.UTF_8).readText()
            return parseResponse(body, texts.size)
        } finally {
            conn.disconnect()
        }
    }

    /** Parse respons endpoint; lempar BadResponse bila bentuk/jumlah tidak cocok. */
    fun parseResponse(body: String, expected: Int): List<String> {
        try {
            val root = JSONArray(body)
            if (root.length() == 0) throw TranslateException.badResponse()
            val first = root.getJSONArray(0)
            if (first.length() == 0) throw TranslateException.badResponse()
            val out = mutableListOf<String>()
            for (i in 0 until first.length()) {
                val element = first.getJSONArray(i)
                if (element.length() == 0) throw TranslateException.badResponse()
                val head = element.get(0)
                when (head) {
                    is String -> out.add(head)
                    is JSONArray -> {
                        // Grup pasangan: elemen ITU SENDIRI daftar pasangan —
                        // gabung semua teks terjemahan di dalamnya.
                        val pieces = StringBuilder()
                        for (j in 0 until element.length()) {
                            val pair = element.getJSONArray(j)
                            if (pair.length() > 0) pieces.append(pair.optString(0))
                        }
                        out.add(pieces.toString())
                    }
                    else -> throw TranslateException.badResponse()
                }
            }
            if (out.size != expected) throw TranslateException.badResponse()
            return out
        } catch (e: TranslateException) {
            throw e
        } catch (e: Exception) {
            throw TranslateException.badResponse()
        }
    }

    /** Alur lengkap dari hasil eval CollectScript (JSON array) ke daftar terjemahan aman. */
    fun translateCollected(
        collectJson: String,
        target: String,
        translateFn: (List<String>, String) -> List<String> = ::translateTexts,
    ): List<String> {
        val arr = JSONArray(collectJson)
        if (arr.length() == 0) throw TranslateException.noText()
        val capped = (0 until minOf(arr.length(), MAX_TEXTS)).map { arr.getString(it) }
        val translated = mutableListOf<String>()
        var i = 0
        while (i < capped.size) {
            translated.addAll(translateFn(capped.subList(i, minOf(i + CHUNK_SIZE, capped.size)), target))
            i += CHUNK_SIZE
        }
        return capped.mapIndexed { idx, orig ->
            val t = translated[idx]
            if (t.isEmpty()) orig else t
        }
    }

    private fun enc(s: String): String =
        URLEncoder.encode(s, "UTF-8").replace("+", "%20")
}
