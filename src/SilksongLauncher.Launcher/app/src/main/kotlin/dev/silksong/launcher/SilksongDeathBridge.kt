// SilksongDeathBridge -- the optional hook in Silksong's death code.
//
// Skin rotation on death needs to know when the hero really died, so
// BundleSurgery adds a few calls to HeroController.Die while the game is still
// IL. Il2cppConverter stages the game; this puts the bridge in, checks it
// before and after everything else that rewrites the assembly, and records what
// was done. What gets converted carries a verified bridge or none at all.

package dev.silksong.launcher

import dev.silksong.launcher.Il2cppConverter.asmDir
import dev.silksong.launcher.Il2cppConverter.sha256
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.nio.file.StandardCopyOption.ATOMIC_MOVE
import java.nio.file.StandardCopyOption.REPLACE_EXISTING
import java.util.Properties

internal object SilksongDeathBridge {

    private const val SILKSONG_DEATH_SCHEMA = "3"
    internal const val SILKSONG_DEATH_ALGORITHM =
        "task101-v5;game=1.0.29980;assembly=1af095416b89f73993058f9cbac3a93959d928314b735cc4acbca7bf1a952d2d;rewritten=86e8ffd402bb5e58c57d89ef2e0c3fa8dd3e89a9c1c049d4bf663484434b6a8e;site=post-normalization;owners=ring32;verify=canonical+final-structural;order=pre-save-through-post-mod;other-builds=structural-or-skipped"
    private const val SILKSONG_DEATH_INPUT_SHA256 =
        "1af095416b89f73993058f9cbac3a93959d928314b735cc4acbca7bf1a952d2d"
    private const val SILKSONG_DEATH_REWRITTEN_SHA256 =
        "86e8ffd402bb5e58c57d89ef2e0c3fa8dd3e89a9c1c049d4bf663484434b6a8e"
    private const val SILKSONG_DEATH_MARKER = "silksong-death-bridge.properties"
    private const val SILKSONG_DEATH_PART_SUFFIX = ".silksong-death-bridge.part"

    /** BundleSurgery writes the reason here when it leaves another game build without the bridge. */
    internal const val SILKSONG_DEATH_SKIPPED_SUFFIX = ".skipped"

    /**
     * How the staged game got its death bridge. Only the pinned game build has
     * known output bytes. Any other build is rewritten by structure, or ported
     * without the bridge when its death code is different: skin rotation on
     * death is all that depends on it, and no build should fail to port for
     * that (#79).
     */
    internal enum class SilksongDeathMode { CANONICAL, STRUCTURAL, SKIPPED }

    /** The verifier read the assembly and found no intact bridge in it, as opposed to failing to run. */
    internal class SilksongDeathBridgeRejected(message: String, cause: Throwable? = null) :
        IOException(message, cause)

    /** What BundleSurgery's structural verifier exits with for [SilksongDeathBridgeRejected]. */
    private const val SILKSONG_DEATH_REJECTED_EXIT = 3

    private val SHA256 = Regex("^[0-9a-f]{64}$")

    internal fun silksongDeathBridgeMarker(root: File): File =
        File(root, SILKSONG_DEATH_MARKER)

    private fun silksongDeathBridgeProperties(root: File): Properties? = runCatching {
        Properties().apply { silksongDeathBridgeMarker(root).reader().use(::load) }
    }.getOrNull()

