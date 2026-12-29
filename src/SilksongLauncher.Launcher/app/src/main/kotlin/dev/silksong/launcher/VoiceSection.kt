// VoiceSection — the part of Settings about Hollow Knight's voices.
//
// The import runs without this screen (VoiceImport) and the game writes the
// volume too (VoiceSettings), so nothing is remembered here: every time the
// screen comes to the front it shows what is there now.

package dev.silksong.launcher

import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.net.Uri
import android.text.format.Formatter
import android.view.View
import android.widget.Button
import android.widget.SeekBar
import android.widget.Switch
import android.widget.TextView
import android.widget.Toast
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import java.io.File
import java.io.IOException

internal class VoiceSection(
    private val activity: Activity,
    private val settings: SettingsStore,
) {
    private val files = VoiceFiles(requireNotNull(VoiceImport.folder(activity)) { "No external files directory" })
    private val volume = VoiceSettings(File(files.dir, "settings.txt"))

    private val switch: Switch = activity.findViewById(R.id.sw_voices)
    private val volumeBar: SeekBar = activity.findViewById(R.id.sb_voices_volume)
    private val volumeNumber: TextView = activity.findViewById(R.id.tv_voices_volume)
    private val installed: TextView = activity.findViewById(R.id.tv_voices_installed)
    private val status: TextView = activity.findViewById(R.id.tv_voices_status)
    private val choose: Button = activity.findViewById(R.id.btn_voices_choose)
    private val cancel: Button = activity.findViewById(R.id.btn_voices_cancel)
    private val remove: Button = activity.findViewById(R.id.btn_voices_remove)

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.Main.immediate)
    private var following: Job? = null

    init {
        activity.findViewById<View>(R.id.group_voices).visibility = View.VISIBLE
        volumeBar.max = VoiceSettings.LOUDEST
        volumeBar.keyProgressIncrement = 1
        volumeBar.setOnSeekBarChangeListener(object : SeekBar.OnSeekBarChangeListener {
            override fun onProgressChanged(bar: SeekBar, progress: Int, fromUser: Boolean) {
                volumeNumber.text = progress.toString()
                // Showing a value is not a change: the game may have written it a moment ago.
                if (fromUser) saveVolume(progress)
            }
            override fun onStartTrackingTouch(bar: SeekBar) {}
            override fun onStopTrackingTouch(bar: SeekBar) {}
        })
        switch.setOnCheckedChangeListener { _, checked -> switched(checked) }
        choose.setOnClickListener { pick() }
        cancel.setOnClickListener { VoiceImport.cancel() }
        remove.setOnClickListener { askWhatToRemove() }
        activity.findViewById<Button>(R.id.btn_voices_discord).setOnClickListener { openDiscord() }
        // Also for menu extras that could not be fetched the last time.
        VoiceImport.resume(activity)
    }

    fun resume() {
        showVolume()
        following?.cancel()
        following = scope.launch { VoiceImport.state.collect(::show) }
    }

    fun pause() {
        following?.cancel()
    }

    // ── the switch and the volume ──────────────────────────────────────────

    private fun switched(checked: Boolean) {
        val state = VoiceImport.state.value
        if (checked == isShownOn(state)) return
        if (!checked && state.turningOn) VoiceImport.cancel()
        // Without recordings it goes on when they are there.
        settings.voices = checked && files.hasRecordings
        LauncherLog.log("Settings: voices → $checked (takes effect on next game launch)")
        if (checked && !(files.hasMain && files.hasMenu)) VoiceImport.download(activity)
        show(VoiceImport.state.value)
    }

    /** On while the recordings are on their way, too: that is what turning it on started. */
    private fun isShownOn(state: VoiceImport.State) = settings.voices || state.turningOn

    private fun showVolume() {
        volumeBar.progress = volume.volume
        // The listener is silent when the bar already stood there.
        volumeNumber.text = volumeBar.progress.toString()
    }

    private fun saveVolume(value: Int) {
        try {
            volume.saveVolume(value)
        } catch (e: IOException) {
            LauncherLog.log("Settings: could not save the voice volume", e)
            toast(activity.getString(R.string.settings_voices_volume_failed))
            showVolume()
        }
    }

    // ── the import ─────────────────────────────────────────────────────────

    private fun pick() {
        if (VoiceImport.state.value.busy) return
        // Every type: a DLL and a bare bundle have none that a picker would know.
        val intent = Intent(Intent.ACTION_OPEN_DOCUMENT).addCategory(Intent.CATEGORY_OPENABLE).setType("*/*")
            .addFlags(Intent.FLAG_GRANT_READ_URI_PERMISSION or Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION)
        try {
            @Suppress("DEPRECATION")
            activity.startActivityForResult(intent, PICK_FILE)
        } catch (t: Throwable) {
            LauncherLog.log("Settings: no file picker", t)
            toast(activity.getString(R.string.settings_voices_no_picker))
        }
    }

    /** What the picker returned; null when nothing was chosen. */
    fun picked(uri: Uri?) {
        if (uri != null) VoiceImport.start(activity, uri)
    }

    private fun show(state: VoiceImport.State) {
        val busy = state.busy
        val items = files.installed()
        // Also covers recordings that were deleted from outside.
        if (!busy && settings.voices && !files.hasRecordings) settings.voices = false
        switch.isChecked = isShownOn(state)
        // While a file of the player's own is imported, turning it on could not start what is missing.
        val onlyMenu = state is VoiceImport.State.Working && state.what == VoiceFiles.Kind.MENU
        switch.isEnabled = !busy || switch.isChecked || (onlyMenu && files.hasRecordings)

        installed.text = if (items.isEmpty()) activity.getString(R.string.settings_voices_none)
        else activity.getString(R.string.settings_voices_installed, items.joinToString("\n", transform = ::describe))

        // Whoever used the button that goes away goes on with the one that comes.
        val buttons = listOf(choose, cancel, remove)
        val hadFocus = buttons.any { it.isFocused }
        enable(choose, !busy)
        enable(remove, !busy && items.isNotEmpty())
        cancel.visibility = if (busy) View.VISIBLE else View.GONE
        if (hadFocus && buttons.none { it.isFocused && it.isEnabled }) (if (busy) cancel else choose).requestFocus()

        val text = message(state)
        status.visibility = if (text == null) View.GONE else View.VISIBLE
        if (status.text.toString() != text.orEmpty()) status.text = text
    }

    private fun enable(button: Button, enabled: Boolean) {
        button.isEnabled = enabled
        button.alpha = if (enabled) 1f else 0.4f
    }

    private fun message(state: VoiceImport.State): String? = when (state) {
        VoiceImport.State.Idle -> null
        is VoiceImport.State.Working -> when (state.stage) {
            VoiceImport.Stage.DOWNLOADING -> activity.getString(
                if (state.what == VoiceFiles.Kind.MENU) R.string.settings_voices_downloading_menu else R.string.settings_voices_downloading,
                state.percent ?: 0,
            )
            VoiceImport.Stage.COPYING ->
                if (state.percent == null) activity.getString(R.string.settings_voices_copying)
                else activity.getString(R.string.settings_voices_copying_percent, state.percent)
            VoiceImport.Stage.UNPACKING -> activity.getString(R.string.settings_voices_unpacking, state.percent ?: 0)
            VoiceImport.Stage.CONVERTING -> activity.getString(R.string.settings_voices_converting, state.percent ?: 0)
        }
        VoiceImport.State.Cancelling -> activity.getString(R.string.settings_voices_cancelling)
        VoiceImport.State.Cancelled -> activity.getString(R.string.settings_voices_cancelled)
        is VoiceImport.State.Done -> activity.getString(
            when {
                state.menuMissing -> R.string.settings_voices_menu_missing
                state.installed == setOf(VoiceFiles.Kind.MENU) && !files.hasRecordings -> R.string.settings_voices_done_menu_only
                else -> R.string.settings_voices_done
            },
        )
        is VoiceImport.State.Failed -> activity.getString(if (state.what == null) ownFile(state.problem) else downloaded(state.problem))
    }

    private fun downloaded(problem: VoiceImport.Problem): Int = when (problem) {
        VoiceImport.Problem.NO_CONNECTION -> R.string.settings_voices_no_connection
        VoiceImport.Problem.NOT_FOUND -> R.string.settings_voices_not_found
        VoiceImport.Problem.WRONG_CONTENT -> R.string.settings_voices_wrong_content
        VoiceImport.Problem.NO_SPACE -> R.string.settings_voices_download_no_space
        else -> R.string.settings_voices_download_failed
    }

    private fun ownFile(problem: VoiceImport.Problem): Int = when (problem) {
        VoiceImport.Problem.NO_SPACE -> R.string.settings_voices_no_space
        VoiceImport.Problem.NOT_RECORDINGS -> R.string.settings_voices_not_recordings
        VoiceImport.Problem.DAMAGED -> R.string.settings_voices_damaged
        VoiceImport.Problem.SOURCE_LOST -> R.string.settings_voices_source_lost
        VoiceImport.Problem.INTERRUPTED -> R.string.settings_voices_interrupted
        else -> R.string.settings_voices_failed
    }

    private fun describe(item: VoiceFiles.Item): String {
        val name = when (item.kind) {
            VoiceFiles.Kind.RECORDINGS -> activity.getString(R.string.settings_voices_kind_recordings)
            VoiceFiles.Kind.ADDED -> activity.getString(R.string.settings_voices_kind_added, item.name)
            VoiceFiles.Kind.MENU -> activity.getString(R.string.settings_voices_kind_menu)
        }
        return activity.getString(R.string.settings_voices_item, name, Formatter.formatShortFileSize(activity, item.bytes))
    }

    // ── removing ───────────────────────────────────────────────────────────

    private fun askWhatToRemove() {
        val items = files.installed()
        if (items.size < 2) {
            if (items.isNotEmpty()) confirmRemoval(items)
            return
        }
        val choices = items.map(::describe) + activity.getString(R.string.settings_voices_remove_all)
        AlertDialog.Builder(activity)
            .setTitle(R.string.settings_voices_remove_title)
            .setItems(choices.toTypedArray()) { _, at -> confirmRemoval(if (at < items.size) listOf(items[at]) else items) }
            .setNegativeButton(R.string.settings_cancel, null)
            .show()
    }

    private fun confirmRemoval(items: List<VoiceFiles.Item>) {
        AlertDialog.Builder(activity)
            .setTitle(R.string.settings_voices_remove_confirm_title)
            .setMessage(activity.getString(R.string.settings_voices_remove_confirm_message, items.joinToString("\n", transform = ::describe)))
            .setNegativeButton(R.string.settings_cancel, null)
            .setPositiveButton(R.string.settings_voices_remove_confirm) { _, _ -> removeNow(items) }
            .show()
    }

    private fun removeNow(items: List<VoiceFiles.Item>) {
        try {
            files.remove(items)
            LauncherLog.log("Settings: removed voice files, ${items.sumOf { it.bytes }} bytes")
        } catch (e: IOException) {
            LauncherLog.log("Settings: could not remove the voice files", e)
            toast(activity.getString(R.string.settings_voices_remove_failed))
        }
        show(VoiceImport.state.value)
    }

    private fun openDiscord() {
        try {
            activity.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(DISCORD)))
        } catch (t: Throwable) {
            toast(activity.getString(R.string.settings_voices_no_browser, DISCORD))
        }
    }

    private fun toast(text: String) = Toast.makeText(activity, text, Toast.LENGTH_LONG).show()

    companion object {
        const val PICK_FILE = 51
        // The invitation in the settings of the mod itself.
        private const val DISCORD = "https://discord.gg/p72F2St3RF"
    }
}
