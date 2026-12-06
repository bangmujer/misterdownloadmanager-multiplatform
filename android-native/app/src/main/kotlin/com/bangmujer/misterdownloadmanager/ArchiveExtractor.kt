package com.bangmujer.misterdownloadmanager

import java.io.File
import java.io.FileInputStream
import java.io.FileOutputStream
import java.util.zip.GZIPInputStream
import java.util.zip.ZipFile

/**
 * Ekstrak arsip ke subfolder senama (port iOS: ZIP extraction; padanan C# ArchiveExtractor).
 * ZIP pakai java.util.zip; TAR dibaca manual (header 512 byte, ukuran oktal, prefix ustar).
 * Semua path tujuan divalidasi tetap di dalam folder tujuan (anti zip-slip).
 */
object ArchiveExtractor {
    fun isArchive(fileName: String): Boolean {
        val lower = fileName.lowercase()
        return lower.endsWith(".zip") || lower.endsWith(".tar") || lower.endsWith(".tar.gz")
            || lower.endsWith(".tgz") || lower.endsWith(".tar.bz2")
    }

    fun extract(archivePath: String, destDir: String): List<String> {
        File(destDir).mkdirs()
        val lower = archivePath.lowercase()
        return when {
            lower.endsWith(".zip") -> extractZip(archivePath, destDir)
            lower.endsWith(".tar") || lower.endsWith(".tar.gz") || lower.endsWith(".tgz") -> extractTar(archivePath, destDir)
            lower.endsWith(".tar.bz2") -> throw IllegalStateException("TAR.BZ2 belum didukung — pakai ZIP atau TAR.GZ.")
            else -> throw IllegalStateException("Format arsip tidak dikenal: ${File(archivePath).name}")
        }
    }

    private fun extractZip(archivePath: String, destDir: String): List<String> {
        val out = mutableListOf<String>()
        ZipFile(File(archivePath)).use { zip ->
            val entries = zip.entries()
            while (entries.hasMoreElements()) {
                val entry = entries.nextElement()
                if (entry.isDirectory) continue
                val target = File(safeJoin(destDir, entry.name))
                target.parentFile?.mkdirs()
                zip.getInputStream(entry).use { input ->
                    FileOutputStream(target).use { output -> input.copyTo(output) }
                }
                out.add(target.path)
            }
        }
        return out
    }

    private fun extractTar(archivePath: String, destDir: String): List<String> {
        val out = mutableListOf<String>()
        val raw = FileInputStream(File(archivePath))
        val stream = if (archivePath.lowercase().endsWith(".gz") || archivePath.lowercase().endsWith(".tgz")) {
            GZIPInputStream(raw)
        } else {
            raw
        }
        stream.use { input ->
            val header = ByteArray(512)
            while (readFull(input, header) == 512) {
                if (header[0] == 0.toByte()) break
                var name = readString(header, 0, 100)
                val prefix = readString(header, 345, 155)
                if (prefix.isNotEmpty()) name = "$prefix/$name"
                val size = parseOctal(header, 124, 12)
                val type = header[156].toInt().toChar()
                val isDir = type == '5' || name.endsWith('/')
                if (!isDir && size >= 0 && name.isNotEmpty()) {
                    val target = File(safeJoin(destDir, name))
                    target.parentFile?.mkdirs()
                    FileOutputStream(target).use { output -> copyExact(input, output, size) }
                    out.add(target.path)
                } else {
                    skipExact(input, size)
                }
                val pad = (512 - (size % 512)) % 512
                skipExact(input, pad)
            }
        }
        return out
    }

    private fun readFull(input: java.io.InputStream, buf: ByteArray): Int {
        var read = 0
        while (read < buf.size) {
            val n = input.read(buf, read, buf.size - read)
            if (n == -1) break
            read += n
        }
        return read
    }

    private fun copyExact(input: java.io.InputStream, output: java.io.OutputStream, size: Long) {
        val buf = ByteArray(8192)
        var remaining = size
        while (remaining > 0) {
            val n = input.read(buf, 0, minOf(buf.size.toLong(), remaining).toInt())
            if (n == -1) throw IllegalStateException("Arsip TAR terpotong.")
            output.write(buf, 0, n)
            remaining -= n
        }
    }

    private fun skipExact(input: java.io.InputStream, size: Long) {
        val buf = ByteArray(8192)
        var remaining = size
        while (remaining > 0) {
            val n = input.read(buf, 0, minOf(buf.size.toLong(), remaining).toInt())
            if (n == -1) throw IllegalStateException("Arsip TAR terpotong.")
            remaining -= n
        }
    }

    private fun readString(buf: ByteArray, offset: Int, length: Int): String {
        var end = offset
        while (end < offset + length && buf[end] != 0.toByte()) end++
        return String(buf, offset, end - offset, Charsets.UTF_8)
    }

    private fun parseOctal(buf: ByteArray, offset: Int, length: Int): Long {
        val text = readString(buf, offset, length).trim()
        if (text.isEmpty()) return 0
        return text.toLong(8)
    }

    private fun safeJoin(destDir: String, entry: String): String {
        val clean = entry.replace('\\', '/').trimStart('/')
        val root = File(destDir).canonicalFile
        val full = File(root, clean).canonicalFile
        if (!full.path.startsWith(root.path + File.separator) && full != root) {
            throw IllegalStateException("Entri arsip keluar dari folder tujuan: $entry")
        }
        return full.path
    }
}
