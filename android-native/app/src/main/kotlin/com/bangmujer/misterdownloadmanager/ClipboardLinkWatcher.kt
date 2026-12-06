package com.bangmujer.misterdownloadmanager

/**
 * Deteksi link dari clipboard (port iOS: clipboard link detection — setiap link ditawarkan SEKALI;
 * padanan C# ClipboardLinkWatcher). Platform menyuntikkan cara baca clipboard lewat
 * [readClipboard]; logika ekstrak + sekali-tawar di sini supaya bisa diuji tanpa UI.
 */
class ClipboardLinkWatcher(
    private val readClipboard: () -> String?,
    offeredBefore: Collection<String> = emptyList()
) {
    private val offered = offeredBefore.toMutableSet()
    private var lastSeen = ""

    /** Link yang sudah pernah ditawarkan (untuk disimpan ke settings). */
    val offeredLinks: Set<String> get() = offered

    var onLinkDetected: ((String) -> Unit)? = null

    /** Satu putaran cek (dipanggil timer ~2 detik). Kembalikan link baru yang ditawarkan, atau null. */
    fun poll(): String? {
        val text = runCatching { readClipboard() }.getOrNull()
        if (text.isNullOrBlank() || text == lastSeen) return null
        lastSeen = text
        for (url in extractUrls(text)) {
            if (url in offered) continue
            offered.add(url)
            if (offered.size > 500) {
                val keep = offered.take(400)
                offered.clear()
                offered.addAll(keep)
            }
            onLinkDetected?.invoke(url)
            return url
        }
        return null
    }

    companion object {
        private val URL_REGEX = Regex("https?://[^\\s\"'<>]+", RegexOption.IGNORE_CASE)

        fun extractUrls(text: String): List<String> =
            URL_REGEX.findAll(text).map { it.value.trimEnd('.', ',', ')', ']', '!', '?') }.toList()
    }
}
