// AchievementRuns — when the launcher looks at the achievements on Steam, and what it tells the player.
//
// The rules are in Achievements.kt. Here is what they need around them: the files, one Steam session at a time,
// and a stop when the game or a transfer of saves wants to start. Playing never waits for any of this.

package dev.silksong.launcher

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.os.SystemClock
import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.GameProfiles
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.launch
import kotlinx.coroutines.runInterruptible
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.coroutines.resume

/** The files of one game's achievements, on this device. */
class AchievementFiles(private val profile: GameProfile, private val external: File, internal: File, private val log: (String) -> Unit) {
    val state = AchievementState(File(internal, "achievements/${profile.id}.json"), log)
    val marks = SaveMarkFile(File(external, "${SaveMarkFile.FOLDER}/${profile.id}.txt"))

    fun awards() = EarnedAwards(EarnedRecord(File(external, "${EarnedRecord.FOLDER}/${profile.id}.txt")), state, marks)

    /**
     * Right before the game starts: whose the awards of this session are, and what the account has already. The game
     * only shows those as unlocked; it keeps nothing of them.
     */
    fun prepareGame(steam: String?, otherService: Boolean) {
        awards().settle()
        val content = state.change {
            if (steam != null) label(steam)
            this
        }
        val label = when {
            otherService -> EarnedRecord.OTHER_SERVICE
            else -> content.last ?: EarnedRecord.NOBODY
        }
        val unlocked = if (steam == null) emptySet() else content.accounts[label]?.seen.orEmpty()
        val folder = File(external, EarnedRecord.FOLDER).apply { mkdirs() }
        val part = File(folder, "${profile.id}-account.txt.part")
        part.writeText((listOf("account $label") + unlocked.map { "unlocked $it" }).joinToString("\n", postfix = "\n"))
        replaceFile(part, File(folder, "${profile.id}-account.txt"))
    }

    /** The slots with an award that waits for the player's word on the save now in them, each with that save's hash. */
    fun unanswered(saves: File): Map<Int, String> {
        val awards = awards()
        return (1..4).mapNotNull { slot ->
            File(saves, "user$slot.dat").takeIf(File::isFile)?.let { slot to SaveMarkFile.hash(it.readBytes()) }
        }.filter { (_, hash) -> awards.waitsFor(hash) }.toMap()
    }

    fun askAgainWhetherOwned() = state.change { accounts.values.forEach { it.notOwned = false } }

    /** Whether to ask Steam without the player asking for it: only with the switch on. [waiting]: something is ready to be sent. */
    fun due(label: String, send: Boolean, waiting: Boolean, now: Long = System.currentTimeMillis()): Boolean {
        if (!send) return false
        val account = state.read().account(label)
        // A "no" to the question about an empty account holds for a day.
        val held = !account.emptyIsRight && account.seen.isEmpty() && now - account.emptyAskedAt in 0..DAY
        return !account.notOwned &&
            (now - account.readAt !in 0..DAY || account.pending != null || waiting && !held)
    }

    /** Whether the player may be asked now if the account has no achievements, at most once a day; notes that it happened. */
    fun mayAskAboutEmpty(label: String, now: Long = System.currentTimeMillis()): Boolean = state.change {
        val known = account(label)
        (now - known.emptyAskedAt !in 0..DAY).also { if (it) known.emptyAskedAt = now }
    }

    private companion object {
        const val DAY = 24 * 60 * 60 * 1000L
    }
}

