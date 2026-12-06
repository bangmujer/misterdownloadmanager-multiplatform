package com.bangmujer.misterdownloadmanager

import java.io.File
import javax.crypto.Cipher
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * Kripto MEGA (port Kotlin dari Mdm.Core MegaCrypto):
 * kunci file tersimpan "merged" (16 byte pertama = AES key XOR 16 byte
 * kedua/MAC); unmerge = XOR. File diunduh terenkripsi AES-128-CTR
 * (IV = nonce 8 byte + 8 byte nol) lalu didekripsi streaming.
 * Atribut ("MEGA" + JSON {"n": nama}) dienkripsi AES-128-CBC tanpa
 * padding, IV nol. Kunci folder dibuka dengan AES-128-ECB.
 * Murni javax.crypto + decode Base64 tangan — tanpa dependensi Android,
 * supaya bisa diuji unit di JVM biasa.
 */
object MegaCrypto {

    private val B64_ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"

    /** Base64 standar (dengan padding otomatis) — tanpa android.util.Base64. */
    fun base64Decode(s: String): ByteArray {
        var t = s.trim()
        while (t.length % 4 != 0) t += "="
        val out = ArrayList<Byte>()
        var i = 0
        while (i < t.length) {
            val c0 = B64_ALPHABET.indexOf(t[i])
            val c1 = B64_ALPHABET.indexOf(t[i + 1])
            val c2 = if (i + 2 < t.length && t[i + 2] != '=') B64_ALPHABET.indexOf(t[i + 2]) else -1
            val c3 = if (i + 3 < t.length && t[i + 3] != '=') B64_ALPHABET.indexOf(t[i + 3]) else -1
            if (c0 < 0 || c1 < 0) break
            val b0 = (c0 shl 2) or (c1 shr 4)
            out.add(b0.toByte())
            if (c2 >= 0) {
                val b1 = ((c1 and 0x0F) shl 4) or (c2 shr 2)
                out.add(b1.toByte())
            }
            if (c3 >= 0) {
                val b2 = ((c2 and 0x03) shl 6) or c3
                out.add(b2.toByte())
            }
            i += 4
        }
        return out.toByteArray()
    }

    fun base64UrlDecode(s: String): ByteArray =
        base64Decode(s.replace('-', '+').replace('_', '/'))

    /** Unmerge kunci 32 byte: 16 byte pertama XOR 16 byte kedua. XOR inversnya sendiri (merge = unmerge). */
    fun unmergeKey(merged: ByteArray): ByteArray {
        if (merged.size < 32) return merged.copyOf()
        val out = merged.copyOf()
        for (i in 0 until 16) out[i] = (out[i].toInt() xor out[16 + i].toInt()).toByte()
        return out
    }

    fun mergeKey(unmerged: ByteArray): ByteArray = unmergeKey(unmerged)

    fun ecbDecrypt(key16: ByteArray, data: ByteArray): ByteArray {
        val cipher = Cipher.getInstance("AES/ECB/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(key16, "AES"))
        return cipher.doFinal(data)
    }

    fun cbcDecryptNoPadding(key16: ByteArray, data: ByteArray): ByteArray {
        val cipher = Cipher.getInstance("AES/CBC/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(key16, "AES"), IvParameterSpec(ByteArray(16)))
        return cipher.doFinal(data)
    }

    /** Dekripsi atribut MEGA ("MEGA" + JSON + NUL padding) → nama file, atau null. */
    fun decryptAttrs(atB64: String, aesKey: ByteArray): String? {
        return try {
            val enc = base64Decode(atB64)
            if (enc.isEmpty() || enc.size % 16 != 0) return null
            val plain = cbcDecryptNoPadding(aesKey, enc)
            if (plain.size < 4 || plain[0] != 0x4D.toByte() || plain[1] != 0x45.toByte() ||
                plain[2] != 0x47.toByte() || plain[3] != 0x41.toByte()
            ) return null
            var end = 4
            while (end < plain.size && plain[end] != 0.toByte()) end++
            val json = String(plain, 4, end - 4, Charsets.UTF_8)
            extractJsonString(json, "n")
        } catch (_: Exception) {
            null
        }
    }

    /** Ambil nilai string key JSON sederhana {"n": "nama"} — cukup untuk atribut MEGA. */
    fun extractJsonString(json: String, key: String): String? {
        val needle = "\"$key\""
        var idx = json.indexOf(needle)
        while (idx >= 0) {
            var i = idx + needle.length
            while (i < json.length && (json[i] == ' ' || json[i] == ':')) i++
            if (i < json.length && json[i] == '"') {
                val sb = StringBuilder()
                i++
                while (i < json.length) {
                    val c = json[i]
                    if (c == '\\' && i + 1 < json.length) {
                        when (json[i + 1]) {
                            '"' -> sb.append('"')
                            '\\' -> sb.append('\\')
                            '/' -> sb.append('/')
                            'n' -> sb.append('\n')
                            't' -> sb.append('\t')
                            'r' -> sb.append('\r')
                            'u' -> {
                                if (i + 5 < json.length) {
                                    sb.append(json.substring(i + 2, i + 6).toIntOrNull(16)?.toChar() ?: '?')
                                    i += 4
                                }
                            }
                            else -> sb.append(json[i + 1])
                        }
                        i += 2
                    } else if (c == '"') {
                        val v = sb.toString()
                        return if (v.isEmpty()) null else v
                    } else {
                        sb.append(c)
                        i++
                    }
                }
                return null
            }
            idx = json.indexOf(needle, idx + 1)
        }
        return null
    }

    /**
     * Dekripsi file terenkripsi (AES-128-CTR) streaming, chunk 4 MB.
     * [key32] = kunci merged 32 byte (di-unmerge di dalam).
     */
    fun decryptFile(
        encrypted: File,
        output: File,
        key32: ByteArray,
        onProgress: ((Long) -> Unit)? = null
    ) {
        val unmerged = unmergeKey(key32)
        val keyBytes = unmerged.copyOfRange(0, 16)
        val nonce = unmerged.copyOfRange(16, 24)
        val iv = ByteArray(16)
        nonce.copyInto(iv, 0)
        val cipher = Cipher.getInstance("AES/CTR/NoPadding")
        cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(keyBytes, "AES"), IvParameterSpec(iv))
        val buf = ByteArray(4 * 1024 * 1024)
        var done = 0L
        encrypted.inputStream().buffered(1 shl 20).use { input ->
            output.outputStream().buffered(1 shl 20).use { out ->
                while (true) {
                    val read = input.read(buf)
                    if (read <= 0) break
                    val dec = cipher.update(buf, 0, read)
                    if (dec != null && dec.isNotEmpty()) out.write(dec)
                    done += read
                    onProgress?.invoke(done)
                }
                val tail = cipher.doFinal()
                if (tail != null && tail.isNotEmpty()) out.write(tail)
            }
        }
    }
}
