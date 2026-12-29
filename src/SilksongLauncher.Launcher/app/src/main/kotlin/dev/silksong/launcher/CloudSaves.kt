// CloudSaves — SaveSync for the game and account at hand, and its questions as dialogs.

package dev.silksong.launcher

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.text.format.DateUtils
import dev.silksong.launcher.profiles.GameProfile
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.suspendCancellableCoroutine
import kotlinx.coroutines.withContext
import java.io.File
import kotlin.coroutines.resume

class CloudSaves(private val activity: Activity, private val profile: GameProfile) : SaveQuestions {

    private fun sync(account: CloudAccount) = SaveSync(
        folder = SaveDir.of(activity, profile),
        syncs = profile.saves.synced::matches,
        maximumCloudFiles = if (account is CloudAccount.Steam) profile.saves.steamMaximumFiles else Int.MAX_VALUE,
        recordFile = record(account),
        marks = marks(activity, profile),
        kept = kept(activity, profile),
        ask = this,
        open = { account.open(activity, profile) },
        log = LauncherLog::log,
    )

    private fun record(account: CloudAccount) = File(root(activity, profile), account.key(activity) + ".json")

    /** Whether a transfer has the game's save folder, whichever screen started it. */
    val isBusy: Boolean get() = SaveLocks.isBusy(SaveDir.of(activity, profile))

    /** The game starts without a look at the cloud: the upload after it has to ask. */
    fun startsUnchecked(account: CloudAccount) = SyncRecord.notChecked(record(account), LauncherLog::log)

    suspend fun download(account: CloudAccount, manual: Boolean) = sync(account).download(manual)

    suspend fun upload(account: CloudAccount, manual: Boolean) = sync(account).upload(manual)

    /** What happened, for the status line. */
    fun describe(result: SaveSync.Outcome): String {
        val parts = mutableListOf<String>()
        fun count(n: Int, one: Int) { if (n > 0) parts += activity.getString(one, n) }
        count(result.downloaded, R.string.cloud_result_downloaded)
        count(result.uploaded, R.string.cloud_result_uploaded)
        count(result.deleted, R.string.cloud_result_deleted)
        count(result.failed, R.string.cloud_result_failed)
        for ((slot, why) in result.withheld) {
            val text = when (why) {
                SaveSync.Withheld.MARKED -> if (slot == 0) R.string.cloud_result_marked_shared else R.string.cloud_result_marked
                SaveSync.Withheld.UNKNOWN -> R.string.cloud_result_unknown
                SaveSync.Withheld.FULL -> R.string.cloud_result_full
                SaveSync.Withheld.MARKED_COPY -> R.string.cloud_result_marked_copy
                SaveSync.Withheld.UNKNOWN_COPY -> R.string.cloud_result_unknown_copy
                SaveSync.Withheld.FULL_COPY -> R.string.cloud_result_full_copy
            }
            parts += activity.getString(text, slotName(slot))
        }
        if (result.cancelled) parts += activity.getString(R.string.cloud_result_conflict)
        // An empty cloud says already that nothing of this device is there.
        if (result.cloudEmpty) parts += activity.getString(R.string.cloud_result_cloud_empty)
        else count(result.notUploaded, R.string.cloud_result_not_uploaded)
        if (result.noSaves) parts += activity.getString(R.string.cloud_result_no_saves)
        return if (parts.isEmpty()) activity.getString(R.string.cloud_result_same) else parts.joinToString(", ")
    }

    // ── the questions ──────────────────────────────────────────────────────

    override suspend fun conflict(
        slot: Int, files: List<String>, deviceTime: Long, cloudTime: Long, synced: Boolean,
    ): SaveQuestions.Side? = choose(
        activity.getString(R.string.cloud_conflict_title, slotName(slot)),
        activity.getString(
            if (synced) R.string.cloud_conflict_both else R.string.cloud_conflict_first,
            time(deviceTime), time(cloudTime),
        ),
        R.string.cloud_conflict_device to SaveQuestions.Side.DEVICE,
        R.string.cloud_conflict_cloud to SaveQuestions.Side.CLOUD,
        R.string.cloud_not_now,
    )

    override suspend fun toolsUsed(slot: Int): Boolean? = choose(
        activity.getString(R.string.cloud_tools_title, slotName(slot)),
        activity.getString(if (slot == 0) R.string.cloud_tools_message_shared else R.string.cloud_tools_message),
        R.string.cloud_tools_no to false,
        R.string.cloud_tools_yes to true,
        R.string.cloud_not_now,
    )

    override suspend fun uploadMarked(slot: Int) = confirm(
        if (slot == 0) activity.getString(R.string.cloud_marked_title_shared)
        else activity.getString(R.string.cloud_marked_title, slotName(slot)),
        activity.getString(if (slot == 0) R.string.cloud_marked_message_shared else R.string.cloud_marked_message),
        R.string.cloud_upload,
    )

    override suspend fun olderReplacesNewer(slot: Int, replaced: SaveQuestions.Side, older: String, newer: String) = confirm(
        activity.getString(R.string.cloud_older_title, slotName(slot)),
        activity.getString(
            if (replaced == SaveQuestions.Side.CLOUD) R.string.cloud_older_upload else R.string.cloud_older_download,
            older, newer,
        ),
        R.string.cloud_replace,
    )

