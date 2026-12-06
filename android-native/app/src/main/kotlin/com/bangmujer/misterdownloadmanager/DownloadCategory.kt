package com.bangmujer.misterdownloadmanager

/** Kategori unduhan (port iOS + padanan C# DownloadCategory). */
enum class DownloadCategory { VIDEO, MUSIC, DOCUMENTS, COMPRESSED, PROGRAMS, IMAGES, TORRENTS, OTHER }

/** Klasifikasi kategori dari ekstensi / MIME (port iOS). */
object DownloadCategoryHelper {
    fun classify(fileName: String, mime: String? = null): DownloadCategory {
        val ext = fileName.substringAfterLast('.', "").lowercase()
        if (!mime.isNullOrEmpty()) {
            val m = mime.lowercase()
            when {
                m.startsWith("video/") -> return DownloadCategory.VIDEO
                m.startsWith("audio/") -> return DownloadCategory.MUSIC
                m.startsWith("image/") -> return DownloadCategory.IMAGES
                m in setOf("application/zip", "application/x-tar", "application/gzip",
                    "application/x-7z-compressed", "application/x-rar-compressed") -> return DownloadCategory.COMPRESSED
                m == "application/x-bittorrent" -> return DownloadCategory.TORRENTS
                m in setOf("application/pdf", "application/msword",
                    "application/vnd.openxmlformats-officedocument.wordprocessingml.document",
                    "text/plain", "text/csv") -> return DownloadCategory.DOCUMENTS
                m in setOf("application/x-msdownload", "application/x-executable",
                    "application/vnd.debian.binary-package", "application/x-apple-diskimage") -> return DownloadCategory.PROGRAMS
            }
        }
        return when (ext) {
            "mp4", "mkv", "webm", "mov", "m4v", "avi", "flv", "wmv", "3gp" -> DownloadCategory.VIDEO
            "mp3", "m4a", "aac", "flac", "wav", "ogg", "opus" -> DownloadCategory.MUSIC
            "jpg", "jpeg", "png", "gif", "webp", "bmp", "svg", "heic" -> DownloadCategory.IMAGES
            "zip", "tar", "gz", "tgz", "7z", "rar", "bz2", "xz" -> DownloadCategory.COMPRESSED
            "torrent" -> DownloadCategory.TORRENTS
            "pdf", "doc", "docx", "xls", "xlsx", "ppt", "pptx", "txt", "csv", "epub", "md" -> DownloadCategory.DOCUMENTS
            "exe", "msi", "apk", "deb", "dmg", "pkg", "appimage", "bin", "run" -> DownloadCategory.PROGRAMS
            else -> DownloadCategory.OTHER
        }
    }

    fun label(c: DownloadCategory): String = when (c) {
        DownloadCategory.VIDEO -> "Video"
        DownloadCategory.MUSIC -> "Musik"
        DownloadCategory.DOCUMENTS -> "Dokumen"
        DownloadCategory.COMPRESSED -> "Arsip"
        DownloadCategory.PROGRAMS -> "Program"
        DownloadCategory.IMAGES -> "Gambar"
        DownloadCategory.TORRENTS -> "Torrent"
        DownloadCategory.OTHER -> "Lainnya"
    }
}
