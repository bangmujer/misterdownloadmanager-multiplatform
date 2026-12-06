package com.bangmujer.misterdownloadmanager

import java.io.ByteArrayOutputStream
import java.io.File
import java.io.RandomAccessFile
import java.net.HttpURLConnection
import java.net.InetSocketAddress
import java.net.Socket
import java.net.URI
import java.net.URL
import java.security.MessageDigest
import kotlin.math.min

/** Metadata torrent: nama, ukuran total, daftar file, tracker, infohash, panjang piece + hash piece. */
data class TorrentMeta(
    val name: String,
    val totalSize: Long,
    val files: List<Pair<String, Long>>,
    val announce: List<String>,
    val infoHashHex: String,
    val pieceLength: Int = 256 * 1024,
    val pieceHashes: List<ByteArray> = emptyList()
)

/** Nilai bencode. */
sealed class BValue {
    data class BInt(val v: Long) : BValue()
    data class BStr(val bytes: ByteArray) : BValue() {
        fun asString(): String = String(bytes, Charsets.UTF_8)
        override fun equals(other: Any?): Boolean = other is BStr && bytes.contentEquals(other.bytes)
        override fun hashCode(): Int = bytes.contentHashCode()
    }
    data class BList(val items: List<BValue>) : BValue()
    data class BDict(val map: Map<String, BValue>) : BValue() {
        fun str(key: String): String? = (map[key] as? BStr)?.asString()
        fun long(key: String): Long? = (map[key] as? BInt)?.v
        fun list(key: String): List<BValue>? = (map[key] as? BList)?.items
        fun dict(key: String): BDict? = map[key] as? BDict
    }
}

object Bencode {
    fun parse(data: ByteArray): BValue {
        var pos = 0
        fun parseNext(): BValue {
            if (pos >= data.size) throw IllegalArgumentException("bencode terpotong")
            return when (val c = data[pos].toInt().toChar()) {
                'i' -> {
                    val eEnd = data.indexOf('e'.code.toByte(), pos)
                    val num = String(data, pos + 1, eEnd - pos - 1, Charsets.US_ASCII).toLong()
                    pos = eEnd + 1
                    BValue.BInt(num)
                }
                'l' -> {
                    pos++
                    val items = ArrayList<BValue>()
                    while (pos < data.size && data[pos].toInt().toChar() != 'e') items.add(parseNext())
                    if (pos >= data.size) throw IllegalArgumentException("list bencode tak tertutup")
                    pos++
                    BValue.BList(items)
                }
                'd' -> {
                    pos++
                    val map = LinkedHashMap<String, BValue>()
                    while (pos < data.size && data[pos].toInt().toChar() != 'e') {
                        val k = parseNext() as BValue.BStr
                        map[k.asString()] = parseNext()
                    }
                    if (pos >= data.size) throw IllegalArgumentException("dict bencode tak tertutup")
                    pos++
                    BValue.BDict(map)
                }
                in '0'..'9' -> {
                    val colon = data.indexOf(':'.code.toByte(), pos)
                    val len = String(data, pos, colon - pos, Charsets.US_ASCII).toInt()
                    pos = colon + 1
                    if (pos + len > data.size) throw IllegalArgumentException("string bencode terpotong")
                    val bytes = data.copyOfRange(pos, pos + len)
                    pos += len
                    BValue.BStr(bytes)
                }
                else -> throw IllegalArgumentException("bencode tak dikenal di $pos: $c")
            }
        }
        return parseNext()
    }

    private fun ByteArray.indexOf(b: Byte, from: Int): Int {
        for (i in from until size) if (this[i] == b) return i
        return -1
    }

    fun encode(v: BValue): ByteArray {
        val out = ByteArrayOutputStream()
        fun write(x: BValue) {
            when (x) {
                is BValue.BInt -> out.write("i${x.v}e".toByteArray(Charsets.US_ASCII))
                is BValue.BStr -> {
                    out.write("${x.bytes.size}:".toByteArray(Charsets.US_ASCII))
                    out.write(x.bytes)
                }
                is BValue.BList -> {
                    out.write('l'.code)
                    x.items.forEach { write(it) }
                    out.write('e'.code)
                }
                is BValue.BDict -> {
                    out.write('d'.code)
                    for (k in x.map.keys.sorted()) {
                        val kb = k.toByteArray(Charsets.UTF_8)
                        out.write("${kb.size}:".toByteArray(Charsets.US_ASCII))
                        out.write(kb)
                        write(x.map[k]!!)
                    }
                    out.write('e'.code)
                }
            }
        }
        write(v)
        return out.toByteArray()
    }
}

