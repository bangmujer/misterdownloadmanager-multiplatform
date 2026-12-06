package com.bangmujer.misterdownloadmanager

import java.io.File
import java.net.HttpCookie
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL
import java.util.Base64
import org.json.JSONArray
import org.json.JSONObject

/** API Tester (port iOS ApiTester.swift + C# ApiTester.cs): model + store + pengirim. */
enum class ApiMethod { GET, POST, PUT, PATCH, DELETE, HEAD, OPTIONS }
enum class ApiAuthKind { NONE, BASIC, BEARER, API_KEY }
enum class ApiBodyKind { JSON, TEXT, FORM }

data class ApiKeyValue(val id: String, val enabled: Boolean, val key: String, val value: String)

class ApiAuth(
    var kind: ApiAuthKind = ApiAuthKind.NONE,
    var username: String = "",
    /** Password Basic — HANYA di memori + SecretStore, tidak pernah di JSON. */
    var password: String = "",
    /** Token Bearer — HANYA di memori + SecretStore, tidak pernah di JSON. */
    var token: String = "",
    var headerName: String = "X-API-Key",
    /** Kunci API Key — HANYA di memori + SecretStore, tidak pernah di JSON. */
    var key: String = ""
) {
    val label: String get() = when (kind) {
        ApiAuthKind.BASIC -> "Basic"
        ApiAuthKind.BEARER -> "Bearer"
        ApiAuthKind.API_KEY -> "API Key"
        ApiAuthKind.NONE -> "None"
    }
}

class ApiLastResponse(
    var status: Int? = null,
    var durationMs: Long = 0,
    var size: Long = 0,
    var headers: Map<String, String> = emptyMap(),
    var body: String = "",
    var error: String? = null,
    var ranAtMs: Long = System.currentTimeMillis()
) {
    val statusText: String get() = if (status != null) "$status ${reasonPhrase(status!!)}" else (error ?: "Tidak ada respons")

    companion object {
        fun reasonPhrase(code: Int): String = when (code) {
            200 -> "OK"; 201 -> "Created"; 204 -> "No Content"
            301 -> "Moved Permanently"; 302 -> "Found"; 304 -> "Not Modified"
            400 -> "Bad Request"; 401 -> "Unauthorized"; 403 -> "Forbidden"
            404 -> "Not Found"; 405 -> "Method Not Allowed"; 409 -> "Conflict"
            422 -> "Unprocessable Entity"; 429 -> "Too Many Requests"
            500 -> "Internal Server Error"; 502 -> "Bad Gateway"
            503 -> "Service Unavailable"
            else -> ""
        }
    }
}

class ApiRequest(
    var id: String = java.util.UUID.randomUUID().toString(),
    var name: String = "",
    var method: ApiMethod = ApiMethod.GET,
    var url: String = "",
    var query: MutableList<ApiKeyValue> = mutableListOf(),
    var headers: MutableList<ApiKeyValue> = mutableListOf(),
    var auth: ApiAuth = ApiAuth(),
    var bodyKind: ApiBodyKind = ApiBodyKind.JSON,
    var body: String = "",
    var cookiesEnabled: Boolean = true,
    var lastResponse: ApiLastResponse? = null
) {
    val allowsBody: Boolean get() = method == ApiMethod.POST || method == ApiMethod.PUT || method == ApiMethod.PATCH

    companion object {
        fun fresh(number: Int) = ApiRequest(name = "New Request $number")
    }
}

class ApiResponse(
    var status: Int? = null,
    var durationMs: Long = 0,
    var size: Long = 0,
    var headers: List<Pair<String, String>> = emptyList(),
    var bodyText: String = "",
    var error: String? = null
) {
    val statusText: String get() = if (status != null) "$status ${ApiLastResponse.reasonPhrase(status!!)}" else (error ?: "Tidak ada respons")
}

/** Backend rahasia API Tester (SecretStore di app; map memori di tes JVM). */
interface ApiSecrets {
    fun get(key: String): String?
    fun set(key: String, value: String)
    fun delete(key: String)
}

