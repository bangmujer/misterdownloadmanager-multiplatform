package com.bangmujer.misterdownloadmanager

import android.annotation.SuppressLint
import android.app.AlertDialog
import android.os.Bundle
import android.os.Looper
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.LinearLayout
import android.widget.Spinner
import android.widget.TextView
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentBrowserBinding
import java.util.UUID
import java.util.concurrent.CountDownLatch
import java.util.concurrent.Executors
import java.util.concurrent.TimeUnit

/**
 * Tab Browser: WebView sistem (Chromium) + address bar + tombol navigasi.
 * Sistem tab (paritas iOS v1.1.20): satu WebView + state per tab disimpan
 * lewat saveState/restoreState — judul/URL dicatat per tab, tab halaman
 * awal tidak dicatat saat ditutup, tab terakhir yang ditutup dibuka ulang
 * dari pengalih tab (tombol jumlah tab di toolbar). Daftar tab hanya
 * di memori (tidak persisten antar proses — beda dengan iOS).
 */
class BrowserFragment : Fragment() {

    private var _binding: FragmentBrowserBinding? = null
    private val binding get() = _binding!!
    private var lastMediaJson: String? = null

    private class BrowserTab(
        val id: String,
        var title: String,
        var url: String,
        var state: Bundle?,
        /** Incognito (v0.6.0): tanpa cache persisten, tidak dicatat saat ditutup. */
        var isIncognito: Boolean = false,
        /** Grup tab (v0.6.0): id grup, atau null = tanpa grup. */
        var groupId: String? = null,
        /** Tab halaman awal (v0.7.0, port iOS showsStartPage): belum ada URL. */
        var isStartPage: Boolean = false
    )

    private val tabs = mutableListOf<BrowserTab>()
    private val closedTabs = ClosedTabStack()
    private var activeTab: BrowserTab? = null
    private lateinit var interceptRules: InterceptRuleStore
    private var findText = ""
    // v0.7.0: halaman awal — mode edit favorit + tampilkan semua favorit.
    private var editingFavorites = false
    private var showAllFavorites = false
    // v0.7.0: cari suara di halaman awal (SpeechRecognizer sistem, pola AiFragment).
    private var speechRecognizer: android.speech.SpeechRecognizer? = null
    private var voiceListening = false
    private var pendingVoiceSearch: android.widget.EditText? = null
    private val requestMicPermission = registerForActivityResult(
        androidx.activity.result.contract.ActivityResultContracts.RequestPermission()
    ) { granted ->
        if (granted) pendingVoiceSearch?.let { startVoiceSearch(it) }
        else android.widget.Toast.makeText(
            requireContext(), "Izin mikrofon diperlukan untuk cari suara.", android.widget.Toast.LENGTH_SHORT
        ).show()
    }

    companion object {
        private const val HOME_URL = "https://www.google.com"
        private const val DEFAULT_MOBILE_UA =
            "Mozilla/5.0 (Linux; Android 13; Pixel 7) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Mobile Safari/537.36"
        private const val DEFAULT_DESKTOP_UA =
            "Mozilla/5.0 (X11; Linux x86_64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/126.0.0.0 Safari/537.36"
    }

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentBrowserBinding.inflate(inflater, container, false)
        interceptRules = InterceptRuleStore(requireContext().filesDir).also { it.load() }
        // v0.7.0 Batch D: breakpoint ditahan → dialog jeda (antrean,
        // satu dialog sekali jalan; JS auto-lanjut setelah 60 dtk).
        ForensicStore.onBreakpoint = { _, ev ->
            activity?.runOnUiThread {
                bpQueue.add("" to ev)
                showNextBreakpoint()
            }
        }
        val webView: WebView = binding.webView
        webView.settings.javaScriptEnabled = true
        webView.settings.domStorageEnabled = true
        webView.settings.mediaPlaybackRequiresUserGesture = false
        // Bridge JS → Kotlin (MdmLog/MdmMedia/MdmShare) + skrip bersama MDM.
        // MdmLog: pertama forensik (rekaman jaringan dll.), sisanya log biasa.
        MdmJsBridge.attach(
            webView,
            onLog = { msg -> ForensicStore.recordFromJson(msg, activeTabId()) },
            onMedia = { json ->
                lastMediaJson = json
                binding.addressBar.hint = "Media: $json"
            },
            onShare = { json ->
                binding.addressBar.hint = "Share Terabox: $json"
            },
            onDevTools = { json ->
                DevToolsStore.recordFromJson(activeTabId(), json)
            }
        )
        val userscripts = UserscriptManager(requireContext())
        userscripts.load()
        val injectionScript = MdmJsBridge.buildInjectionScript(
            requireContext(),
            enabledFiles = userscripts.enabledBuiltinFiles(),
            customScripts = userscripts.enabledCustomSources()
        )
        webView.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(
                view: WebView, request: WebResourceRequest
            ): Boolean {
                binding.addressBar.setText(request.url.toString())
                return false
            }

            override fun onPageStarted(view: WebView, url: String, favicon: android.graphics.Bitmap?) {
                ForensicStore.setHost(url)
            }

