package com.bangmujer.misterdownloadmanager

import java.io.File
import java.io.FileOutputStream
import java.net.HttpURLConnection
import java.net.URL
import java.util.concurrent.Callable
import java.util.concurrent.CancellationException
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicLong

/**
 * Mesin unduh multi-koneksi (port Kotlin dari Mdm.Core DownloadEngine):
 * probe 1-byte Range dulu, lalu unduh paralel 8–60 koneksi (default 32),
 * tiap segmen ~1 MB, segmen kosong diulang sekali. Pause = batalkan +
 * simpan progres; lanjut = Range-append ke file parsial.
 */
class DownloadEngine {

    var connections: Int = 32

    companion object {
        const val USER_AGENT =
            "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 " +
                "(KHTML, like Gecko) Chrome/126.0 Safari/537.36"
        private const val SEGMENT_SIZE = 1024L * 1024L

        fun formatBytes(bytes: Long): String {
            if (bytes <= 0) return "—"
            val units = arrayOf("B", "KB", "MB", "GB")
            var v = bytes.toDouble()
            var i = 0
            while (v >= 1024 && i < units.lastIndex) {
                v /= 1024
                i++
            }
            return if (i == 0) "$bytes B"
            else "%.${if (v >= 100) 0 else 1}f ${units[i]}".format(v)
        }
    }

    /** Probe ala Dart probeUrl: GET 1-byte Range — total + dukungan Range. -1 = tidak diketahui. */
    fun probe(url: String): Pair<Long, Boolean> {
        val conn = (URL(url).openConnection() as HttpURLConnection).apply {
            requestMethod = "GET"
            setRequestProperty("User-Agent", USER_AGENT)
            setRequestProperty("Range", "bytes=0-0")
            connectTimeout = 15_000
            readTimeout = 15_000
        }
        conn.connect()
        try {
            val total = conn.headerFields["Content-Range"]?.firstOrNull()
                ?.substringAfter('/', "")
                ?.toLongOrNull()
                ?: conn.contentLengthLong.takeIf { it > 0 } ?: -1L
            val accept = conn.responseCode == HttpURLConnection.HTTP_PARTIAL ||
                (conn.getHeaderField("Accept-Ranges")?.contains("bytes", ignoreCase = true) == true)
            // Baca 1 byte jawaban supaya koneksi tidak bocor.
            try { conn.inputStream.read() } catch (_: Exception) { }
            return total to accept
        } finally {
            conn.disconnect()
        }
    }

    /**
     * Unduh satu URL ke [target] (resume bila file sudah ada).
     * [onProgress] dipanggil (diterima, total). [isCancelled] dicek tiap chunk.
     */
    fun download(
        url: String,
        target: File,
        onProgress: (received: Long, total: Long) -> Unit = { _, _ -> },
        isCancelled: () -> Boolean = { false }
    ) {
        val (total, acceptRanges) = probe(url)
        target.parentFile?.mkdirs()
        val existing = if (target.exists()) target.length() else 0L
        val supportsRange = acceptRanges && total > 0 && existing < total

        if (!supportsRange || total <= 0) {
            // Single-connection, dari awal (menimpa file parsial bila ada).
            var singleReceived = 0L
            downloadSegment(url, target, 0, null, { b ->
                singleReceived += b
                onProgress(singleReceived, total)
            }, isCancelled)
            return
        }

        // Multi-connection: bagi sisa menjadi segmen ~1 MB.
        val remaining = total - existing
        val segments = minOf(connections, ((remaining + SEGMENT_SIZE - 1) / SEGMENT_SIZE).toInt())
            .coerceAtLeast(1)
        val partFiles = Array(segments) { i -> File(target.path + ".part$i") }
        val receivedSoFar = AtomicLong(existing)
        fun onSegmentBytes(b: Long) {
            onProgress(receivedSoFar.addAndGet(b), total)
        }

        try {
            val pool = Executors.newFixedThreadPool(segments)
            try {
                val futures = (0 until segments).map { i ->
                    val start = existing + i * SEGMENT_SIZE
                    var end = minOf(total - 1, start + SEGMENT_SIZE - 1)
                    if (i == segments - 1) end = total - 1
                    pool.submit(Callable {
                        downloadSegment(url, partFiles[i], start, end, ::onSegmentBytes, isCancelled)
                    })
                }
                // get() meneruskan exception segmen pertama yang gagal.
                futures.forEach { it.get() }
            } finally {
                pool.shutdown()
            }
        } catch (e: Exception) {
            val cause = (e.cause ?: e)
            if (cause is IllegalStateException && cause.message?.contains("Range diabaikan") == true) {
                // Server berbohong soal Range: buang .part, unduh ulang
                // single-connection tanpa Range dari 0 (pola Dart).
                partFiles.forEach { runCatching { it.delete() } }
                receivedSoFar.set(0)
                downloadSegment(url, target, 0, null, { b ->
                    onProgress(receivedSoFar.addAndGet(b), total)
                }, isCancelled)
                onProgress(total, total)
                return
            }
            throw cause
        }

        // Gabung: PERTAHANKAN prefix yang sudah ada (resume), lalu tempel tiap part.
        FileOutputStream(target, true).use { out ->
            partFiles.forEach { part ->
                part.inputStream().use { it.copyTo(out) }
                part.delete()
            }
        }
        onProgress(total, total)
    }

    private fun downloadSegment(
        url: String,
        path: File,
        start: Long,
        end: Long?,
        onBytes: (Long) -> Unit,
        isCancelled: () -> Boolean
    ) {
        // Coba sekali lagi bila segmen kosong (aturan Flutter: retry 1x).
        repeat(2) { attempt ->
            val conn = (URL(url).openConnection() as HttpURLConnection).apply {
                requestMethod = "GET"
                setRequestProperty("User-Agent", USER_AGENT)
                // Range HANYA bila memang resume/chunk (start > 0 atau end ditentukan).
                if (end != null || start > 0) {
                    setRequestProperty(
                        "Range",
                        if (end != null) "bytes=$start-$end" else "bytes=$start-"
                    )
                }
                connectTimeout = 15_000
                readTimeout = 30_000
            }
            conn.connect()
            try {
                val rangeRequested = end != null || start > 0
                if (rangeRequested && conn.responseCode == HttpURLConnection.HTTP_OK) {
                    // Server mengabaikan Range (jawab 200, bukan 206): isi yang datang
                    // adalah file penuh, bukan segmen — jangan tulis ke .part.
                    throw IllegalStateException("Range diabaikan server (HTTP 200, bukan 206).")
                }
                if (conn.responseCode !in 200..299) {
                    throw java.io.IOException("HTTP ${conn.responseCode}")
                }
                FileOutputStream(path, false).use { out ->
                    val buf = ByteArray(81920)
                    var landed = 0L
                    val input = conn.inputStream
                    while (true) {
                        if (isCancelled()) throw CancellationException("Dibatalkan")
                        val read = input.read(buf)
                        if (read < 0) break
                        out.write(buf, 0, read)
                        landed += read
                        onBytes(read.toLong())
                    }
                    if (landed > 0 || attempt == 1) return
                }
            } finally {
                conn.disconnect()
            }
        }
    }
}