object AndroidApiSecrets : ApiSecrets {
    override fun get(key: String): String? = SecretStore.get(key)
    override fun set(key: String, value: String) = SecretStore.set(key, value)
    override fun delete(key: String) = SecretStore.delete(key)
}

/**
 * Store request API (file mdm-api-requests.json di filesDir).
 * Password/token/kunci API TIDAK PERNAH ditulis ke JSON — disimpan di
 * SecretStore (EncryptedSharedPreferences) dengan kunci per request id.
 */
class ApiTesterStore(private val filesDir: File, private val secrets: ApiSecrets = AndroidApiSecrets) {
    private val file = File(filesDir, "mdm-api-requests.json")

    fun load(): MutableList<ApiRequest> {
        return try {
            if (!file.isFile) return mutableListOf()
            val arr = JSONArray(file.readText())
            val list = mutableListOf<ApiRequest>()
            for (i in 0 until arr.length()) {
                parseRequest(arr.optJSONObject(i))?.let { list.add(it) }
            }
            list
        } catch (_: Exception) {
            mutableListOf()
        }
    }

    fun save(requests: List<ApiRequest>) {
        try {
            val arr = JSONArray()
            for (r in requests) arr.put(serializeRequest(r))
            file.writeText(arr.toString(2))
        } catch (_: Exception) {
        }
    }

    fun upsert(request: ApiRequest) {
        val list = load()
        val idx = list.indexOfFirst { it.id == request.id }
        if (idx >= 0) list[idx] = request else list.add(request)
        saveSecrets(request)
        save(list)
    }

    fun remove(id: String) {
        val list = load()
        list.removeAll { it.id == id }
        deleteSecrets(id)
        save(list)
    }

    /** Nomor berikutnya untuk "New Request N" (port iOS nextNumber). */
    fun nextNumber(): Int {
        var max = 0
        for (r in load()) {
            if (r.name.startsWith("New Request ")) {
                val n = r.name.removePrefix("New Request ").toIntOrNull() ?: continue
                if (n > max) max = n
            }
        }
        return max + 1
    }

    private fun saveSecrets(r: ApiRequest) {
        if (r.auth.password.isNotEmpty()) secrets.set("api-request-${r.id}-password", r.auth.password)
        else secrets.delete("api-request-${r.id}-password")
        if (r.auth.token.isNotEmpty()) secrets.set("api-request-${r.id}-token", r.auth.token)
        else secrets.delete("api-request-${r.id}-token")
        if (r.auth.key.isNotEmpty()) secrets.set("api-request-${r.id}-key", r.auth.key)
        else secrets.delete("api-request-${r.id}-key")
    }

    private fun deleteSecrets(id: String) {
        secrets.delete("api-request-$id-password")
        secrets.delete("api-request-$id-token")
        secrets.delete("api-request-$id-key")
    }

