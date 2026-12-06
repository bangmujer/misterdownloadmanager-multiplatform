package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.EditText
import android.widget.GridLayout
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.core.widget.addTextChangedListener
import androidx.fragment.app.Fragment
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import com.bangmujer.misterdownloadmanager.databinding.FragmentToolsBinding

/**
 * Tab Tools: workspace kategori + kartu (paritas iOS v1.1.20 MacToolsView,
 * adaptasi Material). Kategori Semua/Unduhan/Developer/Privasi/Jaringan +
 * cari + grid kartu (min 2 kolom). Hanya tujuan yang BENAR-BENAR ada yang
 * ditampilkan (aturan iOS: tanpa placeholder) — Musik (slice 4 parkir),
 * Tambah Torrent (tidak ada UI tambah torrent), Remote Control, API Tester,
 * DevTools, dan Proxy & DNS tidak ada di sini. Pengaturan (koneksi, ndus,
 * Cobalt, kunci Debrid — baru di v0.5.0) tetap di bawah grid kartu.
 */
class ToolsFragment : Fragment() {
    private var _binding: FragmentToolsBinding? = null
    private val binding get() = _binding!!

    private val platformNotes = listOf(
        "Terabox" to "Daftar file butuh login. Isi cookie ndus sekali di bawah ini; tanpa login, unduhan video masih bisa lewat segmen HLS.",
        "MEGA" to "Link publik saja (tanpa akun). File dan folder di-resolve lalu diunduh dengan dekripsi AES-128-CTR; kuota gratis 509 menghentikan unduhan dengan pesan jelas.",
        "YouTube" to "Video + audio diunduh lalu digabung jadi satu .mp4 (H.264). Baris made-for-kids tidak bisa diambil tanpa login.",
        "Facebook / Instagram / Threads / X / TikTok" to "Diambil lewat server Cobalt. Kalau server bawaan mati, ganti instansinya di bawah ini.",
        "Dropbox / Google Drive / MediaFire / PixelDrain / GoFile" to "Link file langsung di-resolve ke URL unduhan final, termasuk token konfirmasi Google Drive.",
        "Short link" to "bit.ly, ouo.io, linkvertise, dan pemendek lain di-follow sampai ke link final sebelum diunduh."
    )

    private data class ToolCard(
        val icon: String,
        val title: String,
        val subtitle: String,
        val category: String,
        val pill: String?,
        val onClick: () -> Unit
    )

    private var toolCategory: String? = null
    private var toolQuery = ""
    private val debridInputs = mutableMapOf<DebridService, EditText>()
    // v0.7.0: mesin pencari + seksi halaman awal (port iOS).
    private var engineSpinner: android.widget.Spinner? = null
    private val sectionChecks = mutableMapOf<String, android.widget.CheckBox>()

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentToolsBinding.inflate(inflater, container, false)
        val settings = MdmSettings(requireContext())
        val activity = requireActivity() as MainActivity

        // --- Workspace: kategori + cari + kartu ---
        val categoryChips = binding.categoryChips
        categoryChips.isSingleSelection = true
        categoryChips.isSelectionRequired = true
        val categories = listOf(
            "Semua" to null,
            "Unduhan" to "Unduhan",
            "Developer" to "Developer",
            "Privasi" to "Privasi",
            "Jaringan" to "Jaringan"
        )
        for ((label, cat) in categories) {
            val chip = Chip(requireContext()).apply {
                text = label
                isCheckable = true
                isChecked = cat == null
                setOnCheckedChangeListener { _, checked ->
                    if (checked) {
                        toolCategory = cat
                        refreshToolsCards()
                    }
                }
            }
            categoryChips.addView(chip)
        }
        binding.toolsSearchInput.addTextChangedListener { text ->
            toolQuery = text?.toString()?.trim() ?: ""
            refreshToolsCards()
        }

        // --- Pengaturan: koneksi + ndus + Cobalt + kunci Debrid ---
        val connButtons = mapOf(
            8 to binding.conn8, 16 to binding.conn16, 32 to binding.conn32,
            48 to binding.conn48, 60 to binding.conn60
        )
        for ((n, btn) in connButtons) {
            btn.setOnCheckedChangeListener { _, checked ->
                if (!checked) return@setOnCheckedChangeListener
                settings.connections = n
                activity.downloadManager.connections = n
                Toast.makeText(requireContext(), "Koneksi paralel: $n", Toast.LENGTH_SHORT).show()
            }
        }
        binding.connectionsGroup.check(
            when (settings.connections) {
                8 -> R.id.conn8
                16 -> R.id.conn16
                48 -> R.id.conn48
                60 -> R.id.conn60
                else -> R.id.conn32
            }
        )