    internal fun recordSilksongDeathBridgeProvenance(
        root: File,
        surgery: File,
        assembly: File,
        inputSha256: String,
        mode: SilksongDeathMode = SilksongDeathMode.CANONICAL,
    ) {
        if (!SHA256.matches(inputSha256) || surgery.length() <= 0 || assembly.length() <= 0) {
            throw IOException("invalid Silksong death bridge provenance inputs")
        }
        val marker = silksongDeathBridgeMarker(root)
        val part = File(root, "${marker.name}.part")
        part.delete()
        part.writeText(buildString {
            append("schema=").append(SILKSONG_DEATH_SCHEMA).append('\n')
            append("algorithm=").append(SILKSONG_DEATH_ALGORITHM).append('\n')
            append("mode=").append(mode.name).append('\n')
            append("inputSha256=").append(inputSha256).append('\n')
            append("bridgeAssemblySha256=").append(sha256(assembly)).append('\n')
            append("toolSha256=").append(sha256(surgery)).append('\n')
        })
        try {
            Files.move(part.toPath(), marker.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
        } catch (error: Exception) {
            part.delete()
            throw IOException("could not commit Silksong death bridge provenance", error)
        }
    }

    /**
     * Stages the game with the death bridge, and once more without it when the
     * bridge did not survive the save fix and the mods woven after it. What is
     * converted therefore either carries a verified bridge or none at all.
     */
    internal suspend fun settleSilksongDeathBridge(
        stage: suspend (bridge: Boolean) -> Unit,
        verifyFinal: suspend () -> Unit,
    ) {
        stage(true)
        try {
            verifyFinal()
        } catch (rejected: SilksongDeathBridgeRejected) {
            LauncherLog.log(
                "WARNING: the finished game code no longer carries an intact death bridge; " +
                    "staging it again without skin rotation on death (${rejected.message})",
            )
            stage(false)
            verifyFinal()
        }
    }

    /** Records that the staged game goes on without the death bridge. */
    internal fun skipSilksongDeathBridge(root: File, surgery: File) {
        val assembly = File(asmDir(root), "Assembly-CSharp.dll")
        recordSilksongDeathBridgeProvenance(root, surgery, assembly, sha256(assembly), SilksongDeathMode.SKIPPED)
    }

    internal suspend fun verifyFinalStagedSilksongNormalDeath(
        root: File,
        surgery: File,
        runVerify: suspend (assembly: File) -> Unit,
    ) {
        val provisional = silksongDeathBridgeProperties(root)
            ?: throw IOException("Silksong death bridge has no provisional provenance")
        val input = provisional.getProperty("inputSha256") ?: ""
        val bridge = provisional.getProperty("bridgeAssemblySha256") ?: ""
        val tool = provisional.getProperty("toolSha256") ?: ""
        val mode = SilksongDeathMode.entries.find { it.name == provisional.getProperty("mode") }
        if (provisional.getProperty("schema") != SILKSONG_DEATH_SCHEMA ||
            provisional.getProperty("algorithm") != SILKSONG_DEATH_ALGORITHM || mode == null ||
            !SHA256.matches(input) || !SHA256.matches(bridge) || !SHA256.matches(tool) ||
            !surgery.isFile || surgery.length() <= 0 || sha256(surgery) != tool
        ) throw IOException("Silksong death bridge provisional provenance is invalid")
        val assembly = File(asmDir(root), "Assembly-CSharp.dll")
        if (!assembly.isFile || assembly.length() <= 0) {
            throw IOException("no final staged Assembly-CSharp.dll for Silksong death verification")
        }
        val finalHash = sha256(assembly)
        val marker = silksongDeathBridgeMarker(root)
        if (!marker.delete()) throw IOException("could not invalidate provisional Silksong death provenance")
        try {
            val verification = if (mode == SilksongDeathMode.SKIPPED) {
                "none"
            } else {
                runVerify(assembly)
                "structural-v1"
            }
            if (!assembly.isFile || assembly.length() <= 0 || sha256(assembly) != finalHash) {
                throw IOException("final Silksong death verification input changed during verification")
            }
            val part = File(root, "${marker.name}.part")
            part.delete()
            part.writeText(buildString {
                append("schema=").append(SILKSONG_DEATH_SCHEMA).append('\n')
                append("algorithm=").append(SILKSONG_DEATH_ALGORITHM).append('\n')
                append("mode=").append(mode.name).append('\n')
                append("inputSha256=").append(input).append('\n')
                append("bridgeAssemblySha256=").append(bridge).append('\n')
                append("finalAssemblySha256=").append(finalHash).append('\n')
                append("finalVerification=").append(verification).append('\n')
                append("toolSha256=").append(tool).append('\n')
            })
            Files.move(part.toPath(), marker.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
        } catch (error: Exception) {
            File(root, "${marker.name}.part").delete()
            marker.delete()
            throw error
        }
    }

    internal fun hasSilksongDeathBridgeProvenance(
        root: File,
        expectedBridgeSha256: String = SILKSONG_DEATH_REWRITTEN_SHA256,
    ): Boolean {
        val values = silksongDeathBridgeProperties(root) ?: return false
        val input = values.getProperty("inputSha256") ?: return false
        val output = values.getProperty("bridgeAssemblySha256") ?: return false
        val finalOutput = values.getProperty("finalAssemblySha256") ?: return false
        val tool = values.getProperty("toolSha256") ?: return false
        val surgery = File(root, "bundle-surgery/BundleSurgery.dll")
        val assembly = File(asmDir(root), "Assembly-CSharp.dll")
        val pinnedInput = input == SILKSONG_DEATH_INPUT_SHA256
        val verification = values.getProperty("finalVerification")
        val bridged = when (values.getProperty("mode")) {
            SilksongDeathMode.CANONICAL.name ->
                pinnedInput && output == expectedBridgeSha256 && verification == "structural-v1"
            SilksongDeathMode.STRUCTURAL.name ->
                !pinnedInput && output != input && verification == "structural-v1"
            SilksongDeathMode.SKIPPED.name -> output == input && verification == "none"
            else -> false
        }
        return bridged && values.getProperty("schema") == SILKSONG_DEATH_SCHEMA &&
            values.getProperty("algorithm") == SILKSONG_DEATH_ALGORITHM &&
            SHA256.matches(input) && SHA256.matches(output) && SHA256.matches(finalOutput) &&
            SHA256.matches(tool) && surgery.isFile && surgery.length() > 0 && sha256(surgery) == tool &&
            assembly.isFile && assembly.length() > 0 && sha256(assembly) == finalOutput
    }

    internal fun atomicReplaceStaged(part: File, target: File) {
        try {
            Files.move(part.toPath(), target.toPath(), ATOMIC_MOVE, REPLACE_EXISTING)
        } catch (error: Exception) {
            throw IOException("could not atomically replace staged ${target.name}", error)
        }
    }

    internal suspend fun rewriteStagedSilksongNormalDeath(
        root: File,
        surgery: File,
        expectedRewrittenSha256: String = SILKSONG_DEATH_REWRITTEN_SHA256,
        pinnedInputSha256: String = SILKSONG_DEATH_INPUT_SHA256,
        replace: (File, File) -> Unit = ::atomicReplaceStaged,
        runRewrite: suspend (input: File, output: File) -> Unit,
        runVerify: suspend (output: File, mode: SilksongDeathMode) -> Unit,
    ) {
        val assembly = File(asmDir(root), "Assembly-CSharp.dll")
        if (!assembly.isFile || assembly.length() <= 0) throw IOException("no staged Assembly-CSharp.dll for Silksong death bridge")
        if (!surgery.isFile || surgery.length() <= 0) throw IOException("no BundleSurgery.dll for Silksong death bridge")
        if (!SHA256.matches(expectedRewrittenSha256)) throw IOException("invalid expected Silksong death bridge SHA-256")
        val marker = silksongDeathBridgeMarker(root)
        val markerPart = File(root, "${marker.name}.part")
        for (stale in listOf(marker, markerPart)) if (stale.exists() && !stale.delete())
            throw IOException("could not invalidate stale Silksong death bridge provenance: $stale")
        val output = File(assembly.parentFile, assembly.name + SILKSONG_DEATH_PART_SUFFIX)
        val skipped = File(assembly.parentFile, output.name + SILKSONG_DEATH_SKIPPED_SUFFIX)
        for (stale in listOf(output, skipped)) if (stale.exists() && !stale.delete())
            throw IOException("could not remove stale Silksong death bridge output: $stale")
        val inputSha256 = sha256(assembly)
        val canonical = inputSha256 == pinnedInputSha256
        val mode = if (canonical) SilksongDeathMode.CANONICAL else SilksongDeathMode.STRUCTURAL
        try {
            runRewrite(assembly, output)
            if (!canonical && skipped.isFile && !output.exists()) {
                LauncherLog.log(
                    "WARNING: this Silksong build has different death code; " +
                        "porting without skin rotation on death (${skipped.readText().take(300)})",
                )
                recordSilksongDeathBridgeProvenance(
                    root, surgery, assembly, inputSha256, SilksongDeathMode.SKIPPED,
                )
                return
            }
            if (!output.isFile || output.length() <= 0) throw IOException("Silksong death bridge produced no rewritten assembly")
            val managedImage = output.inputStream().use { it.read() == 'M'.code && it.read() == 'Z'.code }
            if (!managedImage) throw IOException("Silksong death bridge produced an invalid managed assembly")
            val outputSha256 = sha256(output)
            if (canonical && outputSha256 != expectedRewrittenSha256) {
                throw IOException("Silksong death bridge output differs from canonical identity: $outputSha256")
            }
            try {
                runVerify(output, mode)
            } catch (rejected: SilksongDeathBridgeRejected) {
                if (canonical) throw rejected
                // The staged game is still untouched: go on with that.
                LauncherLog.log(
                    "WARNING: the death bridge did not verify in this Silksong build; " +
                        "porting without skin rotation on death (${rejected.message})",
                )
                recordSilksongDeathBridgeProvenance(
                    root, surgery, assembly, inputSha256, SilksongDeathMode.SKIPPED,
                )
                return
            }
            val verifiedSha256 = sha256(output)
            if (verifiedSha256 != outputSha256) {
                throw IOException("verified Silksong death bridge output identity changed: $verifiedSha256")
            }
            replace(output, assembly)
            recordSilksongDeathBridgeProvenance(root, surgery, assembly, inputSha256, mode)
        } finally {
            output.delete()
            skipped.delete()
        }
    }

    internal suspend fun bridgeSilksongNormalDeath(context: android.content.Context, root: File) {
        val surgery = PlayerImage.stageSurgery(root, context.assets)
        rewriteStagedSilksongNormalDeath(
            root = root,
            surgery = surgery,
            runRewrite = { input, output ->
                PlayerImage.run(surgery, context,
                    listOf("bridge-silksong-normal-death", input.absolutePath, output.absolutePath)) {
                    line -> LauncherLog.log("Silksong death bridge: ${line.trim()}")
                }
            },
            runVerify = { output, mode ->
                val command = if (mode == SilksongDeathMode.CANONICAL) "verify-silksong-normal-death"
                    else "verify-silksong-normal-death-final"
                runDeathVerifier(surgery, context, command, output, "Silksong death verification")
            },
        )
    }

    internal suspend fun verifyFinalSilksongNormalDeath(
        context: android.content.Context,
        root: File,
    ) {
        val surgery = PlayerImage.stageSurgery(root, context.assets)
        verifyFinalStagedSilksongNormalDeath(root, surgery) { assembly ->
            runDeathVerifier(
                surgery, context, "verify-silksong-normal-death-final", assembly, "Final Silksong death verification",
            )
        }
    }

    private suspend fun runDeathVerifier(
        surgery: File,
        context: android.content.Context,
        command: String,
        assembly: File,
        label: String,
    ) {
        try {
            PlayerImage.run(surgery, context, listOf(command, assembly.absolutePath)) { line ->
                LauncherLog.log("$label: ${line.trim()}")
            }
        } catch (failed: PlayerImage.SurgeryFailed) {
            if (failed.code != SILKSONG_DEATH_REJECTED_EXIT) throw failed
            throw SilksongDeathBridgeRejected(failed.message.orEmpty(), failed)
        }
    }
}
