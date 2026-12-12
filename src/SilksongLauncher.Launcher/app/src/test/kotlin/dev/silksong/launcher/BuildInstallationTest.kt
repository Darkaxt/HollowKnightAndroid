package dev.silksong.launcher

import dev.silksong.launcher.build.UnityToolchainRegistry
import dev.silksong.launcher.build.UnsupportedUnityVersionException
import dev.silksong.launcher.profiles.GameProfiles
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import java.io.File
import java.io.IOException

class BuildInstallationTest {
    @get:Rule val temp = TemporaryFolder()
    private lateinit var pkg: File
    private lateinit var mods: File
    private lateinit var out: File
    private val signature = "2|test-assets"
    private val engine: File get() = File(pkg, "lib/arm64/libil2cpp.so")
    private val image: File get() = File(pkg, "data.apk")

    @Before fun setUp() {
        pkg = temp.newFolder("pkg")
        mods = temp.newFolder("mods")
        out = temp.newFolder("build")
        engine.parentFile!!.mkdirs()
    }

    private fun plugin(name: String = "Plugin.dll", contents: String = "old"): File =
        File(mods, name).apply { parentFile!!.mkdirs(); writeText(contents) }

    private fun report(vararg entries: Pair<File, String>): List<Mods.Plugin> =
        entries.map { (file, status) ->
            Mods.Plugin(file.name, file.nameWithoutExtension, "", "", "", status, 0, emptyList())
        }

    private fun installInitial(plugin: File) {
        engine.writeText("old engine")
        image.writeText("old metadata")
        Mods.markConverted(out, Mods.snapshot(mods), report(plugin to "Ok"))
        Mods.markInstalled(out)
        BuildInstallation.complete(pkg, signature)
    }

    @Test fun incompleteRebuildNeverBecomesLaunchableAtAnIntermediateCheckpoint() {
        val plugin = plugin()
        installInitial(plugin)
        val previouslyBuilt = Mods.built(out)
        assertTrue(BuildInstallation.isReady(pkg, signature))
        assertFalse(Mods.isStale(mods, out))

        plugin.writeText("new")
        assertTrue(Mods.isStale(mods, out))
        assertTrue(Mods.isConversionStale(mods, out))
        BuildInstallation.invalidate(pkg)
        assertFalse(BuildInstallation.isReady(pkg, signature))

        Mods.markConverted(out, Mods.snapshot(mods), report(plugin to "Ok"))
        assertFalse(Mods.isConversionStale(mods, out))
        assertTrue(Mods.isStale(mods, out))
        assertEquals(previouslyBuilt, Mods.built(out))
        assertFalse(BuildInstallation.isReady(pkg, signature))

        engine.writeText("new engine")
        assertEquals("old metadata", image.readText())
        assertFalse(BuildInstallation.isReady(pkg, signature))
        image.writeText("new metadata")
        assertFalse(BuildInstallation.isReady(pkg, signature))

        Mods.markInstalled(out)
        assertFalse(Mods.isStale(mods, out))
        assertFalse(BuildInstallation.isReady(pkg, signature))
        BuildInstallation.complete(pkg, signature)
        assertTrue(BuildInstallation.isReady(pkg, signature))
        assertEquals(true, Mods.isBuilt(mods, out, plugin))
    }

    @Test fun failedConversionKeepsInstalledModHistoryButCannotLeaveAReadyMarker() {
        val plugin = plugin()
        installInitial(plugin)
        val previouslyBuilt = Mods.built(out)
        BuildInstallation.invalidate(pkg)
        plugin.writeText("replacement")
        Mods.clearStamp(out)
        assertTrue(Mods.isConversionStale(mods, out))
        assertTrue(Mods.isStale(mods, out))
        assertEquals(previouslyBuilt, Mods.built(out))
        assertEquals("old engine", engine.readText())
        assertEquals("old metadata", image.readText())
        assertFalse(BuildInstallation.isReady(pkg, signature))
    }

    @Test fun installationUsesCapturedInputsInsteadOfRehashingTheLiveFolder() {
        val plugin = plugin()
        val converted = Mods.snapshot(mods)
        Mods.markConverted(out, converted, report(plugin to "Ok"))
        plugin.writeText("changed while compiling native code")
        engine.writeText("engine from captured input")
        image.writeText("metadata from captured input")
        Mods.markInstalled(out)
        BuildInstallation.complete(pkg, signature)
        assertTrue(BuildInstallation.isReady(pkg, signature))
        assertEquals(converted.files, Mods.built(out))
        assertTrue(Mods.isStale(mods, out))
        assertTrue(Mods.isConversionStale(mods, out))
        assertEquals(false, Mods.isBuilt(mods, out, plugin))
    }

