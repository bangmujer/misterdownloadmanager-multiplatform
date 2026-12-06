package com.bangmujer.mjrbrowser

import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.io.InputStream
import java.security.SecureRandom
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale
import java.util.TimeZone
import java.util.zip.GZIPInputStream
import java.util.zip.GZIPOutputStream
import javax.crypto.Cipher
import javax.crypto.Mac
import javax.crypto.spec.GCMParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * Backup & restore tar.gz (Batch E v0.7.0 — port iOS BackupRestore.swift
 * v1.1.22). Format SAMA dengan C# (Mdm.Core/BackupRestore.cs) dan iOS:
 * file .tgz yang isinya manifest.json + file JSON + vault.json +
 * Downloads/... — SELURUH file disegel passphrase (envelope "MDM1",
 * AES-GCM per chunk 1 MiB, kunci PBKDF2-HMAC-SHA256 100k putaran).
 * File tanpa magic = .tgz polos lama, tetap bisa di-restore.
 *
 * Beda dari iOS: TIDAK ada remoteToken (token server FileSharing di sini
 * dibuat baru tiap server jalan); sebagai gantinya ada teraboxNdus +
 * aiKey, yang di sini tersimpan di luar SecretStore terenkripsi.
 */
class BackupException(message: String) : Exception(message)

data class VaultLogin(val id: String, val value: String)

data class VaultApiSecret(
    val requestId: String,
    val password: String?,
    val token: String?,
    val key: String?
)

data class VaultPayload(
    val passwords: List<VaultLogin> = emptyList(),
    val debrid: Map<String, String> = emptyMap(),
    val teraboxNdus: String? = null,
    val aiKey: String? = null,
    val apiSecrets: List<VaultApiSecret> = emptyList()
) {
    val isEmpty: Boolean
        get() = passwords.isEmpty() && debrid.isEmpty() &&
            teraboxNdus.isNullOrEmpty() && aiKey.isNullOrEmpty() && apiSecrets.isEmpty()
    val secretCount: Int
        get() = debrid.size + apiSecrets.size +
            (if (teraboxNdus.isNullOrEmpty()) 0 else 1) +
            (if (aiKey.isNullOrEmpty()) 0 else 1)

    fun toJson(): JSONObject {
        val o = JSONObject()
        o.put("passwords", JSONArray(passwords.map { JSONObject().put("id", it.id).put("value", it.value) }))
        val d = JSONObject()
        debrid.forEach { (k, v) -> d.put(k, v) }
        o.put("debrid", d)
        if (teraboxNdus != null) o.put("teraboxNdus", teraboxNdus)
        if (aiKey != null) o.put("aiKey", aiKey)
        o.put("apiSecrets", JSONArray(apiSecrets.map {
            val s = JSONObject().put("requestId", it.requestId)
            if (it.password != null) s.put("password", it.password)
            if (it.token != null) s.put("token", it.token)
            if (it.key != null) s.put("key", it.key)
            s
        }))
        return o
    }

    companion object {
        fun fromJson(o: JSONObject): VaultPayload {
            val passwords = mutableListOf<VaultLogin>()
            o.optJSONArray("passwords")?.let { arr ->
                for (i in 0 until arr.length()) {
                    val e = arr.getJSONObject(i)
                    passwords.add(VaultLogin(e.optString("id"), e.optString("value")))
                }
            }
            val debrid = mutableMapOf<String, String>()
            o.optJSONObject("debrid")?.let { d ->
                val keys = d.keys()
                while (keys.hasNext()) {
                    val k = keys.next()
                    debrid[k] = d.optString(k)
                }
            }
            val apiSecrets = mutableListOf<VaultApiSecret>()
            o.optJSONArray("apiSecrets")?.let { arr ->
                for (i in 0 until arr.length()) {
                    val e = arr.getJSONObject(i)
                    apiSecrets.add(VaultApiSecret(
                        e.optString("requestId"),
                        e.optString("password").ifEmpty { null },
                        e.optString("token").ifEmpty { null },
                        e.optString("key").ifEmpty { null }
                    ))
                }
            }
            return VaultPayload(
                passwords,
                debrid,
                o.optString("teraboxNdus").ifEmpty { null },
                o.optString("aiKey").ifEmpty { null },
                apiSecrets
            )
        }
    }
}

