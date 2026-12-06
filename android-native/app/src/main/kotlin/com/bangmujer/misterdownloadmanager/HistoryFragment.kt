package com.bangmujer.misterdownloadmanager

import android.content.Intent
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.LinearLayout
import android.widget.TextView
import androidx.core.content.FileProvider
import androidx.fragment.app.Fragment
import java.io.File
import java.text.SimpleDateFormat
import java.util.Locale

/** Tab Riwayat (segmented ala Flutter: Riwayat | File Saya). */
class HistoryFragment : Fragment() {

    private lateinit var historyContainer: LinearLayout
    private lateinit var filesContainer: LinearLayout

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        val view = inflater.inflate(R.layout.fragment_history, container, false)
        historyContainer = view.findViewById(R.id.historyContainer)
        filesContainer = view.findViewById(R.id.filesContainer)
        view.findViewById<Button>(R.id.openFolderButton).setOnClickListener {
            openFolder()
        }
        view.findViewById<Button>(R.id.clearHistoryButton).setOnClickListener {
            HistoryStore.clear(requireContext())
            refresh()
        }
        refresh()
        return view
    }

    override fun onResume() {
        super.onResume()
        refresh()
    }

    private fun refresh() {
        if (!isAdded) return
        val ctx = requireContext()
        historyContainer.removeAllViews()
        val items = HistoryStore.load(ctx)
        if (items.isEmpty()) {
            historyContainer.addView(TextView(ctx).apply { text = "Belum ada riwayat unduhan." })
        }
        val dateFmt = SimpleDateFormat("dd MMM yyyy HH:mm", Locale("id"))
        for (item in items) {
            val row = LinearLayout(ctx).apply { orientation = LinearLayout.HORIZONTAL }
            row.addView(TextView(ctx).apply {
                text = "${item.title} • ${DownloadEngine.formatBytes(item.size)} • " +
                    "${dateFmt.format(java.util.Date(item.date))} • ${item.platform}"
            })
            if (item.path.isNotEmpty()) {
                val path = item.path
                row.addView(Button(ctx).apply {
                    text = "Buka"
                    setOnClickListener { openFile(File(path)) }
                })
            }
            historyContainer.addView(row)
        }

        filesContainer.removeAllViews()
        val dir = (requireActivity() as MainActivity).downloadManager.downloadDir
        val files = if (dir.exists()) {
            dir.listFiles()?.sortedByDescending { it.lastModified() } ?: emptyList()
        } else emptyList()
        if (files.isEmpty()) {
            filesContainer.addView(TextView(ctx).apply { text = "Folder unduhan masih kosong." })
        }
        for (file in files) {
            val row = LinearLayout(ctx).apply { orientation = LinearLayout.HORIZONTAL }
            row.addView(TextView(ctx).apply {
                text = "${file.name} • ${DownloadEngine.formatBytes(file.length())}"
            })
            row.addView(Button(ctx).apply {
                text = "Buka"
                setOnClickListener { openFile(file) }
            })
            filesContainer.addView(row)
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
        }
    }

    private fun openFolder() {
        try {
            val dir = (requireActivity() as MainActivity).downloadManager.downloadDir
            val uri = FileProvider.getUriForFile(
                requireContext(), "${requireContext().packageName}.fileprovider", dir
            )
            val intent = Intent(Intent.ACTION_VIEW).apply {
                setDataAndType(uri, "vnd.android.document/directory")
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            startActivity(intent)
        } catch (_: Exception) {
        }
    }
}
