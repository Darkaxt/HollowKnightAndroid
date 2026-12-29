// VoiceDownload — the mod's own release files, fetched from GitHub.
//
// The versions are pinned: our code is written for these recordings, and the
// size and SHA-256 of each file are known. Nothing is handed on before both
// have been checked.
//
// A download lies in voices/download-<what>.part (see VoiceFiles). Whatever
// ends it, what has arrived is kept there and the next attempt goes on from it.

package dev.silksong.launcher

import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.CoroutineScope
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.ExperimentalCoroutinesApi
import kotlinx.coroutines.async
import kotlinx.coroutines.currentCoroutineContext
import kotlinx.coroutines.delay
import kotlinx.coroutines.ensureActive
import java.io.Closeable
import java.io.File
import java.io.FileOutputStream
import java.io.IOException
import java.io.InputStream
import java.net.HttpURLConnection
import java.net.URL

internal class VoiceRemote(val kind: VoiceFiles.Kind, val url: String, val size: Long, val sha256: String) {
    companion object {
        val RECORDINGS = VoiceRemote(
            VoiceFiles.Kind.RECORDINGS,
            "https://github.com/Hallownest-Vocalized/Hallownest-Vocalized-AudioLoader/releases/download/0.0.1.2/Hallownest-Vocalized-AudioLoader.zip",
            319_579_769,
            "477617257bbe705007a4cbe3fdd7852df42258d82946dea0f98a51d34f653c28",
        )
        val MENU = VoiceRemote(
            VoiceFiles.Kind.MENU,
            "https://github.com/Hallownest-Vocalized/Hallownest-Vocalized/releases/download/0.0.1.3/HKVocal.zip",
            65_213_958,
            "8fd4326ee5f82984f14cbe52c9037e6de4cb8b370a834ff3f763ed4cd11d9df5",
        )
    }
}

internal interface VoiceNetwork {
    /** How long to wait before each new attempt after a lost connection. */
    val pauses: List<Long>

    /** Asks for [url] from byte [from] on. Throws only when there is no answer at all. */
    fun open(url: String, from: Long): Answer

    /** [from] is the first byte the server says it sends; null when it names none. */
    class Answer(val code: Int, val from: Long?, val body: InputStream, private val hangUp: () -> Unit = {}) : Closeable {
        /** Also ends a read that hangs in another thread. */
        override fun close() = hangUp()
    }
}

internal object VoiceHttps : VoiceNetwork {
    override val pauses = listOf(2_000L, 5_000L, 15_000L, 30_000L)

    private val RANGE = Regex("""bytes (\d+)-.*""")

    override fun open(url: String, from: Long): VoiceNetwork.Answer {
        val connection = URL(url).openConnection() as HttpURLConnection
        try {
            connection.connectTimeout = 30_000
            connection.readTimeout = 30_000
            // GitHub answers with a redirect. One that leaves HTTPS is not followed.
            connection.instanceFollowRedirects = true
            // See ToolchainFetcher.openRange: a range counts the bytes of the packed reply otherwise.
            connection.setRequestProperty("Accept-Encoding", "identity")
            if (from > 0) connection.setRequestProperty("Range", "bytes=$from-")
            val code = connection.responseCode
            if (connection.url.protocol != "https") throw IOException("the download left HTTPS")
            return VoiceNetwork.Answer(
                code,
                connection.getHeaderField("Content-Range")?.let { RANGE.matchEntire(it.trim()) }?.groupValues?.get(1)?.toLongOrNull(),
                if (code in 200..299) connection.inputStream else ByteArray(0).inputStream(),
                connection::disconnect,
            )
        } catch (t: Throwable) {
            connection.disconnect()
            throw t
        }
    }
}

