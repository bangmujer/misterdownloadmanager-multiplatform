package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.TextView
import androidx.fragment.app.Fragment
import com.bangmujer.misterdownloadmanager.databinding.FragmentDevtoolsBinding
import org.json.JSONObject
import java.util.concurrent.Executors

/**
 * DevTools penuh (Batch C, port iOS DevToolsView): Console + REPL,
 * Elements (tap-to-inspect), Network (daftar + detail + resource),
 * Storage (dump + hapus). Data dari devtools-bridge.js lewat channel
 * MdmDevTools → DevToolsStore (per tab aktif).
 *
 * Eval JS harus dari thread latar (BrowserFragment.evalPageJs mengembalikan
 * "" kalau dipanggil di thread UI) — semua eval di sini lewat executor.
 */
class DevToolsFragment : Fragment() {
    private var _binding: FragmentDevtoolsBinding? = null
    private val binding get() = _binding!!
    private val executor = Executors.newSingleThreadExecutor()

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        _binding = FragmentDevtoolsBinding.inflate(inflater, container, false)
        DevToolsStore.onChanged = { tabId ->
            activity?.runOnUiThread {
                val browser = (activity as? MainActivity)?.browserFragment()
                if (browser != null && browser.activeTabId() == tabId) refresh()
            }
        }
        binding.replRunButton.setOnClickListener { runRepl() }
        binding.clearConsoleButton.setOnClickListener {
            val browser = (activity as? MainActivity)?.browserFragment() ?: return@setOnClickListener
            DevToolsStore.clearTab(browser.activeTabId())
            refresh()
        }
        binding.inspectStartButton.setOnClickListener {
            evalInActiveTab("devtools-inspect-start.js") { _ ->
                requireActivity().runOnUiThread { binding.replOutput.setText("Mode inspect aktif — klik elemen di halaman.") }
            }
        }
        binding.inspectStopButton.setOnClickListener {
            evalInActiveTab("devtools-inspect-stop.js") { _ ->
                requireActivity().runOnUiThread { binding.replOutput.setText("Inspect berhenti.") }
            }
        }
        binding.loadResourcesButton.setOnClickListener {
            evalInActiveTab("devtools-resources.js") { json ->
                val browser = (activity as? MainActivity)?.browserFragment() ?: return@evalInActiveTab
                DevToolsStore.setResources(browser.activeTabId(), DevToolsStore.parseResources(json))
            }
        }
        binding.loadStorageButton.setOnClickListener {
            evalInActiveTab("devtools-storage.js") { json ->
                val browser = (activity as? MainActivity)?.browserFragment() ?: return@evalInActiveTab
                DevToolsStore.setStorage(browser.activeTabId(), DevToolsStore.parseStorage(json))
            }
        }
        binding.clearStorageButton.setOnClickListener {
            evalScript("try{localStorage.clear();sessionStorage.clear();}catch(e){} 'dihapus';") { _ ->
                val browser = (activity as? MainActivity)?.browserFragment() ?: return@evalScript
                DevToolsStore.setStorage(browser.activeTabId(), DevStorageDump("", emptyMap(), emptyMap()))
            }
        }
        binding.loadPageInfoButton.setOnClickListener {
            evalInActiveTab("devtools-pageinfo.js") { json ->
                val browser = (activity as? MainActivity)?.browserFragment() ?: return@evalInActiveTab
                DevToolsStore.setPageInfo(browser.activeTabId(), json)
            }
        }
        refresh()
        return binding.root
    }

    override fun onDestroyView() {
        super.onDestroyView()
        DevToolsStore.onChanged = null
        _binding = null
        executor.shutdown()
    }

    private fun browser(): BrowserFragment? = (activity as? MainActivity)?.browserFragment()

    /** Eval file JS on-demand dari assets di tab aktif (thread latar). */
    private fun evalInActiveTab(assetFile: String, onResult: (String) -> Unit) {
        executor.execute {
            val script = try {
                requireContext().assets.open(assetFile).bufferedReader().use { it.readText() }
            } catch (_: Exception) {
                ""
            }
            if (script.isEmpty()) return@execute
            val result = browser()?.evalPageJs(script) ?: ""
            onResult(result)
        }
    }

    /** Eval skrip mentah di tab aktif (thread latar). */
    private fun evalScript(script: String, onResult: (String) -> Unit) {
        executor.execute {
            val result = browser()?.evalPageJs(script) ?: ""
            onResult(result)
        }
    }

    private fun runRepl() {
        val code = binding.replInput.text.toString()
        if (code.isBlank()) return
        val wrapped = "(function(){ try { var r = eval(" + JSONObject.quote(code) + "); " +
            "if (r === undefined) return 'undefined'; if (typeof r === 'function') return '[function ' + (r.name||'') + ']'; " +
            "try { return JSON.stringify(r); } catch(e) { return String(r); } } catch(e) { return 'Error: ' + e.message; } })()"
        evalScript(wrapped) { result ->
            requireActivity().runOnUiThread {
                binding.replOutput.setText(if (result.length > 8000) result.take(8000) + "\n…(dipotong)" else result)
            }
        }
    }

    private fun refresh() {
        val browser = browser() ?: return
        val tabId = browser.activeTabId()
        val store = DevToolsStore
        binding.consoleView.setText(
            DevToolsLog.recent(tabId).joinToString("\n") { e ->
                val time = java.text.SimpleDateFormat("HH:mm:ss", java.util.Locale.getDefault())
                    .format(java.util.Date(e.timeMs))
                "[$time] [${e.level}] ${e.text}"
            })
        val el = store.inspected(tabId)
        binding.inspectInfo.text = if (el == null) {
            "Belum ada elemen yang dipilih."
        } else {
            "<${el.tag}> id=\"${el.id}\" class=\"${el.classes}\"\n${el.rect}\nTeks: ${el.text}\n" +
                "Style: ${el.style.entries.joinToString(", ") { "${it.key}: ${it.value}" }}\nHTML: ${el.html}"
        }
        binding.networkList.removeAllViews()
        for (n in store.network(tabId)) {
            val row = Button(requireContext())
            row.text = "${n.method} ${n.status} ${n.url} (${n.durationMs} ms)"
            row.textAlignment = View.TEXT_ALIGNMENT_TEXT_START
            row.setOnClickListener { showNetDetail(n) }
            binding.networkList.addView(row)
        }
        binding.resourceList.removeAllViews()
        for (r in store.resources(tabId)) {
            val row = TextView(requireContext())
            row.text = "${r.type} ${r.name} (${r.duration} ms, ${r.size} B)"
            binding.resourceList.addView(row)
        }
        val dump = store.storage(tabId)
        binding.storageView.setText(if (dump == null) {
            "Belum dimuat — klik \"Muat storage\"."
        } else {
            "Cookie: ${dump.cookie}\n\nlocalStorage:\n" +
                dump.local.entries.joinToString("\n") { "${it.key} = ${it.value}" } +
                "\n\nsessionStorage:\n" + dump.session.entries.joinToString("\n") { "${it.key} = ${it.value}" }
        })
        binding.pageInfoText.text = store.pageInfo(tabId)?.let { "Info halaman: $it" } ?: ""
    }

    private fun showNetDetail(n: DevNetworkEntry) {
        val sb = StringBuilder()
        sb.appendLine("${n.method} ${n.url}")
        sb.appendLine("Status: ${n.status} • ${n.durationMs} ms • ${n.mimeType}")
        sb.appendLine("Request headers:")
        for ((k, v) in n.requestHeaders) sb.appendLine("  $k: $v")
        if (n.requestBody.isNotEmpty()) sb.appendLine("Request body:\n" + n.requestBody.take(4000))
        sb.appendLine("Response headers:")
        for ((k, v) in n.responseHeaders) sb.appendLine("  $k: $v")
        if (n.responseBody.isNotEmpty()) sb.appendLine("Response body:\n" + n.responseBody.take(8000))
        binding.networkDetail.setText(sb.toString())
    }
}