data class BackupManifest(
    val formatVersion: Int = 1,
    val appVersion: String = "",
    val createdAt: String = "",
    val includesFiles: Boolean = false,
    val hasVault: Boolean = false,
    val files: List<String> = emptyList()
) {
    fun toJson(): JSONObject = JSONObject()
        .put("formatVersion", formatVersion)
        .put("appVersion", appVersion)
        .put("createdAt", createdAt)
        .put("includesFiles", includesFiles)
        .put("hasVault", hasVault)
        .put("files", JSONArray(files))

    companion object {
        fun fromJson(o: JSONObject): BackupManifest {
            val files = mutableListOf<String>()
            o.optJSONArray("files")?.let { arr ->
                for (i in 0 until arr.length()) files.add(arr.optString(i))
            }
            return BackupManifest(
                o.optInt("formatVersion", 0),
                o.optString("appVersion"),
                o.optString("createdAt"),
                o.optBoolean("includesFiles"),
                o.optBoolean("hasVault"),
                files
            )
        }
    }
}

/** Base64 standar ditulis tangan — java.util.Base64 butuh API 26+ dan
 *  android.util.Base64 stub di tes JVM; helper ini jalan di keduanya. */
object B64 {
    private const val ALPHABET = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789+/"
    private val REVERSE = IntArray(128) { -1 }.also {
        for (i in ALPHABET.indices) it[ALPHABET[i].code] = i
        it['='.code] = 0
    }

    fun encode(data: ByteArray): String {
        val sb = StringBuilder()
        var i = 0
        while (i < data.size) {
            val b0 = data[i].toInt() and 0xFF
            val b1 = if (i + 1 < data.size) data[i + 1].toInt() and 0xFF else 0
            val b2 = if (i + 2 < data.size) data[i + 2].toInt() and 0xFF else 0
            sb.append(ALPHABET[b0 shr 2])
            sb.append(ALPHABET[((b0 and 0x03) shl 4) or (b1 shr 4)])
            sb.append(if (i + 1 < data.size) ALPHABET[((b1 and 0x0F) shl 2) or (b2 shr 6)] else '=')
            sb.append(if (i + 2 < data.size) ALPHABET[b2 and 0x3F] else '=')
            i += 3
        }
        return sb.toString()
    }

    fun decode(s: String): ByteArray {
        val clean = s.filter { it != '\n' && it != '\r' && it != ' ' }
        if (clean.length % 4 != 0) throw IllegalArgumentException("Base64 tidak valid.")
        val out = mutableListOf<Byte>()
        var i = 0
        while (i < clean.length) {
            val c0 = REVERSE[clean[i].code]
            val c1 = REVERSE[clean[i + 1].code]
            val c2 = REVERSE[clean[i + 2].code]
            val c3 = REVERSE[clean[i + 3].code]
            if (c0 < 0 || c1 < 0 || c2 < 0 || c3 < 0) throw IllegalArgumentException("Base64 tidak valid.")
            out.add(((c0 shl 2) or (c1 shr 4)).toByte())
            if (clean[i + 2] != '=') out.add((((c1 and 0x0F) shl 4) or (c2 shr 2)).toByte())
            if (clean[i + 3] != '=') out.add((((c2 and 0x03) shl 6) or c3).toByte())
            i += 4
        }
        return out.toByteArray()
    }
}

/** Kripto vault + envelope (port iOS BackupCrypto + BackupEnvelope). */
object BackupCrypto {
    const val ITERATIONS = 100_000
    const val SALT_LENGTH = 16
    const val KEY_LENGTH = 32

    /**
     * PBKDF2-HMAC-SHA256 ditulis tangan (minSdk 24: SecretKeyFactory
     * "PBKDF2WithHmacSHA256" baru ada di API 26; iOS juga menulisnya
     * tangan karena CryptoKit tidak punya PBKDF2).
     */
    fun deriveKey(passphrase: String, salt: ByteArray): ByteArray {
        val mac = Mac.getInstance("HmacSHA256")
        mac.init(SecretKeySpec(passphrase.toByteArray(Charsets.UTF_8), "HmacSHA256"))
        val block = ByteArray(salt.size + 4)
        salt.copyInto(block)
        block[salt.size] = 0
        block[salt.size + 1] = 0
        block[salt.size + 2] = 0
        block[salt.size + 3] = 1
        var u = mac.doFinal(block)
        val out = u.copyOf()
        for (i in 1 until ITERATIONS) {
            u = mac.doFinal(u)
            for (j in out.indices) out[j] = (out[j].toInt() xor u[j].toInt()).toByte()
        }
        return out
    }