    private fun parseRequest(o: JSONObject?): ApiRequest? {
        if (o == null) return null
        val req = ApiRequest(
            id = o.optString("id", java.util.UUID.randomUUID().toString()),
            name = o.optString("name", ""),
            url = o.optString("url", ""),
            bodyKind = ApiBodyKind.valueOf(o.optString("bodyKind", "JSON").uppercase().let {
                if (it == "JSON" || it == "TEXT" || it == "FORM") it else "JSON"
            }),
            body = o.optString("body", ""),
            cookiesEnabled = o.optBoolean("cookiesEnabled", true)
        )
        req.method = try {
            ApiMethod.valueOf(o.optString("method", "GET").uppercase())
        } catch (_: Exception) {
            ApiMethod.GET
        }
        fun parsePairs(key: String): MutableList<ApiKeyValue> {
            val out = mutableListOf<ApiKeyValue>()
            val arr = o.optJSONArray(key) ?: return out
            for (i in 0 until arr.length()) {
                val kv = arr.optJSONObject(i) ?: continue
                out.add(ApiKeyValue(
                    kv.optString("id", java.util.UUID.randomUUID().toString()),
                    kv.optBoolean("enabled", true),
                    kv.optString("key", ""),
                    kv.optString("value", "")
                ))
            }
            return out
        }
        req.query = parsePairs("query")
        req.headers = parsePairs("headers")
        val a = o.optJSONObject("auth")
        if (a != null) {
            req.auth = ApiAuth(
                kind = try {
                    ApiAuthKind.valueOf(a.optString("kind", "NONE").uppercase().replace("-", "_"))
                } catch (_: Exception) {
                    ApiAuthKind.NONE
                },
                username = a.optString("username", ""),
                headerName = a.optString("headerName", "X-API-Key"),
                password = secrets.get("api-request-${req.id}-password") ?: "",
                token = secrets.get("api-request-${req.id}-token") ?: "",
                key = secrets.get("api-request-${req.id}-key") ?: ""
            )
        }
        val lr = o.optJSONObject("lastResponse")
        if (lr != null) {
            val hdrs = mutableMapOf<String, String>()
            val hObj = lr.optJSONObject("headers")
            if (hObj != null) {
                val keys = hObj.keys()
                while (keys.hasNext()) {
                    val k = keys.next()
                    hdrs[k] = hObj.optString(k, "")
                }
            }
            req.lastResponse = ApiLastResponse(
                status = if (lr.has("status") && !lr.isNull("status")) lr.optInt("status") else null,
                durationMs = lr.optLong("durationMs", 0),
                size = lr.optLong("size", 0),
                headers = hdrs,
                body = lr.optString("body", ""),
                error = if (lr.has("error") && !lr.isNull("error")) lr.optString("error") else null,
                ranAtMs = lr.optLong("ranAtMs", System.currentTimeMillis())
            )
        }
        return req
    }

    private fun serializeRequest(r: ApiRequest): JSONObject {
        val o = JSONObject()
        o.put("id", r.id)
        o.put("name", r.name)
        o.put("method", r.method.name)
        o.put("url", r.url)
        o.put("bodyKind", r.bodyKind.name)
        o.put("body", r.body)
        o.put("cookiesEnabled", r.cookiesEnabled)
        fun pairs(list: List<ApiKeyValue>): JSONArray {
            val arr = JSONArray()
            for (kv in list) {
                val o2 = JSONObject()
                o2.put("id", kv.id)
                o2.put("enabled", kv.enabled)
                o2.put("key", kv.key)
                o2.put("value", kv.value)
                arr.put(o2)
            }
            return arr
        }
        o.put("query", pairs(r.query))
        o.put("headers", pairs(r.headers))
        // Auth: password/token/key TIDAK diserialisasi (di SecretStore).
        val a = JSONObject()
        a.put("kind", r.auth.kind.name)
        a.put("username", r.auth.username)
        a.put("headerName", r.auth.headerName)
        o.put("auth", a)
        val lr = r.lastResponse
        if (lr != null) {
            val lrObj = JSONObject()
            if (lr.status != null) lrObj.put("status", lr.status!!) else lrObj.put("status", JSONObject.NULL)
            lrObj.put("durationMs", lr.durationMs)
            lrObj.put("size", lr.size)
            lrObj.put("body", lr.body)
            lrObj.put("ranAtMs", lr.ranAtMs)
            if (lr.error != null) lrObj.put("error", lr.error!!)
            val hdrs = JSONObject()
            for ((k, v) in lr.headers) hdrs.put(k, v)
            lrObj.put("headers", hdrs)
            o.put("lastResponse", lrObj)
        }
        return o
    }
}

/** Proxy untuk klien HTTP internal (ApiTester): HTTP atau SOCKS. */
data class ApiProxy(val host: String, val port: Int, val socks: Boolean)

/** Pengirim request API (port iOS ApiTesterStore.send + C# ApiTesterSender). */
object ApiTesterSender {
    /** Cookie jar bersama untuk request yang cookiesEnabled (in-memory). */
    private val cookieStore = mutableListOf<HttpCookie>()

