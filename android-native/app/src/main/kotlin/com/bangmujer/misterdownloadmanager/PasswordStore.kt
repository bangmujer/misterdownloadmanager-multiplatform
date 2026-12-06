package com.bangmujer.misterdownloadmanager

import org.json.JSONArray
import org.json.JSONObject
import java.security.SecureRandom

/**
 * Manajer kata sandi (slice 5): entri + penyimpanan terenkripsi
 * (SecretStore) + generator + skrip isi-otomatis. Port
 * PasswordManager Dart.
 */
data class PasswordEntry(
    val id: String,
    val site: String,
    val username: String,
    val password: String
) {
    fun toJson(): JSONObject {
        val o = JSONObject()
        o.put("id", id)
        o.put("site", site)
        o.put("username", username)
        o.put("password", password)
        return o
    }

    companion object {
        fun fromJson(o: JSONObject): PasswordEntry = PasswordEntry(
            id = o.optString("id", System.currentTimeMillis().toString()),
            site = o.optString("site", ""),
            username = o.optString("username", ""),
            password = o.optString("password", "")
        )
    }
}

object PasswordStore {
    private const val KEY = "mdm_passwords_v1"

    fun load(): MutableList<PasswordEntry> {
        val raw = SecretStore.get(KEY) ?: return mutableListOf()
        return try {
            val arr = JSONArray(raw)
            val list = mutableListOf<PasswordEntry>()
            for (i in 0 until arr.length()) list.add(PasswordEntry.fromJson(arr.getJSONObject(i)))
            list
        } catch (e: Exception) {
            mutableListOf()
        }
    }

    fun save(entries: List<PasswordEntry>) {
        val arr = JSONArray()
        for (e in entries) arr.put(e.toJson())
        SecretStore.set(KEY, arr.toString())
    }

    /** Cari entri untuk host (case-insensitive, cocok akhiran host). */
    fun forHost(host: String): List<PasswordEntry> {
        val h = host.lowercase()
        return load().filter {
            val s = it.site.lowercase()
            h == s || h.endsWith(".$s") || s.endsWith(".$h")
        }
    }
}

object PasswordGenerator {
    private val LOWER = "abcdefghijklmnopqrstuvwxyz"
    private val UPPER = "ABCDEFGHIJKLMNOPQRSTUVWXYZ"
    private val DIGITS = "0123456789"
    private val SYMBOLS = "!@#$%^&*"

    /** 16 karakter default, DIJAMIN satu dari tiap kelas (huruf kecil /
     * besar / digit / simbol) lalu diacak — sama seperti Dart. */
    fun generate(length: Int = 16): String {
        require(length >= 4) { "panjang minimal 4" }
        val rnd = SecureRandom()
        val chars = mutableListOf<Char>()
        chars.add(LOWER[rnd.nextInt(LOWER.length)])
        chars.add(UPPER[rnd.nextInt(UPPER.length)])
        chars.add(DIGITS[rnd.nextInt(DIGITS.length)])
        chars.add(SYMBOLS[rnd.nextInt(SYMBOLS.length)])
        val all = LOWER + UPPER + DIGITS + SYMBOLS
        repeat(length - 4) { chars.add(all[rnd.nextInt(all.length)]) }
        chars.shuffle(rnd)
        return chars.joinToString("")
    }
}

/** Skrip isi-otomatis (port buildAutofillScript Dart): cari kolom
 * password + kolom pengguna di form yang sama, isi nilainya, kirim
 * event input/change. */
object AutofillScript {
    fun build(entry: PasswordEntry): String {
        val user = JSONObject.quote(entry.username)
        val pass = JSONObject.quote(entry.password)
        return """
            (function () {
              var pw = document.querySelector('input[type=password]');
              if (!pw) return 'no-password-field';
              var form = pw.form || pw.closest('form') || document;
              var user = form.querySelector('input[type=email], input[type=text], input[name*=user i], input[name*=email i]');
              function set(el, v) {
                var setter = Object.getOwnPropertyDescriptor(window.HTMLInputElement.prototype, 'value').set;
                setter.call(el, v);
                el.dispatchEvent(new Event('input', { bubbles: true }));
                el.dispatchEvent(new Event('change', { bubbles: true }));
              }
              if (user) set(user, $user);
              set(pw, $pass);
              return 'filled';
            })();
        """.trimIndent()
    }
}
