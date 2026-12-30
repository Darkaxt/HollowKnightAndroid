package dev.silksong.launcher

import dev.silksong.launcher.VoiceFiles.Kind
import dev.silksong.launcher.VoiceImport.Problem
import dev.silksong.launcher.VoiceImport.Stage
import dev.silksong.launcher.VoiceImport.State
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import kotlinx.coroutines.withTimeout
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config
import java.io.Closeable
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.security.MessageDigest
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch

/** From the switch to the installed files, with a stand-in for the network and for the converter. */
@RunWith(RobolectricTestRunner::class)
@Config(sdk = [28])
class VoiceSetupTest {

    @get:Rule val folder = TemporaryFolder()
    private val files by lazy { VoiceFiles(File(folder.root, "voices")) }

    private val sound = "recordings-0 ".toByteArray() + ByteArray(200_000) { 'a'.code.toByte() }
    private val scene = "credits-0 scene".toByteArray()
    private val recordings = remote(Kind.RECORDINGS, sound)
    private val menu = remote(Kind.MENU, scene)

    private var on = false
    private var room = Long.MAX_VALUE / 8
    private var converted = 0
    private val progress = CopyOnWriteArrayList<Pair<Stage, Int?>>()
    private val asked = CopyOnWriteArrayList<Pair<Kind, Long>>()
    @Volatile private var opened: Closeable? = null

    /** What the server does with the request of that number for that file; the usual when it says null. */
    private var server: (kind: Kind, from: Long, request: Int) -> VoiceNetwork.Answer? = { _, _, _ -> null }

    private val network = object : VoiceNetwork {
        override val pauses = listOf(0L, 0L, 0L)
        override fun open(url: String, from: Long): VoiceNetwork.Answer {
            val kind = if (url == recordings.url) Kind.RECORDINGS else Kind.MENU
            asked += kind to from
            return server(kind, from, asked.count { it.first == kind }) ?: whole(kind, from)
        }
    }

    private fun content(kind: Kind) = if (kind == Kind.RECORDINGS) sound else scene

    private fun whole(kind: Kind, from: Long) = part(kind, from, content(kind).size)

    /** Ends without an error at [to], as a lost connection can. */
    private fun part(kind: Kind, from: Long, to: Int) =
        VoiceNetwork.Answer(if (from > 0) 206 else 200, from.takeIf { it > 0 }, content(kind).copyOfRange(from.toInt(), to).inputStream())

    private fun code(number: Int) = VoiceNetwork.Answer(number, null, ByteArray(0).inputStream())

    private fun remote(kind: Kind, content: ByteArray) = VoiceRemote(
        kind,
        "https://example.invalid/$kind",
        content.size.toLong(),
        MessageDigest.getInstance("SHA-256").digest(content).joinToString("") { "%02x".format(it) },
    )

    private fun setup() = VoiceSetup(
        files,
        VoiceImporter(files, { stage, percent -> progress += stage to percent }, { room }) { input, output, _ ->
            converted++
            output.mkdirs()
            File(output, input.readText().substringBefore(' ')).writeBytes(input.readBytes())
        },
        VoiceDownload(files, network, { stage, percent -> progress += stage to percent }, { opened = it }, { room }),
        isOn = { on },
        switch = { on = it },
        recordings = recordings,
        menu = menu,
    )

    /** Runs to the end the way VoiceImport does. */
    private fun play(asked: Boolean = true): State = runBlocking {
        val setup = setup()
        setup.prepare(asked)
        try {
            if (asked) setup.start() else setup.goOn()
        } catch (e: VoiceImport.Refused) {
            setup.failed(e.problem)
            State.Failed(e.problem, setup.what)
        }
    }

    private fun installOwn(name: String) {
        files.dir.mkdirs()
        File(files.dir, name).writeText("mine")
    }

    private fun kinds() = files.installed().map { it.kind }

    private fun assertNothingLeft() =
        assertEquals(emptyList<String>(), files.dir.list()!!.filter { !it.endsWith(".bundle") && it != "extras" })

