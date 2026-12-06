package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.LinearLayout
import android.widget.ProgressBar
import android.widget.TextView
import androidx.core.content.FileProvider
import androidx.fragment.app.Fragment
import android.content.Intent
import java.io.File

/** Tab Unduh: antrean + progres (DownloadManager). Daftar dibangun ulang tiap perubahan. */
class DownloadsFragment : Fragment() {

    private lateinit var manager: DownloadManager
    private lateinit var jobsContainer: LinearLayout
    private lateinit var summaryText: TextView

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        val view = inflater.inflate(R.layout.fragment_downloads, container, false)
        manager = (requireActivity() as MainActivity).downloadManager
        jobsContainer = view.findViewById(R.id.jobsContainer)
        summaryText = view.findViewById(R.id.summaryText)
        view.findViewById<Button>(R.id.clearCompletedButton).setOnClickListener {
            manager.clearCompleted()
        }
        manager.onJobsChanged = { refresh() }
        refresh()
        return view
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