/**
 * Torrent minimal (port Kotlin dari Dart torrent_client.dart — cakupan port
 * iOS: parse, announce HTTP, unduh sekuensial satu peer). Tanpa DHT:
 * magnet butuh tracker (tr=) untuk cari peer + metadata BEP 9.
 * Peer penuh (DHT, banyak peer, uTP) ada di C# via MonoTorrent.
 */
object TorrentClient {
    fun metaFromInfo(info: BValue.BDict, infoBytes: ByteArray, announce: List<String>): TorrentMeta {
        val name = info.str("name") ?: "torrent"
        val files = ArrayList<Pair<String, Long>>()
        var total = 0L
        val filesList = info.list("files")
        if (filesList != null) {
            for (f in filesList) {
                val fd = f as? BValue.BDict ?: continue
                val len = fd.long("length") ?: 0L
                val pathParts = fd.list("path")?.mapNotNull { (it as? BValue.BStr)?.asString() } ?: emptyList()
                files.add(Pair(pathParts.joinToString("/"), len))
                total += len
            }
        } else {
            val len = info.long("length") ?: 0L
            files.add(Pair(name, len))
            total = len
        }
        val ih = MessageDigest.getInstance("SHA-1").digest(infoBytes)
            .joinToString("") { "%02x".format(it) }
        val pieceLength = info.long("piece length")?.toInt() ?: (256 * 1024)
        val piecesRaw = (info.map["pieces"] as? BValue.BStr)?.bytes ?: ByteArray(0)
        val hashes = ArrayList<ByteArray>()
        var i = 0
        while (i + 20 <= piecesRaw.size) {
            hashes.add(piecesRaw.copyOfRange(i, i + 20))
            i += 20
        }
        return TorrentMeta(name, total, files, announce, ih, pieceLength, hashes)
    }

    fun parseTorrentBytes(bytes: ByteArray): TorrentMeta {
        val root = Bencode.parse(bytes) as? BValue.BDict
            ?: throw IllegalArgumentException("File .torrent tidak valid.")
        val info = root.dict("info") ?: throw IllegalArgumentException("File .torrent tidak punya info.")
        val announce = ArrayList<String>()
        root.str("announce")?.let { announce.add(it) }
        root.list("announce-list")?.forEach { tier ->
            (tier as? BValue.BList)?.items?.forEach { u ->
                (u as? BValue.BStr)?.asString()?.let { announce.add(it) }
            }
        }
        val infoBytes = Bencode.encode(info)
        return metaFromInfo(info, infoBytes, announce)
    }

    /** Parse magnet: infoHash (hex 40 atau base32), nama, tracker. */
    fun parseMagnet(magnet: String): Triple<String, String?, List<String>>? {
        // URI opaque ("magnet:?xt=...") tidak memberi query lewat java.net.URI —
        // parse manual dari bagian setelah '?'.
        if (!magnet.startsWith("magnet:?")) return null
        var hash: String? = null
        var name: String? = null
        val trackers = ArrayList<String>()
        val q = magnet.substringAfter('?', "")
        for (part in q.split("&")) {
            val kv = part.split("=", limit = 2)
            if (kv.size != 2) continue
            val v = java.net.URLDecoder.decode(kv[1], "UTF-8")
            when (kv[0]) {
                "xt" -> {
                    if (v.startsWith("urn:btih:")) {
                        val h = v.substring("urn:btih:".length)
                        if (Regex("^[0-9a-fA-F]{40}$").matches(h)) {
                            hash = h.lowercase()
                        } else {
                            try {
                                val bytes = base32Decode(h)
                                if (bytes.size == 20) {
                                    hash = bytes.joinToString("") { "%02x".format(it) }
                                }
                            } catch (_: Exception) {
                            }
                        }
                    }
                }
                "dn" -> name = v
                "tr" -> trackers.add(v)
            }
        }
        if (hash == null) return null
        return Triple(hash, name, trackers)
    }

