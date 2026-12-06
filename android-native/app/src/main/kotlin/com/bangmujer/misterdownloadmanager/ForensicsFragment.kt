package com.bangmujer.misterdownloadmanager

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.webkit.CookieManager
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentForensicsBinding
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.Executors

/**
 * Forensik web (slice 5): info halaman, header HTTP, cookie, skrip,
 * localStorage, probe sidik jari, rekaman jaringan/WebSocket/JWT/
 * DRM/crypto, snapshot + diff storage, pindai rahasia di skrip,
 * ekspor HAR / cURL / JSON / HTML. Port showForensicsSheet Dart.
 *
 * Jujur seperti sumbernya: perekam hanya MENGAMATI — WebView tidak
 * menyediakan API intersepsi request.
 */
class ForensicsFragment : Fragment() {
    private var _binding: FragmentForensicsBinding? = null
    private val binding get() = _binding!!
    private val executor = Executors.newCachedThreadPool()

    private var url: String = ""
    private var title: String = ""
    private var scripts: List<String> = emptyList()
    private var storageKeys: List<String> = emptyList()
    private var probes: Map<String, String> = emptyMap()
    private var headStatus = "-"
    private var headType = "-"
    private var headServer = "-"
    private var cookies: List<Pair<String, String>> = emptyList()
    private var prevSnapshot: StorageSnapshot? = null
    private var storageDiff = ""
    private var secretHits: List<SecretHit> = emptyList()
    private var scanningSecrets = false
    private var exportMsg = ""
    private var diffBaseline: List<ForensicEvent>? = null
    private var diffText = ""
    private var loaded = false

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentForensicsBinding.inflate(inflater, container, false)
        url = (requireActivity() as MainActivity).browserFragment()?.currentUrl
            ?: "https://www.google.com"
        ForensicStore.onChanged = { activity?.runOnUiThread { render() } }
        loadPageInfo()
        return binding.root
    }

    override fun onDestroyView() {
        ForensicStore.onChanged = null
        super.onDestroyView()
        _binding = null
    }

    private fun eval(js: String, onResult: (String) -> Unit) {
        val browser = (requireActivity() as MainActivity).browserFragment()
        if (browser == null) {
            onResult("")
            return
        }
        browser.evalAsync(js) { raw -> onResult(unwrapJsString(raw)) }
    }

    private fun unwrapJsString(raw: String?): String {
        val s = raw ?: return ""
        if (s.length >= 2 && s.startsWith("\"") && s.endsWith("\"")) {
            return try { JSONArray("[$s]").getString(0) } catch (e: Exception) { s }
        }
        return s
    }

    private fun parseStringList(raw: String): List<String> {
        if (raw.isEmpty()) return emptyList()
        return try {
            val arr = JSONArray(raw)
            (0 until arr.length()).map { arr.optString(it, "") }
        } catch (e: Exception) { emptyList() }
    }

    private fun parseStringMap(raw: String): Map<String, String> {
        if (raw.isEmpty()) return emptyMap()
        return try {
            val obj = JSONObject(raw)
            val map = mutableMapOf<String, String>()
            for (k in obj.keys()) map[k] = obj.optString(k, "")
            map
        } catch (e: Exception) { emptyMap() }
    }

    private fun loadPageInfo() {
        eval("document.title") { title = it; activity?.runOnUiThread { render() } }
        eval("JSON.stringify(Array.from(document.scripts).map(s => s.src || '(inline)').slice(0, 50))") {
            scripts = parseStringList(it); activity?.runOnUiThread { render() }
        }
        eval("JSON.stringify(Object.keys(localStorage).slice(0, 50))") {
            storageKeys = parseStringList(it); activity?.runOnUiThread { render() }
        }
        eval("JSON.stringify({" +
            "'canvas': !!document.createElement('canvas').getContext('2d'), " +
            "'webgl': !!document.createElement('canvas').getContext('webgl'), " +
            "'plugins': navigator.plugins.length, " +
            "'bahasa': (navigator.languages || []).join(', '), " +
            "'layar': screen.width + 'x' + screen.height, " +
            "'cpu': navigator.hardwareConcurrency, " +
            "'memoriGB': navigator.deviceMemory || 'n/a', " +
            "'zonaWaktu': Intl.DateTimeFormat().resolvedOptions().timeZone" +
            "})") {
            probes = parseStringMap(it); activity?.runOnUiThread { render() }
        }
        executor.execute {
            try {
                val conn = URL(url).openConnection() as HttpURLConnection
                conn.requestMethod = "HEAD"
                conn.connectTimeout = 10000
                conn.readTimeout = 10000
                conn.connect()
                headStatus = conn.responseCode.toString()
                headType = conn.contentType ?: "-"
                headServer = conn.getHeaderField("Server") ?: "-"
            } catch (e: Exception) {
                headStatus = "gagal: " + (e.message ?: "").split('\n')[0]
            }
            activity?.runOnUiThread { render() }
        }
        try {
            val cookieStr = CookieManager.getInstance().getCookie(url) ?: ""
            cookies = cookieStr.split(';').mapNotNull {
                val eq = it.indexOf('=')
                if (eq < 0) null else it.substring(0, eq).trim() to it.substring(eq + 1).trim()
            }
        } catch (e: Exception) { }
        loaded = true
        render()
    }

    private fun render() {
        if (_binding == null) return
        val container = binding.contentContainer
        container.removeAllViews()
        val ctx = requireContext()
        fun section(title: String, lines: List<String>) {
            val t = TextView(ctx)
            t.text = title
            t.setTypeface(null, android.graphics.Typeface.BOLD)
            t.setPadding(0, 24, 0, 4)
            container.addView(t)
            for (l in lines) {
                val tv = TextView(ctx)
                tv.text = l
                tv.setTextColor(0xFF333333.toInt())
                container.addView(tv)
            }
        }
        val header = TextView(ctx)
        header.text = "Forensik Web"
        header.textSize = 20f
        header.setTypeface(null, android.graphics.Typeface.BOLD)
        container.addView(header)
        val uri = try { java.net.URI(url) } catch (e: Exception) { null }
        val host = uri?.host ?: ""
        val isHttps = uri?.scheme == "https"
        section("Halaman", listOf(
            "URL: $url",
            "Host: $host",
            "Judul: " + (if (title.isEmpty()) "(kosong)" else title),
            "HTTPS: " + (if (isHttps) "ya" else "tidak")
        ))
        section("Header HTTP (HEAD)", listOf(
            "Status: $headStatus",
            "Content-Type: $headType",
            "Server: $headServer"
        ))
        val cookieLines = cookies.take(20)
            .map { it.first + " = " + (if (it.second.length > 40) it.second.substring(0, 40) + "…" else it.second) }
            .ifEmpty { listOf("(tidak ada cookie)") }
        section("Cookie (${cookies.size})", cookieLines)
        section("Skrip (${scripts.size})",
            if (scripts.isEmpty()) listOf(if (loaded) "(tidak ada <script>)" else "Memuat…") else scripts)
        section("localStorage (${storageKeys.size} kunci)",
            if (storageKeys.isEmpty()) listOf("(kosong)") else storageKeys)
        section("Sidik jari (probe)", probes.map { "${it.key}: ${it.value}" })
        val store = ForensicStore
        val net = store.netEvents
        section("Rekaman jaringan (${net.size})",
            if (net.isEmpty()) listOf("(belum ada request terekam — muat ulang halaman)")
            else net.reversed().take(15).map {
                (if (it.detail.optString("method", "").isEmpty()) "GET" else it.detail.optString("method")) +
                    " ${it.detail.optInt("status", 0)} — ${it.url} (${it.detail.optLong("ms", 0)} ms)" +
                    (if (it.summary.isNotEmpty()) " — ${it.summary}" else "")
            })
        val endpoints = store.apiEndpoints.entries.sortedByDescending { it.value }.take(15)
            .map { "${it.key} ×${it.value}" }.ifEmpty { listOf("(belum ada)") }
        section("Endpoint API (${store.apiEndpoints.size})", endpoints)
        section("WebSocket (${store.wsEvents.size})",
            if (store.wsEvents.isEmpty()) listOf("(tidak ada)")
            else store.wsEvents.reversed().take(15).map { "${it.summary} — ${it.url}" })
        section("JWT (${store.jwtEvents.size})",
            if (store.jwtEvents.isEmpty()) listOf("(tidak ada token terlihat)")
            else store.jwtEvents.map {
                "${it.summary} — ${it.url}\npayload: ${it.detail.optJSONObject("payload") ?: "{}"}"
            })
        val drmLines = store.emeEvents.map { it.summary }.toMutableList()
        drmLines.addAll(store.m3u8Events.map {
            val keys = it.detail.optJSONArray("keys") ?: JSONArray()
            "${it.summary} — ${it.url}\nkunci: " + (0 until keys.length()).joinToString(", ") { keys.optString(it, "") }
        })
        if (drmLines.isEmpty()) drmLines.add("(tidak ada sinyal DRM)")
        drmLines.add("Catatan: kunci konten tidak pernah keluar dari CDM — yang tercatat hanya jenis key system + baris #EXT-X-KEY.")
        section("DRM (${store.emeEvents.size} EME, ${store.m3u8Events.size} m3u8)", drmLines)
        section("crypto.subtle (${store.cryptoEvents.size})",
            if (store.cryptoEvents.isEmpty()) listOf("(tidak ada)")
            else store.cryptoEvents.map { it.summary })
        // v0.7.0 Batch D: intercept + breakpoint yang terekam.
        val ibEvents = store.events.filter { it.kind == "intercept" || it.kind == "breakpoint" }
        section("Intercept & breakpoint (${ibEvents.size})",
            if (ibEvents.isEmpty()) listOf("(tidak ada — buat aturan di Tools → Intercept)")
            else ibEvents.reversed().take(15).map { it.summary })

        val snapTitle = TextView(ctx)
        snapTitle.text = "Snapshot storage"
        snapTitle.setTypeface(null, android.graphics.Typeface.BOLD)
        snapTitle.setPadding(0, 24, 0, 4)
        container.addView(snapTitle)
        val snapBtn = Button(ctx).apply { text = "Ambil snapshot storage" }
        snapBtn.setOnClickListener { snapshotStorage() }
        container.addView(snapBtn)
        if (storageDiff.isNotEmpty()) {
            val tv = TextView(ctx); tv.text = storageDiff; container.addView(tv)
        }

        val scanTitle = TextView(ctx)
        scanTitle.text = "Pindai rahasia di skrip"
        scanTitle.setTypeface(null, android.graphics.Typeface.BOLD)
        scanTitle.setPadding(0, 24, 0, 4)
        container.addView(scanTitle)
        val scanBtn = Button(ctx).apply {
            text = if (scanningSecrets) "Memindai…" else "Pindai skrip halaman"
            isEnabled = !scanningSecrets
        }
        scanBtn.setOnClickListener { scanSecrets() }
        container.addView(scanBtn)
        if (secretHits.isNotEmpty()) {
            for (h in secretHits) {
                val tv = TextView(ctx)
                tv.text = "${h.pattern} — ${h.masked} (baris ${h.line})"
                container.addView(tv)
            }
        } else if (!scanningSecrets) {
            val tv = TextView(ctx)
            tv.text = "Belum dipindai / tidak ada yang cocok. Cocok heuristik — bisa false positive."
            tv.setTextColor(0xFF888888.toInt())
            container.addView(tv)
        }

        val expTitle = TextView(ctx)
        expTitle.text = "Ekspor"
        expTitle.setTypeface(null, android.graphics.Typeface.BOLD)
        expTitle.setPadding(0, 24, 0, 4)
        container.addView(expTitle)
        val row = LinearLayout(ctx)
        row.orientation = LinearLayout.HORIZONTAL
        fun exportBtn(label: String, enabled: Boolean, onClick: () -> Unit): Button {
            val b = Button(ctx).apply { text = label; isEnabled = enabled }
            b.setOnClickListener { onClick() }
            row.addView(b)
            return b
        }
        exportBtn("Salin HAR", net.isNotEmpty()) {
            copyToClipboard(store.toHar().toString())
            exportMsg = "HAR tersalin."
            render()
        }
        exportBtn("Salin cURL", net.isNotEmpty()) {
            copyToClipboard(ForensicStore.curlFor(net[0]))
            exportMsg = "cURL tersalin."
            render()
        }
        exportBtn("Simpan JSON", true) { saveReport("json"); render() }
        exportBtn("Simpan HTML", true) { saveReport("html"); render() }
        exportBtn("Simpan DRM", true) { saveReport("drm"); render() }
        exportBtn("Hapus rekaman", store.events.isNotEmpty()) {
            store.clear()
            exportMsg = "Rekaman dihapus."
            render()
        }
        container.addView(row)
        if (exportMsg.isNotEmpty()) {
            val tv = TextView(ctx); tv.text = exportMsg; container.addView(tv)
        }
        // v0.7.0 Batch D: diff rekaman (baseline vs sekarang).
        val diffTitle = TextView(ctx)
        diffTitle.text = "Diff rekaman"
        diffTitle.setTypeface(null, android.graphics.Typeface.BOLD)
        diffTitle.setPadding(0, 24, 0, 4)
        container.addView(diffTitle)
        val diffRow = LinearLayout(ctx)
        diffRow.orientation = LinearLayout.HORIZONTAL
        val baseBtn = Button(ctx).apply { text = "Jadikan baseline" }
        baseBtn.setOnClickListener {
            diffBaseline = store.events.toList()
            diffText = "Baseline disimpan (${diffBaseline!!.size} event). Lakukan aksi di halaman, lalu bandingkan."
            render()
        }
        diffRow.addView(baseBtn)
        val cmpBtn = Button(ctx).apply {
            text = "Bandingkan dengan sekarang"
            isEnabled = diffBaseline != null
        }
        cmpBtn.setOnClickListener {
            val base = diffBaseline ?: return@setOnClickListener
            val d = ForensicDiff.compute(base, store.events)
            diffText = if (d.isEmpty) {
                "Tidak ada perbedaan."
            } else {
                val parts = mutableListOf<String>()
                if (d.endpointsAdded.isNotEmpty()) parts.add("Endpoint baru: ${d.endpointsAdded.joinToString(", ")}")
                if (d.endpointsRemoved.isNotEmpty()) parts.add("Endpoint hilang: ${d.endpointsRemoved.joinToString(", ")}")
                if (d.tokensAdded.isNotEmpty()) parts.add("Token baru: ${d.tokensAdded.joinToString(", ")}")
                if (d.cookiesAdded.isNotEmpty()) parts.add("Cookie baru: ${d.cookiesAdded.joinToString(", ")}")
                if (d.hmacAdded.isNotEmpty()) parts.add("Kripto baru: ${d.hmacAdded.joinToString(", ")}")
                parts.joinToString("\n")
            }
            render()
        }
        diffRow.addView(cmpBtn)
        container.addView(diffRow)
        if (diffText.isNotEmpty()) {
            val tv = TextView(ctx); tv.text = diffText; container.addView(tv)
        }
        val note = TextView(ctx)
        note.text = "Intercept & breakpoint hanya berlaku untuk fetch/XHR — navigasi, gambar, dan WebSocket tidak lewat aturan. Request di awal load (sebelum skrip terpasang) tidak kena aturan. Nama cookie di diff hanya dari header Cookie eksplisit — cookie HttpOnly/otomatis tidak terlihat dari JS."
        note.setTextColor(0xFF888888.toInt())
        note.setPadding(0, 24, 0, 0)
        container.addView(note)
    }

    private fun copyToClipboard(text: String) {
        val cm = requireContext().getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
        cm.setPrimaryClip(ClipData.newPlainText("forensik", text))
        Toast.makeText(requireContext(), "Disalin.", Toast.LENGTH_SHORT).show()
    }

    private fun snapshotStorage() {
        val js = try {
            requireContext().assets.open("storage-snapshot.js").bufferedReader().use { it.readText() }
        } catch (e: Exception) {
            storageDiff = "Gagal membaca storage-snapshot.js."
            render()
            return
        }
        eval(js) { raw ->
            try {
                val obj = JSONObject(raw)
                val snap = StorageSnapshot.fromJson(obj)
                if (prevSnapshot == null) {
                    storageDiff = "Snapshot pertama: ${snap.local.size} localStorage, " +
                        "${snap.session.size} sessionStorage, " +
                        (if (snap.cookies.isEmpty()) "tanpa cookie" else "cookie ada") + "."
                } else {
                    val d = StorageDiff.diff(prevSnapshot!!, snap)
                    val parts = mutableListOf<String>()
                    if (d.added.isNotEmpty()) parts.add("bertambah: " + d.added.joinToString(", "))
                    if (d.removed.isNotEmpty()) parts.add("hilang: " + d.removed.joinToString(", "))
                    if (d.changed.isNotEmpty()) parts.add("berubah: " + d.changed.joinToString(", "))
                    storageDiff = if (parts.isEmpty()) "Tidak ada perubahan sejak snapshot sebelumnya."
                    else parts.joinToString("\n")
                }
                prevSnapshot = snap
            } catch (e: Exception) {
                storageDiff = "Gagal mengambil snapshot."
            }
            activity?.runOnUiThread { render() }
        }
    }

    private fun scanSecrets() {
        scanningSecrets = true
        secretHits = emptyList()
        render()
        executor.execute {
            val hits = mutableListOf<SecretHit>()
            for (src in scripts) {
                if (src.isEmpty() || src == "(inline)") continue
                if (hits.size >= 50) break
                try {
                    val conn = URL(src).openConnection() as HttpURLConnection
                    conn.connectTimeout = 10000
                    conn.readTimeout = 10000
                    val text = conn.inputStream.bufferedReader().use { it.readText() }
                    hits.addAll(SecretScanner.scanSecrets(text))
                } catch (e: Exception) { }
            }
            secretHits = hits
            scanningSecrets = false
            activity?.runOnUiThread { render() }
        }
    }

    private fun saveReport(kind: String) {
        try {
            val store = ForensicStore
            val dir = (requireActivity() as MainActivity).downloadManager.downloadDir
            val base = if (store.host.isEmpty()) "forensik" else store.host
            if (kind == "json") {
                val file = File(dir, "$base-forensik.json")
                file.writeText(store.toJsonReport(url, title).toString())
                exportMsg = "Tersimpan: ${file.absolutePath}"
            } else if (kind == "drm") {
                val file = File(dir, "$base-forensik-drm.html")
                file.writeText(DrmReport.buildHtml(store.host, store.events))
                exportMsg = "Tersimpan: ${file.absolutePath}"
            } else {
                val file = File(dir, "$base-forensik.html")
                file.writeText(store.toHtmlReport(url, title))
                exportMsg = "Tersimpan: ${file.absolutePath}"
            }
        } catch (e: Exception) {
            exportMsg = "Gagal menyimpan: " + e.message
        }
    }
}
