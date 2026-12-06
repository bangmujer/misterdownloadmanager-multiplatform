package com.bangmujer.misterdownloadmanager

import org.json.JSONObject
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import java.io.File

/**
 * Tes Batch E v0.7.0: Backup & restore (envelope + vault + tar + engine).
 * Termasuk tes lintas-implementasi: cross-backup.tgz dibuat oleh engine C#
 * (Mdm.Core) dan di-restore di sini — membuktikan formatnya sama.
 */
class V070ETest {

    @Test
    fun b64RoundTrip() {
        val data = "Manusia dan mesin".toByteArray(Charsets.UTF_8)
        assertEquals("TWFu", B64.encode("Man".toByteArray(Charsets.UTF_8)))
        assertEquals("Manusia dan mesin", String(B64.decode(B64.encode(data)), Charsets.UTF_8))
    }

    @Test
    fun pbkdf2MatchesCSharp() {
        // Vektor dari C# Rfc2898DeriveBytes.Pbkdf2("uji", salt 0..15, 100k, SHA256, 32).
        val salt = ByteArray(16) { it.toByte() }
        val key = BackupCrypto.deriveKey("uji", salt)
        assertEquals(32, key.size)
        assertEquals(
            "2bd71035c292e46b2e188f3ae644c0276feb10af486ac86485ab8227ed2626dc",
            key.joinToString("") { "%02x".format(it) }
        )
        // Deterministik + salt berbeda → kunci berbeda.
        assertTrue(BackupCrypto.deriveKey("uji", salt).contentEquals(key))
        assertFalse(
            BackupCrypto.deriveKey("uji", ByteArray(16) { (it + 1).toByte() }).contentEquals(key)
        )
    }

    @Test
    fun vaultRoundTrip() {
        val payload = VaultPayload(
            passwords = listOf(VaultLogin("id-1", "rahasia123")),
            debrid = mapOf("RealDebrid" to "kunci-debrid"),
            teraboxNdus = "ndus-abc",
            aiKey = "sk-test",
            apiSecrets = listOf(VaultApiSecret("req-1", "pw", null, "k"))
        )
        assertFalse(payload.isEmpty)
        assertEquals(4, payload.secretCount)
        val json = BackupCrypto.sealVault(payload, "passphrase-ku")
        assertTrue(JSONObject(json).optInt("version") == 1)
        val back = BackupCrypto.openVault(json, "passphrase-ku")
        assertEquals("rahasia123", back.passwords[0].value)
        assertEquals("kunci-debrid", back.debrid["RealDebrid"])
        assertEquals("ndus-abc", back.teraboxNdus)
        assertEquals("sk-test", back.aiKey)
        assertEquals("k", back.apiSecrets[0].key)
        try {
            BackupCrypto.openVault(json, "salah")
            fail("harusnya passphrase salah")
        } catch (e: BackupException) {
            assertTrue(e.message!!.contains("Passphrase salah"))
        }
        assertTrue(VaultPayload().isEmpty)
    }

    @Test
    fun envelopeRoundTrip() {
        val dir = createTempDir("mdm-env-test")
        val plain = File(dir, "plain.bin").apply { writeBytes("bukan backup".toByteArray()) }
        assertFalse(BackupEnvelope.isEncrypted(plain))
        val enc = File(dir, "enc.bin")
        BackupEnvelope.seal(plain, enc, "passphrase-ku")
        assertTrue(BackupEnvelope.isEncrypted(enc))
        val dec = File(dir, "dec.bin")
        BackupEnvelope.open(enc, dec, "passphrase-ku")
        assertEquals("bukan backup", dec.readText())
        try {
            BackupEnvelope.open(enc, File(dir, "dec2.bin"), "salah")
            fail("harusnya passphrase salah")
        } catch (e: BackupException) {
            assertTrue(e.message!!.contains("Passphrase salah"))
        }
        dir.deleteRecursively()
    }

    @Test
    fun tarRoundTripWithLongName() {
        val dir = createTempDir("mdm-tar-test")
        val longName = "Downloads/" + "folder-yang-sangat-panjang-".repeat(4) + "file.mp4"
        assertTrue(longName.length > 100)
        val tar = File(dir, "t.tar")
        TarIO.write(tar, listOf(
            "a.json" to "{}".toByteArray(),
            longName to "isi".toByteArray()
        ))
        val back = TarIO.readAll(tar)
        assertEquals("{}", String(back.getValue("a.json")))
        assertEquals("isi", String(back.getValue(longName)))
        dir.deleteRecursively()
    }