    /** Seal AES-GCM: combined = nonce(12) + ciphertext + tag(16). */
    fun sealAesGcm(plain: ByteArray, key: ByteArray): ByteArray {
        val nonce = ByteArray(12).also { SecureRandom().nextBytes(it) }
        val cipher = Cipher.getInstance("AES/GCM/NoPadding")
        cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, nonce))
        val out = cipher.doFinal(plain)
        return nonce + out
    }

    fun openAesGcm(combined: ByteArray, key: ByteArray): ByteArray {
        if (combined.size < 28) throw BackupException("Vault rusak.")
        val nonce = combined.copyOfRange(0, 12)
        val cipherText = combined.copyOfRange(12, combined.size)
        return try {
            val cipher = Cipher.getInstance("AES/GCM/NoPadding")
            cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(key, "AES"), GCMParameterSpec(128, nonce))
            cipher.doFinal(cipherText)
        } catch (e: Exception) {
            throw BackupException("Passphrase salah — vault tidak bisa dibuka.")
        }
    }

    fun sealVault(payload: VaultPayload, passphrase: String): String {
        val salt = ByteArray(SALT_LENGTH).also { SecureRandom().nextBytes(it) }
        val key = deriveKey(passphrase, salt)
        val blob = sealAesGcm(payload.toJson().toString().toByteArray(Charsets.UTF_8), key)
        return JSONObject()
            .put("version", 1)
            .put("kdf", "PBKDF2-HMAC-SHA256")
            .put("iterations", ITERATIONS)
            .put("salt", B64.encode(salt))
            .put("blob", B64.encode(blob))
            .toString()
    }

    fun openVault(vaultJson: String, passphrase: String): VaultPayload {
        val o = try {
            JSONObject(vaultJson)
        } catch (e: Exception) {
            throw BackupException("Vault rusak: ${e.message}")
        }
        if (o.optInt("version", 0) != 1) throw BackupException("Format vault tidak didukung.")
        val salt = try {
            B64.decode(o.optString("salt"))
        } catch (e: Exception) {
            throw BackupException("Vault rusak.")
        }
        val blob = try {
            B64.decode(o.optString("blob"))
        } catch (e: Exception) {
            throw BackupException("Vault rusak.")
        }
        val key = deriveKey(passphrase, salt)
        val plain = openAesGcm(blob, key)
        return try {
            VaultPayload.fromJson(JSONObject(String(plain, Charsets.UTF_8)))
        } catch (e: Exception) {
            throw BackupException("Isi vault tidak bisa dibaca.")
        }
    }
}

/** Envelope luar: seluruh file backup terenkripsi (port iOS BackupEnvelope). */
object BackupEnvelope {
    val MAGIC = byteArrayOf(0x4D, 0x44, 0x4D, 0x31) // "MDM1"
    const val CHUNK_PLAIN_SIZE = 1024 * 1024

    fun isEncrypted(file: File): Boolean {
        if (!file.exists() || file.length() < 4) return false
        return try {
            FileInputStream(file).use { readExactly(it, 4).contentEquals(MAGIC) }
        } catch (e: Exception) {
            false
        }
    }

    /** Baca tepat n byte (atau kurang bila EOF) — tanpa readNBytes (API 33+). */
    fun readExactly(inp: InputStream, n: Int): ByteArray {
        val buf = ByteArray(n)
        var got = 0
        while (got < n) {
            val r = inp.read(buf, got, n - got)
            if (r < 0) break
            got += r
        }
        return if (got == n) buf else buf.copyOf(got)
    }

    fun seal(input: File, output: File, passphrase: String) {
        val salt = ByteArray(BackupCrypto.SALT_LENGTH).also { SecureRandom().nextBytes(it) }
        val key = BackupCrypto.deriveKey(passphrase, salt)
        FileInputStream(input).use { inp ->
            FileOutputStream(output).use { out ->
                out.write(MAGIC)
                out.write(salt)
                val buf = ByteArray(CHUNK_PLAIN_SIZE)
                while (true) {
                    var n = 0
                    while (n < buf.size) {
                        val r = inp.read(buf, n, buf.size - n)
                        if (r < 0) break
                        n += r
                    }
                    if (n == 0) break
                    val combined = BackupCrypto.sealAesGcm(buf.copyOf(n), key)
                    out.write(
                        byteArrayOf(
                            (combined.size shr 24).toByte(),
                            (combined.size shr 16).toByte(),
                            (combined.size shr 8).toByte(),
                            combined.size.toByte()
                        )
                    )
                    out.write(combined)
                }
            }
        }
    }

