package com.bangmujer.misterdownloadmanager

import android.app.AlertDialog
import android.net.Uri
import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.AdapterView
import android.widget.ArrayAdapter
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import android.widget.Toast
import androidx.activity.result.contract.ActivityResultContracts
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentAiBinding
import java.io.File
import java.util.concurrent.Executors

/**
 * Tab AI (slice 5): chat OpenAI-compatible (kunci sendiri) + sesi
 * tersimpan + lampiran 1 foto/file. Port AiTab Dart.
 * Jawaban asisten tampil sebagai teks biasa (tanpa markdown).
 */
class AiFragment : Fragment() {
    private var _binding: FragmentAiBinding? = null
    private val binding get() = _binding!!
    private val executor = Executors.newSingleThreadExecutor()

    private lateinit var settings: MdmSettings
    private var sessions: MutableList<AiSession> = mutableListOf()
    private var current: AiSession? = null
    private var attachment: AiAttachment? = null
    private var busy = false

    private val pickFile = registerForActivityResult(ActivityResultContracts.GetContent()) { uri: Uri? ->
        if (uri == null) return@registerForActivityResult
        try {
            val file = copyToTemp(uri)
            attachment = AiAttachment.prepare(file)
            binding.attachmentName.text = "📎 " + attachment!!.name
            binding.attachmentRow.visibility = View.VISIBLE
        } catch (e: Exception) {
            Toast.makeText(requireContext(), "Gagal membaca lampiran: " + e.message, Toast.LENGTH_SHORT).show()
        }
    }

    private fun copyToTemp(uri: Uri): File {
        val ctx = requireContext()
        val name = uri.lastPathSegment?.substringAfterLast('/') ?: "lampiran"
        val file = File(ctx.cacheDir, name)
        ctx.contentResolver.openInputStream(uri)?.use { input ->
            file.outputStream().use { output -> input.copyTo(output) }
        }
        return file
    }

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentAiBinding.inflate(inflater, container, false)
        settings = MdmSettings(requireContext())
        sessions = AiSessionStore.load(requireContext())
        current = sessions.firstOrNull() ?: newSession(add = true)
        refreshSessionSpinner()
        renderMessages()

