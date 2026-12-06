package com.bangmujer.misterdownloadmanager

import java.net.HttpURLConnection
import java.net.URI
import java.net.URL

enum class DlPlatform {
    YOUTUBE, TERABOX, MEGA, FACEBOOK, INSTAGRAM, THREADS, X, TIKTOK,
    DROPBOX, GOOGLEDRIVE, MEDIAFIRE, PIXELDRAIN, GOFILE, SHORTLINK, DIRECT, UNKNOWN;

    val label: String
        get() = when (this) {
            YOUTUBE -> "YouTube"
            TERABOX -> "Terabox"
            MEGA -> "MEGA"
            FACEBOOK -> "Facebook"
            INSTAGRAM -> "Instagram"
            THREADS -> "Threads"
            X -> "X / Twitter"
            TIKTOK -> "TikTok"
            DROPBOX -> "Dropbox"
            GOOGLEDRIVE -> "Google Drive"
            MEDIAFIRE -> "MediaFire"
            PIXELDRAIN -> "PixelDrain"
            GOFILE -> "GoFile"
            SHORTLINK -> "Short link"
            DIRECT -> "File langsung"
            UNKNOWN -> "Link umum"
        }
}

data class Candidate(
    val title: String,
    val quality: String,
    val ext: String,
    val url: String,
    val size: Long = 0,
    val megaLink: MegaLink? = null,
    val isMegaEncrypted: Boolean = false,
    /** URL audio pasangan (v0.6.0: merge video-only + audio). */
    val audioUrl: String? = null,
    val isVideoOnly: Boolean = false
)

data class ResolveResult(
    val originalUrl: String,
    val finalUrl: String,
    val chain: List<String>,
    val platform: DlPlatform,
    val candidates: List<Candidate>,
    val note: String? = null,
    val needsTeraboxLogin: Boolean = false
)

/**
 * Deteksi platform + resolver link (port Kotlin dari Mdm.Core LinkResolver):
 * short link diikuti dulu (maks 12 hop), lalu didispatch ke klien platform
 * yang cocok (YouTube / MEGA / Terabox / Cobalt / cloud). Terabox tanpa
 * cookie ndus mengembalikan needsTeraboxLogin (bukan gagal diam-diam).
 * Nama host ditulis sebagai bagian-bagian yang digabung dengan titik.
 */
object LinkResolver {
    private fun h(vararg parts: String) = parts.joinToString(".")

    private val shortParts = listOf(
        listOf("bit", "ly"), listOf("tinyurl", "com"), listOf("t", "co"),
        listOf("goo", "gl"), listOf("s", "id"), listOf("cutt", "ly"),
        listOf("shorturl", "at"), listOf("is", "gd"), listOf("ow", "ly"),
        listOf("buff", "ly"), listOf("rebrand", "ly"), listOf("shorte", "st"),
        listOf("adf", "ly"), listOf("bitly", "is"), listOf("tiny", "cc"),
        listOf("surl", "li"), listOf("v", "gd"), listOf("rb", "gy"),
        listOf("lnkd", "in"), listOf("trib", "al"), listOf("ouo", "io"),
        listOf("ouo", "press"), listOf("linkvertise", "com"), listOf("shrinkme", "io"),
        listOf("exe", "io"), listOf("cpmlink", "net"), listOf("link", "tl"),
        listOf("short", "link"), listOf("cut", "ly")
    )
    private val shortlinkHosts = shortParts.map { h(*it.toTypedArray()) }.toSet()

    private val directExtensions = setOf(
        "mp4", "m4a", "mp3", "webm", "mkv", "mov", "avi",
        "jpg", "jpeg", "png", "gif", "webp", "heic",
        "pdf", "zip", "rar", "7z", "apk", "ipa", "dmg",
        "epub", "mobi", "doc", "docx", "xls", "xlsx", "csv"
    )

    private const val UA =
        "Mozilla/5.0 (iPhone; CPU iPhone OS 17_0 like Mac OS X) AppleWebKit/605.1.15 (KHTML, like Gecko) Version/17.0 Mobile/15E148 Safari/604.1"

    private fun isHost(host: String, vararg parts: String): Boolean {
        val want = h(*parts)
        return host == want || host.endsWith(".$want")
    }

