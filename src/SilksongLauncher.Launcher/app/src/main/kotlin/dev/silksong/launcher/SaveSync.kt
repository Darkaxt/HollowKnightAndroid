// SaveSync — what moves between the saves on this device and those in the cloud.
//
// The same rules for both games and for Steam and GOG, without Android or a
// network in them. After every transfer the record remembers the cloud's time and
// size of a file and the hash of it here, so that "changed since the last sync" is
// known for each side by itself, and does not depend on clocks:
//
//   only this side changed      -> it may replace the other without a question
//   both changed, or no record  -> the player is asked, one question per slot
//   equal content               -> recorded, nothing moves
//   gone here, still up there   -> never deleted up there without a question
//
// Whatever a transfer replaces is copied into [KeptSaves] first. A save that
// SaveMarks calls marked never goes up by itself, because the PC game awards
// achievements from what a save contains; an unknown one is asked about once.

package dev.silksong.launcher

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException

/** What a file name says. Slot 0 is what the slots share. */
object SaveName {
    private val PRIMARY = Regex("""user([1-4])\.dat""")
    private val OF_SLOT = Regex("""(?:user|.*restoreData)([1-4])(?:[._].*)?""")

    fun slot(name: String): Int = OF_SLOT.matchEntire(name)?.groupValues?.get(1)?.toInt() ?: 0
    fun isPrimary(name: String): Boolean = PRIMARY.matches(name)
    fun isBackup(name: String): Boolean = ".bak" in name
    fun primary(slot: Int): String = "user$slot.dat"
}

/** The questions only the player can answer. */
interface SaveQuestions {
    enum class Side { DEVICE, CLOUD }

    /** Which side of a slot to keep; null for neither. Times in Unix seconds. */
    suspend fun conflict(slot: Int, files: List<String>, deviceTime: Long, cloudTime: Long, synced: Boolean): Side?

    /** Whether tools that make the game easier were ever used in the slot's save; null for "ask me later". */
    suspend fun toolsUsed(slot: Int): Boolean?

    /** Uploading a save that tools were used in. */
    suspend fun uploadMarked(slot: Int): Boolean

    /** A save of an older game version is about to replace one of a newer version on [replaced]. */
    suspend fun olderReplacesNewer(slot: Int, replaced: Side, older: String, newer: String): Boolean

    /** The download before playing did not finish, so the cloud was not looked at. */
    suspend fun uploadUnchecked(slots: List<Int>): Boolean

    /** Deleting files in the cloud that are gone from this device. */
    suspend fun deleteFromCloud(slot: Int, files: List<String>): Boolean
}

