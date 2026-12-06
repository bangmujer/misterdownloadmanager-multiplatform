package com.bangmujer.misterdownloadmanager

import android.content.Context
import android.os.Handler
import android.os.Looper
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.util.Collections
import java.util.concurrent.CancellationException
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.Executors
import java.util.concurrent.atomic.AtomicBoolean

enum class DownloadStatus { QUEUED, DOWNLOADING, PAUSED, COMPLETED, FAILED }

/** Satu pekerjaan unduhan (port Kotlin dari Mdm.Core DownloadManager). JSON-nya kompatibel dengan antrean Flutter/C#. */
data class DownloadJob(
    val id: String = System.currentTimeMillis().toString(),
    var title: String = "file",
    val url: String = "",
    val ext: String = "",
    var size: Long = 0,
    val platformLabel: String = "",
    val quality: String = "",
    val isMegaEncrypted: Boolean = false,
    val megaNodeId: String? = null,
    val megaKeyB64: String? = null,
    var filePath: String? = null,
    var received: Long = 0,
    var status: DownloadStatus = DownloadStatus.QUEUED,
    var error: String? = null,
    var speedBps: Long = 0,
    /** Waktu job dibuat (untuk sortir Terbaru/Terlama, paritas v1.1.20). */
    var createdAt: Long = System.currentTimeMillis(),
    /** Checksum yang diharapkan (diisi user); kosong = tidak diverifikasi. */
    var expectedChecksum: String? = null,
    /** Algoritma checksum: MD5 / SHA1 / SHA256 (default SHA256). */
    var checksumAlgorithm: String = "SHA256",
    /** Id grup merge video+audio (v0.6.0): dua job satu grup digabung jadi satu MP4 saat keduanya selesai. */
    var mergeGroupId: String? = null,
    /** Peran dalam merge: "video" atau "audio". */
    var mergeRole: String? = null
) {
    val progress: Double get() = if (size > 0) (received.toDouble() / size).coerceIn(0.0, 1.0) else 0.0

    /** Kategori dari nama/extensi file (v0.6.0, port iOS). */
    val category: DownloadCategory get() =
        DownloadCategoryHelper.classify(if (ext.isEmpty()) title else "file.$ext")

    fun toJson(): JSONObject = JSONObject().apply {
        put("id", id)
        put("title", title)
        put("url", url)
        put("ext", ext)
        put("size", size)
        put("platformLabel", platformLabel)
        put("quality", quality)
        put("isMegaEncrypted", isMegaEncrypted)
        put("megaNodeId", megaNodeId)
        put("megaKeyB64", megaKeyB64)
        put("filePath", filePath)
        put("received", received)
        put("status", status.name.lowercase())
        put("error", error)
        put("createdAt", createdAt)
        put("expectedChecksum", expectedChecksum)
        put("checksumAlgorithm", checksumAlgorithm)
        put("mergeGroupId", mergeGroupId)
        put("mergeRole", mergeRole)
    }

    companion object {
        fun fromJson(j: JSONObject): DownloadJob {
            val rawStatus = j.optString("status", "queued")
            val status = when (rawStatus) {
                "downloading", "paused" -> DownloadStatus.PAUSED
                "failed" -> DownloadStatus.FAILED
                "completed" -> DownloadStatus.COMPLETED
                else -> DownloadStatus.QUEUED
            }
            return DownloadJob(
                id = j.optString("id", System.currentTimeMillis().toString()),
                title = j.optString("title", "file"),
                url = j.optString("url", ""),
                ext = j.optString("ext", ""),
                size = j.optLong("size", 0),
                platformLabel = j.optString("platformLabel", ""),
                quality = j.optString("quality", ""),
                isMegaEncrypted = j.optBoolean("isMegaEncrypted", false),
                megaNodeId = j.optString("megaNodeId").ifEmpty { null },
                megaKeyB64 = j.optString("megaKeyB64").ifEmpty { null },
                filePath = j.optString("filePath").ifEmpty { null },
                received = j.optLong("received", 0),
                status = status,
                error = j.optString("error").ifEmpty { null },
                // Antrean lama tanpa createdAt: id adalah millis saat dibuat.
                createdAt = j.optLong("createdAt", 0).let {
                    if (it == 0L) j.optString("id", "").toLongOrNull() ?: System.currentTimeMillis() else it
                },
                expectedChecksum = j.optString("expectedChecksum").ifEmpty { null },
                checksumAlgorithm = j.optString("checksumAlgorithm", "SHA256").ifEmpty { "SHA256" },
                mergeGroupId = j.optString("mergeGroupId").ifEmpty { null },
                mergeRole = j.optString("mergeRole").ifEmpty { null }
            )
        }
    }
}

