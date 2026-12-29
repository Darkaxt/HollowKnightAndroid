// Achievements — what goes from the game's record to the player's Steam account.
//
// The same rules for both games, without Android or a network in them:
//
//   only what the game wrote down as earned in play, in a clean save, for this account
//   only names in the schema that was read from the account
//   only added: the value just read OR the new bits, with the checksum of that very read
//   read back afterwards: a bit that was set before and is not any more stops the sending
//
// Steam keeps the achievements of a game as bits in a few of its stats, 32 to a stat. How they are read and
// stored through JavaSteam follows GamePort (GPL-3.0, https://github.com/gameport-project/gameport-app,
// commit 23edf96), here and in SteamAchievements.kt.

package dev.silksong.launcher

import java.io.Closeable
import java.io.File
import java.io.IOException

/** Where an achievement sits: a bit of a stat. [name] as Steam writes it. */
data class AchievementPlace(val name: String, val stat: Int, val bit: Int)

/**
 * What one question to Steam gave. [values] holds the stats with achievements that Steam listed, and [timed] those it
 * has unlock times for. [session] is the source that asked; [crc] is of use only there.
 */
class AccountStats(val session: Any, val crc: Int, places: List<AchievementPlace>, val values: Map<Int, Int>, private val timed: Set<Int>) {
    private val byName = places.associateBy { it.name.lowercase() }
    val total get() = byName.size
    val unlocked: List<String> = places.filter(::has).map { it.name }

    /** Null for a name the game's schema does not have. */
    fun place(name: String): AchievementPlace? = byName[name.lowercase()]

    fun has(place: AchievementPlace): Boolean = ((values[place.stat] ?: 0) ushr place.bit) and 1 == 1

    /** The stats that change when [wanted] are added. */
    fun with(wanted: List<AchievementPlace>): Map<Int, Int> {
        val changed = mutableMapOf<Int, Int>()
        for (one in wanted) if (!has(one)) {
            changed[one.stat] = (changed[one.stat] ?: values[one.stat] ?: 0) or (1 shl one.bit)
        }
        return changed
    }

    /** Whether a bit of [before] is not set any more. */
    fun lost(before: Map<Int, Int>): Boolean = before.any { (stat, value) -> value and (values[stat] ?: 0) != value }

    /** Why nothing may be written on the word of this read, or null. [seen] is what an earlier one showed. */
    fun doubt(seen: Set<String>): String? = when {
        byName.isEmpty() -> "Steam named no achievements for the game"
        unlocked.isEmpty() && (seen.isNotEmpty() || timed.isNotEmpty()) -> "Steam showed no achievements for an account that has some"
        // A stat Steam leaves out counts as empty, and would be written as if it were.
        (timed + seen.mapNotNull { place(it)?.stat }).any { it !in values } -> "Steam left out a part of the achievements"
        else -> null
    }
}

/** The signed-in account's achievements of one game. Every call waits for the network. */
interface AchievementSource : Closeable {
    enum class Stored { TAKEN, REFUSED, LATER }

    fun owned(): Boolean
    fun read(): AccountStats
    /** Sets the stats in [changes] to their new values. [read] is the read they were made from. */
    fun store(read: AccountStats, changes: Map<Int, Int>): Stored
}

/** The lines of EarnedAchievements.cs. The game writes the file and nothing else does. */
class EarnedRecord(private val file: File) {
    data class Award(val name: String, val slot: Int, val state: String, val save: String, val account: String, val time: String) {
        val id get() = "$name $slot $save $account $time"
    }

    val awards = mutableListOf<Award>()
    /** Each unknown save that was written over, and with what, in this order. */
    private val writes = mutableListOf<Pair<String, String>>()

    init {
        if (file.isFile) for (line in file.readLines()) {
            val words = line.split(' ')
            // Without the dot at its end the line was cut short.
            if (words.last() == ".") when {
                words[0] == "award" && words.size == 8 && words[2].toIntOrNull() != null ->
                    awards += Award(words[1], words[2].toInt(), words[3], words[4], words[5], words[6])
                words[0] == "save" && words.size == 4 -> writes += words[1] to words[2]
            }
        }
    }

    /** The unknown save of [award] and what was written over it since. */
    fun savesOf(award: Award): Set<String> {
        val all = mutableSetOf(award.save)
        for ((before, after) in writes) if (before in all) all += after
        return all
    }

    companion object {
        const val FOLDER = "dualsouls-achievements"
        const val UNKNOWN = "unknown"
        /** Played before any Steam account signed in: they are the first one's. */
        const val NOBODY = "-"
        /** Played with a GOG sign-in: they are nobody's on Steam. */
        const val OTHER_SERVICE = "none"
    }
}

/** What is known of the player's answers about unknown saves, for one game. */
class EarnedAwards(private val record: EarnedRecord, private val state: AchievementState, private val marks: SaveMarkFile) {

    private fun open(content: AchievementState.Content) =
        record.awards.filter { it.state == EarnedRecord.UNKNOWN && it.id !in content.settled }

