package com.bangmujer.misterdownloadmanager

import android.content.Context
import android.graphics.Bitmap
import android.media.MediaMetadataRetriever
import android.util.Base64
import java.io.ByteArrayOutputStream
import java.io.File

/** Hasil penyiapan lampiran video/ZIP (port iOS: lampiran video + ZIP; padanan C# PreparedAttachment). */
data class PreparedAttachment(
    /** Frame kunci video sebagai lampiran gambar (maks 3, 0/30/60 detik). */
    val images: List<AiAttachment> = emptyList(),
    /** Transkrip 90 detik pertama video, atau teks hasil ekstrak ZIP. */
    val textContent: String? = null
)

/**
 * Lampiran video + ZIP untuk AI (port iOS: video attachments — frame kunci +
 * transkrip 90 detik pertama, tanpa pemutaran video di chat; ZIP — ekstrak
 * teks dari entri; padanan C# AttachmentProcessor).
 * Video memakai MediaMetadataRetriever (tanpa ffmpeg); transkrip memakai
 * Whisper bila provider menyediakannya. Bila salah satu tidak ada,
 * frame/transkrip dilewati dengan catatan jujur, bukan gagal total.
 */
object AttachmentProcessor {
    private const val MAX_TEXT_PER_FILE = 100 * 1024
    private const val MAX_TEXT_TOTAL = 500 * 1024
    private val TEXT_EXTS = setOf("txt", "md", "json", "csv", "log", "py", "js", "dart", "swift", "xml", "html", "css")

    /** Siapkan video: 3 frame kunci + transkrip 90 detik pertama (bila Whisper tersedia). */
    fun prepareVideo(context: Context, path: String, whisper: WhisperClient? = null): PreparedAttachment {
        val images = mutableListOf<AiAttachment>()
        var transcript: String? = null
        val retriever = MediaMetadataRetriever()
        try {
            retriever.setDataSource(path)
            for (sec in listOf(0L, 30L, 60L)) {
                val bmp = runCatching {
                    retriever.getFrameAtTime(sec * 1_000_000, MediaMetadataRetriever.OPTION_CLOSEST_SYNC)
                }.getOrNull() ?: continue
                val out = ByteArrayOutputStream()
                bmp.compress(Bitmap.CompressFormat.JPEG, 85, out)
                val b64 = Base64.encodeToString(out.toByteArray(), Base64.NO_WRAP)
                images.add(AiAttachment("frame-${sec}s.jpg", "image/jpeg", b64 = b64))
            }
            val durationMs = runCatching {
                retriever.extractMetadata(MediaMetadataRetriever.METADATA_KEY_DURATION)?.toLongOrNull()
            }.getOrNull()
            if (durationMs != null && durationMs <= 0) {
                // File bukan video yang bisa dibaca — frame kosong, beri catatan.
                if (images.isEmpty()) transcript = "Video tidak bisa dibaca (bukan file video yang didukung)."
            }
        } catch (_: Exception) {
            if (images.isEmpty()) transcript = "Video tidak bisa dibaca di perangkat ini."
        } finally {
            runCatching { retriever.release() }
        }
        // Transkrip 90 detik pertama: ekstrak audio tidak tersedia tanpa ffmpeg,
        // jadi di Android transkrip video memakai Whisper langsung pada file video
        // (banyak provider Whisper menerima mp4 sebagai input audio).
        if (whisper != null && whisper.configured && transcript == null) {
            val (text, error) = whisper.transcribe(path)
            transcript = if (text != null) "Transkrip video:\n$text" else "Transkrip video tidak tersedia: $error"
        } else if (transcript == null && images.isEmpty()) {
            transcript = "Video tidak bisa diproses di perangkat ini."
        }
        return PreparedAttachment(images, transcript)
    }

    /** Siapkan ZIP: ekstrak teks dari entri teks (maks 100 KB/file, 500 KB total). */
    fun prepareZip(path: String): PreparedAttachment {
        val tmp = File.createTempFile("mdm-zip-", "").also { it.delete(); it.mkdirs() }
        return try {
            val files = ArchiveExtractor.extract(path, tmp.path)
            val sb = StringBuilder()
            var total = 0
            for (file in files.sorted()) {
                val f = File(file)
                if (f.extension.lowercase() !in TEXT_EXTS) continue
                if (f.length() > MAX_TEXT_PER_FILE) continue
                val text = runCatching { f.readText() }.getOrNull() ?: continue
                if (total + text.length > MAX_TEXT_TOTAL) break
                total += text.length
                sb.appendLine("=== ${f.name} ===")
                sb.appendLine(text)
            }
            val content = if (sb.isNotEmpty()) {
                "Isi teks dari ${File(path).name}:\n$sb"
            } else {
                "ZIP tidak berisi file teks yang bisa dibaca (atau semuanya di atas 100 KB)."
            }
            PreparedAttachment(textContent = content)
        } catch (e: Exception) {
            PreparedAttachment(textContent = "ZIP tidak bisa dibaca: ${e.message}")
        } finally {
            runCatching { tmp.deleteRecursively() }
        }
    }
}
