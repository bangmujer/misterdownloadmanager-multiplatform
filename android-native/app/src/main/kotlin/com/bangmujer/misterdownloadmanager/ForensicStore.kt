package com.bangmujer.misterdownloadmanager

import org.json.JSONArray
import org.json.JSONObject
import java.util.regex.Pattern

/**
 * Rekaman forensik (slice 5): store + ekspor + pindai rahasia.
 * Port ForensicStore Dart — sama persis: max 500 event, per-host
 * (ganti host = kosongkan), endpoint API, cURL, HAR 1.2, laporan
 * JSON/HTML, snapshot + diff storage, 7 pola rahasia + masking.
 */
data class ForensicEvent(
    val kind: String,
    val time: Long,
    val url: String,
    val summary: String,
    val detail: JSONObject = JSONObject()
) {
    fun toJson(): JSONObject {
        val o = JSONObject()
        o.put("kind", kind)
        o.put("time", time)
        o.put("url", url)
        o.put("summary", summary)
        o.put("detail", detail)
        return o
    }

    companion object {
        fun fromJson(o: JSONObject): ForensicEvent? {
            return try {
                val kind = o.optString("kind", "")
                val url = o.optString("url", "")
                val t = o.optLong("t", System.currentTimeMillis())
                val detail = JSONObject(o.toString())
                when (kind) {
                    "net" -> {
                        val method = o.optString("method", "GET")
                        val status = o.optInt("status", 0)
                        val ms = o.optLong("ms", 0)
                        ForensicEvent(kind, t, url, "$method $status ($ms ms)", detail)
                    }
                    "ws" -> ForensicEvent(kind, t, url, o.optString("event", "ws"), detail)
                    "jwt" -> {
                        val token = o.optString("token", "")
                        val payload = o.optJSONObject("payload")
                        val sub = payload?.optString("sub", "") ?: ""
                        val exp = payload?.optLong("exp", 0) ?: 0
                        val d = JSONObject()
                        d.put("token", token)
                        if (payload != null) d.put("payload", payload)
                        ForensicEvent(kind, t, url, "JWT sub=$sub exp=$exp", d)
                    }
                    "eme" -> ForensicEvent(kind, t, url, "EME: " + o.optString("keySystem", ""), detail)
                    "crypto" -> ForensicEvent(kind, t, url, "crypto.subtle." + o.optString("op", ""), detail)
                    "m3u8" -> {
                        val keys = o.optJSONArray("keys") ?: JSONArray()
                        val segs = o.optInt("segments", 0)
                        val keyList = (0 until keys.length()).joinToString(", ") { keys.optString(it, "") }
                        ForensicEvent(kind, t, url, "m3u8: $segs segmen, kunci: $keyList", detail)
                    }
                    else -> null
                }
            } catch (e: Exception) {
                null
            }
        }
    }
}

data class SecretHit(val pattern: String, val masked: String, val line: Int)

object SecretScanner {
    private val PATTERNS = listOf(
        "AWS Access Key" to Pattern.compile("AKIA[0-9A-Z]{16}"),
        "GitHub Token" to Pattern.compile("ghp_[A-Za-z0-9]{20,}"),
        "OpenAI Key" to Pattern.compile("sk-[A-Za-z0-9]{20,}"),
        "Slack Token" to Pattern.compile("xox[baprs]-[A-Za-z0-9-]{10,}"),
        "Google API Key" to Pattern.compile("AIza[0-9A-Za-z\\-_]{35}"),
        "Private Key" to Pattern.compile("-----BEGIN [A-Z ]*PRIVATE KEY-----"),
        "api_key / secret" to Pattern.compile("(api[_-]?key|secret)[\"'\\s:=]{1,5}[A-Za-z0-9\\-_]{8,}")
    )

    private fun mask(value: String): String {
        return if (value.length > 8) value.substring(0, 6) + "…" + value.takeLast(2)
        else value.take(2) + "…"
    }

