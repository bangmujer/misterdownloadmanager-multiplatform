package com.bangmujer.misterdownloadmanager

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.io.File
import java.security.MessageDigest
import javax.crypto.Cipher
import javax.crypto.spec.IvParameterSpec
import javax.crypto.spec.SecretKeySpec

/**
 * Tes unit JVM (tanpa Android): kripto MEGA + parse magnet/torrent.
 * Vektor diambil dari tes C# (openssl): kunci AES 00112233445566778899aabbccddeeff,
 * nonce 0102030405060708, merged 011321374153617f8899aabbccddeeff01020304050607080000000000000000.
 */
class PlatformClientsTest {

    private fun hex(s: String): ByteArray {
        val out = ByteArray(s.length / 2)
        for (i in out.indices) out[i] = s.substring(i * 2, i * 2 + 2).toInt(16).toByte()
        return out
    }

    @Test
    fun unmergeKeyXor() {
        val merged = hex("011321374153617f8899aabbccddeeff01020304050607080000000000000000")
        val unmerged = MegaCrypto.unmergeKey(merged)
        assertArrayEquals(hex("00112233445566778899aabbccddeeff0102030405060708"), unmerged.copyOfRange(0, 24))
        assertArrayEquals(merged, MegaCrypto.mergeKey(unmerged))
    }

    @Test
    fun decryptAttrsCbc() {
        val key = hex("00112233445566778899aabbccddeeff")
        val name = MegaCrypto.decryptAttrs("C9keLjAkSGeAtraA/GXxsaSuJ0IuzLYRQXhsZI+ppN4=", key)
        assertEquals("lagu-tes.mp3", name)
    }

    @Test
    fun decryptAttrsWrongKeyReturnsNull() {
        val key = hex("00000000000000000000000000000000")
        assertNull(MegaCrypto.decryptAttrs("C9keLjAkSGeAtraA/GXxsaSuJ0IuzLYRQXhsZI+ppN4=", key))
    }

    @Test
    fun decryptFileCtrRoundTrip() {
        val key = hex("00112233445566778899aabbccddeeff")
        val nonce = hex("0102030405060708")
        val plain = ByteArray(5 * 1024 * 1024) { i -> ((i * 2654435761L shr 16) and 0xFF).toByte() }
        val iv = ByteArray(16)
        nonce.copyInto(iv, 0)
        val encCipher = Cipher.getInstance("AES/CTR/NoPadding")
        encCipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec(key, "AES"), IvParameterSpec(iv))
        val encrypted = encCipher.doFinal(plain)
        val dir = createTempDir("mega-test")
        val encFile = File(dir, "f.enc")
        val outFile = File(dir, "f.bin")
        encFile.writeBytes(encrypted)
        val merged = hex("011321374153617f8899aabbccddeeff01020304050607080000000000000000")
        MegaCrypto.decryptFile(encFile, outFile, merged)
        assertArrayEquals(plain, outFile.readBytes())
    }

    @Test
    fun base64UrlDecode() {
        val decoded = MegaCrypto.base64UrlDecode("C9keLjAkSGeAtraA_GXxsaSuJ0IuzLYRQXhsZI-ppN4")
        assertEquals(32, decoded.size)
    }

    @Test
    fun parseMagnetHex() {
        val parsed = TorrentClient.parseMagnet(
            "magnet:?xt=urn:btih:bc394b761941412052c7293d93647cef29a9cf2f&dn=testfile.bin&tr=http%3A%2F%2F127.0.0.1%3A6969%2Fannounce"
        )
        assertTrue(parsed != null)
        assertEquals("bc394b761941412052c7293d93647cef29a9cf2f", parsed!!.first)
        assertEquals("testfile.bin", parsed.second)
        assertEquals(1, parsed.third.size)
    }

    @Test
    fun parseMagnetInvalidReturnsNull() {
        assertNull(TorrentClient.parseMagnet("https://example.com/not-a-magnet"))
        assertNull(TorrentClient.parseMagnet("magnet:?dn=tanpa-hash"))
    }

    @Test
    fun bencodeRoundTrip() {
        val dict = BValue.BDict(
            mapOf(
                "announce" to BValue.BStr("http://x.test/announce".toByteArray()),
                "info" to BValue.BDict(
                    mapOf(
                        "name" to BValue.BStr("f.bin".toByteArray()),
                        "length" to BValue.BInt(12345),
                        "piece length" to BValue.BInt(262144),
                        "pieces" to BValue.BStr(ByteArray(20) { 0x41 })
                    )
                )
            )
        )
        val bytes = Bencode.encode(dict)
        val back = Bencode.parse(bytes) as BValue.BDict
        assertEquals("f.bin", back.dict("info")?.str("name"))
        assertEquals(12345L, back.dict("info")?.long("length"))
    }

    @Test
    fun parseTorrentBytesSelfMade() {
        // Bangun .torrent kecil di tes ini (bukan vektor luar).
        val data = ByteArray(600 * 1024) { i -> (i % 251).toByte() }
        val pieceLen = 256 * 1024
        val sha1 = MessageDigest.getInstance("SHA-1")
        val pieces = java.io.ByteArrayOutputStream()
        var off = 0
        while (off < data.size) {
            val end = minOf(off + pieceLen, data.size)
            pieces.write(sha1.digest(data.copyOfRange(off, end)))
            off = end
        }
        val info = BValue.BDict(
            mapOf(
                "name" to BValue.BStr("mini.bin".toByteArray()),
                "length" to BValue.BInt(data.size.toLong()),
                "piece length" to BValue.BInt(pieceLen.toLong()),
                "pieces" to BValue.BStr(pieces.toByteArray())
            )
        )
        val torrent = BValue.BDict(
            mapOf(
                "announce" to BValue.BStr("http://127.0.0.1:6969/announce".toByteArray()),
                "info" to info
            )
        )
        val meta = TorrentClient.parseTorrentBytes(Bencode.encode(torrent))
        assertEquals("mini.bin", meta.name)
        assertEquals(data.size.toLong(), meta.totalSize)
        assertEquals(3, meta.pieceHashes.size)
        assertEquals(pieceLen, meta.pieceLength)
        assertEquals(40, meta.infoHashHex.length)
    }

    @Test
    fun detectPlatformYoutube() {
        assertEquals(
            DlPlatform.YOUTUBE,
            LinkResolver.detectPlatform(java.net.URI("https://www.youtube.com/watch?v=dQw4w9WgXcQ"))
        )
        assertEquals(
            DlPlatform.YOUTUBE,
            LinkResolver.detectPlatform(java.net.URI("https://youtu.be/dQw4w9WgXcQ"))
        )
        assertEquals(
            DlPlatform.MEGA,
            LinkResolver.detectPlatform(java.net.URI("https://mega.nz/file/abc123#key"))
        )
        assertEquals(
            DlPlatform.DIRECT,
            LinkResolver.detectPlatform(java.net.URI("https://example.com/film.mp4"))
        )
    }
}
