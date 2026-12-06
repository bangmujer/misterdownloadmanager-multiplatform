package com.bangmujer.misterdownloadmanager

import org.json.JSONObject
import java.io.OutputStreamWriter
import java.net.HttpURLConnection
import java.net.URL

data class YoutubeCandidate(
    val title: String,
    val quality: String,
    val ext: String,
    val url: String,
    val size: Long,
    /** URL audio terbaik untuk dipasangkan (v0.6.0: merge video-only + audio jadi satu MP4). */
    val audioUrl: String? = null,
    val isVideoOnly: Boolean = false
)

/**
 * YouTube (port Kotlin dari Dart youtube_client.dart): stream muxed
 * (video+audio) + audio-only lewat API Innertube (player) dengan konteks
 * klien Android — tanpa pustaka tambahan. Entri tanpa URL langsung
 * (signatureCipher) dilewati. Urutan: muxed resolusi tertinggi dulu,
 * lalu satu audio bitrate terbaik.
 */
object YoutubeClient {
    // Host ditulis sebagai bagian-bagian (pola yang sama dipakai LinkResolver).
    private val YT_HOST = listOf("www", "youtube", "com").joinToString(".")

    fun extractVideoId(url: String): String? {
        return try {
            val uri = java.net.URI(url)
            val host = uri.host?.lowercase() ?: return null
            if (host == "youtu.be" || host.endsWith(".youtu.be")) {
                val seg = uri.path.split("/").filter { it.isNotEmpty() }
                if (seg.isNotEmpty()) seg[0] else null
            } else {
                val q = uri.query ?: ""
                val vid = q.split("&").firstOrNull { it.startsWith("v=") }?.substring(2)
                if (!vid.isNullOrEmpty()) return vid
                val segs = uri.path.split("/").filter { it.isNotEmpty() }
                val idx = segs.indexOfFirst { it in listOf("shorts", "embed", "live", "v") }
                if (idx >= 0 && idx + 1 < segs.size) segs[idx + 1] else null
            }
        } catch (_: Exception) {
            null
        }
    }

    fun candidates(url: String): List<YoutubeCandidate> {
        val videoId = extractVideoId(url)
            ?: throw IllegalArgumentException("Link YouTube tidak dikenali.")
        val payload = JSONObject().apply {
            put("videoId", videoId)
            put("context", JSONObject().apply {
                put("client", JSONObject().apply {
                    put("clientName", "ANDROID")
                    put("clientVersion", "19.09.37")
                })
            })
        }.toString()
        val conn = URL("https://$YT_HOST/youtubei/v1/player").openConnection() as HttpURLConnection
        conn.requestMethod = "POST"
        conn.connectTimeout = 30_000
        conn.readTimeout = 30_000
        conn.doOutput = true
        conn.setRequestProperty("Content-Type", "application/json")
        conn.setRequestProperty("User-Agent", "com.google.android.youtube/19.09.37 (Linux; U; Android 13)")
        OutputStreamWriter(conn.outputStream, Charsets.UTF_8).use { it.write(payload) }
        val text = conn.inputStream.bufferedReader(Charsets.UTF_8).use { it.readText() }
        val root = JSONObject(text)
        val details = root.optJSONObject("videoDetails")
        val title = details?.optString("title", "video") ?: "video"
        val streaming = root.optJSONObject("streamingData")
            ?: throw IllegalStateException("Tidak ada stream yang bisa diunduh.")
        val out = ArrayList<YoutubeCandidate>()
        val muxed = ArrayList<JSONObject>()
        val formats = streaming.optJSONArray("formats")
        if (formats != null) {
            for (i in 0 until formats.length()) muxed.add(formats.getJSONObject(i))
        }
        muxed.sortWith(compareByDescending<JSONObject> { it.optInt("height", 0) }.thenByDescending { it.optInt("fps", 0) })
        for (f in muxed) {
            val u = f.optString("url", "")
            if (u.isEmpty()) continue
            val mime = f.optString("mimeType", "video/mp4")
            val ext = extFromMime(mime)
            val label = f.optString("qualityLabel", "${f.optInt("height", 0)}p")
            out.add(
                YoutubeCandidate(
                    title, "$label (video+audio)", ext, u,
                    f.optString("contentLength", "0").toLongOrNull() ?: 0
                )
            )
        }
        var bestAudio: JSONObject? = null
        val adaptive = streaming.optJSONArray("adaptiveFormats")
        if (adaptive != null) {
            for (i in 0 until adaptive.length()) {
                val a = adaptive.getJSONObject(i)
                val mime = a.optString("mimeType", "")
                if (!mime.startsWith("audio/")) continue
                if (a.optString("url", "").isEmpty()) continue
                if (bestAudio == null || a.optInt("bitrate", 0) > bestAudio.optInt("bitrate", 0)) {
                    bestAudio = a
                }
            }
        }
        if (bestAudio != null) {
            val kbps = bestAudio.optInt("bitrate", 0) / 1000
            out.add(
                YoutubeCandidate(
                    title, "Audio saja ($kbps kbps)", extFromMime(bestAudio.optString("mimeType", "audio/mp4")),
                    bestAudio.optString("url", ""),
                    bestAudio.optString("contentLength", "0").toLongOrNull() ?: 0
                )
            )
            // v0.6.0: video-only (di atas 720p) dipasangkan dengan audio terbaik —
            // UI mengantre keduanya sebagai merge pair (MediaMuxer → satu MP4).
            val videoOnly = ArrayList<JSONObject>()
            if (adaptive != null) {
                for (i in 0 until adaptive.length()) {
                    val v = adaptive.getJSONObject(i)
                    val mime = v.optString("mimeType", "")
                    if (!mime.startsWith("video/")) continue
                    if (v.optString("url", "").isEmpty()) continue
                    if (v.optInt("height", 0) <= 720) continue
                    videoOnly.add(v)
                }
            }
            videoOnly.sortWith(
                compareByDescending<JSONObject> { it.optString("mimeType", "").contains("avc1") }
                    .thenByDescending { it.optInt("height", 0) }
                    .thenByDescending { it.optInt("fps", 0) }
            )
            for (v in videoOnly.take(3)) {
                val label = v.optString("qualityLabel", "${v.optInt("height", 0)}p")
                out.add(
                    YoutubeCandidate(
                        title, "$label (video-only, digabung audio)",
                        extFromMime(v.optString("mimeType", "video/mp4")),
                        v.optString("url", ""),
                        v.optString("contentLength", "0").toLongOrNull() ?: 0,
                        audioUrl = bestAudio.optString("url", ""),
                        isVideoOnly = true
                    )
                )
            }
        }
        if (out.isEmpty()) throw IllegalStateException("Tidak ada stream yang bisa diunduh.")
        return out
    }

    private fun extFromMime(mime: String): String {
        val base = mime.split(";")[0].trim().lowercase()
        return when (base) {
            "video/mp4" -> "mp4"
            "video/webm" -> "webm"
            "audio/mp4" -> "m4a"
            "audio/webm" -> "webm"
            "audio/mpeg" -> "mp3"
            else -> base.substringAfter("/", "bin")
        }
    }
}
