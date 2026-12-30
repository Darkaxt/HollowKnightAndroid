package dev.silksong.launcher

import android.content.Context
import android.net.Uri
import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.ProfileBuildPaths
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.map
import kotlinx.coroutines.withContext
import java.io.File
import java.io.IOException

/**
 * Resolves and prepares the game source (Steam download, GOG download or
 * offline installer, folder copy, or files already in the app) before the
 * build pipeline runs.
 */
object SourcePreparation {

    sealed class SourcePlan {
        data class Ready(
            val start: File,
            val staging: File,
            val download: TokenStore.Credentials?,
            val useGog: Boolean,
            val unpackFrom: Uri?,
            val pendingCopy: Pair<File, File>?,
            val copyTo: File?,
        ) : SourcePlan() {
            val needsSourceStep: Boolean
                get() = download != null || copyTo != null || unpackFrom != null || useGog

            val stepCount: Int
                get() = if (needsSourceStep) 3 else 2
        }

        data class Blocked(val message: String) : SourcePlan()
    }

    sealed class PreparedSource {
        data class Ready(val depot: File) : PreparedSource()
        data class Failed(val reason: String, val cause: Throwable = IOException(reason)) : PreparedSource()
    }

    data class Progress(val step: String, val fraction: Float, val detail: String)

    internal interface Ops {
        fun installerSource(): Uri?
        fun gogTarget(): File?
        fun pendingCopy(): Pair<File, File>?
        fun downloadTarget(): File?
        fun depotDir(): File?
        fun stagingDir(): File?
        fun isInterrupted(dir: File): Boolean
        fun isCopyNeeded(dir: File): Boolean
        fun copyTarget(dir: File): File?
        fun log(message: String)
        suspend fun sourcesBytes(out: File): Long
        suspend fun copyProblem(depot: File, reclaimable: Long): String?
        suspend fun gogProblem(uri: Uri, reclaimable: Long): String?
        fun isSteamPresent(depot: File): Boolean
        fun downloadSteam(creds: TokenStore.Credentials, depot: File, staging: File): Flow<DepotFetcher.Event>
        suspend fun clearGameDerived(out: File)
        fun copyDepot(depot: File): Flow<Progress>
        fun downloadGog(): Flow<Progress>
        suspend fun gogDownloaded(): File?
        suspend fun chooseGogInstaller(uri: Uri)
        fun unpackGog(uri: Uri): Flow<Progress>
        fun uriFromFile(file: File): Uri = Uri.fromFile(file)
    }

    fun plan(
        context: Context,
        profile: GameProfile,
        buildPaths: ProfileBuildPaths,
        download: TokenStore.Credentials?,
        gog: Boolean,
    ): SourcePlan = plan(download, gog, AndroidOps(context, profile, buildPaths))

    internal fun plan(
        download: TokenStore.Credentials?,
        gog: Boolean,
        ops: Ops,
    ): SourcePlan {
        // A download goes to the app's own directory and never to a folder the
        // user picked: the resume path deletes files it did not write (see
        // DepotFetcher.dropUnwritten), which is only ever safe somewhere
        // nothing else lives. A copy already on the device is built from the
        // app's own directory too, and copied there first when it was chosen
        // anywhere else -- or the copy that was interrupted is finished. An
        // installer from GOG is unpacked into the app's own directory as well,
        // and when one is chosen it is what the game is built from. One
        // downloaded from GOG first is unpacked the same way.
        val unpackFrom = if (download == null && !gog) ops.installerSource() else null
        val unpackTo = if (unpackFrom != null || gog) ops.gogTarget() else null
        val pendingCopy = if (unpackFrom == null && !gog) ops.pendingCopy() else null
        val start = when {
            download != null -> ops.downloadTarget()
            unpackFrom != null || gog -> unpackTo
            pendingCopy != null -> pendingCopy.first
            else -> ops.depotDir()
        }
        val staging = ops.stagingDir()
        if (start == null || staging == null) {
            return SourcePlan.Blocked("No external storage to work in.")
        }
        if (download == null && !gog && pendingCopy == null && unpackFrom == null && ops.isInterrupted(start)) {
            ops.log("depot: the download into $start did not finish, and there is no sign-in to finish it")
            return SourcePlan.Blocked("The download did not finish. Sign in to Steam to finish it.")
        }
        val copying = download == null && !gog && unpackFrom == null && ops.isCopyNeeded(start)
        val copyTo = if (copying) ops.copyTarget(start) else null
        if (copying && copyTo == null) {
            return SourcePlan.Blocked("No external storage to work in.")
        }
        return SourcePlan.Ready(
            start = start,
            staging = staging,
            download = download,
            useGog = gog,
            unpackFrom = unpackFrom,
            pendingCopy = pendingCopy,
            copyTo = copyTo,
        )
    }

    suspend fun prepare(
        context: Context,
        profile: GameProfile,
        buildPaths: ProfileBuildPaths,
        plan: SourcePlan.Ready,
        out: File,
        onStep: (Int, String) -> Unit,
        onProgress: (String, Float, String) -> Unit,
        onGogChosen: () -> Unit,
    ): PreparedSource = prepare(
        plan = plan,
        out = out,
        ops = AndroidOps(context, profile, buildPaths),
        onStep = onStep,
        onProgress = onProgress,
        onGogChosen = onGogChosen,
    )

