package dev.silksong.launcher

import android.content.Context
import dev.silksong.launcher.profiles.ContentLayout
import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.HollowKnightSourceReport
import dev.silksong.launcher.profiles.HollowKnightSourceReportLoader
import dev.silksong.launcher.profiles.HollowKnightSourceReporter
import dev.silksong.launcher.profiles.HollowKnightSourceValidator
import dev.silksong.launcher.profiles.ProfileManifest
import dev.silksong.launcher.profiles.ProfileManifestLoader
import dev.silksong.launcher.profiles.SourceValidationResult
import dev.silksong.launcher.profiles.SourceValidationStatus
import java.io.File
import java.io.IOException
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.channelFlow
import kotlinx.coroutines.flow.flowOn

/**
 * Refuses the wrong game files before the port, whichever way they came in.
 *
 * Hollow Knight is converted file by file from a list of one exact version, so another version, a mixed copy or a
 * damaged one would only fail there, after half an hour. Silksong has no such list: the port takes every version whose
 * Unity engine is known.
 */
object SourceCheck {
    private const val STAMP = "source-checked.stamp"

    /** [root] is the profile's build directory. The report is made by the tool that converts the files later. */
    fun run(context: Context, profile: GameProfile, depot: File, root: File): Flow<PlayerImage.Progress> = channelFlow {
        if (profile.contentLayout != ContentLayout.CLASSIC_PLAYER) return@channelFlow
        val data = PlayerImage.depotData(depot) ?: throw IOException("no game files in $depot")
        val manifest = ProfileManifestLoader.load(
            context.assets,
            "profiles/${profile.id}-${profile.currentGameVersion}.json",
        )
        accept(profile, manifest, data, File(root, STAMP), DepotLocation.isAppOwned(context, profile, data)) {
            MonoRuntime.stage(context).collect { send(PlayerImage.Progress(it.step, it.fraction, it.detail)) }
            send(PlayerImage.Progress("Checking the game files", -1f, "this takes a few minutes"))
            inspect(context, data, root)
        }
    }.flowOn(Dispatchers.IO)

    /**
     * Reads several gigabytes, so files in the app's own storage ([ownCopy]) that passed are not read again until one
     * of them changes. A folder of the player's own is read at every port: anything may have changed it, and neither
     * its names nor its sizes and times would have to show it.
     */
    internal suspend fun accept(
        profile: GameProfile,
        manifest: ProfileManifest,
        data: File,
        stamp: File,
        ownCopy: Boolean,
        readFiles: suspend () -> HollowKnightSourceReport,
    ) {
        val identity = if (ownCopy) identity(manifest, data) else null
        if (identity != null && stamp.isFile && stamp.readText() == identity) return
        stamp.delete()
        val report = readFiles()
        val result = HollowKnightSourceValidator(profile, HollowKnightSourceReporter { report }).validate(data, manifest)
        problem(profile, result)?.let {
            LauncherLog.log("source: refused: $result")
            throw IOException(it)
        }
        if (identity != null) BuildInstallation.writeAtomic(stamp, identity)
        LauncherLog.log("source: ${profile.displayName} ${manifest.gameVersion}, every file as expected")
    }

    /** What to tell the player, or null when the files are right. */
    internal fun problem(profile: GameProfile, result: SourceValidationResult): String? {
        val game = profile.displayName
        val wanted = "This port is built from $game ${profile.currentGameVersion} for Linux"
        val path = result.offendingPath
        val value = result.actualValue
        return when (result.status) {
            SourceValidationStatus.SUPPORTED -> null
            SourceValidationStatus.WINDOWS_SOURCE ->
                if (value == "WindowsPlayer") "that is the Windows version of $game. $wanted"
                else "those $game files are for another platform ($value). $wanted"
            SourceValidationStatus.UNKNOWN_VERSION -> when {
                value == null -> "the version of those game files is not known. $wanted"
                result.offendingProperty == "productName" || result.offendingProperty == "companyName" ->
                    "those files belong to \"$value\", not to $game. $wanted"
                result.offendingProperty == "buildRevision" -> "those files are build $value of $game. $wanted"
                result.offendingProperty == "unityVersion" -> "those $game files were made with Unity $value. $wanted"
                else -> "those files are version $value of $game. $wanted"
            }
            SourceValidationStatus.MIXED_BUILD ->
                if (result.offendingProperty == "unmanifestedFile") {
                    "\"$path\" does not belong to the game. $wanted, without mods or files of another version. " +
                        "Put a fresh copy into an empty folder"
                } else {
                    "\"$path\" is from another version or was changed. $wanted. Put a fresh copy into an empty folder"
                }
            SourceValidationStatus.INCOMPLETE ->
                (if (path != null) "\"$path\" is missing or damaged" else "the game files are not complete") +
                    ". $wanted. Download or copy them again"
            SourceValidationStatus.MISSING_VULKAN ->
                "\"$path\" has no graphics for Android's Vulkan. $wanted. Download or copy the files again"
        }
    }

    private suspend fun inspect(context: Context, data: File, root: File): HollowKnightSourceReport {
        val surgery = PlayerImage.stageSurgery(root, context.assets)
        val report = File(root, "source-report.json")
        report.delete()
        try {
            PlayerImage.run(surgery, context, listOf("manifest-classic-tree", data.absolutePath, report.absolutePath))
        } catch (e: PlayerImage.SurgeryFailed) {
            // With something wrong in the files it says so in the report as well.
            if (!report.isFile) throw IOException("the game files could not be checked: ${e.message}", e)
        }
        return try {
            HollowKnightSourceReportLoader.load(report)
        } finally {
            report.delete()
        }
    }

    /** Every file by its path, size and time: sums over all of them would hide a renamed file. */
    private fun identity(manifest: ProfileManifest, data: File): String {
        val files = data.walkTopDown().filter(File::isFile)
            .map { "${it.relativeTo(data).invariantSeparatorsPath}\t${it.length()}\t${it.lastModified()}" }
            .sorted()
        return (sequenceOf(manifest.manifestSha256, data.absolutePath) + files).joinToString("\n")
    }

    /** New game files are checked even when they look like the old ones. */
    fun invalidate(root: File) {
        File(root, STAMP).delete()
    }
}
