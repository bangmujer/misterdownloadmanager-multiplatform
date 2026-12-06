package com.bangmujer.misterdownloadmanager

import android.app.AlertDialog
import android.content.Intent
import android.os.Bundle
import android.text.Editable
import android.text.TextWatcher
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.Spinner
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
    private lateinit var fileSearchInput: EditText
    private lateinit var fileSortSpinner: Spinner
    private lateinit var fileUpButton: Button
    private lateinit var filePathText: TextView

    private lateinit var filesRoot: File
    private var filesDir: File? = null
    private var filesQuery = ""
    private var filesSort = 0 // 0 terbaru, 1 nama, 2 ukuran

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        val view = inflater.inflate(R.layout.fragment_history, container, false)
        historyContainer = view.findViewById(R.id.historyContainer)
        filesContainer = view.findViewById(R.id.filesContainer)
        fileSearchInput = view.findViewById(R.id.fileSearchInput)
        fileSortSpinner = view.findViewById(R.id.fileSortSpinner)
        fileUpButton = view.findViewById(R.id.fileUpButton)
        filePathText = view.findViewById(R.id.filePathText)
        filesRoot = (requireActivity() as MainActivity).downloadManager.downloadDir
        filesDir = filesRoot
        view.findViewById<Button>(R.id.openFolderButton).setOnClickListener {
            openFolder()
        }
        view.findViewById<Button>(R.id.clearHistoryButton).setOnClickListener {
            HistoryStore.clear(requireContext())
            refresh()
        }
        fileSearchInput.addTextChangedListener(object : TextWatcher {
            override fun afterTextChanged(s: Editable?) { filesQuery = s.toString().trim(); refreshFiles() }
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
        })
        val sortAdapter = ArrayAdapter(requireContext(), android.R.layout.simple_spinner_item,
            listOf("Terbaru", "Nama", "Ukuran"))
        sortAdapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item)
        fileSortSpinner.adapter = sortAdapter
        fileSortSpinner.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: AdapterView<*>, view: View?, pos: Int, id: Long) {
                filesSort = pos
                refreshFiles()
            }
            override fun onNothingSelected(parent: AdapterView<*>) {}
        }
        fileUpButton.setOnClickListener {
            val parent = filesDir?.parentFile ?: return@setOnClickListener
            filesDir = parent
            refreshFiles()
        }
        view.findViewById<Button>(R.id.fileShareButton).setOnClickListener {
            (requireActivity() as MainActivity).openTool(FileSharingFragment(), "sharing")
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
        refreshFiles()
    }

    // --- File Saya (slice 5): manajer file folder unduhan — telusuri
    // subfolder, cari, urutkan, buka, bagikan, hapus. Putar media
    // menunggu slice 4 (pemutar media ditunda); "Buka" memakai aplikasi
    // sistem untuk file media.
    private fun refreshFiles() {
        if (!isAdded) return
        val ctx = requireContext()
        filesContainer.removeAllViews()
        val root = filesRoot
        var dir = filesDir ?: root
        if (!dir.absolutePath.startsWith(root.absolutePath)) dir = root
        filesDir = dir
        filePathText.text = if (dir == root) "Folder unduhan"
            else dir.absolutePath.removePrefix(root.absolutePath).trimStart('/').replace('/', '/')
        fileUpButton.isEnabled = dir != root
        var items = (dir.listFiles()?.toList() ?: emptyList())
        if (filesQuery.isNotEmpty()) {
            val q = filesQuery.lowercase()
            items = items.filter { it.name.lowercase().contains(q) }
        }
        items = items.sortedWith(compareBy<File> { !it.isDirectory }.thenComparator { a, b ->
            when (filesSort) {
                1 -> a.name.compareTo(b.name, ignoreCase = true)
                2 -> (if (b.isFile) b.length() else 0).compareTo(if (a.isFile) a.length() else 0)
                else -> b.lastModified().compareTo(a.lastModified())
            }
        })
        if (items.isEmpty()) {
            filesContainer.addView(TextView(ctx).apply {
                text = if (filesQuery.isNotEmpty()) "Tidak ada file yang cocok." else "Folder unduhan masih kosong."
            })
            return
        }
        for (file in items) {
            val row = LinearLayout(ctx).apply { orientation = LinearLayout.HORIZONTAL }
            row.addView(TextView(ctx).apply {
                text = (if (file.isDirectory) "📁 " else "📄 ") + file.name +
                    (if (file.isDirectory) " • Folder" else " • ${DownloadEngine.formatBytes(file.length())}")
            })
            if (file.isDirectory) {
                row.addView(Button(ctx).apply {
                    text = "Buka"
                    setOnClickListener { filesDir = file; refreshFiles() }
                })
            } else {
                row.addView(Button(ctx).apply {
                    text = "Buka"
                    setOnClickListener { openFile(file) }
                })
                row.addView(Button(ctx).apply {
                    text = "Bagikan"
                    setOnClickListener { shareFile(file) }
                })
            }
            row.addView(Button(ctx).apply {
                text = "Hapus"
                setOnClickListener { deleteFile(file) }
            })
            filesContainer.addView(row)
        }
    }

    private fun deleteFile(file: File) {
        AlertDialog.Builder(requireContext())
            .setTitle("Hapus file?")
            .setMessage("Hapus ${file.name}?")
            .setPositiveButton("Hapus") { _, _ ->
                try {
                    if (file.isDirectory) file.deleteRecursively() else file.delete()
                } catch (e: Exception) { }
                refreshFiles()
            }
            .setNegativeButton("Batal", null)
            .show()
    }

    private fun shareFile(file: File) {
        try {
            val ctx = requireContext()
            val uri = FileProvider.getUriForFile(ctx, "${ctx.packageName}.fileprovider", file)
            val mime = android.webkit.MimeTypeMap.getSingleton()
                .getMimeTypeFromExtension(file.extension.lowercase()) ?: "*/*"
            val intent = Intent(Intent.ACTION_SEND).apply {
                type = mime
                putExtra(Intent.EXTRA_STREAM, uri)
                addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION)
            }
            startActivity(Intent.createChooser(intent, "Bagikan ${file.name}"))
        } catch (_: Exception) {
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
