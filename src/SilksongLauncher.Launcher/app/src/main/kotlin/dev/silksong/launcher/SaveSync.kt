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
// achievements from what a save contains; an unknown one is asked about once. The
// same holds for what the slots share, by its own mark and not by that of a slot.
//
// The cloud and the folder can both change while a transfer waits, for an answer or
// for the network. So both are looked at again right before anything is replaced or
// deleted, and what arrived is read back before the record calls it equal. Within
// this app [SaveLocks] keeps everything else away from the folder meanwhile.

package dev.silksong.launcher

import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.async
import kotlinx.coroutines.awaitAll
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.sync.Semaphore
import kotlinx.coroutines.sync.withLock
import kotlinx.coroutines.sync.withPermit
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import java.util.concurrent.ConcurrentHashMap

/** What a file name says. Slot 0 is what the slots share. */
object SaveName {
    private val PRIMARY = Regex("""user([1-4])\.dat""")
    private val OF_SLOT = Regex("""(?:user([1-4])[._]|Restore_Points([1-4])/).*""")
    private const val RESTORE_POINTS = "Restore_Points"
    const val SHARED = "shared.dat"

    fun slot(name: String): Int =
        OF_SLOT.matchEntire(name)?.groupValues?.drop(1)?.first { it.isNotEmpty() }?.toInt() ?: 0
    /** A numbered save, which says that the player has something here. */
    fun isPrimary(name: String): Boolean = PRIMARY.matches(name)
    /** A copy the game keeps of a slot, which it drops again by itself. */
    fun isCopy(name: String): Boolean = slot(name) != 0 && !isPrimary(name)
    /** The file whose mark counts for the slot. */
    fun main(slot: Int): String = if (slot == 0) SHARED else "user$slot.dat"
    fun isMain(name: String): Boolean = name == main(slot(name))

    /** One of Silksong's restore points, which have a folder for each slot. */
    fun isRestorePoint(name: String): Boolean = name.startsWith(RESTORE_POINTS)

    /** The files of a save folder by the names they have here and in the cloud, restore points with their folder. */
    fun filesIn(folder: File): Map<String, File> {
        fun list(some: File) = some.listFiles() ?: throw IOException("the save folder cannot be read")
        val (folders, files) = list(folder).partition { it.isDirectory }
        return files.associateBy { it.name } + folders.filter { isRestorePoint(it.name) }
            .flatMap { below -> list(below).filter { it.isFile }.map { "${below.name}/${it.name}" to it } }
    }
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

    /** The download before playing was skipped or did not finish, so the cloud was not looked at. */
    suspend fun uploadUnchecked(slots: List<Int>): Boolean

    /** Deleting files in the cloud that are gone from this device. */
    suspend fun deleteFromCloud(slot: Int, files: List<String>): Boolean
}

/** One at a time in a save folder: a transfer, a restored copy, or the start of the game. */
object SaveLocks {
    private val locks = ConcurrentHashMap<String, Mutex>()

    fun of(folder: File): Mutex = locks.getOrPut(folder.canonicalPath) { Mutex() }
    fun isBusy(folder: File): Boolean = of(folder).isLocked
}

