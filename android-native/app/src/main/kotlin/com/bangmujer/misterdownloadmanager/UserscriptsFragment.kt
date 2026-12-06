package com.bangmujer.misterdownloadmanager

import android.net.Uri
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.CheckBox
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentUserscriptsBinding
import java.io.File

/**
 * Userscript (slice 5): saklar script bawaan + script kustom
 * (impor file .js, saklar per script, hapus). Port
 * UserscriptManagerView Dart. Berlaku untuk halaman yang dimuat
 * berikutnya (browser membaca saklar saat membangun skrip injeksi).
 */
class UserscriptsFragment : Fragment() {
    private var _binding: FragmentUserscriptsBinding? = null
    private val binding get() = _binding!!
    private lateinit var manager: UserscriptManager

    private val importJs = registerForActivityResult(ActivityResultContracts.GetContent()) { uri: Uri? ->
        if (uri == null) return@registerForActivityResult
        try {
            val ctx = requireContext()
            val name = uri.lastPathSegment?.substringAfterLast('/') ?: "script.js"
            val tmp = File(ctx.cacheDir, name)
            ctx.contentResolver.openInputStream(uri)?.use { input ->
                tmp.outputStream().use { output -> input.copyTo(output) }
            }
            manager.import(tmp)
            renderCustom()
            Toast.makeText(ctx, "Script diimpor: $name", Toast.LENGTH_SHORT).show()
        } catch (e: Exception) {
            Toast.makeText(requireContext(), "Gagal mengimpor: " + e.message, Toast.LENGTH_SHORT).show()
        }
    }

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentUserscriptsBinding.inflate(inflater, container, false)
        manager = UserscriptManager(requireContext())
        manager.load()
        for (id in UserscriptManager.builtinIds) {
            val cb = CheckBox(requireContext())
            cb.text = id
            cb.isChecked = manager.isBuiltinEnabled(id)
            cb.setOnCheckedChangeListener { _, checked -> manager.setBuiltinEnabled(id, checked) }
            binding.builtinList.addView(cb)
        }
        binding.importButton.setOnClickListener { importJs.launch("*/*") }
        renderCustom()
        return binding.root
    }

    private fun renderCustom() {
        val container = binding.customList
        container.removeAllViews()
        if (manager.customScripts.isEmpty()) {
            val t = TextView(requireContext())
            t.text = "Belum ada script kustom."
            t.setTextColor(0xFF888888.toInt())
            container.addView(t)
            return
        }
        for (s in manager.customScripts) {
            val row = LinearLayout(requireContext())
            row.orientation = LinearLayout.HORIZONTAL
            val cb = CheckBox(requireContext())
            cb.isChecked = s.enabled
            cb.setOnCheckedChangeListener { _, checked -> manager.setCustomEnabled(s.id, checked) }
            row.addView(cb)
            val name = TextView(requireContext())
            name.text = s.name
            name.setPadding(8, 0, 8, 0)
            row.addView(name)
            val del = Button(requireContext()).apply { text = "🗑" }
            del.setOnClickListener { manager.deleteCustom(s.id); renderCustom() }
            row.addView(del)
            container.addView(row)
        }
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }
}
