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
import kotlinx.coroutines.sync.Mutex
import kotlinx.coroutines.withContext
import java.io.File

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

    /** Whether to ask Steam without the player asking for it. [waiting]: something is ready to be sent. */
    fun due(label: String, waiting: Boolean, now: Long = System.currentTimeMillis()): Boolean {
        val account = state.read().account(label)
        return !account.notOwned &&
            (now - account.readAt !in 0..DAY || account.pending != null || waiting)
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
                if (account !is CloudAccount.Steam) return@launch
                if (played && settings.sendAchievements) askAboutSaves()
                // Opening the launcher often leads straight into the game.
                if (!played) delay(3_000)
                val tried = lastTry[profile.id]
                if (!played && tried != null && SystemClock.elapsedRealtime() - tried < RETRY) return@launch
                val whose = withContext(Dispatchers.IO) { files.state.change { label(account.key(activity)) } }
                waiting = settings.sendAchievements && withContext(Dispatchers.IO) { files.awards().ready(whose).isNotEmpty() }
                if (!withContext(Dispatchers.IO) { files.due(whose, waiting) }) return@launch
                lastTry[profile.id] = SystemClock.elapsedRealtime()
                val outcome = look(account, whose, send = true) ?: return@launch
                when {
                    outcome.sent.isNotEmpty() -> report(activity.getString(R.string.achievements_result_sent, outcome.sent.size))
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
                    else -> activity.getString(R.string.achievements_checked, outcome.unlocked, outcome.total)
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
        try {
            return runInterruptible(Dispatchers.IO) {
                val wasOwned = !files.state.read().account(label).notOwned
                val outcome = AchievementSync(
                    label = label,
                    awards = files.awards(),
                    state = files.state,
                    open = { SteamAchievements(account.credentials, profile.steamAppId) },
                    maySend = { settings.sendAchievements && CloudAccount.current(activity) == account },
                    stopSending = { settings.sendAchievements = false },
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

        /** One look at a time, whichever screen started it. */
        private val running = Mutex()
        private val lastTry = mutableMapOf<String, Long>()

        /** The player turned the switch on: a game that was not theirs may be by now. */
        fun turnedOn(context: Context, profile: GameProfile) {
            runCatching {
                AchievementFiles(profile, context.getExternalFilesDir(null) ?: context.filesDir, context.filesDir, LauncherLog::log)
                    .state.change { accounts.values.forEach { it.notOwned = false } }
            }.onFailure { LauncherLog.log("Achievements: could not note the switch", it) }
            lastTry.remove(profile.id)
        }
    }
}
