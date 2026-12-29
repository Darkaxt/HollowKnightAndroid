// VoiceImport — the voice recordings, made ready for the game.
//
// The recordings of Hallownest Vocalized are one Unity bundle inside a .NET
// assembly, usually inside the ZIP it is downloaded as. The game reads bundles
// from <files>/voices (see VoiceFiles for what lies there). Everything here
// treats the file as data: nothing in it is ever loaded or run.
//
// They are downloaded when the voices are turned on (VoiceSetup, VoiceDownload),
// or come from a file of the player's own. That one is copied first, because
// the place it was chosen from may be gone the next moment. From then on an
// import that is cut off starts again by itself the next time the launcher
// opens. The last step is a rename, so the earlier recordings stay in use until
// the new ones are complete.
//
// It belongs to the process and not to a screen, so leaving Settings does not
// end it; whoever shows it follows [VoiceImport.state].

package dev.silksong.launcher

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.OpenableColumns
import dev.silksong.launcher.profiles.HollowKnightProfile
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.Job
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.coroutineScope
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import kotlinx.coroutines.flow.MutableStateFlow
import kotlinx.coroutines.flow.StateFlow
import kotlinx.coroutines.launch
import java.io.Closeable
import java.io.EOFException
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.util.concurrent.atomic.AtomicBoolean
import java.util.zip.ZipException
import java.util.zip.ZipFile

object VoiceImport {

    private const val FOLDER = "voices"

    /** The exit codes of bundle-surgery's convert-voices. */
    private const val NO_BUNDLE = 3
    private const val DAMAGED = 4
    private const val TOO_LARGE = 5

    enum class Problem { NO_SPACE, NOT_RECORDINGS, DAMAGED, SOURCE_LOST, INTERRUPTED, NO_CONNECTION, NOT_FOUND, WRONG_CONTENT, OTHER }

    class Refused(val problem: Problem, message: String) : IOException(message)

    enum class Stage { DOWNLOADING, COPYING, UNPACKING, CONVERTING }

    sealed interface State {
        data object Idle : State
        /** [percent] is null when the size of the file is not known; [what] for the player's own file. */
        data class Working(val stage: Stage, val percent: Int?, val what: VoiceFiles.Kind? = null) : State
        data object Cancelling : State
        /** [menuMissing]: the voices are fine, only the menu video and credits could not be fetched. */
        data class Done(val installed: Set<VoiceFiles.Kind>, val menuMissing: Boolean = false) : State
        data class Failed(val problem: Problem, val what: VoiceFiles.Kind? = null) : State
        data object Cancelled : State

        val busy: Boolean get() = this is Working || this is Cancelling

        /** The voices go on when this ends well. */
        val turningOn: Boolean get() = this is Working && what == VoiceFiles.Kind.RECORDINGS
    }

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val running = AtomicBoolean(false)
    private val current = MutableStateFlow<State>(State.Idle)
    @Volatile private var job: Job? = null
    @Volatile private var source: Closeable? = null

    /** Replaced by tests. */
    @Volatile internal var network: VoiceNetwork = VoiceHttps

    val state: StateFlow<State> get() = current

    fun folder(context: Context): File? = context.getExternalFilesDir(null)?.let { File(it, FOLDER) }

    /** Fetches what the voices need and is not there, and switches them on once there are recordings. */
    fun download(context: Context) {
        val app = context.applicationContext
        val setup = setup(app, VoiceFiles(folder(app) ?: return))
        if (!run(setup, Stage.DOWNLOADING, { setup.prepare(asked = true) }) { setup.start() }) LauncherLog.log("voices: an import is already running")
    }

    /** Copies and converts [uri], a file of the player's own. */
    fun start(context: Context, uri: Uri) {
        val app = context.applicationContext
        val files = VoiceFiles(folder(app) ?: return)
        // The permission to read ends with the screen that asked for the file, and the copy does not.
        runCatching { app.contentResolver.takePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }
        val setup = setup(app, files)
        val started = run(setup, Stage.COPYING, { null }) {
            try {
                setup.own(chosen(app, uri))
            } finally {
                source = null
                runCatching { app.contentResolver.releasePersistableUriPermission(uri, Intent.FLAG_GRANT_READ_URI_PERMISSION) }
            }
        }
        if (!started) LauncherLog.log("voices: an import is already running")
    }