/** Satu entri riwayat unduhan (port Kotlin dari Mdm.Core HistoryItem). */
data class HistoryItem(
    val title: String,
    val url: String,
    val path: String,
    val size: Long,
    val date: Long,
    val platform: String
) {
    fun toJson(): JSONObject = JSONObject().apply {
        put("title", title)
        put("url", url)
        put("path", path)
        put("size", size)
        put("date", java.text.SimpleDateFormat(
            "yyyy-MM-dd'T'HH:mm:ss", java.util.Locale.US
        ).format(java.util.Date(date)))
        put("platform", platform)
    }

    companion object {
        fun fromJson(j: JSONObject): HistoryItem? {
            return try {
                val dateStr = j.optString("date", "")
                val date = java.text.SimpleDateFormat(
                    "yyyy-MM-dd'T'HH:mm:ss", java.util.Locale.US
                ).parse(dateStr)?.time ?: System.currentTimeMillis()
                HistoryItem(
                    title = j.optString("title", "file"),
                    url = j.optString("url", ""),
                    path = j.optString("path", ""),
                    size = j.optLong("size", 0),
                    date = date,
                    platform = j.optString("platform", "")
                )
            } catch (_: Exception) {
                null
            }
        }
    }
}

/** Riwayat unduhan: JSON di filesDir, maks 200 entri, terbaru di atas. */
object HistoryStore {
    private const val FILE_NAME = "finallink_history.json"

    fun load(context: Context): List<HistoryItem> {
        return try {
            val f = File(context.filesDir, FILE_NAME)
            if (!f.exists()) return emptyList()
            val arr = JSONArray(f.readText())
            (0 until arr.length()).mapNotNull { HistoryItem.fromJson(arr.getJSONObject(it)) }
        } catch (_: Exception) {
            emptyList()
        }
    }

    fun save(context: Context, items: List<HistoryItem>) {
        try {
            val arr = JSONArray()
            items.take(200).forEach { arr.put(it.toJson()) }
            File(context.filesDir, FILE_NAME).writeText(arr.toString())
        } catch (_: Exception) {
            // Gagal simpan riwayat bukan alasan app crash.
        }
    }

    fun add(context: Context, item: HistoryItem) {
        val items = load(context).toMutableList()
        items.add(0, item)
        save(context, items)
    }

    fun clear(context: Context) {
        try {
            File(context.filesDir, FILE_NAME).delete()
        } catch (_: Exception) {
        }
    }
}

/**
 * Antrean unduhan (port Kotlin dari Dart DownloadManager):
 * maks 3 unduhan jalan bareng, sisanya antre. Jeda/lanjut memakai
 * Range-append ke file parsial (MEGA selalu mulai ulang dari 0 karena
 * cipher-nya bergantung pada offset byte — dekripsinya datang di slice 3).
 * Antrean yang belum selesai tersimpan di file JSON lokal dan dipulihkan
 * saat app dibuka lagi (status jalan → jeda).
 */
class DownloadManager(private val context: Context) {

