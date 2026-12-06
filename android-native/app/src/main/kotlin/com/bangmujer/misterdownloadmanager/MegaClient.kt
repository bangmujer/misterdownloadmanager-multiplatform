package com.bangmujer.misterdownloadmanager

import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.net.HttpURLConnection
import java.net.URI
import java.net.URL

/** Link file publik MEGA: node id + kunci 32 byte. */
data class MegaLink(val nodeId: String, val key: ByteArray)

/** Info file MEGA: nama asli (dari atribut terenkripsi), ukuran, link unduhan langsung. */
data class MegaFileInfo(val name: String, val size: Long, val downloadUrl: String)

/** Satu file di dalam folder publik MEGA. */
data class MegaFolderNode(
    val handle: String,
    val name: String,
    val path: String,
    val size: Long,
    val aesKey: ByteArray,
    val nonce: ByteArray,
    val rootHandle: String
) {
    /** Kunci 32 byte bentuk merged (supaya jalur dekripsi biasa bisa dipakai). */
    val mergedKey: ByteArray
        get() {
            val unmerged = ByteArray(32)
            aesKey.copyInto(unmerged, 0)
            nonce.copyInto(unmerged, 16)
            return MegaCrypto.mergeKey(unmerged)
        }
}

/**
 * Klien MEGA (port Kotlin dari Mdm.Core MegaClient): API publik
 * g.api.mega.co.nz, tanpa akun. File: POST {"a":"g","g":1,"ssl":2,"p":node}
 * → link unduhan sementara + atribut terenkripsi (nama asli).
 * Folder: POST {"a":"f","c":1,"r":1} lalu buka share-key (ECB) + atribut (CBC).
 */
object MegaClient {
    private const val API_HOST = "g.api.mega.co.nz"

    fun parseLink(uri: URI): MegaLink? {
        val frag = uri.fragment ?: return null
        var id: String? = null
        var keyStr: String? = null
        if (frag.startsWith("!")) {
            val parts = frag.substring(1).split("!")
            if (parts.size >= 2) {
                id = parts[0]
                keyStr = parts[1]
            }
        } else {
            val segs = uri.path.split("/").filter { it.isNotEmpty() }
            if (segs.size >= 2 && segs[0] == "file") {
                id = segs[1]
                keyStr = frag
            }
        }
        if (id == null || keyStr.isNullOrEmpty()) return null
        return try {
            val key = MegaCrypto.base64UrlDecode(keyStr)
            if (key.size != 32) null else MegaLink(id, key)
        } catch (_: Exception) {
            null
        }
    }

    fun parseFolderLink(uri: URI): Pair<String, ByteArray>? {
        val segs = uri.path.split("/").filter { it.isNotEmpty() }
        if (segs.size < 2 || segs[0] != "folder") return null
        val frag = uri.fragment ?: return null
        if (frag.isEmpty()) return null
        return try {
            val key = MegaCrypto.base64UrlDecode(frag)
            if (key.size != 16) null else Pair(segs[1], key)
        } catch (_: Exception) {
            null
        }
    }

    private fun postJson(url: String, body: String): String {
        val conn = URL(url).openConnection() as HttpURLConnection
        conn.requestMethod = "POST"
        conn.connectTimeout = 30_000
        conn.readTimeout = 30_000
        conn.doOutput = true
        conn.setRequestProperty("Content-Type", "application/json")
        conn.outputStream.use { it.write(body.toByteArray(Charsets.UTF_8)) }
        val code = conn.responseCode
        val stream = if (code in 200..299) conn.inputStream else conn.errorStream
        return stream.bufferedReader(Charsets.UTF_8).use { it.readText() }
    }

