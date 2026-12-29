package dev.silksong.launcher

import dev.silksong.launcher.VoiceFiles.Kind
import dev.silksong.launcher.VoiceImport.Problem
import dev.silksong.launcher.VoiceImport.Stage
import kotlinx.coroutines.CompletableDeferred
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.awaitCancellation
import kotlinx.coroutines.cancelAndJoin
import kotlinx.coroutines.launch
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.ByteArrayInputStream
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

class VoiceImportTest {

    @get:Rule val folder = TemporaryFolder()
    private val files by lazy { VoiceFiles(File(folder.root, "voices")) }
    private val main get() = File(files.dir, "recordings.bundle")
    private var room = Long.MAX_VALUE / 8
    private val progress = mutableListOf<Pair<Stage, Int?>>()

    /** Stands for the converter: what it finds in a file is what the file says. */
    private var converter: suspend (File, File, Long) -> Unit = { input, output, _ ->
        output.mkdirs()
        File(output, input.readText().substringBefore(' ')).writeBytes(input.readBytes())
    }

    private fun importer() = VoiceImporter(files, { stage, percent -> synchronized(progress) { progress += stage to percent } }, { room }) { input, output, most ->
        converter(input, output, most)
    }

    private fun source(content: ByteArray, size: Long? = content.size.toLong(), name: String = "file.dll") =
        VoiceImporter.Source(name, size) { ByteArrayInputStream(content) }

    private fun zip(vararg entries: Pair<String, ByteArray>): File = folder.newFile().also { file ->
        ZipOutputStream(file.outputStream()).use { out ->
            for ((name, content) in entries) { out.putNextEntry(ZipEntry(name)); out.write(content); out.closeEntry() }
        }
    }

    private fun sources(file: File, working: File = folder.newFolder()) = runBlocking { importer().sources(file, working) }

    private fun import(source: VoiceImporter.Source) = runBlocking {
        importer().copy(source, false)
        importer().convert()
    }

    private fun refused(block: () -> Unit) = assertThrows(VoiceImport.Refused::class.java) { block() }.problem

    // ── what is looked at ──────────────────────────────────────────────────

    @Test fun `the largest assembly of a zip is looked at first`() {
        val recordings = ByteArray(5000) { it.toByte() }
        val found = sources(zip("readme.txt" to ByteArray(9000), "a.dll" to ByteArray(10), "b.dll" to recordings))
        assertEquals(2, found.size)
        assertArrayEquals(recordings, found.first().readBytes())
    }

    @Test fun `an entry cannot leave the working folder`() {
        val working = folder.newFolder()
        val found = sources(zip("../../escape.dll" to ByteArray(10)), working)
        assertEquals(listOf(working), found.map { it.parentFile })
    }

    @Test fun `a file that is no zip is used as it is`() {
        val file = folder.newFile().apply { writeBytes("MZ and more".toByteArray()) }
        assertEquals(listOf(file), sources(file))
    }

    @Test fun `a cut off zip is damaged`() {
        val whole = zip("a.dll" to ByteArray(5000) { (it * 31).toByte() })
        val cut = folder.newFile().apply { writeBytes(whole.readBytes().copyOf(200)) }
        assertEquals(Problem.DAMAGED, refused { sources(cut) })
    }

    // ── kinds of files ─────────────────────────────────────────────────────

    @Test fun `every kind of file is recognised by what the converter finds in it`() {
        assertEquals(setOf(Kind.RECORDINGS), import(source("recordings-0 main".toByteArray(), name = "photo.jpg")))
        assertEquals(setOf(Kind.ADDED), import(source("lines-0 a few".toByteArray())))
        assertEquals(setOf(Kind.MENU), import(source(zip("HKVocal.dll" to "credits-0 menu".toByteArray()).readBytes())))
        assertEquals("recordings-0 main", main.readText())
        assertEquals(3, files.installed().size)
    }

    @Test fun `another kind of file and one without a bundle are refused`() {
        import(source("recordings-0 mine".toByteArray()))
        assertEquals(Problem.NOT_RECORDINGS, refused { import(source("bundle-0 other".toByteArray())) })
        converter = { _, _, _ -> }
        assertEquals(Problem.NOT_RECORDINGS, refused { import(source(ByteArray(0), size = null)) })
        assertEquals("recordings-0 mine", main.readText())
    }

    // ── errors ─────────────────────────────────────────────────────────────

    @Test fun `the space is checked before anything is copied`() {
        val plain = ByteArray(1000)
        val zipped = zip("a.dll" to ByteArray(10)).readBytes()
        room = VoiceImporter.SPACE_TO_SPARE + 2 * plain.size - 1
        assertEquals(Problem.NO_SPACE, refused { import(source(plain)) })
        room = VoiceImporter.SPACE_TO_SPARE + 3 * zipped.size - 1
        assertEquals(Problem.NO_SPACE, refused { import(source(zipped)) })
        assertFalse(files.part.exists())
        room = VoiceImporter.SPACE_TO_SPARE + 3 * zipped.size
        runBlocking { importer().copy(source(zipped), false) }
        assertTrue(files.incoming.isFile)
    }

