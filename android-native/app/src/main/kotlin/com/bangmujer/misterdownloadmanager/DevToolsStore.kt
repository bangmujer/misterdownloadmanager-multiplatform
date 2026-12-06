package com.bangmujer.misterdownloadmanager

import org.json.JSONArray
import org.json.JSONObject

/** Entri network DevTools (port iOS DevNetworkEntry). */
data class DevNetworkEntry(
    val timeMs: Long,
    val method: String,
    val url: String,
    val status: Int,
    val durationMs: Long,
    val source: String,
    val requestHeaders: Map<String, String>,
    val requestBody: String,
    val responseHeaders: Map<String, String>,
    val responseBody: String,
    val mimeType: String
)

/** Elemen hasil tap-to-inspect (port iOS DevElementInfo). */
data class DevElementInfo(
    val tag: String,
    val id: String,
    val classes: String,
    val text: String,
    val html: String,
    val rect: String,
    val style: Map<String, String>
)

/** Entri resource timing (port iOS DevResourceEntry). */
data class DevResourceEntry(val name: String, val type: String, val duration: Long, val size: Long, val start: Long)

/** Dump storage halaman (port iOS fetchStorageDump). */
data class DevStorageDump(val cookie: String, val local: Map<String, String>, val session: Map<String, String>)

/**
 * Store DevTools per tab (port iOS BrowserSession console/network/
 * inspectedElement, Batch C): menerima pesan JSON dari devtools-bridge.js
 * lewat channel MdmDevTools. Console dialirkan ke DevToolsLog (dipakai
 * juga alat agen get_console_logs); network disimpan di sini (cap 100/tab).
 */
object DevToolsStore {
    var onChanged: ((String) -> Unit)? = null

    private val network = mutableMapOf<String, MutableList<DevNetworkEntry>>()
    private val inspected = mutableMapOf<String, DevElementInfo>()
    private val resources = mutableMapOf<String, List<DevResourceEntry>>()
    private val storage = mutableMapOf<String, DevStorageDump>()
    private val pageInfo = mutableMapOf<String, String>()

    /** Terima satu pesan JSON dari bridge ({kind: ...}). */
    fun recordFromJson(tabId: String, json: String) {
        try {
            val root = JSONObject(json)
            when (root.optString("kind", "")) {
                "console" -> {
                    DevToolsLog.record(tabId, root.optString("level", "log"), root.optString("text", ""))
                }
                "network" -> {
                    val entry = DevNetworkEntry(
                        timeMs = System.currentTimeMillis(),
                        method = root.optString("method", "GET"),
                        url = root.optString("url", ""),
                        status = root.optInt("status", 0),
                        durationMs = root.optLong("duration", 0),
                        source = "fetch/xhr",
                        requestHeaders = dictOf(root.optJSONObject("reqHeaders")),
                        requestBody = root.optString("reqBody", ""),
                        responseHeaders = dictOf(root.optJSONObject("resHeaders")),
                        responseBody = root.optString("resBody", ""),
                        mimeType = root.optString("mime", "")
                    )
                    synchronized(network) {
                        val list = network.getOrPut(tabId) { mutableListOf() }
                        list.add(entry)
                        while (list.size > 100) list.removeAt(0)
                    }
                }
                "inspect" -> {
                    val el = DevElementInfo(
                        tag = root.optString("tag", ""),
                        id = root.optString("id", ""),
                        classes = root.optString("classes", ""),
                        text = root.optString("text", ""),
                        html = root.optString("html", ""),
                        rect = root.optString("rect", ""),
                        style = dictOf(root.optJSONObject("style"))
                    )
                    synchronized(inspected) { inspected[tabId] = el }
                }
                else -> return
            }
            onChanged?.invoke(tabId)
        } catch (_: Exception) {
            // Pesan rusak — abaikan.
        }
    }

    fun network(tabId: String): List<DevNetworkEntry> =
        synchronized(network) { network[tabId]?.toList() ?: emptyList() }

    fun inspected(tabId: String): DevElementInfo? =
        synchronized(inspected) { inspected[tabId] }

    fun setResources(tabId: String, entries: List<DevResourceEntry>) {
        synchronized(resources) { resources[tabId] = entries }
        onChanged?.invoke(tabId)
    }

    fun resources(tabId: String): List<DevResourceEntry> =
        synchronized(resources) { resources[tabId] ?: emptyList() }

    fun setStorage(tabId: String, dump: DevStorageDump) {
        synchronized(storage) { storage[tabId] = dump }
        onChanged?.invoke(tabId)
    }

    fun storage(tabId: String): DevStorageDump? =
        synchronized(storage) { storage[tabId] }

    fun setPageInfo(tabId: String, json: String) {
        synchronized(pageInfo) { pageInfo[tabId] = json }
        onChanged?.invoke(tabId)
    }

    fun pageInfo(tabId: String): String? =
        synchronized(pageInfo) { pageInfo[tabId] }

    fun clearTab(tabId: String) {
        synchronized(network) { network.remove(tabId) }
        synchronized(inspected) { inspected.remove(tabId) }
        synchronized(resources) { resources.remove(tabId) }
        synchronized(storage) { storage.remove(tabId) }
        synchronized(pageInfo) { pageInfo.remove(tabId) }
        DevToolsLog.clear(tabId)
        onChanged?.invoke(tabId)
    }

    private fun dictOf(o: JSONObject?): Map<String, String> {
        val map = mutableMapOf<String, String>()
        if (o == null) return map
        val keys = o.keys()
        while (keys.hasNext()) {
            val k = keys.next()
            map[k] = o.optString(k, "")
        }
        return map
    }

    /** Parse hasil devtools-resources.js (JSON array) jadi entri. */
    fun parseResources(json: String): List<DevResourceEntry> {
        return try {
            val arr = JSONArray(json)
            val list = mutableListOf<DevResourceEntry>()
            for (i in 0 until arr.length()) {
                val o = arr.optJSONObject(i) ?: continue
                list.add(DevResourceEntry(
                    o.optString("name", ""), o.optString("type", ""),
                    o.optLong("duration", 0), o.optLong("size", 0), o.optLong("start", 0)))
            }
            list
        } catch (_: Exception) {
            emptyList()
        }
    }

    /** Parse hasil devtools-storage.js ({cookie, local, session}) jadi dump. */
    fun parseStorage(json: String): DevStorageDump {
        return try {
            val root = JSONObject(json)
            DevStorageDump(
                root.optString("cookie", ""),
                dictOf(root.optJSONObject("local")),
                dictOf(root.optJSONObject("session")))
        } catch (_: Exception) {
            DevStorageDump("", emptyMap(), emptyMap())
        }
    }
}
