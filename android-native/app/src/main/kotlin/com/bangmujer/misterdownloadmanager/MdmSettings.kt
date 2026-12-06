package com.bangmujer.misterdownloadmanager

import android.content.Context

/**
 * Pengaturan minimal (slice 3): cookie Terabox (ndus), instance Cobalt,
 * dan API key layanan debrid. Disimpan di SharedPreferences — API key
 * tidak pernah dikirim ke mana pun selain API layanan itu sendiri.
 * UI pengaturannya ada di tab Unduhan (tombol Pengaturan) sampai slice 5
 * membangun halaman Tools yang lengkap.
 */
class MdmSettings(context: Context) {
    private val prefs = context.getSharedPreferences("mdm_settings", Context.MODE_PRIVATE)

    var teraboxNdus: String?
        get() = prefs.getString("terabox_ndus", null)
        set(v) = prefs.edit().putString("terabox_ndus", v).apply()

    var cobaltInstance: String
        get() = prefs.getString("cobalt_instance", "api.cobalt.tools") ?: "api.cobalt.tools"
        set(v) = prefs.edit().putString("cobalt_instance", v).apply()

    fun debridKey(service: DebridService): String? =
        prefs.getString("debrid_${service.name}", null)

    fun setDebridKey(service: DebridService, key: String?) =
        prefs.edit().putString("debrid_${service.name}", key).apply()

    var connections: Int
        get() = prefs.getInt("connections", 32)
        set(v) = prefs.edit().putInt("connections", v).apply()

    var aiBaseUrl: String
        get() = prefs.getString("ai_base_url", "https://api.openai.com/v1") ?: "https://api.openai.com/v1"
        set(v) = prefs.edit().putString("ai_base_url", v).apply()

    var aiModel: String
        get() = prefs.getString("ai_model", "gpt-4o-mini") ?: "gpt-4o-mini"
        set(v) = prefs.edit().putString("ai_model", v).apply()

    fun isBuiltinEnabled(id: String): Boolean =
        prefs.getBoolean("builtin_$id", true)

    fun setBuiltinEnabled(id: String, enabled: Boolean) =
        prefs.edit().putBoolean("builtin_$id", enabled).apply()

    /** Jadwal unduhan (v0.6.0, port iOS): aktif + jam mulai/selesai "HH:mm" waktu lokal. */
    var schedulerEnabled: Boolean
        get() = prefs.getBoolean("scheduler_enabled", false)
        set(v) = prefs.edit().putBoolean("scheduler_enabled", v).apply()

    var schedulerStart: String
        get() = prefs.getString("scheduler_start", "22:00") ?: "22:00"
        set(v) = prefs.edit().putString("scheduler_start", v).apply()

    var schedulerEnd: String
        get() = prefs.getString("scheduler_end", "06:00") ?: "06:00"
        set(v) = prefs.edit().putString("scheduler_end", v).apply()

    /** Link clipboard yang sudah pernah ditawarkan (v0.6.0 — masing-masing sekali saja). */
    var clipboardOfferedLinks: Set<String>
        get() = prefs.getStringSet("clipboard_offered", emptySet()) ?: emptySet()
        set(v) = prefs.edit().putStringSet("clipboard_offered", v).apply()

    /** Bahasa target terjemah halaman (v0.6.0, port iOS; default Indonesia). */
    var translateTargetLang: String
        get() = prefs.getString("translate_target_lang", "id") ?: "id"
        set(v) = prefs.edit().putString("translate_target_lang", v).apply()

    /** Mode agen AI (v0.6.0, port iOS; default mati). */
    var aiAgentEnabled: Boolean
        get() = prefs.getBoolean("ai_agent_enabled", false)
        set(v) = prefs.edit().putBoolean("ai_agent_enabled", v).apply()

    /** Grup tab browser (v0.6.0, port iOS) — JSON tersimpan sebagai string. */
    var tabGroupsJson: String
        get() = prefs.getString("tab_groups", "[]") ?: "[]"
        set(v) = prefs.edit().putString("tab_groups", v).apply()