    private val engine = DownloadEngine()
    private val pumpExecutor = Executors.newSingleThreadExecutor()
    private val jobExecutor = Executors.newCachedThreadPool()
    private val mainHandler = Handler(Looper.getMainLooper())
    private val cancelFlags = ConcurrentHashMap<String, AtomicBoolean>()
    private val pausing = Collections.newSetFromMap(ConcurrentHashMap<String, Boolean>())
    private val cancelling = Collections.newSetFromMap(ConcurrentHashMap<String, Boolean>())
    private var lastNotify = 0L

    var maxConcurrent: Int = 3
    var connections: Int
        get() = engine.connections
        set(value) { engine.connections = value }

    val jobs = mutableListOf<DownloadJob>()

    /** Jendela jadwal unduhan (v0.6.0, port iOS): di luar jendela, pump tidak memulai job baru. */
    var scheduler: DownloadScheduler = DownloadScheduler()

    /** Path sementara yang masih hidup (dipakai TempCleaner supaya data resume tidak terhapus). */
    fun liveTempPaths(): List<String?> {
        val live = mutableListOf<String?>()
        synchronized(jobs) {
            jobs.filter { it.status != DownloadStatus.COMPLETED }.forEach {
                live.add(it.filePath)
                if (it.filePath != null) live.add(it.filePath + ".enc")
            }
        }
        return live
    }

    /** Dipanggil di thread utama tiap ada perubahan status/progres (dibatasi 250 ms untuk progres). */
    var onJobsChanged: (() -> Unit)? = null

    /** Folder unduhan: penyimpanan eksternal khusus app (tanpa izin storage).
     *  Beda dengan Flutter (folder bersama /FinalLink) — sengaja, supaya tidak
     *  butuh WRITE_EXTERNAL_STORAGE di Android 10+. */
    val downloadDir: File
        get() {
            val dir = File(context.getExternalFilesDir(null), "FinalLink")
            if (!dir.exists()) dir.mkdirs()
            return dir
        }

    private val queueFile: File get() = File(context.filesDir, "mdm_download_queue.json")

    fun load() {
        try {
            val f = queueFile
            if (!f.exists()) return
            val arr = JSONArray(f.readText())
            jobs.clear()
            for (i in 0 until arr.length()) {
                val job = DownloadJob.fromJson(arr.getJSONObject(i))
                if (job.status == DownloadStatus.COMPLETED) continue
                if (job.filePath != null && job.received > 0) {
                    if (!File(job.filePath!!).exists()) job.received = 0
                }
                jobs.add(job)
            }
            notifyChanged()
        } catch (_: Exception) {
            // Antrean rusak bukan alasan app crash — mulai dari antrean kosong.
        }
    }

    private fun save() {
        try {
            val arr = JSONArray()
            jobs.filter { it.status != DownloadStatus.COMPLETED }
                .forEach { arr.put(it.toJson()) }
            queueFile.writeText(arr.toString())
        } catch (_: Exception) {
        }
    }

    private fun notifyChanged() {
        mainHandler.post { onJobsChanged?.invoke() }
    }

    private fun notifyThrottled() {
        val now = System.currentTimeMillis()
        if (now - lastNotify < 250) return
        lastNotify = now
        notifyChanged()
    }

    fun enqueue(
        title: String,
        url: String,
        ext: String = "",
        size: Long = 0,
        platformLabel: String = "",
        quality: String = "",
        isMegaEncrypted: Boolean = false,
        megaNodeId: String? = null,
        megaKeyB64: String? = null
    ): DownloadJob {
        val job = DownloadJob(
            title = title, url = url, ext = ext, size = size,
            platformLabel = platformLabel, quality = quality,
            isMegaEncrypted = isMegaEncrypted, megaNodeId = megaNodeId, megaKeyB64 = megaKeyB64
        )
        synchronized(jobs) { jobs.add(0, job) }
        save()
        notifyChanged()
        pump()
        return job
    }

    /** Antre file MEGA terenkripsi (kunci disimpan base64 standar di antrean). */
    fun enqueueMega(
        title: String,
        downloadUrl: String,
        link: MegaLink,
        ext: String = "",
        platformLabel: String = "MEGA"
    ): DownloadJob = enqueue(
        title = title, url = downloadUrl, ext = ext, platformLabel = platformLabel,
        isMegaEncrypted = true, megaNodeId = link.nodeId,
        megaKeyB64 = android.util.Base64.encodeToString(link.key, android.util.Base64.NO_WRAP)
    )

