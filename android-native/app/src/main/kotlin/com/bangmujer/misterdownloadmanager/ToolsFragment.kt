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
            refreshToolsCards()
            Toast.makeText(requireContext(), "Pengaturan disimpan.", Toast.LENGTH_SHORT).show()
        }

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
            ToolCard("🛡️", "AdBlock & Ekstensi", "Saklar script + impor .js.", "Privasi", null) {
                activity.openTool(UserscriptsFragment(), "userscripts")
            },
            ToolCard("🔑", "Kata Sandi", "Simpan + isi otomatis di browser.", "Privasi", null) {
                activity.openTool(PasswordsFragment(), "passwords")
            },
            ToolCard("📶", "Bagikan via WiFi", "Server file LAN + kode QR untuk perangkat lain.", "Jaringan", null) {
                activity.openTool(FileSharingFragment(), "sharing")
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