    /** Penugasan tabId → groupId (v0.6.0) — JSON tersimpan sebagai string. */
    var tabGroupAssignmentsJson: String
        get() = prefs.getString("tab_group_assignments", "{}") ?: "{}"
        set(v) = prefs.edit().putString("tab_group_assignments", v).apply()

    /** Pengaturan per situs (v0.6.0, port iOS): host → setting — JSON tersimpan sebagai string. */
    var siteSettingsJson: String
        get() = prefs.getString("site_settings", "{}") ?: "{}"
        set(v) = prefs.edit().putString("site_settings", v).apply()

    /** Mesin pencari halaman awal (v0.7.0, port iOS SearchEngine; default Google). */
    var searchEngine: String
        get() = prefs.getString("search_engine", "Google") ?: "Google"
        set(v) = prefs.edit().putString("search_engine", v).apply()

    /** Zoom per situs (v0.7.0, port iOS siteZoom): host → skala — JSON tersimpan sebagai string. */
    var siteZoomJson: String
        get() = prefs.getString("site_zoom", "{}") ?: "{}"
        set(v) = prefs.edit().putString("site_zoom", v).apply()

    /** Bookmark / favorit halaman awal (v0.7.0, port iOS) — JSON tersimpan sebagai string. */
    var bookmarksJson: String
        get() = prefs.getString("bookmarks", "[]") ?: "[]"
        set(v) = prefs.edit().putString("bookmarks", v).apply()

    /** Seksi halaman awal + visibilitasnya (v0.7.0, port iOS) — JSON tersimpan sebagai string. */
    var startPageSectionsJson: String
        get() = prefs.getString("start_page_sections", "[]") ?: "[]"
        set(v) = prefs.edit().putString("start_page_sections", v).apply()

    /**
     * Proxy + DNS kustom (v0.7.0 Batch C, port iOS Models.swift).
     * WebView Android TIDAK bisa memakai proxy per aplikasi — pengaturan
     * ini tersimpan untuk dokumentasi + dipakai klien HTTP internal
     * (mis. ApiTester) bila diaktifkan; proxy browsing pakai proxy
     * sistem di Pengaturan WiFi. DNS kustom hanya tersimpan.
     */
    var proxyEnabled: Boolean
        get() = prefs.getBoolean("proxy_enabled", false)
        set(v) = prefs.edit().putBoolean("proxy_enabled", v).apply()

    var proxyHost: String
        get() = prefs.getString("proxy_host", "") ?: ""
        set(v) = prefs.edit().putString("proxy_host", v).apply()

    var proxyPort: Int
        get() = prefs.getInt("proxy_port", 8080)
        set(v) = prefs.edit().putInt("proxy_port", v).apply()

    /** "HTTP" atau "SOCKS5". */
    var proxyType: String
        get() = prefs.getString("proxy_type", "HTTP") ?: "HTTP"
        set(v) = prefs.edit().putString("proxy_type", v).apply()

    var customDns: String
        get() = prefs.getString("custom_dns", "") ?: ""
        set(v) = prefs.edit().putString("custom_dns", v).apply()

    /**
     * Ekspor semua pengaturan ke JSON (Batch E v0.7.0, backup).
     * Rahasia (ndus + kunci debrid) ikut di sini — pemanggil backup
     * WAJIB menghapusnya sebelum dimasukkan ke tar (masuk vault).
     */
    fun toJson(): org.json.JSONObject {
        val o = org.json.JSONObject()
        o.put("teraboxNdus", teraboxNdus)
        o.put("cobaltInstance", cobaltInstance)
        val debrid = org.json.JSONObject()
        for (service in DebridService.values()) {
            debridKey(service)?.let { debrid.put(service.name, it) }
        }
        o.put("debridKeys", debrid)
        o.put("connections", connections)
        o.put("aiBaseUrl", aiBaseUrl)
        o.put("aiModel", aiModel)
        val builtin = org.json.JSONObject()
        for (id in UserscriptManager.builtinIds) builtin.put(id, isBuiltinEnabled(id))
        o.put("builtinScripts", builtin)
        o.put("schedulerEnabled", schedulerEnabled)
        o.put("schedulerStart", schedulerStart)
        o.put("schedulerEnd", schedulerEnd)
        o.put("clipboardOfferedLinks", org.json.JSONArray(clipboardOfferedLinks.toList()))
        o.put("translateTargetLang", translateTargetLang)
        o.put("aiAgentEnabled", aiAgentEnabled)
        o.put("tabGroupsJson", tabGroupsJson)
        o.put("tabGroupAssignmentsJson", tabGroupAssignmentsJson)
        o.put("siteSettingsJson", siteSettingsJson)
        o.put("searchEngine", searchEngine)
        o.put("siteZoomJson", siteZoomJson)
        o.put("bookmarksJson", bookmarksJson)
        o.put("startPageSectionsJson", startPageSectionsJson)
        o.put("proxyEnabled", proxyEnabled)
        o.put("proxyHost", proxyHost)
        o.put("proxyPort", proxyPort)
        o.put("proxyType", proxyType)
        o.put("customDns", customDns)
        return o
    }