    /** Pindai teks; maks 1 hit per pola per baris (sama seperti Dart). */
    fun scanSecrets(text: String): List<SecretHit> {
        val hits = mutableListOf<SecretHit>()
        val lines = text.split('\n')
        for ((lineNo, line) in lines.withIndex()) {
            for ((name, pattern) in PATTERNS) {
                val m = pattern.matcher(line)
                if (m.find()) {
                    hits.add(SecretHit(name, mask(m.group()), lineNo + 1))
                }
            }
        }
        return hits
    }
}

data class StorageSnapshot(
    val local: Map<String, String>,
    val session: Map<String, String>,
    val cookies: String
) {
    companion object {
        fun fromJson(o: JSONObject): StorageSnapshot {
            val local = mutableMapOf<String, String>()
            val session = mutableMapOf<String, String>()
            val localObj = o.optJSONObject("local")
            if (localObj != null) for (k in localObj.keys()) local[k] = localObj.optString(k, "")
            val sessionObj = o.optJSONObject("session")
            if (sessionObj != null) for (k in sessionObj.keys()) session[k] = sessionObj.optString(k, "")
            return StorageSnapshot(local, session, o.optString("cookies", ""))
        }
    }
}

data class StorageDiff(val added: List<String>, val removed: List<String>, val changed: List<String>) {
    companion object {
        fun diff(a: StorageSnapshot, b: StorageSnapshot): StorageDiff {
            val added = mutableListOf<String>()
            val removed = mutableListOf<String>()
            val changed = mutableListOf<String>()
            for ((key, value) in b.local) {
                if (!a.local.containsKey(key)) added.add("local:$key")
                else if (a.local[key] != value) changed.add("local:$key")
            }
            for ((key, value) in b.session) {
                if (!a.session.containsKey(key)) added.add("session:$key")
                else if (a.session[key] != value) changed.add("session:$key")
            }
            for (key in a.local.keys) if (!b.local.containsKey(key)) removed.add("local:$key")
            for (key in a.session.keys) if (!b.session.containsKey(key)) removed.add("session:$key")
            return StorageDiff(added, removed, changed)
        }
    }
}

object ForensicStore {
    const val MAX_EVENTS = 500
    private val lock = Any()
    private val _events = mutableListOf<ForensicEvent>()
    private var _host: String = ""
    var onChanged: (() -> Unit)? = null

    val host: String get() = _host
    val events: List<ForensicEvent> get() = synchronized(lock) { _events.toList() }
    val netEvents: List<ForensicEvent> get() = events.filter { it.kind == "net" }
    val wsEvents: List<ForensicEvent> get() = events.filter { it.kind == "ws" }
    val jwtEvents: List<ForensicEvent> get() = events.filter { it.kind == "jwt" }
    val emeEvents: List<ForensicEvent> get() = events.filter { it.kind == "eme" }
    val cryptoEvents: List<ForensicEvent> get() = events.filter { it.kind == "crypto" }
    val m3u8Events: List<ForensicEvent> get() = events.filter { it.kind == "m3u8" }

    val apiEndpoints: Map<String, Int>
        get() {
            val counts = mutableMapOf<String, Int>()
            for (e in netEvents) {
                try {
                    val uri = java.net.URI(e.url)
                    val key = (uri.host ?: "") + (uri.path ?: "")
                    counts[key] = (counts[key] ?: 0) + 1
                } catch (ex: Exception) { }
            }
            return counts
        }

    fun setHost(url: String) {
        try {
            val host = java.net.URI(url).host ?: ""
            if (host != _host) {
                _host = host
                clear()
            }
        } catch (e: Exception) { }
    }

    fun record(event: ForensicEvent) {
        synchronized(lock) {
            _events.add(event)
            while (_events.size > MAX_EVENTS) _events.removeAt(0)
        }
        onChanged?.invoke()
    }

    /** true hanya bila JSON valid + mdmForensic == true (sama seperti C#). */
    fun recordFromJson(raw: String): Boolean {
        return try {
            val obj = JSONObject(raw)
            if (!obj.optBoolean("mdmForensic", false)) return false
            val ev = ForensicEvent.fromJson(obj) ?: return false
            record(ev)
            true
        } catch (e: Exception) {
            false
        }
    }