    fun open(input: File, output: File, passphrase: String) {
        FileInputStream(input).use { inp ->
            FileOutputStream(output).use { out ->
                val head = readExactly(inp, 4)
                if (!head.contentEquals(MAGIC)) throw BackupException("Bukan backup terenkripsi.")
                val salt = readExactly(inp, BackupCrypto.SALT_LENGTH)
                if (salt.size != BackupCrypto.SALT_LENGTH) throw BackupException("Salt backup hilang.")
                val key = BackupCrypto.deriveKey(passphrase, salt)
                var chunkIndex = 0
                while (true) {
                    val lenBytes = ByteArray(4)
                    var read = 0
                    while (read < 4) {
                        val r = inp.read(lenBytes, read, 4 - read)
                        if (r < 0) break
                        read += r
                    }
                    if (read == 0) break
                    if (read != 4) throw BackupException("Backup terpotong.")
                    val sealedLen = ((lenBytes[0].toInt() and 0xFF) shl 24) or
                        ((lenBytes[1].toInt() and 0xFF) shl 16) or
                        ((lenBytes[2].toInt() and 0xFF) shl 8) or
                        (lenBytes[3].toInt() and 0xFF)
                    if (sealedLen <= 0 || sealedLen > CHUNK_PLAIN_SIZE + 64)
                        throw BackupException("Blok backup rusak.")
                    val sealedData = readExactly(inp, sealedLen)
                    if (sealedData.size != sealedLen) throw BackupException("Backup terpotong.")
                    val plain = try {
                        BackupCrypto.openAesGcm(sealedData, key)
                    } catch (e: BackupException) {
                        if (chunkIndex == 0) throw e
                        throw BackupException("Blok backup rusak.")
                    }
                    out.write(plain)
                    chunkIndex++
                }
            }
        }
    }
}

/**
 * Penulis/pembaca tar (ustar + GNU longname 'L') ditulis tangan —
 * Android tidak punya System.Formats.Tar. Kompatibel dengan tar yang
 * ditulis C# (TarEntryFormat.Gnu) dan iOS (ustar + GNU longname).
 */
object TarIO {
    private const val BLOCK = 512

    private fun octal(value: Long, width: Int): ByteArray {
        val s = java.lang.Long.toOctalString(value)
        val out = ByteArray(width)
        val digits = s.padStart(width - 1, '0')
        digits.toByteArray(Charsets.US_ASCII).copyInto(out, 0, 0, minOf(digits.length, width - 1))
        return out
    }

    fun write(output: File, entries: List<Pair<String, ByteArray>>) {
        FileOutputStream(output).use { out ->
            for ((name, data) in entries) {
                val nameBytes = name.toByteArray(Charsets.UTF_8)
                if (nameBytes.size > 100) {
                    // GNU longname: entri 'L' berisi nama lengkap + NUL.
                    writeHeader(out, "././@LongLink", 'L', (nameBytes.size + 1).toLong())
                    val longData = nameBytes + byteArrayOf(0)
                    out.write(longData)
                    pad(out, longData.size)
                }
                writeHeader(out, name, '0', data.size.toLong())
                out.write(data)
                pad(out, data.size)
            }
            out.write(ByteArray(BLOCK * 2))
        }
    }

    private fun pad(out: FileOutputStream, size: Int) {
        val rem = size % BLOCK
        if (rem != 0) out.write(ByteArray(BLOCK - rem))
    }

    private fun writeHeader(out: FileOutputStream, name: String, typeflag: Char, size: Long) {
        val header = ByteArray(BLOCK)
        val nameBytes = name.toByteArray(Charsets.UTF_8)
        nameBytes.copyInto(header, 0, 0, minOf(nameBytes.size, 100))
        "0000644\u0000".toByteArray(Charsets.US_ASCII).copyInto(header, 100)
        "0000000\u0000".toByteArray(Charsets.US_ASCII).copyInto(header, 108)
        "0000000\u0000".toByteArray(Charsets.US_ASCII).copyInto(header, 116)
        octal(size, 12).copyInto(header, 124)
        octal(System.currentTimeMillis() / 1000, 12).copyInto(header, 136)
        // checksum: 8 spasi dulu, dihitung, lalu ditulis.
        for (i in 148 until 156) header[i] = 0x20
        header[156] = typeflag.code.toByte()
        "ustar\u0000".toByteArray(Charsets.US_ASCII).copyInto(header, 257)
        "00".toByteArray(Charsets.US_ASCII).copyInto(header, 263)
        var sum = 0
        for (b in header) sum += b.toInt() and 0xFF
        val chk = "%06o\u0000 ".format(sum).toByteArray(Charsets.US_ASCII)
        chk.copyInto(header, 148, 0, minOf(chk.size, 8))
        out.write(header)
    }

