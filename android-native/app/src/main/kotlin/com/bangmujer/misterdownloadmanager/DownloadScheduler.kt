package com.bangmujer.misterdownloadmanager

/**
 * Jendela jadwal unduhan (port iOS: scheduler window; padanan C# DownloadScheduler).
 * Unduhan baru hanya mulai di dalam jendela; di luar jendela antrean menunggu.
 * Jendela boleh melewati tengah malam (mis. 22:00–06:00).
 */
data class DownloadScheduler(
    var enabled: Boolean = false,
    /** Jam mulai jendela "HH:mm" waktu lokal. */
    var start: String = "22:00",
    /** Jam selesai jendela "HH:mm" waktu lokal. */
    var end: String = "06:00"
) {
    fun isWithinWindow(nowMillis: Long = System.currentTimeMillis()): Boolean {
        if (!enabled) return true
        val cal = java.util.Calendar.getInstance()
        cal.timeInMillis = nowMillis
        val minutes = cal.get(java.util.Calendar.HOUR_OF_DAY) * 60 + cal.get(java.util.Calendar.MINUTE)
        val s = parseMinutes(start) ?: 22 * 60
        val e = parseMinutes(end) ?: 6 * 60
        return if (s <= e) minutes in s until e else minutes >= s || minutes < e
    }

    companion object {
        fun parseMinutes(hhmm: String): Int? {
            val parts = hhmm.split(":")
            if (parts.size != 2) return null
            val h = parts[0].toIntOrNull() ?: return null
            val m = parts[1].toIntOrNull() ?: return null
            if (h !in 0..23 || m !in 0..59) return null
            return h * 60 + m
        }
    }
}
