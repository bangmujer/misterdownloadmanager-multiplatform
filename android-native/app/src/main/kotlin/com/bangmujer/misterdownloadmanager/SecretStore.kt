package com.bangmujer.misterdownloadmanager

import android.content.Context
import android.content.SharedPreferences
import androidx.security.crypto.EncryptedSharedPreferences
import androidx.security.crypto.MasterKeys

/**
 * Penyimpanan rahasia (slice 5): kata sandi + kunci API AI di
 * EncryptedSharedPreferences (AES-256-GCM, kunci di AndroidKeyStore).
 * Kalau init terenkripsi gagal (mis. KeyStore rusak), jatuh ke
 * SharedPreferences biasa — rahasia tetap tersimpan, tapi tidak
 * terenkripsi (ditandai lewat [encrypted] = false).
 */
object SecretStore {
    private var prefs: SharedPreferences? = null
    private var ready = false
    var encrypted: Boolean = false
        private set

    @Synchronized
    fun init(context: Context) {
        if (ready) return
        prefs = try {
            // security-crypto 1.0.0 (stabil): MasterKeys + alias string.
            // MasterKey.Builder baru ada di 1.1.0-alpha — sengaja tidak
            // dipakai (alpha di manajer kata sandi).
            val masterKeyAlias = MasterKeys.getOrCreate(MasterKeys.AES256_GCM_SPEC)
            val p = EncryptedSharedPreferences.create(
                "mdm_secrets", masterKeyAlias, context,
                EncryptedSharedPreferences.PrefKeyEncryptionScheme.AES256_SIV,
                EncryptedSharedPreferences.PrefValueEncryptionScheme.AES256_GCM)
            encrypted = true
            p
        } catch (e: Exception) {
            encrypted = false
            context.getSharedPreferences("mdm_secrets_plain", Context.MODE_PRIVATE)
        }
        ready = true
    }

    fun get(key: String): String? = try { prefs?.getString(key, null) } catch (e: Exception) { null }

    fun set(key: String, value: String) {
        try { prefs?.edit()?.putString(key, value)?.apply() } catch (e: Exception) { }
    }

    fun delete(key: String) {
        try { prefs?.edit()?.remove(key)?.apply() } catch (e: Exception) { }
    }
}
