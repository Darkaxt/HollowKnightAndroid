package dev.silksong.launcher.profiles

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import kotlinx.coroutines.runBlocking
import dev.silksong.launcher.PackageCompiler
import dev.silksong.launcher.PlayerImage
import dev.silksong.launcher.DepotLocation
import dev.silksong.launcher.Il2cppConverter
import dev.silksong.launcher.SilksongDeathBridge
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertThrows
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.json.JSONObject
import org.robolectric.RobolectricTestRunner
import java.io.File
import java.security.MessageDigest
import java.util.Properties
import java.util.zip.ZipFile

@RunWith(RobolectricTestRunner::class)
class HollowKnightBuildPlanTest {

    @get:Rule
    val temp = TemporaryFolder()

    private val hollowKnight = GameProfiles.require("hollow-knight")
    private val silksong = GameProfiles.require("silksong")

    @Test
    fun `patch artifacts and sources are selected by profile`() {
        assertEquals("HollowKnightPatches.dll", PackageCompiler.patchAssemblyName(hollowKnight))
        assertEquals("ondevice/hollow-knight-patches", PackageCompiler.patchAssetPath(hollowKnight))

        assertEquals("SilksongPatches.dll", PackageCompiler.patchAssemblyName(silksong))
        assertEquals("ondevice/silksong-patches", PackageCompiler.patchAssetPath(silksong))
    }

    @Test
    fun `on-device patch compiler defines netstandard record support`() {
        assertEquals(
            "UNITY_ANDROID;ENABLE_INPUT_SYSTEM;NETSTANDARD2_1",
            PackageCompiler.PATCH_COMPILE_DEFINES,
        )
    }

    @Test
    fun `save rewrite remains a Silksong-only build step`() {
        assertFalse(PackageCompiler.requiresSaveIo(hollowKnight))
        assertTrue(PackageCompiler.requiresSaveIo(silksong))
    }

    @Test
    fun `production package manifest binds profile toolchain depot and assembly digests`() {
        val root = temp.newFolder("package-manifest-root")
        val unity = temp.newFolder("package-manifest-unity")
        val bcl = File(unity, "editor/Editor/Data/MonoBleedingEdge/lib/mono/unityaot-linux/mscorlib.dll")
            .apply { requireNotNull(parentFile).mkdirs(); writeText("bcl") }
        val core = File(unity, "android/Variations/il2cpp/Managed/UnityEngine.CoreModule.dll")
            .apply { requireNotNull(parentFile).mkdirs(); writeText("core") }
        val depot = temp.newFolder("package-manifest-depot")
        val data = File(depot, "hollow_knight_Data").apply { mkdirs() }
        File(data, "globalgamemanagers").writeText("player")
        val game = File(data, "Managed/Assembly-CSharp.dll")
            .apply { requireNotNull(parentFile).mkdirs(); writeText("game") }
        for (name in listOf(
            "Unity.InputSystem.dll",
            "HollowKnightPatches.dll",
            "0Harmony.dll",
            "BepInEx.dll",
        )) {
            File(PackageCompiler.outputDir(root), name).apply {
                requireNotNull(parentFile).mkdirs()
                writeText(name)
            }
        }

        val manifest = PackageCompiler.publishAssemblyManifest(hollowKnight, unity, depot, root)
        val values = Properties().apply { manifest.reader().use(::load) }

        assertEquals("1", values.getProperty("schema"))
        assertEquals(hollowKnight.id, values.getProperty("profile"))
        assertEquals(hollowKnight.unityVersion, values.getProperty("unityVersion"))
        assertEquals("4.12.0", values.getProperty("roslynVersion"))
        assertEquals(hollowKnight.steamDepotId.toString(), values.getProperty("steamDepotId"))
        assertEquals(hollowKnight.currentGameVersion, values.getProperty("gameVersion"))
        assertEquals(sha256(bcl), values.getProperty("unityMscorlibSha256"))
        assertEquals(sha256(core), values.getProperty("androidCoreModuleSha256"))
        assertEquals(sha256(game), values.getProperty("depotAssemblySha256"))
        assertEquals(
            sha256(File(PackageCompiler.outputDir(root), "HollowKnightPatches.dll")),
            values.getProperty("assembly.HollowKnightPatches.dll"),
        )
        assertFalse(values.containsKey("assembly.SilksongPatches.dll"))
        assertFalse(File(manifest.parentFile, "${manifest.name}.part").exists())
        assertTrue(PackageCompiler.isPresent(hollowKnight, unity, depot, root))

        File(PackageCompiler.outputDir(root), "Unity.InputSystem.dll").writeText("stale")
        assertFalse(PackageCompiler.isPresent(hollowKnight, unity, depot, root))
        assertFalse(PackageCompiler.isPresent(silksong, unity, depot, root))
    }