    /** Minta link unduhan sementara + atribut terenkripsi, lalu buka namanya. */
    fun fileInfo(link: MegaLink): MegaFileInfo {
        val body = """[{"a":"g","g":1,"ssl":2,"p":"${link.nodeId}"}]"""
        val text = postJson("https://$API_HOST/cs?id=0", body)
        val root = JSONObject(text)
        if (root.has("e")) throw IllegalStateException("MEGA error ${root.get("e")}")
        val dl = root.optString("g", "")
        if (dl.isEmpty()) throw IllegalStateException("MEGA tidak memberi link unduhan (link mati / privat?)")
        val size = root.optLong("s", 0)
        var name = "mega-file"
        val at = root.optString("at", "")
        if (at.isNotEmpty()) {
            try {
                val unmerged = MegaCrypto.unmergeKey(link.key)
                name = MegaCrypto.decryptAttrs(at, unmerged.copyOfRange(0, 16)) ?: name
            } catch (_: Exception) {
            }
        }
        return MegaFileInfo(name, size, dl)
    }

    /** Dekripsi file yang sudah diunduh (.enc) ke bentuk akhirnya. */
    fun decryptFile(encrypted: File, output: File, key32: ByteArray, onProgress: ((Long) -> Unit)? = null) =
        MegaCrypto.decryptFile(encrypted, output, key32, onProgress)

    private fun nodeKeyCandidates(
        keyField: String,
        shareKeys: Map<String, ByteArray>,
        orderedHandles: List<String>
    ): List<ByteArray> {
        val out = ArrayList<ByteArray>()
        val seen = HashSet<String>()
        fun add(k: ByteArray) {
            val s = k.joinToString(",")
            if (seen.add(s)) out.add(k)
        }
        val entries = ArrayList<Pair<String, String>>()
        for (part in keyField.split("/")) {
            val kv = part.split(":")
            if (kv.size == 2) entries.add(Pair(kv[0], kv[1]))
        }
        for ((h, b64) in entries) {
            val share = shareKeys[h] ?: continue
            try {
                val decoded = MegaCrypto.base64UrlDecode(b64)
                if (decoded.size != 16 && decoded.size != 32) continue
                add(MegaCrypto.ecbDecrypt(share, decoded))
            } catch (_: Exception) {
            }
        }
        for ((_, b64) in entries) {
            try {
                val decoded = MegaCrypto.base64UrlDecode(b64)
                if (decoded.size != 16 && decoded.size != 32) continue
                for (h in orderedHandles) {
                    val share = shareKeys[h] ?: continue
                    try {
                        add(MegaCrypto.ecbDecrypt(share, decoded))
                    } catch (_: Exception) {
                    }
                }
            } catch (_: Exception) {
            }
        }
        return out
    }

    private fun tryNodeName(
        keyField: String, attr: String, shareKeys: Map<String, ByteArray>,
        orderedHandles: List<String>, wantBytes: Int
    ): String? {
        for (plain in nodeKeyCandidates(keyField, shareKeys, orderedHandles)) {
            if (plain.size != wantBytes) continue
            val name = MegaCrypto.decryptAttrs(attr, plain)
            if (name != null) return name
        }
        return null
    }

    private fun tryFileKey(
        keyField: String, attr: String, shareKeys: Map<String, ByteArray>,
        orderedHandles: List<String>
    ): Triple<ByteArray, ByteArray, String>? {
        for (plain in nodeKeyCandidates(keyField, shareKeys, orderedHandles)) {
            if (plain.size != 32) continue
            val unmerged = MegaCrypto.unmergeKey(plain)
            val aesKey = unmerged.copyOfRange(0, 16)
            val name = MegaCrypto.decryptAttrs(attr, aesKey)
            if (name != null) return Triple(aesKey, unmerged.copyOfRange(16, 24), name)
        }
        return null
    }