    @Test fun togglesAndConfigChangesDoNotRequireAnotherBuild() {
        val plugin = plugin()
        installInitial(plugin)
        File(mods, "disabled.txt").writeText(plugin.name)
        File(mods, "disabled-assemblies.txt").writeText(plugin.nameWithoutExtension)
        File(File(mods, "config").apply { mkdirs() }, "Plugin.cfg").writeText("changed settings")
        assertFalse(Mods.isStale(mods, out))
        assertFalse(Mods.isConversionStale(mods, out))
        assertEquals(true, Mods.isBuilt(mods, out, plugin))
        assertTrue(BuildInstallation.isReady(pkg, signature))
    }

    @Test fun rejectedPluginsAreProcessedButNotMarkedBuilt() {
        val good = plugin("Good.dll")
        val partial = plugin("Partial.dll")
        val bad = plugin("Bad.dll")
        Mods.markConverted(
            out, Mods.snapshot(mods),
            report(good to "Ok", partial to "Partial", bad to "Failed"),
        )
        Mods.markInstalled(out)
        assertFalse(Mods.isStale(mods, out))
        assertFalse(Mods.isConversionStale(mods, out))
        assertEquals(true, Mods.isBuilt(mods, out, good))
        assertEquals(true, Mods.isBuilt(mods, out, partial))
        assertEquals(false, Mods.isBuilt(mods, out, bad))

        Mods.markConverted(
            out, Mods.snapshot(mods),
            report(good to "Failed", partial to "Failed", bad to "Failed"),
        )
        Mods.markInstalled(out)
        assertFalse(Mods.isStale(mods, out))
        assertTrue(Mods.built(out).isEmpty())
        assertEquals(false, Mods.isBuilt(mods, out, good))
    }

    @Test fun removingTheLastModRecordsAnEmptyInstalledSet() {
        val plugin = plugin()
        installInitial(plugin)
        assertTrue(plugin.delete())
        assertTrue(Mods.isStale(mods, out))
        Mods.markConverted(out, Mods.snapshot(mods), emptyList())
        assertTrue(Mods.isStale(mods, out))
        Mods.markInstalled(out)
        assertFalse(Mods.isStale(mods, out))
        assertFalse(Mods.isConversionStale(mods, out))
        assertTrue(Mods.built(out).isEmpty())
    }

    @Test fun legacyMarkersAndMissingConversionSnapshotsAreNotTrusted() {
        plugin()
        engine.writeText("engine")
        image.writeText("metadata")
        File(pkg, ".built").writeText("1|test-assets")
        File(out, "mods.stamp").writeText(Mods.stamp(mods))
        assertFalse(BuildInstallation.isReady(pkg, signature))
        assertTrue(Mods.isConversionStale(mods, out))
        assertTrue(Mods.isStale(mods, out))
    }

    @Test fun missingOrEmptyOutputsCannotBeCommitted() {
        assertThrows(IOException::class.java) { BuildInstallation.complete(pkg, signature) }
        engine.writeText("engine")
        image.writeText("")
        assertThrows(IOException::class.java) { BuildInstallation.complete(pkg, signature) }
        image.delete()
        image.mkdir()
        assertThrows(IOException::class.java) { BuildInstallation.complete(pkg, signature) }
        assertFalse(File(pkg, ".built").exists())
    }

    @Test fun failedInvalidationIsAnErrorRatherThanPermissionToContinue() {
        val marker = File(pkg, ".built").apply { mkdirs() }
        File(marker, "keep").writeText("not a completion marker")
        assertThrows(IOException::class.java) { BuildInstallation.invalidate(pkg) }
        assertTrue(File(marker, "keep").isFile)
    }

    @Test fun missingOrCorruptConvertedRecordsCannotBeInstalled() {
        assertThrows(IOException::class.java) { Mods.markInstalled(out) }
        File(out, "mods.converted").writeText("not a digest list")
        File(out, "mods.stamp").writeText(Mods.stamp(mods))
        assertThrows(IOException::class.java) { Mods.markInstalled(out) }
        assertFalse(File(out, "mods.installed.stamp").exists())
    }

