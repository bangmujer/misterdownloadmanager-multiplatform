package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import android.text.InputType
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ArrayAdapter
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentApitesterBinding
import java.util.UUID
import java.util.concurrent.Executors

/**
 * API Tester (port iOS ApiTesterView, Batch C): daftar request tersimpan
 * + editor (method, URL, query, header, auth, body, cookie) + kirim +
 * respons. Password/token/kunci API disimpan di SecretStore (via
 * ApiTesterStore), tidak pernah ditulis ke mdm-api-requests.json.
 */
class ApiTesterFragment : Fragment() {
    private var _binding: FragmentApitesterBinding? = null
    private val binding get() = _binding!!
    private val executor = Executors.newSingleThreadExecutor()
    private lateinit var store: ApiTesterStore
    private var current: ApiRequest? = null
    private var authUser: EditText? = null
    private var authPass: EditText? = null
    private var authToken: EditText? = null
    private var authHeaderName: EditText? = null
    private var authKey: EditText? = null

    override fun onCreateView(
        inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?
    ): View {
        _binding = FragmentApitesterBinding.inflate(inflater, container, false)
        store = ApiTesterStore(requireContext().filesDir)
        // Proxy dari pengaturan (Batch C): ApiTester memakai proxy HTTP/SOCKS
        // yang disimpan; WebView sendiri tidak bisa proxy per aplikasi.
        val proxySettings = MdmSettings(requireContext())
        ApiTesterSender.proxy = if (proxySettings.proxyEnabled && proxySettings.proxyHost.isNotBlank()) {
            ApiProxy(proxySettings.proxyHost.trim(), proxySettings.proxyPort, proxySettings.proxyType == "SOCKS5")
        } else null

        binding.methodSpinner.adapter = ArrayAdapter(
            requireContext(), android.R.layout.simple_spinner_item,
            ApiMethod.values().map { it.name })
        binding.authSpinner.adapter = ArrayAdapter(
            requireContext(), android.R.layout.simple_spinner_item,
            listOf("None", "Basic", "Bearer", "API Key"))
        binding.bodyKindSpinner.adapter = ArrayAdapter(
            requireContext(), android.R.layout.simple_spinner_item,
            listOf("JSON", "Text", "Form"))

        binding.authSpinner.onItemSelectedListener = object : android.widget.AdapterView.OnItemSelectedListener {
            override fun onItemSelected(parent: android.widget.AdapterView<*>?, view: View?, position: Int, id: Long) {
                refreshAuthFields()
            }
            override fun onNothingSelected(parent: android.widget.AdapterView<*>?) {}
        }

        binding.newRequestButton.setOnClickListener {
            val req = ApiRequest.fresh(store.nextNumber())
            store.upsert(req)
            refreshList()
            loadRequest(req)
        }
        binding.deleteRequestButton.setOnClickListener {
            current?.let {
                store.remove(it.id)
                current = null
                refreshList()
            }
        }
        binding.saveButton.setOnClickListener {
            saveCurrent()
            refreshList()
            binding.statusText.text = "Tersimpan."
        }
        binding.sendButton.setOnClickListener {
            val req = current
            if (req == null) {
                binding.statusText.text = "Buat request dulu (＋ Baru)."
                return@setOnClickListener
            }
            saveCurrent()
            binding.statusText.text = "Mengirim…"
            binding.responseView.setText("")
            executor.execute {
                val resp = ApiTesterSender.send(req, store)
                activity?.runOnUiThread {
                    binding.statusText.text = "Respons: ${resp.statusText} • ${resp.durationMs} ms • ${AiToolFiles.formatBytes(resp.size)}"
                    val headers = if (resp.headers.isNotEmpty()) {
                        resp.headers.joinToString("\n") { "${it.first}: ${it.second}" } + "\n\n"
                    } else ""
                    binding.responseView.setText(
                        if (resp.error != null) "Error: ${resp.error}" else headers + resp.bodyText)
                    refreshList()
                }
            }
        }
        refreshList()
        refreshAuthFields()
        return binding.root
    }

    override fun onDestroyView() {
        super.onDestroyView()
        _binding = null
    }

    private fun refreshList() {
        val list = binding.requestList
        list.removeAllViews()
        for (r in store.load()) {
            val btn = Button(requireContext())
            btn.text = "${r.method} ${r.name}" +
                (r.lastResponse?.let { "  —  ${it.statusText}" } ?: "")
            btn.setOnClickListener { loadRequest(r) }
            list.addView(btn)
        }
        if (store.load().isEmpty()) {
            val label = TextView(requireContext())
            label.text = "Belum ada request tersimpan."
            list.addView(label)
        }
    }

