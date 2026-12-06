package com.bangmujer.misterdownloadmanager

import android.annotation.SuppressLint
import android.app.AlertDialog
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentBrowserBinding
import java.util.UUID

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
        var groupId: String? = null
    )

    private val tabs = mutableListOf<BrowserTab>()
    private val closedTabs = ClosedTabStack()
    private var activeTab: BrowserTab? = null
    private var findText = ""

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
        val webView: WebView = binding.webView
        webView.settings.javaScriptEnabled = true
        webView.settings.domStorageEnabled = true
        webView.settings.mediaPlaybackRequiresUserGesture = false
        // Bridge JS → Kotlin (MdmLog/MdmMedia/MdmShare) + skrip bersama MDM.
        // MdmLog: pertama forensik (rekaman jaringan dll.), sisanya log biasa.
        MdmJsBridge.attach(
            webView,
            onLog = { msg -> ForensicStore.recordFromJson(msg) },
            onMedia = { json ->
                lastMediaJson = json
                binding.addressBar.hint = "Media: $json"
            },
            onShare = { json ->
                binding.addressBar.hint = "Share Terabox: $json"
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
                }
                // v0.6.0: terapkan pengaturan situs untuk host ini.
                applySiteSettingsFor(url)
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
            val tab = BrowserTab(UUID.randomUUID().toString(), "Tab baru", HOME_URL, null)
            tabs.add(tab)
            activeTab = tab
            webView.loadUrl(HOME_URL)
        }
        refreshTabsButton()
        return binding.root
    }

    val currentUrl: String get() = _binding?.webView?.url ?: ""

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
        if (tab.state != null) {
            webView.restoreState(tab.state!!)
        } else {
            webView.loadUrl(tab.url)
        }
        binding.addressBar.setText(tab.url)
        binding.addressBar.hint = if (tab.isIncognito) "Incognito — tanpa cache" else "Cari atau ketik URL"
        applySiteSettingsFor(tab.url)
        refreshTabsButton()
    }

    private fun newTab(url: String = HOME_URL, incognito: Boolean = false, groupId: String? = null) {
        saveActiveTabState()
        val tab = BrowserTab(UUID.randomUUID().toString(), "Tab baru", url, null, incognito, groupId)
        tabs.add(tab)
        activeTab = tab
        binding.webView.settings.cacheMode = if (incognito) {
            android.webkit.WebSettings.LOAD_NO_CACHE
        } else {
            android.webkit.WebSettings.LOAD_DEFAULT
        }
        binding.webView.loadUrl(url)
        binding.addressBar.setText(url)
        binding.addressBar.hint = if (incognito) "Incognito — tanpa cache" else "Cari atau ketik URL"
        refreshTabsButton()
    }

    private fun closeTab(tab: BrowserTab) {
        // Tab halaman awal tidak dicatat (ala iOS: tab start page tidak
        // pernah masuk tumpukan tab yang ditutup). Tab incognito juga tidak
        // dicatat (v0.6.0).
        if (!tab.isIncognito && tab.url != HOME_URL) closedTabs.record(tab.title, tab.url)
        if (tab.isIncognito) binding.webView.clearCache(true)
        if (tabs.size == 1) {
            // Tab terakhir: reset jadi halaman awal yang segar (ala iOS),
            // bukan menutup aplikasi.
            tab.state = null
            tab.url = HOME_URL
            tab.title = "Tab baru"
            activeTab = tab
            binding.webView.loadUrl(HOME_URL)
            binding.addressBar.setText(HOME_URL)
            refreshTabsButton()
            return
        }
        val idx = tabs.indexOf(tab)
        val wasActive = tab == activeTab
        tabs.remove(tab)
        if (wasActive) switchTab(tabs[maxOf(0, idx - 1)]) else refreshTabsButton()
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

    // --- Terjemah halaman (v0.6.0, port iOS) ---

    private fun translatePage() {
        val url = currentUrl
        if (url.isEmpty() || !url.startsWith("http")) {
            binding.addressBar.hint = "Buka dulu halaman web untuk diterjemahkan."
            return
        }
        val lang = MdmSettings(requireContext()).translateTargetLang
        newTab(TranslateHelper.buildUrl(url, lang))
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
        var url = binding.addressBar.text.toString().trim()
        if (url.isEmpty()) return
        if (!url.startsWith("http://") && !url.startsWith("https://")) url = "https://$url"
        binding.webView.loadUrl(url)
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
