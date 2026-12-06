package com.bangmujer.misterdownloadmanager

/** Grup tab browser (port iOS: tab groups — nama + warna; padanan C# TabGroup). */
data class TabGroup(
    val id: String = java.util.UUID.randomUUID().toString().replace("-", ""),
    var name: String = "Grup",
    /** Warna grup (hex, mis. "#0078D4"). */
    var color: String = "#0078D4"
)

/** Warna bawaan grup (palet iOS: biru, hijau, oranye, merah, ungu, pink). */
object TabGroupColors {
    val PALETTE = listOf("#0078D4", "#107C10", "#D83B01", "#E81123", "#5C2D91", "#B4009E", "#008575", "#986F0B")
}
