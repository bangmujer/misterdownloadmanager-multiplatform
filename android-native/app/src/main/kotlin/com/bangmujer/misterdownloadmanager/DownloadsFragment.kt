package com.bangmujer.misterdownloadmanager

import android.app.AlertDialog
import android.content.Intent
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.PopupMenu
import android.widget.ProgressBar
import android.widget.Spinner
import android.widget.TextView
import android.widget.Toast
import androidx.core.content.FileProvider
import androidx.core.widget.addTextChangedListener
import androidx.fragment.app.Fragment
import com.google.android.material.chip.Chip
import com.google.android.material.chip.ChipGroup
import java.io.File
import java.net.URI
import java.util.concurrent.Executors

/**
 * Tab Unduh: tabel + detail (paritas iOS v1.1.20 MacDownloadsView, adaptasi
 * Material). Filter chip + cari + sortir, baris tabel (ikon status, nama +
 * host•ukuran, % + kecepatan/status, bilah progres). Ketuk baris → dialog
 * detail; tahan baris → menu (Jeda/Mulai/Coba lagi/Buka file/Hapus).
 * "Tampilkan di folder" tidak ada padanannya di Android — sengaja tidak
 * ditampilkan (aturan iOS: tanpa placeholder). Daftar dibangun ulang tiap
 * perubahan (DownloadManager.onJobsChanged).
 */
class DownloadsFragment : Fragment() {

    private lateinit var manager: DownloadManager
    private lateinit var jobsContainer: LinearLayout
    private lateinit var summaryText: TextView
    private lateinit var linkInput: EditText
    private lateinit var resolveStatus: TextView
    private lateinit var candidatesContainer: LinearLayout
    private val resolveExecutor = Executors.newSingleThreadExecutor()

    private var dlFilter = DownloadFilter.ALL
    private var dlSort = DownloadSort.NEWEST
    private var dlQuery = ""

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
        view.findViewById<Button>(R.id.pauseAllButton).setOnClickListener {
            manager.pauseAll()
        }
        view.findViewById<Button>(R.id.resumeAllButton).setOnClickListener {
            manager.resumeAll()
        }
        view.findViewById<Button>(R.id.resolveButton).setOnClickListener { resolveLink() }

        val filterChips = view.findViewById<ChipGroup>(R.id.filterChips)
        filterChips.isSingleSelection = true
        filterChips.isSelectionRequired = true
        val filters = listOf(
            "Semua" to DownloadFilter.ALL,
            "Aktif" to DownloadFilter.ACTIVE,
            "Antre" to DownloadFilter.QUEUED,
            "Jeda" to DownloadFilter.PAUSED,
            "Selesai" to DownloadFilter.COMPLETED,
            "Gagal" to DownloadFilter.FAILED
        )
        for ((label, f) in filters) {
            val chip = Chip(requireContext()).apply {
                text = label
                isCheckable = true
                isChecked = f == DownloadFilter.ALL
                setOnCheckedChangeListener { _, checked ->
                    if (checked) {
                        dlFilter = f
                        refresh()
                    }
                }
            }
            filterChips.addView(chip)
        }
        view.findViewById<EditText>(R.id.searchInput).addTextChangedListener { text ->
            dlQuery = text?.toString()?.trim() ?: ""
            refresh()
        }
        val sortSpinner = view.findViewById<Spinner>(R.id.sortSpinner)
        sortSpinner.adapter = ArrayAdapter(
            requireContext(),
            android.R.layout.simple_spinner_dropdown_item,
            listOf("Terbaru", "Terlama", "Nama A–Z", "Terbesar")
        )
        sortSpinner.onItemSelectedListener = object : android.widget.AdapterView.OnItemSelectedListener {
            override fun onItemSelected(
                parent: android.widget.AdapterView<*>?, v: View?, position: Int, id: Long
            ) {
                dlSort = when (position) {
                    1 -> DownloadSort.OLDEST
                    2 -> DownloadSort.NAME
                    3 -> DownloadSort.LARGEST
                    else -> DownloadSort.NEWEST
                }
                refresh()
            }

            override fun onNothingSelected(parent: android.widget.AdapterView<*>?) {}
        }

