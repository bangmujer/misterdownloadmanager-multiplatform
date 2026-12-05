package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import androidx.appcompat.app.AppCompatActivity
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.ActivityMainBinding

/**
 * Shell Android native (Kotlin): 6 tab sama seperti Flutter
 * (Browser, Unduh, Riwayat, Musik, AI, Tools).
 * Browser = WebView sistem (Chromium). Slice scaffold: navigasi + browser jalan,
 * tab lain placeholder sampai slice port berikutnya.
 */
class MainActivity : AppCompatActivity() {

    private lateinit var binding: ActivityMainBinding

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        binding = ActivityMainBinding.inflate(layoutInflater)
        setContentView(binding.root)

        showFragment(BrowserFragment())
        binding.bottomNav.setOnItemSelectedListener { item ->
            when (item.itemId) {
                R.id.nav_browser -> showFragment(BrowserFragment())
                R.id.nav_downloads -> showFragment(PlaceholderFragment.newInstance("Unduh", "Antrean + progres unduhan."))
                R.id.nav_history -> showFragment(PlaceholderFragment.newInstance("Riwayat", "Riwayat unduhan + File Saya."))
                R.id.nav_music -> showFragment(PlaceholderFragment.newInstance("Musik", "Pemutar musik + shuffle/repeat."))
                R.id.nav_ai -> showFragment(PlaceholderFragment.newInstance("AI", "Asisten AI + lampiran."))
                R.id.nav_tools -> showFragment(PlaceholderFragment.newInstance("Tools", "QR, kata sandi, berbagi file WiFi, forensik."))
                else -> false
            }
            true
        }
    }

    private fun showFragment(f: Fragment) {
        supportFragmentManager.beginTransaction()
            .replace(R.id.fragmentContainer, f)
            .commit()
    }
}