    /**
     * Keeps the answers there are by now, because the save they were given for is soon written over. One "yes, tools
     * were used" about any save that followed is enough to leave the award here.
     */
    fun settle() {
        val answers = open(state.read()).associate { award ->
            val states = record.savesOf(award).mapNotNull(marks::state)
            award.id to when {
                SaveMarkFile.MARKED in states -> false
                SaveMarkFile.CLEAN in states -> true
                else -> null
            }
        }.filterValues { it != null }
        if (answers.isNotEmpty()) state.change { for ((id, clean) in answers) settled[id] = clean!! }
    }

    /** Whether an award waits for an answer about the save with [hash]. */
    fun waitsFor(hash: String): Boolean = marks.state(hash) == null && open(state.read()).any { hash in record.savesOf(it) }

    /** Names that belong on the account [label] and are not dealt with yet. */
    fun ready(label: String): List<String> {
        val content = state.read()
        val account = content.accounts[label]
        return record.awards.filter { award ->
            (award.state == SaveMarkFile.CLEAN || content.settled[award.id] == true) &&
                (award.account == label || award.account == EarnedRecord.NOBODY && content.owner == label)
        }.map { it.name }.distinct().filter { account == null || it !in account.done && it !in account.dropped }
    }
}

/** One look at the account, and what is added to it. Blocks. After an interruption at any point the next run sees where it was. */
class AchievementSync(
    private val label: String,
    private val awards: EarnedAwards,
    private val state: AchievementState,
    private val open: () -> AchievementSource,
    private val maySend: () -> Boolean,
    private val stopSending: () -> Unit,
    private val log: (String) -> Unit,
    private val pause: () -> Unit = { Thread.sleep(2_000) },
) {
    enum class Result {
        READ, SENT, LATER, NOT_OWNED, DOUBTFUL, LOST, REFUSED,
        /** Something waits, but Steam has never shown an achievement, and only the player knows whether that is right. */
        EMPTY,
    }

    data class Outcome(val result: Result, val sent: List<String> = emptyList(), val unlocked: Int = 0, val total: Int = 0)

    /** With [send] false nothing is ever written to the account, whatever waits. */
    fun run(send: Boolean): Outcome = open().use { source ->
        val owned = source.owned()
        change { notOwned = !owned }
        if (!owned) {
            log("Achievements: the account does not own the game")
            return@use Outcome(Result.NOT_OWNED)
        }
        val now = source.read()
        fun outcome(result: Result, sent: List<String> = emptyList(), of: AccountStats = now) =
            Outcome(result, sent, of.unlocked.size, of.total)

        log("Achievements: ${now.unlocked.size} of ${now.total} unlocked on the account: ${now.unlocked.sorted().joinToString()}")
        val account = state.read().account(label)
        // The last write could not be checked, for want of a connection or because the app was closed.
        val before = account.pending
        if (before != null && now.lost(before)) return@use lost()
        now.doubt(account.seen)?.let {
            log("Achievements: $it; nothing is sent")
            return@use outcome(Result.DOUBTFUL)
        }
        change { pending = null; remember(now) }

        val ready = awards.ready(label)
        val (known, unknown) = ready.partition { now.place(it) != null }
        if (unknown.isNotEmpty()) log("Achievements: not known to Steam and left out: ${unknown.joinToString()}")
        val wanted = known.map { now.place(it)!! }
        val missing = wanted.filterNot(now::has)
        if (!send || !maySend()) {
            log("Achievements: only read. Waiting to be sent: ${missing.joinToString { it.name }.ifEmpty { "none" }}")
            return@use outcome(Result.READ)
        }
        change { dropped += unknown; done += known.filter { now.has(now.place(it)!!) } }
        if (missing.isEmpty()) return@use outcome(Result.READ)
        // An answer that Steam left empty by mistake looks the same, and the stat would be written with our bits alone.
        if (now.unlocked.isEmpty() && account.seen.isEmpty() && !account.emptyIsRight) {
            log("Achievements: Steam shows none for this account; nothing is sent before the player confirms that")
            return@use outcome(Result.EMPTY)
        }

        // Its checksum and its values belong to the connection they came through.
        if (now.session !== source) throw IOException("the achievements were read in an earlier session")
        change { pending = now.values }
        when (source.store(now, now.with(missing))) {
            AchievementSource.Stored.REFUSED -> {
                log("Achievements: Steam refused them; nothing more is sent")
                stopSending()
                return@use outcome(Result.REFUSED)
            }
            AchievementSource.Stored.LATER -> return@use outcome(Result.LATER)
            AchievementSource.Stored.TAKEN -> Unit
        }
        var after = source.read()
        if (!after.lost(now.values) && missing.any { !after.has(it) }) {
            pause()
            after = source.read()
        }
        if (after.lost(now.values)) return@use lost()
        val sent = known.filter { now.place(it) in missing && after.has(now.place(it)!!) }
        change { pending = null; done += sent; remember(after) }
        log("Achievements: sent ${sent.joinToString().ifEmpty { "none" }}")
        outcome(if (missing.all(after::has)) Result.SENT else Result.LATER, sent, after)
    }

    private fun lost(): Outcome {
        log("Achievements: one that was on the account before the last write is not there any more; nothing more is sent")
        stopSending()
        change { pending = null }
        return Outcome(Result.LOST)
    }

    private fun AchievementState.Account.remember(read: AccountStats) {
        seen.clear()
        seen += read.unlocked
        readAt = System.currentTimeMillis()
    }

    private fun change(work: AchievementState.Account.() -> Unit) = state.change { account(label).work() }
}
