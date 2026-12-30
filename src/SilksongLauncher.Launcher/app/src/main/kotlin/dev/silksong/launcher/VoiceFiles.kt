// VoiceFiles — what is installed in <files>/voices, and how it gets there.
//
//   recordings.bundle          the mod's recordings
//   added-0001-<name>.bundle   recordings the player added. The game loads them
//                              after the main file in the order of their names,
//                              and the last one wins, so the newest has the
//                              highest number
//   extras/*.bundle            the main mod's credits and menu video
//   extras/*.png               its pictures, under the names they have in the mod
//   extras/pictures.txt        says that they were looked for. Extras without it are
//                              from before the launcher knew the pictures
//   settings.txt               see VoiceSettings; never removed with the recordings
//
// While an import runs (see VoiceImport):
//
//   incoming.part              the player's file, still being copied
//   incoming, incoming.txt     the whole copy, and what is known about it
//   working/                   unpacked and converted parts
//
// While something is still to be downloaded (see VoiceSetup):
//
//   download-<what>.part       what has arrived so far
//   download.txt               what goes on by itself after the app was closed

package dev.silksong.launcher

import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING

class VoiceFiles(val dir: File) {

    enum class Kind { RECORDINGS, ADDED, MENU }

    /** One thing the player can see and remove. [name] is empty except for added recordings. */
    class Item(val kind: Kind, val name: String, internal val files: List<File>) {
        val bytes: Long = files.sumOf { it.length() }
    }

    val part = File(dir, "incoming.part")
    val incoming = File(dir, "incoming")
    val working = File(dir, "working")
    private val note = File(dir, "incoming.txt")
    private val wishes = File(dir, "download.txt")
    private val recordings = File(dir, "recordings.bundle")
    private val menu = File(dir, "extras")

    fun installed(): List<Item> = buildList {
        if (recordings.isFile) add(Item(Kind.RECORDINGS, "", listOf(recordings)))
        for (file in added()) add(Item(Kind.ADDED, nameOf(file), listOf(file)))
        val extras = bundles(menu)
        if (extras.isNotEmpty()) add(Item(Kind.MENU, "", extras + pictures()))
    }

    /** Whether there is anything the voices could play. The menu's extras are not. */
    val hasRecordings: Boolean get() = bundles(dir).isNotEmpty()

    /** The mod's own recordings, or a full set the player gave instead. */
    val hasMain: Boolean get() = recordings.isFile

    /** The credits, the video and the pictures. */
    val hasMenu: Boolean get() = bundles(menu).isNotEmpty() && pictureNote() == TAKEN

    /** There without the pictures, which an earlier version left out: they are fetched without being asked for. */
    val menuIsOld: Boolean get() = bundles(menu).isNotEmpty() && pictureNote() == null

    /** The player stopped that. From now on only the switch asks for them. */
    fun leaveMenuOld() {
        if (menuIsOld) File(menu, PICTURE_NOTE).writeText(DECLINED)
    }

    private fun pictureNote(): String? = File(menu, PICTURE_NOTE).takeIf { it.isFile }?.readText()

    private fun pictures(): List<File> =
        menu.listFiles().orEmpty().filter { it.isFile && it.name.endsWith(".png") }.sortedBy { it.name }

    fun remove(items: List<Item>) {
        for (file in items.flatMap { it.files }) {
            if (!file.delete() && file.exists()) throw IOException("cannot delete ${file.name}")
        }
        if (bundles(menu).isEmpty()) menu.deleteRecursively()
        // Removed on purpose: it comes back with the switch and not by itself.
        items.forEach { forget(it.kind) }
        if (!hasRecordings) forget(Kind.MENU)
    }

    // ── a download ─────────────────────────────────────────────────────────

    fun partial(kind: Kind) = File(dir, "download-${key(kind)}.part")

    fun wants(kind: Kind): Boolean = key(kind) in wishes()

    fun want(kind: Kind) = saveWishes(wishes() + key(kind))

    /** What has arrived stays for the next time it is wanted. */
    fun forgetWish(kind: Kind) {
        if (wants(kind)) saveWishes(wishes() - key(kind))
    }

    fun forget(kind: Kind) {
        forgetWish(kind)
        partial(kind).delete()
    }

    /** The download is whole and checked: from here on it is an import like any other. */
    fun acceptDownload(kind: Kind) = accept(partial(kind), Incoming("", kind))

    /** Takes back [acceptDownload], when the import failed for a reason that is not the file. */
    fun returnDownload() {
        val kind = accepted().what
        if (kind != null && incoming.isFile) move(incoming, partial(kind))
    }

    private fun key(kind: Kind) = kind.name.lowercase()

    private fun wishes(): Set<String> = if (wishes.isFile) wishes.readLines().filter { it.isNotBlank() }.toSet() else emptySet()

    private fun saveWishes(now: Set<String>) {
        if (now.isEmpty()) {
            wishes.delete()
            return
        }
        dir.mkdirs()
        wishes.writeText(now.joinToString("\n", postfix = "\n"))
    }