    /** Proxy yang dipakai semua kiriman (diisi app dari MdmSettings; null = langsung). */
    var proxy: ApiProxy? = null

    fun contentTypeFor(kind: ApiBodyKind): String = when (kind) {
        ApiBodyKind.JSON -> "application/json"
        ApiBodyKind.TEXT -> "text/plain"
        ApiBodyKind.FORM -> "application/x-www-form-urlencoded"
    }

    /** Kirim request; simpan respons terakhir ke store bila diminta. */
    fun send(request: ApiRequest, store: ApiTesterStore? = null): ApiResponse {
        val started = System.currentTimeMillis()
        var url = request.url.trim()
        if (!url.contains("://")) url = "https://$url"
        return try {
            val uri = URI(url)
            val queryParts = mutableListOf<String>()
            uri.rawQuery?.takeIf { it.isNotEmpty() }?.let { queryParts.add(it) }
            for (kv in request.query) {
                if (kv.enabled && kv.key.isNotEmpty()) {
                    queryParts.add(
                        java.net.URLEncoder.encode(kv.key, "UTF-8") + "=" +
                            java.net.URLEncoder.encode(kv.value, "UTF-8"))
                }
            }
            val fullUri = URI(uri.scheme, uri.authority, uri.path, queryParts.joinToString("&").ifEmpty { null }, uri.fragment)
            val javaProxy = proxy?.let {
                java.net.Proxy(
                    if (it.socks) java.net.Proxy.Type.SOCKS else java.net.Proxy.Type.HTTP,
                    java.net.InetSocketAddress(it.host, it.port))
            }
            val conn = (if (javaProxy != null) URL(fullUri.toString()).openConnection(javaProxy)
                else URL(fullUri.toString()).openConnection()) as HttpURLConnection
            conn.requestMethod = request.method.name
            conn.connectTimeout = 30_000
            conn.readTimeout = 30_000
            conn.instanceFollowRedirects = true
            // Auth dulu, lalu header user menang bila duplikat.
            applyAuth(conn, request.auth)
            var hasContentType = false
            for (kv in request.headers) {
                if (!kv.enabled || kv.key.isEmpty()) continue
                if (kv.key.equals("Content-Type", ignoreCase = true)) hasContentType = true
                conn.setRequestProperty(kv.key, kv.value)
            }
            if (request.cookiesEnabled) {
                val cookieHeader = cookiesFor(fullUri)
                if (cookieHeader.isNotEmpty()) conn.setRequestProperty("Cookie", cookieHeader)
            }
            if (request.allowsBody && request.body.isNotEmpty()) {
                conn.doOutput = true
                if (!hasContentType) conn.setRequestProperty("Content-Type", contentTypeFor(request.bodyKind))
                conn.outputStream.use { it.write(request.body.toByteArray(Charsets.UTF_8)) }
            }
            val code = conn.responseCode
            val durationMs = System.currentTimeMillis() - started
            val stream = if (code in 200..399) conn.inputStream else conn.errorStream
            val bytes = stream?.readBytes() ?: ByteArray(0)
            if (request.cookiesEnabled) storeCookies(fullUri, conn.headerFields["Set-Cookie"] ?: emptyList())
            val headers = mutableListOf<Pair<String, String>>()
            for ((k, values) in conn.headerFields) {
                if (k == null) continue
                for (v in values) headers.add(k to v)
            }
            headers.sortBy { it.first.lowercase() }
            val bodyText = prettyBody(bytes)
            val result = ApiResponse(
                status = code,
                durationMs = durationMs,
                size = bytes.size.toLong(),
                headers = headers,
                bodyText = bodyText
            )
            if (store != null) {
                request.lastResponse = ApiLastResponse(
                    status = code,
                    durationMs = durationMs,
                    size = bytes.size.toLong(),
                    headers = headers.toMap(),
                    body = if (bodyText.length > 8000) bodyText.substring(0, 8000) else bodyText,
                    ranAtMs = System.currentTimeMillis()
                )
                store.upsert(request)
            }
            conn.disconnect()
            result
        } catch (e: Exception) {
            val durationMs = System.currentTimeMillis() - started
            val result = ApiResponse(durationMs = durationMs, error = e.message)
            if (store != null) {
                request.lastResponse = ApiLastResponse(
                    durationMs = durationMs,
                    error = e.message,
                    ranAtMs = System.currentTimeMillis()
                )
                store.upsert(request)
            }
            result
        }
    }

