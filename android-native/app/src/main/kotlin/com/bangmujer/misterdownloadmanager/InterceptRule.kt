package com.bangmujer.misterdownloadmanager

import org.json.JSONArray
import org.json.JSONObject
import java.io.File

/** Mode aturan intercept (port iOS InterceptMode). */
enum class InterceptMode { INTERCEPT, BREAKPOINT }

/** Aksi aturan intercept (port iOS InterceptAction). */
enum class InterceptAction { BLOCK, REPLACE_URL, SET_HEADER, REPLACE_BODY, REPLACE_RESPONSE }

/** Satu aturan intercept / breakpoint (port iOS InterceptRule, v1.0.98): `match` = substring URL. */
data class InterceptRule(
    val id: String = java.util.UUID.randomUUID().toString().replace("-", "").take(8),
    var name: String = "",
    var match: String = "",
    var mode: InterceptMode = InterceptMode.INTERCEPT,
    var action: InterceptAction = InterceptAction.BLOCK,
    var value: String = "",
    var header: String = "",
    var enabled: Boolean = true
) {
    val modeLabel: String get() = if (mode == InterceptMode.INTERCEPT) "Intercept" else "Breakpoint"

    val actionLabel: String get() = when (action) {
        InterceptAction.BLOCK -> "Blokir request"
        InterceptAction.REPLACE_URL -> "Ganti URL"
        InterceptAction.SET_HEADER -> "Set header"
        InterceptAction.REPLACE_BODY -> "Ganti body"
        InterceptAction.REPLACE_RESPONSE -> "Ganti respons"
    }

    /** JSON untuk intercept.js: mode/action sebagai string lowercase ala iOS. */
    fun toJsObject(): JSONObject {
        val o = JSONObject()
        o.put("id", id)
        o.put("name", name)
        o.put("match", match)
        o.put("mode", if (mode == InterceptMode.INTERCEPT) "intercept" else "breakpoint")
        o.put("action", when (action) {
            InterceptAction.BLOCK -> "block"
            InterceptAction.REPLACE_URL -> "replaceURL"
            InterceptAction.SET_HEADER -> "setHeader"
            InterceptAction.REPLACE_BODY -> "replaceBody"
            InterceptAction.REPLACE_RESPONSE -> "replaceResponse"
        })
        o.put("value", value)
        o.put("header", header)
        o.put("enabled", enabled)
        return o
    }

    companion object {
        fun fromJsObject(o: JSONObject): InterceptRule? {
            return try {
                InterceptRule(
                    id = o.optString("id", "").ifEmpty { java.util.UUID.randomUUID().toString().replace("-", "").take(8) },
                    name = o.optString("name", ""),
                    match = o.optString("match", ""),
                    mode = if (o.optString("mode", "") == "breakpoint") InterceptMode.BREAKPOINT else InterceptMode.INTERCEPT,
                    action = when (o.optString("action", "")) {
                        "replaceURL" -> InterceptAction.REPLACE_URL
                        "setHeader" -> InterceptAction.SET_HEADER
                        "replaceBody" -> InterceptAction.REPLACE_BODY
                        "replaceResponse" -> InterceptAction.REPLACE_RESPONSE
                        else -> InterceptAction.BLOCK
                    },
                    value = o.optString("value", ""),
                    header = o.optString("header", ""),
                    enabled = o.optBoolean("enabled", true)
                )
            } catch (_: Exception) {
                null
            }
        }
    }
}

/**
 * Store aturan intercept (port iOS loadInterceptRules/saveInterceptRules):
 * file mdm-intercept-rules.json di filesDir. Aturan di-push ke halaman
 * aktif lewat buildPushScript() setelah tiap navigasi.
 */
class InterceptRuleStore(private val filesDir: File) {
    val rules = mutableListOf<InterceptRule>()
    var enabled: Boolean = true

    private fun file() = File(filesDir, "mdm-intercept-rules.json")

    fun load() {
        rules.clear()
        try {
            val f = file()
            if (!f.exists()) return
            val arr = JSONArray(f.readText())
            for (i in 0 until arr.length()) {
                val rule = InterceptRule.fromJsObject(arr.optJSONObject(i) ?: continue)
                if (rule != null) rules.add(rule)
            }
        } catch (_: Exception) { }
    }

    fun save() {
        try {
            val arr = JSONArray()
            for (r in rules) arr.put(r.toJsObject())
            file().writeText(arr.toString())
        } catch (_: Exception) { }
    }

    /** Skrip push aturan ke halaman (port iOS applyInterceptRules). */
    fun buildPushScript(): String {
        val arr = JSONArray()
        for (r in rules) arr.put(r.toJsObject())
        return "window.__mdmInterceptRules = $arr; window.__mdmInterceptOn = ${if (enabled) "true" else "false"};"
    }

    companion object {
        /** Skrip resolve breakpoint (port iOS resolveBreakpoint): action "continue" | "cancel". */
        fun buildResolveScript(bpId: String, action: String, newUrl: String?, newHeaders: Map<String, String>?, newBody: String?): String {
            val args = JSONArray()
            args.put(bpId)
            args.put(action)
            args.put(if (newUrl == null) JSONObject.NULL else newUrl)
            if (newHeaders == null) {
                args.put(JSONObject.NULL)
            } else {
                val o = JSONObject()
                for ((k, v) in newHeaders) o.put(k, v)
                args.put(o)
            }
            args.put(if (newBody == null) JSONObject.NULL else newBody)
            return "if (window.__mdmBreakpointResolve) window.__mdmBreakpointResolve.apply(null, $args);"
        }
    }
}