        manager.onJobsChanged = { refresh() }
        refresh()
        return view
    }

    /** Fokus kotak Tempel Link (dipakai kartu Terabox/YouTube/MEGA di Tools). */
    fun focusLinkInput() {
        if (isAdded) linkInput.requestFocus()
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
                AlertDialog.Builder(ctx)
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
        val jobs = DownloadTableQuery.apply(manager.jobs, dlFilter, dlQuery, dlSort)
        val all = manager.jobs.toList()
        val running = all.count { it.status == DownloadStatus.DOWNLOADING }
        val queued = all.count { it.status == DownloadStatus.QUEUED }
        summaryText.text = if (all.isEmpty()) {
            "Belum ada unduhan. Buka halaman video, lalu tekan “Unduh”."
        } else {
            "$running berjalan, $queued antre, ${all.size} total"
        }
        val ctx = requireContext()
        for (job in jobs) {
            val (glyph, color) = downloadGlyph(job.status)
            val content = LinearLayout(ctx).apply {
                orientation = LinearLayout.HORIZONTAL
                setPadding(16, 12, 16, 4)
            }
            content.addView(TextView(ctx).apply {
                text = glyph
                textSize = 18f
                setTextColor(color)
                setPadding(0, 0, 16, 0)
            })
            val mid = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
            }
            mid.addView(TextView(ctx).apply {
                text = job.title
                textSize = 16f
                maxLines = 1
                ellipsize = android.text.TextUtils.TruncateAt.END
                setTypeface(typeface, android.graphics.Typeface.BOLD)
            })
            mid.addView(TextView(ctx).apply {
                text = "${jobHost(job)} • " +
                    if (job.size > 0) DownloadEngine.formatBytes(job.size) else "Ukuran tidak diketahui"
                textSize = 13f
                setTextColor(0xFF888888.toInt())
                maxLines = 1
                ellipsize = android.text.TextUtils.TruncateAt.END
            })
            content.addView(mid)
            val right = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                gravity = android.view.Gravity.END
                setPadding(16, 0, 0, 0)
            }
            right.addView(TextView(ctx).apply {
                text = "${(job.progress * 100).toInt()}%"
                textSize = 15f
                setTypeface(typeface, android.graphics.Typeface.BOLD)
                gravity = android.view.Gravity.END
            })
            right.addView(TextView(ctx).apply {
                text = if (job.status == DownloadStatus.DOWNLOADING && job.speedBps > 0) {
                    "${DownloadEngine.formatBytes(job.speedBps)}/s"
                } else {
                    statusLabel(job.status)
                }
                textSize = 13f
                setTextColor(0xFF888888.toInt())
                gravity = android.view.Gravity.END
            })
            content.addView(right)
            val row = LinearLayout(ctx).apply {
                orientation = LinearLayout.VERTICAL
                isClickable = true
                setBackgroundResource(android.R.drawable.list_selector_background)
            }
            row.addView(content)
            row.addView(ProgressBar(ctx, null, android.R.attr.progressBarStyleHorizontal).apply {
                max = 100
                progress = (job.progress * 100).toInt()
                setPadding(16, 4, 16, 12)
            })
            row.setOnClickListener { showDetail(job) }
            row.setOnLongClickListener { showJobMenu(it, job); true }
            jobsContainer.addView(row)
        }
    }

    /** Dialog detail (pengganti panel detail desktop): info + aksi job. */
    private fun showDetail(job: DownloadJob) {
        val ctx = requireContext()
        val box = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 24, 48, 24)
        }
        fun line(text: String, bold: Boolean = false) {
            box.addView(TextView(ctx).apply {
                this.text = text
                if (bold) setTypeface(typeface, android.graphics.Typeface.BOLD)
                setPadding(0, 6, 0, 6)
            })
        }
        line(job.title, true)
        line("${jobHost(job)} • " + if (job.size > 0) DownloadEngine.formatBytes(job.size) else "Ukuran tidak diketahui")
        line(job.url)
        line("Status: ${statusLabel(job.status)} • ${(job.progress * 100).toInt()}% • Diterima ${DownloadEngine.formatBytes(job.received)}" +
            if (job.speedBps > 0) " • ${DownloadEngine.formatBytes(job.speedBps)}/s" else "")
        if (job.error != null) line("Gagal: ${job.error}")
        if (job.filePath != null) line(job.filePath!!)
        box.addView(ProgressBar(ctx, null, android.R.attr.progressBarStyleHorizontal).apply {
            max = 100
            progress = (job.progress * 100).toInt()
            setPadding(0, 8, 0, 8)
        })
        var dialog: AlertDialog? = null
        val buttons = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(0, 12, 0, 0)
        }
        fun addButton(label: String, onClick: () -> Unit) {
            buttons.addView(Button(ctx).apply {
                text = label
                setOnClickListener { dialog?.dismiss(); onClick() }
            })
        }
        if (job.status == DownloadStatus.DOWNLOADING) addButton("Jeda") { manager.pause(job) }
        if (job.status != DownloadStatus.DOWNLOADING && job.status != DownloadStatus.COMPLETED) {
            addButton("Mulai / Lanjutkan") { manager.resume(job) }
        }
        if (job.status == DownloadStatus.FAILED) addButton("Coba lagi") { manager.resume(job) }
        if (job.status == DownloadStatus.COMPLETED && job.filePath != null) {
            val path = job.filePath!!
            addButton("Buka file") { openFile(File(path)) }
        }
        addButton("Hapus") { manager.cancel(job) }
        box.addView(buttons)
        dialog = AlertDialog.Builder(ctx).setView(box).create()
        dialog.show()
    }

    /** Menu tahan-lama baris (ala rowMenu iOS). */
    private fun showJobMenu(anchor: View, job: DownloadJob) {
        val popup = PopupMenu(requireContext(), anchor)
        if (job.status == DownloadStatus.DOWNLOADING) {
            popup.menu.add("Jeda").setOnMenuItemClickListener { manager.pause(job); true }
        }
        if (job.status != DownloadStatus.DOWNLOADING && job.status != DownloadStatus.COMPLETED) {
            popup.menu.add("Mulai / Lanjutkan").setOnMenuItemClickListener { manager.resume(job); true }
        }
        if (job.status == DownloadStatus.FAILED) {
            popup.menu.add("Coba lagi").setOnMenuItemClickListener { manager.resume(job); true }
        }
        if (job.status == DownloadStatus.COMPLETED && job.filePath != null) {
            val path = job.filePath!!
            popup.menu.add("Buka File").setOnMenuItemClickListener { openFile(File(path)); true }
        }
        popup.menu.add("Hapus").setOnMenuItemClickListener { manager.cancel(job); true }
        popup.show()
    }

    private fun downloadGlyph(status: DownloadStatus): Pair<String, Int> = when (status) {
        DownloadStatus.DOWNLOADING -> "↓" to 0xFF1565C0.toInt()
        DownloadStatus.QUEUED -> "⏳" to 0xFF888888.toInt()
        DownloadStatus.PAUSED -> "⏸" to 0xFFEF6C00.toInt()
        DownloadStatus.COMPLETED -> "✓" to 0xFF2E7D32.toInt()
        DownloadStatus.FAILED -> "✕" to 0xFFC62828.toInt()
    }

    private fun jobHost(job: DownloadJob): String {
        return try {
            val host = URI(job.url).host ?: ""
            if (host.isNotEmpty()) host else job.platformLabel.ifEmpty { "—" }
        } catch (_: Exception) {
            job.platformLabel.ifEmpty { "—" }
        }
    }

    private fun statusLabel(status: DownloadStatus): String = when (status) {
        DownloadStatus.DOWNLOADING -> "Mengunduh"
        DownloadStatus.QUEUED -> "Antre"
        DownloadStatus.PAUSED -> "Jeda"
        DownloadStatus.COMPLETED -> "Selesai"
        DownloadStatus.FAILED -> "Gagal"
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