    /** Answers with the first [bytes] and then hangs until it is closed. */
    private fun hanging(kind: Kind, bytes: Int, reading: CompletableDeferred<Unit>): VoiceNetwork.Answer {
        val closed = CountDownLatch(1)
        var left = bytes
        val body = object : InputStream() {
            override fun read(): Int = throw UnsupportedOperationException()
            override fun read(b: ByteArray, off: Int, len: Int): Int {
                if (left > 0) return minOf(len, left).also { content(kind).copyInto(b, off, bytes - left, bytes - left + it); left -= it }
                reading.complete(Unit)
                closed.await()
                throw IOException("closed")
            }
        }
        return VoiceNetwork.Answer(200, null, body) { closed.countDown() }
    }

    /** Stops in the middle of [kind]. Without [byPlayer] it is the app that was closed. */
    private fun stopDuring(kind: Kind, bytes: Int, byPlayer: Boolean) = runBlocking<Unit> {
        val reading = CompletableDeferred<Unit>()
        server = { asked, _, _ -> if (asked == kind) hanging(kind, bytes, reading) else null }
        val setup = setup()
        setup.prepare(asked = true)
        val job = launch(Dispatchers.IO) { setup.start() }
        withTimeout(10_000) {
            reading.await()
            job.cancel()
            opened!!.close()
            job.join()
        }
        if (byPlayer) setup.cancelled()
        server = { _, _, _ -> null }
        asked.clear()
    }

    // ── success ────────────────────────────────────────────────────────────

    @Test fun `the recordings come first and are on before the menu extras are fetched`() {
        var onBefore = false
        server = { kind, _, _ ->
            if (kind == Kind.MENU) onBefore = on && files.hasMain
            null
        }
        assertEquals(State.Done(setOf(Kind.RECORDINGS, Kind.MENU)), play())
        assertTrue(onBefore)
        assertEquals(listOf(Kind.RECORDINGS to 0L, Kind.MENU to 0L), asked.toList())
        assertEquals(listOf(Kind.RECORDINGS, Kind.MENU), kinds())
        assertEquals(Stage.DOWNLOADING, progress.first().first)
        assertTrue(progress.all { it.second in 0..99 })
        assertNothingLeft()
        assertFalse(setup().hasWork())
    }

    // ── the connection ─────────────────────────────────────────────────────

    @Test fun `a lost connection goes on where it stopped`() {
        server = { kind, from, request ->
            when {
                kind == Kind.MENU -> null
                request == 1 -> part(kind, from, 70_000)
                request == 2 -> throw IOException("no route")
                else -> null
            }
        }
        assertEquals(State.Done(setOf(Kind.RECORDINGS, Kind.MENU)), play())
        assertEquals(listOf(0L, 70_000L, 70_000L), asked.filter { it.first == Kind.RECORDINGS }.map { it.second })
    }

    @Test fun `a server that ignores the range starts the file over`() {
        server = { kind, from, request ->
            when {
                kind == Kind.MENU -> null
                request == 1 -> part(kind, from, 70_000)
                else -> whole(kind, 0)
            }
        }
        assertEquals(State.Done(setOf(Kind.RECORDINGS, Kind.MENU)), play())
        assertEquals(sound.size.toLong(), File(files.dir, "recordings.bundle").length())
    }

    @Test fun `a range from another place starts the file over`() {
        server = { kind, from, request ->
            when {
                kind == Kind.MENU -> null
                request == 1 -> part(kind, from, 70_000)
                request == 2 -> part(kind, from - 1, sound.size)
                else -> null
            }
        }
        assertEquals(State.Done(setOf(Kind.RECORDINGS, Kind.MENU)), play())
        assertEquals(listOf(0L, 70_000L, 0L), asked.filter { it.first == Kind.RECORDINGS }.map { it.second })
    }