class SaveSync(
    private val folder: File,
    private val syncs: (String) -> Boolean,
    private val maximumCloudFiles: Int,
    private val record: SyncRecord,
    private val marks: SaveMarkFile,
    private val kept: KeptSaves,
    private val ask: SaveQuestions,
    private val open: suspend () -> CloudStore,
    private val log: (String) -> Unit,
) {
    enum class Step { SAME, UPLOAD, DOWNLOAD, COMPARE, CONFLICT, GONE_HERE, GONE_THERE }
    enum class Withheld { MARKED, UNKNOWN }

    data class Outcome(
        val downloaded: Int = 0,
        val uploaded: Int = 0,
        val deleted: Int = 0,
        val failed: Int = 0,
        val withheld: Map<Int, Withheld> = emptyMap(),
        /** The player left a question about a conflict open. */
        val cancelled: Boolean = false,
        /** The save folder holds no save or cannot be read, so nothing is known about what the player has. */
        val noSaves: Boolean = false,
    )

    private class Local(val bytes: ByteArray, val hash: String, val time: Long)

    private class Item(val name: String, val local: Local?, val cloud: CloudFile?, var step: Step) {
        val slot = SaveName.slot(name)
        var cloudBytes: ByteArray? = null
    }

    suspend fun download(manual: Boolean): Outcome {
        var complete = false
        try {
            return run(up = false, manual).also { complete = it.failed == 0 && !it.cancelled }
        } finally {
            // The upload after playing has to know that nobody looked at the cloud before.
            if (!complete && !manual) {
                record.unchecked = true
                record.save()
            }
        }
    }

    suspend fun upload(manual: Boolean): Outcome = run(up = true, manual)

    private suspend fun run(up: Boolean, manual: Boolean): Outcome = withContext(Dispatchers.IO) {
        val locals = readFolder()
        val hasSave = locals.keys.any(SaveName::isPrimary)
        if (up && !hasSave) return@withContext Outcome(noSaves = true)

        var store = open()
        try {
            val listing = store.list()
            val cloud = listing.filter { syncs(it.basename) }.associateBy { it.basename }
            val items = (locals.keys + cloud.keys).sorted().map { name ->
                Item(name, locals[name], cloud[name], decide(locals[name]?.hash, cloud[name], record.files[name], hasSave))
            }
            compare(store, items)

            val uploads = mutableSetOf<Item>()
            val downloads = mutableSetOf<Item>()
            val conflicts = mutableSetOf<Item>()
            for (item in items) {
                val bothSides = item.local != null && item.cloud != null
                when (item.step) {
                    Step.CONFLICT -> conflicts += item
                    Step.UPLOAD -> if (up) uploads += item else if (manual && bothSides) conflicts += item
                    Step.DOWNLOAD -> if (!up) downloads += item else if (manual && bothSides) conflicts += item
                    Step.GONE_THERE -> if (up && manual) uploads += item
                    Step.GONE_HERE -> if (!up && manual && !SaveName.isBackup(item.name)) downloads += item
                    else -> Unit
                }
            }

            var asked = false
            var cancelled = false
            val withheld = sortedMapOf<Int, Withheld>()
            val allowed = mutableMapOf<Int, Boolean>()
            suspend fun mayUpload(slot: Int, byHand: Boolean): Boolean = allowed.getOrPut(slot) {
                val save = locals[SaveName.primary(slot)]
                if (slot == 0 || save == null) return@getOrPut slot == 0 || byHand
                var state = marks.state(save.hash)
                if (state == null) {
                    asked = true
                    val used = ask.toolsUsed(slot)
                    if (used == null) {
                        withheld[slot] = Withheld.UNKNOWN
                        return@getOrPut false
                    }
                    state = if (used) SaveMarkFile.MARKED else SaveMarkFile.CLEAN
                    marks.add(save.hash, state)
                }
                if (state == SaveMarkFile.CLEAN) return@getOrPut true
                if (byHand) asked = true
                val go = byHand && ask.uploadMarked(slot)
                if (!go) withheld[slot] = Withheld.MARKED
                go
            }

            // A slot that must not go up by itself is not worth a question about a conflict either.
            if (up && !manual) {
                for (slot in (uploads + conflicts).map { it.slot }.distinct()) {
                    if (!mayUpload(slot, byHand = false)) {
                        uploads.removeAll { it.slot == slot }
                        conflicts.removeAll { it.slot == slot }
                    }
                }
                uploads.removeAll { marks.state(it.local!!.hash) == SaveMarkFile.MARKED }
            }

            val decided = mutableSetOf<Int>()
            for ((slot, files) in conflicts.groupBy { it.slot }.toSortedMap()) {
                asked = true
                decided += slot
                val side = ask.conflict(
                    slot, files.map { it.name },
                    files.maxOf { it.local!!.time }, files.maxOf { it.cloud!!.timestampUnix },
                    synced = files.any { it.name in record.files },
                )
                uploads.removeAll { it.slot == slot }
                val differing = items.filter {
                    it.slot == slot && it.local != null && it.cloud != null && it.step != Step.SAME
                }
                when (side) {
                    SaveQuestions.Side.DEVICE -> {
                        downloads.removeAll { it.slot == slot }
                        uploads += differing + items.filter { it.slot == slot && it.cloud == null && it.step == Step.UPLOAD }
                    }
                    SaveQuestions.Side.CLOUD -> downloads += differing
                    null -> {
                        downloads.removeAll { it.slot == slot }
                        cancelled = true
                    }
                }
            }
            // The player's own choice to upload counts as by hand, also when a conflict before playing led to it.
            for (slot in uploads.map { it.slot }.distinct()) {
                if (!mayUpload(slot, byHand = manual || slot in decided)) uploads.removeAll { it.slot == slot }
            }

            var refused = false
            if (up && !manual && record.unchecked && uploads.isNotEmpty()) {
                asked = true
                if (!ask.uploadUnchecked(uploads.map { it.slot }.distinct().sorted())) {
                    uploads.clear()
                    refused = true
                }
            }

            // Everything that is about to be replaced or written is fetched before anything changes.
            var failed = fetch(store, (uploads + downloads).filter { it.cloud != null && it.cloudBytes == null })
                .onEach { uploads -= it; downloads -= it }.size

            for ((list, replaced) in listOf(uploads to SaveQuestions.Side.CLOUD, downloads to SaveQuestions.Side.DEVICE)) {
                for (item in list.filter { SaveName.isPrimary(it.name) && it.slot !in decided }) {
                    val here = item.local?.bytes?.let(SaveVersion::of) ?: continue
                    val there = item.cloudBytes?.let(SaveVersion::of) ?: continue
                    val (older, newer) = if (replaced == SaveQuestions.Side.CLOUD) here to there else there to here
                    if (SaveVersion.compare(older, newer) >= 0) continue
                    asked = true
                    if (!ask.olderReplacesNewer(item.slot, replaced, older, newer)) list.removeAll { it.slot == item.slot }
                }
            }

            // Room in the cloud goes to the saves themselves before their copies.
            var room = maximumCloudFiles - listing.size
            for (item in uploads.filter { it.cloud == null }.sortedBy { !SaveName.isPrimary(it.name) }) {
                if (room-- <= 0) {
                    uploads -= item
                    log("  cloud is full: ${item.name} stays on this device only")
                }
            }

            // Questions can stay open for long: the cloud is looked at again before it is changed.
            if (asked && (uploads.isNotEmpty() || downloads.isNotEmpty())) {
                store.close()
                store = open()
                val now = store.list().associateBy { it.path }
                for (item in uploads + downloads) {
                    val was = item.cloud
                    val same = if (was != null) now[was.path] == was else now.values.none { it.basename == item.name }
                    if (!same || !unchangedHere(item)) {
                        log("  ${item.name} changed in the meantime; left alone")
                        uploads -= item; downloads -= item
                        failed++
                    }
                }
            }

            var got = 0
            for ((slot, files) in downloads.groupBy { it.slot }) {
                kept.add(slot, SaveQuestions.Side.DEVICE, files.filter { it.local != null }.associate { it.name to it.local!!.bytes })
                for (item in files) {
                    if (writeHere(item)) got++ else failed++
                }
                record.save()
            }

            val sent = send(store, uploads)
            failed += uploads.size - sent

            val deleted = if (up) offerDeletions(store, items, manual) else 0

            if (failed == 0 && !cancelled && !refused) record.unchecked = false
            record.save()
            log("Cloud saves: $got down, $sent up, $deleted deleted, $failed failed, withheld $withheld")
            Outcome(got, sent, deleted, failed, withheld, cancelled)
        } finally {
            runCatching { store.close() }
        }
    }

    private fun readFolder(): Map<String, Local> {
        if (!folder.exists()) return emptyMap()
        val files = folder.listFiles() ?: throw IOException("the save folder cannot be read")
        return files.filter { it.isFile && syncs(it.name) }.associate {
            val bytes = it.readBytes()
            it.name to Local(bytes, SaveMarkFile.hash(bytes), it.lastModified() / 1000L)
        }
    }

    private fun unchangedHere(item: Item): Boolean {
        val file = File(folder, item.name)
        return if (item.local == null) !file.exists()
        else file.isFile && SaveMarkFile.hash(file.readBytes()) == item.local.hash
    }

    /** Settles the files whose times alone cannot say whether the two sides differ. */
    private suspend fun compare(store: CloudStore, items: List<Item>) {
        val open = items.filter { it.step == Step.COMPARE }
        fetch(store, open)
        for (item in open) {
            val bytes = item.cloudBytes ?: throw IOException("${item.name} could not be read from the cloud")
            if (bytes.contentEquals(item.local!!.bytes)) {
                item.step = Step.SAME
                remember(item.name, item.cloud!!, item.local.hash)
            } else item.step = Step.CONFLICT
        }
        if (open.isNotEmpty()) record.save()
    }

    /** Downloads into the items, and returns those that could not be read. */
    private suspend fun fetch(store: CloudStore, items: List<Item>): List<Item> = several(items) { item ->
        val bytes = store.download(item.cloud!!)
        // A save is never empty. Taken for one, it would replace a real save.
        if (bytes.isEmpty()) throw IOException("the cloud sent an empty file")
        item.cloudBytes = bytes
    }

    /** Runs [work] for a few items at a time and returns the items it failed for. */
    private suspend fun several(items: Collection<Item>, work: suspend (Item) -> Unit): List<Item> = coroutineScope {
        val gate = Semaphore(PARALLEL)
        items.map { item ->
            async {
                gate.withPermit {
                    try {
                        work(item)
                        null
                    } catch (e: IOException) {
                        if (CloudAccount.isSignInLost(e)) throw e
                        item.also { log("  ${item.name}: FAILED: ${e.message ?: e.javaClass.simpleName}") }
                    } catch (e: RuntimeException) {
                        if (e is kotlinx.coroutines.CancellationException || CloudAccount.isSignInLost(e)) throw e
                        item.also { log("  ${item.name}: FAILED: ${e.message ?: e.javaClass.simpleName}") }
                    }
                }
            }
        }.awaitAll().filterNotNull()
    }

    private fun writeHere(item: Item): Boolean = try {
        val bytes = item.cloudBytes!!
        folder.mkdirs()
        val target = File(folder, item.name)
        val part = File(folder, ".${item.name}.part")
        part.writeBytes(bytes)
        replaceFile(part, target)
        target.setLastModified(item.cloud!!.timestampUnix * 1000L)
        val hash = SaveMarkFile.hash(bytes)
        // What was sent up marked comes back marked, however often it was played on elsewhere.
        val before = record.files[item.name]?.localHash
        if (before != null && marks.state(hash) == null) marks.state(before)?.let { marks.add(hash, it) }
        remember(item.name, item.cloud, hash)
        log("  down ${item.name}: ${bytes.size} bytes")
        true
    } catch (e: IOException) {
        log("  ${item.name}: FAILED: ${e.message}")
        false
    }

    private suspend fun send(store: CloudStore, uploads: Set<Item>): Int {
        if (uploads.isEmpty()) return 0
        for ((slot, files) in uploads.groupBy { it.slot }) {
            kept.add(slot, SaveQuestions.Side.CLOUD, files.filter { it.cloudBytes != null }.associate { it.name to it.cloudBytes!! })
        }
        val failed = several(uploads) { item ->
            store.upload(item.cloud?.path ?: store.pathFor(item.name), item.local!!.bytes, item.local.time)
        }.toSet()
        // The cloud's own listing says what arrived, and with which time. Steam has accepted uploads that it
        // then did not keep, and it leaves the time alone when it already holds the same content.
        val after = store.list().associateBy { it.basename }
        var sent = 0
        for (item in uploads - failed) {
            val now = after[item.name]
            if (now == null) {
                log("  ${item.name}: FAILED: not in the cloud after the upload")
                continue
            }
            remember(item.name, now, item.local!!.hash)
            log("  up ${item.name}: ${item.local.bytes.size} bytes")
            sent++
        }
        record.save()
        return sent
    }

    /**
     * Files the last sync knew on both sides, unchanged in the cloud, gone here.
     * After playing only a cleared slot is asked about; the backups that the game
     * drops all the time wait for an upload by hand.
     */
    private suspend fun offerDeletions(store: CloudStore, items: List<Item>, manual: Boolean): Int {
        val gone = items.filter {
            it.step == Step.GONE_HERE && (manual || SaveName.isPrimary(it.name)) &&
                record.declined[it.name] != it.cloud!!.timestampUnix
        }
        var deleted = 0
        for ((slot, files) in gone.groupBy { it.slot }.toSortedMap()) {
            if (!ask.deleteFromCloud(slot, files.map { it.name })) {
                for (item in files) record.declined[item.name] = item.cloud!!.timestampUnix
                continue
            }
            val now = store.list().associateBy { it.path }
            val same = files.filter { now[it.cloud!!.path] == it.cloud && !File(folder, it.name).exists() }
            val safe = same - fetch(store, same).toSet()
            if (safe.isEmpty()) continue
            kept.add(slot, SaveQuestions.Side.CLOUD, safe.associate { it.name to it.cloudBytes!! })
            val failed = several(safe) { store.delete(it.cloud!!) }.toSet()
            for (item in safe - failed) {
                record.files -= item.name
                record.declined -= item.name
                log("  deleted ${item.name} from the cloud")
                deleted++
            }
        }
        return deleted
    }

    private fun remember(name: String, cloud: CloudFile, hash: String) {
        record.files[name] = SyncRecord.Synced(cloud.timestampUnix, cloud.size, hash)
        record.declined -= name
    }

    companion object {
        // Transfers wait for the network, not for bandwidth: every file is its own round trips. Four at a
        // time stays well below what Steam lets one account have pending.
        private const val PARALLEL = 4

        internal fun decide(local: String?, cloud: CloudFile?, known: SyncRecord.Synced?, hasSave: Boolean): Step {
            val changedHere = local != known?.localHash
            val changedThere = known == null || cloud == null ||
                cloud.timestampUnix != known.cloudTime || cloud.size != known.cloudSize
            return when {
                local != null && cloud != null -> when {
                    !changedHere && !changedThere -> Step.SAME
                    known == null || (changedHere && changedThere) -> Step.COMPARE
                    changedHere -> Step.UPLOAD
                    else -> Step.DOWNLOAD
                }
                local != null -> if (changedHere) Step.UPLOAD else Step.GONE_THERE
                // Without any save here this is a new or emptied device: everything comes down.
                cloud != null -> if (changedThere || !hasSave) Step.DOWNLOAD else Step.GONE_HERE
                else -> Step.SAME
            }
        }
    }
}
