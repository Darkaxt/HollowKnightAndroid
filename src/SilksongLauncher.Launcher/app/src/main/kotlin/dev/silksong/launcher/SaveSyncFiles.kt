// The files SaveSync keeps: the record of the last sync, the marks it shares with
// the game, and the copies of what a transfer replaced.

package dev.silksong.launcher

import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption
import java.security.MessageDigest
import java.util.Base64
import java.util.concurrent.ConcurrentHashMap
import javax.crypto.Cipher
import javax.crypto.spec.SecretKeySpec

/** Puts [part] in the place of [file], which a crash leaves either old or new. */
internal fun replaceFile(part: File, file: File) {
    Files.move(part.toPath(), file.toPath(), StandardCopyOption.REPLACE_EXISTING, StandardCopyOption.ATOMIC_MOVE)
}

private fun writeWhole(file: File, bytes: ByteArray) {
    val parent = file.parentFile!!
    if (!parent.isDirectory && !parent.mkdirs()) throw IOException("could not create ${parent.name}")
    val part = File(parent, file.name + ".part")
    part.writeBytes(bytes)
    replaceFile(part, file)
}

/** What was equal on both sides after the last sync, for one game and one account. */
class SyncRecord(private val file: File) {
    data class Synced(val cloudTime: Long, val cloudSize: Long, val localHash: String)

    val files = mutableMapOf<String, Synced>()

    /** Cloud files the player did not want deleted, with the time they had then. */
    val declined = mutableMapOf<String, Long>()

    /** The download before the last start was skipped or did not finish. */
    var unchecked = file.absolutePath in notChecked

    init {
        // One that cannot be read is no record: everything is asked again, and nothing is replaced silently.
        try {
            if (file.isFile) {
                val json = JSONObject(file.readText())
                val all = json.getJSONObject("files")
                for (name in all.keys()) {
                    val one = all.getJSONObject(name)
                    files[name] = Synced(one.getLong("cloudTime"), one.getLong("cloudSize"), one.getString("localHash"))
                }
                val no = json.getJSONObject("declined")
                for (name in no.keys()) declined[name] = no.getLong(name)
                unchecked = unchecked || json.getBoolean("unchecked")
            }
        } catch (_: JSONException) {
            files.clear(); declined.clear(); unchecked = true
        }
    }

    fun save() {
        val all = JSONObject()
        for ((name, one) in files) {
            all.put(name, JSONObject().put("cloudTime", one.cloudTime).put("cloudSize", one.cloudSize).put("localHash", one.localHash))
        }
        val no = JSONObject()
        for ((name, time) in declined) no.put(name, time)
        writeWhole(file, JSONObject().put("files", all).put("declined", no).put("unchecked", unchecked).toString().toByteArray())
        if (!unchecked) notChecked -= file.absolutePath
    }

    companion object {
        /** Records whose game started without a look at the cloud, which holds also when the file cannot say so. */
        private val notChecked: MutableSet<String> = ConcurrentHashMap.newKeySet()

        /** The upload after the next session has to ask, whatever happens to the record in [file]. */
        fun notChecked(file: File, log: (String) -> Unit) {
            notChecked += file.absolutePath
            try {
                SyncRecord(file).save()
            } catch (e: IOException) {
                log("Could not write down that the cloud was not checked: ${e.message}")
            }
        }
    }
}

/** The game's own list of clean and marked saves (SaveMarks.cs), one "hash state" per line. */
class SaveMarkFile(private val file: File) {
    /** Null for a save without a line, and for no save. */
    fun state(hash: String?): String? {
        if (hash == null || !file.isFile) return null
        var found: String? = null
        file.forEachLine { line ->
            if (line.length > 65 && line[64] == ' ' && line.substring(0, 64) == hash) {
                val state = line.substring(65).trim()
                if (state == CLEAN || state == MARKED) found = state
            }
        }
        return found
    }

    fun add(hash: String, state: String) {
        file.parentFile?.mkdirs()
        // On a line of its own, also after one that was cut short.
        file.appendText("\n$hash $state\n")
    }

    companion object {
        const val CLEAN = "clean"
        const val MARKED = "marked"
        const val FOLDER = "dualsouls-save-marks"

        fun hash(bytes: ByteArray): String =
            MessageDigest.getInstance("SHA-256").digest(bytes).joinToString("") { "%02x".format(it) }
    }
}

/** Copies of the saves that a transfer replaced or deleted: the last five per slot and side. */
class KeptSaves(private val root: File, private val now: () -> Long = System::currentTimeMillis) {
    data class Copy(val slot: Int, val side: SaveQuestions.Side, val time: Long, val folder: File) {
        /** By the name each has in the save folder. */
        val files: Map<String, File> get() = SaveName.filesIn(folder)
    }

