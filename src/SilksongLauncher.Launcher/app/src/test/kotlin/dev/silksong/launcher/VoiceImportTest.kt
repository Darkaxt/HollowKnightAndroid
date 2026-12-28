package dev.silksong.launcher

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertThrows
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.util.zip.ZipEntry
import java.util.zip.ZipOutputStream

class VoiceImportTest {

    @get:Rule val folder = TemporaryFolder()

    private fun zip(vararg entries: Pair<String, ByteArray>): File = folder.newFile().also { file ->
        ZipOutputStream(file.outputStream()).use { out ->
            for ((name, content) in entries) { out.putNextEntry(ZipEntry(name)); out.write(content); out.closeEntry() }
        }
    }

    @Test fun `the largest assembly of a zip is looked at first`() {
        val recordings = ByteArray(5000) { it.toByte() }
        val working = folder.newFolder()
        val found = VoiceImport.sources(zip("readme.txt" to ByteArray(9000), "a.dll" to ByteArray(10), "b.dll" to recordings), working)
        assertEquals(2, found.size)
        assertArrayEquals(recordings, found.first().readBytes())
    }

    @Test fun `an entry cannot leave the working folder`() {
        val working = folder.newFolder()
        val found = VoiceImport.sources(zip("../../escape.dll" to ByteArray(10)), working)
        assertEquals(listOf(working), found.map { it.parentFile })
    }

    @Test fun `a bundle that holds no recordings never replaces them`() {
        val converted = folder.newFolder()
        File(converted, "bundle-0").writeBytes(ByteArray(9000))
        assertNull(VoiceImport.recordings(converted))
        val recordings = File(converted, "recordings-1").apply { writeBytes(ByteArray(10)) }
        assertEquals(recordings, VoiceImport.recordings(converted))
    }

    @Test fun `a file that is no zip is used as it is`() {
        val file = folder.newFile().apply { writeBytes("MZ and more".toByteArray()) }
        assertEquals(listOf(file), VoiceImport.sources(file, folder.newFolder()))
    }

    @Test fun `a cut off zip is damaged`() {
        val whole = zip("a.dll" to ByteArray(5000) { (it * 31).toByte() })
        val cut = folder.newFile().apply { writeBytes(whole.readBytes().copyOf(200)) }
        val refused = assertThrows(VoiceImport.Refused::class.java) { VoiceImport.sources(cut, folder.newFolder()) }
        assertEquals(VoiceImport.Problem.DAMAGED, refused.problem)
    }
}