    @Test fun `a device that fills up meanwhile is told from other errors`() {
        assertEquals(Problem.NO_SPACE, VoiceImporter.problem(IOException("write failed", IOException("ENOSPC (No space left on device)"))))
        assertEquals(Problem.OTHER, VoiceImporter.problem(IOException("something else")))
        assertEquals(Problem.DAMAGED, VoiceImporter.problem(IOException(VoiceImport.Refused(Problem.DAMAGED, "x"))))
    }

    @Test fun `a source that disconnects has its own error and keeps the earlier recordings`() {
        import(source("recordings-0 mine".toByteArray()))
        val content = ByteArray(200_000)
        val breaking = object : InputStream() {
            var left = 100_000
            override fun read(): Int = if (left-- > 0) 1 else throw IOException("connection reset")
            override fun read(b: ByteArray, off: Int, len: Int): Int {
                if (left <= 0) throw IOException("connection reset")
                return minOf(len, left).also { left -= it }
            }
        }
        val lost = listOf(
            VoiceImporter.Source("a", 200_000) { breaking },
            VoiceImporter.Source("a", null) { throw SecurityException("no permission") },
            source(content, size = 200_001), // ended early without an error
        )
        for (source in lost) {
            assertEquals(Problem.SOURCE_LOST, refused { import(source) })
            assertFalse(files.incoming.exists())
        }
        assertEquals("recordings-0 mine", main.readText())
    }

    @Test fun `a failed conversion keeps the earlier recordings`() {
        import(source("recordings-0 mine".toByteArray()))
        converter = { _, output, _ ->
            output.mkdirs()
            File(output, "recordings-0").writeText("half")
            throw VoiceImport.Refused(Problem.DAMAGED, "damaged")
        }
        assertEquals(Problem.DAMAGED, refused { import(source("recordings-0 new".toByteArray())) })
        assertEquals("recordings-0 mine", main.readText())
    }

    // ── cancel, interruption, progress ─────────────────────────────────────

    @Test fun `cancelled while converting nothing installed changes and nothing is left`() = runBlocking {
        importer().copy(source("recordings-0 mine".toByteArray()), false)
        importer().convert()
        importer().copy(source("recordings-0 new".toByteArray()), false)
        val converting = CompletableDeferred<Unit>()
        converter = { _, output, _ ->
            output.mkdirs()
            File(output, "0.part").writeText("half")
            converting.complete(Unit)
            awaitCancellation()
        }
        val job = launch(Dispatchers.IO) { importer().convert() }
        converting.await()
        job.cancelAndJoin()
        files.discardIncoming()
        assertEquals("recordings-0 mine", main.readText())
        assertArrayEquals(arrayOf("recordings.bundle"), files.dir.list())
    }

    @Test fun `cancelled while copying the import never becomes complete`() = runBlocking {
        val reading = CompletableDeferred<Unit>()
        val endless = object : InputStream() {
            override fun read(): Int = 1
            override fun read(b: ByteArray, off: Int, len: Int): Int = len.also { reading.complete(Unit); Thread.sleep(1) }
        }
        val job = launch(Dispatchers.IO) { importer().copy(VoiceImporter.Source("a", null) { endless }, true) }
        reading.await()
        job.cancelAndJoin()
        assertFalse(files.incoming.exists())
    }

    @Test fun `an import cut off while converting starts again from the copy`() = runBlocking {
        importer().copy(source("lines-0 zote".toByteArray(), name = "Zote.dll"), true)
        // What a killed process leaves behind.
        File(files.working, "converted-0").mkdirs()
        File(files.working, "converted-0/recordings-9").writeText("half")
        val next = VoiceFiles(files.dir)
        assertTrue(next.accepted().turnOn)
        assertEquals(setOf(Kind.ADDED), importer().convert())
        assertEquals(listOf("Zote"), next.installed().map { it.name })
        next.discardIncoming()
        assertArrayEquals(arrayOf("added-0001-Zote.bundle"), files.dir.list())
    }

    @Test fun `progress is shown for each stage and is unknown without a size`() {
        import(source(zip("a.dll" to "recordings-0 x".toByteArray()).readBytes()))
        assertEquals(listOf(Stage.COPYING, Stage.UNPACKING, Stage.CONVERTING), progress.map { it.first }.distinct())
        assertTrue(progress.all { it.second in 0..99 })
        progress.clear()
        import(source("recordings-0 x".toByteArray(), size = null))
        assertEquals(null, progress.first().second)
    }
}