    /** [spare] is one to leave when the oldest make room, because it is being read back. */
    fun add(slot: Int, side: SaveQuestions.Side, files: Map<String, ByteArray>, spare: Copy? = null) {
        if (files.isEmpty()) return
        val shelf = File(root, "$slot-${side.name}")
        var time = now()
        while (File(shelf, time.toString()).exists()) time++
        val part = File(shelf, "$time.part")
        if (!part.mkdirs()) throw IOException("could not keep a copy of the replaced saves")
        for ((name, bytes) in files) writeWhole(File(part, name), bytes)
        if (!part.renameTo(File(shelf, time.toString()))) throw IOException("could not keep a copy of the replaced saves")
        prune(shelf, spare)
    }

    private fun prune(shelf: File, spare: Copy? = null) {
        copies(shelf).drop(KEPT).filter { it.folder != spare?.folder }.forEach { it.folder.deleteRecursively() }
    }

    /** Newest first. */
    fun all(): List<Copy> = root.listFiles().orEmpty().flatMap(::copies).sortedByDescending { it.time }

    private fun copies(shelf: File): List<Copy> {
        val (slot, side) = shelf.name.split('-', limit = 2).takeIf { it.size == 2 } ?: return emptyList()
        val of = SaveQuestions.Side.entries.find { it.name == side } ?: return emptyList()
        return shelf.listFiles().orEmpty().mapNotNull { folder ->
            folder.name.toLongOrNull()?.let { Copy(slot.toIntOrNull() ?: return@mapNotNull null, of, it, folder) }
        }.sortedByDescending { it.time }
    }

    /** A transfer has the save folder; the restore can be tried again when it is done. */
    class Busy : IOException("cloud saves are being transferred")

    /** Puts a copy back into the save folder, after keeping what it replaces. */
    fun restore(copy: Copy, saves: File) {
        val lock = SaveLocks.of(saves)
        if (!lock.tryLock()) throw Busy()
        try {
            putBack(copy, saves)
        } finally {
            lock.unlock()
        }
    }

    private fun putBack(copy: Copy, saves: File) {
        val files = copy.files.mapValues { it.value.readBytes() }
        if (files.isEmpty()) throw IOException("the copy is gone")
        val replaced = files.keys.associateWith { File(saves, it) }.filterValues { it.isFile }.mapValues { it.value.readBytes() }
        add(copy.slot, SaveQuestions.Side.DEVICE, replaced, spare = copy)
        for ((name, bytes) in files) writeWhole(File(saves, name), bytes)
        // Only now can the copy itself be dropped as the oldest.
        prune(copy.folder.parentFile!!)
    }

    private companion object {
        const val KEPT = 5
    }
}

/**
 * The game version inside a save.
 *
 * Both games write the same thing: a .NET binary string holding base64 of AES-encrypted JSON,
 * with the player data's "version" near its start. The key is in every copy of the games.
 */
object SaveVersion {
    private const val KEY = "UKu52ePUBwetZ9wNX88o54dnfKRu0T1l"
    private val VERSION = Regex(""""version"\s*:\s*"([0-9]+(?:\.[0-9]+)*)"""")

    /** Null for anything that is not a save the game would read. */
    fun of(save: ByteArray): String? = runCatching {
        val isText = { b: Byte -> b.toInt().toChar().let { it.isLetterOrDigit() && b > 0 || it == '+' || it == '/' || it == '=' } }
        val end = save.indexOfLast(isText) + 1
        // The string's length sits right in front of it and can look like text itself, so the text is cut to whole groups.
        var start = end
        while (start > 0 && isText(save[start - 1])) start--
        val text = save.copyOfRange(end - (end - start) / 4 * 4, end)
        val cipher = Cipher.getInstance("AES/ECB/PKCS5Padding")
        cipher.init(Cipher.DECRYPT_MODE, SecretKeySpec(KEY.toByteArray(), "AES"))
        VERSION.find(String(cipher.doFinal(Base64.getDecoder().decode(text)), Charsets.UTF_8))?.groupValues?.get(1)
    }.getOrNull()

    fun compare(a: String, b: String): Int {
        val x = a.split('.').map { it.toLongOrNull() ?: 0 }
        val y = b.split('.').map { it.toLongOrNull() ?: 0 }
        for (i in 0 until maxOf(x.size, y.size)) {
            val c = (x.getOrElse(i) { 0 }).compareTo(y.getOrElse(i) { 0 })
            if (c != 0) return c
        }
        return 0
    }
}
