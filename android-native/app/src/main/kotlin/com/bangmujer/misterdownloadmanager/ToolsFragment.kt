package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentToolsBinding

/**
 * Tab Tools (slice 5): pengaturan koneksi + ndus + Cobalt, catatan
 * platform, hapus riwayat, dan pintu ke alat (Kata Sandi, QR,
 * Userscript, Forensik, Berbagi WiFi). Port ToolsView Dart.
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

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentToolsBinding.inflate(inflater, container, false)
        val settings = MdmSettings(requireContext())
        val activity = requireActivity() as MainActivity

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
        binding.saveSettingsButton.setOnClickListener {
            settings.teraboxNdus = binding.ndusInput.text.toString().trim().ifEmpty { null }
            settings.cobaltInstance = binding.cobaltInput.text.toString().trim().ifEmpty { "api.cobalt.tools" }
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

        addToolRow("🔑 Kata Sandi", "Simpan + isi otomatis di browser.") {
            activity.openTool(PasswordsFragment(), "passwords")
        }
        addToolRow("🔲 Pindai QR", "Kamera + pilih gambar, atau ketik teks jadi QR.") {
            activity.openTool(QrScannerFragment(), "qr")
        }
        addToolRow("📜 Userscript", "Saklar script + impor file .js.") {
            activity.openTool(UserscriptsFragment(), "userscripts")
        }
        addToolRow("🔍 Forensik Web", "Rekaman jaringan halaman ini + ekspor HAR / JSON / HTML.") {
            activity.showForensics()
        }
        addToolRow("📶 Bagikan via WiFi", "Server file LAN + kode QR untuk perangkat lain.") {
            activity.openTool(FileSharingFragment(), "sharing")
        }
        return binding.root
    }

    private fun refreshClearHistoryButton() {
        val count = HistoryStore.load(requireContext()).size
        binding.clearHistoryButton.text = "Hapus semua riwayat ($count)"
        binding.clearHistoryButton.isEnabled = count > 0
    }

    private fun addToolRow(title: String, subtitle: String, onClick: () -> Unit) {
        val layout = LinearLayout(requireContext())
        layout.orientation = LinearLayout.VERTICAL
        layout.setPadding(24, 16, 24, 16)
        layout.isClickable = true
        layout.setBackgroundResource(android.R.drawable.list_selector_background)
        val t = TextView(requireContext())
        t.text = title
        t.setTypeface(null, android.graphics.Typeface.BOLD)
        layout.addView(t)
        val s = TextView(requireContext())
        s.text = subtitle
        s.setTextColor(0xFF888888.toInt())
        layout.addView(s)
        layout.setOnClickListener { onClick() }
        binding.toolsList.addView(layout)
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }
}