    fun base32Decode(input: String): ByteArray {
        val alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
        val clean = input.uppercase().replace("=", "")
        var buffer = 0
        var bits = 0
        val out = ArrayList<Byte>()
        for (ch in clean) {
            val v = alphabet.indexOf(ch)
            if (v < 0) throw IllegalArgumentException("base32 tidak valid")
            buffer = (buffer shl 5) or v
            bits += 5
            if (bits >= 8) {
                bits -= 8
                out.add(((buffer shr bits) and 0xFF).toByte())
            }
        }
        return out.toByteArray()
    }
}

/**
 * Satu unduhan torrent (file .torrent atau magnet bertracker).
 * Sequential, satu peer, verifikasi SHA-1 per piece.
 */
class TorrentDownload(private val meta: TorrentMeta, private val saveDir: String) {
    var progress: Double = 0.0
        private set
    var downloaded: Long = 0
        private set
    var peers: Int = 0
        private set
    var speedBps: Long = 0
        private set
    var isRunning: Boolean = false
        private set

    /** Naik tiap ada perubahan progres. */
    var onProgressChanged: (() -> Unit)? = null

    private val peerId: ByteArray = run {
        val rand = (1..11).map { "0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz"[kotlin.random.Random.nextInt(62)] }.joinToString("")
        "-MDM0001-$rand".toByteArray(Charsets.US_ASCII)
    }
    private var socket: Socket? = null
    private var stopRequested = false
    private var pauseRequested = false
    private var nextPiece = 0
    private var currentPiece = -1
    private val pieceBuffer = HashMap<Int, ByteArray>()
    private val pieceBufferGot = HashMap<Int, Int>()

    private fun hexToBytes(hex: String): ByteArray {
        val out = ByteArray(hex.length / 2)
        for (i in out.indices) out[i] = hex.substring(i * 2, i * 2 + 2).toInt(16).toByte()
        return out
    }

    private fun urlEncodeBytes(bytes: ByteArray): String {
        val sb = StringBuilder()
        for (b in bytes) {
            val v = b.toInt() and 0xFF
            val c = v.toChar()
            if (c.isLetterOrDigit() || c == '.' || c == '-' || c == '_' || c == '~') sb.append(c)
            else sb.append(String.format("%%%02X", v))
        }
        return sb.toString()
    }

    /** Announce HTTP ke tiap tracker sampai dapat peer. */
    fun findPeers(infoHash: ByteArray, totalLeft: Long): List<Pair<String, Int>> {
        for (tracker in meta.announce) {
            if (tracker.startsWith("udp:", ignoreCase = true)) continue // tracker UDP tidak didukung (sama seperti iOS)
            try {
                val sep = if (tracker.contains("?")) "&" else "?"
                val url = tracker + sep +
                    "info_hash=" + urlEncodeBytes(infoHash) +
                    "&peer_id=" + urlEncodeBytes(peerId) +
                    "&port=6881&uploaded=0&downloaded=$downloaded&left=$totalLeft&compact=1&event=started"
                val conn = URL(url).openConnection() as HttpURLConnection
                conn.connectTimeout = 15_000
                conn.readTimeout = 15_000
                val body = conn.inputStream.readBytes()
                conn.disconnect()
                val root = Bencode.parse(body) as? BValue.BDict ?: continue
                if (root.str("failure reason") != null) continue
                val peers = ArrayList<Pair<String, Int>>()
                val compact = (root.map["peers"] as? BValue.BStr)?.bytes
                if (compact != null) {
                    var i = 0
                    while (i + 6 <= compact.size) {
                        val ip = "${compact[i].toInt() and 0xFF}.${compact[i + 1].toInt() and 0xFF}.${compact[i + 2].toInt() and 0xFF}.${compact[i + 3].toInt() and 0xFF}"
                        val port = ((compact[i + 4].toInt() and 0xFF) shl 8) or (compact[i + 5].toInt() and 0xFF)
                        peers.add(Pair(ip, port))
                        i += 6
                    }
                }
                val compact6 = (root.map["peers6"] as? BValue.BStr)?.bytes
                if (compact6 != null) {
                    var i = 0
                    while (i + 18 <= compact6.size) {
                        val ipBytes = compact6.copyOfRange(i, i + 16)
                        val ip = java.net.InetAddress.getByAddress(ipBytes).hostAddress ?: ""
                        val port = ((compact6[i + 16].toInt() and 0xFF) shl 8) or (compact6[i + 17].toInt() and 0xFF)
                        peers.add(Pair(ip, port))
                        i += 18
                    }
                }
                val listPeers = root.list("peers")
                if (listPeers != null) {
                    for (p in listPeers) {
                        val pd = p as? BValue.BDict ?: continue
                        val ip = pd.str("ip") ?: continue
                        val port = pd.long("port")?.toInt() ?: continue
                        peers.add(Pair(ip, port))
                    }
                }
                if (peers.isNotEmpty()) return peers
            } catch (_: Exception) {
            }
        }
        return emptyList()
    }