    // ── an import ──────────────────────────────────────────────────────────

    /**
     * What has to survive the app being closed between the copy and the end of
     * the import. [what] was downloaded; null for the player's own file.
     */
    class Incoming(val name: String, val what: Kind? = null)

    /** The copy is whole: from here on the import can start again by itself. */
    fun accept(what: Incoming) = accept(part, what)

    private fun accept(whole: File, what: Incoming) {
        note.writeText("name=${what.name.filter { it >= ' ' }}\nwhat=${what.what?.let(::key).orEmpty()}\n")
        move(whole, incoming)
    }

    fun accepted(): Incoming {
        val lines = if (note.isFile) note.readLines() else emptyList()
        fun value(key: String) = lines.firstOrNull { it.startsWith("$key=") }?.substringAfter('=')
        return Incoming(value("name").orEmpty(), Kind.entries.firstOrNull { key(it) == value("what") })
    }

    fun discardIncoming() {
        part.delete()
        incoming.delete()
        note.delete()
        working.deleteRecursively()
    }

    /**
     * Puts what the converter made of one file in place and says what it was;
     * nothing when none of it is ours. The converter names a bundle after what
     * is in it: "recordings", "lines", "credits", "video", or "bundle" for
     * anything else; "picture-<name>.png" is a picture of the main mod.
     */
    fun install(converted: List<File>, name: String): Set<Kind> {
        fun of(kind: String) = converted.filter { it.name.startsWith("$kind-") }
        val done = sortedSetOf<Kind>()
        // Another mod can have a menu video too; ours comes with the credits.
        if (of("credits").isNotEmpty()) {
            installMenu(of("credits") + of("video"), of("picture"))
            done += Kind.MENU
        }
        for (lines in of("lines").sortedBy { it.name }) {
            installAdded(lines, name)
            done += Kind.ADDED
        }
        of("recordings").maxByOrNull { it.length() }?.let {
            move(it, recordings)
            done += Kind.RECORDINGS
        }
        // The player's own file can bring what was still to be downloaded.
        for (kind in done) forget(kind)
        return done
    }

    private fun installAdded(bundle: File, name: String) {
        val same = added().filter { it.length() == bundle.length() && sameContent(it, bundle) }
        val number = (added().mapNotNull { NUMBERED.matchEntire(it.name)?.groupValues?.get(1)?.toIntOrNull() }.maxOrNull() ?: 0) + 1
        val shown = name.substringBeforeLast('.').replace(UNSAFE, " ").trim().take(LONGEST_NAME).trim()
        move(bundle, File(dir, "added-%04d-%s.bundle".format(java.util.Locale.ROOT, number, shown.ifEmpty { "recordings" })))
        // Chosen again, it is the newest and wins again; it is not there twice.
        same.forEach { it.delete() }
    }

    private fun installMenu(bundles: List<File>, pictures: List<File>) {
        val next = File(working, "extras")
        val old = File(working, "extras-old")
        next.mkdirs()
        for (bundle in bundles) move(bundle, File(next, "${bundle.parentFile?.name}-${bundle.name}.bundle"))
        for (picture in pictures) {
            val name = PICTURE.matchEntire(picture.name)?.groupValues?.get(1) ?: continue
            move(picture, File(next, name))
        }
        File(next, PICTURE_NOTE).writeText(TAKEN)
        if (menu.exists()) move(menu, old)
        try {
            move(next, menu)
        } catch (e: IOException) {
            if (old.exists()) move(old, menu)
            throw e
        }
    }

    private fun added(): List<File> = bundles(dir).filter { it != recordings }

    private fun bundles(folder: File): List<File> =
        folder.listFiles().orEmpty().filter { it.isFile && it.name.endsWith(".bundle") }.sortedBy { it.name }

    // A file put here by hand is shown under its own name.
    private fun nameOf(file: File): String =
        NUMBERED.matchEntire(file.name)?.groupValues?.get(2) ?: file.name.removeSuffix(".bundle")

    private fun sameContent(a: File, b: File): Boolean = a.inputStream().buffered().use { one ->
        b.inputStream().buffered().use { two ->
            var same = true
            while (same) {
                val byte = one.read()
                same = byte == two.read()
                if (byte < 0) break
            }
            same
        }
    }

    private fun move(from: File, to: File) {
        if (from.isDirectory) Files.move(from.toPath(), to.toPath())
        else Files.move(from.toPath(), to.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
    }

    private companion object {
        const val LONGEST_NAME = 60
        const val PICTURE_NOTE = "pictures.txt"
        const val TAKEN = "taken"
        const val DECLINED = "declined"
        val PICTURE = Regex("""picture-([A-Za-z0-9_]+\.png)""")
        val NUMBERED = Regex("""added-(\d{4,})-(.*)\.bundle""")
        val UNSAFE = Regex("""[^\p{L}\p{N} ._()+-]+""")
    }
}
