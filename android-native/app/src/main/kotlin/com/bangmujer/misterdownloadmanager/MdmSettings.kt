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
}
