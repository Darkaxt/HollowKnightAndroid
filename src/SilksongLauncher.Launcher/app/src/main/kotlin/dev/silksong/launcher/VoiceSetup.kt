// VoiceSetup — everything between turning the voices on and having them.
//
// The recordings come first and are switched on as soon as they are converted;
// then the menu video and credits, without which everything else works. What
// is still wanted is written down (VoiceFiles.wants), so it goes on after the
// app was closed:
//
//   the recordings   until they are there, or this attempt failed or was
//                    cancelled; then the switch asks for them again
//   the menu extras  until they are there, cancelled or removed; a failure
//                    keeps them wanted, and they are tried again at the next
//                    opening while the voices are on. Extras from before the
//                    launcher knew the mod's pictures are fetched again the
//                    same way, once

package dev.silksong.launcher

import dev.silksong.launcher.VoiceFiles.Kind
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.ensureActive

internal class VoiceSetup(
    private val files: VoiceFiles,
    private val importer: VoiceImporter,
    private val download: VoiceDownload,
    private val isOn: () -> Boolean,
    private val switch: (Boolean) -> Unit,
    private val recordings: VoiceRemote = VoiceRemote.RECORDINGS,
    private val menu: VoiceRemote = VoiceRemote.MENU,
    private val follow: (Kind?) -> Unit = {},
) {
    /** What is being worked on; null for the player's own file. */
    @Volatile var what: Kind? = null
        private set

    /** Decides [what] is first. Called before the work starts, as it can be cancelled before that. */
    fun prepare(asked: Boolean): Kind? {
        what = when {
            files.incoming.isFile -> files.accepted().what
            (if (asked) !files.hasMain else files.wants(Kind.RECORDINGS)) -> Kind.RECORDINGS
            else -> Kind.MENU
        }
        return what
    }

    /** Whether something was cut off, or is still missing, that goes on without being asked for. */
    fun hasWork(): Boolean = files.incoming.isFile || files.wants(Kind.RECORDINGS) || menuIsDue()

    private fun menuIsDue() = (files.wants(Kind.MENU) || files.menuIsOld) && isOn()

    /** The player turned the voices on: whatever is not there is fetched. */
    suspend fun start(): VoiceImport.State.Done {
        if (!files.hasMain) files.want(Kind.RECORDINGS)
        if (!files.hasMenu) files.want(Kind.MENU)
        return goOn()
    }

    suspend fun own(source: VoiceImporter.Source): VoiceImport.State.Done {
        importer.copy(source)
        return VoiceImport.State.Done(convert())
    }

    suspend fun goOn(): VoiceImport.State.Done {
        val installed = sortedSetOf<Kind>()
        val waiting = files.incoming.isFile
        val waitingFor = if (waiting) files.accepted().what else null
        if (waiting && waitingFor == null) installed += convert()

        if (waitingFor == Kind.RECORDINGS || files.wants(Kind.RECORDINGS)) {
            work(Kind.RECORDINGS)
            if (waitingFor == Kind.RECORDINGS || !files.hasMain) {
                if (waitingFor != Kind.RECORDINGS) fetch(recordings)
                // Switched on before the copy is given up: closed in between, this step is done again.
                installed += convert { switch(true) }
            } else {
                files.forget(Kind.RECORDINGS)
                switch(true)
            }
        }

        var missing = false
        if (waitingFor == Kind.MENU || menuIsDue()) {
            work(Kind.MENU)
            try {
                if (waitingFor == Kind.MENU || !files.hasMenu) {
                    if (waitingFor != Kind.MENU) fetch(menu)
                    installed += convert()
                } else {
                    files.forget(Kind.MENU)
                }
            } catch (e: CancellationException) {
                throw e
            } catch (e: Exception) {
                currentCoroutineContext().ensureActive()
                LauncherLog.log("voices: the menu video and credits are missing", e)
                giveUp(VoiceImporter.problem(e))
                missing = true
            }
        }
        return VoiceImport.State.Done(installed, missing)
    }

    /** After a failure: the recordings wait for the switch, and what was downloaded is kept for then. */
    fun failed(problem: VoiceImport.Problem) {
        files.forgetWish(Kind.RECORDINGS)
        giveUp(problem)
    }

    /**
     * After a cancel nothing goes on by itself, and nothing is left behind. The
     * voices can be on already when there were extra recordings; turning them on
     * is what was cancelled.
     */
    fun cancelled() {
        if (what == Kind.RECORDINGS) {
            switch(false)
            files.forget(Kind.RECORDINGS)
        }
        if (what != null) {
            files.forget(Kind.MENU)
            files.leaveMenuOld()
        }
        files.discardIncoming()
    }

    private fun work(kind: Kind) {
        what = kind
        follow(kind)
    }

    private suspend fun fetch(remote: VoiceRemote) {
        download.fetch(remote)
        files.acceptDownload(remote.kind)
    }

    private suspend fun convert(then: () -> Unit = {}): Set<Kind> {
        val installed = importer.convert()
        // Cancelled in the last moment, the voices must not go on after all.
        currentCoroutineContext().ensureActive()
        then()
        files.discardIncoming()
        return installed
    }

    // A checked file that could not be converted for lack of space need not be downloaded again.
    private fun giveUp(problem: VoiceImport.Problem) {
        if (problem != VoiceImport.Problem.DAMAGED && problem != VoiceImport.Problem.NOT_RECORDINGS) files.returnDownload()
        files.discardIncoming()
    }
}
