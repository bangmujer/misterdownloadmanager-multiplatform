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

    @SuppressLint("SetJavaScriptEnabled")
    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentBrowserBinding.inflate(inflater, container, false)
        val webView: WebView = binding.webView
        webView.settings.javaScriptEnabled = true
        webView.settings.domStorageEnabled = true
        webView.settings.mediaPlaybackRequiresUserGesture = false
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
            }
        }
        webView.webChromeClient = object : WebChromeClient() {
            override fun onProgressChanged(view: WebView, progress: Int) {
                binding.progressBar.visibility = View.VISIBLE
                binding.progressBar.progress = progress
            }
        }
        binding.goButton.setOnClickListener { navigate() }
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

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }
}