    internal suspend fun prepare(
        plan: SourcePlan.Ready,
        out: File,
        ops: Ops,
        onStep: (Int, String) -> Unit,
        onProgress: (String, Float, String) -> Unit,
        onGogChosen: () -> Unit,
    ): PreparedSource {
        var depot = plan.start

        // Before anything is touched: an install that reads its folder in place
        // is copied at its next build, and one without the room for that must
        // be told so while its build is still whole -- not after it has been
        // taken apart.
        if (plan.copyTo != null && plan.pendingCopy == null) {
            onProgress("checking free space", -1f, "")
            val problem = ops.copyProblem(depot, ops.sourcesBytes(out))
            if (problem != null) {
                ops.log("copy: refused before starting: $problem")
                return PreparedSource.Failed(problem)
            }
        }
        if (plan.unpackFrom != null) {
            onProgress("checking the installer and free space", -1f, "")
            val problem = ops.gogProblem(plan.unpackFrom, ops.sourcesBytes(out))
            if (problem != null) {
                ops.log("gog: refused before starting: $problem")
                return PreparedSource.Failed(problem)
            }
        }

        if (plan.download != null && !ops.isSteamPresent(depot)) {
            onStep(1, "Downloading game files from Steam")
            ops.downloadSteam(plan.download, depot, plan.staging).collect { event ->
                when (event) {
                    is DepotFetcher.Event.Progress ->
                        onProgress("", event.fraction, "${event.bytes / 1024 / 1024} MB")
                    is DepotFetcher.Event.Status ->
                        onProgress("", -1f, event.message)
                    DepotFetcher.Event.Done -> Unit
                }
            }
            // New game files, quite possibly a new version: nothing built from
            // the previous ones still counts.
            ops.clearGameDerived(out)
        }

        if (plan.copyTo != null) {
            onStep(1, "Copying the game files into the app")
            // First, not after: nothing built from the old files counts once
            // the copy is in, and the generated C++ is 1.4 GB the copy can
            // use. The free-space check counted it.
            ops.clearGameDerived(out)
            ops.copyDepot(depot).collect { onProgress(it.step, it.fraction, it.detail) }
            depot = plan.copyTo
        }

        var unpacking = plan.unpackFrom
        if (plan.useGog) {
            onStep(1, "Downloading the game from GOG")
            ops.downloadGog().collect { onProgress(it.step, it.fraction, it.detail) }
            val installer = ops.gogDownloaded()
                ?: return PreparedSource.Failed("the download from GOG left no installer behind")
            val uri = ops.uriFromFile(installer)
            // From here it is an installer like one the user picked, and
            // remembered as one: a port stopped after this point unpacks it
            // without downloading anything again.
            ops.chooseGogInstaller(uri)
            onGogChosen()
            onProgress("checking the installer and free space", -1f, "")
            val problem = ops.gogProblem(uri, ops.sourcesBytes(out))
            if (problem != null) {
                ops.log("gog: refused before unpacking: $problem")
                return PreparedSource.Failed(problem)
            }
            unpacking = uri
        }

        if (unpacking != null) {
            onStep(1, "Unpacking the GOG installer")
            // First, for the same reasons as the copy above.
            ops.clearGameDerived(out)
            ops.unpackGog(unpacking).collect { onProgress(it.step, it.fraction, it.detail) }
        }

        return PreparedSource.Ready(depot)
    }

    private class AndroidOps(
        private val context: Context,
        private val profile: GameProfile,
        private val buildPaths: ProfileBuildPaths,
    ) : Ops {
        override fun installerSource(): Uri? = GogInstaller.source(context, profile)
        override fun gogTarget(): File? = GogInstaller.target(context, profile)
        override fun pendingCopy(): Pair<File, File>? = DepotCopy.pending(context, profile)
        override fun downloadTarget(): File? = DepotLocation.downloadTarget(buildPaths)
        override fun depotDir(): File? = DepotLocation.resolve(context, buildPaths)
        override fun stagingDir(): File? = buildPaths.depotStaging
        override fun isInterrupted(dir: File): Boolean = DepotFetcher.isInterrupted(dir)
        override fun isCopyNeeded(dir: File): Boolean = DepotCopy.isNeeded(context, profile, dir)
        override fun copyTarget(dir: File): File? = DepotCopy.target(context, profile, dir)
        override fun log(message: String) = LauncherLog.log(message)
        override suspend fun sourcesBytes(out: File): Long =
            withContext(Dispatchers.IO) { Il2cppConverter.sourcesBytes(out) }

        override suspend fun copyProblem(depot: File, reclaimable: Long): String? =
            withContext(Dispatchers.IO) { DepotCopy.problem(context, profile, depot, reclaimable) }

        override suspend fun gogProblem(uri: Uri, reclaimable: Long): String? =
            withContext(Dispatchers.IO) { GogInstaller.problem(context, profile, uri, reclaimable) }

        override fun isSteamPresent(depot: File): Boolean = DepotFetcher.isPresent(profile, depot)
        override fun downloadSteam(
            creds: TokenStore.Credentials,
            depot: File,
            staging: File,
        ): Flow<DepotFetcher.Event> = DepotFetcher.download(profile, creds, depot, staging)

        override suspend fun clearGameDerived(out: File) {
            withContext(Dispatchers.IO) { BuildReset.clearGameDerived(out) }
        }

        override fun copyDepot(depot: File): Flow<Progress> =
            DepotCopy.run(context, buildPaths, depot).map { Progress(it.step, it.fraction, it.detail) }

        override fun downloadGog(): Flow<Progress> =
            GogFetcher.download(context, profile).map { Progress(it.step, it.fraction, it.detail) }

        override suspend fun gogDownloaded(): File? =
            withContext(Dispatchers.IO) { GogFetcher.downloaded(context, profile) }

        override suspend fun chooseGogInstaller(uri: Uri) {
            withContext(Dispatchers.IO) { GogInstaller.choose(context, profile, uri) }
        }

        override fun unpackGog(uri: Uri): Flow<Progress> =
            GogInstaller.unpack(context, profile, uri).map { Progress(it.step, it.fraction, it.detail) }
    }
}