    fun pause(job: DownloadJob) {
        if (job.status != DownloadStatus.DOWNLOADING) return
        pausing.add(job.id)
        cancelFlags[job.id]?.set(true)
    }

    fun resume(job: DownloadJob) {
        if (job.status != DownloadStatus.PAUSED && job.status != DownloadStatus.FAILED) return
        if (job.isMegaEncrypted) {
            // MEGA: cipher bergantung pada offset — mulai ulang dari 0.
            job.received = 0
            job.filePath = null
        }
        job.error = null
        job.status = DownloadStatus.QUEUED
        save()
        notifyChanged()
        pump()
    }

    fun cancel(job: DownloadJob) {
        if (job.status == DownloadStatus.DOWNLOADING) {
            cancelling.add(job.id)
            cancelFlags[job.id]?.set(true)
            return
        }
        removeJob(job)
    }

    private fun removeJob(job: DownloadJob) {
        synchronized(jobs) { jobs.remove(job) }
        job.filePath?.let { path ->
            runCatching { File(path).delete() }
            runCatching { File("$path.enc").delete() }
        }
        save()
        notifyChanged()
    }

    /** Hapus dari daftar saja, file tetap ada (port iOS manage_download "remove"). */
    fun removeFromList(job: DownloadJob) {
        synchronized(jobs) { jobs.remove(job) }
        save()
        notifyChanged()
    }

    fun clearCompleted() {
        synchronized(jobs) { jobs.removeAll { it.status == DownloadStatus.COMPLETED } }
        save()
        notifyChanged()
    }

    /** Jeda semua unduhan yang sedang berjalan (paritas v1.1.20: Jeda Semua). */
    fun pauseAll() {
        synchronized(jobs) { jobs.filter { it.status == DownloadStatus.DOWNLOADING } }
            .forEach { pause(it) }
    }

    /** Lanjutkan semua yang dijeda + coba lagi semua yang gagal (paritas v1.1.20: Lanjutkan Semua). */
    fun resumeAll() {
        synchronized(jobs) {
            jobs.filter { it.status == DownloadStatus.PAUSED || it.status == DownloadStatus.FAILED }
        }.forEach { resume(it) }
    }

    private fun pump() {
        pumpExecutor.execute {
            if (!scheduler.isWithinWindow()) return@execute // v0.6.0: di luar jadwal, antrean menunggu.
            val running: Int
            val next: DownloadJob?
            synchronized(jobs) {
                running = jobs.count { it.status == DownloadStatus.DOWNLOADING }
                next = jobs.firstOrNull { it.status == DownloadStatus.QUEUED }
            }
            if (running >= maxConcurrent || next == null) return@execute
            jobExecutor.execute { runJob(next) }
        }
    }

    /**
     * Enqueue pasangan video-only + audio-only sebagai satu unduhan gabungan (v0.6.0, port iOS).
     * Kedua job jalan seperti biasa; begitu keduanya selesai, tryMergePair menggabungkan
     * (MediaMuxer) + menghapus part + mencatat satu riwayat.
     */
    fun enqueueMergePair(
        title: String,
        videoUrl: String,
        audioUrl: String,
        platformLabel: String = "",
        quality: String = ""
    ): Pair<DownloadJob, DownloadJob> {
        val groupId = java.util.UUID.randomUUID().toString().replace("-", "")
        val video = DownloadJob(
            title = title, url = videoUrl, ext = "mp4",
            platformLabel = platformLabel, quality = quality,
            mergeGroupId = groupId, mergeRole = "video"
        )
        val audio = DownloadJob(
            title = "$title (audio)", url = audioUrl, ext = "m4a",
            platformLabel = platformLabel, quality = quality,
            mergeGroupId = groupId, mergeRole = "audio"
        )
        synchronized(jobs) { jobs.add(0, audio); jobs.add(0, video) }
        save()
        notifyChanged()
        pump()
        return video to audio
    }