    private fun applyAuth(conn: HttpURLConnection, auth: ApiAuth) {
        when (auth.kind) {
            ApiAuthKind.BASIC -> {
                if (auth.username.isNotEmpty()) {
                    val cred = Base64.getEncoder().encodeToString("${auth.username}:${auth.password}".toByteArray(Charsets.UTF_8))
                    conn.setRequestProperty("Authorization", "Basic $cred")
                }
            }
            ApiAuthKind.BEARER -> {
                if (auth.token.isNotEmpty()) conn.setRequestProperty("Authorization", "Bearer ${auth.token}")
            }
            ApiAuthKind.API_KEY -> {
                if (auth.key.isNotEmpty() && auth.headerName.isNotEmpty()) {
                    conn.setRequestProperty(auth.headerName, auth.key)
                }
            }
            ApiAuthKind.NONE -> {}
        }
    }

    private fun cookiesFor(uri: URI): String {
        val now = System.currentTimeMillis()
        return synchronized(cookieStore) {
            cookieStore.filter { c ->
                !c.hasExpired() && (c.domain == null || uri.host.endsWith(c.domain.removePrefix(".")))
            }.joinToString("; ") { "${it.name}=${it.value}" }
        }
    }

    private fun storeCookies(uri: URI, setCookieHeaders: List<String>) {
        synchronized(cookieStore) {
            for (raw in setCookieHeaders) {
                try {
                    for (c in HttpCookie.parse(raw)) {
                        cookieStore.removeAll { it.name == c.name && it.domain == c.domain && it.path == c.path }
                        if (!c.hasExpired()) cookieStore.add(c)
                    }
                } catch (_: Exception) {
                }
            }
        }
    }

    /**
     * Body respons dibatasi 200 KB; JSON dirapikan dengan kunci terurut,
     * selain itu teks UTF-8, selain itu catatan biner (port iOS prettyBody).
     */
    fun prettyBody(bytes: ByteArray): String {
        if (bytes.size > 200 * 1024) {
            return prettyBody(bytes.copyOf(200 * 1024)) + "\n…(dipotong, total ${bytes.size} byte)"
        }
        val text = String(bytes, Charsets.UTF_8)
        return try {
            val parsed = org.json.JSONTokener(text).nextValue()
            prettyJson(parsed, 0)
        } catch (_: Exception) {
            if (text.contains('\u0000')) "(respons biner, ${bytes.size} byte)" else text
        }
    }

    private fun prettyJson(value: Any?, indent: Int): String {
        val pad = "  ".repeat(indent)
        val padIn = "  ".repeat(indent + 1)
        return when (value) {
            is JSONObject -> {
                if (value.length() == 0) return "{}"
                val keys = value.keys().asSequence().toList().sorted()
                val inner = keys.joinToString(",\n") { k ->
                    "$padIn${JSONObject.quote(k)}: ${prettyJson(value.opt(k), indent + 1)}"
                }
                "{\n$inner\n$pad}"
            }
            is JSONArray -> {
                if (value.length() == 0) return "[]"
                val items = (0 until value.length()).joinToString(",\n") { i ->
                    "$padIn${prettyJson(value.opt(i), indent + 1)}"
                }
                "[\n$items\n$pad]"
            }
            is String -> JSONObject.quote(value)
            JSONObject.NULL -> "null"
            else -> value.toString()
        }
    }

    /** Nilai header sensitif disembunyikan (port iOS AgentToolRunner). */
    fun isSensitiveHeader(key: String): Boolean {
        val lower = key.lowercase()
        return lower.contains("authorization") || lower.contains("api-key") ||
            lower.contains("token") || lower == "cookie"
    }
}