    fun detectPlatform(uri: URI): DlPlatform {
        val host = (uri.host ?: "").lowercase()
        val hh = if (host.startsWith("www.")) host.substring(4) else host
        if (isHost(hh, "youtube", "com") || isHost(hh, "youtu", "be") ||
            isHost(hh, "youtube-nocookie", "com") || isHost(hh, "music", "youtube", "com")
        ) return DlPlatform.YOUTUBE
        if (hh.contains("terabox") || hh.contains("1024tera") || hh.contains("mirrobox") ||
            hh.contains("nephobox") || hh.contains("dubox") || hh.contains("freemirror")
        ) return DlPlatform.TERABOX
        if (isHost(hh, "mega", "nz") || isHost(hh, "mega", "co", "nz") || isHost(hh, "mega", "io")) return DlPlatform.MEGA
        if (isHost(hh, "facebook", "com") || isHost(hh, "fb", "watch") || isHost(hh, "fb", "com")) return DlPlatform.FACEBOOK
        if (isHost(hh, "instagram", "com")) return DlPlatform.INSTAGRAM
        if (isHost(hh, "threads", "net")) return DlPlatform.THREADS
        if (isHost(hh, "x", "com") || isHost(hh, "twitter", "com")) return DlPlatform.X
        if (isHost(hh, "tiktok", "com") || isHost(hh, "vt", "tiktok", "com") || isHost(hh, "vm", "tiktok", "com")) return DlPlatform.TIKTOK
        if (isHost(hh, "dropbox", "com") || isHost(hh, "dl", "dropboxusercontent", "com")) return DlPlatform.DROPBOX
        if (isHost(hh, "drive", "google", "com") || isHost(hh, "docs", "google", "com")) return DlPlatform.GOOGLEDRIVE
        if (isHost(hh, "mediafire", "com")) return DlPlatform.MEDIAFIRE
        if (isHost(hh, "pixeldrain", "com")) return DlPlatform.PIXELDRAIN
        if (isHost(hh, "gofile", "io")) return DlPlatform.GOFILE
        if (shortlinkHosts.contains(hh)) return DlPlatform.SHORTLINK
        val last = uri.path.split("/").filter { it.isNotEmpty() }.lastOrNull()?.lowercase() ?: ""
        val ext = if (last.contains('.')) last.substringAfterLast('.') else ""
        if (directExtensions.contains(ext)) return DlPlatform.DIRECT
        return DlPlatform.UNKNOWN
    }

    fun extractUrl(text: String): String? {
        val m = Regex("""https?://\S+""").find(text.trim()) ?: return null
        var url = m.value
        while (url.isNotEmpty() && ".,);]'\"".contains(url.last())) url = url.dropLast(1)
        return url
    }

    fun normalizeUrl(raw: String): String {
        val s = raw.trim()
        if (!s.startsWith("http://", ignoreCase = true) && !s.startsWith("https://", ignoreCase = true)) {
            return "https://$s"
        }
        return s
    }

    /** Ikuti redirect manual (maks 12 hop) → alamat final + rantai. */
    fun resolveShortLink(url: String): Pair<String, List<String>> {
        val chain = ArrayList<String>()
        chain.add(url)
        var current = url
        try {
            for (i in 0 until 12) {
                val uri = URI(current)
                val conn = URL(current).openConnection() as HttpURLConnection
                conn.requestMethod = "GET"
                conn.connectTimeout = 15_000
                conn.readTimeout = 15_000
                conn.instanceFollowRedirects = false
                conn.setRequestProperty("User-Agent", UA)
                val code = conn.responseCode
                val loc = conn.getHeaderField("Location")
                conn.disconnect()
                if (loc.isNullOrEmpty()) break
                val next = uri.resolve(loc).toString()
                if (next == current) break
                current = next
                chain.add(current)
                if (code < 300 || code >= 400) break
            }
        } catch (_: Exception) {
        }
        return Pair(current, chain)
    }

