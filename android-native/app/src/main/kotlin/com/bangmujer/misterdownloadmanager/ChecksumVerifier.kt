package com.bangmujer.misterdownloadmanager

import java.io.File
import java.io.FileInputStream
import java.security.MessageDigest

/** Verifikasi checksum file unduhan (port iOS: MD5 / SHA-1 / SHA-256; padanan C# ChecksumVerifier). */
object ChecksumVerifier {
    fun compute(path: String, algorithm: String): String {
        val digest = when (algorithm.uppercase()) {
            "MD5" -> MessageDigest.getInstance("MD5")
            "SHA1", "SHA-1" -> MessageDigest.getInstance("SHA-1")
            "SHA256", "SHA-256" -> MessageDigest.getInstance("SHA-256")
            else -> throw IllegalArgumentException("Algoritma checksum tidak dikenal: $algorithm")
        }
        FileInputStream(File(path)).use { input ->
            val buf = ByteArray(8192)
            var n: Int
            while (input.read(buf).also { n = it } != -1) digest.update(buf, 0, n)
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    fun verify(path: String, algorithm: String, expected: String): Boolean {
        val clean = expected.trim().lowercase()
        if (clean.isEmpty()) return true
        return compute(path, algorithm) == clean
    }
}