/**
 * Adapter alat agen untuk API Tester (port iOS list/read/send_api_request):
 * hanya request tersimpan yang bisa dibaca/dikirim.
 */
class ApiTesterToolAdapter(private val store: ApiTesterStore) : IApiTester {
    override fun listRequests(): String {
        val list = store.load()
        if (list.isEmpty()) return "Belum ada request API tersimpan. Buka tab API untuk membuatnya."
        return list.mapIndexed { i, r ->
            "${i + 1}. ${r.method} ${r.name} — ${r.url}" +
                (r.lastResponse?.let { " (terakhir: ${it.statusText})" } ?: " (belum pernah dikirim)")
        }.joinToString("\n")
    }

    override fun readRequest(query: String): String {
        val req = find(query) ?: return "Request API tidak ditemukan: $query. Lihat dulu list_api_requests."
        val lines = mutableListOf("${req.method} ${req.name}", "URL: ${req.url}")
        val enabledQuery = req.query.filter { it.enabled && it.key.isNotEmpty() }
        if (enabledQuery.isNotEmpty()) {
            lines.add("Query:")
            enabledQuery.forEach { lines.add("  ${it.key} = ${it.value}") }
        }
        val enabledHeaders = req.headers.filter { it.enabled && it.key.isNotEmpty() }
        if (enabledHeaders.isNotEmpty()) {
            lines.add("Header:")
            enabledHeaders.forEach { lines.add("  ${it.key}: ${if (ApiTesterSender.isSensitiveHeader(it.key)) "(disembunyikan)" else it.value}") }
        }
        lines.add("Auth: ${req.auth.label}${authDetail(req.auth)}")
        if (req.allowsBody && req.body.isNotEmpty()) {
            lines.add("Body (${req.bodyKind}):\n" + if (req.body.length > 4000) req.body.substring(0, 4000) + "\n…(dipotong)" else req.body)
        }
        val lr = req.lastResponse
        if (lr != null) {
            lines.add("Respons terakhir: ${lr.statusText} • ${lr.durationMs} ms • ${AiToolFiles.formatBytes(lr.size)}")
            lr.headers.toSortedMap().forEach { (k, v) -> lines.add("  $k: $v") }
            if (lr.body.isNotEmpty()) {
                lines.add("Body:\n" + if (lr.body.length > 8000) lr.body.substring(0, 8000) + "\n…(dipotong)" else lr.body)
            } else if (lr.error != null) {
                lines.add("Error: ${lr.error}")
            }
        } else {
            lines.add("Belum pernah dikirim.")
        }
        return lines.joinToString("\n")
    }

    override fun sendRequest(query: String): String {
        val req = find(query) ?: return "Request API tidak ditemukan: $query. Lihat dulu list_api_requests."
        val resp = ApiTesterSender.send(req, store)
        val lines = mutableListOf("Terkirim: ${req.method} ${req.name}")
        lines.add("Respons: ${resp.statusText} • ${resp.durationMs} ms • ${AiToolFiles.formatBytes(resp.size)}")
        resp.headers.forEach { (k, v) -> lines.add("  $k: $v") }
        if (resp.bodyText.isNotEmpty()) {
            lines.add("Body:\n" + if (resp.bodyText.length > 8000) resp.bodyText.substring(0, 8000) + "\n…(dipotong)" else resp.bodyText)
        } else if (resp.error != null) {
            lines.add("Error: ${resp.error}")
        }
        return lines.joinToString("\n")
    }

    private fun find(query: String): ApiRequest? {
        val list = store.load()
        return AiToolsFactory.findByQuery(list, query, { it.id }, { it.name })
    }

    private fun authDetail(auth: ApiAuth): String = when (auth.kind) {
        ApiAuthKind.BASIC -> " (username: ${auth.username})"
        ApiAuthKind.BEARER -> " (token disembunyikan)"
        ApiAuthKind.API_KEY -> " (${auth.headerName}: disembunyikan)"
        ApiAuthKind.NONE -> ""
    }
}