    fun clear() {
        synchronized(lock) { _events.clear() }
        onChanged?.invoke()
    }

    fun curlFor(e: ForensicEvent): String {
        val sb = StringBuilder("curl -X ")
        sb.append(if (e.detail.optString("method", "").isNotEmpty()) e.detail.optString("method") else "GET")
        sb.append(" '").append(e.url).append("'")
        val headers = e.detail.optJSONObject("headers")
        if (headers != null) {
            for (k in headers.keys()) {
                sb.append(" -H '").append(k).append(": ").append(headers.optString(k)).append("'")
            }
        }
        val body = e.detail.optString("body", "")
        if (body.isNotEmpty()) sb.append(" --data '").append(body).append("'")
        return sb.toString()
    }

    fun toHar(): JSONObject {
        val entries = JSONArray()
        for (e in netEvents) {
            val entry = JSONObject()
            entry.put("startedDateTime", java.text.SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'", java.util.Locale.US).apply {
                timeZone = java.util.TimeZone.getTimeZone("UTC")
            }.format(java.util.Date(e.time)))
            entry.put("time", e.detail.optLong("ms", 0))
            val req = JSONObject()
            req.put("method", e.detail.optString("method", "GET"))
            req.put("url", e.url)
            req.put("httpVersion", "HTTP/1.1")
            req.put("headers", JSONArray())
            req.put("queryString", JSONArray())
            req.put("cookies", JSONArray())
            req.put("headersSize", -1)
            req.put("bodySize", -1)
            entry.put("request", req)
            val res = JSONObject()
            res.put("status", e.detail.optInt("status", 0))
            res.put("statusText", "")
            res.put("httpVersion", "HTTP/1.1")
            res.put("headers", JSONArray())
            res.put("cookies", JSONArray())
            val content = JSONObject()
            content.put("size", -1)
            content.put("mimeType", "")
            res.put("content", content)
            res.put("redirectURL", "")
            res.put("headersSize", -1)
            res.put("bodySize", -1)
            entry.put("response", res)
            entry.put("cache", JSONObject())
            entry.put("timings", JSONObject().put("send", 0).put("wait", e.detail.optLong("ms", 0)).put("receive", 0))
            entries.put(entry)
        }
        val log = JSONObject()
        log.put("version", "1.2")
        log.put("creator", JSONObject().put("name", "MDM").put("version", "0.4.0"))
        log.put("entries", entries)
        return JSONObject().put("log", log)
    }

    fun toJsonReport(url: String, title: String): JSONObject {
        val o = JSONObject()
        o.put("url", url)
        o.put("title", title)
        o.put("host", _host)
        o.put("exportedAt", System.currentTimeMillis())
        val arr = JSONArray()
        for (e in events) arr.put(e.toJson())
        o.put("events", arr)
        return o
    }

    fun toHtmlReport(url: String, title: String): String {
        val sb = StringBuilder()
        sb.append("<!doctype html><html><head><meta charset=utf-8><title>Forensik — ")
            .append(htmlEscape(title)).append("</title></head><body>")
        sb.append("<h1>").append(htmlEscape(title)).append("</h1>")
        sb.append("<p>").append(htmlEscape(url)).append("</p>")
        sb.append("<p>Host: ").append(htmlEscape(_host)).append(" • ")
            .append(events.size).append(" event</p>")
        for (e in events) {
            sb.append("<p><b>").append(htmlEscape(e.kind)).append("</b> ")
                .append(htmlEscape(e.summary)).append("<br>")
                .append(htmlEscape(e.url)).append("</p>")
        }
        sb.append("</body></html>")
        return sb.toString()
    }

    private fun htmlEscape(s: String): String = s
        .replace("&", "&amp;").replace("<", "&lt;").replace(">", "&gt;")
        .replace("\"", "&quot;")
}
