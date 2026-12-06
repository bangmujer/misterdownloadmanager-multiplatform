package com.bangmujer.misterdownloadmanager

/** Satu unduhan untuk halaman Remote Control (port iOS RemoteServer). */
data class RemoteDownload(
    val id: String,
    val fileName: String,
    val url: String,
    val state: String,
    val progress: Double,
    val downloaded: Long,
    val total: Long
)

/**
 * Kendali unduhan jarak jauh (port iOS RemoteServer): tambah link,
 * jeda, lanjut — dipakai FileSharingServer di atas listener yang sama.
 */
interface RemoteControl {
    val downloads: List<RemoteDownload>
    fun addDownload(url: String): Boolean
    fun pauseDownload(id: String): Boolean
    fun resumeDownload(id: String): Boolean
}

/** Adapter RemoteControl ke DownloadManager (Kotlin). */
class DownloadManagerRemoteControl(
    private val manager: DownloadManager,
    private val settings: MdmSettings
) : RemoteControl {
    override val downloads: List<RemoteDownload>
        get() = manager.jobs.map { j ->
            RemoteDownload(j.id, j.title, j.url, j.status.name, j.progress, j.received, j.size)
        }

    override fun addDownload(url: String): Boolean {
        val result = try {
            LinkResolver.resolveLink(url, settings.teraboxNdus, settings.cobaltInstance)
        } catch (_: Exception) {
            return false
        }
        val c = result.candidates.firstOrNull() ?: return false
        if (c.audioUrl != null && c.isVideoOnly) {
            manager.enqueueMergePair(c.title, c.url, c.audioUrl, result.platform.label, c.quality)
            return true
        }
        if (c.isMegaEncrypted && c.megaLink != null) {
            manager.enqueueMega(c.title, c.url, c.megaLink, c.ext, result.platform.label)
        } else {
            manager.enqueue(c.title, c.url, c.ext, c.size, result.platform.label, c.quality)
        }
        return true
    }

    private fun find(id: String): DownloadJob? =
        manager.jobs.firstOrNull { it.id == id || it.id.startsWith(id, ignoreCase = true) }

    override fun pauseDownload(id: String): Boolean {
        val job = find(id) ?: return false
        manager.pause(job)
        return true
    }

    override fun resumeDownload(id: String): Boolean {
        val job = find(id) ?: return false
        manager.resume(job)
        return true
    }
}