    private fun readExact(input: java.io.InputStream, buf: ByteArray, off: Int = 0, len: Int = buf.size - off) {
        var read = 0
        while (read < len) {
            val n = input.read(buf, off + read, len - read)
            if (n < 0) throw java.io.EOFException("peer menutup koneksi")
            read += n
        }
    }

    private fun readMessage(input: java.io.InputStream): Pair<Int, ByteArray>? {
        val lenBuf = ByteArray(4)
        try {
            readExact(input, lenBuf)
        } catch (_: java.io.EOFException) {
            return null
        }
        val len = ((lenBuf[0].toInt() and 0xFF) shl 24) or ((lenBuf[1].toInt() and 0xFF) shl 16) or
            ((lenBuf[2].toInt() and 0xFF) shl 8) or (lenBuf[3].toInt() and 0xFF)
        if (len == 0) return Pair(-1, ByteArray(0)) // keep-alive
        if (len < 1 || len > 16 * 1024 + 13) throw IllegalStateException("pesan peer tidak valid (len=$len)")
        val payload = ByteArray(len)
        readExact(input, payload)
        return Pair(payload[0].toInt() and 0xFF, payload.copyOfRange(1, len))
    }

    private fun sendMessage(out: java.io.OutputStream, id: Int, payload: ByteArray = ByteArray(0)) {
        val len = 1 + payload.size
        val buf = ByteArray(4 + len)
        buf[0] = (len shr 24).toByte()
        buf[1] = (len shr 16).toByte()
        buf[2] = (len shr 8).toByte()
        buf[3] = len.toByte()
        buf[4] = id.toByte()
        payload.copyInto(buf, 5)
        out.write(buf)
        out.flush()
    }

    /** Ambil metadata torrent dari magnet lewat BEP 9 (peer harus dukung ut_metadata). */
    private fun fetchMetadataFromMagnet(infoHash: ByteArray, peerList: List<Pair<String, Int>>): ByteArray {
        var lastError: Exception? = null
        for ((ip, port) in peerList) {
            try {
                return fetchMetadataFromPeer(infoHash, ip, port)
            } catch (e: Exception) {
                lastError = e
            }
        }
        throw IllegalStateException("Tidak ada peer yang memberi metadata: ${lastError?.message}")
    }