    /** Daftar file di folder publik MEGA (POST {"a":"f","c":1,"r":1}). */
    fun folderFiles(handle: String, rootKey: ByteArray): List<MegaFolderNode> {
        val id = System.currentTimeMillis() % 1_000_000_000
        val text = postJson("https://$API_HOST/cs?id=$id&n=$handle", """[{"a":"f","c":1,"r":1}]""")
        val list = JSONArray(text)
        if (list.length() == 0) throw IllegalStateException("MEGA tidak memberi daftar folder.")
        val first = list.get(0)
        if (first is Number) throw IllegalStateException("MEGA menolak (kode $first).")
        val obj = first as JSONObject
        val rawNodes = ArrayList<JSONObject>()
        val fArr = obj.optJSONArray("f")
        if (fArr != null) {
            for (i in 0 until fArr.length()) {
                val m = fArr.optJSONObject(i) ?: continue
                rawNodes.add(m)
            }
        }
        val shareKeys = HashMap<String, ByteArray>()
        shareKeys[handle] = rootKey
        val okArr = obj.optJSONArray("ok")
        if (okArr != null) {
            for (i in 0 until okArr.length()) {
                val m = okArr.optJSONObject(i) ?: continue
                val h = m.optString("h", "")
                val k = m.optString("k", "")
                if (h.isEmpty() || k.isEmpty()) continue
                try {
                    val decoded = MegaCrypto.base64UrlDecode(k)
                    if (decoded.size != 16) continue
                    shareKeys[h] = MegaCrypto.ecbDecrypt(rootKey, decoded)
                } catch (_: Exception) {
                }
            }
        }
        for (m in rawNodes) {
            val h = m.optString("h", "")
            val sk = m.optString("sk", "")
            if (h.isEmpty() || sk.isEmpty()) continue
            try {
                val decoded = MegaCrypto.base64UrlDecode(sk)
                if (decoded.size != 16) continue
                shareKeys[h] = MegaCrypto.ecbDecrypt(rootKey, decoded)
            } catch (_: Exception) {
            }
        }
        val orderedHandles = shareKeys.keys.sorted().toMutableList()
        orderedHandles.remove(handle)
        orderedHandles.add(0, handle)
        val rawList = rawNodes.filter { it.has("h") && it.has("t") && it.has("a") }
        val parentOf = HashMap<String, String?>()
        for (m in rawList) parentOf[m.getString("h")] = if (m.has("p")) m.optString("p") else null
        val folderNames = HashMap<String, String>()
        for (m in rawList) {
            if (m.optInt("t", -1) != 1) continue
            val keyField = m.optString("k", "")
            if (keyField.isEmpty()) continue
            val name = tryNodeName(keyField, m.getString("a"), shareKeys, orderedHandles, 16)
            if (name != null) folderNames[m.getString("h")] = name
        }
        val files = ArrayList<MegaFolderNode>()
        for (m in rawList) {
            if (m.optInt("t", -1) != 0) continue
            val keyField = m.optString("k", "")
            if (keyField.isEmpty()) continue
            val found = tryFileKey(keyField, m.getString("a"), shareKeys, orderedHandles) ?: continue
            val (aesKey, nonce, name) = found
            val parts = ArrayList<String>()
            parts.add(name)
            var p = parentOf[m.getString("h")]
            var guard = 0
            while (p != null && folderNames.containsKey(p) && guard < 20) {
                parts.add(0, folderNames[p]!!)
                p = parentOf[p]
                guard++
            }
            files.add(
                MegaFolderNode(
                    m.getString("h"), name, parts.joinToString("/"),
                    m.optLong("s", 0), aesKey, nonce, handle
                )
            )
        }
        files.sortBy { it.path.lowercase() }
        return files
    }

    /** Link unduhan langsung untuk satu file di folder publik. */
    fun folderFileUrl(node: MegaFolderNode): String {
        val id = System.currentTimeMillis() % 1_000_000_000
        val body = """[{"a":"g","g":1,"ssl":2,"n":"${node.handle}"}]"""
        val text = postJson("https://$API_HOST/cs?id=$id&n=${node.rootHandle}", body)
        val list = JSONArray(text)
        if (list.length() == 0) throw IllegalStateException("MEGA tidak memberi link unduhan.")
        val first = list.get(0)
        if (first is Number) throw IllegalStateException("MEGA menolak (kode $first).")
        val dl = (first as JSONObject).optString("g", "")
        if (dl.isEmpty()) throw IllegalStateException("MEGA tidak memberi link unduhan.")
        return dl
    }
}