    /** Baca semua entri reguler: nama → isi byte. */
    fun readAll(input: File): Map<String, ByteArray> {
        val result = LinkedHashMap<String, ByteArray>()
        FileInputStream(input).use { inp ->
            var longName: String? = null
            while (true) {
                val header = ByteArray(BLOCK)
                var read = 0
                while (read < BLOCK) {
                    val r = inp.read(header, read, BLOCK - read)
                    if (r < 0) break
                    read += r
                }
                if (read < BLOCK) break
                if (header.all { it == 0.toByte() }) break
                val name = String(header, 0, 100, Charsets.UTF_8).trimEnd('\u0000')
                val sizeStr = String(header, 124, 12, Charsets.US_ASCII).trim().trimEnd('\u0000')
                val size = if (sizeStr.isEmpty()) 0L else sizeStr.toLong(8)
                val typeflag = header[156].toInt().toChar()
                val data = ByteArray(size.toInt())
                var got = 0
                while (got < data.size) {
                    val r = inp.read(data, got, data.size - got)
                    if (r < 0) break
                    got += r
                }
                val skip = ((size + BLOCK - 1) / BLOCK * BLOCK - size).toInt()
                if (skip > 0) inp.skip(skip.toLong())
                when (typeflag) {
                    'L' -> longName = String(data, Charsets.UTF_8).trimEnd('\u0000')
                    '0', '\u0000' -> {
                        val fullName = longName ?: name
                        longName = null
                        result[fullName] = data
                    }
                    else -> longName = null // 'x'/'g' PAX dsb: dilewati
                }
            }
        }
        return result
    }
}

data class BackupInput(
    val appVersion: String,
    val platform: String,
    val includeFiles: Boolean,
    val passphrase: String,
    /** Nama di dalam tar → isi byte. */
    val jsonFiles: Map<String, ByteArray>,
    /** Path relatif di bawah Downloads/ + file di disk. */
    val downloads: List<Pair<String, File>>,
    val vault: VaultPayload?
)

data class BackupSummary(
    val fileName: String,
    val totalBytes: Long,
    val jsonFileCount: Int,
    val downloadsFileCount: Int,
    val downloadsBytes: Long,
    val loginCount: Int,
    val secretCount: Int
)

class RestoreData(
    val manifest: BackupManifest,
    /** Nama di dalam tar → isi byte (hanya file JSON). */
    val jsonFiles: Map<String, ByteArray>,
    /** Path relatif file unduhan di bawah Downloads/. */
    val downloadNames: List<String>,
    val vault: VaultPayload?,
    val stagingDir: File
) {
    fun dispose() {
        try {
            stagingDir.deleteRecursively()
        } catch (e: Exception) {
        }
    }
}

/** Engine backup & restore (port iOS BackupEngine + C# BackupEngine). */
object BackupEngine {
    const val FORMAT_VERSION = 1
    const val MANIFEST_NAME = "manifest.json"
    const val VAULT_NAME = "vault.json"
    const val DOWNLOADS_PREFIX = "Downloads/"

