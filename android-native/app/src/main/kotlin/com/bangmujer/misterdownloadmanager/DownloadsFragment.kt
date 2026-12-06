package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import android.widget.Toast
import androidx.core.content.FileProvider
import androidx.fragment.app.Fragment
import android.content.Intent
import java.io.File
import java.net.URI
import java.util.concurrent.Executors

/** Tab Unduh: antrean + progres (DownloadManager). Daftar dibangun ulang tiap perubahan. */
class DownloadsFragment : Fragment() {

    private lateinit var manager: DownloadManager
    private lateinit var jobsContainer: LinearLayout
    private lateinit var summaryText: TextView
    private lateinit var linkInput: EditText
    private lateinit var resolveStatus: TextView
    private lateinit var candidatesContainer: LinearLayout
    private val resolveExecutor = Executors.newSingleThreadExecutor()

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        val view = inflater.inflate(R.layout.fragment_downloads, container, false)
        manager = (requireActivity() as MainActivity).downloadManager
        jobsContainer = view.findViewById(R.id.jobsContainer)
        summaryText = view.findViewById(R.id.summaryText)
        linkInput = view.findViewById(R.id.linkInput)
        resolveStatus = view.findViewById(R.id.resolveStatus)
        candidatesContainer = view.findViewById(R.id.candidatesContainer)
        view.findViewById<Button>(R.id.clearCompletedButton).setOnClickListener {
            manager.clearCompleted()
        }
        view.findViewById<Button>(R.id.resolveButton).setOnClickListener { resolveLink() }
        manager.onJobsChanged = { refresh() }
        refresh()
        return view
    }

    /** Tempel Link (slice 3): resolve di background → tampilkan kandidat → ketuk untuk antre. */
    private fun resolveLink() {
        val raw = linkInput.text.toString().trim()
        if (raw.isEmpty()) {
            Toast.makeText(requireContext(), "Tempel dulu linknya.", Toast.LENGTH_SHORT).show()
            return
        }
        resolveStatus.text = "Mencari…"
        candidatesContainer.removeAllViews()
        val ctx = requireContext().applicationContext
        val settings = MdmSettings(ctx)
        resolveExecutor.execute {
            try {
                val result = LinkResolver.resolveLink(raw, settings.teraboxNdus, settings.cobaltInstance)
                requireActivity().runOnUiThread {
                    if (!isAdded) return@runOnUiThread
                    if (result.needsTeraboxLogin) {
                        resolveStatus.text = result.note ?: "Terabox butuh login."
                        candidatesContainer.addView(settingsButton("Isi cookie ndus"))
                        return@runOnUiThread
                    }
                    if (result.candidates.isEmpty()) {
                        resolveStatus.text = result.note ?: "Tidak ada media yang bisa diunduh dari link ini."
                        return@runOnUiThread
                    }
                    resolveStatus.text = "${result.platform.label} — ${result.candidates.size} pilihan:"
                    for (c in result.candidates) {
                        val row = LinearLayout(ctx).apply {
                            orientation = LinearLayout.VERTICAL
                            setPadding(8, 12, 8, 12)
                        }
                        row.addView(TextView(ctx).apply {
                            text = c.title
                            textSize = 15f
                            setTypeface(typeface, android.graphics.Typeface.BOLD)
                        })
                        row.addView(TextView(ctx).apply {
                            text = "${c.quality} • ${c.ext}" +
                                if (c.size > 0) " • ${DownloadEngine.formatBytes(c.size)}" else ""
                            setTextColor(0xFF888888.toInt())
                        })
                        row.addView(Button(ctx).apply {
                            text = "Unduh"
                            setOnClickListener {
                                val job = if (c.isMegaEncrypted && c.megaLink != null) {
                                    manager.enqueueMega(c.title, c.url, c.megaLink, c.ext, result.platform.label)
                                } else {
                                    manager.enqueue(c.title, c.url, c.ext, c.size, result.platform.label, c.quality)
                                }
                                Toast.makeText(ctx, "Ditambahkan: ${job.title}", Toast.LENGTH_SHORT).show()
                                linkInput.text.clear()
                                candidatesContainer.removeAllViews()
                                resolveStatus.text = ""
                            }
                        })
                        candidatesContainer.addView(row)
                    }
                }
            } catch (e: Exception) {
                requireActivity().runOnUiThread {
                    if (!isAdded) return@runOnUiThread
                    resolveStatus.text = "Gagal: ${e.message}"
                }
            }
        }
    }

    private fun settingsButton(label: String): View {
        val ctx = requireContext()
        return Button(ctx).apply {
            text = label
            setOnClickListener {
                val settings = MdmSettings(ctx.applicationContext)
                val input = EditText(ctx).apply {
                    hint = "Cookie ndus Terabox"
                    setText(settings.teraboxNdus ?: "")
                }
                android.app.AlertDialog.Builder(ctx)
                    .setTitle("Pengaturan Terabox")
                    .setMessage("Buka terabox.com di browser, login, lalu salin nilai cookie \"ndus\" dari DevTools → Application → Cookies.")
                    .setView(input)
                    .setPositiveButton("Simpan") { _, _ ->
                        settings.teraboxNdus = input.text.toString().trim().ifEmpty { null }
                        Toast.makeText(ctx, "Disimpan.", Toast.LENGTH_SHORT).show()
                    }
                    .setNegativeButton("Batal", null)
                    .show()
            }
        }
    }

    override fun onResume() {
        super.onResume()
        manager.onJobsChanged = { refresh() }
        refresh()
    }

    override fun onPause() {
        super.onPause()
        if (manager.onJobsChanged != null) manager.onJobsChanged = null
    }

    private fun refresh() {
        if (!isAdded) return
        jobsContainer.removeAllViews()
        val jobs = manager.jobs.toList()
        val running = jobs.count { it.status == DownloadStatus.DOWNLOADING }
        val queued = jobs.count { it.status == DownloadStatus.QUEUED }
        summaryText.text = if (jobs.isEmpty()) {
            "Belum ada unduhan. Buka halaman video, lalu tekan “Unduh”."
        } else {
            "$running berjalan, $queued antre, ${jobs.size} total"
        }
        val ctx = requireContext()
        for (job in jobs) {
            val row = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                setPadding(24, 16, 24, 16)
            }
            row.addView(TextView(ctx).apply {
                text = job.title
                textSize = 16f
                setTypeface(typeface, android.graphics.Typeface.BOLD)
            })
            val status = when (job.status) {
                DownloadStatus.DOWNLOADING ->
                    "Mengunduh… ${(job.progress * 100).toInt()}% • " +
                        "${DownloadEngine.formatBytes(job.received)} / ${DownloadEngine.formatBytes(job.size)}" +
                        if (job.speedBps > 0) " • ${DownloadEngine.formatBytes(job.speedBps)}/s" else ""
                DownloadStatus.QUEUED -> "Antre…"
                DownloadStatus.PAUSED ->
                    "Jeda • ${DownloadEngine.formatBytes(job.received)} / ${DownloadEngine.formatBytes(job.size)}"
                DownloadStatus.COMPLETED -> "Selesai • ${DownloadEngine.formatBytes(job.size)}"
                DownloadStatus.FAILED -> "Gagal: " + (job.error ?: "tidak diketahui")
            }
            row.addView(TextView(ctx).apply { text = status })
            if (job.status in listOf(DownloadStatus.DOWNLOADING, DownloadStatus.PAUSED, DownloadStatus.QUEUED)) {
                row.addView(ProgressBar(ctx, null, android.R.attr.progressBarStyleHorizontal).apply {
                    max = 100
                    progress = (job.progress * 100).toInt()
                })
            }
            val buttons = LinearLayout(ctx).apply { orientation = LinearLayout.HORIZONTAL }
            fun addButton(label: String, onClick: () -> Unit) {
                buttons.addView(Button(ctx).apply {
                    text = label
                    setOnClickListener { onClick() }
                })
            }
            if (job.status == DownloadStatus.DOWNLOADING) addButton("Jeda") { manager.pause(job) }
            if (job.status == DownloadStatus.PAUSED || job.status == DownloadStatus.FAILED) {
                addButton("Lanjut") { manager.resume(job) }
            }
            if (job.status != DownloadStatus.COMPLETED) addButton("Batal") { manager.cancel(job) }
            if (job.status == DownloadStatus.COMPLETED && job.filePath != null) {
                val path = job.filePath!!
                addButton("Buka file") { openFile(File(path)) }
            }
            row.addView(buttons)
            jobsContainer.addView(row)
        }
    }

    private fun openFile(file: File) {
        try {
            val ctx = requireContext()
            val uri = FileProvider.getUriForFile(ctx, "${ctx.packageName}.fileprovider", file)
            val mime = android.webkit.MimeTypeMap.getSingleton()
                .getMimeTypeFromExtension(file.extension.lowercase()) ?: "*/*"
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, mime)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            startActivity(intent)
        } catch (_: Exception) {
            // Tidak ada app pembuka / file hilang — abaikan.
        }
    }
}