internal class VoiceDownload(
    private val files: VoiceFiles,
    private val network: VoiceNetwork,
    private val report: (VoiceImport.Stage, Int?) -> Unit = { _, _ -> },
    /** What a cancel has to close to end a read that hangs; null when there is nothing. */
    private val opened: (Closeable?) -> Unit = {},
    private val usable: () -> Long = { files.dir.usableSpace },
) {
    /** The connection, not the file: worth another attempt. */
    private class Lost(message: String, cause: Throwable? = null) : IOException(message, cause)

    /** Fetches what is missing of [remote] and checks it. Afterwards the whole file is in its partial file. */
    suspend fun fetch(remote: VoiceRemote) {
        if (!files.dir.isDirectory && !files.dir.mkdirs()) throw IOException("cannot create ${files.dir}")
        val part = files.partial(remote.kind)
        if (part.length() > remote.size) delete(part)
        // The rest of the file, then what is in it and its converted form.
        if (usable() < remote.size - part.length() + 2 * remote.size + VoiceImporter.SPACE_TO_SPARE) {
            throw VoiceImport.Refused(VoiceImport.Problem.NO_SPACE, "not enough free space for the download")
        }
        report(VoiceImport.Stage.DOWNLOADING, VoiceImporter.percent(part.length(), remote.size))
        receiveAll(remote, part)
        val got = ToolchainFetcher.sha256(part)
        currentCoroutineContext().ensureActive()
        if (got != remote.sha256) {
            delete(part)
            throw VoiceImport.Refused(VoiceImport.Problem.WRONG_CONTENT, "expected sha256 ${remote.sha256} but got $got")
        }
    }

    private suspend fun receiveAll(remote: VoiceRemote, part: File) {
        var attempt = 0
        var furthest = part.length()
        while (part.length() < remote.size) {
            try {
                receive(remote, part)
            } catch (e: Lost) {
                currentCoroutineContext().ensureActive()
                // A long download may lose its connection often, as long as it gets on in between.
                if (part.length() >= furthest + WORTH_GOING_ON) {
                    attempt = 0
                    furthest = part.length()
                }
                LauncherLog.log("voices: the download stopped at ${part.length()} of ${remote.size} bytes: ${e.message}")
                if (attempt == network.pauses.size) throw VoiceImport.Refused(VoiceImport.Problem.NO_CONNECTION, "no connection: ${e.message}")
                delay(network.pauses[attempt++])
            }
        }
    }

    private suspend fun receive(remote: VoiceRemote, part: File) {
        var done = part.length()
        connect(remote.url, done).use { answer ->
            opened(answer)
            try {
                // A cancel before this line found nothing to close.
                currentCoroutineContext().ensureActive()
                when {
                    answer.code == 404 || answer.code == 410 ->
                        throw VoiceImport.Refused(VoiceImport.Problem.NOT_FOUND, "HTTP ${answer.code} for ${remote.url}")
                    answer.code == 200 -> done = 0
                    answer.code == 206 && answer.from == done -> Unit
                    answer.code == 206 || answer.code == 416 -> {
                        delete(part)
                        throw Lost("HTTP ${answer.code} from ${answer.from} instead of $done")
                    }
                    else -> throw Lost("HTTP ${answer.code}")
                }
                FileOutputStream(part, done > 0).use { write(answer.body, it, done, remote) }
            } finally {
                opened(null)
            }
        }
        if (part.length() > remote.size) {
            delete(part)
            throw VoiceImport.Refused(VoiceImport.Problem.WRONG_CONTENT, "the file is longer than ${remote.size} bytes")
        }
        if (part.length() < remote.size) throw Lost("the answer ended early")
    }

    private suspend fun write(body: InputStream, output: FileOutputStream, from: Long, remote: VoiceRemote) {
        val buffer = ByteArray(1 shl 16)
        var done = from
        while (done <= remote.size) {
            currentCoroutineContext().ensureActive()
            // Only the network's side: an error while writing is not a lost connection.
            val read = try {
                body.read(buffer)
            } catch (e: Exception) {
                throw Lost("the connection was lost: $e", e)
            }
            if (read < 0) return
            output.write(buffer, 0, read)
            done += read
            report(VoiceImport.Stage.DOWNLOADING, VoiceImporter.percent(done, remote.size))
        }
    }

    // Looking up a name or connecting cannot be interrupted. It is left to end by itself, so that a cancel does not wait.
    @OptIn(ExperimentalCoroutinesApi::class)
    private suspend fun connect(url: String, from: Long): VoiceNetwork.Answer {
        val opening = CoroutineScope(Dispatchers.IO).async { runCatching { network.open(url, from) } }
        val result = try {
            opening.await()
        } catch (e: CancellationException) {
            opening.invokeOnCompletion {
                runCatching { opening.getCompleted().getOrNull()?.close() }
            }
            throw e
        }
        return result.getOrElse { throw Lost("no answer: $it", it) }
    }

    private fun delete(part: File) {
        if (!part.delete() && part.exists()) throw IOException("cannot delete ${part.name}")
    }

    private companion object {
        const val WORTH_GOING_ON = 1L shl 20
    }
}
