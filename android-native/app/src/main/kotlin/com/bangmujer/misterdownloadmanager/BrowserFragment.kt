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
        var state: Bundle?
    )

    private val tabs = mutableListOf<BrowserTab>()
    private val closedTabs = ClosedTabStack()
    private var activeTab: BrowserTab? = null

    companion object {
        private const val HOME_URL = "https://www.google.com"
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
        binding.tabsButton.setOnClickListener { showTabSwitcher() }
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
        if (tab.state != null) {
            webView.restoreState(tab.state!!)
        } else {
            webView.loadUrl(tab.url)
        }
        binding.addressBar.setText(tab.url)
        binding.addressBar.hint = "Cari atau ketik URL"
        refreshTabsButton()
    }

    private fun newTab(url: String = HOME_URL) {
        saveActiveTabState()
        val tab = BrowserTab(UUID.randomUUID().toString(), "Tab baru", url, null)
        tabs.add(tab)
        activeTab = tab
        binding.webView.loadUrl(url)
        binding.addressBar.setText(url)
        refreshTabsButton()
    }

    private fun closeTab(tab: BrowserTab) {
        // Tab halaman awal tidak dicatat (ala iOS: tab start page tidak
        // pernah masuk tumpukan tab yang ditutup).
        if (tab.url != HOME_URL) closedTabs.record(tab.title, tab.url)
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

    /** Pengalih tab: daftar tab terbuka + tab baru + buka tab yang ditutup. */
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
        fun tabRow(title: String, url: String, onTap: () -> Unit, onClose: (() -> Unit)?) {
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
                text = title
                maxLines = 1
                ellipsize = android.text.TextUtils.TruncateAt.END
                setTypeface(typeface, android.graphics.Typeface.BOLD)
            })
            mid.addView(TextView(ctx).apply {
                text = url
                textSize = 13f
                setTextColor(0xFF888888.toInt())
                maxLines = 1
                ellipsize = android.text.TextUtils.TruncateAt.END
            })
            row.addView(mid)
            if (onClose != null) {
                row.addView(Button(ctx).apply {
                    text = "×"
                    setOnClickListener { dialog?.dismiss(); onClose() }
                })
            }
            row.setOnClickListener { dialog?.dismiss(); onTap() }
            box.addView(row)
        }
        sectionTitle("Tab terbuka (${tabs.size})")
        for (tab in tabs.toList()) {
            tabRow(tab.title, tab.url, onTap = { switchTab(tab) }, onClose = { closeTab(tab) })
        }
        box.addView(Button(ctx).apply {
            text = "+ Tab baru"
            setOnClickListener { dialog?.dismiss(); newTab() }
        })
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