    private fun tryMergePair(finished: DownloadJob) {
        val groupId = finished.mergeGroupId ?: return
        val partner = synchronized(jobs) {
            jobs.firstOrNull { it.mergeGroupId == groupId && it.id != finished.id }
        } ?: return
        if (partner.status != DownloadStatus.COMPLETED) return
        val videoPath = if (finished.mergeRole == "video") finished.filePath else partner.filePath
        val audioPath = if (finished.mergeRole == "audio") finished.filePath else partner.filePath
        val video = if (finished.mergeRole == "video") finished else partner
        val audio = if (finished.mergeRole == "audio") finished else partner
        if (videoPath == null || audioPath == null) return
        if (!File(videoPath).exists() || !File(audioPath).exists()) return
        val output = uniqueTargetPath("${sanitizeName(video.title)}.mp4")
        val (ok, error) = MediaMerger.merge(videoPath, audioPath, output)
        if (!ok) {
            val msg = "Merge gagal: $error"
            finished.error = msg
            finished.status = DownloadStatus.FAILED
            partner.error = msg
            partner.status = DownloadStatus.FAILED
            save()
            notifyChanged()
            return
        }
        runCatching { File(videoPath).delete() }
        runCatching { File(audioPath).delete() }
        synchronized(jobs) { jobs.remove(video); jobs.remove(audio) }
        HistoryStore.add(
            context,
            HistoryItem(video.title, video.url, output, File(output).length(), System.currentTimeMillis(), video.platformLabel)
        )
        save()
        notifyChanged()
    }

    private fun runJob(job: DownloadJob) {
        job.status = DownloadStatus.DOWNLOADING
        job.error = null
        val cancelled = AtomicBoolean(false)
        cancelFlags[job.id] = cancelled
        notifyChanged()

        val startedAt = System.currentTimeMillis()
        var lastReceived = job.received
        var lastAt = startedAt
        fun onProgress(received: Long, total: Long) {
            job.received = received
            // Ukuran dari probe (job.size awal bisa 0) — simpan supaya progress jalan.
            if (total > 0) job.size = total
            val now = System.currentTimeMillis()
            val dt = now - lastAt
            if (dt > 500) {
                job.speedBps = ((received - lastReceived) * 1000 / dt).coerceAtLeast(0)
                lastReceived = received
                lastAt = now
            }
            notifyThrottled()
        }

        try {
            if (job.isMegaEncrypted) {
                // MEGA (slice 3): minta link langsung + nama asli dari API,
                // unduh ciphertext, lalu dekripsi AES-128-CTR ke file final.
                downloadMega(job, { received, t -> onProgress(received, t) }, cancelled)
                completeAndMaybeMerge(job)
                return
            }
            if (job.filePath == null) job.filePath = targetPathFor(job)
            val target = File(job.filePath!!)
            if (job.received > 0 && target.exists()) {
                // Sinkronkan dengan ukuran file di disk (sumber kebenaran
                // setelah app mati mendadak di tengah tulis).
                job.received = target.length()
                if (job.size > 0 && job.received >= job.size) {
                    completeAndMaybeMerge(job)
                    return
                }
            }
            // total dari probe dipakai untuk progress; engine melaporkannya.
            engine.download(job.url, target, { received, t -> onProgress(received, t) }, { cancelled.get() })
            completeAndMaybeMerge(job)
        } catch (e: CancellationException) {
            if (cancelling.remove(job.id)) {
                removeJob(job)
                pump()
                return
            }
            pausing.remove(job.id)
            job.status = if (job.received > 0) DownloadStatus.PAUSED else DownloadStatus.QUEUED
            job.speedBps = 0
        } catch (e: Exception) {
            job.status = DownloadStatus.FAILED
            job.error = e.message ?: e.toString()
            job.speedBps = 0
        } finally {
            cancelFlags.remove(job.id)
            save()
            notifyChanged()
            pump()
        }
    }

