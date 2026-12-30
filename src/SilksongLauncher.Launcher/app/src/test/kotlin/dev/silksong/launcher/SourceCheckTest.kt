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
    private lateinit var stamp: File
    private var looks = 0

    @Before
    fun setUp() {
        data = temp.newFolder("hollow_knight_Data")
        File(data, "globalgamemanagers").writeText("game")
        stamp = File(temp.root, "build/checked")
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

    private fun check(report: HollowKnightSourceReport, ownCopy: Boolean = true) = runBlocking {
        SourceCheck.accept(profile, manifest, data, stamp, ownCopy) {
            looks++
            report
        }
    }

    private fun refusal(report: HollowKnightSourceReport, ownCopy: Boolean = true): String {
        val message = assertThrows(IOException::class.java) { check(report, ownCopy) }.message.orEmpty()
        assertFalse(stamp.exists())
        assertTrue(message, message.contains(wanted))
        return message.substringBefore(". ")
    }

    @Test
    fun `wrong files are refused in words the player understands`() {
        assertEquals("that is the Windows version of Hollow Knight", refusal(report(platform = "WindowsPlayer")))
        assertEquals("those files are build 12459 of Hollow Knight", refusal(report(revision = 12459)))
        assertEquals("the version of those game files is not known", refusal(report(revision = null)))
        assertEquals(
            "\"globalgamemanagers\" is from another version or was changed",
            refusal(report(sha256 = "b".repeat(64))),
        )
        assertEquals(
            "\"mod.dll\" does not belong to the game",
            refusal(report(extra = listOf(SourceReportFile("mod.dll", 1, "c".repeat(64), null)))),
        )
        assertEquals("\"globalgamemanagers\" is missing or damaged", refusal(report().copy(files = emptyList())))
    }

    @Test
    fun `right files are read once until one of them changes`() {
        check(report())
        check(report())
        assertEquals(1, looks)

        File(data, "globalgamemanagers").writeText("other")
        refusal(report(revision = 12459))
        assertEquals(2, looks)

        check(report())
        assertEquals(3, looks)
    }

    @Test
    fun `a renamed file is noticed though number, sizes and times stay`() {
        for (ownCopy in listOf(true, false)) {
            looks = 0
            val file = File(data, "globalgamemanagers")
            val renamed = File(data, "globalgamemanagers.old")
            val time = file.lastModified()
            check(report(), ownCopy)

            assertTrue(file.renameTo(renamed))
            assertTrue(renamed.setLastModified(time))
            assertEquals(
                "\"globalgamemanagers\" is missing or damaged",
                refusal(report().copy(files = emptyList()), ownCopy),
            )
            assertEquals(2, looks)
            assertTrue(renamed.renameTo(file))
        }
    }

    @Test
    fun `a folder of the player's own is read at every port`() {
        val file = File(data, "globalgamemanagers")
        val time = file.lastModified()
        check(report(), ownCopy = false)
        assertFalse(stamp.exists())

        file.writeText("mods")
        assertTrue(file.setLastModified(time))
        assertEquals(
            "\"globalgamemanagers\" is from another version or was changed",
            refusal(report(sha256 = "b".repeat(64)), ownCopy = false),
        )
        assertEquals(2, looks)
    }

    @Test
    fun `a stamp of the app's own copy does not count for the player's folder`() {
        check(report())
        assertTrue(stamp.isFile)

        check(report(), ownCopy = false)
        assertEquals(2, looks)
        assertFalse(stamp.exists())
    }
}