    private fun fetchMetadataFromPeer(infoHash: ByteArray, ip: String, port: Int): ByteArray {
        val sock = Socket()
        sock.connect(InetSocketAddress(ip, port), 10_000)
        sock.soTimeout = 30_000
        try {
            val input = sock.getInputStream()
            val out = sock.getOutputStream()
            // Handshake + bit extended (byte 5, bit 0x10).
            val hs = ByteArray(68)
            hs[0] = 19
            "BitTorrent protocol".toByteArray(Charsets.US_ASCII).copyInto(hs, 1)
            hs[25] = 0x10
            infoHash.copyInto(hs, 28)
            peerId.copyInto(hs, 48)
            out.write(hs)
            out.flush()
            val peerHs = ByteArray(68)
            readExact(input, peerHs)
            if (!peerHs.copyOfRange(28, 48).contentEquals(infoHash)) {
                throw IllegalStateException("peer memberi infohash lain")
            }
            if (peerHs[25].toInt() and 0x10 == 0) throw IllegalStateException("peer tidak dukung protokol extended")
            // Ext handshake: ut_metadata id LOKAL = 1, metadata_size 0 (leecher belum punya).
            val extHs = Bencode.encode(
                BValue.BDict(
                    mapOf(
                        "m" to BValue.BDict(mapOf("ut_metadata" to BValue.BInt(1))),
                        "metadata_size" to BValue.BInt(0)
                    )
                )
            )
            sendMessage(out, 20, byteArrayOf(0) + extHs)
            var peerUtMetadataId = -1
            var metadataSize = 0
            val deadline = System.currentTimeMillis() + 30_000
            while (System.currentTimeMillis() < deadline) {
                val (id, payload) = readMessage(input) ?: throw IllegalStateException("peer menutup koneksi")
                if (id == 20 && payload.isNotEmpty() && payload[0] == 0.toByte()) {
                    val d = Bencode.parse(payload.copyOfRange(1, payload.size)) as BValue.BDict
                    val m = d.dict("m")
                    peerUtMetadataId = m?.long("ut_metadata")?.toInt() ?: -1
                    metadataSize = d.long("metadata_size")?.toInt() ?: 0
                    break
                }
            }
            if (peerUtMetadataId < 0 || metadataSize <= 0) {
                throw IllegalStateException("peer tidak memberi ukuran metadata")
            }
            val pieceSize = 16 * 1024
            val pieceCount = (metadataSize + pieceSize - 1) / pieceSize
            val assembled = ByteArray(metadataSize)
            var got = 0
            for (piece in 0 until pieceCount) {
                val req = Bencode.encode(
                    BValue.BDict(
                        mapOf(
                            "msg_type" to BValue.BInt(0),
                            "piece" to BValue.BInt(piece.toLong())
                        )
                    )
                )
                // Kirim pakai ID LOKAL (1); peer membalas pakai ID-nya sendiri.
                sendMessage(out, 20, byteArrayOf(1) + req)
                val pieceDeadline = System.currentTimeMillis() + 30_000
                var done = false
                while (System.currentTimeMillis() < pieceDeadline && !done) {
                    val (id, payload) = readMessage(input) ?: throw IllegalStateException("peer menutup koneksi")
                    if (id != 20 || payload.isEmpty() || payload[0] != peerUtMetadataId.toByte()) continue
                    val dictEnd = findDictEnd(payload, 1)
                    val d = Bencode.parse(payload.copyOfRange(1, dictEnd)) as BValue.BDict
                    if (d.long("msg_type") != 1L) throw IllegalStateException("peer menolak metadata")
                    val data = payload.copyOfRange(dictEnd, payload.size)
                    val off = piece * pieceSize
                    data.copyInto(assembled, off, 0, min(data.size, metadataSize - off))
                    got += data.size
                    done = true
                }
                if (!done) throw IllegalStateException("timeout minta metadata piece $piece")
            }
            if (got < metadataSize) throw IllegalStateException("metadata tak lengkap")
            return assembled
        } finally {
            runCatching { sock.close() }
        }
    }

    private fun findDictEnd(payload: ByteArray, start: Int): Int {
        var depth = 0
        var i = start
        while (i < payload.size) {
            when (payload[i].toInt().toChar()) {
                'd', 'l' -> depth++
                'e' -> {
                    depth--
                    if (depth == 0) return i + 1
                }
                'i' -> {
                    val e = payload.indexOf('e'.code.toByte(), i)
                    i = e
                }
                in '0'..'9' -> {
                    val colon = payload.indexOf(':'.code.toByte(), i)
                    val len = String(payload, i, colon - i, Charsets.US_ASCII).toInt()
                    i = colon + len
                }
            }
            i++
        }
        throw IllegalArgumentException("dict bencode tak tertutup")
    }

    private fun ByteArray.indexOf(b: Byte, from: Int): Int {
        for (i in from until size) if (this[i] == b) return i
        return -1
    }

    fun startFromTorrent(torrentBytes: ByteArray) {
        val fullMeta = TorrentClient.parseTorrentBytes(torrentBytes)
        startWithMeta(fullMeta)
    }

    fun startFromMagnet(magnet: String) {
        val parsed = TorrentClient.parseMagnet(magnet)
            ?: throw IllegalStateException("Link magnet tidak dikenali.")
        val (hashHex, name, trackers) = parsed
        if (trackers.isEmpty()) {
            throw IllegalStateException("Magnet ini tanpa tracker — metadata tidak bisa diambil tanpa DHT (belum didukung di Android).")
        }
        val infoHash = hexToBytes(hashHex)
        val probeMeta = TorrentMeta(name ?: "magnet", 0, emptyList(), trackers, hashHex)
        val probe = TorrentDownload(probeMeta, saveDir)
        val peers = probe.findPeers(infoHash, 0)
        if (peers.isEmpty()) throw IllegalStateException("Tidak ada peer yang menjawab magnet ini.")
        val metadata = fetchMetadataFromMagnet(infoHash, peers)
        val full = Bencode.parse(metadata) as? BValue.BDict
            ?: throw IllegalStateException("Metadata magnet tidak valid.")
        val fullMeta = TorrentClient.metaFromInfo(full, metadata, trackers)
        startWithMeta(fullMeta)
    }

