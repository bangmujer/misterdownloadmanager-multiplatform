package com.bangmujer.misterdownloadmanager

import android.content.Context
import org.json.JSONObject

/**
 * Zoom per situs (port iOS BrowserSession.siteZoom + zoomScale(for:) +
 * applyZoom + installPinchZoom, v0.7.0 Batch A). Mirror dari
 * native/src/Mdm.Core/SiteZoom.cs — perilaku harus sama.
 */
object SiteZoom {
    const val MIN = 0.5
    const val MAX = 2.0
    const val STEP = 0.1
    const val SCRIPT_FILE = "pinch-zoom.js"

    /** Host bersih untuk kunci map (huruf kecil, tanpa www., tanpa titik akhir). */
    fun cleanHost(host: String?): String {
        var h = (host ?: "").trim().lowercase()
        if (h.startsWith("www.")) h = h.substring(4)
        return h.trimEnd('.')
    }

    /** Skala zoom untuk host: entri persis menang, lalu subdomain, default 1.0. */
    fun zoomScaleFor(host: String?, map: Map<String, Double>): Double {
        val clean = cleanHost(host)
        if (clean.isEmpty()) return 1.0
        map[clean]?.let { return it }
        val bare = if (clean.startsWith("www.")) clean.substring(4) else clean
        for ((key, scale) in map) {
            var b = cleanHost(key)
            if (b.startsWith("www.")) b = b.substring(4)
            if (bare == b || bare.endsWith(".$b")) return scale
        }
        return 1.0
    }

    /** Geser zoom sebesar delta (langkah 0.1, dijepit 50%..200%). */
    fun adjust(current: Double, delta: Double): Double {
        val v = (current + delta).coerceIn(MIN, MAX)
        return Math.round(v * 10) / 10.0
    }

    /** JS penerapan zoom: 1.0 = bersihkan properti (kembali 100%). */
    fun applyZoomScript(scale: Double): String =
        if (scale == 1.0) "if(document.body){document.body.style.zoom='';}"
        else "if(document.body){document.body.style.zoom='$scale';}"

    /** Skrip perbaikan viewport pinch-zoom (assets pinch-zoom.js, port iOS). */
    fun pinchZoomScript(context: Context): String {
        return try {
            context.assets.open(SCRIPT_FILE).bufferedReader().use { it.readText() }
        } catch (e: Exception) { "" }
    }

    fun mapFromJson(json: String): MutableMap<String, Double> {
        val map = mutableMapOf<String, Double>()
        try {
            val obj = JSONObject(json)
            val keys = obj.keys()
            while (keys.hasNext()) {
                val k = keys.next()
                map[k] = obj.optDouble(k, 1.0)
            }
        } catch (e: Exception) { }
        return map
    }

    fun mapToJson(map: Map<String, Double>): String {
        val obj = JSONObject()
        for ((k, v) in map) obj.put(k, v)
        return obj.toString()
    }
}
