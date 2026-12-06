package com.bangmujer.misterdownloadmanager

enum class DownloadFilter { ALL, ACTIVE, QUEUED, PAUSED, COMPLETED, FAILED }
enum class DownloadSort { NEWEST, OLDEST, NAME, LARGEST }

/**
 * Filter + cari + sortir tabel Unduhan (paritas iOS v1.1.20 MacDownloadsView):
 * filter Semua/Aktif/Antre/Jeda/Selesai/Gagal, cari di nama/URL/platform,
 * sortir Terbaru/Terlama/Nama A-Z/Terbesar. Murni fungsi — dipakai
 * DownloadsFragment; C# punya padanannya di Mdm.Core DownloadTableQuery.
 */
object DownloadTableQuery {

    fun apply(
        jobs: List<DownloadJob>,
        filter: DownloadFilter,
        query: String?,
        sort: DownloadSort,
        category: DownloadCategory? = null
    ): List<DownloadJob> {
        var list = if (category != null) jobs.filter { it.category == category } else jobs
        list = when (filter) {
            DownloadFilter.ACTIVE -> list.filter { it.status == DownloadStatus.DOWNLOADING }
            DownloadFilter.QUEUED -> list.filter { it.status == DownloadStatus.QUEUED }
            DownloadFilter.PAUSED -> list.filter { it.status == DownloadStatus.PAUSED }
            DownloadFilter.COMPLETED -> list.filter { it.status == DownloadStatus.COMPLETED }
            DownloadFilter.FAILED -> list.filter { it.status == DownloadStatus.FAILED }
            else -> list
        }
        val q = query?.trim()
        if (!q.isNullOrEmpty()) {
            list = list.filter {
                it.title.contains(q, ignoreCase = true) ||
                    it.url.contains(q, ignoreCase = true) ||
                    it.platformLabel.contains(q, ignoreCase = true)
            }
        }
        return when (sort) {
            DownloadSort.NEWEST -> list.sortedByDescending { it.createdAt }
            DownloadSort.OLDEST -> list.sortedBy { it.createdAt }
            DownloadSort.NAME -> list.sortedBy { it.title.lowercase() }
            DownloadSort.LARGEST -> list.sortedByDescending { it.size }
        }
    }
}
