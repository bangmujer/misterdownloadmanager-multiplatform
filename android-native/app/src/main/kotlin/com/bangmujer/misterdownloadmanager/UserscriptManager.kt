package com.bangmujer.misterdownloadmanager

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/**
 * Manajer userscript (slice 5): saklar script bawaan (11 file
 * shared-js yang diinjeksi) + script kustom (impor file .js, saklar
 * per script, hapus). Port UserscriptManager Dart.
 */
data class CustomUserscript(val id: String, val name: String, val source: String, var enabled: Boolean) {
    fun toJson(): JSONObject {
        val o = JSONObject()
        o.put("id", id)
        o.put("name", name)
        o.put("source", source)
        o.put("enabled", enabled)
        return o
    }

    companion object {
        fun fromJson(o: JSONObject): CustomUserscript = CustomUserscript(
            id = o.optString("id", System.currentTimeMillis().toString()),
            name = o.optString("name", "script"),
            source = o.optString("source", ""),
            enabled = o.optBoolean("enabled", true)
        )
    }
}

class UserscriptManager(private val context: Context) {
    companion object {
        // Urutan = urutan injeksi di MdmJsBridge / Mdm.Core BrowserScripts.
        val builtinIds = listOf(
            "lift",
            "gallery-unlock",
            "media-detector",
            "adblock",
            "timer-bypass",
            "terabox-cleanup",
            "terabox-share-button",
            "terabox-stream",
            "generic-stream",
            "forensic-recorder",
            "collect-offline-page"
        )
    }

    private val file: File get() = File(context.filesDir, "mdm_userscripts.json")
    private val settings = MdmSettings(context)

    var customScripts: MutableList<CustomUserscript> = mutableListOf()
        private set

    fun load() {
        customScripts = try {
            if (!file.exists()) return
            val arr = JSONArray(file.readText())
            val list = mutableListOf<CustomUserscript>()
            for (i in 0 until arr.length()) list.add(CustomUserscript.fromJson(arr.getJSONObject(i)))
            list
        } catch (e: Exception) {
            mutableListOf()
        }
    }

    fun save() {
        try {
            val arr = JSONArray()
            for (s in customScripts) arr.put(s.toJson())
            file.writeText(arr.toString())
        } catch (e: Exception) { }
    }

    fun import(file: File): CustomUserscript {
        val script = CustomUserscript(
            id = System.currentTimeMillis().toString(),
            name = file.name,
            source = file.readText(),
            enabled = true
        )
        customScripts.add(script)
        save()
        return script
    }

    fun setCustomEnabled(id: String, enabled: Boolean) {
        customScripts.find { it.id == id }?.enabled = enabled
        save()
    }

    fun deleteCustom(id: String) {
        customScripts.removeAll { it.id == id }
        save()
    }

    fun isBuiltinEnabled(id: String): Boolean = settings.isBuiltinEnabled(id)

    fun setBuiltinEnabled(id: String, enabled: Boolean) = settings.setBuiltinEnabled(id, enabled)

    /** File bawaan yang aktif (untuk buildInjectionScript). */
    fun enabledBuiltinFiles(): Set<String> =
        builtinIds.filter { isBuiltinEnabled(it) }.map { "$it.js" }.toSet()

    fun enabledCustomSources(): List<String> =
        customScripts.filter { it.enabled }.map { it.source }
}
