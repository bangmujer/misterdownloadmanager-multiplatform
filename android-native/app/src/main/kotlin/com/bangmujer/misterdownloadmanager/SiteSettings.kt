package com.bangmujer.misterdownloadmanager

/** Mode User-Agent untuk satu situs (port iOS: per-site UA / desktop mode; padanan C# SiteUserAgent). */
enum class SiteUserAgent { DEFAULT, MOBILE, DESKTOP, CUSTOM }

/**
 * Pengaturan per situs (port iOS: per-site settings — UA, desktop mode, gambar, JS).
 * Disimpan per host di settings; "Reset" menghapus entri host itu.
 */
data class SiteSetting(
    var userAgent: SiteUserAgent = SiteUserAgent.DEFAULT,
    var customUserAgent: String = "",
    var imagesEnabled: Boolean = true,
    var javaScriptEnabled: Boolean = true
) {
    /** Mode desktop = UA desktop (aturan iOS: desktop mode via UA). */
    val desktopMode: Boolean get() = userAgent == SiteUserAgent.DESKTOP

    /** UA efektif untuk host ini (null = pakai bawaan browser). */
    fun effectiveUserAgent(defaultUa: String, mobileUa: String, desktopUa: String): String? = when (userAgent) {
        SiteUserAgent.MOBILE -> mobileUa
        SiteUserAgent.DESKTOP -> desktopUa
        SiteUserAgent.CUSTOM -> customUserAgent.trim().ifEmpty { null }
        else -> null
    }
}

/** Penyimpanan pengaturan per situs (host → setting), murni fungsi. */
object SiteSettingsStore {
    fun getForHost(store: Map<String, SiteSetting>, host: String?): SiteSetting {
        if (host.isNullOrBlank()) return SiteSetting()
        return store[host.trim().lowercase()] ?: SiteSetting()
    }

    fun setForHost(store: MutableMap<String, SiteSetting>, host: String, setting: SiteSetting) {
        store[host.trim().lowercase()] = setting
    }

    fun resetForHost(store: MutableMap<String, SiteSetting>, host: String): Boolean =
        store.remove(host.trim().lowercase()) != null

    fun hostOf(url: String?): String? {
        if (url.isNullOrBlank()) return null
        return runCatching { java.net.URI(url).host }.getOrNull()
    }
}