    /**
     * Goes on with what was cut off, and with menu extras that are still
     * missing. Called once when a screen opens. Returns at once; does nothing
     * when there is nothing to do.
     */
    fun resume(context: Context) {
        val app = context.applicationContext
        val files = VoiceFiles(folder(app) ?: return)
        if (running.get()) return
        val setup = setup(app, files)
        if (files.part.exists() && !files.incoming.isFile) {
            // Where it came from cannot be read any more, so the player has to choose it again.
            run(setup, Stage.COPYING, { null }) { throw Refused(Problem.INTERRUPTED, "cut off while the file was copied") }
        } else if (setup.hasWork()) {
            run(setup, if (files.incoming.isFile) Stage.CONVERTING else Stage.DOWNLOADING, { setup.prepare(asked = false) }) { setup.goOn() }
        } else {
            files.working.deleteRecursively()
        }
    }

    fun cancel() {
        val now = current.value
        if (now !is State.Working || !current.compareAndSet(now, State.Cancelling)) {
            // Only progress can have come in between.
            if (now is State.Working) cancel()
            return
        }
        job?.cancel()
        // A read from a cloud folder that hangs does not notice the cancelled job.
        val open = source ?: return
        scope.launch { runCatching { open.close() } }
    }

    private fun run(setup: VoiceSetup, stage: Stage, prepare: () -> VoiceFiles.Kind?, block: suspend () -> State.Done): Boolean {
        if (!running.compareAndSet(false, true)) return false
        current.value = State.Working(stage, if (stage == Stage.COPYING) null else 0, prepare())
        var end: State = State.Cancelled
        val work = scope.launch {
            val started = System.currentTimeMillis()
            end = try {
                block().also { LauncherLog.log("voices: ready, ${it.installed} in ${System.currentTimeMillis() - started} ms") }
            } catch (e: CancellationException) {
                throw e
            } catch (t: Throwable) {
                // A stream closed by Cancel fails like any other.
                currentCoroutineContext().ensureActive()
                LauncherLog.log("voices: the import failed", t)
                State.Failed(VoiceImporter.problem(t), setup.what)
            }
        }
        job = work
        // Here and not in the job, which never starts when it is cancelled early enough.
        work.invokeOnCompletion {
            val last = end
            runCatching {
                // Only what was cut off starts again by itself. This one came to an end:
                // trying the same file at every start would fail the same way.
                if (last is State.Failed) setup.failed(last.problem)
                if (last is State.Cancelled) setup.cancelled()
            }.onFailure { LauncherLog.log("voices: could not clean up", it) }
            current.value = last
            running.set(false)
        }
        return true
    }

    private fun report(stage: Stage, percent: Int?) {
        val now = current.value
        if (now is State.Working) current.compareAndSet(now, now.copy(stage = stage, percent = percent))
    }

    private fun follow(what: VoiceFiles.Kind?) {
        val now = current.value
        if (now is State.Working) current.compareAndSet(now, now.copy(what = what))
    }

    private fun setup(context: Context, files: VoiceFiles) = VoiceSetup(
        files,
        importer(context, files),
        VoiceDownload(files, network, ::report, { source = it }),
        isOn = { SettingsStore(context, HollowKnightProfile).voices },
        switch = { SettingsStore(context, HollowKnightProfile).voices = it },
        follow = ::follow,
    )

    private fun importer(context: Context, files: VoiceFiles) = VoiceImporter(files, ::report) { input, output, room ->
        MonoRuntime.stage(context).collect { }
        val tool = File(context.cacheDir, "voice-import").apply { mkdirs() }
        val surgery = PlayerImage.stageSurgery(tool, context.assets)
        try {
            PlayerImage.run(surgery, context, listOf("convert-voices", input.path, output.path, room.toString()))
        } catch (e: PlayerImage.SurgeryFailed) {
            when (e.code) {
                NO_BUNDLE -> Unit
                DAMAGED -> throw Refused(Problem.DAMAGED, "the file is damaged")
                TOO_LARGE -> throw Refused(Problem.NO_SPACE, "not enough free space")
                else -> throw e
            }
        }
    }

