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
}