    @Test fun aGameMadeWithAnUnregisteredUnityVersionIsRefusedWithTheReason() {
        // Engines are content-addressed and pinned: one the registry does not
        // know is never fetched, and the game is refused with the reason.
        val silksong = GameProfiles.require("silksong")
        val failure = assertThrows(UnsupportedUnityVersionException::class.java) {
            UnityToolchainRegistry.resolveForGame(silksong, "6000.0.70f1")
        }
        assertEquals("6000.0.70f1", failure.engineVersion)
        assertTrue(failure.message.orEmpty().contains("6000.0.70f1"))
        // Readable files of a registered version, and files not readable yet.
        assertEquals("6000.0.52f1", UnityToolchainRegistry.resolveForGame(silksong, "6000.0.50f1-uum-100966-branch1").unityVersion)
        assertEquals("6000.0.61f1", UnityToolchainRegistry.resolveForGame(silksong, "6000.0.61f1").unityVersion)
        assertEquals(
            UnityToolchainRegistry.resolve(silksong),
            UnityToolchainRegistry.resolveForGame(silksong, null),
        )
        // Hollow Knight's depot is Unity 6000.0.61f1, and keeps that engine.
        val hollowKnight = GameProfiles.require("hollow-knight")
        assertEquals("6000.0.61f1", UnityToolchainRegistry.resolveForGame(hollowKnight, "6000.0.61f1").unityVersion)
    }

    @Test fun buildsEachGameWithTheEngineMappedToItsUnityVersion() {
        // The game before its 6000.0.61f1 update: a private branch nobody can fetch.
        assertEquals("6000.0.52f1", UnityToolchainRegistry.engineVersionFor("6000.0.50f1-uum-100966-branch1"))
        assertEquals("6000.0.61f1", UnityToolchainRegistry.engineVersionFor("6000.0.61f1"))
        // Anything unmapped gets the public release of its own version.
        assertEquals("6000.0.70f1", UnityToolchainRegistry.engineVersionFor("6000.0.70f1-uum-1-branch2"))
    }

    @Test fun readsTheUnityVersionOutOfASerializedFileHeader() {
        fun header(format: Int, at: Int, version: String) = ByteArray(128).also { h ->
            java.nio.ByteBuffer.wrap(h, 8, 4).putInt(format)
            version.toByteArray(Charsets.US_ASCII).copyInto(h, at)
        }
        assertEquals(
            "6000.0.50f1-uum-100966-branch1",
            UnityToolchainRegistry.serializedFileVersion(header(22, 48, "6000.0.50f1-uum-100966-branch1")),
        )
        assertEquals("2020.3.48f1", UnityToolchainRegistry.serializedFileVersion(header(21, 20, "2020.3.48f1")))
        assertEquals(null, UnityToolchainRegistry.serializedFileVersion(header(22, 20, "6000.0.61f1")))
        assertEquals(null, UnityToolchainRegistry.serializedFileVersion(ByteArray(8)))
    }

    @Test fun readsTheAssemblyVersionFromTheVersionResource() {
        fun utf16(s: String) = s.toByteArray(Charsets.UTF_16LE)
        val dll = byteArrayOf(0x4d, 0x5a, 1, 2, 3) +
            utf16("FileVersion\u0000") + utf16("9.9.9.9\u0000") +
            utf16("Assembly Version\u0000") + ByteArray(2) + utf16("1.15.0.0\u0000") + ByteArray(8)

        assertEquals("1.15.0.0", UnityFetcher.assemblyVersion(dll))
        assertEquals(null, UnityFetcher.assemblyVersion(utf16("FileVersion\u00001.15.0.0\u0000")))
    }

    @Test fun takesEveryNumberedPlayerFileInNumericOrder() {
        val data = temp.newFolder("Game_Data")
        for (name in listOf(
            "level0", "level10", "level2", "level0.resS", "sharedassets1.assets", "sharedassets0.assets",
            "sharedassets0.assets.resS", "resources.assets.resS", "sharedassets0.resource", "globalgamemanagers",
        )) File(data, name).writeText("x")

        assertEquals(listOf("level0", "level2", "level10"), PlayerImage.numbered(data, PlayerImage.LEVEL))
        assertEquals(
            listOf("sharedassets0.assets", "sharedassets1.assets"),
            PlayerImage.numbered(data, PlayerImage.SHARED_ASSETS),
        )
        assertEquals(
            listOf("level0.resS", "resources.assets.resS", "sharedassets0.assets.resS", "sharedassets0.resource"),
            PlayerImage.streamedData(data),
        )
    }
}
