package com.bangmujer.misterdownloadmanager

import android.app.AlertDialog
import android.content.ClipData
import android.content.ClipboardManager
import android.content.Context
import android.os.Bundle
import android.text.Editable
import android.text.TextWatcher
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentPasswordsBinding

/**
 * Kata Sandi (slice 5): daftar + cari + tambah/ubah/hapus +
 * tampilkan/salin + buat acak. Port PasswordManagerView Dart.
 * Disimpan terenkripsi di perangkat ini saja (SecretStore).
 */
class PasswordsFragment : Fragment() {
    private var _binding: FragmentPasswordsBinding? = null
    private val binding get() = _binding!!
    private var entries: MutableList<PasswordEntry> = mutableListOf()
    private var query = ""
    private val shown = mutableSetOf<String>()

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentPasswordsBinding.inflate(inflater, container, false)
        entries = PasswordStore.load()
        binding.searchInput.addTextChangedListener(object : TextWatcher {
            override fun afterTextChanged(s: Editable?) { query = s.toString().trim(); render() }
            override fun beforeTextChanged(s: CharSequence?, start: Int, count: Int, after: Int) {}
            override fun onTextChanged(s: CharSequence?, start: Int, before: Int, count: Int) {}
        })
        binding.addButton.setOnClickListener { editEntry(null) }
        render()
        return binding.root
    }

    private fun render() {
        val container = binding.entriesContainer
        container.removeAllViews()
        val visible = entries.filter {
            query.isEmpty() ||
                it.site.contains(query, ignoreCase = true) ||
                it.username.contains(query, ignoreCase = true)
        }
        if (visible.isEmpty()) {
            val t = TextView(requireContext())
            t.text = "Belum ada kata sandi tersimpan.\nDisimpan terenkripsi di perangkat ini saja."
            t.setTextColor(0xFF888888.toInt())
            container.addView(t)
            return
        }
        for (e in visible) {
            val isShown = shown.contains(e.id)
            val layout = LinearLayout(requireContext())
            layout.orientation = LinearLayout.VERTICAL
            layout.setPadding(24, 16, 24, 16)
            val site = TextView(requireContext())
            site.text = e.site
            site.setTypeface(null, android.graphics.Typeface.BOLD)
            layout.addView(site)
            val user = TextView(requireContext())
            user.text = e.username
            user.setTextColor(0xFF888888.toInt())
            layout.addView(user)
            val pass = TextView(requireContext())
            pass.text = if (isShown) e.password else "••••••••"
            layout.addView(pass)
            val row = LinearLayout(requireContext())
            row.orientation = LinearLayout.HORIZONTAL
            val showBtn = Button(requireContext()).apply { text = if (isShown) "🙈" else "👁" }
            showBtn.setOnClickListener {
                if (isShown) shown.remove(e.id) else shown.add(e.id)
                render()
            }
            row.addView(showBtn)
            val copyBtn = Button(requireContext()).apply { text = "📋" }
            copyBtn.setOnClickListener {
                val cm = requireContext().getSystemService(Context.CLIPBOARD_SERVICE) as ClipboardManager
                cm.setPrimaryClip(ClipData.newPlainText("password", e.password))
                Toast.makeText(requireContext(), "Kata sandi disalin.", Toast.LENGTH_SHORT).show()
            }
            row.addView(copyBtn)
            val editBtn = Button(requireContext()).apply { text = "✏️" }
            editBtn.setOnClickListener { editEntry(e) }
            row.addView(editBtn)
            val delBtn = Button(requireContext()).apply { text = "🗑" }
            delBtn.setOnClickListener {
                entries.removeAll { it.id == e.id }
                PasswordStore.save(entries)
                render()
            }
            row.addView(delBtn)
            layout.addView(row)
            container.addView(layout)
        }
    }

    private fun editEntry(existing: PasswordEntry?) {
        val ctx = requireContext()
        val layout = LinearLayout(ctx)
        layout.orientation = LinearLayout.VERTICAL
        layout.setPadding(48, 32, 48, 16)
        val siteLabel = TextView(ctx).apply { text = "Situs / host (mis. github.com)" }
        val siteInput = EditText(ctx).apply { setText(existing?.site ?: "") }
        val userLabel = TextView(ctx).apply { text = "Nama pengguna / email" }
        val userInput = EditText(ctx).apply { setText(existing?.username ?: "") }
        val passLabel = TextView(ctx).apply { text = "Kata sandi" }
        val passInput = EditText(ctx).apply { setText(existing?.password ?: "") }
        val genBtn = Button(ctx).apply { text = "🎲 Buat kata sandi acak" }
        genBtn.setOnClickListener { passInput.setText(PasswordGenerator.generate()) }
        layout.addView(siteLabel); layout.addView(siteInput)
        layout.addView(userLabel); layout.addView(userInput)
        layout.addView(passLabel); layout.addView(passInput)
        layout.addView(genBtn)
        AlertDialog.Builder(ctx)
            .setTitle(if (existing == null) "Tambah kata sandi" else "Ubah kata sandi")
            .setView(layout)
            .setPositiveButton("Simpan") { _, _ ->
                val site = siteInput.text.toString().trim()
                if (site.isEmpty()) return@setPositiveButton
                if (existing == null) {
                    entries.add(PasswordEntry(
                        id = System.currentTimeMillis().toString(),
                        site = site,
                        username = userInput.text.toString().trim(),
                        password = passInput.text.toString()
                    ))
                } else {
                    val i = entries.indexOfFirst { it.id == existing.id }
                    if (i >= 0) {
                        entries[i] = PasswordEntry(
                            id = existing.id,
                            site = site,
                            username = userInput.text.toString().trim(),
                            password = passInput.text.toString()
                        )
                    }
                }
                PasswordStore.save(entries)
                render()
            }
            .setNegativeButton("Batal", null)
            .show()
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }
}
