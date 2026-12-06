package com.bangmujer.misterdownloadmanager

import android.os.Bundle
import android.view.LayoutInflater
import android.view.View
import android.view.ViewGroup
import android.widget.ArrayAdapter
import android.widget.CheckBox
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.Spinner
import android.widget.TextView
import androidx.appcompat.app.AlertDialog
import androidx.fragment.app.Fragment

/**
 * Editor aturan intercept / breakpoint (Batch D v0.7.0).
 * Aturan disimpan ke mdm-intercept-rules.json dan di-push ke halaman
 * aktif lewat InterceptRuleStore.buildPushScript().
 */
class InterceptRulesFragment : Fragment() {
    private lateinit var store: InterceptRuleStore
    private lateinit var listLayout: LinearLayout
    private lateinit var enabledBox: CheckBox

    override fun onCreateView(inflater: LayoutInflater, container: ViewGroup?, savedInstanceState: Bundle?): View {
        val ctx = requireContext()
        store = InterceptRuleStore(ctx.filesDir).also { it.load() }
        val root = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(32, 32, 32, 32)
        }
        root.addView(TextView(ctx).apply {
            text = "Aturan dicocokkan dengan substring URL (aturan pertama yang cocok menang). Mode Intercept jalan diam-diam; Breakpoint menahan request sampai user memilih. Hanya fetch/XHR yang bisa di-intercept — navigasi, gambar, dan WebSocket tidak."
        })
        enabledBox = CheckBox(ctx).apply {
            text = "Aktifkan intercept (master switch)"
            isChecked = store.enabled
            setOnCheckedChangeListener { _, checked ->
                store.enabled = checked
                saveAndPush()
            }
        }
        root.addView(enabledBox)
        listLayout = LinearLayout(ctx).apply { orientation = LinearLayout.VERTICAL }
        root.addView(listLayout)
        val addBtn = android.widget.Button(ctx).apply {
            text = "＋ Tambah aturan"
            setOnClickListener { editRule(null) }
        }
        root.addView(addBtn)
        val scroll = android.widget.ScrollView(ctx)
        scroll.addView(root)
        refreshList()
        return scroll
    }

    private fun saveAndPush() {
        store.save()
        (activity as? MainActivity)?.browserFragment()?.let { bf ->
            bf.evalPageJsAsync(store.buildPushScript())
        }
    }

    private fun refreshList() {
        listLayout.removeAllViews()
        val ctx = requireContext()
        if (store.rules.isEmpty()) {
            listLayout.addView(TextView(ctx).apply { text = "Belum ada aturan." })
            return
        }
        for (rule in store.rules) {
            val row = LinearLayout(ctx).apply {
                orientation = LinearLayout.HORIZONTAL
                setPadding(0, 16, 0, 16)
            }
            row.addView(TextView(ctx).apply {
                text = "${rule.name} — ${rule.modeLabel} / ${rule.actionLabel} — ${rule.match}${if (rule.enabled) "" else " (nonaktif)"}"
                layoutParams = LinearLayout.LayoutParams(0, LinearLayout.LayoutParams.WRAP_CONTENT, 1f)
            })
            row.addView(android.widget.Button(ctx).apply {
                text = "Edit"
                setOnClickListener { editRule(rule) }
            })
            row.addView(android.widget.Button(ctx).apply {
                text = "Hapus"
                setOnClickListener {
                    store.rules.remove(rule)
                    saveAndPush()
                    refreshList()
                }
            })
            listLayout.addView(row)
        }
    }

    private fun editRule(existing: InterceptRule?) {
        val ctx = requireContext()
        val nameEdit = EditText(ctx).apply { setText(existing?.name ?: "") }
        val matchEdit = EditText(ctx).apply { setText(existing?.match ?: "") }
        val modeSpinner = Spinner(ctx).apply {
            adapter = ArrayAdapter(ctx, android.R.layout.simple_spinner_dropdown_item, listOf("Intercept", "Breakpoint"))
            setSelection(if (existing?.mode == InterceptMode.BREAKPOINT) 1 else 0)
        }
        val actionSpinner = Spinner(ctx).apply {
            adapter = ArrayAdapter(ctx, android.R.layout.simple_spinner_dropdown_item,
                listOf("Blokir request", "Ganti URL", "Set header", "Ganti body", "Ganti respons"))
            setSelection(when (existing?.action) {
                InterceptAction.REPLACE_URL -> 1
                InterceptAction.SET_HEADER -> 2
                InterceptAction.REPLACE_BODY -> 3
                InterceptAction.REPLACE_RESPONSE -> 4
                else -> 0
            })
        }
        val valueEdit = EditText(ctx).apply {
            setSingleLine(false)
            setText(existing?.value ?: "")
            minLines = 3
        }
        val headerEdit = EditText(ctx).apply { setText(existing?.header ?: "") }
        val enabledCheck = CheckBox(ctx).apply {
            text = "Aktif"
            isChecked = existing?.enabled ?: true
        }
        val layout = LinearLayout(ctx).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 24, 48, 0)
            addView(TextView(ctx).apply { text = "Nama:" })
            addView(nameEdit)
            addView(TextView(ctx).apply { text = "Match (substring URL):" })
            addView(matchEdit)
            addView(TextView(ctx).apply { text = "Mode:" })
            addView(modeSpinner)
            addView(TextView(ctx).apply { text = "Aksi:" })
            addView(actionSpinner)
            addView(TextView(ctx).apply { text = "Nilai (URL pengganti / nilai header / body / respons):" })
            addView(valueEdit)
            addView(TextView(ctx).apply { text = "Nama header (hanya untuk aksi Set header):" })
            addView(headerEdit)
            addView(enabledCheck)
        }
        AlertDialog.Builder(ctx)
            .setTitle(if (existing == null) "Tambah aturan" else "Edit aturan")
            .setView(layout)
            .setPositiveButton("Simpan") { _, _ ->
                if (matchEdit.text.toString().isBlank()) return@setPositiveButton
                val rule = InterceptRule(
                    id = existing?.id ?: java.util.UUID.randomUUID().toString().replace("-", "").take(8),
                    name = nameEdit.text.toString().trim().ifEmpty { matchEdit.text.toString().trim() },
                    match = matchEdit.text.toString().trim(),
                    mode = if (modeSpinner.selectedItemPosition == 1) InterceptMode.BREAKPOINT else InterceptMode.INTERCEPT,
                    action = when (actionSpinner.selectedItemPosition) {
                        1 -> InterceptAction.REPLACE_URL
                        2 -> InterceptAction.SET_HEADER
                        3 -> InterceptAction.REPLACE_BODY
                        4 -> InterceptAction.REPLACE_RESPONSE
                        else -> InterceptAction.BLOCK
                    },
                    value = valueEdit.text.toString(),
                    header = headerEdit.text.toString().trim(),
                    enabled = enabledCheck.isChecked
                )
                if (existing == null) store.rules.add(rule)
                else {
                    val i = store.rules.indexOf(existing)
                    if (i >= 0) store.rules[i] = rule
                }
                saveAndPush()
                refreshList()
            }
            .setNegativeButton("Batal", null)
            .show()
    }
}