    @Test fun `without a connection it gives up and only the switch goes on from there`() {
        server = { kind, from, request -> if (request == 1) part(kind, from, 70_000) else throw IOException("no route") }
        assertEquals(State.Failed(Problem.NO_CONNECTION, Kind.RECORDINGS), play())
        assertEquals(1 + network.pauses.size, asked.size)
        assertFalse(on)
        assertFalse(setup().hasWork())
        assertEquals(70_000L, files.partial(Kind.RECORDINGS).length())

        asked.clear()
        server = { _, _, _ -> null }
        assertEquals(State.Done(setOf(Kind.RECORDINGS, Kind.MENU)), play())
        assertEquals(Kind.RECORDINGS to 70_000L, asked.first())
        assertTrue(on)
    }

    @Test fun `a partial file that is too long starts over`() {
        files.dir.mkdirs()
        files.partial(Kind.RECORDINGS).writeBytes(ByteArray(sound.size + 1))
        play()
        assertEquals(Kind.RECORDINGS to 0L, asked.first())
        assertTrue(on)
    }

    // ── what is refused ────────────────────────────────────────────────────

    @Test fun `a file that is gone is not asked for again`() {
        for (number in listOf(404, 410)) {
            asked.clear()
            server = { _, _, _ -> code(number) }
            assertEquals(State.Failed(Problem.NOT_FOUND, Kind.RECORDINGS), play())
            assertEquals(1, asked.size)
            assertFalse(on)
        }
    }

    @Test fun `wrong content is deleted and never converted`() {
        val other = sound.copyOf().also { it[sound.size - 1] = 'b'.code.toByte() }
        for (wrong in listOf(other, sound + 1.toByte())) {
            server = { _, _, _ -> VoiceNetwork.Answer(200, null, wrong.inputStream()) }
            assertEquals(State.Failed(Problem.WRONG_CONTENT, Kind.RECORDINGS), play())
            assertEquals(0, converted)
            assertFalse(files.partial(Kind.RECORDINGS).exists())
            assertFalse(on)
        }
    }

    @Test fun `the space is checked before anything is downloaded`() {
        room = VoiceImporter.SPACE_TO_SPARE + 3 * recordings.size - 1
        assertEquals(State.Failed(Problem.NO_SPACE, Kind.RECORDINGS), play())
        assertEquals(0, asked.size)
        // What has arrived needs no more space.
        files.partial(Kind.RECORDINGS).writeBytes(sound.copyOf(1))
        assertEquals(State.Done(setOf(Kind.RECORDINGS, Kind.MENU)), play())
    }

    // ── the menu extras ────────────────────────────────────────────────────

    @Test fun `without the menu extras the voices are on and the next opening tries again`() {
        server = { kind, _, _ -> if (kind == Kind.MENU) code(404) else null }
        assertEquals(State.Done(setOf(Kind.RECORDINGS), menuMissing = true), play())
        assertTrue(on)
        assertEquals(listOf(Kind.RECORDINGS), kinds())

        asked.clear()
        assertTrue(setup().hasWork())
        assertEquals(State.Done(emptySet(), menuMissing = true), play(asked = false))
        assertEquals(1, asked.size)

        on = false
        assertFalse(setup().hasWork())
        on = true
        server = { _, _, _ -> null }
        assertEquals(State.Done(setOf(Kind.MENU)), play(asked = false))
        assertFalse(setup().hasWork())
    }

    @Test fun `what was cancelled or removed does not come back by itself`() {
        stopDuring(Kind.MENU, 5, byPlayer = true)
        assertTrue(on)
        assertEquals(listOf(Kind.RECORDINGS), kinds())
        assertFalse(setup().hasWork())
        assertNothingLeft()

        play()
        files.remove(files.installed().filter { it.kind == Kind.MENU })
        assertFalse(setup().hasWork())
    }

    private fun installOldMenu() {
        installOwn("recordings.bundle")
        File(files.dir, "extras").mkdirs()
        File(files.dir, "extras/converted-0-credits-0.bundle").writeText("old")
    }

