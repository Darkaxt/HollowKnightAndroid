// VoiceImport — the voice recordings the player supplied, made ready for the game.
//
// The recordings of Hallownest Vocalized are one Unity bundle inside a .NET
// assembly, usually inside the ZIP it is downloaded as. The game reads bundles
// from <files>/voices. Everything here treats the file as data: nothing in it
// is ever loaded or run.
//
//   voices/incoming            the player's file, copied but not converted yet
//   voices/working/            unpacked and converted parts; thrown away
//   voices/recordings.bundle   what the game plays
//
// The last step is a rename, so the earlier recordings stay in use until the
// new ones are complete, and an import that was cut off starts again from
// "incoming" the next time the launcher opens.

package dev.silksong.launcher

import android.content.Context
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.SupervisorJob
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException
import java.util.concurrent.atomic.AtomicBoolean
import java.util.zip.ZipFile

object VoiceImport {

    private const val FOLDER = "voices"
    private const val INCOMING = "incoming"
    private const val WORKING = "working"
    private const val RECORDINGS = "recordings.bundle"

    /** The exit codes of bundle-surgery's convert-voices. */
    private const val NO_BUNDLE = 3
    private const val DAMAGED = 4

    enum class Problem { NO_SPACE, NOT_RECORDINGS, DAMAGED }

    class Refused(val problem: Problem, message: String) : IOException(message)

    private val scope = CoroutineScope(SupervisorJob() + Dispatchers.IO)
    private val running = AtomicBoolean(false)

    private fun folder(context: Context): File? = context.getExternalFilesDir(null)?.let { File(it, FOLDER) }

    /** Finishes an import that was cut off. Returns at once; does nothing when there is none. */
    fun resume(context: Context) {
        val app = context.applicationContext
        val dir = folder(app) ?: return
        if (!File(dir, INCOMING).isFile || !running.compareAndSet(false, true)) return
        scope.launch {
            try {
                convert(app, dir)
            } catch (e: CancellationException) {
                throw e
            } catch (t: Throwable) {
                LauncherLog.log("voices: the import failed", t)
            } finally {
                running.set(false)
            }
        }
    }

    private suspend fun convert(context: Context, dir: File) = withContext(Dispatchers.IO) {
        val incoming = File(dir, INCOMING)
        val working = File(dir, WORKING)
        val started = System.currentTimeMillis()
        LauncherLog.log("voices: converting ${incoming.length()} bytes")
        working.deleteRecursively()
        if (!working.mkdirs()) throw IOException("cannot create $working")
        try {
            val sources = sources(incoming, working)
            // Unpacked, the recordings are about as large as they were packed.
            if (dir.usableSpace < sources.sumOf { it.length() } + SPACE_TO_SPARE) {
                throw Refused(Problem.NO_SPACE, "not enough free space")
            }
            val tool = File(context.cacheDir, "voice-import").apply { mkdirs() }
            MonoRuntime.stage(context).collect { }
            val surgery = PlayerImage.stageSurgery(tool, context.assets)
            val converted = sources.withIndex().firstNotNullOfOrNull { (index, source) ->
                val out = File(working, "converted-$index")
                try {
                    PlayerImage.run(surgery, context, listOf("convert-voices", source.path, out.path))
                    out.listFiles().orEmpty().maxByOrNull { it.length() }
                } catch (e: PlayerImage.SurgeryFailed) {
                    when (e.code) {
                        NO_BUNDLE -> null
                        DAMAGED -> throw Refused(Problem.DAMAGED, "the file is damaged")
                        else -> throw e
                    }
                }
            } ?: throw Refused(Problem.NOT_RECORDINGS, "no recordings in this file")
            val target = File(dir, RECORDINGS)
            if (!converted.renameTo(target)) throw IOException("rename to $target")
            incoming.delete()
            LauncherLog.log("voices: ready, ${target.length()} bytes in ${System.currentTimeMillis() - started} ms")
        } catch (e: Refused) {
            // Trying the same file again would end the same way.
            incoming.delete()
            throw e
        } finally {
            working.deleteRecursively()
        }
    }

    /** The files to look in: the DLLs and bundles of a ZIP, or the file itself. */
    internal fun sources(file: File, working: File): List<File> {
        if (!isZip(file)) return listOf(file)
        try {
            ZipFile(file).use { zip ->
                val wanted = zip.entries().asSequence()
                    .filter { !it.isDirectory && (it.name.endsWith(".dll", true) || !it.name.substringAfterLast('/').contains('.')) }
                    .sortedByDescending { it.size }
                    .toList()
                if (working.usableSpace < wanted.sumOf { it.size.coerceAtLeast(0) } + SPACE_TO_SPARE) {
                    throw Refused(Problem.NO_SPACE, "not enough free space")
                }
                // Numbered, never named after the entry: a name in a ZIP can point anywhere.
                return wanted.mapIndexed { index, entry ->
                    File(working, "source-$index").also { out ->
                        zip.getInputStream(entry).use { input -> out.outputStream().use { input.copyTo(it) } }
                    }
                }
            }
        } catch (e: java.util.zip.ZipException) {
            throw Refused(Problem.DAMAGED, "the ZIP is damaged: ${e.message}")
        }
    }

    private fun isZip(file: File): Boolean = file.inputStream().use { input ->
        input.read() == 'P'.code && input.read() == 'K'.code && input.read() == 3 && input.read() == 4
    }

    private const val SPACE_TO_SPARE = 64L * 1024 * 1024
}