    fun createBackup(input: BackupInput, outputFile: File, workDir: File): BackupSummary {
        if (input.passphrase.isEmpty())
            throw BackupException("Backup ini terenkripsi — passphrase wajib diisi.")
        val hasVault = input.vault != null && !input.vault.isEmpty
        val includedJson = input.jsonFiles.keys.sorted()
        if (includedJson.isEmpty() && input.downloads.isEmpty() && !hasVault)
            throw BackupException("Tidak ada data untuk di-backup.")
        workDir.mkdirs()
        val manifest = BackupManifest(
            FORMAT_VERSION,
            input.appVersion,
            SimpleDateFormat("yyyy-MM-dd'T'HH:mm:ss.SSS'Z'", Locale.US).apply {
                timeZone = TimeZone.getTimeZone("UTC")
            }.format(Date()),
            input.includeFiles,
            hasVault,
            includedJson
        )
        val entries = mutableListOf<Pair<String, ByteArray>>()
        entries.add(MANIFEST_NAME to manifest.toJson().toString().toByteArray(Charsets.UTF_8))
        for (name in includedJson) entries.add(name to input.jsonFiles.getValue(name))
        if (hasVault) {
            entries.add(VAULT_NAME to BackupCrypto.sealVault(input.vault!!, input.passphrase).toByteArray(Charsets.UTF_8))
        }
        var downloadsBytes = 0L
        var downloadsCount = 0
        val tarFile = File(workDir, "backup.tar")
        if (input.includeFiles) {
            val downloadEntries = mutableListOf<Pair<String, ByteArray>>()
            for ((relative, file) in input.downloads) {
                if (!file.exists() || file.extension.equals("part", ignoreCase = true)) continue
                downloadEntries.add((DOWNLOADS_PREFIX + relative.replace('\\', '/')) to file.readBytes())
                downloadsBytes += file.length()
                downloadsCount++
            }
            entries.addAll(downloadEntries)
        }
        TarIO.write(tarFile, entries)
        val gzFile = File(workDir, "backup.tgz")
        FileInputStream(tarFile).use { inp ->
            GZIPOutputStream(FileOutputStream(gzFile)).use { gz ->
                inp.copyTo(gz, 64 * 1024)
            }
        }
        BackupEnvelope.seal(gzFile, outputFile, input.passphrase)
        return BackupSummary(
            outputFile.name,
            outputFile.length(),
            includedJson.size,
            downloadsCount,
            downloadsBytes,
            input.vault?.passwords?.size ?: 0,
            input.vault?.secretCount ?: 0
        )
    }

    fun restoreBackup(inputFile: File, passphrase: String?, stagingDir: File): RestoreData {
        stagingDir.mkdirs()
        try {
            val inputCopy = File(stagingDir, "input.bin")
            inputFile.copyTo(inputCopy, overwrite = true)
            val plainTgz: File
            if (BackupEnvelope.isEncrypted(inputCopy)) {
                if (passphrase.isNullOrEmpty())
                    throw BackupException("Backup ini terenkripsi — masukkan passphrase untuk membukanya.")
                val decrypted = File(stagingDir, "decrypted.tgz")
                BackupEnvelope.open(inputCopy, decrypted, passphrase)
                plainTgz = decrypted
            } else {
                plainTgz = inputCopy
            }
            val tarFile = File(stagingDir, "backup.tar")
            GZIPInputStream(FileInputStream(plainTgz)).use { gz ->
                FileOutputStream(tarFile).use { out -> gz.copyTo(out, 64 * 1024) }
            }
            val all = TarIO.readAll(tarFile)
            val manifestBytes = all[MANIFEST_NAME]
                ?: throw BackupException("File backup rusak atau bukan backup MJR Browser: manifest.json hilang/rusak")
            val manifest = try {
                BackupManifest.fromJson(JSONObject(String(manifestBytes, Charsets.UTF_8)))
            } catch (e: Exception) {
                throw BackupException("File backup rusak atau bukan backup MJR Browser: manifest.json hilang/rusak")
            }
            if (manifest.formatVersion != FORMAT_VERSION)
                throw BackupException("Format backup versi ${manifest.formatVersion} tidak didukung app ini.")
            var vault: VaultPayload? = null
            if (manifest.hasVault) {
                val vaultBytes = all[VAULT_NAME]
                    ?: throw BackupException("File backup rusak atau bukan backup MJR Browser: vault.json hilang/rusak")
                if (passphrase.isNullOrEmpty())
                    throw BackupException("Backup ini terenkripsi — masukkan passphrase untuk membukanya.")
                vault = BackupCrypto.openVault(String(vaultBytes, Charsets.UTF_8), passphrase)
            }
            val jsonFiles = mutableMapOf<String, ByteArray>()
            for (name in manifest.files) {
                all[name]?.let { jsonFiles[name] = it }
            }
            val downloadNames = all.keys
                .filter { it.startsWith(DOWNLOADS_PREFIX) }
                .map { it.removePrefix(DOWNLOADS_PREFIX) }
            // Tulis file unduhan ke staging supaya pemanggil bisa menyalinnya.
            val extractedDownloads = File(stagingDir, "extracted/Downloads")
            for (relative in downloadNames) {
                val dest = File(extractedDownloads, relative.replace('/', File.separatorChar))
                dest.parentFile?.mkdirs()
                dest.writeBytes(all[DOWNLOADS_PREFIX + relative] ?: continue)
            }
            return RestoreData(manifest, jsonFiles, downloadNames, vault, stagingDir)
        } catch (e: Exception) {
            try {
                stagingDir.deleteRecursively()
            } catch (ignored: Exception) {
            }
            throw e
        }
    }
}
