package com.bangmujer.misterdownloadmanager

import android.media.MediaExtractor
import android.media.MediaFormat
import android.media.MediaMuxer
import java.io.File
import java.nio.ByteBuffer

/**
 * Gabung trek video-only + audio-only jadi satu MP4 (port iOS: merge DASH;
 * padanan C# MediaMerger yang pakai ffmpeg). Android tidak butuh ffmpeg:
 * MediaMuxer menggabungkan H.264 + AAC tanpa re-encode, langsung di framework.
 * Kembalikan true bila sukses; bila gagal, error berisi pesannya.
 */
object MediaMerger {
    fun merge(videoPath: String, audioPath: String, outputPath: String): Pair<Boolean, String?> {
        if (!File(videoPath).exists()) return false to "File video tidak ada: $videoPath"
        if (!File(audioPath).exists()) return false to "File audio tidak ada: $audioPath"
        var muxer: MediaMuxer? = null
        try {
            muxer = MediaMuxer(outputPath, MediaMuxer.OutputFormat.MUXER_OUTPUT_MPEG_4)
            val videoTrack = addTrack(muxer, videoPath)
            val audioTrack = addTrack(muxer, audioPath)
            if (videoTrack < 0 && audioTrack < 0) return false to "Tidak ada trek video/audio yang bisa digabung."
            muxer.start()
            if (videoTrack >= 0) copySamples(videoPath, muxer, videoTrack)
            if (audioTrack >= 0) copySamples(audioPath, muxer, audioTrack)
            muxer.stop()
            return if (File(outputPath).exists()) true to null else false to "File hasil merge tidak terbentuk."
        } catch (e: Exception) {
            return false to (e.message ?: e.toString())
        } finally {
            runCatching { muxer?.release() }
        }
    }

    private fun addTrack(muxer: MediaMuxer, path: String): Int {
        val extractor = MediaExtractor()
        try {
            extractor.setDataSource(path)
            for (i in 0 until extractor.trackCount) {
                val format = extractor.getTrackFormat(i)
                val mime = format.getString(MediaFormat.KEY_MIME) ?: continue
                if (mime.startsWith("video/") || mime.startsWith("audio/")) {
                    return muxer.addTrack(format)
                }
            }
            return -1
        } finally {
            extractor.release()
        }
    }

    private fun copySamples(path: String, muxer: MediaMuxer, trackIndex: Int) {
        val extractor = MediaExtractor()
        try {
            extractor.setDataSource(path)
            var track = -1
            for (i in 0 until extractor.trackCount) {
                val format = extractor.getTrackFormat(i)
                val mime = format.getString(MediaFormat.KEY_MIME) ?: continue
                if (mime.startsWith("video/") || mime.startsWith("audio/")) { track = i; break }
            }
            if (track < 0) return
            extractor.selectTrack(track)
            val buffer = ByteBuffer.allocate(1024 * 1024)
            val info = android.media.MediaCodec.BufferInfo()
            while (true) {
                val size = extractor.readSampleData(buffer, 0)
                if (size < 0) break
                info.offset = 0
                info.size = size
                info.presentationTimeUs = extractor.sampleTime
                info.flags = extractor.sampleFlags
                muxer.writeSampleData(trackIndex, buffer, info)
                extractor.advance()
            }
        } finally {
            extractor.release()
        }
    }
}