    @Test
    fun engineRoundTrip() {
        val dir = createTempDir("mdm-eng-test")
        val dl = File(dir, "film.mp4").apply { writeText("isi-video") }
        val payload = VaultPayload(
            passwords = listOf(VaultLogin("id-1", "rahasia123")),
            debrid = mapOf("RealDebrid" to "kunci-debrid"),
            teraboxNdus = "ndus-abc",
            aiKey = "sk-test"
        )
        val input = BackupInput(
            appVersion = "0.7.0-test",
            platform = "android",
            includeFiles = true,
            passphrase = "passphrase-ku",
            jsonFiles = mapOf(
                "mdm-state.json" to "{\"appVersion\":\"0.7.0-test\"}".toByteArray(),
                "mdm-browser-history.json" to "[{\"id\":\"h1\"}]".toByteArray()
            ),
            downloads = listOf("film.mp4" to dl),
            vault = payload
        )
        val out = File(dir, "MDM-Backup-test.tgz")
        val summary = BackupEngine.createBackup(input, out, File(dir, "work"))
        assertEquals(2, summary.jsonFileCount)
        assertEquals(1, summary.downloadsFileCount)
        assertEquals(1, summary.loginCount)
        assertEquals(3, summary.secretCount)
        assertTrue(summary.totalBytes > 0)
        val restored = BackupEngine.restoreBackup(out, "passphrase-ku", File(dir, "staging"))
        try {
            assertEquals(1, restored.manifest.formatVersion)
            assertTrue(restored.manifest.hasVault)
            assertEquals("0.7.0-test", restored.manifest.appVersion)
            assertTrue(restored.jsonFiles.containsKey("mdm-browser-history.json"))
            assertTrue(restored.downloadNames.contains("film.mp4"))
            assertEquals("rahasia123", restored.vault!!.passwords[0].value)
            assertEquals("ndus-abc", restored.vault!!.teraboxNdus)
        } finally {
            restored.dispose()
        }
        try {
            BackupEngine.restoreBackup(out, "salah", File(dir, "staging2"))
            fail("harusnya passphrase salah")
        } catch (e: BackupException) {
            assertTrue(e.message!!.contains("Passphrase salah"))
        }
        try {
            BackupEngine.restoreBackup(out, null, File(dir, "staging3"))
            fail("harusnya minta passphrase")
        } catch (e: BackupException) {
            assertTrue(e.message!!.contains("passphrase"))
        }
        try {
            BackupEngine.createBackup(
                BackupInput("0.7.0-test", "android", true, "x", emptyMap(), emptyList(), null),
                File(dir, "kosong.tgz"), File(dir, "work2")
            )
            fail("harusnya tidak ada data")
        } catch (e: BackupException) {
            assertTrue(e.message!!.contains("Tidak ada data"))
        }
        try {
            BackupEngine.createBackup(
                BackupInput("0.7.0-test", "android", true, "", mapOf("a.json" to byteArrayOf(1)), emptyList(), null),
                File(dir, "nopass.tgz"), File(dir, "work3")
            )
            fail("harusnya minta passphrase")
        } catch (e: BackupException) {
            assertTrue(e.message!!.contains("passphrase"))
        }
        dir.deleteRecursively()
    }

    @Test
    fun restoreCSharpBackup() {
        // cross-backup.tgz dibuat engine C# (passphrase "uji-cocok-123",
        // lihat ~/tmp-dotnet/dbg/Program.cs saat dibuat). Membuktikan
        // format envelope + tar + vault sama di kedua implementasi.
        val url = javaClass.classLoader?.getResource("cross-backup.tgz")
            ?: throw AssertionError("cross-backup.tgz tidak ada di test resources")
        val tmp = File.createTempFile("cross", ".tgz")
        url.openStream().use { it.copyTo(tmp.outputStream()) }
        val dir = createTempDir("mdm-cross-test")
        val restored = BackupEngine.restoreBackup(tmp, "uji-cocok-123", File(dir, "staging"))
        try {
            assertEquals("0.7.0-test", restored.manifest.appVersion)
            assertTrue(restored.manifest.hasVault)
            assertTrue(restored.jsonFiles.containsKey("mdm-browser-history.json"))
            assertTrue(restored.downloadNames.contains("film.mp4"))
            val vault = restored.vault!!
            assertEquals("rahasia123", vault.passwords[0].value)
            assertEquals("kunci-debrid", vault.debrid["RealDebrid"])
            assertEquals("ndus-abc", vault.teraboxNdus)
            assertEquals("sk-test", vault.aiKey)
        } finally {
            restored.dispose()
            tmp.delete()
            dir.deleteRecursively()
        }
    }
}
