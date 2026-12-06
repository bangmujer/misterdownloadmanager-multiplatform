package com.bangmujer.mjrbrowser

import android.os.Bundle
import android.text.InputType
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.CheckBox
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.fragment.app.Fragment
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.concurrent.Executors

/**
 * Backup & Restore (Batch E v0.7.0, port iOS BackupRestoreView):
 * satu file .tgz berisi semua data app + file unduhan — SELURUH file
 * disegel passphrase (envelope "MDM1", AES-GCM per chunk 1 MiB,
 * PBKDF2 100k putaran). Restore SELALU minta passphrase untuk backup
 * terenkripsi; .tgz polos lama tetap bisa di-restore.
 *
 * Backup dibuat di folder unduhan (MJRBrowser-Backup-yyyyMMdd-HHmm.tgz) supaya
 * gampang dibagikan/disimpan; restore lewat pemilih file sistem.
 */
class BackupRestoreFragment : Fragment() {
    private val executor = Executors.newSingleThreadExecutor()
    private lateinit var passInput: EditText
    private lateinit var confirmInput: EditText
    private lateinit var includeCheck: CheckBox
    private lateinit var statusText: TextView

    private val pickBackup = registerForActivityResult(ActivityResultContracts.GetContent()) { uri ->
        if (uri == null) return@registerForActivityResult
        val ctx = requireContext()
        executor.execute {
            try {
                val tmp = File(ctx.cacheDir, "restore-input.tgz")
                ctx.contentResolver.openInputStream(uri)?.use { inp ->
                    tmp.outputStream().use { out -> inp.copyTo(out) }
                } ?: throw BackupException("Tidak bisa membaca file backup.")
                val staging = File(ctx.cacheDir, "mdm-restore-" + System.currentTimeMillis())
                val pass = passInput.text.toString()
                val data = BackupEngine.restoreBackup(tmp, pass.ifEmpty { null }, staging)
                val activity = requireActivity() as MainActivity
                val summary = AndroidBackup.apply(ctx, data, activity.downloadManager.downloadDir)
                data.dispose()
                val restoredTabs = summary.restoredTabs.toList()
                requireActivity().runOnUiThread {
                    statusText.text = "Backup dipulihkan: ${summary.jsonRestored} file JSON, " +
                        "${summary.downloadsRestored} file unduhan, ${summary.loginsRestored} login, " +
                        "${summary.secretsRestored} secret" +
                        (if (summary.hadVault) " (vault terbuka)." else " (tanpa vault).")
                    if (restoredTabs.isNotEmpty()) {
                        activity.browserFragment()?.openRestoredTabs(restoredTabs)
                    }
                }
            } catch (e: BackupException) {
                requireActivity().runOnUiThread { statusText.text = "Gagal memulihkan backup: ${e.message}" }
            } catch (e: Exception) {
                requireActivity().runOnUiThread { statusText.text = "Gagal memulihkan backup: ${e.message}" }
            }
        }
    }

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        val ctx = requireContext()
        val root = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(32, 32, 32, 32)
        }
        val scroll = ScrollView(ctx).apply { addView(root) }
        root.addView(TextView(ctx).apply {
            text = "Backup & Restore"
            textSize = 20f
        })
        root.addView(TextView(ctx).apply {
            text = "Satu file .tgz berisi semua data app (pengaturan, riwayat, daftar baca, tab, chat AI, request API, aturan intercept, kata sandi) + file unduhan. Seluruh file dienkripsi passphrase — tanpa passphrase, file tidak bisa dibuka sama sekali."
        })
        root.addView(TextView(ctx).apply { text = "Passphrase" })
        passInput = EditText(ctx).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
            hint = "Passphrase backup"
        }
        root.addView(passInput)
        root.addView(TextView(ctx).apply { text = "Ulangi passphrase (untuk backup baru)" })
        confirmInput = EditText(ctx).apply {
            inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
            hint = "Ulangi passphrase"
        }
        root.addView(confirmInput)
        includeCheck = CheckBox(ctx).apply {
            text = "Sertakan file unduhan (folder Downloads)"
            isChecked = true
        }
        root.addView(includeCheck)
        val backupBtn = Button(ctx).apply { text = "Buat backup" }
        backupBtn.setOnClickListener { doBackup() }
        root.addView(backupBtn)
        val restoreBtn = Button(ctx).apply { text = "Pulihkan backup…" }
        restoreBtn.setOnClickListener { pickBackup.launch("*/*") }
        root.addView(restoreBtn)
        statusText = TextView(ctx)
        root.addView(statusText)
        return scroll
    }

    private fun doBackup() {
        val ctx = requireContext()
        val pass = passInput.text.toString()
        if (pass.isEmpty()) {
            statusText.text = "Isi dulu passphrase-nya."
            return
        }
        if (pass != confirmInput.text.toString()) {
            statusText.text = "Passphrase tidak sama dengan ulangannya."
            return
        }
        val activity = requireActivity() as MainActivity
        statusText.text = "Membuat backup…"
        executor.execute {
            try {
                val version = try {
                    ctx.packageManager.getPackageInfo(ctx.packageName, 0).versionName ?: "0.8.0"
                } catch (e: Exception) {
                    "0.8.0"
                }
                val tabs = activity.browserFragment()?.backupTabs() ?: emptyList()
                val input = AndroidBackup.collect(
                    ctx, tabs, activity.downloadManager.downloadDir,
                    includeCheck.isChecked, pass, version
                )
                val fileName = "MJRBrowser-Backup-" +
                    SimpleDateFormat("yyyyMMdd-HHmm", Locale.US).format(Date()) + ".tgz"
                val outFile = File(activity.downloadManager.downloadDir, fileName)
                val workDir = File(ctx.cacheDir, "mdm-backup-" + System.currentTimeMillis())
                val summary = BackupEngine.createBackup(input, outFile, workDir)
                workDir.deleteRecursively()
                requireActivity().runOnUiThread {
                    statusText.text = "Backup tersimpan di folder unduhan: ${summary.fileName} " +
                        "(${formatBytes(summary.totalBytes)}) — ${summary.jsonFileCount} file JSON, " +
                        "${summary.downloadsFileCount} file unduhan (${formatBytes(summary.downloadsBytes)}), " +
                        "${summary.loginCount} login, ${summary.secretCount} secret."
                    Toast.makeText(ctx, "Backup tersimpan: ${summary.fileName}", Toast.LENGTH_LONG).show()
                }
            } catch (e: BackupException) {
                requireActivity().runOnUiThread { statusText.text = "Gagal membuat backup: ${e.message}" }
            } catch (e: Exception) {
                requireActivity().runOnUiThread { statusText.text = "Gagal membuat backup: ${e.message}" }
            }
        }
    }

    private fun formatBytes(bytes: Long): String = when {
        bytes < 1024 -> "$bytes B"
        bytes < 1024 * 1024 -> "%.1f KB".format(bytes / 1024.0)
        else -> "%.1f MB".format(bytes / 1024.0 / 1024.0)
    }
}