    /**
     * Terapkan JSON hasil backup. Hanya field yang ADA di JSON yang
     * diubah — settings backup tidak membawa rahasia (sudah dibersihkan),
     * jadi ndus/debrid yang sudah ada tidak ikut terhapus; rahasia
     * dipulihkan dari vault sesudah ini.
     */
    fun applyJson(o: org.json.JSONObject) {
        if (o.has("teraboxNdus") && !o.isNull("teraboxNdus")) teraboxNdus = o.optString("teraboxNdus")
        if (o.has("cobaltInstance")) cobaltInstance = o.optString("cobaltInstance")
        o.optJSONObject("debridKeys")?.let { d ->
            val keys = d.keys()
            while (keys.hasNext()) {
                val k = keys.next()
                try {
                    setDebridKey(DebridService.valueOf(k), d.optString(k))
                } catch (e: IllegalArgumentException) {
                }
            }
        }
        if (o.has("connections")) connections = o.optInt("connections")
        if (o.has("aiBaseUrl")) aiBaseUrl = o.optString("aiBaseUrl")
        if (o.has("aiModel")) aiModel = o.optString("aiModel")
        o.optJSONObject("builtinScripts")?.let { b ->
            val keys = b.keys()
            while (keys.hasNext()) {
                val k = keys.next()
                setBuiltinEnabled(k, b.optBoolean(k))
            }
        }
        if (o.has("schedulerEnabled")) schedulerEnabled = o.optBoolean("schedulerEnabled")
        if (o.has("schedulerStart")) schedulerStart = o.optString("schedulerStart")
        if (o.has("schedulerEnd")) schedulerEnd = o.optString("schedulerEnd")
        o.optJSONArray("clipboardOfferedLinks")?.let { arr ->
            val set = mutableSetOf<String>()
            for (i in 0 until arr.length()) set.add(arr.optString(i))
            clipboardOfferedLinks = set
        }
        if (o.has("translateTargetLang")) translateTargetLang = o.optString("translateTargetLang")
        if (o.has("aiAgentEnabled")) aiAgentEnabled = o.optBoolean("aiAgentEnabled")
        if (o.has("tabGroupsJson")) tabGroupsJson = o.optString("tabGroupsJson")
        if (o.has("tabGroupAssignmentsJson")) tabGroupAssignmentsJson = o.optString("tabGroupAssignmentsJson")
        if (o.has("siteSettingsJson")) siteSettingsJson = o.optString("siteSettingsJson")
        if (o.has("searchEngine")) searchEngine = o.optString("searchEngine")
        if (o.has("siteZoomJson")) siteZoomJson = o.optString("siteZoomJson")
        if (o.has("bookmarksJson")) bookmarksJson = o.optString("bookmarksJson")
        if (o.has("startPageSectionsJson")) startPageSectionsJson = o.optString("startPageSectionsJson")
        if (o.has("proxyEnabled")) proxyEnabled = o.optBoolean("proxyEnabled")
        if (o.has("proxyHost")) proxyHost = o.optString("proxyHost")
        if (o.has("proxyPort")) proxyPort = o.optInt("proxyPort")
        if (o.has("proxyType")) proxyType = o.optString("proxyType")
        if (o.has("customDns")) customDns = o.optString("customDns")
    }
}
