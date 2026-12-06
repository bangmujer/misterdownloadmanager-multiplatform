package com.bangmujer.misterdownloadmanager

import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.graphics.BitmapFactory
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Toast
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentSharingBinding

/**
 * Bagikan via WiFi (slice 5): server file LAN di folder Unduhan +
 * kode QR + URL + jumlah berkas. Port FileSharingView Dart.
 * Token pairing baru tiap server dinyalakan; server berhenti saat
 * halaman ditutup (foreground-only, seperti sumbernya).
 */
class FileSharingFragment : Fragment() {
    private var _binding: FragmentSharingBinding? = null
    private val binding get() = _binding!!
    private var server: FileSharingServer? = null

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentSharingBinding.inflate(inflater, container, false)
        binding.copyUrlButton.setOnClickListener {
            val url = binding.urlText.text.toString()
            if (url.isEmpty()) return@setOnClickListener
            val cm = requireContext().getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
            cm.setPrimaryClip(ClipData.newPlainText("url", url))
            Toast.makeText(requireContext(), "URL disalin.", Toast.LENGTH_SHORT).show()
        }
        startServer()
        return binding.root
    }

    private fun startServer() {
        val ctx = requireContext()
        val activity = requireActivity() as MainActivity
        val dir = activity.downloadManager.downloadDir
        val srv = FileSharingServer(dir, DownloadManagerRemoteControl(activity.downloadManager, MdmSettings(ctx)))
        val url = srv.start()
        server = srv
        if (url == null) {
            binding.statusText.text = "Perangkat ini belum terhubung ke WiFi, jadi tidak ada alamat berbagi. Hubungkan perangkat ini ke WiFi yang sama dengan perangkat tujuan, lalu tutup dan buka lagi halaman ini agar alamat berbagi diperbarui."
            return
        }
        binding.urlText.text = url
        binding.statusText.text = srv.fileCount.toString() + " berkas dibagikan dari folder Unduhan."
        try {
            val png = QrCode.pngBytes(url)
            binding.qrImage.setImageBitmap(BitmapFactory.decodeByteArray(png, 0, png.size))
            binding.qrImage.visibility = View.VISIBLE
        } catch (e: Exception) {
            Toast.makeText(ctx, "QR gagal: " + e.message, Toast.LENGTH_SHORT).show()
        }
    }

    override fun onDestroyView() {
        server?.stop()
        server = null
        super.onDestroyView()
        _binding = null
    }
}