    fun resolveLink(
        raw: String,
        teraboxNdus: String? = null,
        cobaltInstance: String = "api.cobalt.tools"
    ): ResolveResult {
        val original = normalizeUrl(raw)
        val detected = detectPlatform(URI(original))
        var finalUrl = original
        var chain: List<String> = listOf(original)
        if (detected == DlPlatform.SHORTLINK || detected == DlPlatform.TIKTOK || detected == DlPlatform.UNKNOWN ||
            detected == DlPlatform.DROPBOX || detected == DlPlatform.GOOGLEDRIVE || detected == DlPlatform.MEDIAFIRE ||
            detected == DlPlatform.PIXELDRAIN || detected == DlPlatform.GOFILE
        ) {
            try {
                val r = resolveShortLink(original)
                finalUrl = r.first
                chain = r.second
            } catch (_: Exception) {
            }
        }
        val platform = detectPlatform(URI(finalUrl))
        val uri = URI(finalUrl)
        when (platform) {
            DlPlatform.YOUTUBE -> {
                val list = YoutubeClient.candidates(finalUrl)
                return ResolveResult(
                    original, finalUrl, chain, platform,
                    list.map {
                        Candidate(it.title, it.quality, it.ext, it.url, it.size,
                            audioUrl = it.audioUrl, isVideoOnly = it.isVideoOnly)
                    }
                )
            }
            DlPlatform.MEGA -> {
                val link = MegaClient.parseLink(uri)
                    ?: throw IllegalStateException("Link MEGA tidak dikenali (id / kunci hilang).")
                val info = MegaClient.fileInfo(link)
                return ResolveResult(
                    original, finalUrl, chain, platform,
                    listOf(
                        Candidate(
                            info.name, "File MEGA (terenkripsi, didekripsi otomatis)",
                            if (info.name.contains('.')) info.name.substringAfterLast('.') else "bin",
                            info.downloadUrl, info.size, link, true
                        )
                    )
                )
            }
            DlPlatform.TERABOX -> {
                if (teraboxNdus.isNullOrEmpty()) {
                    return ResolveResult(
                        original, finalUrl, chain, platform, emptyList(),
                        needsTeraboxLogin = true,
                        note = "Terabox butuh login: isi cookie ndus di Pengaturan dulu. Tanpa login, Terabox menolak daftar file."
                    )
                }
                val tb = TeraboxClient(teraboxNdus)
                val files = tb.listFiles(uri)
                val cands = ArrayList<Candidate>()
                for (f in files.filter { !it.isDir }) {
                    val dl = tb.directLink(uri, f)
                    cands.add(
                        Candidate(
                            f.name, "Terabox",
                            if (f.name.contains('.')) f.name.substringAfterLast('.') else "bin",
                            dl, f.size
                        )
                    )
                }
                if (cands.isEmpty()) throw IllegalStateException("Share Terabox ini tidak berisi file.")
                return ResolveResult(original, finalUrl, chain, platform, cands)
            }
            DlPlatform.FACEBOOK, DlPlatform.INSTAGRAM, DlPlatform.THREADS, DlPlatform.X, DlPlatform.TIKTOK -> {
                val results = CobaltClient(cobaltInstance).resolve(finalUrl)
                return ResolveResult(
                    original, finalUrl, chain, platform,
                    results.map {
                        Candidate(
                            it.filename, platform.label,
                            if (it.filename.contains('.')) it.filename.substringAfterLast('.') else "mp4",
                            it.url
                        )
                    }
                )
            }
            DlPlatform.DROPBOX -> {
                val direct = CloudClients.dropboxDirect(uri)
                val name = uri.path.split("/").filter { it.isNotEmpty() }.lastOrNull() ?: "file"
                return ResolveResult(
                    original, direct, chain, platform,
                    listOf(
                        Candidate(
                            name, "Dropbox",
                            if (name.contains('.')) name.substringAfterLast('.') else "bin", direct
                        )
                    )
                )
            }
            DlPlatform.GOOGLEDRIVE -> {
                val direct = CloudClients.googleDriveDirect(uri)
                return ResolveResult(
                    original, direct, chain, platform,
                    listOf(Candidate("Google Drive file", "Google Drive", "bin", direct)),
                    note = "Nama file Drive baru ketahuan saat unduhan mulai; file besar kadang minta konfirmasi dulu."
                )
            }
            DlPlatform.MEDIAFIRE -> {
                val direct = CloudClients.mediafireDirect(uri)
                val name = uri.path.split("/").filter { it.isNotEmpty() }.lastOrNull() ?: "file"
                return ResolveResult(
                    original, direct, chain, platform,
                    listOf(
                        Candidate(
                            name, "MediaFire",
                            if (name.contains('.')) name.substringAfterLast('.') else "bin", direct
                        )
                    )
                )
            }
            DlPlatform.PIXELDRAIN -> {
                val info = CloudClients.pixeldrainInfo(uri)
                return ResolveResult(
                    original, finalUrl, chain, platform,
                    listOf(
                        Candidate(
                            info.name, "PixelDrain",
                            if (info.name.contains('.')) info.name.substringAfterLast('.') else "bin",
                            info.directUrl, info.size
                        )
                    )
                )
            }
            DlPlatform.GOFILE -> {
                val files = CloudClients.gofileFiles(uri)
                return ResolveResult(
                    original, finalUrl, chain, platform,
                    files.map {
                        Candidate(
                            it.name, "GoFile",
                            if (it.name.contains('.')) it.name.substringAfterLast('.') else "bin",
                            it.link, it.size
                        )
                    }
                )
            }
            DlPlatform.DIRECT -> {
                val name = uri.path.split("/").filter { it.isNotEmpty() }.lastOrNull() ?: "file"
                return ResolveResult(
                    original, finalUrl, chain, platform,
                    listOf(
                        Candidate(
                            name, "File langsung",
                            if (name.contains('.')) name.substringAfterLast('.') else "bin", finalUrl
                        )
                    )
                )
            }
            else -> {
                try {
                    val conn = URL(finalUrl).openConnection() as HttpURLConnection
                    conn.requestMethod = "HEAD"
                    conn.connectTimeout = 15_000
                    conn.readTimeout = 15_000
                    conn.instanceFollowRedirects = true
                    val type = (conn.contentType ?: "").lowercase()
                    val len = conn.contentLengthLong.let { if (it < 0) 0 else it }
                    conn.disconnect()
                    if (!type.contains("text/html") && type.isNotEmpty()) {
                        val name = uri.path.split("/").filter { it.isNotEmpty() }.lastOrNull() ?: "file"
                        return ResolveResult(
                            original, finalUrl, chain, DlPlatform.DIRECT,
                            listOf(
                                Candidate(
                                    name, type,
                                    if (name.contains('.')) name.substringAfterLast('.') else "bin",
                                    finalUrl, len
                                )
                            )
                        )
                    }
                } catch (_: Exception) {
                }
                return ResolveResult(
                    original, finalUrl, chain, platform, emptyList(),
                    note = if (chain.size > 1) "Link final sudah ketemu di bawah — salin / buka dari sana."
                    else "Tidak ada media langsung di link ini. Salin link finalnya."
                )
            }
        }
    }
}