        binding.ndusInput.setText(settings.teraboxNdus ?: "")
        binding.cobaltInput.setText(settings.cobaltInstance)
        for (service in DebridService.values()) {
            val label = TextView(requireContext()).apply {
                text = service.label
                setTypeface(null, android.graphics.Typeface.BOLD)
                setPadding(0, 16, 0, 0)
            }
            binding.debridKeysContainer.addView(label)
            val input = EditText(requireContext()).apply {
                hint = "Kunci API ${service.label}"
                setText(settings.debridKey(service) ?: "")
            }
            debridInputs[service] = input
            binding.debridKeysContainer.addView(input)
        }
        binding.saveSettingsButton.setOnClickListener {
            settings.teraboxNdus = binding.ndusInput.text.toString().trim().ifEmpty { null }
            settings.cobaltInstance = binding.cobaltInput.text.toString().trim().ifEmpty { "api.cobalt.tools" }
            for ((service, input) in debridInputs) {
                settings.setDebridKey(service, input.text.toString().trim().ifEmpty { null })
            }
            // v0.7.0: simpan mesin pencari + seksi halaman awal.
            engineSpinner?.let { settings.searchEngine = SearchEngine.ALL.getOrElse(it.selectedItemPosition) { "Google" } }
            if (sectionChecks.isNotEmpty()) {
                val arr = org.json.JSONArray()
                for (id in StartPageSections.ORDER) {
                    val visible = sectionChecks[id]?.isChecked ?: true
                    arr.put(org.json.JSONObject().apply {
                        put("id", id); put("visible", visible)
                    })
                }
                settings.startPageSectionsJson = arr.toString()
            }
            refreshToolsCards()
            Toast.makeText(requireContext(), "Pengaturan disimpan.", Toast.LENGTH_SHORT).show()
        }

        // --- Halaman awal (v0.7.0): mesin pencari + seksi ---
        val startPageTitle = TextView(requireContext()).apply {
            text = "Halaman awal"
            setTypeface(null, android.graphics.Typeface.BOLD)
            setPadding(0, 24, 0, 0)
        }
        binding.debridKeysContainer.addView(startPageTitle)
        val engineLabel = TextView(requireContext()).apply { text = "Mesin pencari" }
        binding.debridKeysContainer.addView(engineLabel)
        engineSpinner = android.widget.Spinner(requireContext()).apply {
            adapter = android.widget.ArrayAdapter(
                requireContext(), android.R.layout.simple_spinner_dropdown_item, SearchEngine.ALL
            )
            setSelection(maxOf(0, SearchEngine.ALL.indexOf(settings.searchEngine)))
        }
        binding.debridKeysContainer.addView(engineSpinner)
        val sectionsLabel = TextView(requireContext()).apply {
            text = "Seksi halaman awal"
            setPadding(0, 16, 0, 0)
        }
        binding.debridKeysContainer.addView(sectionsLabel)
        val savedSections = try {
            val arr = org.json.JSONArray(settings.startPageSectionsJson)
            (0 until arr.length()).associate { i ->
                val o = arr.getJSONObject(i)
                o.optString("id") to o.optBoolean("visible", true)
            }
        } catch (_: Exception) {
            emptyMap()
        }
        for (id in StartPageSections.ORDER) {
            val check = android.widget.CheckBox(requireContext()).apply {
                text = StartPageSections.TITLES[id] ?: id
                isChecked = savedSections[id] ?: true
            }
            sectionChecks[id] = check
            binding.debridKeysContainer.addView(check)
        }
        val clearBrowserHistoryButton = android.widget.Button(requireContext()).apply {
            text = "Hapus riwayat browser (${BrowserHistoryStore.load(requireContext()).size})"
            setOnClickListener {
                BrowserHistoryStore.clear(requireContext())
                text = "Hapus riwayat browser (0)"
                isEnabled = false
                Toast.makeText(requireContext(), "Riwayat browser dihapus.", Toast.LENGTH_SHORT).show()
            }
        }
        binding.debridKeysContainer.addView(clearBrowserHistoryButton)

