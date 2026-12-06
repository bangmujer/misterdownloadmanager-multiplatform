package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import androidx.appcompat.app.AppCompatActivity
import androidx.fragment.app.Fragment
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

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)

        downloadManager.load()
        showFragment(BrowserFragment())
        binding.bottomNav.setOnItemSelectedListener { item ->
            when (item.itemId) {
                R.id.nav_browser -> showFragment(BrowserFragment())
                R.id.nav_downloads -> showFragment(DownloadsFragment())
                R.id.nav_history -> showFragment(HistoryFragment())
                R.id.nav_music -> showFragment(PlaceholderFragment.newInstance("Musik", "Pemutar musik + shuffle/repeat."))
                R.id.nav_ai -> showFragment(PlaceholderFragment.newInstance("AI", "Asisten AI + lampiran."))
                R.id.nav_tools -> showFragment(PlaceholderFragment.newInstance("Tools", "QR, kata sandi, berbagi file WiFi, forensik."))
                else -> false
            }
            true
        }
    }

    /** Pindah ke tab Unduh (dipakai tombol "Unduh" di Browser). */
    fun navigateToDownloads() {
        binding.bottomNav.selectedItemId = R.id.nav_downloads
    }

    private fun showFragment(f: Fragment) {
        supportFragmentManager.beginTransaction()
            .replace(R.id.fragmentContainer, f)
            .commit()
    }
}