    private fun downloadMega(
        job: DownloadJob,
        onProgress: (Long, Long) -> Unit,
        cancelled: AtomicBoolean
    ) {
        val key: ByteArray
        val nodeId: String
        if (!job.megaKeyB64.isNullOrEmpty() && !job.megaNodeId.isNullOrEmpty()) {
            key = android.util.Base64.decode(job.megaKeyB64, android.util.Base64.DEFAULT)
            nodeId = job.megaNodeId
        } else {
            val link = MegaClient.parseLink(java.net.URI(job.url))
                ?: throw IllegalStateException("Link MEGA tidak dikenali (id / kunci hilang).")
            key = link.key
            nodeId = link.nodeId
        }
        val info = MegaClient.fileInfo(MegaLink(nodeId, key))
        job.title = info.name
        job.size = info.size
        if (job.filePath == null) job.filePath = targetPathFor(job)
        val encFile = File(job.filePath + ".enc")
        // Ciphertext boleh multi-koneksi — dekripsi jalan terpisah di file lengkap.
        engine.download(info.downloadUrl, encFile, onProgress) { cancelled.get() }
        MegaClient.decryptFile(encFile, File(job.filePath!!), key)
        runCatching { encFile.delete() }
        job.received = if (info.size > 0) info.size else File(job.filePath!!).length()
    }

    private fun completeAndMaybeMerge(job: DownloadJob) {
        if (job.status != DownloadStatus.DOWNLOADING) return
        markCompleted(job)
        if (job.status == DownloadStatus.COMPLETED) tryMergePair(job)
    }

    private fun markCompleted(job: DownloadJob) {
        job.status = DownloadStatus.COMPLETED
        job.speedBps = 0
        // v0.6.0: verifikasi checksum bila user mengisinya — gagal = job Failed, bukan selesai.
        if (!job.expectedChecksum.isNullOrBlank() && job.filePath != null && File(job.filePath!!).exists()) {
            val ok = runCatching {
                ChecksumVerifier.verify(job.filePath!!, job.checksumAlgorithm, job.expectedChecksum!!)
            }
            if (ok.isFailure) {
                job.status = DownloadStatus.FAILED
                job.error = "Checksum error: ${ok.exceptionOrNull()?.message}"
                return
            }
            if (ok.getOrDefault(false) == false) {
                job.status = DownloadStatus.FAILED
                job.error = "Checksum ${job.checksumAlgorithm} tidak cocok — file mungkin rusak."
                return
            }
        }
        // Bagian merge tidak masuk riwayat sendiri — file gabungannya yang dicatat (tryMergePair).
        if (job.mergeGroupId != null) return
        val size = if (job.size > 0) job.size else job.received
        HistoryStore.add(
            context,
            HistoryItem(job.title, job.url, job.filePath ?: "", size, System.currentTimeMillis(), job.platformLabel)
        )
    }

    private fun targetPathFor(job: DownloadJob): String {
        var name = sanitizeName(job.title)
        if (!name.endsWith(".${job.ext}", ignoreCase = true) && job.ext.isNotEmpty() && job.ext != "bin") {
            name = "$name.${job.ext}"
        }
        return uniqueTargetPath(name)
    }

    private fun uniqueTargetPath(name: String): String {
        val dir = downloadDir
        var target = File(dir, name)
        var n = 1
        while (target.exists()) {
            val stem = name.substringBeforeLast('.', name)
            val ext = if ('.' in name) name.substringAfterLast('.', "") else ""
            target = File(dir, if (ext.isEmpty()) "$stem ($n)" else "$stem ($n).$ext")
            n++
        }
        return target.path
    }

    companion object {
        fun sanitizeName(name: String): String {
            var n = name.replace(Regex("[\\\\/:*?\"<>|]"), "").trim()
            if (n.isEmpty()) n = "file"
            if (n.length > 120) n = n.substring(0, 120)
            return n
        }
    }
}
