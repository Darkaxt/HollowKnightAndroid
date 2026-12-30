package dev.silksong.launcher

import dev.silksong.launcher.profiles.GameProfiles
import dev.silksong.launcher.profiles.HollowKnightSourceReport
import dev.silksong.launcher.profiles.ManifestAction
import dev.silksong.launcher.profiles.ManifestFile
import dev.silksong.launcher.profiles.ProfileManifest
import dev.silksong.launcher.profiles.SourceIdentity
import dev.silksong.launcher.profiles.SourceReportFile
import dev.silksong.launcher.profiles.withComputedSha256
import java.io.File
import java.io.IOException
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class SourceCheckTest {
    @get:Rule
    val temp = TemporaryFolder()

    private val profile = GameProfiles.require("hollow-knight")
    private val wanted = "This port is built from Hollow Knight 1.5.12620 for Linux"
    private val manifest = ProfileManifest(
        schemaVersion = 1,
        profileId = profile.id,
        gameVersion = profile.currentGameVersion,
        unityVersion = profile.unityVersion,
        platform = "linux",
        requiredFiles = listOf(ManifestFile("globalgamemanagers", 4, "a".repeat(64), ManifestAction.TRANSFORM)),
        converterReportSchema = 1,
        manifestSha256 = "",
    ).withComputedSha256()

    private lateinit var data: File
    private lateinit var root: File
    private var looks = 0

    @Before
    fun setUp() {
        data = temp.newFolder("hollow_knight_Data")
        File(data, "globalgamemanagers").writeText("game")
        root = temp.newFolder("build")
    }

    private fun report(
        platform: String = "LinuxPlayer",
        revision: Int? = 12620,
        sha256: String = "a".repeat(64),
        extra: List<SourceReportFile> = emptyList(),
    ) = HollowKnightSourceReport(
        schemaVersion = 1,
        status = "INVENTORIED",
        sourceTreeSha256 = "e".repeat(64),
        identity = SourceIdentity(
            "Team Cherry", "Hollow Knight", null, profile.unityVersion, platform, "release", revision,
        ),
        files = listOf(SourceReportFile("globalgamemanagers", 4, sha256, 0)) + extra,
        diagnostics = emptyList(),
    )

    /** What the tool would say of the files as they are now. */
    private fun reportOfContents(): HollowKnightSourceReport {
        val file = File(data, "globalgamemanagers")
        if (!file.isFile) return report().copy(files = emptyList())
        return report(sha256 = (if (file.readText() == "game") "a" else "b").repeat(64))
    }

    private fun check(readFiles: () -> HollowKnightSourceReport) = runBlocking {
        SourceCheck.accept(profile, manifest, data, root) {
            looks++
            readFiles()
        }
    }

    private fun refusal(readFiles: () -> HollowKnightSourceReport): String {
        val message = assertThrows(IOException::class.java) { check(readFiles) }.message.orEmpty()
        assertTrue(message, message.contains(wanted))
        return message.substringBefore(". ")
    }

    @Test
    fun `wrong files are refused in words the player understands`() {
        assertEquals("that is the Windows version of Hollow Knight", refusal { report(platform = "WindowsPlayer") })
        assertEquals("those files are build 12459 of Hollow Knight", refusal { report(revision = 12459) })
        assertEquals("the version of those game files is not known", refusal { report(revision = null) })
        assertEquals(
            "\"globalgamemanagers\" is from another version or was changed",
            refusal { report(sha256 = "b".repeat(64)) },
        )
        assertEquals(
            "\"mod.dll\" does not belong to the game",
            refusal { report(extra = listOf(SourceReportFile("mod.dll", 1, "c".repeat(64), null))) },
        )
        assertEquals("\"globalgamemanagers\" is missing or damaged", refusal { report().copy(files = emptyList()) })
    }

    @Test
    fun `a file replaced with the same size and time is refused when the port is tried again`() {
        val file = File(data, "globalgamemanagers")
        val time = file.lastModified()
        check { reportOfContents() }

        file.writeText("mods")
        assertTrue(file.setLastModified(time))
        assertEquals(
            "\"globalgamemanagers\" is from another version or was changed",
            refusal { reportOfContents() },
        )
        assertEquals(2, looks)
    }

    @Test
    fun `right files are read again at every port`() {
        check { report() }
        check { report() }
        assertEquals(2, looks)
        assertEquals(emptyList<String>(), root.list().orEmpty().toList())
    }

    @Test
    fun `a renamed file is noticed though number, sizes and times stay`() {
        val file = File(data, "globalgamemanagers")
        val renamed = File(data, "globalgamemanagers.old")
        val time = file.lastModified()
        check { reportOfContents() }

        assertTrue(file.renameTo(renamed))
        assertTrue(renamed.setLastModified(time))
        assertEquals("\"globalgamemanagers\" is missing or damaged", refusal { reportOfContents() })
        assertEquals(2, looks)
    }

    @Test
    fun `the stamp of an earlier build counts for nothing and is deleted`() {
        val stamp = File(root, "source-checked.stamp")
        stamp.writeText("checked")
        check { report() }
        assertEquals(1, looks)
        assertFalse(stamp.exists())
    }
}