    @Test fun `extras without the pictures are fetched again by themselves and only once`() {
        installOldMenu()
        assertFalse(setup().hasWork())
        on = true
        assertTrue(setup().hasWork())
        assertEquals(State.Done(setOf(Kind.MENU)), play(asked = false))
        assertEquals(listOf(Kind.MENU to 0L), asked.toList())
        assertEquals("mine", File(files.dir, "recordings.bundle").readText())
        assertTrue(files.hasMenu)
        assertFalse(setup().hasWork())
    }

    @Test fun `without a connection the extras that are there stay and are tried again`() {
        installOldMenu()
        on = true
        server = { _, _, _ -> code(404) }
        assertEquals(State.Done(emptySet(), menuMissing = true), play(asked = false))
        assertEquals("old", File(files.dir, "extras/converted-0-credits-0.bundle").readText())
        assertTrue(setup().hasWork())
    }

    @Test fun `cancelled they do not come back by themselves but with the switch`() {
        installOldMenu()
        on = true
        stopDuring(Kind.MENU, 5, byPlayer = true)
        assertFalse(setup().hasWork())
        assertEquals(State.Done(setOf(Kind.MENU)), play())
        assertTrue(files.hasMenu)
    }

    // ── cancelled or closed ────────────────────────────────────────────────

    @Test fun `a cancel ends a read that hangs and leaves nothing`() {
        installOwn("added-0001-zote.bundle")
        on = true
        stopDuring(Kind.RECORDINGS, 70_000, byPlayer = true)
        assertFalse(on)
        assertEquals(listOf(Kind.ADDED), kinds())
        assertFalse(setup().hasWork())
        assertNothingLeft()
    }

    @Test fun `a cancel does not wait for a server that does not answer`() = runBlocking<Unit> {
        val connecting = CompletableDeferred<Unit>()
        val closed = CompletableDeferred<Unit>()
        val answer = CountDownLatch(1)
        server = { _, _, _ ->
            connecting.complete(Unit)
            answer.await()
            VoiceNetwork.Answer(200, null, sound.inputStream()) { closed.complete(Unit) }
        }
        val job = launch(Dispatchers.IO) { setup().start() }
        try {
            withTimeout(10_000) {
                connecting.await()
                job.cancelAndJoin()
            }
        } finally {
            answer.countDown()
        }
        // The late answer is not left open.
        withTimeout(10_000) { closed.await() }
    }

    @Test fun `closed while downloading it goes on by itself at the next opening`() {
        stopDuring(Kind.RECORDINGS, 70_000, byPlayer = false)
        assertFalse(on)
        assertTrue(setup().hasWork())
        assertEquals(State.Done(setOf(Kind.RECORDINGS, Kind.MENU)), play(asked = false))
        assertEquals(Kind.RECORDINGS to 70_000L, asked.first())
        assertTrue(on)
    }

    @Test fun `closed while converting nothing is downloaded again`() {
        files.dir.mkdirs()
        files.want(Kind.RECORDINGS)
        files.partial(Kind.RECORDINGS).writeBytes(sound)
        files.acceptDownload(Kind.RECORDINGS)
        assertTrue(setup().hasWork())
        assertEquals(Kind.RECORDINGS, setup().prepare(asked = false))
        assertEquals(State.Done(setOf(Kind.RECORDINGS)), play(asked = false))
        assertEquals(0, asked.size)
        assertTrue(on)
        assertNothingLeft()
    }

    // ── the player's own files ─────────────────────────────────────────────

    @Test fun `own recordings are kept and only the menu extras are fetched`() {
        installOwn("recordings.bundle")
        assertEquals(State.Done(setOf(Kind.MENU)), run { on = true; play() })
        assertEquals(listOf(Kind.MENU to 0L), asked.toList())
        assertEquals("mine", File(files.dir, "recordings.bundle").readText())
    }

    @Test fun `a file of the player's own does not touch the switch`() {
        val setup = setup()
        val source = VoiceImporter.Source("own.dll", sound.size.toLong()) { sound.inputStream() }
        assertEquals(State.Done(setOf(Kind.RECORDINGS)), runBlocking { setup.own(source) })
        assertFalse(on)
        assertEquals(0, asked.size)
        assertNothingLeft()
    }
}