            override fun onPageFinished(view: WebView, url: String) {
                binding.addressBar.setText(url)
                binding.progressBar.visibility = View.GONE
                activeTab?.let {
                    it.url = url
                    it.title = view.title ?: it.title
                    it.isStartPage = false
                }
                showStartPage(false)
                // v0.6.0: terapkan pengaturan situs untuk host ini.
                applySiteSettingsFor(url)
                // v0.7.0: terapkan zoom per situs + perbaikan viewport pinch-zoom
                // + catat riwayat browser (bukan tab incognito).
                applyZoomFor(url)
                val tab = activeTab
                if (tab != null && !tab.isIncognito) {
                    BrowserHistoryStore.add(requireContext(), tab.title, url)
                }
                // v0.7.0 Batch D: push aturan intercept ke halaman.
                evalPageJsAsync(interceptRules.buildPushScript())
                // Konteks JS dibuat ulang tiap navigasi — injeksikan lagi.
                // Skrip menjaga diri dengan flag window.__mdm* per halaman.
                try {
                    MdmJsBridge.inject(view, injectionScript)
                } catch (_: Exception) {
                    // shared-js tidak ikut ter-copy: halaman tetap tampil.
                }
            }
        }
        webView.webChromeClient = object : WebChromeClient() {
            override fun onProgressChanged(view: WebView, progress: Int) {
                binding.progressBar.visibility = View.VISIBLE
                binding.progressBar.progress = progress
            }

            override fun onReceivedTitle(view: WebView, title: String?) {
                if (!title.isNullOrBlank()) activeTab?.title = title
            }
        }
        binding.goButton.setOnClickListener { navigate() }
        binding.bookmarkButton.setOnClickListener { addBookmark() }
        binding.readingListButton.setOnClickListener { showReadingListDialog() }
        binding.printButton.setOnClickListener { printPage() }
        binding.downloadButton.setOnClickListener { downloadLastMedia() }
        binding.autofillButton.setOnClickListener { autofillForCurrentHost() }
        binding.forensicsButton.setOnClickListener {
            (requireActivity() as MainActivity).showForensics()
        }
        binding.readerButton.setOnClickListener { showReaderMode() }
        binding.translateButton.setOnClickListener { translatePage() }
        binding.siteSettingsButton.setOnClickListener { showSiteSettings() }
        binding.findButton.setOnClickListener { showFindBar() }
        binding.tabsButton.setOnClickListener { showTabSwitcher() }
        binding.findNextButton.setOnClickListener { findNext() }
        binding.findPrevButton.setOnClickListener { findPrev() }
        binding.findCloseButton.setOnClickListener { hideFindBar() }
        binding.findInput.addTextChangedListener(object : android.text.TextWatcher {
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
            override fun afterTextChanged(editable: android.text.Editable?) {
                findText = editable?.toString() ?: ""
                if (findText.isEmpty()) {
                    binding.webView.clearMatches()
                    binding.findCount.text = "0/0"
                } else {
                    binding.webView.findAllAsync(findText)
                }
            }
        })
        binding.findInput.setOnEditorActionListener { _, _, _ -> findNext(); true }
        binding.webView.setFindListener { activeMatchOrdinal, numberOfMatches, _ ->
            binding.findCount.text = if (numberOfMatches == 0) "0/0" else "${activeMatchOrdinal + 1}/$numberOfMatches"
        }
        binding.backButton.setOnClickListener { if (webView.canGoBack()) webView.goBack() }
        binding.forwardButton.setOnClickListener { if (webView.canGoForward()) webView.goForward() }
        binding.addressBar.setOnEditorActionListener { _, _, _ -> navigate(); true }
        if (savedInstanceState == null) {
            val tab = BrowserTab(UUID.randomUUID().toString(), "Tab baru", "", null, isStartPage = true)
            tabs.add(tab)
            activeTab = tab
            showStartPage(true)
        }
        refreshTabsButton()
        return binding.root
    }

    val currentUrl: String get() = _binding?.webView?.url ?: ""

    // --- Akses alat agen AI (v0.7.0 Batch B) ---
    /** Jalankan blok di UI thread dan tunggu hasilnya (alat AI dipanggil dari thread pekerja). */
    private fun <T> runOnUiSync(block: () -> T): T? {
        if (!isAdded) return null
        val act = activity ?: return null
        if (Looper.getMainLooper().thread == Thread.currentThread()) return runCatching { block() }.getOrNull()
        var result: T? = null
        val latch = CountDownLatch(1)
        act.runOnUiThread {
            result = runCatching { block() }.getOrNull()
            latch.countDown()
        }
        latch.await(10, TimeUnit.SECONDS)
        return result
    }

    /** Daftar tab untuk alat agen (id, judul, URL, aktif, incognito). */
    fun tabInfos(): List<AiTabInfo> {
        val active = activeTab
        return tabs.map { AiTabInfo(it.id, it.title, it.url, it == active, it.isIncognito) }
    }

    /** Tab untuk backup (Batch E): bukan tab incognito / halaman awal. */
    fun backupTabs(): List<BackupTab> =
        tabs.filter { !it.isStartPage && !it.isIncognito && it.url.isNotEmpty() && it.url != "about:blank" }
            .map { BackupTab(it.id, it.title, it.url, it.groupId) }

    /** Buka tab-tab hasil restore (Batch E). */
    fun openRestoredTabs(restored: List<BackupTab>) {
        for (t in restored) newTab(t.url, groupId = t.groupId)
    }

    /** Id tab aktif (scope log console DevTools). */
    fun activeTabId(): String = activeTab?.id ?: ""

    /** Buka URL di tab baru (alat agen open_url). */
    fun openUrlInNewTab(url: String): String {
        val ok = runOnUiSync { newTab(url); true } ?: false
        return if (ok) "Dibuka di tab baru: $url" else "Tab browser tidak tersedia."
    }

    /** Tutup tab by id (alat agen close_tab). */
    fun closeTabById(id: String): String {
        val title = runOnUiSync {
            val tab = tabs.firstOrNull { it.id == id } ?: return@runOnUiSync null
            closeTab(tab)
            tab.title
        }
        return if (title != null) "Tab ditutup: $title." else "Tab tidak ditemukan: $id."
    }

    /** Pindah ke tab by id (alat agen switch_tab). */
    fun switchToTab(id: String): String {
        val title = runOnUiSync {
            val tab = tabs.firstOrNull { it.id == id } ?: return@runOnUiSync null
            switchTab(tab)
            tab.title
        }
        return if (title != null) "Pindah ke tab: $title." else "Tab tidak ditemukan: $id."
    }

    /** Evaluasi JS di WebView aktif (alat agen get_page_text/run_javascript/dll). */
    // v0.7.0 Batch D: eval tanpa menunggu hasil (aman dari thread UI —
    // evalPageJs mengembalikan "" di thread utama tanpa mengevaluasi).
    fun evalPageJsAsync(script: String) {
        val wv = _binding?.webView ?: return
        if (Looper.getMainLooper().thread == Thread.currentThread()) {
            wv.evaluateJavascript(script, null)
        } else {
            activity?.runOnUiThread { wv.evaluateJavascript(script, null) }
        }
    }

    // --- Breakpoint (Batch D): antrean dialog jeda, satu sekali jalan ---
    private val bpQueue = ArrayDeque<Pair<String, ForensicEvent>>()
    private var bpDialogOpen = false

    private fun showNextBreakpoint() {
        if (bpDialogOpen || bpQueue.isEmpty()) return
        val (scope, ev) = bpQueue.removeFirst()
        val bpId = ev.detail.optString("bpId", "")
        if (bpId.isEmpty()) {
            // Tab sudah ditutup — JS auto-lanjut sendiri setelah 60 dtk.
            showNextBreakpoint()
            return
        }
        val ctx = requireContext()
        val urlEdit = android.widget.EditText(ctx).apply { setText(ev.url) }
        val headersEdit = android.widget.EditText(ctx).apply {
            setSingleLine(false)
            val reqH = ev.detail.optJSONObject("reqHeaders")
            val lines = StringBuilder()
            if (reqH != null) {
                for (k in reqH.keys()) {
                    if (lines.isNotEmpty()) lines.append("\n")
                    lines.append(k).append(": ").append(reqH.optString(k, ""))
                }
            }
            setText(lines.toString())
            minLines = 3
        }
        val bodyEdit = android.widget.EditText(ctx).apply {
            setSingleLine(false)
            setText(ev.detail.optString("reqBody", ""))
            minLines = 3
        }
        val layout = android.widget.LinearLayout(ctx).apply {
            orientation = android.widget.LinearLayout.VERTICAL
            setPadding(48, 24, 48, 0)
            addView(android.widget.TextView(ctx).apply { text = "${ev.summary}" })
            addView(android.widget.TextView(ctx).apply { text = "URL (bisa diedit):" })
            addView(urlEdit)
            addView(android.widget.TextView(ctx).apply { text = "Header (satu per baris, format nama: nilai):" })
            addView(headersEdit)
            addView(android.widget.TextView(ctx).apply { text = "Body:" })
            addView(bodyEdit)
        }
        fun parseHeaders(text: String): Map<String, String> {
            val map = mutableMapOf<String, String>()
            for (line in text.split("\n")) {
                val i = line.indexOf(':')
                if (i <= 0) continue
                val k = line.substring(0, i).trim()
                if (k.isEmpty()) continue
                map[k] = line.substring(i + 1).trim()
            }
            return map
        }
        fun resolve(action: String, newUrl: String?, newHeaders: Map<String, String>?, newBody: String?) {
            evalPageJsAsync(InterceptRuleStore.buildResolveScript(bpId, action, newUrl, newHeaders, newBody))
        }
        bpDialogOpen = true
        androidx.appcompat.app.AlertDialog.Builder(ctx)
            .setTitle("Breakpoint: ${ev.detail.optString("message", "Breakpoint")}")
            .setView(layout)
            .setPositiveButton("Lanjutkan") { _, _ -> resolve("continue", null, null, null) }
            .setNeutralButton("Lanjutkan dengan edit") { _, _ ->
                resolve("continue", urlEdit.text.toString(), parseHeaders(headersEdit.text.toString()), bodyEdit.text.toString())
            }
            .setNegativeButton("Batalkan request") { _, _ -> resolve("cancel", null, null, null) }
            .setOnDismissListener {
                bpDialogOpen = false
                showNextBreakpoint()
            }
            .show()
    }

    fun evalPageJs(script: String): String {
        if (!isAdded || Looper.getMainLooper().thread == Thread.currentThread()) return ""
        var out: String? = null
        val latch = CountDownLatch(1)
        activity?.runOnUiThread {
            _binding?.webView?.evaluateJavascript(script) { value ->
                out = value
                latch.countDown()
            } ?: latch.countDown()
        } ?: return ""
        latch.await(10, TimeUnit.SECONDS)
        val raw = out ?: return ""
        // evaluateJavascript mengembalikan string ber-JSON-quote — buka kutipnya.
        return try {
            val v = org.json.JSONTokener(raw).nextValue()
            if (v is String) v else raw
        } catch (_: Exception) {
            raw
        }
    }

    // --- Sistem tab + buka-ulang tab (paritas v1.1.20) ---
    private fun refreshTabsButton() {
        _binding?.tabsButton?.text = tabs.size.coerceAtLeast(1).toString()
    }

    private fun saveActiveTabState() {
        val tab = activeTab ?: return
        val webView = _binding?.webView ?: return
        tab.url = webView.url ?: tab.url
        tab.title = webView.title ?: tab.title
        // v0.6.0: tab incognito tidak menyimpan state (tanpa cache persisten).
        if (tab.isIncognito) {
            tab.state = null
            return
        }
        val bundle = Bundle()
        webView.saveState(bundle)
        tab.state = bundle
        lastMediaJson = null
    }

    private fun switchTab(tab: BrowserTab) {
        if (tab == activeTab) return
        saveActiveTabState()
        activeTab = tab
        val webView = binding.webView
        // v0.6.0: incognito = tanpa cache; keluar dari incognito = bersihkan cache.
        webView.settings.cacheMode = if (tab.isIncognito) {
            android.webkit.WebSettings.LOAD_NO_CACHE
        } else {
            android.webkit.WebSettings.LOAD_DEFAULT
        }
        if (tab.isIncognito) webView.clearCache(true)
        if (tab.isStartPage) {
            showStartPage(true)
            binding.addressBar.setText("")
        } else if (tab.state != null) {
            showStartPage(false)
            webView.restoreState(tab.state!!)
        } else {
            showStartPage(false)
            webView.loadUrl(tab.url)
        }
        binding.addressBar.hint = if (tab.isIncognito) "Incognito — tanpa cache" else "Cari atau ketik URL"
        applySiteSettingsFor(tab.url)
        refreshTabsButton()
    }

    /** Tab baru; tanpa URL = tab halaman awal (v0.7.0, port iOS showsStartPage). */
    private fun newTab(url: String? = null, incognito: Boolean = false, groupId: String? = null) {
        saveActiveTabState()
        val tab = BrowserTab(UUID.randomUUID().toString(), "Tab baru", url ?: "", null, incognito, groupId, isStartPage = url == null)
        tabs.add(tab)
        activeTab = tab
        binding.webView.settings.cacheMode = if (incognito) {
            android.webkit.WebSettings.LOAD_NO_CACHE
        } else {
            android.webkit.WebSettings.LOAD_DEFAULT
        }
        if (url == null) {
            showStartPage(true)
            binding.addressBar.setText("")
        } else {
            showStartPage(false)
            binding.webView.loadUrl(url)
            binding.addressBar.setText(url)
        }
        binding.addressBar.hint = if (incognito) "Incognito — tanpa cache" else "Cari atau ketik URL"
        refreshTabsButton()
    }

    private fun closeTab(tab: BrowserTab) {
        // Tab halaman awal tidak dicatat (ala iOS: tab start page tidak
        // pernah masuk tumpukan tab yang ditutup). Tab incognito juga tidak
        // dicatat (v0.6.0).
        if (!tab.isIncognito && !tab.isStartPage && tab.url.isNotEmpty()) closedTabs.record(tab.title, tab.url)
        if (tab.isIncognito) binding.webView.clearCache(true)
        if (tabs.size == 1) {
            // Tab terakhir: reset jadi halaman awal yang segar (ala iOS),
            // bukan menutup aplikasi.
            tab.state = null
            tab.url = ""
            tab.title = "Tab baru"
            tab.isStartPage = true
            activeTab = tab
            showStartPage(true)
            binding.addressBar.setText("")
            refreshTabsButton()
            return
        }
        val idx = tabs.indexOf(tab)
        val wasActive = tab == activeTab
        tabs.remove(tab)
        if (wasActive) switchTab(tabs[maxOf(0, idx - 1)]) else refreshTabsButton()
    }

    /** Tampilkan/sembunyikan panel halaman awal (v0.7.0). */
    private fun showStartPage(show: Boolean) {
        _binding?.let {
            it.startPageScroll.visibility = if (show) View.VISIBLE else View.GONE
            it.webView.visibility = if (show) View.GONE else View.VISIBLE
            if (show) buildStartPage()
        }
    }

    private fun reopenClosedTab() {
        val closed = closedTabs.reopen() ?: return
        newTab(closed.url)
    }

    /** Pengalih tab: daftar tab terbuka (per grup) + tab baru + buka tab yang ditutup. */
    private fun showTabSwitcher() {
        val ctx = requireContext()
        val box = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 24, 48, 24)
        }
        var dialog: AlertDialog? = null
        fun sectionTitle(text: String) {
            box.addView(TextView(ctx).apply {
                this.text = text
                setTypeface(typeface, android.graphics.Typeface.BOLD)
                setPadding(0, 16, 0, 8)
            })
        }
        fun tabRow(tab: BrowserTab) {
            val row = LinearLayout(ctx).apply {
                orientation = LinearLayout.HORIZONTAL
                isClickable = true
                setBackgroundResource(android.R.drawable.list_selector_background)
                setPadding(16, 12, 16, 12)
            }
            val mid = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
            }
            mid.addView(TextView(ctx).apply {
                text = (if (tab.isIncognito) "◉ " else "") + tab.title
                maxLines = 1
                ellipsize = android.text.TextUtils.TruncateAt.END
                setTypeface(typeface, android.graphics.Typeface.BOLD)
            })
            mid.addView(TextView(ctx).apply {
                text = tab.url
                textSize = 13f
                setTextColor(0xFF888888.toInt())
                maxLines = 1
                ellipsize = android.text.TextUtils.TruncateAt.END
            })
            row.addView(mid)
            row.addView(Button(ctx).apply {
                text = "×"
                setOnClickListener { dialog?.dismiss(); closeTab(tab) }
            })
            row.setOnClickListener { dialog?.dismiss(); switchTab(tab) }
            row.setOnLongClickListener { showMoveToGroupDialog(tab); true }
            box.addView(row)
        }
        // v0.6.0: tab dikelompokkan per grup (tanpa grup dulu, lalu tiap grup).
        val groups = loadTabGroups()
        val ungrouped = tabs.filter { it.groupId == null }
        val grouped = tabs.filter { it.groupId != null }
        sectionTitle("Tab terbuka (${tabs.size})")
        for (tab in ungrouped) tabRow(tab)
        for (g in groups) {
            val members = grouped.filter { it.groupId == g.id }
            if (members.isEmpty()) continue
            sectionTitle("● ${g.name} (${members.size})")
            for (tab in members) tabRow(tab)
        }
        box.addView(Button(ctx).apply {
            text = "+ Tab baru"
            setOnClickListener { dialog?.dismiss(); newTab() }
        })
        box.addView(Button(ctx).apply {
            text = "◉ Tab incognito baru"
            setOnClickListener { dialog?.dismiss(); newTab(incognito = true) }
        })
        box.addView(Button(ctx).apply {
            text = "Grup baru…"
            setOnClickListener { dialog?.dismiss(); showNewGroupDialog() }
        })
        if (groups.isNotEmpty()) {
            box.addView(Button(ctx).apply {
                text = "Kelola grup…"
                setOnClickListener { dialog?.dismiss(); showManageGroupsDialog() }
            })
        }
        if (closedTabs.count > 0) {
            sectionTitle("Tab yang baru ditutup")
            val last = closedTabs.all.last()
            box.addView(Button(ctx).apply {
                text = "↩ Buka tab yang ditutup: ${last.title}"
                setOnClickListener { dialog?.dismiss(); reopenClosedTab() }
            })
        }
        dialog = AlertDialog.Builder(ctx).setView(box).create()
        dialog.show()
    }

    // --- Grup tab (v0.6.0, port iOS) ---

    private fun loadTabGroups(): List<TabGroup> {
        val settings = MdmSettings(requireContext())
        return try {
            val arr = org.json.JSONArray(settings.tabGroupsJson)
            (0 until arr.length()).map { i ->
                val o = arr.getJSONObject(i)
                TabGroup(o.optString("id"), o.optString("name", "Grup"), o.optString("color", "#0078D4"))
            }
        } catch (_: Exception) {
            emptyList()
        }
    }

    private fun saveTabGroups(groups: List<TabGroup>) {
        val arr = org.json.JSONArray()
        for (g in groups) {
            arr.put(org.json.JSONObject().apply {
                put("id", g.id); put("name", g.name); put("color", g.color)
            })
        }
        MdmSettings(requireContext()).tabGroupsJson = arr.toString()
    }

    private fun showMoveToGroupDialog(tab: BrowserTab) {
        val groups = loadTabGroups()
        if (groups.isEmpty()) {
            showNewGroupDialog(tab)
            return
        }
        val names = mutableListOf("Tanpa grup")
        names.addAll(groups.map { it.name })
        AlertDialog.Builder(requireContext())
            .setTitle("Pindah tab ke grup")
            .setItems(names.toTypedArray()) { _, which ->
                tab.groupId = if (which == 0) null else groups[which - 1].id
            }
            .show()
    }

    private fun showNewGroupDialog(tab: BrowserTab? = null) {
        val ctx = requireContext()
        val groups = loadTabGroups()
        val input = android.widget.EditText(ctx).apply {
            hint = "Nama grup"
            setText("Grup ${groups.size + 1}")
        }
        AlertDialog.Builder(ctx)
            .setTitle("Grup tab baru")
            .setView(input)
            .setPositiveButton("Buat") { _, _ ->
                val color = TabGroupColors.PALETTE[groups.size % TabGroupColors.PALETTE.size]
                val g = TabGroup(name = input.text.toString().trim().ifEmpty { "Grup" }, color = color)
                saveTabGroups(groups + g)
                if (tab != null) tab.groupId = g.id
            }
            .setNegativeButton("Batal", null)
            .show()
    }

    private fun showManageGroupsDialog() {
        val ctx = requireContext()
        val groups = loadTabGroups().toMutableList()
        val names = groups.map { it.name }.toTypedArray()
        AlertDialog.Builder(ctx)
            .setTitle("Kelola grup — ketuk untuk hapus")
            .setItems(names) { _, which ->
                val removed = groups.removeAt(which)
                saveTabGroups(groups)
                for (t in tabs) if (t.groupId == removed.id) t.groupId = null
            }
            .setNegativeButton("Tutup", null)
            .show()
    }

    // --- Mode baca (v0.6.0, port iOS) ---

    private fun showReaderMode() {
        val url = currentUrl
        if (url.isEmpty() || !url.startsWith("http")) {
            binding.addressBar.hint = "Buka dulu halaman web untuk mode baca."
            return
        }
        val ctx = requireContext()
        val script = try {
            ctx.assets.open(ReaderMode.SCRIPT_FILE).bufferedReader().use { it.readText() }
        } catch (_: Exception) {
            binding.addressBar.hint = "Skrip mode baca tidak ditemukan."
            return
        }
        evalAsync(script) { raw ->
            if (!isAdded) return@evalAsync
            // evaluateJavascript membungkus string hasil dalam kutip JSON.
            val json = try {
                org.json.JSONTokener(raw ?: "").nextValue() as? String
            } catch (_: Exception) {
                null
            }
            val article = ReaderMode.parseResult(json)
            if (article == null) {
                binding.addressBar.hint = "Tidak ada artikel yang bisa diekstrak dari halaman ini."
                return@evalAsync
            }
            val scroll = android.widget.ScrollView(ctx)
            val box = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(48, 24, 48, 24)
            }
            box.addView(TextView(ctx).apply {
                text = article.title
                textSize = 20f
                setTypeface(typeface, android.graphics.Typeface.BOLD)
            })
            box.addView(TextView(ctx).apply {
                text = "${article.wordCount} kata"
                setTextColor(0xFF888888.toInt())
                setPadding(0, 8, 0, 16)
            })
            box.addView(TextView(ctx).apply {
                text = article.text
                textSize = 15f
            })
            scroll.addView(box)
            AlertDialog.Builder(ctx)
                .setView(scroll)
                .setPositiveButton("Tutup", null)
                .show()
        }
    }

    // --- Terjemah halaman in-place (Batch F v0.7.0, port iOS v1.2.0) ---

    private val translateExecutor = Executors.newSingleThreadExecutor()

    private fun translatePage() {
        val url = currentUrl
        if (url.isEmpty() || !url.startsWith("http")) {
            binding.addressBar.hint = "Buka dulu halaman web untuk diterjemahkan."
            return
        }
        val ctx = requireContext()
        val settings = MdmSettings(ctx)
        val box = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 32, 48, 32)
        }
        val info = TextView(ctx).apply {
            text = "Terjemahkan halaman ini (in-place — teks asli tersimpan di halaman, tanpa reload)."
        }
        val spinner = Spinner(ctx)
        val names = PageTranslate.languages.map { "${it.name} (${it.code})" }
        spinner.adapter = ArrayAdapter(ctx, android.R.layout.simple_spinner_dropdown_item, names)
        val currentIdx = PageTranslate.languages
            .indexOfFirst { it.code == settings.translateTargetLang }.coerceAtLeast(0)
        spinner.setSelection(currentIdx)
        val status = TextView(ctx)
        box.addView(info)
        box.addView(spinner)
        box.addView(status)
        val dialog = AlertDialog.Builder(ctx).setView(box)
            .setTitle("Terjemahkan halaman")
            .setPositiveButton("Terjemahkan") { _, _ -> }
            .setNeutralButton("Tampilkan asli") { _, _ -> }
            .setNegativeButton("Tutup", null)
            .create()
        dialog.show()
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener {
            val lang = PageTranslate.languages[spinner.selectedItemPosition]
            status.text = "Menerjemahkan…"
            translateExecutor.execute {
                val msg = translateActiveTab(lang.code)
                activity?.runOnUiThread { status.text = msg }
            }
        }
        dialog.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener {
            status.text = "Mengembalikan teks asli…"
            translateExecutor.execute {
                val msg = restoreActiveTab()
                activity?.runOnUiThread { status.text = msg }
            }
        }
    }

    /** Terjemahkan tab aktif in-place; kembalikan pesan status untuk dialog. */
    private fun translateActiveTab(target: String): String {
        return try {
            val json = evalPageJs("JSON.stringify(" + PageTranslate.COLLECT_SCRIPT + ")")
            if (json.isEmpty() || json == "[]")
                return "Tidak ada teks yang bisa diterjemahkan di halaman ini."
            val translated = PageTranslate.translateCollected(json, target)
            val applied = evalPageJs(PageTranslate.applyScript(translated)).toIntOrNull() ?: 0
            if (applied <= 0) return "Halaman berubah saat menerjemahkan, coba lagi."
            val lang = PageTranslate.languages.firstOrNull { it.code == target }
            MdmSettings(requireContext()).translateTargetLang = target
            "Diterjemahkan ke ${lang?.name ?: target} ($applied teks)."
        } catch (e: PageTranslate.TranslateException) {
            e.message ?: "Gagal menerjemahkan."
        } catch (e: Exception) {
            "Gagal: ${e.message}"
        }
    }

    /** Kembalikan teks asli tab aktif (tanpa reload). */
    private fun restoreActiveTab(): String {
        return try {
            val r = evalPageJs(PageTranslate.RESTORE_SCRIPT)
            if (r.trim() == "true") "Teks asli ditampilkan kembali."
            else "Halaman berubah saat menerjemahkan, coba lagi."
        } catch (e: Exception) {
            "Gagal: ${e.message}"
        }
    }

    // --- Pengaturan per situs (v0.6.0, port iOS) ---

    private fun loadSiteSettings(): Map<String, SiteSetting> {
        return try {
            val obj = org.json.JSONObject(MdmSettings(requireContext()).siteSettingsJson)
            val out = mutableMapOf<String, SiteSetting>()
            val keys = obj.keys()
            while (keys.hasNext()) {
                val host = keys.next()
                val s = obj.getJSONObject(host)
                out[host] = SiteSetting(
                    userAgent = SiteUserAgent.valueOf(s.optString("ua", "DEFAULT")),
                    customUserAgent = s.optString("customUa", ""),
                    imagesEnabled = s.optBoolean("images", true),
                    javaScriptEnabled = s.optBoolean("js", true)
                )
            }
            out
        } catch (_: Exception) {
            emptyMap()
        }
    }

    private fun saveSiteSettings(map: Map<String, SiteSetting>) {
        val obj = org.json.JSONObject()
        for ((host, s) in map) {
            obj.put(host, org.json.JSONObject().apply {
                put("ua", s.userAgent.name)
                put("customUa", s.customUserAgent)
                put("images", s.imagesEnabled)
                put("js", s.javaScriptEnabled)
            })
        }
        MdmSettings(requireContext()).siteSettingsJson = obj.toString()
    }

    private fun applySiteSettingsFor(url: String) {
        val host = SiteSettingsStore.hostOf(url) ?: return
        val setting = SiteSettingsStore.getForHost(loadSiteSettings(), host)
        val webView = _binding?.webView ?: return
        val defaultUa = android.webkit.WebSettings.getDefaultUserAgent(requireContext())
        val ua = setting.effectiveUserAgent(defaultUa, DEFAULT_MOBILE_UA, DEFAULT_DESKTOP_UA)
        webView.settings.userAgentString = ua ?: defaultUa
        webView.settings.loadsImagesAutomatically = setting.imagesEnabled
        webView.settings.javaScriptEnabled = setting.javaScriptEnabled
    }

    private fun showSiteSettings() {
        val ctx = requireContext()
        val url = currentUrl
        val host = SiteSettingsStore.hostOf(url)
        if (host.isNullOrBlank()) {
            binding.addressBar.hint = "Buka dulu halaman web untuk mengatur situs ini."
            return
        }
        val map = loadSiteSettings().toMutableMap()
        val setting = SiteSettingsStore.getForHost(map, host)
        val box = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 24, 48, 24)
        }
        val uaLabels = arrayOf("Bawaan browser", "Mobile", "Desktop", "Kustom")
        val uaSpinner = android.widget.Spinner(ctx).apply {
            adapter = android.widget.ArrayAdapter(ctx, android.R.layout.simple_spinner_dropdown_item, uaLabels)
            setSelection(when (setting.userAgent) {
                SiteUserAgent.MOBILE -> 1
                SiteUserAgent.DESKTOP -> 2
                SiteUserAgent.CUSTOM -> 3
                else -> 0
            })
        }
        box.addView(uaSpinner)
        val customInput = android.widget.EditText(ctx).apply {
            hint = "User-Agent kustom"
            setText(setting.customUserAgent)
        }
        box.addView(customInput)
        val imgCheck = android.widget.CheckBox(ctx).apply {
            text = "Muat gambar"
            isChecked = setting.imagesEnabled
        }
        box.addView(imgCheck)
        val jsCheck = android.widget.CheckBox(ctx).apply {
            text = "Aktifkan JavaScript"
            isChecked = setting.javaScriptEnabled
        }
        box.addView(jsCheck)
        // v0.7.0: zoom per situs (port iOS adjustZoom) — diterapkan langsung tanpa muat ulang.
        val zoomRow = LinearLayout(ctx).apply {
            orientation = LinearLayout.HORIZONTAL
            setPadding(0, 16, 0, 0)
        }
        val zoomLabel = TextView(ctx).apply { setPadding(16, 0, 16, 0) }
        fun refreshZoomLabel() {
            val scale = SiteZoom.zoomScaleFor(host, SiteZoom.mapFromJson(MdmSettings(requireContext()).siteZoomJson))
            zoomLabel.text = "${(scale * 100).toInt()}%"
        }
        fun setZoom(scale: Double) {
            val s = MdmSettings(requireContext())
            val map = SiteZoom.mapFromJson(s.siteZoomJson)
            val clean = SiteZoom.cleanHost(host)
            if (scale == 1.0) map.remove(clean) else map[clean] = scale
            s.siteZoomJson = SiteZoom.mapToJson(map)
            refreshZoomLabel()
            applyZoomFor(url)
        }
        zoomRow.addView(Button(ctx).apply {
            text = "−"
            setOnClickListener {
                val cur = SiteZoom.zoomScaleFor(host, SiteZoom.mapFromJson(MdmSettings(requireContext()).siteZoomJson))
                setZoom(SiteZoom.adjust(cur, -SiteZoom.STEP))
            }
        })
        zoomRow.addView(zoomLabel)
        zoomRow.addView(Button(ctx).apply {
            text = "+"
            setOnClickListener {
                val cur = SiteZoom.zoomScaleFor(host, SiteZoom.mapFromJson(MdmSettings(requireContext()).siteZoomJson))
                setZoom(SiteZoom.adjust(cur, SiteZoom.STEP))
            }
        })
        zoomRow.addView(Button(ctx).apply {
            text = "Reset 100%"
            setOnClickListener { setZoom(1.0) }
        })
        refreshZoomLabel()
        box.addView(zoomRow)
        AlertDialog.Builder(ctx)
            .setTitle("Pengaturan situs — $host")
            .setView(box)
            .setPositiveButton("Simpan & muat ulang") { _, _ ->
                setting.userAgent = when (uaSpinner.selectedItemPosition) {
                    1 -> SiteUserAgent.MOBILE
                    2 -> SiteUserAgent.DESKTOP
                    3 -> SiteUserAgent.CUSTOM
                    else -> SiteUserAgent.DEFAULT
                }
                setting.customUserAgent = customInput.text.toString().trim()
                setting.imagesEnabled = imgCheck.isChecked
                setting.javaScriptEnabled = jsCheck.isChecked
                map[host] = setting
                saveSiteSettings(map)
                applySiteSettingsFor(url)
                binding.webView.reload()
            }
            .setNeutralButton("Reset") { _, _ ->
                map.remove(host)
                saveSiteSettings(map)
                applySiteSettingsFor(url)
                binding.webView.reload()
            }
            .setNegativeButton("Batal", null)
            .show()
    }

    // --- Cari di halaman (v0.6.0, port iOS) ---

    private fun showFindBar() {
        binding.findBar.visibility = View.VISIBLE
        binding.findInput.requestFocus()
        binding.findInput.selectAll()
    }

    private fun hideFindBar() {
        binding.findBar.visibility = View.GONE
        findText = ""
        binding.webView.clearMatches()
    }

    private fun findNext() {
        if (findText.isEmpty()) return
        binding.webView.findNext(true)
    }

    private fun findPrev() {
        if (findText.isEmpty()) return
        binding.webView.findNext(false)
    }

    /** Muat URL dari luar (mis. hasil pindaian QR). */
    fun loadUrl(url: String) {
        var u = url.trim()
        if (u.isEmpty()) return
        if (!u.startsWith("http://") && !u.startsWith("https://")) u = "https://$u"
        activeTab?.let { it.isStartPage = false; it.url = u }
        showStartPage(false)
        _binding?.webView?.loadUrl(u)
    }

    /** Evaluasi JS dengan nilai balik (WebView evaluateJavascript).
     * Hasil string dibungkus tanda kutip JSON oleh WebView — dibuka
     * dengan JSONObject.quote-unwrap di pemanggil bila perlu. */
    fun evalAsync(js: String, onResult: (String?) -> Unit) {
        _binding?.webView?.evaluateJavascript(js, onResult)
    }

    /** Isi otomatis kata sandi untuk host halaman saat ini. */
    private fun autofillForCurrentHost() {
        val url = currentUrl
        val host = try { android.net.Uri.parse(url).host ?: "" } catch (_: Exception) { "" }
        if (host.isEmpty()) {
            binding.addressBar.hint = "Tidak ada halaman yang dibuka."
            return
        }
        val entries = PasswordStore.forHost(host)
        if (entries.isEmpty()) {
            binding.addressBar.hint = "Tidak ada kata sandi tersimpan untuk $host."
            return
        }
        _binding?.webView?.evaluateJavascript(AutofillScript.build(entries[0]), null)
        binding.addressBar.hint = "Kata sandi diisi untuk " + entries[0].site + "."
    }

    private fun navigate() {
        val text = binding.addressBar.text.toString().trim()
        if (text.isEmpty()) return
        val settings = MdmSettings(requireContext())
        val url = SearchEngine.resolveAddressInput(text, settings.searchEngine) ?: return
        activeTab?.let { it.isStartPage = false }
        showStartPage(false)
        binding.webView.loadUrl(url)
    }

    // --- Halaman awal / favorit / daftar bacaan / cetak / zoom (v0.7.0, port iOS) ---

    /** Terapkan zoom per situs + perbaikan viewport pinch-zoom (port iOS applyZoom). */
    private fun applyZoomFor(url: String) {
        val host = SiteSettingsStore.hostOf(url) ?: return
        val settings = MdmSettings(requireContext())
        val map = SiteZoom.mapFromJson(settings.siteZoomJson)
        val scale = SiteZoom.zoomScaleFor(host, map)
        binding.webView.evaluateJavascript(SiteZoom.applyZoomScript(scale), null)
        try {
            binding.webView.evaluateJavascript(SiteZoom.pinchZoomScript(requireContext()), null)
        } catch (_: Exception) {
            // pinch-zoom.js tidak ikut ter-copy: zoom tetap jalan.
        }
    }

    private fun loadBookmarks(): MutableList<Bookmark> {
        return try {
            val arr = org.json.JSONArray(MdmSettings(requireContext()).bookmarksJson)
            (0 until arr.length()).map { i ->
                val o = arr.getJSONObject(i)
                Bookmark(o.optString("id"), o.optString("title", ""), o.optString("url", ""))
            }.toMutableList()
        } catch (_: Exception) {
            mutableListOf()
        }
    }

    private fun saveBookmarks(marks: List<Bookmark>) {
        val arr = org.json.JSONArray()
        for (m in marks) {
            arr.put(org.json.JSONObject().apply {
                put("id", m.id); put("title", m.title); put("url", m.url)
            })
        }
        MdmSettings(requireContext()).bookmarksJson = arr.toString()
    }

    private fun addBookmark() {
        val tab = activeTab
        val url = tab?.url
        if (url.isNullOrBlank() || tab.isStartPage) {
            binding.addressBar.hint = "Buka dulu halaman web untuk disimpan ke favorit."
            return
        }
        val marks = loadBookmarks()
        if (marks.any { it.url == url }) {
            binding.addressBar.hint = "Sudah ada di favorit."
            return
        }
        marks.add(Bookmark(UUID.randomUUID().toString(), tab.title, url))
        saveBookmarks(marks)
        binding.addressBar.hint = "Ditambahkan ke favorit."
    }

    private fun showAddBookmarkDialog() {
        val ctx = requireContext()
        val box = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 24, 48, 24)
        }
        val titleInput = android.widget.EditText(ctx).apply { hint = "Judul" }
        val urlInput = android.widget.EditText(ctx).apply {
            hint = "URL"
            setText(if (activeTab?.isStartPage == true) "" else (activeTab?.url ?: ""))
        }
        box.addView(titleInput)
        box.addView(urlInput)
        AlertDialog.Builder(ctx)
            .setTitle("Tambah favorit")
            .setView(box)
            .setPositiveButton("Simpan") { _, _ ->
                var url = urlInput.text.toString().trim()
                if (url.isEmpty()) return@setPositiveButton
                if (!url.startsWith("http", ignoreCase = true)) url = "https://$url"
                val marks = loadBookmarks()
                if (marks.any { it.url == url }) return@setPositiveButton
                marks.add(Bookmark(UUID.randomUUID().toString(), titleInput.text.toString().trim().ifEmpty { url }, url))
                saveBookmarks(marks)
                if (activeTab?.isStartPage == true) buildStartPage()
            }
            .setNegativeButton("Batal", null)
            .show()
    }

    private fun printPage() {
        val tab = activeTab
        val url = tab?.url
        if (url.isNullOrBlank() || tab.isStartPage) {
            binding.addressBar.hint = "Buka dulu halaman web untuk mencetak."
            return
        }
        val jobName = (tab.title.ifBlank { "Halaman" }) + " — MDM"
        val printManager = requireContext().getSystemService(android.content.Context.PRINT_SERVICE)
            as android.print.PrintManager
        val adapter = binding.webView.createPrintDocumentAdapter(jobName)
        printManager.print(jobName, adapter, android.print.PrintAttributes.Builder().build())
    }

    /** Muat favicon via layanan Google s2 (port iOS FaviconView); gagal = globe. */
    private fun faviconView(host: String?, sizeDp: Int): View {
        val ctx = requireContext()
        val row = LinearLayout(ctx).apply {
            orientation = LinearLayout.HORIZONTAL
            gravity = android.view.Gravity.CENTER_VERTICAL
        }
        val globe = TextView(ctx).apply { text = "🌐"; textSize = 18f }
        row.addView(globe)
        if (host.isNullOrBlank()) return row
        val img = android.widget.ImageView(ctx).apply {
            layoutParams = LinearLayout.LayoutParams(
                (sizeDp * resources.displayMetrics.density).toInt(),
                (sizeDp * resources.displayMetrics.density).toInt()
            )
        }
        row.addView(img)
        Thread {
            try {
                val conn = java.net.URL(StartPageData.faviconUrl(host)).openConnection()
                    as java.net.HttpURLConnection
                conn.connectTimeout = 8000
                conn.readTimeout = 8000
                val bmp = android.graphics.BitmapFactory.decodeStream(conn.inputStream)
                conn.disconnect()
                if (bmp != null && isAdded) {
                    requireActivity().runOnUiThread { img.setImageBitmap(bmp) }
                }
            } catch (_: Exception) {
                // favicon gagal: globe tetap tampil.
            }
        }.start()
        return row
    }

    private fun sectionTitle(text: String): TextView {
        return TextView(requireContext()).apply {
            this.text = text
            textSize = 17f
            setTypeface(typeface, android.graphics.Typeface.BOLD)
            setPadding(0, 24, 0, 8)
        }
    }

    /** Bangun ulang isi halaman awal dari bookmark + riwayat + daftar bacaan. */
    private fun buildStartPage() {
        val ctx = requireContext()
        val content = binding.startPageContent
        content.removeAllViews()
        val settings = MdmSettings(ctx)
        val history = BrowserHistoryStore.load(ctx)
        val reading = ReadingListStore.load(ctx)

        val searchRow = LinearLayout(ctx).apply {
            orientation = LinearLayout.HORIZONTAL
            setPadding(0, 0, 0, 16)
        }
        val searchInput = android.widget.EditText(ctx).apply {
            hint = "Cari dengan ${settings.searchEngine}…"
            layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
            setOnEditorActionListener { _, _, _ ->
                startPageSearch(text.toString())
                true
            }
        }
        searchRow.addView(searchInput)
        val engineSpinner = android.widget.Spinner(ctx).apply {
            adapter = android.widget.ArrayAdapter(ctx, android.R.layout.simple_spinner_dropdown_item, SearchEngine.ALL)
            setSelection(maxOf(0, SearchEngine.ALL.indexOf(settings.searchEngine)))
            onItemSelectedListener = object : android.widget.AdapterView.OnItemSelectedListener {
                override fun onItemSelected(parent: android.widget.AdapterView<*>?, view: View?, pos: Int, id: Long) {
                    val s = MdmSettings(ctx)
                    s.searchEngine = SearchEngine.ALL[pos]
                    searchInput.hint = "Cari dengan ${s.searchEngine}…"
                }
                override fun onNothingSelected(parent: android.widget.AdapterView<*>?) {}
            }
        }
        searchRow.addView(engineSpinner)
        val voiceBtn = Button(ctx).apply {
            text = "🎙"
            setOnClickListener { onVoiceSearchButton(searchInput) }
        }
        searchRow.addView(voiceBtn)
        content.addView(searchRow)

        val sections = try {
            val arr = org.json.JSONArray(settings.startPageSectionsJson)
            (0 until arr.length()).map { i ->
                val o = arr.getJSONObject(i)
                StartPageSectionConfig(o.optString("id"), o.optBoolean("visible", true))
            }
        } catch (_: Exception) {
            StartPageSections.ORDER.map { StartPageSectionConfig(it, true) }
        }
        for (section in sections) {
            if (!section.visible) continue
            when (section.id) {
                "favorites" -> buildFavoritesSection(content, settings)
                "privacy" -> buildPrivacySection(content, settings, history)
                "reading" -> buildReadingSection(content, reading)
                "recent" -> buildHistorySection(content, "Terakhir Dikunjungi", StartPageData.recentItems(history)) { StartPageData.relativeDayString(it.date) }
                "frequent" -> {
                    val freq = StartPageData.frequentItems(history)
                    buildHistorySection(content, "Sering Dikunjungi", freq.map { it.first }) { e ->
                        "${freq.firstOrNull { it.first.id == e.id }?.second ?: 0} kunjungan"
                    }
                }
                "recommended" -> buildRecommendedSection(content)
            }
        }
        content.addView(TextView(ctx).apply {
            text = "Seksi halaman awal diatur di tab Tools → Pengaturan."
            setTextColor(0xFF888888.toInt())
            setPadding(0, 24, 0, 0)
        })
    }

    private fun startPageSearch(query: String) {
        val url = SearchEngine.resolveAddressInput(query, MdmSettings(requireContext()).searchEngine) ?: return
        activeTab?.let { it.isStartPage = false }
        showStartPage(false)
        binding.webView.loadUrl(url)
    }

    private fun buildFavoritesSection(content: LinearLayout, settings: MdmSettings) {
        val ctx = requireContext()
        val header = LinearLayout(ctx).apply { orientation = LinearLayout.HORIZONTAL }
        header.addView(sectionTitle("Situs Favorit"))
        header.addView(Button(ctx).apply {
            text = if (editingFavorites) "Selesai" else "Edit"
            setOnClickListener {
                editingFavorites = !editingFavorites
                buildStartPage()
            }
        })
        content.addView(header)
        val marks = loadBookmarks()
        val visible = if (showAllFavorites) marks else marks.take(8)
        val grid = android.widget.GridLayout(ctx).apply {
            columnCount = 4
            rowCount = (visible.size + 2) / 4
        }
        for (mark in visible) {
            val host = StartPageData.hostOf(mark.url) ?: ""
            val tile = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                gravity = android.view.Gravity.CENTER_HORIZONTAL
                isClickable = true
                setBackgroundResource(android.R.drawable.list_selector_background)
                setPadding(12, 12, 12, 12)
                addView(faviconView(host, 54))
                addView(TextView(ctx).apply {
                    text = mark.title
                    maxLines = 1
                    ellipsize = android.text.TextUtils.TruncateAt.END
                })
                setOnClickListener { if (!editingFavorites) startPageSearch(mark.url) }
                if (editingFavorites) {
                    setOnLongClickListener {
                        val m = loadBookmarks().toMutableList()
                        m.removeAll { it.id == mark.id }
                        saveBookmarks(m)
                        buildStartPage()
                        true
                    }
                }
            }
            grid.addView(tile)
        }
        val addTile = Button(ctx).apply {
            text = "＋ Tambah"
            setOnClickListener { showAddBookmarkDialog() }
        }
        grid.addView(addTile)
        content.addView(grid)
        if (marks.size > 8) {
            content.addView(Button(ctx).apply {
                text = if (showAllFavorites) "Lebih Sedikit" else "Lihat Semua (${marks.size})"
                setOnClickListener {
                    showAllFavorites = !showAllFavorites
                    buildStartPage()
                }
            })
        }
        if (editingFavorites) {
            content.addView(TextView(ctx).apply {
                text = "Tekan lama favorit untuk menghapusnya."
                setTextColor(0xFF888888.toInt())
            })
        }
    }

    private fun buildPrivacySection(content: LinearLayout, settings: MdmSettings, history: List<BrowserHistoryEntry>) {
        val hosts = StartPageData.distinctHostsLast7Days(history)
        // AdBlock: status dari userscript bawaan adblock.js (cosmetic hiding).
        val on = UserscriptManager(requireContext()).let {
            it.load()
            it.enabledBuiltinFiles().contains("adblock.js")
        }
        val text = if (on) {
            "🛡 AdBlock aktif — iklan disembunyikan di halaman (permintaan iklan tetap dimuat di latar). Dalam tujuh hari terakhir kamu mengunjungi $hosts situs web."
        } else {
            "🛡 Dalam tujuh hari terakhir kamu mengunjungi $hosts situs web. AdBlock nonaktif — nyalakan untuk menyembunyikan iklan."
        }
        content.addView(TextView(requireContext()).apply {
            this.text = text
            setPadding(0, 16, 0, 8)
        })
    }

    private fun buildReadingSection(content: LinearLayout, reading: List<ReadingListItem>) {
        val ctx = requireContext()
        val header = LinearLayout(ctx).apply { orientation = LinearLayout.HORIZONTAL }
        header.addView(sectionTitle("Daftar Bacaan"))
        header.addView(Button(ctx).apply {
            text = "Lihat semua"
            setOnClickListener { showReadingListDialog() }
        })
        content.addView(header)
        if (reading.isEmpty()) {
            content.addView(TextView(ctx).apply {
                text = "Belum ada — simpan halaman lewat tombol 📚 di address bar."
                setTextColor(0xFF888888.toInt())
            })
            return
        }
        for (item in reading.take(4)) content.addView(readingRow(item))
    }

    private fun readingRow(item: ReadingListItem): View {
        val ctx = requireContext()
        val host = StartPageData.hostOf(item.url) ?: item.url
        val row = LinearLayout(ctx).apply {
            orientation = LinearLayout.HORIZONTAL
            isClickable = true
            setBackgroundResource(android.R.drawable.list_selector_background)
            setPadding(16, 12, 16, 12)
            addView(faviconView(host, 28))
            val texts = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
                setPadding(16, 0, 0, 0)
                addView(TextView(ctx).apply {
                    text = item.title.ifEmpty { item.url }
                    maxLines = 1
                    ellipsize = android.text.TextUtils.TruncateAt.END
                })
                addView(TextView(ctx).apply {
                    text = host
                    textSize = 13f
                    setTextColor(0xFF888888.toInt())
                })
            }
            addView(texts)
            setOnClickListener {
                ReadingListStore.markRead(ctx, item.id, true)
                startPageSearch(item.url)
            }
        }
        return row
    }

    private fun buildHistorySection(
        content: LinearLayout, title: String,
        items: List<BrowserHistoryEntry>, footnote: (BrowserHistoryEntry) -> String
    ) {
        val ctx = requireContext()
        content.addView(sectionTitle(title))
        if (items.isEmpty()) {
            content.addView(TextView(ctx).apply {
                text = "Belum ada riwayat."
                setTextColor(0xFF888888.toInt())
            })
            return
        }
        for (entry in items) {
            val host = StartPageData.hostOf(entry.url) ?: entry.url
            val row = LinearLayout(ctx).apply {
                orientation = LinearLayout.HORIZONTAL
                isClickable = true
                setBackgroundResource(android.R.drawable.list_selector_background)
                setPadding(16, 12, 16, 12)
                addView(faviconView(host, 44))
                val texts = LinearLayout(ctx).apply {
                    orientation = LinearLayout.VERTICAL
                    layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
                    setPadding(16, 0, 0, 0)
                    addView(TextView(ctx).apply {
                        text = entry.title.ifEmpty { host }
                        maxLines = 1
                        ellipsize = android.text.TextUtils.TruncateAt.END
                    })
                    addView(TextView(ctx).apply {
                        text = host
                        textSize = 13f
                        setTextColor(0xFF888888.toInt())
                    })
                    addView(TextView(ctx).apply {
                        text = footnote(entry)
                        textSize = 13f
                        setTextColor(0xFF888888.toInt())
                    })
                }
                addView(texts)
                setOnClickListener { startPageSearch(entry.url) }
            }
            content.addView(row)
        }
    }

    private fun buildRecommendedSection(content: LinearLayout) {
        val ctx = requireContext()
        content.addView(sectionTitle("Rekomendasi"))
        for ((title, host, url) in StartPageData.RECOMMENDED_SITES) {
            val row = LinearLayout(ctx).apply {
                orientation = LinearLayout.HORIZONTAL
                isClickable = true
                setBackgroundResource(android.R.drawable.list_selector_background)
                setPadding(16, 12, 16, 12)
                addView(faviconView(host, 28))
                val texts = LinearLayout(ctx).apply {
                    orientation = LinearLayout.VERTICAL
                    layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
                    setPadding(16, 0, 0, 0)
                    addView(TextView(ctx).apply { text = title })
                    addView(TextView(ctx).apply {
                        text = host
                        textSize = 13f
                        setTextColor(0xFF888888.toInt())
                    })
                }
                addView(texts)
                setOnClickListener { startPageSearch(url) }
            }
            content.addView(row)
        }
    }

    // --- Daftar bacaan (dialog penuh, port iOS ReadingListView) ---
    private fun showReadingListDialog() {
        val ctx = requireContext()
        val box = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 24, 48, 24)
        }
        var dialog: AlertDialog? = null
        fun refresh() {
            box.removeAllViews()
            val addBtn = Button(ctx).apply {
                text = "＋ Simpan halaman ini"
                setOnClickListener {
                    val url = activeTab?.url
                    if (url.isNullOrBlank() || activeTab?.isStartPage == true) {
                        binding.addressBar.hint = "Buka dulu halaman web untuk disimpan ke daftar bacaan."
                        return@setOnClickListener
                    }
                    if (ReadingListStore.add(ctx, activeTab!!.title, url)) refresh()
                    else binding.addressBar.hint = "Sudah ada di daftar bacaan."
                }
            }
            box.addView(addBtn)
            val items = ReadingListStore.load(ctx).sortedByDescending { it.date }
            if (items.isEmpty()) {
                box.addView(TextView(ctx).apply {
                    text = "Daftar bacaan kosong."
                    setPadding(0, 16, 0, 0)
                })
            }
            for (item in items) {
                val row = LinearLayout(ctx).apply {
                    orientation = LinearLayout.HORIZONTAL
                    setPadding(0, 8, 0, 8)
                }
                val openBtn = Button(ctx).apply {
                    text = (item.title.ifEmpty { item.url }) + if (item.read) " ✓" else ""
                    layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
                    setOnClickListener {
                        ReadingListStore.markRead(ctx, item.id, true)
                        dialog?.dismiss()
                        startPageSearch(item.url)
                    }
                }
                row.addView(openBtn)
                row.addView(Button(ctx).apply {
                    text = if (item.read) "Belum dibaca" else "Sudah dibaca"
                    setOnClickListener {
                        ReadingListStore.markRead(ctx, item.id, !item.read)
                        refresh()
                    }
                })
                row.addView(Button(ctx).apply {
                    text = "🗑"
                    setOnClickListener {
                        ReadingListStore.remove(ctx, item.id)
                        refresh()
                    }
                })
                box.addView(row)
            }
            box.addView(Button(ctx).apply {
                text = "Hapus yang sudah dibaca"
                setOnClickListener {
                    ReadingListStore.clearRead(ctx)
                    refresh()
                }
            })
        }
        refresh()
        dialog = AlertDialog.Builder(ctx)
            .setTitle("Daftar Bacaan")
            .setView(box)
            .setPositiveButton("Tutup") { _, _ ->
                if (activeTab?.isStartPage == true) buildStartPage()
            }
            .create()
        dialog.show()
    }

    // --- Cari suara di halaman awal (v0.7.0, SpeechRecognizer sistem) ---
    private fun onVoiceSearchButton(searchInput: android.widget.EditText) {
        if (voiceListening) {
            speechRecognizer?.stopListening()
            voiceListening = false
            return
        }
        pendingVoiceSearch = searchInput
        if (!android.speech.SpeechRecognizer.isRecognitionAvailable(requireContext())) {
            android.widget.Toast.makeText(requireContext(), "Pengenalan suara tidak tersedia di perangkat ini.", android.widget.Toast.LENGTH_SHORT).show()
            return
        }
        if (androidx.core.content.ContextCompat.checkSelfPermission(
                requireContext(), android.Manifest.permission.RECORD_AUDIO
            ) != android.content.pm.PackageManager.PERMISSION_GRANTED
        ) {
            requestMicPermission.launch(android.Manifest.permission.RECORD_AUDIO)
            return
        }
        startVoiceSearch(searchInput)
    }

    private fun startVoiceSearch(searchInput: android.widget.EditText) {
        val ctx = requireContext()
        speechRecognizer?.destroy()
        speechRecognizer = android.speech.SpeechRecognizer.createSpeechRecognizer(ctx)
        speechRecognizer?.setRecognitionListener(object : android.speech.RecognitionListener {
            override fun onReadyForSpeech(params: Bundle?) {
                voiceListening = true
                android.widget.Toast.makeText(ctx, "Mendengarkan… ketuk 🎙 lagi untuk berhenti.", android.widget.Toast.LENGTH_SHORT).show()
            }
            override fun onResults(results: Bundle?) {
                val heard = results?.getStringArrayList(android.speech.SpeechRecognizer.RESULTS_RECOGNITION)?.firstOrNull()
                voiceListening = false
                if (!heard.isNullOrBlank()) {
                    searchInput.setText(heard)
                    startPageSearch(heard)
                }
            }
            override fun onError(error: Int) {
                voiceListening = false
                if (error != android.speech.SpeechRecognizer.ERROR_NO_MATCH) {
                    android.widget.Toast.makeText(ctx, "Cari suara gagal (kode $error).", android.widget.Toast.LENGTH_SHORT).show()
                }
            }
            override fun onBeginningOfSpeech() {}
            override fun onRmsChanged(rmsdB: Float) {}
            override fun onBufferReceived(buffer: ByteArray?) {}
            override fun onEndOfSpeech() { voiceListening = false }
            override fun onPartialResults(partialResults: Bundle?) {}
            override fun onEvent(eventType: Int, params: Bundle?) {}
        })
        val intent = android.content.Intent(android.speech.RecognizerIntent.ACTION_RECOGNIZE_SPEECH).apply {
            putExtra(android.speech.RecognizerIntent.EXTRA_LANGUAGE_MODEL,
                android.speech.RecognizerIntent.LANGUAGE_MODEL_FREE_FORM)
            putExtra(android.speech.RecognizerIntent.EXTRA_LANGUAGE, "id-ID")
            putExtra(android.speech.RecognizerIntent.EXTRA_MAX_RESULTS, 1)
        }
        speechRecognizer?.startListening(intent)
    }

    /** Unduh media terakhir yang terdeteksi bridge (slice 2). */
    private fun downloadLastMedia() {
        val json = lastMediaJson ?: run {
            binding.addressBar.hint = "Belum ada media terdeteksi di halaman ini."
            return
        }
        try {
            val obj = org.json.JSONObject(json)
            val url = obj.optString("url", "")
            val type = obj.optString("type", "video")
            if (url.isEmpty()) {
                binding.addressBar.hint = "Media terdeteksi tapi tanpa URL."
                return
            }
            val manager = (requireActivity() as MainActivity).downloadManager
            manager.enqueue(
                title = titleFromUrl(url),
                url = url,
                ext = extFromUrl(url),
                platformLabel = if (type == "video") "Video" else "Link"
            )
            binding.addressBar.hint = "Ditambahkan ke antrean."
            (requireActivity() as MainActivity).navigateToDownloads()
        } catch (_: Exception) {
            binding.addressBar.hint = "Media terakhir tidak bisa dibaca."
        }
    }

    private fun titleFromUrl(url: String): String {
        return try {
            val uri = android.net.Uri.parse(url)
            val last = uri.lastPathSegment?.substringBefore('?') ?: uri.host ?: "video"
            DownloadManager.sanitizeName(last.ifEmpty { "video" })
        } catch (_: Exception) {
            "video"
        }
    }

    private fun extFromUrl(url: String): String {
        return try {
            val path = android.net.Uri.parse(url).path ?: ""
            val dot = path.lastIndexOf('.')
            if (dot < 0) return ""
            val ext = path.substring(dot + 1)
            if (ext.length !in 1..5 || !ext.all { it.isLetterOrDigit() }) "" else ext.lowercase()
        } catch (_: Exception) {
            ""
        }
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }
}