    private fun loadRequest(r: ApiRequest) {
        current = r
        binding.nameInput.setText(r.name)
        binding.methodSpinner.setSelection(r.method.ordinal)
        binding.urlInput.setText(r.url)
        binding.queryInput.setText(r.query.filter { it.key.isNotEmpty() }.joinToString("\n") { "${it.key}= ${it.value}" })
        binding.headerInput.setText(r.headers.filter { it.key.isNotEmpty() }.joinToString("\n") { "${it.key}: ${it.value}" })
        binding.authSpinner.setSelection(r.auth.kind.ordinal)
        binding.bodyKindSpinner.setSelection(r.bodyKind.ordinal)
        binding.bodyInput.setText(r.body)
        binding.cookiesCheck.isChecked = r.cookiesEnabled
        binding.statusText.text = r.lastResponse?.let {
            "Terakhir: ${it.statusText} • ${it.durationMs} ms • ${AiToolFiles.formatBytes(it.size)}"
        } ?: "Belum pernah dikirim."
        binding.responseView.setText(r.lastResponse?.body ?: "")
        refreshAuthFields()
    }

    private fun refreshAuthFields() {
        val fields = binding.authFields
        fields.removeAllViews()
        val kind = ApiAuthKind.values().getOrNull(binding.authSpinner.selectedItemPosition) ?: ApiAuthKind.NONE
        fun label(text: String) {
            val tv = TextView(requireContext())
            tv.text = text
            fields.addView(tv)
        }
        fun edit(hint: String, password: Boolean): EditText {
            val et = EditText(requireContext())
            et.hint = hint
            if (password) et.inputType = InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
            fields.addView(et)
            return et
        }
        val r = current
        when (kind) {
            ApiAuthKind.BASIC -> {
                label("Username")
                authUser = edit("username", false).also { it.setText(r?.auth?.username ?: "") }
                label("Password (disimpan terenkripsi)")
                authPass = edit("password", true).also { it.setText(r?.auth?.password ?: "") }
            }
            ApiAuthKind.BEARER -> {
                label("Token (disimpan terenkripsi)")
                authToken = edit("token", true).also { it.setText(r?.auth?.token ?: "") }
            }
            ApiAuthKind.API_KEY -> {
                label("Nama header")
                authHeaderName = edit("X-API-Key", false).also { it.setText(r?.auth?.headerName ?: "X-API-Key") }
                label("Kunci (disimpan terenkripsi)")
                authKey = edit("kunci", true).also { it.setText(r?.auth?.key ?: "") }
            }
            ApiAuthKind.NONE -> {}
        }
    }

    private fun parsePairs(text: String, sep: String): MutableList<ApiKeyValue> {
        val out = mutableListOf<ApiKeyValue>()
        for (line in text.split('\n')) {
            val idx = line.indexOf(sep)
            if (idx <= 0) continue
            val key = line.substring(0, idx).trim()
            val value = line.substring(idx + sep.length).trim()
            if (key.isEmpty()) continue
            out.add(ApiKeyValue(UUID.randomUUID().toString(), true, key, value))
        }
        return out
    }

    private fun saveCurrent() {
        val r = current ?: return
        r.name = binding.nameInput.text.toString().trim().ifEmpty { "New Request" }
        r.method = ApiMethod.values()[binding.methodSpinner.selectedItemPosition]
        r.url = binding.urlInput.text.toString().trim()
        r.query = parsePairs(binding.queryInput.text.toString(), "=")
        r.headers = parsePairs(binding.headerInput.text.toString(), ":")
        r.auth.kind = ApiAuthKind.values()[binding.authSpinner.selectedItemPosition]
        r.auth.username = authUser?.text?.toString() ?: ""
        r.auth.password = authPass?.text?.toString() ?: ""
        r.auth.token = authToken?.text?.toString() ?: ""
        r.auth.headerName = authHeaderName?.text?.toString()?.trim()?.ifEmpty { "X-API-Key" } ?: "X-API-Key"
        r.auth.key = authKey?.text?.toString() ?: ""
        r.bodyKind = ApiBodyKind.values()[binding.bodyKindSpinner.selectedItemPosition]
        r.body = binding.bodyInput.text.toString()
        r.cookiesEnabled = binding.cookiesCheck.isChecked
        store.upsert(r)
    }
}
