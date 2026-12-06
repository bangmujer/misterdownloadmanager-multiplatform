package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import androidx.appcompat.app.AppCompatActivity
import androidx.fragment.app.Fragment
import androidx.fragment.app.FragmentManager
import com.bangmujer.misterdownloadmanager.databinding.ActivityMainBinding

/**
 * Shell Android native (Kotlin): 6 tab sama seperti Flutter
 * (Browser, Unduh, Riwayat, Musik, AI, Tools).
 * Browser = WebView sistem (Chromium). Satu DownloadManager dipakai
 * bersama Browser + Unduh + Riwayat (slice 2).
 */
class MainActivity : AppCompatActivity() {

    private lateinit var binding: ActivityMainBinding

    val downloadManager: DownloadManager by lazy { DownloadManager(applicationContext) }

    // Fragmen tab dipertahankan (hide/show, bukan replace) supaya WebView
    // browser TIDAK dimuat ulang tiap ganti tab — dan tab Forensik bisa
    // memanggil eval di WebView yang masih hidup (slice 5).
    private val tabFragments = mutableMapOf<Int, Fragment>()
    private var currentTabId = R.id.nav_browser

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)
        SecretStore.init(applicationContext)
        downloadManager.connections = MdmSettings(applicationContext).connections
        downloadManager.load()
        showTab(R.id.nav_browser)
        binding.bottomNav.setOnItemSelectedListener { item ->
            showTab(item.itemId)
            true
        }
    }

    private fun createTab(id: Int): Fragment = when (id) {
        R.id.nav_browser -> BrowserFragment()
        R.id.nav_downloads -> DownloadsFragment()
        R.id.nav_history -> HistoryFragment()
        R.id.nav_music -> PlaceholderFragment.newInstance("Musik", "Pemutar musik + shuffle/repeat.")
        R.id.nav_ai -> AiFragment()
        R.id.nav_tools -> ToolsFragment()
        else -> PlaceholderFragment.newInstance("?", "")
    }

    private fun showTab(id: Int) {
        // Tutup dulu halaman alat/forensik yang mungkin sedang terbuka.
        supportFragmentManager.popBackStackImmediate(null, FragmentManager.POP_BACK_STACK_INCLUSIVE)
        val fm = supportFragmentManager
        val tx = fm.beginTransaction()
        for ((_, f) in tabFragments) tx.hide(f)
        val f = tabFragments.getOrPut(id) { createTab(id) }
        if (!f.isAdded) tx.add(R.id.fragmentContainer, f) else tx.show(f)
        tx.commit()
        currentTabId = id
    }

    /** Fragmen Browser yang sedang hidup (untuk eval forensik). */
    fun browserFragment(): BrowserFragment? =
        tabFragments[R.id.nav_browser] as? BrowserFragment

    /** URL halaman browser saat ini (untuk alat AI page_info, v0.6.0). */
    fun currentBrowserUrl(): String = browserFragment()?.currentUrl ?: ""

    /** Fragmen Unduh yang sedang hidup (untuk fokus kotak Tempel Link). */
    fun downloadsFragment(): DownloadsFragment? =
        tabFragments[R.id.nav_downloads] as? DownloadsFragment

    /** Pindah ke tab Unduh + fokus kotak Tempel Link (tujuan kartu Terabox/YouTube/MEGA). */
    fun navigateToDownloadsAndFocusLink() {
        navigateToDownloads()
        downloadsFragment()?.focusLinkInput()
    }

    /** Buka halaman Forensik untuk URL browser saat ini (dari toolbar). */
    fun showForensics() {
        val f = ForensicsFragment()
        val tx = supportFragmentManager.beginTransaction()
        tabFragments[currentTabId]?.let { tx.hide(it) }
        tx.add(R.id.fragmentContainer, f)
        tx.addToBackStack("forensics")
        tx.commit()
    }

    /** Buka fragmen alat (Kata Sandi / QR / Userscript / Berbagi) di atas tab. */
    fun openTool(f: Fragment, tag: String) {
        val tx = supportFragmentManager.beginTransaction()
        tabFragments[currentTabId]?.let { tx.hide(it) }
        tx.add(R.id.fragmentContainer, f)
        tx.addToBackStack(tag)
        tx.commit()
    }

    /** Pindah ke tab Unduh (dipakai tombol "Unduh" di Browser). */
    fun navigateToDownloads() {
        binding.bottomNav.selectedItemId = R.id.nav_downloads
    }

    fun navigateToTools() {
        binding.bottomNav.selectedItemId = R.id.nav_tools
    }

    fun navigateToBrowser() {
        binding.bottomNav.selectedItemId = R.id.nav_browser
    }
}
