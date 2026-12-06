package com.bangmujer.misterdownloadmanager

import java.io.File

/**
 * Manajemen file sementara unduhan (port iOS: download cache management; padanan C# TempCleaner).
 * Menghitung ukuran file `.part`/`.enc`/`.tmp` di folder unduhan dan menghapus yang sudah yatim.
 * Data resume untuk job yang masih Queued/Paused/Failed SELALU dipertahankan.
 */
object TempCleaner {
    private val TEMP_SUFFIXES = listOf(".part", ".enc", ".tmp", ".segments")

    fun isTempFile(name: String): Boolean =
        TEMP_SUFFIXES.any { name.endsWith(it, ignoreCase = true) }

    fun tempSize(folder: File): Long {
        if (!folder.exists()) return 0
        return folder.listFiles()
            ?.filter { isTempFile(it.name) }
            ?.sumOf { runCatching { it.length() }.getOrDefault(0) } ?: 0
    }

    fun findOrphans(folder: File, livePaths: Collection<String?>): List<File> {
        val live = livePaths.filterNotNull().map { File(it).canonicalPath }.toSet()
        if (!folder.exists()) return emptyList()
        return folder.listFiles()
            ?.filter { isTempFile(it.name) && it.canonicalPath !in live }
            ?: emptyList()
    }

    fun cleanOrphans(folder: File, livePaths: Collection<String?>): Pair<Int, Long> {
        var count = 0
        var freed = 0L
        for (file in findOrphans(folder, livePaths)) {
            runCatching {
                freed += file.length()
                if (file.delete()) count++
            }
        }
        return count to freed
    }
}
