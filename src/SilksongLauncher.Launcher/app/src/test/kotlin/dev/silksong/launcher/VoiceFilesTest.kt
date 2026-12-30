package dev.silksong.launcher

import dev.silksong.launcher.VoiceFiles.Kind
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File

class VoiceFilesTest {

    @get:Rule val folder = TemporaryFolder()
    private val files by lazy { VoiceFiles(File(folder.root, "voices").apply { mkdirs() }) }

    private fun install(name: String, vararg converted: Pair<String, String>): Set<Kind> {
        val out = File(files.working, "converted-0").apply { mkdirs() }
        return files.install(converted.map { (kind, content) -> File(out, kind).apply { writeText(content) } }, name)
    }

    private fun bundles() = files.dir.list()!!.filter { it.endsWith(".bundle") }.sorted()

    @Test fun `the mod's recordings replace the ones before`() {
        assertFalse(files.hasRecordings)
        install("a.zip", "recordings-0" to "old")
        assertEquals(setOf(Kind.RECORDINGS), install("b.zip", "recordings-0" to "new"))
        assertEquals("new", File(files.dir, "recordings.bundle").readText())
        assertTrue(files.hasRecordings)
        assertEquals(3L, files.installed().single().bytes)
    }

    @Test fun `added recordings stay beside the main file and the newest comes last`() {
        install("main.zip", "recordings-0" to "main")
        install("zote.zip", "lines-0" to "first")
        assertEquals(setOf(Kind.ADDED), install("another.dll", "lines-0" to "second"))
        assertEquals(listOf("added-0001-zote.bundle", "added-0002-another.bundle", "recordings.bundle"), bundles())
        assertEquals(listOf("", "zote", "another"), files.installed().map { it.name })
    }

    @Test fun `the same added file is there once and wins again`() {
        install("zote.zip", "lines-0" to "first")
        install("other.zip", "lines-0" to "other")
        install("zote.zip", "lines-0" to "first")
        assertEquals(listOf("added-0002-other.bundle", "added-0003-zote.bundle"), bundles())
        // The same length is not the same recording.
        install("zote.zip", "lines-0" to "FIRST")
        assertEquals(3, bundles().size)
    }

    @Test fun `a file name cannot lead out of the folder`() {
        install("../../evil/na:me.zip", "lines-0" to "x")
        install("", "lines-0" to "y")
        assertEquals(listOf(files.dir, files.dir), files.installed().flatMap { it.files }.map { it.parentFile })
        assertEquals("recordings", files.installed().last().name)
    }

    @Test fun `the menu extras are replaced as a whole and are no recordings`() {
        install("HKVocal.zip", "credits-0" to "scene", "bundle-1" to "mixer", "video-2" to "old video")
        assertEquals(setOf(Kind.MENU), install("HKVocal.zip", "credits-0" to "scene", "video-1" to "video"))
        val extras = File(files.dir, "extras").listFiles()!!.filter { it.name != "pictures.txt" }
        assertEquals(setOf("scene", "video"), extras.map { it.readText() }.toSet())
        assertTrue(extras.all { it.name.endsWith(".bundle") })
        assertFalse(files.hasRecordings)
    }

    private fun extra(name: String) = File(files.dir, "extras/$name")

    @Test fun `the pictures come with the credits under the names they have in the mod`() {
        install("HKVocal.zip", "credits-0" to "scene", "picture-Pale_Lurker_Flower_Idle.png" to "idle", "picture-Title.png" to "title")
        assertEquals("idle", extra("Pale_Lurker_Flower_Idle.png").readText())
        assertEquals("title", extra("Title.png").readText())
        assertTrue(files.hasMenu)
        assertEquals(14L, files.installed().single().bytes)
        files.remove(files.installed())
        assertFalse(File(files.dir, "extras").exists())
    }

    @Test fun `pictures without the credits and names that are none are left out`() {
        assertEquals(emptySet<Kind>(), install("other.zip", "picture-Title.png" to "theirs"))
        assertFalse(File(files.dir, "extras").exists())
        install("HKVocal.zip", "credits-0" to "scene", "picture-..png" to "a", "picture-a b.png" to "b", "picture-a.exe" to "c")
        assertEquals(1, files.installed().single().files.size)
        // The mod had none: that is an answer, and nothing is fetched for it again.
        assertTrue(files.hasMenu)
        assertFalse(files.menuIsOld)
    }

    @Test fun `extras from before the pictures are old until they are replaced or left as they are`() {
        extra("a.bundle").apply { parentFile!!.mkdirs() }.writeText("scene")
        assertFalse(files.hasMenu)
        assertTrue(files.menuIsOld)
        files.leaveMenuOld()
        assertFalse(files.hasMenu || files.menuIsOld)
        assertEquals(listOf(Kind.MENU), files.installed().map { it.kind })
        install("HKVocal.zip", "credits-0" to "scene")
        assertTrue(files.hasMenu)
    }

    @Test fun `bundles of something else change nothing`() {
        install("a.zip", "recordings-0" to "mine")
        assertEquals(emptySet<Kind>(), install("other.zip", "bundle-0" to "a mod", "video-1" to "its video"))
        assertEquals("mine", File(files.dir, "recordings.bundle").readText())
        assertFalse(File(files.dir, "extras").exists())
    }

    @Test fun `one part or everything can be removed and the settings stay`() {
        val settings = File(files.dir, "settings.txt").apply { writeText("volume=4\n") }
        install("a.zip", "recordings-0" to "main", "lines-1" to "added", "credits-2" to "scene")
        files.remove(files.installed().filter { it.kind == Kind.ADDED })
        assertEquals(listOf(Kind.RECORDINGS, Kind.MENU), files.installed().map { it.kind })
        files.remove(files.installed())
        assertEquals(emptyList<Kind>(), files.installed().map { it.kind })
        assertFalse(files.hasRecordings)
        assertFalse(File(files.dir, "extras").exists())
        assertEquals("volume=4\n", settings.readText())
    }

    @Test fun `a download outlives an import and ends when it is there or removed`() {
        for (kind in listOf(Kind.RECORDINGS, Kind.MENU)) {
            files.want(kind)
            files.partial(kind).writeText("half")
        }
        files.discardIncoming()
        val next = VoiceFiles(files.dir)
        assertTrue(next.wants(Kind.RECORDINGS) && next.wants(Kind.MENU))
        assertEquals("half", next.partial(Kind.MENU).readText())

        install("own.dll", "recordings-0" to "mine")
        assertFalse(files.wants(Kind.RECORDINGS))
        assertFalse(files.partial(Kind.RECORDINGS).exists())
        assertTrue(files.wants(Kind.MENU))

        files.remove(files.installed())
        assertFalse(files.wants(Kind.MENU))
        assertFalse(files.partial(Kind.MENU).exists())
    }
}