    override suspend fun uploadUnchecked(slots: List<Int>) = confirm(
        activity.getString(R.string.cloud_unchecked_title),
        activity.getString(R.string.cloud_unchecked_message, slots.joinToString(", ", transform = ::slotName)),
        R.string.cloud_upload,
    )

    override suspend fun deleteFromCloud(slot: Int, files: List<String>) = confirm(
        activity.getString(R.string.cloud_delete_title, slotName(slot)),
        activity.getString(
            if (files.any(SaveName::isPrimary)) R.string.cloud_delete_save else R.string.cloud_delete_backups,
            files.take(8).joinToString("\n") + if (files.size > 8) "\n+ ${files.size - 8}" else "",
        ),
        R.string.cloud_delete,
    )

    private fun slotName(slot: Int) = slotName(activity, slot)

    private fun time(unix: Long) = time(activity, unix * 1000L)

    private suspend fun confirm(title: String, message: String, yes: Int): Boolean =
        choose(title, message, yes to true, null, R.string.cloud_not_now) == true

    /** Null for the last button, for Back and for a touch beside the dialog. */
    private suspend fun <T : Any> choose(
        title: String, message: String, first: Pair<Int, T>, second: Pair<Int, T>?, none: Int,
    ): T? = withContext(Dispatchers.Main) {
        if (activity.isFinishing || activity.isDestroyed) return@withContext null
        suspendCancellableCoroutine { waiting ->
            fun answer(value: T?) { if (waiting.isActive) waiting.resume(value) }
            val dialog = AlertDialog.Builder(activity)
                .setTitle(title)
                .setMessage(message)
                .setPositiveButton(first.first) { _, _ -> answer(first.second) }
                .setNeutralButton(none) { _, _ -> answer(null) }
                .setOnCancelListener { answer(null) }
                .apply { second?.let { (label, value) -> setNegativeButton(label) { _, _ -> answer(value) } } }
                .show()
            waiting.invokeOnCancellation { activity.runOnUiThread { runCatching { dialog.dismiss() } } }
        }
    }

    companion object {
        private fun root(context: Context, profile: GameProfile) = File(context.filesDir, "cloud-saves/${profile.id}")

        fun kept(context: Context, profile: GameProfile) = KeptSaves(File(root(context, profile), "kept"))

        /** Beside the saves, where the game writes it. */
        private fun marks(context: Context, profile: GameProfile) = SaveMarkFile(
            File(context.getExternalFilesDir(null) ?: context.filesDir, "${SaveMarkFile.FOLDER}/${profile.id}.txt"),
        )

        fun slotName(context: Context, slot: Int): String =
            if (slot == 0) context.getString(R.string.cloud_slot_shared) else context.getString(R.string.cloud_slot, slot)

        fun time(context: Context, millis: Long): String = DateUtils.formatDateTime(
            context, millis, DateUtils.FORMAT_SHOW_DATE or DateUtils.FORMAT_SHOW_TIME or DateUtils.FORMAT_ABBREV_ALL,
        )

        /** Settings: the copies of what a transfer replaced, and a way back to one. */
        fun showKept(activity: Activity, profile: GameProfile) {
            val kept = kept(activity, profile)
            val copies = kept.all()
            val dialog = AlertDialog.Builder(activity).setTitle(activity.getString(R.string.settings_kept_title, profile.displayName))
            if (copies.isEmpty()) {
                dialog.setMessage(R.string.settings_kept_none).setPositiveButton(android.R.string.ok, null).show()
                return
            }
            fun label(copy: KeptSaves.Copy) = activity.getString(
                if (copy.side == SaveQuestions.Side.DEVICE) R.string.settings_kept_device else R.string.settings_kept_cloud,
                slotName(activity, copy.slot), time(activity, copy.time),
            )
            dialog.setItems(copies.map(::label).toTypedArray()) { _, which ->
                val copy = copies[which]
                AlertDialog.Builder(activity)
                    .setTitle(R.string.settings_kept_restore_title)
                    .setMessage(label(copy) + "\n\n" + activity.getString(R.string.settings_kept_restore_message))
                    .setNegativeButton(R.string.settings_cancel, null)
                    .setPositiveButton(R.string.settings_kept_restore) { _, _ ->
                        val done = runCatching { kept.restore(copy, SaveDir.of(activity, profile)) }
                        done.exceptionOrNull()?.let { LauncherLog.log("could not restore a kept save", it) }
                        AlertDialog.Builder(activity)
                            .setMessage(
                                when {
                                    done.isSuccess -> R.string.settings_kept_restored
                                    done.exceptionOrNull() is KeptSaves.Busy -> R.string.settings_kept_busy
                                    else -> R.string.settings_kept_failed
                                },
                            )
                            .setPositiveButton(android.R.string.ok, null)
                            .show()
                    }
                    .show()
            }.setNegativeButton(R.string.settings_cancel, null).show()
        }
    }
}