    private fun startWithMeta(fullMeta: TorrentMeta) {
        isRunning = true
        stopRequested = false
        pauseRequested = false
        nextPiece = 0
        currentPiece = -1
        pieceBuffer.clear()
        pieceBufferGot.clear()
        val infoHash = hexToBytes(fullMeta.infoHashHex)
        val writers = prepareFiles(fullMeta)
        try {
            val peerList = findPeers(infoHash, fullMeta.totalSize)
            peers = peerList.size
            if (peerList.isEmpty()) throw IllegalStateException("Tidak ada peer (tracker diam / torrent mati?).")
            var lastError: Exception? = null
            var connected = false
            for ((ip, port) in peerList) {
                if (stopRequested) break
                try {
                    downloadFromPeer(infoHash, ip, port, fullMeta, writers)
                    connected = true
                    break
                } catch (e: Exception) {
                    lastError = e
                }
            }
            if (!connected && !stopRequested && nextPiece < fullMeta.pieceHashes.size) {
                throw IllegalStateException("Semua peer gagal: ${lastError?.message}")
            }
        } finally {
            writers.forEach { runCatching { it.close() } }
            isRunning = false
            onProgressChanged?.invoke()
        }
    }

    private fun prepareFiles(meta: TorrentMeta): List<RandomAccessFile> {
        val out = ArrayList<RandomAccessFile>()
        if (meta.files.size == 1) {
            val single = File(saveDir, meta.files[0].first)
            single.parentFile?.mkdirs()
            val raf = RandomAccessFile(single, "rw")
            raf.setLength(meta.files[0].second)
            out.add(raf)
            return out
        }
        for ((relPath, size) in meta.files) {
            val f = File(saveDir, meta.name + "/" + relPath)
            f.parentFile?.mkdirs()
            val raf = RandomAccessFile(f, "rw")
            raf.setLength(size)
            out.add(raf)
        }
        return out
    }

    private fun writeAt(writers: List<RandomAccessFile>, meta: TorrentMeta, globalOff: Long, data: ByteArray) {
        var off = globalOff
        var pos = 0
        var remaining = data.size
        var fileStart = 0L
        for (i in meta.files.indices) {
            val fileSize = meta.files[i].second
            val fileEnd = fileStart + fileSize
            if (off < fileEnd && remaining > 0) {
                val inFile = (off - fileStart).toInt()
                val take = min(remaining, (fileSize - inFile).toInt())
                writers[i].seek(inFile.toLong())
                writers[i].write(data, pos, take)
                pos += take
                remaining -= take
                off += take
            }
            fileStart = fileEnd
            if (remaining <= 0) break
        }
    }

    private fun pieceSize(idx: Int, pieceLength: Int, total: Long): Int {
        val start = idx.toLong() * pieceLength
        return min(pieceLength.toLong(), total - start).toInt()
    }