        binding.sessionSpinner.onItemSelectedListener = object : AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: AdapterView<*>, view: View?, pos: Int, id: Long) {
                if (pos < 0 || pos >= sessions.size) return
                current = sessions[pos]
                renderMessages()
            }
            override fun onNothingSelected(parent: AdapterView<*>) {}
        }
        binding.newSessionButton.setOnClickListener {
            current = newSession(add = true)
            refreshSessionSpinner()
            renderMessages()
            persist()
        }
        binding.deleteSessionButton.setOnClickListener {
            val s = current ?: return@setOnClickListener
            sessions.removeAll { it.id == s.id }
            current = sessions.firstOrNull()
            refreshSessionSpinner()
            renderMessages()
            executor.execute { AiSessionStore.save(requireContext(), sessions) }
        }
        binding.aiSettingsButton.setOnClickListener { showSettings() }
        binding.attachButton.setOnClickListener { pickFile.launch("*/*") }
        binding.clearAttachmentButton.setOnClickListener {
            attachment = null
            binding.attachmentRow.visibility = View.GONE
        }
        binding.sendButton.setOnClickListener { send() }
        binding.aiInput.setOnEditorActionListener { _, _, _ -> send(); true }
        return binding.root
    }

    private fun newSession(add: Boolean): AiSession {
        val s = AiSession(
            id = System.currentTimeMillis().toString(),
            title = "Percakapan baru"
        )
        if (add) sessions.add(0, s)
        return s
    }

    private fun refreshSessionSpinner() {
        val adapter = ArrayAdapter(
            requireContext(), android.R.layout.simple_spinner_item,
            sessions.map { it.title })
        adapter.setDropDownViewResource(android.R.layout.simple_spinner_dropdown_item)
        binding.sessionSpinner.adapter = adapter
        binding.sessionSpinner.setSelection(if (current == null) -1 else sessions.indexOf(current))
    }

    private fun renderMessages() {
        val container = binding.messagesContainer
        container.removeAllViews()
        val messages = current?.messages ?: emptyList()
        if (messages.isEmpty()) {
            val t = TextView(requireContext())
            t.text = "Tanya apa saja.\nLampirkan 1 foto/file per pertanyaan."
            t.setTextColor(0xFF888888.toInt())
            container.addView(t)
            return
        }
        for (m in messages) {
            val layout = LinearLayout(requireContext())
            layout.orientation = LinearLayout.VERTICAL
            layout.setPadding(24, 16, 24, 16)
            val title = TextView(requireContext())
            title.text = if (m.role == "user") "Anda" else "AI"
            title.setTypeface(null, android.graphics.Typeface.BOLD)
            layout.addView(title)
            if (m.attachmentName != null) {
                val att = TextView(requireContext())
                att.text = "📎 " + m.attachmentName
                att.setTextColor(0xFF888888.toInt())
                layout.addView(att)
            }
            val body = TextView(requireContext())
            body.text = m.content
            layout.addView(body)
            if (m.role != "user" && (m.promptTokens != null || m.completionTokens != null)) {
                val tok = TextView(requireContext())
                tok.text = "Token: ${m.promptTokens?.toString() ?: "?"} in / ${m.completionTokens?.toString() ?: "?"} out"
                tok.setTextColor(0xFF888888.toInt())
                tok.textSize = 12f
                layout.addView(tok)
            }
            container.addView(layout)
        }
        if (busy) {
            val t = TextView(requireContext())
            t.text = "AI sedang mengetik…"
            t.setTextColor(0xFF888888.toInt())
            container.addView(t)
        }
    }

    private fun send() {
        val text = binding.aiInput.text.toString().trim()
        if ((text.isEmpty() && attachment == null) || busy) return
        val client = AiClient(requireContext())
        if (!client.configured) {
            showSettings()
            Toast.makeText(requireContext(), "Isi base URL + kunci API dulu (tab AI → Pengaturan).", Toast.LENGTH_SHORT).show()
            return
        }
        val session = current ?: newSession(add = true)
        current = session
        val att = attachment
        val userMsg = AiMessage(
            role = "user",
            content = if (text.isNotEmpty()) text else "Lampiran: " + (att?.name ?: ""),
            attachmentName = att?.name,
            attachmentMime = att?.mime,
            attachmentB64 = att?.b64
        )
        session.messages.add(userMsg)
        if (session.messages.size == 1 && text.isNotEmpty()) {
            session.title = if (text.length > 40) text.substring(0, 40) + "…" else text
        }
        binding.aiInput.setText("")
        attachment = null
        binding.attachmentRow.visibility = View.GONE
        busy = true
        renderMessages()
        refreshSessionSpinner()
        executor.execute {
            try {
                val result = client.chat(
                    session.messages,
                    attachment = if (att != null && userMsg.attachmentB64 == null) att else null)
                session.messages.add(AiMessage(
                    role = "assistant",
                    content = if (result.text.isEmpty()) "(AI tidak mengembalikan teks.)" else result.text,
                    promptTokens = result.promptTokens,
                    completionTokens = result.completionTokens
                ))
            } catch (e: Exception) {
                session.messages.add(AiMessage(role = "assistant", content = "Gagal: " + e.message))
            }
            busy = false
            persist()
            activity?.runOnUiThread { renderMessages() }
        }
    }

    private fun persist() {
        val s = current ?: return
        s.updatedAt = System.currentTimeMillis()
        if (sessions.none { it.id == s.id }) sessions.add(0, s)
        sessions.sortByDescending { it.updatedAt }
        executor.execute { AiSessionStore.save(requireContext(), sessions) }
    }

    private fun showSettings() {
        val ctx = requireContext()
        val layout = LinearLayout(ctx)
        layout.orientation = LinearLayout.VERTICAL
        layout.setPadding(48, 32, 48, 16)
        val baseLabel = TextView(ctx).apply { text = "Base URL (OpenAI-compatible):" }
        val baseInput = EditText(ctx).apply { setText(settings.aiBaseUrl) }
        val keyLabel = TextView(ctx).apply { text = "Kunci API:" }
        val keyInput = EditText(ctx).apply {
            setText(SecretStore.get("mdm_ai_key") ?: "")
            inputType = android.text.InputType.TYPE_CLASS_TEXT or android.text.InputType.TYPE_TEXT_VARIATION_PASSWORD
        }
        val modelLabel = TextView(ctx).apply { text = "Model (mis. gpt-4o-mini):" }
        val modelInput = EditText(ctx).apply { setText(settings.aiModel) }
        layout.addView(baseLabel); layout.addView(baseInput)
        layout.addView(keyLabel); layout.addView(keyInput)
        layout.addView(modelLabel); layout.addView(modelInput)
        val dialog = AlertDialog.Builder(ctx)
            .setTitle("Pengaturan AI")
            .setView(layout)
            .setPositiveButton("Simpan") { _, _ ->
                settings.aiBaseUrl = baseInput.text.toString().trim()
                settings.aiModel = modelInput.text.toString().trim()
                val key = keyInput.text.toString().trim()
                if (key.isNotEmpty()) SecretStore.set("mdm_ai_key", key) else SecretStore.delete("mdm_ai_key")
                Toast.makeText(ctx, "Pengaturan AI disimpan.", Toast.LENGTH_SHORT).show()
            }
            .setNeutralButton("Muat daftar model") { _, _ ->
                settings.aiBaseUrl = baseInput.text.toString().trim()
                val key = keyInput.text.toString().trim()
                if (key.isNotEmpty()) SecretStore.set("mdm_ai_key", key)
                executor.execute {
                    val models = AiClient(ctx).listModels()
                    activity?.runOnUiThread {
                        if (models.isEmpty()) {
                            Toast.makeText(ctx, "Tidak bisa memuat daftar model — isi model manual.", Toast.LENGTH_SHORT).show()
                        } else {
                            AlertDialog.Builder(ctx)
                                .setTitle("Pilih model")
                                .setItems(models.toTypedArray()) { _, which ->
                                    modelInput.setText(models[which])
                                    settings.aiModel = models[which]
                                    Toast.makeText(ctx, "Model: " + models[which], Toast.LENGTH_SHORT).show()
                                }
                                .show()
                        }
                    }
                }
            }
            .setNegativeButton("Batal", null)
            .create()
        dialog.show()
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }
}
