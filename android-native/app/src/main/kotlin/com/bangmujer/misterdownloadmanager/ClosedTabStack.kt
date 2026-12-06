package com.bangmujer.misterdownloadmanager

/**
 * Tumpukan tab browser yang baru ditutup (paritas iOS v1.1.20 Fase 9,
 * Cmd+Shift+T): 10 terakhir yang punya URL asli; tab start-page
 * (URL kosong) tidak pernah dicatat. Di Android belum ada tab
 * inkognito — saat ada, jangan catat tab itu juga (seperti iOS).
 * UI-agnostik: BrowserFragment memanggil record saat menutup tab dan
 * reopen saat menu "Buka tab yang ditutup" dipilih.
 */
class ClosedTabStack {

    data class ClosedTab(
        val title: String,
        val url: String,
        val closedAt: Long = System.currentTimeMillis()
    )

    companion object {
        const val MAX_KEPT = 10
    }

    private val items = mutableListOf<ClosedTab>()

    val count: Int get() = items.size
    val all: List<ClosedTab> get() = items.toList()

    /** Catat tab yang ditutup. Abaikan URL kosong (start page). */
    fun record(title: String, url: String) {
        if (url.isBlank()) return
        items.add(ClosedTab(title, url))
        if (items.size > MAX_KEPT) items.subList(0, items.size - MAX_KEPT).clear()
    }

    /** Ambil tab yang paling baru ditutup (LIFO). Null bila kosong. */
    fun reopen(): ClosedTab? =
        if (items.isEmpty()) null else items.removeAt(items.size - 1)

    fun clear() = items.clear()
}
