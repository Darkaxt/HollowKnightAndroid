package dev.silksong.launcher

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.io.IOException

class VoiceSettingsTest {

    @get:Rule val folder = TemporaryFolder()
    private val file by lazy { File(folder.root, "voices/settings.txt") }
    private val settings by lazy { VoiceSettings(file) }

    private fun write(text: String) {
        file.parentFile!!.mkdirs()
        file.writeText(text)
    }

    @Test fun `a missing or unreadable volume is the default`() {
        assertEquals(10, settings.volume)
        for (text in listOf("", "volume=", "volume=loud", "volume=11", "volume=-1", "volume=5.5", "volume", "Volume=3", "other=3")) {
            write(text)
            assertEquals(text, 10, settings.volume)
        }
    }

    @Test fun `every step of the bar is read back`() {
        for (value in 0..10) {
            settings.saveVolume(value)
            assertEquals(value, settings.volume)
        }
    }

    @Test fun `what the game wrote meanwhile is read`() {
        settings.saveVolume(3)
        write("scroll-lock=true\nvolume = 7 \n")
        assertEquals(7, settings.volume)
    }

    @Test fun `lines this side does not know are kept as they are`() {
        write("# a note\nscroll-lock=true\nvolume=4\n\nnames=Zote=Größe\nlast")
        settings.saveVolume(0)
        assertEquals("# a note\nscroll-lock=true\nvolume=0\n\nnames=Zote=Größe\nlast\n", file.readText())
    }

    @Test fun `a second volume line does not bring the old value back`() {
        write("volume=1\na=b\nvolume=2\n")
        assertEquals(2, settings.volume)
        settings.saveVolume(9)
        assertEquals("volume=9\na=b\n", file.readText())
    }

    @Test fun `reading writes nothing and saving leaves no temporary file`() {
        settings.volume
        assertTrue(!file.parentFile!!.exists())
        settings.saveVolume(5)
        assertArrayEquals(arrayOf("settings.txt"), file.parentFile!!.list())
    }

    @Test fun `settings that cannot be read are not written over`() {
        file.mkdirs()
        assertEquals(10, settings.volume)
        assertThrows(IOException::class.java) { settings.saveVolume(5) }
        assertTrue(file.isDirectory)
    }
}