    private fun chosen(context: Context, uri: Uri): VoiceImporter.Source {
        var name = ""
        var size: Long? = null
        try {
            context.contentResolver.query(uri, arrayOf(OpenableColumns.DISPLAY_NAME, OpenableColumns.SIZE), null, null, null)?.use {
                if (it.moveToFirst()) {
                    if (!it.isNull(0)) name = it.getString(0)
                    if (!it.isNull(1)) size = it.getLong(1).takeIf { bytes -> bytes > 0 }
                }
            }
        } catch (e: Exception) {
            // Opening it tells whether it can be read; without these it is only less well described.
            LauncherLog.log("voices: the chosen file has no description", e)
        }
        return VoiceImporter.Source(name, size) {
            context.contentResolver.openInputStream(uri)?.also { source = it } ?: throw IOException("the provider gave no file")
        }
    }
}

/** The import itself, without anything of Android in it. */
internal class VoiceImporter(
    private val files: VoiceFiles,
    private val report: (VoiceImport.Stage, Int?) -> Unit = { _, _ -> },
    private val usable: () -> Long = { files.dir.usableSpace },
    /** Writes what is in a file to a folder, at most so many bytes. Nothing when it holds no bundle. */
    private val converter: suspend (input: File, output: File, room: Long) -> Unit,
) {
    class Source(val name: String, val size: Long?, val open: () -> InputStream)

    suspend fun copy(source: Source) {
        files.discardIncoming()
        // Before the space is asked for: a folder that is not there has none.
        if (!files.dir.isDirectory && !files.dir.mkdirs()) throw IOException("cannot create ${files.dir}")
        val input = reading { source.open() }
        input.use {
            // A cancel before this line found nothing to close.
            currentCoroutineContext().ensureActive()
            copy(it, source.size)
        }
        files.accept(VoiceFiles.Incoming(source.name))
    }

    private suspend fun copy(input: InputStream, size: Long?) {
        val buffer = ByteArray(1 shl 16)
        var filled = 0
        while (filled < ZIP.size) {
            val read = reading { input.read(buffer, filled, buffer.size - filled) }
            if (read < 0) break
            filled += read
        }
        // The copy and its converted form, and for a ZIP what is in it as well.
        val zip = filled >= ZIP.size && ZIP.indices.all { buffer[it] == ZIP[it] }
        checkSpace((size ?: 0L) * if (zip) 3 else 2)

        var done = 0L
        var checked = 0L
        files.part.outputStream().use { output ->
            while (filled >= 0) {
                currentCoroutineContext().ensureActive()
                output.write(buffer, 0, filled)
                done += filled
                // Not every provider knows the size beforehand.
                if (done - checked >= CHECK_EVERY) {
                    checkSpace(0)
                    checked = done
                }
                report(VoiceImport.Stage.COPYING, size?.let { percent(done, it) })
                filled = reading { input.read(buffer) }
            }
        }
        if (size != null && done < size) throw VoiceImport.Refused(VoiceImport.Problem.SOURCE_LOST, "the file ended after $done of $size bytes")
    }

    // Only the player's side: the same error while writing means something else.
    private inline fun <T> reading(read: () -> T): T = try {
        read()
    } catch (e: CancellationException) {
        throw e
    } catch (e: Exception) {
        throw VoiceImport.Refused(VoiceImport.Problem.SOURCE_LOST, "the chosen file cannot be read: $e")
    }

    private fun checkSpace(needed: Long) {
        if (usable() < needed + SPACE_TO_SPARE) throw VoiceImport.Refused(VoiceImport.Problem.NO_SPACE, "not enough free space")
    }

    /** Converts the copy and puts it in place. Until the last step nothing installed is touched. */
    suspend fun convert(): Set<VoiceFiles.Kind> {
        files.working.deleteRecursively()
        if (!files.working.mkdirs()) throw IOException("cannot create ${files.working}")
        val sources = sources(files.incoming, files.working)
        val total = sources.sumOf { it.length() }
        val outputs = sources.indices.map { File(files.working, "converted-$it") }
        // Here and not only in the watcher, which starts when it gets a turn.
        report(VoiceImport.Stage.CONVERTING, 0)
        coroutineScope {
            // The converter says nothing until it ends. What it writes is about as large as what it reads.
            val watcher = launch {
                while (true) {
                    report(VoiceImport.Stage.CONVERTING, percent(outputs.sumOf { size(it) }, total))
                    delay(PROGRESS_EVERY_MS)
                }
            }
            for ((source, output) in sources.zip(outputs)) {
                converter(source, output, (usable() - SPACE_TO_SPARE).coerceAtLeast(0))
            }
            watcher.cancel()
        }
        currentCoroutineContext().ensureActive()
        val installed = files.install(outputs.flatMap { it.listFiles().orEmpty().toList() }, files.accepted().name)
        if (installed.isEmpty()) throw VoiceImport.Refused(VoiceImport.Problem.NOT_RECORDINGS, "no recordings in this file")
        return installed
    }

    /** The files to look in: the DLLs and bundles of a ZIP, or the file itself. */
    internal suspend fun sources(file: File, working: File): List<File> {
        if (!isZip(file)) return listOf(file)
        try {
            ZipFile(file).use { zip ->
                val wanted = zip.entries().asSequence()
                    .filter { !it.isDirectory && isWanted(it.name.substringAfterLast('/')) }
                    .sortedByDescending { it.size }
                    .toList()
                val total = wanted.sumOf { it.size.coerceAtLeast(0) }
                checkSpace(total)
                report(VoiceImport.Stage.UNPACKING, 0)
                var done = 0L
                // Numbered, never named after the entry: a name in a ZIP can point anywhere.
                return wanted.mapIndexed { index, entry ->
                    File(working, "source-$index").also { out ->
                        zip.getInputStream(entry).use { input ->
                            unpack(input, out, entry.size) {
                                done += it
                                report(VoiceImport.Stage.UNPACKING, percent(done, total))
                            }
                        }
                    }
                }
            }
        } catch (e: ZipException) {
            throw VoiceImport.Refused(VoiceImport.Problem.DAMAGED, "the ZIP is damaged: ${e.message}")
        } catch (e: EOFException) {
            throw VoiceImport.Refused(VoiceImport.Problem.DAMAGED, "the ZIP ends too early: ${e.message}")
        }
    }

    private fun isWanted(name: String) =
        name.endsWith(".dll", true) || name.endsWith(".bundle", true) || !name.contains('.')

    // The space was checked against the size the ZIP states, so that is all an entry gets.
    private suspend fun unpack(input: InputStream, target: File, size: Long, written: (Int) -> Unit) =
        target.outputStream().use { output ->
            val buffer = ByteArray(1 shl 16)
            var left = size
            while (true) {
                currentCoroutineContext().ensureActive()
                val read = input.read(buffer)
                if (read < 0) break
                left -= read
                if (left < 0) throw VoiceImport.Refused(VoiceImport.Problem.DAMAGED, "a file in the ZIP is larger than it says")
                output.write(buffer, 0, read)
                written(read)
            }
        }

    private fun isZip(file: File): Boolean = file.inputStream().use { input ->
        ZIP.all { input.read() == it.toInt() }
    }

    private fun size(folder: File): Long = folder.listFiles().orEmpty().sumOf { it.length() }

    companion object {
        internal const val SPACE_TO_SPARE = 64L * 1024 * 1024
        private const val CHECK_EVERY = 16L * 1024 * 1024
        private const val PROGRESS_EVERY_MS = 500L
        private val ZIP = byteArrayOf('P'.code.toByte(), 'K'.code.toByte(), 3, 4)

        // 100 is for the end, not for a file that turned out a little larger.
        internal fun percent(done: Long, total: Long): Int = if (total <= 0) 0 else (done * 100 / total).coerceIn(0, 99).toInt()

        /** What to tell the player about [failure]. */
        internal fun problem(failure: Throwable): VoiceImport.Problem {
            val causes = generateSequence(failure) { it.cause }.take(8).toList()
            causes.filterIsInstance<VoiceImport.Refused>().firstOrNull()?.let { return it.problem }
            // The check comes first, but another app can take the space meanwhile.
            val full = causes.any { it.message.orEmpty().let { text -> "ENOSPC" in text || "No space left" in text } }
            return if (full) VoiceImport.Problem.NO_SPACE else VoiceImport.Problem.OTHER
        }
    }
}