class AchievementRuns(
    private val activity: Activity,
    private val profile: GameProfile,
    private val settings: SettingsStore,
    private val scope: CoroutineScope,
    private val report: (String) -> Unit = {},
    private val signInLost: (CloudAccount, Throwable) -> Unit = { _, _ -> },
) {
    private val files = AchievementFiles(
        profile, activity.getExternalFilesDir(null) ?: activity.filesDir, activity.filesDir, LauncherLog::log,
    )
    private var job: Job? = null

    /** Never a reason not to start the game. */
    fun prepareGame(account: CloudAccount?) {
        cancel()
        runCatching { files.prepareGame((account as? CloudAccount.Steam)?.key(activity), account is CloudAccount.Gog) }
            .onFailure { LauncherLog.log("Achievements: could not prepare the game's list", it) }
    }

    fun cancel() { job?.cancel() }

    /** Steam ends one session of an account when another begins, so a transfer of saves waits for the end of this. */
    suspend fun stop() { job?.cancelAndJoin() }

    /** On every return to the launcher; [played] when it is from the game. [transfer] is the upload that goes first. */
    fun whenDue(account: CloudAccount?, played: Boolean, transfer: Job?) {
        val before = job
        if (!played && before?.isActive == true) return
        job = scope.launch {
            var waiting = false
            before?.cancelAndJoin()
            transfer?.join()
            try {
                withContext(Dispatchers.IO) { files.awards().settle() }
                showNotice()
                // With the switch off there is no connection that the player did not ask for.
                if (account !is CloudAccount.Steam || !settings.sendsAchievements(account.key(activity))) return@launch
                if (played) askAboutSaves()
                // Opening the launcher often leads straight into the game.
                if (!played) delay(3_000)
                val tried = lastTry[profile.id]
                if (!played && tried != null && SystemClock.elapsedRealtime() - tried < RETRY) return@launch
                val whose = withContext(Dispatchers.IO) { files.state.change { label(account.key(activity)) } }
                waiting = withContext(Dispatchers.IO) { files.awards().ready(whose).isNotEmpty() }
                if (!withContext(Dispatchers.IO) { files.due(whose, settings.sendsAchievements(account.key(activity)), waiting) }) return@launch
                lastTry[profile.id] = SystemClock.elapsedRealtime()
                var outcome = look(account, whose, send = true) ?: return@launch
                if (outcome.result == AchievementSync.Result.EMPTY && played && emptyIsRight(whose)) {
                    outcome = look(account, whose, send = true) ?: return@launch
                }
                when {
                    outcome.sent.isNotEmpty() -> report(
                        activity.resources.getQuantityString(R.plurals.achievements_result_sent, outcome.sent.size, outcome.sent.size),
                    )
                    outcome.result == AchievementSync.Result.LATER -> report(activity.getString(R.string.achievements_result_later))
                }
                showNotice()
            } catch (t: Throwable) {
                explain(t, account)
                if (waiting) report(activity.getString(R.string.achievements_result_later))
            }
        }
    }

    /**
     * Settings: reads what the account has, whatever the switch says, and never writes to it. The names are in the
     * launcher log.
     */
    fun check(account: CloudAccount.Steam, done: () -> Unit) {
        val dialog = AlertDialog.Builder(activity)
            .setMessage(R.string.achievements_checking)
            .setNegativeButton(R.string.settings_cancel) { _, _ -> cancel() }
            .setOnCancelListener { cancel() }
            .show()
        job = scope.launch {
            var kept = false
            val message = try {
                val whose = withContext(Dispatchers.IO) {
                    files.awards().settle()
                    files.state.change { label(account.key(activity)) }
                }
                val outcome = if (SaveLocks.isBusy(SaveDir.of(activity, profile))) null else look(account, whose, send = false)
                kept = outcome?.result == AchievementSync.Result.NOT_OWNED || outcome?.result == AchievementSync.Result.LOST
                if (outcome == null) activity.getString(R.string.achievements_busy) else when (outcome.result) {
                    AchievementSync.Result.NOT_OWNED -> activity.getString(R.string.achievements_not_owned, profile.displayName)
                    AchievementSync.Result.LOST -> activity.getString(R.string.achievements_lost)
                    AchievementSync.Result.DOUBTFUL -> activity.getString(R.string.achievements_doubtful)
                    else -> activity.getString(checkedMessage(outcome.unlocked), outcome.unlocked, outcome.total)
                }
            } catch (t: Throwable) {
                explain(t, account)
                activity.getString(R.string.achievements_check_failed)
            } finally {
                runCatching { dialog.dismiss() }
            }
            done()
            // The same is kept for the home screen, which need not repeat it.
            if (tell(message) && kept) withContext(Dispatchers.IO) { files.state.change { notice = null } }
        }
    }

    /** Null when another look is under way. */
    private suspend fun look(account: CloudAccount.Steam, label: String, send: Boolean): AchievementSync.Outcome? {
        if (!running.tryLock()) return null
        val key = account.key(activity)
        try {
            return runInterruptible(Dispatchers.IO) {
                val wasOwned = !files.state.read().account(label).notOwned
                val outcome = AchievementSync(
                    label = label,
                    awards = files.awards(),
                    state = files.state,
                    open = { SteamAchievements(account.credentials, profile.steamAppId) },
                    maySend = { settings.sendsAchievements(key) && CloudAccount.current(activity) == account },
                    stopSending = { settings.sendAchievements(key, false) },
                    log = LauncherLog::log,
                ).run(send)
                val notice = when (outcome.result) {
                    AchievementSync.Result.NOT_OWNED ->
                        if (wasOwned) activity.getString(R.string.achievements_not_owned, profile.displayName) else null
                    AchievementSync.Result.LOST -> activity.getString(R.string.achievements_lost)
                    AchievementSync.Result.REFUSED -> activity.getString(R.string.achievements_refused)
                    else -> null
                }
                if (notice != null) files.state.change { this.notice = notice }
                outcome
            }
        } finally {
            running.unlock()
        }
    }

    private suspend fun askAboutSaves() {
        // The upload has just asked the same.
        if (settings.autoPush) return
        val saves = SaveDir.of(activity, profile)
        for ((slot, hash) in withContext(Dispatchers.IO) { files.unanswered(saves) }) {
            val used = CloudSaves(activity, profile).toolsUsed(slot) ?: continue
            withContext(Dispatchers.IO) {
                files.marks.add(hash, if (used) SaveMarkFile.MARKED else SaveMarkFile.CLEAN)
                files.awards().settle()
            }
        }
    }

    private suspend fun emptyIsRight(label: String): Boolean {
        if (activity.isFinishing || activity.isDestroyed) return false
        if (!withContext(Dispatchers.IO) { files.mayAskAboutEmpty(label) }) return false
        val yes = suspendCancellableCoroutine<Boolean> { waiting ->
            fun answer(value: Boolean) { if (waiting.isActive) waiting.resume(value) }
            val dialog = AlertDialog.Builder(activity)
                .setMessage(activity.getString(R.string.achievements_empty, profile.displayName))
                .setPositiveButton(R.string.achievements_empty_yes) { _, _ -> answer(true) }
                .setNegativeButton(R.string.achievements_empty_no) { _, _ -> answer(false) }
                .setOnCancelListener { answer(false) }
                .show()
            waiting.invokeOnCancellation { activity.runOnUiThread { runCatching { dialog.dismiss() } } }
        }
        if (yes) withContext(Dispatchers.IO) { files.state.change { account(label).emptyIsRight = true } }
        return yes
    }

    private suspend fun explain(t: Throwable, account: CloudAccount?) {
        if (t is CancellationException) throw t
        currentCoroutineContext().ensureActive()
        LauncherLog.log("Achievements: not checked now: ${t.message ?: t.javaClass.simpleName}")
        if (account != null) signInLost(account, t)
    }

    /** Kept until it was shown: the game can start before the player has seen it. */
    private suspend fun showNotice() {
        val notice = withContext(Dispatchers.IO) { files.state.read().notice } ?: return
        if (tell(notice)) withContext(Dispatchers.IO) { files.state.change { this.notice = null } }
    }

    private fun tell(message: String): Boolean {
        if (activity.isFinishing || activity.isDestroyed) return false
        AlertDialog.Builder(activity).setMessage(message).setPositiveButton(android.R.string.ok, null).show()
        return true
    }

    companion object {
        private const val RETRY = 10 * 60 * 1000L

        /** With nothing unlocked the log has no names to point to. */
        internal fun checkedMessage(unlocked: Int): Int =
            if (unlocked == 0) R.string.achievements_checked_none else R.string.achievements_checked

        /** One look at a time, whichever screen started it. */
        private val running = Mutex()
        private val lastTry = mutableMapOf<String, Long>()

        /** The player turned the switch on: a game that was not theirs may be by now, whichever is shown. */
        fun turnedOn(context: Context) {
            val external = context.getExternalFilesDir(null) ?: context.filesDir
            for (profile in GameProfiles.all) {
                runCatching { AchievementFiles(profile, external, context.filesDir, LauncherLog::log).askAgainWhetherOwned() }
                    .onFailure { LauncherLog.log("Achievements: could not note the switch", it) }
            }
            lastTry.clear()
        }
    }
}
