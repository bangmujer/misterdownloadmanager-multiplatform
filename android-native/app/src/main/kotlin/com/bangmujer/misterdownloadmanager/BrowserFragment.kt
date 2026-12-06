package com.bangmujer.misterdownloadmanager

import android.annotation.SuppressLint
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.webkit.WebChromeClient
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentBrowserBinding

/** Tab Browser: WebView sistem (Chromium) + address bar + tombol navigasi. */
class BrowserFragment : Fragment() {

    private var _binding: FragmentBrowserBinding? = null
    private val binding get() = _binding!!
    private var lastMediaJson: String? = null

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
        MdmJsBridge.attach(
            webView,
            onLog = { /* log halaman — dibuang di UI */ },
            onMedia = { json ->
                lastMediaJson = json
                binding.addressBar.hint = "Media: $json"
            },
            onShare = { json ->
                binding.addressBar.hint = "Share Terabox: $json"
            }
        )
        val injectionScript = MdmJsBridge.buildInjectionScript(requireContext())
        webView.webViewClient = object : WebViewClient() {
            override fun shouldOverrideUrlLoading(
                view: WebView, request: WebResourceRequest
            ): Boolean {
                binding.addressBar.setText(request.url.toString())
                return false
            }

            override fun onPageFinished(view: WebView, url: String) {
                binding.addressBar.setText(url)
                binding.progressBar.visibility = View.GONE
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
        }
        binding.goButton.setOnClickListener { navigate() }
        binding.downloadButton.setOnClickListener { downloadLastMedia() }
        binding.backButton.setOnClickListener { if (webView.canGoBack()) webView.goBack() }
        binding.forwardButton.setOnClickListener { if (webView.canGoForward()) webView.goForward() }
        binding.addressBar.setOnEditorActionListener { _, _, _ -> navigate(); true }
        if (savedInstanceState == null) webView.loadUrl("https://www.google.com")
        return binding.root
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