        for ((name, note) in platformNotes) {
            val title = TextView(requireContext())
            title.text = name
            title.setTypeface(null, android.graphics.Typeface.BOLD)
            title.setPadding(0, 16, 0, 0)
            binding.platformNotes.addView(title)
            val body = TextView(requireContext())
            body.text = note
            body.setTextColor(0xFF888888.toInt())
            binding.platformNotes.addView(body)
        }

        refreshClearHistoryButton()
        binding.clearHistoryButton.setOnClickListener {
            HistoryStore.clear(requireContext())
            refreshClearHistoryButton()
            Toast.makeText(requireContext(), "Riwayat dihapus.", Toast.LENGTH_SHORT).show()
        }

        refreshToolsCards()
        return binding.root
    }

    private fun buildToolCards(): List<ToolCard> {
        val activity = requireActivity() as MainActivity
        val settings = MdmSettings(requireContext())
        val debridCount = DebridService.values().count { settings.debridKey(it) != null }
        return listOf(
            ToolCard("🎬", "Video Grabber", "Deteksi media di halaman → unduh.", "Unduhan", null) {
                activity.navigateToBrowser()
            },
            ToolCard("☁️", "Terabox", "Tempel link → resolve → unduh.", "Unduhan", null) {
                activity.navigateToDownloadsAndFocusLink()
            },
            ToolCard("▶️", "YouTube", "Tempel link video → unduh .mp4.", "Unduhan", null) {
                activity.navigateToDownloadsAndFocusLink()
            },
            ToolCard("🔶", "MEGA", "Tempel link publik → dekripsi + unduh.", "Unduhan", null) {
                activity.navigateToDownloadsAndFocusLink()
            },
            ToolCard("🔗", "Debrid", "Kunci API layanan debrid.", "Unduhan", "$debridCount/5 Key") {
                debridInputs.values.firstOrNull()?.requestFocus()
            },
            ToolCard("📋", "Log Diagnostik", "Rekaman jaringan + ekspor HAR / JSON / HTML.", "Developer", null) {
                activity.showForensics()
            },
            ToolCard("🔲", "Pindai QR", "Kamera + pilih gambar, atau ketik teks jadi QR.", "Developer", null) {
                activity.openTool(QrScannerFragment(), "qr")
            },
            ToolCard("🧪", "API Tester", "Kirim request HTTP, simpan + lihat respons.", "Developer", null) {
                activity.openTool(ApiTesterFragment(), "apitester")
            },
            ToolCard("🛠️", "DevTools", "Console + REPL, inspect elemen, network, storage.", "Developer", null) {
                activity.openTool(DevToolsFragment(), "devtools")
            },
            ToolCard("🚧", "Intercept", "Aturan intercept + breakpoint request fetch/XHR.", "Developer", null) {
                activity.openTool(InterceptRulesFragment(), "intercept")
            },
            ToolCard("🛡️", "AdBlock & Ekstensi", "Saklar script + impor .js.", "Privasi", null) {
                activity.openTool(UserscriptsFragment(), "userscripts")
            },
            ToolCard("🔑", "Kata Sandi", "Simpan + isi otomatis di browser.", "Privasi", null) {
                activity.openTool(PasswordsFragment(), "passwords")
            },
            ToolCard("💾", "Backup & Restore", "Satu file .tgz terenkripsi passphrase berisi semua data app.", "Data", null) {
                activity.openTool(BackupRestoreFragment(), "backup")
            },
            ToolCard("📶", "Bagikan via WiFi", "Server file LAN + kode QR untuk perangkat lain.", "Jaringan", null) {
                activity.openTool(FileSharingFragment(), "sharing")
            },
            ToolCard("🎛️", "Remote Control", "Tambah / jeda / lanjut unduhan dari perangkat lain di WiFi yang sama.", "Jaringan", null) {
                activity.openTool(FileSharingFragment(), "sharing")
            },
            ToolCard("🌐", "Proxy & DNS", "Proxy HTTP/SOCKS5 + DNS kustom (tersimpan).", "Jaringan", null) {
                showProxyDialog()
            }
        )
    }

    private fun refreshToolsCards() {
        if (_binding == null) return
        val ctx = requireContext()
        val grid = binding.toolsCardGrid
        grid.removeAllViews()
        for (card in buildToolCards()) {
            if (toolCategory != null && card.category != toolCategory) continue
            if (toolQuery.isNotEmpty() &&
                !card.title.contains(toolQuery, ignoreCase = true) &&
                !card.subtitle.contains(toolQuery, ignoreCase = true)
            ) continue
            val layout = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(24, 24, 24, 24)
                isClickable = true
                setBackgroundResource(android.R.drawable.list_selector_background)
                layoutParams = GridLayout.LayoutParams().apply {
                    width = 0
                    columnSpec = GridLayout.spec(GridLayout.UNDEFINED, 1f)
                }
            }
            layout.addView(TextView(ctx).apply {
                text = "${card.icon} ${card.title}"
                textSize = 15f
                setTypeface(typeface, android.graphics.Typeface.BOLD)
            })
            layout.addView(TextView(ctx).apply {
                text = card.subtitle
                textSize = 13f
                setTextColor(0xFF888888.toInt())
                setPadding(0, 6, 0, 0)
            })
            if (card.pill != null) {
                layout.addView(TextView(ctx).apply {
                    text = card.pill
                    textSize = 13f
                    setTypeface(typeface, android.graphics.Typeface.BOLD)
                    setTextColor(0xFF1565C0.toInt())
                    setPadding(0, 8, 0, 0)
                })
            }
            layout.setOnClickListener { card.onClick() }
            grid.addView(layout)
        }
    }

    /**
     * Proxy & DNS (Batch C, port iOS Models.swift): dialog pengaturan.
     * WebView Android TIDAK bisa memakai proxy per aplikasi — proxy di
     * sini dipakai klien HTTP internal (ApiTester); proxy browsing
     * pakai proxy sistem di Pengaturan WiFi. DNS kustom hanya tersimpan.
     */
    private fun showProxyDialog() {
        val ctx = requireContext()
        val settings = MdmSettings(ctx)
        val layout = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 24, 48, 24)
        }
        fun label(text: String) = TextView(ctx).apply { this.text = text; layout.addView(this) }
        fun edit(text: String, hint: String) = EditText(ctx).apply {
            setText(text); this.hint = hint; layout.addView(this)
        }
        val enableCheck = android.widget.CheckBox(ctx).apply {
            text = "Pakai proxy (klien HTTP internal)"
            isChecked = settings.proxyEnabled
            layout.addView(this)
        }
        label("Host proxy")
        val hostEdit = edit(settings.proxyHost, "proxy.contoh.com")
        label("Port")
        val portEdit = edit(settings.proxyPort.toString(), "8080")
        label("Jenis")
        val typeSpinner = android.widget.Spinner(ctx).apply {
            adapter = android.widget.ArrayAdapter(ctx, android.R.layout.simple_spinner_item, listOf("HTTP", "SOCKS5"))
            setSelection(if (settings.proxyType == "SOCKS5") 1 else 0)
            layout.addView(this)
        }
        label("DNS kustom (pisah koma, mis. 1.1.1.1, 8.8.8.8)")
        val dnsEdit = edit(settings.customDns, "1.1.1.1, 8.8.8.8")
        label("WebView tidak bisa memakai proxy per aplikasi — proxy browsing pakai proxy sistem di Pengaturan WiFi. DNS kustom hanya tersimpan di perangkat.")
        android.app.AlertDialog.Builder(ctx)
            .setTitle("Proxy & DNS")
            .setView(layout)
            .setPositiveButton("Simpan") { _, _ ->
                val port = portEdit.text.toString().trim().toIntOrNull()
                if (port == null || port <= 0 || port > 65535) {
                    Toast.makeText(ctx, "Port harus angka 1–65535.", Toast.LENGTH_SHORT).show()
                    return@setPositiveButton
                }
                settings.proxyEnabled = enableCheck.isChecked
                settings.proxyHost = hostEdit.text.toString().trim()
                settings.proxyPort = port
                settings.proxyType = if (typeSpinner.selectedItemPosition == 1) "SOCKS5" else "HTTP"
                settings.customDns = dnsEdit.text.toString().trim()
                ApiTesterSender.proxy = if (settings.proxyEnabled && settings.proxyHost.isNotBlank()) {
                    ApiProxy(settings.proxyHost, settings.proxyPort, settings.proxyType == "SOCKS5")
                } else null
                Toast.makeText(ctx, "Proxy & DNS tersimpan.", Toast.LENGTH_SHORT).show()
            }
            .setNegativeButton("Batal", null)
            .show()
    }

    private fun refreshClearHistoryButton() {
        val count = HistoryStore.load(requireContext()).size
        binding.clearHistoryButton.text = "Hapus semua riwayat ($count)"
        binding.clearHistoryButton.isEnabled = count > 0
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }
}