    private fun downloadFromPeer(
        infoHash: ByteArray, ip: String, port: Int,
        meta: TorrentMeta, writers: List<RandomAccessFile>
    ) {
        val pieceLength = meta.pieceLength
        val pieces = meta.pieceHashes
        val sock = Socket()
        socket = sock
        sock.connect(InetSocketAddress(ip, port), 10_000)
        sock.soTimeout = 30_000
        try {
            val input = sock.getInputStream()
            val out = sock.getOutputStream()
            val hs = ByteArray(68)
            hs[0] = 19
            "BitTorrent protocol".toByteArray(Charsets.US_ASCII).copyInto(hs, 1)
            infoHash.copyInto(hs, 28)
            peerId.copyInto(hs, 48)
            out.write(hs)
            out.flush()
            val peerHs = ByteArray(68)
            readExact(input, peerHs)
            if (!peerHs.copyOfRange(28, 48).contentEquals(infoHash)) {
                throw IllegalStateException("peer memberi infohash lain")
            }
            sendMessage(out, 2) // interested
            var unchoked = false
            val blockSize = 16 * 1024
            var lastSpeedAt = System.currentTimeMillis()
            var lastDownloaded = downloaded
            while (nextPiece < pieces.size) {
                if (stopRequested || pauseRequested) return
                val (id, payload) = readMessage(input) ?: throw IllegalStateException("peer menutup koneksi")
                when (id) {
                    -1 -> { /* keep-alive */ }
                    0 -> unchoked = false // choke
                    1 -> unchoked = true // unchoke
                    4, 5 -> { /* have / bitfield */ }
                    7 -> {
                        if (payload.size < 8) continue
                        val idx = ((payload[0].toInt() and 0xFF) shl 24) or ((payload[1].toInt() and 0xFF) shl 16) or
                            ((payload[2].toInt() and 0xFF) shl 8) or (payload[3].toInt() and 0xFF)
                        val begin = ((payload[4].toInt() and 0xFF) shl 24) or ((payload[5].toInt() and 0xFF) shl 16) or
                            ((payload[6].toInt() and 0xFF) shl 8) or (payload[7].toInt() and 0xFF)
                        val block = payload.copyOfRange(8, payload.size)
                        val buf = pieceBuffer[idx]
                        if (buf != null) {
                            block.copyInto(buf, begin)
                            pieceBufferGot[idx] = (pieceBufferGot[idx] ?: 0) + block.size
                            downloaded += block.size
                            val now = System.currentTimeMillis()
                            val dt = now - lastSpeedAt
                            if (dt > 500) {
                                speedBps = ((downloaded - lastDownloaded) * 1000 / dt).coerceAtLeast(0)
                                lastDownloaded = downloaded
                                lastSpeedAt = now
                            }
                            progress = if (meta.totalSize > 0) downloaded.toDouble() / meta.totalSize else 0.0
                            onProgressChanged?.invoke()
                            if ((pieceBufferGot[idx] ?: 0) >= pieceSize(idx, pieceLength, meta.totalSize)) {
                                verifyAndWritePiece(idx, buf, pieces[idx], pieceLength, writers, meta)
                                nextPiece = idx + 1
                            }
                            requestBlock(out, idx, begin + block.size, blockSize, pieceLength, meta.totalSize)
                        }
                    }
                    else -> { /* abaikan */ }
                }
                if (unchoked && nextPiece < pieces.size && pieceBuffer[currentPiece] == null) {
                    currentPiece = nextPiece
                    pieceBuffer[currentPiece] = ByteArray(pieceSize(currentPiece, pieceLength, meta.totalSize))
                    pieceBufferGot[currentPiece] = 0
                    requestBlock(out, currentPiece, 0, blockSize, pieceLength, meta.totalSize)
                }
            }
        } finally {
            runCatching { sock.close() }
            socket = null
        }
    }

    private fun verifyAndWritePiece(
        idx: Int, buf: ByteArray, expectedHash: ByteArray, pieceLength: Int,
        writers: List<RandomAccessFile>, meta: TorrentMeta
    ) {
        val actual = MessageDigest.getInstance("SHA-1").digest(buf)
        if (!actual.contentEquals(expectedHash)) {
            pieceBuffer.remove(idx)
            pieceBufferGot.remove(idx)
            throw IllegalStateException("piece $idx gagal verifikasi SHA-1")
        }
        writeAt(writers, meta, idx.toLong() * pieceLength, buf)
        pieceBuffer.remove(idx)
        pieceBufferGot.remove(idx)
    }

    private fun requestBlock(
        out: java.io.OutputStream, pieceIdx: Int, nextBegin: Int,
        blockSize: Int, pieceLength: Int, total: Long
    ) {
        val size = pieceSize(pieceIdx, pieceLength, total)
        if (nextBegin >= size) return
        val len = min(blockSize, size - nextBegin)
        val payload = ByteArray(12)
        payload[0] = (pieceIdx shr 24).toByte()
        payload[1] = (pieceIdx shr 16).toByte()
        payload[2] = (pieceIdx shr 8).toByte()
        payload[3] = pieceIdx.toByte()
        payload[4] = (nextBegin shr 24).toByte()
        payload[5] = (nextBegin shr 16).toByte()
        payload[6] = (nextBegin shr 8).toByte()
        payload[7] = nextBegin.toByte()
        payload[8] = (len shr 24).toByte()
        payload[9] = (len shr 16).toByte()
        payload[10] = (len shr 8).toByte()
        payload[11] = len.toByte()
        sendMessage(out, 6, payload)
    }

    fun pause() {
        pauseRequested = true
        runCatching { socket?.close() }
    }

    fun resume() {
        pauseRequested = false
    }

    fun stop() {
        stopRequested = true
        runCatching { socket?.close() }
    }
}