class SaveSync(
    private val folder: File,
    private val syncs: (String) -> Boolean,
    private val maximumCloudFiles: Int,
    private val recordFile: File,
    private val marks: SaveMarkFile,
    private val kept: KeptSaves,
    private val ask: SaveQuestions,
    private val open: suspend () -> CloudStore,
    private val log: (String) -> Unit,
) {
    enum class Step { SAME, UPLOAD, DOWNLOAD, COMPARE, CONFLICT, GONE_HERE, GONE_THERE }

    /** Why something of a slot stayed here. The save itself comes before the game's copies of it. */
    enum class Withheld { MARKED, UNKNOWN, FULL, MARKED_COPY, UNKNOWN_COPY, FULL_COPY }

    data class Outcome(
        val downloaded: Int = 0,
        val uploaded: Int = 0,
        val deleted: Int = 0,
        val failed: Int = 0,
        val withheld: Map<Int, Withheld> = emptyMap(),
        /** The player left a question about a conflict open. */
        val cancelled: Boolean = false,
        /** The save folder holds nothing this upload may send, so nothing is known about what the player has. */
        val noSaves: Boolean = false,
        /** A download found no save files in the cloud. */
        val cloudEmpty: Boolean = false,
        /** Saves whose state on this device the cloud does not have, where no other field says so. The game's copies do not count. */
        val notUploaded: Int = 0,
    )

    private class Local(val bytes: ByteArray, val hash: String, val time: Long)

    private class Item(val name: String, val local: Local?, val cloud: CloudFile?, var step: Step) {
        val slot = SaveName.slot(name)
        val onBothSides get() = local != null && cloud != null
        var cloudBytes: ByteArray? = null
    }

    suspend fun download(manual: Boolean): Outcome = alone {
        // Until this ends well nobody has looked at the cloud, and the upload after playing has to know that.
        if (!manual) SyncRecord.notChecked(recordFile, log)
        Transfer(SyncRecord(recordFile), up = false, manual).run()
    }

    suspend fun upload(manual: Boolean): Outcome = alone { Transfer(SyncRecord(recordFile), up = true, manual).run() }

    private suspend fun alone(work: suspend () -> Outcome): Outcome = withContext(Dispatchers.IO) {
        SaveLocks.of(folder).withLock { work() }
    }

    /** One look at both sides, the questions it raises, and then what moves. */
    private inner class Transfer(private val record: SyncRecord, private val up: Boolean, private val manual: Boolean) {
        private lateinit var store: CloudStore
        private lateinit var locals: Map<String, Local>
        private lateinit var items: List<Item>
        private var cloudFiles = 0

        private val uploads = mutableSetOf<Item>()
        private val downloads = mutableSetOf<Item>()
        private val conflicts = mutableSetOf<Item>()

        /** What was transferred or failed, so that it is counted there and not as left behind. */
        private val handled = mutableSetOf<Item>()

        /** Slots whose conflict the player settled. */
        private val decided = mutableSetOf<Int>()
        private val withheld = sortedMapOf<Int, Withheld>()
        private var asked = false
        private var cancelled = false

        /** What the player kept from going up because the cloud was not looked at before playing. */
        private val refused = mutableSetOf<Item>()

        /** An upload by hand of what the slots share, from a device without a save. It says nothing about the slots. */
        private var sharedOnly = false
        private var failed = 0

        suspend fun run(): Outcome {
            locals = readFolder()
            if (up && locals.keys.none(SaveName::isPrimary)) {
                locals = locals.filterKeys { manual && it == SaveName.SHARED }
                if (locals.isEmpty()) return Outcome(noSaves = true)
                sharedOnly = true
            }
            store = open()
            try {
                look()
                sort()
                // A slot that must not go up by itself is not worth a question about a conflict either.
                if (up && !manual) withhold(byHand = { false }, uploads, conflicts)
                settleConflicts()
                // The player's own choice to upload counts as by hand, also when a conflict before playing led to it.
                withhold(byHand = { manual || it in decided }, uploads)
                askAboutUnchecked()
                fetchWhatIsReplaced()
                askAboutVersions()
                lookAgain()
                makeRoom()
                handled += uploads + downloads

                val got = receive()
                val sent = send()
                val deleted = if (up) offerDeletions() else 0
                if (failed == 0 && !cancelled && refused.isEmpty() && !sharedOnly) record.unchecked = false
                record.save()
                val waiting = notUploaded()
                log("Cloud saves: $got down, $sent up, $deleted deleted, $failed failed, $waiting not uploaded, withheld $withheld")
                return Outcome(
                    got, sent, deleted, failed, withheld, cancelled,
                    cloudEmpty = !up && items.none { it.cloud != null },
                    notUploaded = waiting,
                )
            } finally {
                runCatching { store.close() }
            }
        }

        private fun notUploaded(): Int = items.count {
            // A download only leaves out a newer save of the cloud when the player kept the one here.
            val differs = it.step == Step.UPLOAD || it.step == Step.GONE_THERE || (!up && it.step == Step.DOWNLOAD)
            // A refused save counts by itself: its conflict can be settled, or only a copy of its slot withheld.
            it.local != null && !SaveName.isCopy(it.name) &&
                (it in refused || differs && it !in handled && it !in conflicts && it.slot !in withheld)
        }

        private fun leave(item: Item, why: String) {
            handled += item
            log("  ${item.name} $why; left alone")
            uploads -= item
            downloads -= item
            failed++
        }

        // ── what there is ─────────────────────────────────────────────────

        private suspend fun look() {
            val listing = store.list()
            cloudFiles = listing.size
            log("${store.label} holds $cloudFiles files: " + listing.sortedBy { it.basename }.joinToString(limit = 40) {
                it.basename + " ${it.size} bytes" + if (syncs(it.basename)) "" else " (not synced)"
            })
            val cloud = listing.filter { syncs(it.basename) }.associateBy { it.basename }
            val hasSave = locals.keys.any(SaveName::isPrimary)
            items = (locals.keys + cloud.keys).sorted().map { name ->
                Item(name, locals[name], cloud[name], decide(locals[name]?.hash, cloud[name], record.files[name], hasSave))
            }
            // What a time alone cannot settle, and what is about to be replaced on the word of one.
            val unsure = items.filter { it.step == Step.COMPARE }
            val replaced = items.filter { (up || manual) && it.step == Step.UPLOAD && it.cloud != null }
            fetch(unsure + replaced)
            for (item in unsure) {
                if (item.cloudBytes == null) throw IOException("${item.name} could not be read from the cloud")
                compare(item)
            }
            for (item in replaced) if (item.cloudBytes != null && !isAsRecorded(item)) compare(item)
            record.save()
        }

        private fun compare(item: Item) {
            if (item.cloudBytes.contentEquals(item.local!!.bytes)) {
                item.step = Step.SAME
                remember(item.name, item.cloud!!, item.local.hash)
            } else item.step = Step.CONFLICT
        }

        /** Whether the cloud still holds what was equal on both sides, and not only its time and size. */
        private fun isAsRecorded(item: Item): Boolean =
            SaveMarkFile.hash(item.cloudBytes!!) == record.files[item.name]?.localHash

        private fun sort() {
            for (item in items) when (item.step) {
                Step.CONFLICT -> conflicts += item
                Step.UPLOAD -> if (up) uploads += item else if (manual && item.onBothSides) conflicts += item
                Step.DOWNLOAD -> if (!up) downloads += item else if (manual && item.onBothSides) conflicts += item
                Step.GONE_THERE -> if (up && manual) uploads += item
                Step.GONE_HERE -> if (!up && manual && !SaveName.isCopy(item.name)) downloads += item
                else -> Unit
            }
        }

        // ── the questions ─────────────────────────────────────────────────

        /**
         * Takes out of [lists] what tools were used in, each file by its own mark: the game's copies of a
         * slot can be from another run than the save itself. Without the save its copies stay here too.
         * What the slots share is judged like a save of its own.
         */
        private suspend fun withhold(byHand: (Int) -> Boolean, vararg lists: MutableSet<Item>) {
            val outgoing = lists.flatMap { it }.groupBy { it.slot }.toSortedMap()
            for ((slot, files) in outgoing) {
                fun drop(some: List<Item>, save: Withheld, copy: Withheld) {
                    if (some.isEmpty()) return
                    val all = some.any { SaveName.isMain(it.name) }
                    lists.forEach { list -> list.removeAll(if (all) files.toSet() else some.toSet()) }
                    note(slot, if (all) save else copy)
                }
                // Settling the conflict brought the slot's copies back in, so they are judged afresh.
                if (slot in decided) withheld -= slot
                if (!byHand(slot) && SaveName.main(slot) !in locals) {
                    lists.forEach { it.removeAll(files.toSet()) }
                    continue
                }
                // Restore points beside a save that tools were used in are most likely of the same game. The other
                // way round nothing follows: a clean save can have replaced the one they were taken from.
                if (marks.state(locals[SaveName.main(slot)]?.hash) == SaveMarkFile.MARKED) {
                    files.filter { SaveName.isRestorePoint(it.name) && marks.state(it.local!!.hash) == null }
                        .forEach { marks.add(it.local!!.hash, SaveMarkFile.MARKED) }
                }
                val unknown = files.filter { marks.state(it.local!!.hash) == null }
                if (unknown.isNotEmpty()) {
                    asked = true
                    val used = ask.toolsUsed(slot)
                    if (used == null) drop(unknown, Withheld.UNKNOWN, Withheld.UNKNOWN_COPY)
                    else for (item in unknown) marks.add(item.local!!.hash, if (used) SaveMarkFile.MARKED else SaveMarkFile.CLEAN)
                }
                val marked = files.filter { item -> lists.any { item in it } && marks.state(item.local!!.hash) == SaveMarkFile.MARKED }
                if (marked.isEmpty()) continue
                if (byHand(slot)) {
                    asked = true
                    if (ask.uploadMarked(slot)) continue
                }
                drop(marked, Withheld.MARKED, Withheld.MARKED_COPY)
            }
        }

        private fun note(slot: Int, why: Withheld) {
            withheld[slot] = minOf(why, withheld[slot] ?: why)
        }

        private suspend fun settleConflicts() {
            for ((slot, files) in conflicts.groupBy { it.slot }.toSortedMap()) {
                asked = true
                decided += slot
                val side = ask.conflict(
                    slot, files.map { it.name },
                    files.maxOf { it.local!!.time }, files.maxOf { it.cloud!!.timestampUnix },
                    synced = files.any { it.name in record.files },
                )
                uploads.removeAll { it.slot == slot }
                val differing = items.filter { it.slot == slot && it.onBothSides && it.step != Step.SAME }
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
        }

        private suspend fun askAboutUnchecked() {
            if (!up || manual || !record.unchecked || uploads.isEmpty()) return
            asked = true
            if (ask.uploadUnchecked(uploads.map { it.slot }.distinct().sorted())) return
            refused += uploads
            uploads.clear()
        }

        private suspend fun askAboutVersions() {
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
        }

        // ── right before anything changes ─────────────────────────────────

        /** Everything that is about to be replaced or written, before anything changes. */
        private suspend fun fetchWhatIsReplaced() {
            for (item in fetch((uploads + downloads).filter { it.cloud != null && it.cloudBytes == null })) {
                handled += item
                uploads -= item
                downloads -= item
                failed++
            }
            for (item in uploads.filter { it.cloud != null && it.step == Step.UPLOAD && it.slot !in decided }) {
                if (!isAsRecorded(item)) leave(item, "is not what the last sync left in the cloud")
            }
        }

        private suspend fun lookAgain() {
            if (uploads.isEmpty() && downloads.isEmpty()) return
            // Questions can stay open for longer than a sign-in lasts.
            if (asked) {
                store.close()
                store = open()
            }
            val listing = store.list()
            cloudFiles = listing.size
            for (item in uploads + downloads) {
                if (!isAsSeen(item, listing) || !unchangedHere(item)) leave(item, "changed in the meantime")
            }
        }

        /** Whether the cloud has of [item] what it had when the player or the record decided about it. */
        private fun isAsSeen(item: Item, listing: List<CloudFile>): Boolean =
            if (item.cloud != null) item.cloud in listing else listing.none { it.basename == item.name }

        /**
         * The last thing before a file in the cloud is written or deleted: other files went before it, which
         * takes long enough for another device to change this one. Neither store can be asked to do both at once.
         */
        private fun checkCloud(item: Item) {
            if (!isAsSeen(item, store.list())) throw IOException("changed in the cloud in the meantime")
        }

        /** Room in the cloud goes to the saves themselves, then to what they share, then to the game's copies. */
        private fun makeRoom() {
            var room = maximumCloudFiles - cloudFiles
            for (item in uploads.filter { it.cloud == null }.sortedWith(compareBy({ SaveName.isCopy(it.name) }, { it.slot == 0 }))) {
                if (room-- > 0) continue
                uploads -= item
                note(item.slot, if (SaveName.isCopy(item.name)) Withheld.FULL_COPY else Withheld.FULL)
                log("  cloud is full: ${item.name} stays on this device only")
            }
        }

        private fun unchangedHere(item: Item): Boolean {
            val file = File(folder, item.name)
            return if (item.local == null) !file.exists()
            else file.isFile && SaveMarkFile.hash(file.readBytes()) == item.local.hash
        }

        // ── the transfers ─────────────────────────────────────────────────

        private fun receive(): Int {
            var got = 0
            for ((slot, files) in downloads.groupBy { it.slot }) {
                // What is kept has to be what is replaced, so the folder is read once more for each slot.
                if (!files.all(::unchangedHere)) {
                    files.forEach { leave(it, "or another file of its slot changed on this device") }
                    continue
                }
                kept.add(slot, SaveQuestions.Side.DEVICE, files.filter { it.local != null }.associate { it.name to it.local!!.bytes })
                for (item in files) if (writeHere(item)) got++ else failed++
                record.save()
            }
            return got
        }

        private fun writeHere(item: Item): Boolean = try {
            val bytes = item.cloudBytes!!
            val target = File(folder, item.name)
            target.parentFile!!.mkdirs()
            val part = File(target.parentFile, ".${target.name}.part")
            part.writeBytes(bytes)
            // A slot whose last upload was marked stays marked, however often it was played on elsewhere. That it
            // was clean says nothing about what comes down now: this may be another game in the same slot.
            val hash = SaveMarkFile.hash(bytes)
            if (wasMarked(item)) marks.add(hash, SaveMarkFile.MARKED)
            if (!unchangedHere(item)) throw IOException("changed on this device in the meantime")
            replaceFile(part, target)
            target.setLastModified(item.cloud!!.timestampUnix * 1000L)
            remember(item.name, item.cloud, hash)
            log("  down ${item.name}: ${bytes.size} bytes")
            true
        } catch (e: IOException) {
            log("  ${item.name}: FAILED: ${e.message}")
            false
        }

        private fun wasMarked(item: Item): Boolean =
            listOf(item.name, SaveName.main(item.slot)).any { name ->
                record.files[name]?.let { marks.state(it.localHash) } == SaveMarkFile.MARKED
            }

        private suspend fun send(): Int {
            if (uploads.isEmpty()) return 0
            for ((slot, files) in uploads.groupBy { it.slot }) {
                kept.add(slot, SaveQuestions.Side.CLOUD, files.filter { it.cloudBytes != null }.associate { it.name to it.cloudBytes!! })
            }
            val sent = uploads - several(uploads) { item ->
                checkCloud(item)
                store.upload(item.cloud?.path ?: store.pathFor(item.name), item.local!!.bytes, item.local.time)
            }.toSet()
            // The cloud's own listing says what arrived, and with which time. Steam has accepted uploads that it
            // then did not keep, and it leaves the time alone when it already holds the same content. What it
            // lists can also be from another device by now, so it is read back before it counts as equal.
            val after = store.list().associateBy { it.basename }
            val confirmed = sent - several(sent) { item ->
                val now = after[item.name] ?: throw IOException("not in the cloud after the upload")
                if (!store.download(now).contentEquals(item.local!!.bytes)) throw IOException("the cloud holds something else after the upload")
            }.toSet()
            for (item in confirmed) {
                remember(item.name, after.getValue(item.name), item.local!!.hash)
                log("  up ${item.name}: ${item.local.bytes.size} bytes")
            }
            record.save()
            failed += uploads.size - confirmed.size
            return confirmed.size
        }

        /**
         * Files the last sync knew on both sides, unchanged in the cloud, gone here.
         * After playing only a cleared slot is asked about, with the copies that went with it;
         * those the game drops by itself while a slot is played wait for an upload by hand.
         */
        private suspend fun offerDeletions(): Int {
            val cleared = items.filter { it.step == Step.GONE_HERE && SaveName.isPrimary(it.name) }.map { it.name }
            val gone = items.filter {
                it.step == Step.GONE_HERE && (manual || SaveName.main(it.slot) in cleared) &&
                    record.declined[it.name] != it.cloud!!.timestampUnix
            }
            var deleted = 0
            for ((slot, files) in gone.groupBy { it.slot }.toSortedMap()) {
                if (!ask.deleteFromCloud(slot, files.map { it.name })) {
                    for (item in files) record.declined[item.name] = item.cloud!!.timestampUnix
                    continue
                }
                val listing = store.list()
                val same = files.filter { isAsSeen(it, listing) && isGoneHere(it) }
                val safe = (same - fetch(same).toSet()).filter(::isAsRecorded)
                if (safe.isNotEmpty()) kept.add(slot, SaveQuestions.Side.CLOUD, safe.associate { it.name to it.cloudBytes!! })
                val done = safe - several(safe) {
                    if (!isGoneHere(it)) throw IOException("the save folder changed in the meantime")
                    checkCloud(it)
                    store.delete(it.cloud!!)
                }.toSet()
                for (item in done) {
                    record.files -= item.name
                    record.declined -= item.name
                    log("  deleted ${item.name} from the cloud")
                }
                deleted += done.size
                failed += files.size - done.size
            }
            return deleted
        }

        /** Gone from a folder that can be read and holds a save; anywhere else a missing file says nothing. */
        private fun isGoneHere(item: Item): Boolean {
            val names = try { SaveName.filesIn(folder).keys } catch (_: IOException) { return false }
            return item.name !in names && names.any(SaveName::isPrimary)
        }

        private fun remember(name: String, cloud: CloudFile, hash: String) {
            record.files[name] = SyncRecord.Synced(cloud.timestampUnix, cloud.size, hash)
            record.declined -= name
        }

        /** Downloads into the items, and returns those that could not be read. */
        private suspend fun fetch(items: List<Item>): List<Item> = several(items) { item ->
            val bytes = store.download(item.cloud!!)
            // A save is never empty. Taken for one, it would replace a real save.
            if (bytes.isEmpty()) throw IOException("the cloud sent an empty file")
            item.cloudBytes = bytes
        }
    }

    private fun readFolder(): Map<String, Local> {
        if (!folder.exists()) return emptyMap()
        return SaveName.filesIn(folder).filterKeys(syncs).mapValues { (_, file) ->
            val bytes = file.readBytes()
            Local(bytes, SaveMarkFile.hash(bytes), file.lastModified() / 1000L)
        }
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