    @Test
    fun `Hollow Knight conversion cache does not require the Silksong death bridge`() {
        val root = temp.newFolder("hollow-knight-conversion-cache")
        File(Il2cppConverter.cppDir(root), "complete.cpp").apply {
            parentFile.mkdirs()
            writeText("// complete")
        }
        Il2cppConverter.metadata(root).apply {
            parentFile.mkdirs()
            writeBytes(byteArrayOf(1))
        }
        Il2cppConverter.markComplete(root)

        assertTrue(Il2cppConverter.isComplete(hollowKnight, root))
        assertFalse(Il2cppConverter.isStale(hollowKnight, root))
        assertTrue(Il2cppConverter.isStale(silksong, root))
    }

    @Test
    fun `classic conversion reads its source without requiring in-place writes`() {
        assertFalse(DepotLocation.requiresWritableContent(hollowKnight))
        assertTrue(DepotLocation.requiresWritableContent(silksong))
    }

    @Test
    fun `Silksong death bridge success atomically replaces staged input and records identities`() = runBlocking {
        val root = temp.newFolder("death-bridge-success")
        val original = byteArrayOf(0x4d, 0x5a, 1, 2)
        val rewritten = byteArrayOf(0x4d, 0x5a, 9, 8)
        val assembly = File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll").apply {
            parentFile.mkdirs(); writeBytes(original)
        }
        val surgery = File(root, "bundle-surgery/BundleSurgery.dll").apply {
            parentFile.mkdirs(); writeBytes(byteArrayOf(3, 4, 5))
        }
        var verified = false
        SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
            root = root,
            surgery = surgery,
            expectedRewrittenSha256 = sha256(rewritten),
            pinnedInputSha256 = sha256(original),
            runRewrite = { input, output ->
                assertTrue(input.readBytes().contentEquals(original))
                output.writeBytes(rewritten)
            },
            runVerify = { output, _ ->
                assertTrue(output.readBytes().contentEquals(rewritten))
                verified = true
            },
        )
        assertTrue(verified)
        assertTrue(assembly.readBytes().contentEquals(rewritten))
        val marker = SilksongDeathBridge.silksongDeathBridgeMarker(root).readText()
        assertTrue(marker.contains("algorithm=${SilksongDeathBridge.SILKSONG_DEATH_ALGORITHM}"))
        assertTrue(SilksongDeathBridge.SILKSONG_DEATH_ALGORITHM.contains("task101-v5"))
        assertTrue(SilksongDeathBridge.SILKSONG_DEATH_ALGORITHM.contains("site=post-normalization"))
        assertTrue(SilksongDeathBridge.SILKSONG_DEATH_ALGORITHM.contains("owners=ring32"))
        assertTrue(SilksongDeathBridge.SILKSONG_DEATH_ALGORITHM.contains("verify=canonical+final-structural"))
        assertTrue(SilksongDeathBridge.SILKSONG_DEATH_ALGORITHM.contains("rewritten=86e8ffd402bb5e58c57d89ef2e0c3fa8dd3e89a9c1c049d4bf663484434b6a8e"))
        assertTrue(marker.contains("inputSha256=${sha256(original)}"))
        assertTrue(marker.contains("bridgeAssemblySha256=${sha256(rewritten)}"))
        assertTrue(marker.contains("toolSha256=${sha256(byteArrayOf(3, 4, 5))}"))
    }

    @Test
    fun `Silksong death bridge rejects an arbitrary managed image before replacement`() = runBlocking {
        val root = temp.newFolder("death-bridge-noncanonical")
        val original = byteArrayOf(0x4d, 0x5a, 1, 2)
        val assembly = File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll").apply {
            parentFile.mkdirs(); writeBytes(original)
        }
        val surgery = File(root, "bundle-surgery/BundleSurgery.dll").apply {
            parentFile.mkdirs(); writeBytes(byteArrayOf(3, 4, 5))
        }

        val failure = runCatching {
            SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
                root = root,
                surgery = surgery,
                pinnedInputSha256 = sha256(original),
                runRewrite = { _, output -> output.writeBytes(byteArrayOf(0x4d, 0x5a, 9, 8)) },
                runVerify = { _, _ -> throw AssertionError("noncanonical output must not reach verification") },
            )
        }.exceptionOrNull()

        assertTrue(failure is java.io.IOException)
        assertTrue(assembly.readBytes().contentEquals(original))
        assertFalse(SilksongDeathBridge.silksongDeathBridgeMarker(root).exists())
    }

    @Test
    fun `Silksong death bridge verifier failure preserves staged input and clears provenance`() = runBlocking {
        val root = temp.newFolder("death-bridge-verification-failure")
        val original = byteArrayOf(0x4d, 0x5a, 1, 2)
        val rewritten = byteArrayOf(0x4d, 0x5a, 9, 8)
        val assembly = File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll").apply {
            parentFile.mkdirs(); writeBytes(original)
        }
        val surgery = File(root, "bundle-surgery/BundleSurgery.dll").apply {
            parentFile.mkdirs(); writeBytes(byteArrayOf(3))
        }

        val failure = runCatching {
            SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
                root = root,
                surgery = surgery,
                expectedRewrittenSha256 = sha256(rewritten),
                pinnedInputSha256 = sha256(original),
                runRewrite = { _, output -> output.writeBytes(rewritten) },
                runVerify = { _, _ -> throw java.io.IOException("canonical verification failed") },
            )
        }.exceptionOrNull()

        assertTrue(failure is java.io.IOException)
        assertTrue(assembly.readBytes().contentEquals(original))
        assertFalse(SilksongDeathBridge.silksongDeathBridgeMarker(root).exists())
    }

    @Test
    fun `final Silksong death verification failure clears provisional provenance and blocks completion`() = runBlocking {
        val root = temp.newFolder("death-bridge-final-failure")
        File(Il2cppConverter.cppDir(root), "complete.cpp").apply { parentFile.mkdirs(); writeText("// complete") }
        Il2cppConverter.metadata(root).apply { parentFile.mkdirs(); writeBytes(byteArrayOf(1)) }
        val assembly = File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll").apply {
            parentFile.mkdirs(); writeBytes(byteArrayOf(0x4d, 0x5a, 1, 2))
        }
        val surgery = File(root, "bundle-surgery/BundleSurgery.dll").apply {
            parentFile.mkdirs(); writeBytes(byteArrayOf(3, 4, 5))
        }
        SilksongDeathBridge.recordSilksongDeathBridgeProvenance(
            root, surgery, assembly,
            "1af095416b89f73993058f9cbac3a93959d928314b735cc4acbca7bf1a952d2d",
        )

        val failure = runCatching {
            SilksongDeathBridge.verifyFinalStagedSilksongNormalDeath(root, surgery) {
                throw java.io.IOException("final structural verification failed")
            }
        }.exceptionOrNull()

        assertTrue(failure is java.io.IOException)
        assertFalse(SilksongDeathBridge.silksongDeathBridgeMarker(root).exists())
        Il2cppConverter.markComplete(root)
        assertTrue(Il2cppConverter.isStale(silksong, root))
    }

    @Test
    fun `Silksong death bridge runner failure preserves staged input and clears provenance`() = runBlocking {
        val root = temp.newFolder("death-bridge-failure")
        val original = byteArrayOf(0x4d, 0x5a, 1, 2)
        val assembly = File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll").apply {
            parentFile.mkdirs(); writeBytes(original)
        }
        val surgery = File(root, "bundle-surgery/BundleSurgery.dll").apply {
            parentFile.mkdirs(); writeBytes(byteArrayOf(3))
        }
        val failure = runCatching {
            SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
                root = root,
                surgery = surgery,
                runRewrite = { _, _ -> throw java.io.IOException("runner failed") },
                runVerify = { _, _ -> throw AssertionError("failed rewrite must not reach verification") },
            )
        }.exceptionOrNull()
        assertTrue(failure is java.io.IOException)
        assertTrue(assembly.readBytes().contentEquals(original))
        assertFalse(SilksongDeathBridge.silksongDeathBridgeMarker(root).exists())
    }

    private fun otherSilksongBuild(name: String, original: ByteArray): Pair<File, File> {
        val root = temp.newFolder(name)
        File(Il2cppConverter.cppDir(root), "complete.cpp").apply { parentFile.mkdirs(); writeText("// complete") }
        Il2cppConverter.metadata(root).apply { parentFile.mkdirs(); writeBytes(byteArrayOf(1)) }
        File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll").apply {
            parentFile.mkdirs(); writeBytes(original)
        }
        val surgery = File(root, "bundle-surgery/BundleSurgery.dll").apply {
            parentFile.mkdirs(); writeBytes(byteArrayOf(3, 4, 5))
        }
        return root to surgery
    }

    @Test
    fun `another Silksong build with matching death code is bridged by structure`() = runBlocking {
        val original = byteArrayOf(0x4d, 0x5a, 7)
        val rewritten = byteArrayOf(0x4d, 0x5a, 8)
        val (root, surgery) = otherSilksongBuild("death-bridge-structural", original)
        var verifiedAs: SilksongDeathBridge.SilksongDeathMode? = null
        var finalVerified = false

        SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
            root = root,
            surgery = surgery,
            runRewrite = { _, output -> output.writeBytes(rewritten) },
            runVerify = { _, mode -> verifiedAs = mode },
        )
        SilksongDeathBridge.verifyFinalStagedSilksongNormalDeath(root, surgery) { finalVerified = true }

        assertEquals(SilksongDeathBridge.SilksongDeathMode.STRUCTURAL, verifiedAs)
        assertTrue(finalVerified)
        assertTrue(File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll").readBytes().contentEquals(rewritten))
        Il2cppConverter.markComplete(root)
        assertFalse(Il2cppConverter.isStale(silksong, root))
    }

    @Test
    fun `another Silksong build with different death code still ports without the bridge`() = runBlocking {
        val original = byteArrayOf(0x4d, 0x5a, 7)
        val (root, surgery) = otherSilksongBuild("death-bridge-skipped", original)

        SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
            root = root,
            surgery = surgery,
            runRewrite = { _, output ->
                File(output.path + SilksongDeathBridge.SILKSONG_DEATH_SKIPPED_SUFFIX).writeText("Die changed")
            },
            runVerify = { _, _ -> throw AssertionError("nothing was rewritten") },
        )
        SilksongDeathBridge.verifyFinalStagedSilksongNormalDeath(root, surgery) {
            throw AssertionError("a skipped bridge has nothing to verify")
        }

        val staged = Il2cppConverter.asmDir(root)
        assertEquals(listOf("Assembly-CSharp.dll"), staged.list().orEmpty().toList())
        assertTrue(File(staged, "Assembly-CSharp.dll").readBytes().contentEquals(original))
        Il2cppConverter.markComplete(root)
        assertFalse(Il2cppConverter.isStale(silksong, root))
    }

    @Test
    fun `a bridge the verifier rejects leaves the staged game as it was`() = runBlocking {
        val original = byteArrayOf(0x4d, 0x5a, 7)
        val (root, surgery) = otherSilksongBuild("death-bridge-rejected", original)

        SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
            root = root,
            surgery = surgery,
            runRewrite = { _, output -> output.writeBytes(byteArrayOf(0x4d, 0x5a, 8)) },
            runVerify = { _, _ -> throw SilksongDeathBridge.SilksongDeathBridgeRejected("not intact") },
        )
        SilksongDeathBridge.verifyFinalStagedSilksongNormalDeath(root, surgery) {
            throw AssertionError("a skipped bridge has nothing to verify")
        }

        val staged = Il2cppConverter.asmDir(root)
        assertEquals(listOf("Assembly-CSharp.dll"), staged.list().orEmpty().toList())
        assertTrue(File(staged, "Assembly-CSharp.dll").readBytes().contentEquals(original))
        Il2cppConverter.markComplete(root)
        assertFalse(Il2cppConverter.isStale(silksong, root))
    }

    @Test
    fun `a bridge that a mod breaks is taken out and the mods are kept`() = runBlocking {
        val original = byteArrayOf(0x4d, 0x5a, 7)
        val (root, surgery) = otherSilksongBuild("death-bridge-broken-by-mod", original)
        val assembly = File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll")
        val stages = mutableListOf<Boolean>()

        SilksongDeathBridge.settleSilksongDeathBridge(
            stage = { bridge ->
                stages += bridge
                assembly.writeBytes(original)
                if (bridge) {
                    SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
                        root = root,
                        surgery = surgery,
                        runRewrite = { input, output -> output.writeBytes(input.readBytes() + 1) },
                        runVerify = { _, _ -> },
                    )
                } else {
                    SilksongDeathBridge.skipSilksongDeathBridge(root, surgery)
                }
                assembly.appendBytes(byteArrayOf(9)) // the mod
            },
            verifyFinal = {
                SilksongDeathBridge.verifyFinalStagedSilksongNormalDeath(root, surgery) {
                    throw SilksongDeathBridge.SilksongDeathBridgeRejected("a mod changed Die")
                }
            },
        )

        assertEquals(listOf(true, false), stages)
        assertTrue(assembly.readBytes().contentEquals(original + 9))
        Il2cppConverter.markComplete(root)
        assertFalse(Il2cppConverter.isStale(silksong, root))
    }

    @Test
    fun `a verifier that could not run still stops the port`() = runBlocking {
        var stages = 0
        val failure = runCatching {
            SilksongDeathBridge.settleSilksongDeathBridge({ stages++ }) { throw java.io.IOException("no space left") }
        }.exceptionOrNull()
        assertTrue(failure is java.io.IOException)
        assertEquals(1, stages)
    }

    @Test
    fun `staging stops when a file of the previous attempt cannot be removed`() {
        val sources = temp.newFolder("staging-sources")
        File(sources, "Assembly-CSharp.dll").writeText("game")
        // Stands where the staging folder has to be and cannot be deleted: its parent is a file.
        val blocked = File(temp.newFile("staging-blocked"), "asm")
        val none = File(sources, "none")
        assertThrows(java.io.IOException::class.java) {
            Il2cppConverter.stageAssemblies(none, none, sources, none, blocked)
        }
        val out = temp.newFolder("staging-out").also { File(it, "Assembly-CSharp.dll").writeText("rejected") }
        Il2cppConverter.stageAssemblies(none, none, sources, none, out)
        assertEquals("game", File(out, "Assembly-CSharp.dll").readText())
    }

    @Test
    fun `replacing the game's assembly makes a finished conversion stale`() {
        val root = temp.newFolder("depot-input-swap")
        val depot = temp.newFolder("depot-input-swap-depot")
        val data = File(depot, hollowKnight.dataDirectoryName).apply { mkdirs() }
        File(data, "globalgamemanagers").writeText("player")
        val managed = File(data, "Managed").apply { mkdirs() }
        val game = File(managed, "Assembly-CSharp.dll").apply { writeText("game 1") }

        assertTrue(Il2cppConverter.isStale(hollowKnight, root, depot = depot))
        Il2cppConverter.recordDepotInputs(root, managed)
        assertFalse(Il2cppConverter.isStale(hollowKnight, root, depot = depot))
        game.writeText("game 2")
        assertTrue(Il2cppConverter.isStale(hollowKnight, root, depot = depot))
    }

    @Test
    fun `the pinned Silksong build may not skip its death bridge`() = runBlocking {
        val original = byteArrayOf(0x4d, 0x5a, 7)
        val (root, surgery) = otherSilksongBuild("death-bridge-pinned-skip", original)
        val failure = runCatching {
            SilksongDeathBridge.rewriteStagedSilksongNormalDeath(
                root = root,
                surgery = surgery,
                pinnedInputSha256 = sha256(original),
                runRewrite = { _, output ->
                    File(output.path + SilksongDeathBridge.SILKSONG_DEATH_SKIPPED_SUFFIX).writeText("Die changed")
                },
                runVerify = { _, _ -> },
            )
        }.exceptionOrNull()
        assertTrue(failure is java.io.IOException)
        assertFalse(SilksongDeathBridge.silksongDeathBridgeMarker(root).exists())
    }

    @Test
    fun `interrupted il2cpp output is never treated as a completed conversion`() {
        val root = temp.newFolder("interrupted-conversion")
        File(Il2cppConverter.cppDir(root), "partial.cpp").apply {
            parentFile.mkdirs()
            writeText("// converter was killed after writing only part of the tree")
        }
        Il2cppConverter.metadata(root).apply {
            parentFile.mkdirs()
            writeBytes(byteArrayOf(1))
        }
        val assembly = File(Il2cppConverter.asmDir(root), "Assembly-CSharp.dll").apply {
            parentFile.mkdirs()
            writeBytes(byteArrayOf(0x4d, 0x5a, 1))
        }
        val surgery = File(root, "bundle-surgery/BundleSurgery.dll").apply {
            parentFile.mkdirs()
            writeBytes(byteArrayOf(2))
        }
        SilksongDeathBridge.recordSilksongDeathBridgeProvenance(
            root, surgery, assembly,
            "1af095416b89f73993058f9cbac3a93959d928314b735cc4acbca7bf1a952d2d",
        )
        runBlocking {
            SilksongDeathBridge.verifyFinalStagedSilksongNormalDeath(root, surgery) { }
        }

        Il2cppConverter.markComplete(root)
        assertTrue(Il2cppConverter.isPresent(silksong, root))
        assertTrue(Il2cppConverter.isComplete(silksong, root))

        val unexpected = File(Il2cppConverter.cppDir(root), "unexpected.cpp").apply {
            writeText("// tree changed after completion")
        }
        assertFalse(Il2cppConverter.isPresent(silksong, root))
        assertTrue(unexpected.delete())
        assertTrue(Il2cppConverter.isPresent(silksong, root))

        Il2cppConverter.metadata(root).writeBytes(byteArrayOf(1, 2))
        assertFalse(Il2cppConverter.isComplete(silksong, root))
        Il2cppConverter.metadata(root).writeBytes(byteArrayOf(1))
        assertTrue(Il2cppConverter.isComplete(silksong, root))

        Il2cppConverter.invalidateCompletion(root)
        File(Il2cppConverter.cppDir(root), "partial.cpp").writeText("// overwritten partial tree")
        assertFalse(Il2cppConverter.isPresent(silksong, root))

        File(root, "${Il2cppConverter.completionMarker(root).name}.part").writeText("complete")
        assertFalse(Il2cppConverter.isPresent(silksong, root))

        Il2cppConverter.markComplete(root)
        assertTrue(Il2cppConverter.isPresent(silksong, root))
        assertFalse(File(root, "${Il2cppConverter.completionMarker(root).name}.part").exists())
    }

    @Test
    fun `conversion aborts when an old completion marker cannot be invalidated`() {
        val root = temp.newFolder("failed-invalidation")
        val marker = Il2cppConverter.completionMarker(root).apply {
            mkdirs()
            File(this, "held").writeText("prevents deletion")
        }

        val failure = assertThrows(java.io.IOException::class.java) {
            Il2cppConverter.invalidateCompletion(root)
        }

        assertTrue(failure.message.orEmpty().contains("invalidate"))
        assertTrue(marker.isDirectory)
    }

    @Test
    fun `classic image keeps game data but rejects desktop managed runtimes`() {
        assertTrue(PlayerImage.shouldCopyClassicRelativePath("globalgamemanagers"))
        assertTrue(PlayerImage.shouldCopyClassicRelativePath("StreamingAssets/media/intro.mp4"))
        assertTrue(PlayerImage.shouldCopyClassicRelativePath("level0.resS"))

        assertFalse(PlayerImage.shouldCopyClassicRelativePath("Managed/Assembly-CSharp.dll"))
        assertFalse(PlayerImage.shouldCopyClassicRelativePath("MonoBleedingEdge/etc/mono/config"))
        assertFalse(PlayerImage.shouldCopyClassicRelativePath("Resources/unity default resources"))
        assertFalse(PlayerImage.shouldCopyClassicRelativePath("Resources/unity_builtin_extra"))
    }

    @Test
    fun `classic image moves player files and leaves desktop runtimes behind`() {
        val classic = temp.newFolder("classic-player-tree")
        val img = temp.newFolder("image")
        fun put(relative: String, text: String) =
            File(classic, relative).apply { parentFile?.mkdirs(); writeText(text) }
        put("globalgamemanagers", "ggm")
        put("StreamingAssets/media/intro.mp4", "video")
        put("Managed/Assembly-CSharp.dll", "dll")
        put("level0.part", "partial")
        put("level0", "fresh")
        File(img, "level0").writeText("stale")

        PlayerImage.moveClassicImage(classic, img)

        assertEquals("ggm", File(img, "globalgamemanagers").readText())
        assertEquals("video", File(img, "StreamingAssets/media/intro.mp4").readText())
        assertEquals("fresh", File(img, "level0").readText())
        assertFalse(File(classic, "globalgamemanagers").exists())
        assertFalse(File(img, "Managed/Assembly-CSharp.dll").exists())
        assertFalse(File(img, "level0.part").exists())
        assertTrue(File(classic, "Managed/Assembly-CSharp.dll").isFile)
    }

    @Test
    fun `classic runtime registration names the Hollow Knight patch assembly`() {
        val root = temp.newFolder("build")
        val image = temp.newFolder("image")
        PackageCompiler.patchAssembly(hollowKnight, root).apply {
            requireNotNull(parentFile).mkdirs()
            writeBytes(byteArrayOf(1))
            File(Il2cppConverter.asmDir(root), name).also { staged ->
                requireNotNull(staged.parentFile).mkdirs()
                copyTo(staged)
            }
        }
        File(root, "patches").mkdirs()
        File(root, "patches/entrypoints.json").writeText(
            """{"entryPoints":[{"nameSpace":"HollowKnightPatches","className":"InjectionProbe","methodName":"Start","loadTypes":2}]}""",
        )
        for (name in listOf("0Harmony.dll", "BepInEx.dll")) {
            File(PackageCompiler.outputDir(root), name).writeBytes(byteArrayOf(1))
            File(Il2cppConverter.asmDir(root), name).writeBytes(byteArrayOf(1))
        }
        File(image, "ScriptingAssemblies.json").writeText("""{"names":[],"types":[]}""")
        File(image, "RuntimeInitializeOnLoads.json").writeText("""{"root":[]}""")

        PlayerImage.registerPatches(hollowKnight, image, root)

        val assemblies = JSONObject(File(image, "ScriptingAssemblies.json").readText())
        assertEquals("HollowKnightPatches.dll", assemblies.getJSONArray("names").getString(0))
        val loads = JSONObject(File(image, "RuntimeInitializeOnLoads.json").readText())
        assertEquals("HollowKnightPatches", loads.getJSONArray("root").getJSONObject(0).getString("assemblyName"))
        assertEquals(
            setOf("HollowKnightPatches.dll", "0Harmony.dll", "BepInEx.dll"),
            (0 until assemblies.getJSONArray("names").length())
                .map { assemblies.getJSONArray("names").getString(it) }
                .toSet(),
        )
        assertTrue(
            (0 until loads.getJSONArray("root").length())
                .map { loads.getJSONArray("root").getJSONObject(it).getString("assemblyName") }
                .contains("BepInEx"),
        )
    }

    @Test
    fun `classic package replaces an existing player image`() {
        val context = ApplicationProvider.getApplicationContext<Context>()
        val root = temp.newFolder("repack")
        val image = File(root, "image").apply { mkdirs() }
        File(image, "globalgamemanagers").writeText("fresh")
        File(image, "unity_app_guid").writeText("11111111-2222-3333-4444-555555555555")
        File(image, "sharedassets1.assets.resS").writeText("first-scene-sidecar")
        File(image, "level1").writeText("later-scene")
        File(image, "StreamingAssets/media/intro.mp4").apply {
            parentFile.mkdirs()
            writeText("streamed-media")
        }
        val pkg = File(root, "pkg").apply { mkdirs() }
        File(pkg, "data.apk").writeText("stale")
        val paths = ProfileBuildPaths(File(root, "files"), File(root, "external"), hollowKnight)

        PlayerImage.install(context, root, pkg, paths, File(root, "unused-classic-depot"))

        ZipFile(File(pkg, "data.apk")).use { zip ->
            assertEquals("fresh", zip.getInputStream(zip.getEntry("assets/bin/Data/globalgamemanagers")).reader().readText())
            assertTrue(zip.getEntry("assets/bin/Data/sharedassets1.assets.resS") != null)
            assertTrue(zip.getEntry("assets/bin/Data/unity_app_guid") != null)
            assertTrue(zip.getEntry("assets/unity_obb_guid") != null)
            assertTrue(zip.getEntry("assets/bin/Data/level1") == null)
            assertTrue(zip.getEntry("assets/media/intro.mp4") == null)
        }
        val obb = File(pkg, PlayerImage.mainObbName(context))
        assertTrue(obb.isFile)
        ZipFile(obb).use { zip ->
            assertTrue(zip.getEntry("assets/bin/Data/globalgamemanagers") == null)
            assertEquals("later-scene", zip.getInputStream(zip.getEntry("assets/bin/Data/level1")).reader().readText())
            assertEquals("streamed-media", zip.getInputStream(zip.getEntry("assets/media/intro.mp4")).reader().readText())
            assertTrue(zip.getEntry("unity_obb_guid") != null)
            val apkGuid = ZipFile(File(pkg, "data.apk")).use { apk ->
                apk.getInputStream(apk.getEntry("assets/unity_obb_guid")).reader().readText()
            }
            assertEquals(apkGuid, zip.getInputStream(zip.getEntry("unity_obb_guid")).reader().readText())
        }
        assertFalse(File(pkg, "data.apk.part").exists())
        assertFalse(File(pkg, "${PlayerImage.mainObbName(context)}.part").exists())
    }

    @Test
    fun `Unity first scene rule keeps required classic resources in the APK`() {
        for (path in listOf(
            "globalgamemanagers",
            "globalgamemanagers.assets",
            "unity_app_guid",
            "sharedassets0.assets",
            "sharedassets447.assets.resS",
            "level0",
            "Managed/Metadata/global-metadata.dat",
            "Resources/unity default resources",
            "Resources/unity_builtin_extra",
            "RuntimeInitializeOnLoads.json",
            "ScriptingAssemblies.json",
        )) {
            assertTrue(path, PlayerImage.isFirstSceneResource(path))
        }
        for (path in listOf(
            "level1",
            "resources.assets",
            "sharedassets83.resource",
            "StreamingAssets/media/intro.mp4",
        )) {
            assertFalse(path, PlayerImage.isFirstSceneResource(path))
        }
    }

    private fun sha256(file: File): String = sha256(file.readBytes())

    private fun sha256(bytes: ByteArray): String =
        MessageDigest.getInstance("SHA-256").digest(bytes)
            .joinToString("") { "%02x".format(it) }
}
