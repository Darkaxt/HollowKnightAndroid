package dev.silksong.launcher

import android.net.Uri
import kotlinx.coroutines.CancellationException
import kotlinx.coroutines.flow.Flow
import kotlinx.coroutines.flow.emptyFlow
import kotlinx.coroutines.flow.flow
import kotlinx.coroutines.flow.flowOf
import kotlinx.coroutines.runBlocking
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner
import java.io.File

@RunWith(RobolectricTestRunner::class)
class SourcePreparationTest {
    @get:Rule val temp = TemporaryFolder()

    private val creds = TokenStore.Credentials("player", "token")

    @Test
    fun missingStorageBlocksBeforeStarting() {
        val ops = FakeOps(depotDir = null, stagingDir = null)
        val plan = SourcePreparation.plan(download = null, gog = false, ops = ops)
        assertEquals(SourcePreparation.SourcePlan.Blocked("No external storage to work in."), plan)
    }

    @Test
    fun interruptedSteamDownloadWithoutCredentialsBlocksAndLogs() {
        val depot = temp.newFolder("depot")
        val ops = FakeOps(depotDir = depot, stagingDir = temp.newFolder("staging"), interrupted = true)
        val plan = SourcePreparation.plan(download = null, gog = false, ops = ops)
        assertEquals(
            SourcePreparation.SourcePlan.Blocked("The download did not finish. Sign in to Steam to finish it."),
            plan,
        )
        assertTrue(ops.logs.any { it.contains("did not finish, and there is no sign-in") })
    }

    @Test
    fun filesAlreadyInAppNeedTwoStepsAndTouchNothing() = runBlocking {
        val depot = temp.newFolder("depot")
        val ops = FakeOps(depotDir = depot, stagingDir = temp.newFolder("staging"))
        val plan = SourcePreparation.plan(download = null, gog = false, ops = ops) as SourcePreparation.SourcePlan.Ready
        assertFalse(plan.needsSourceStep)
        assertEquals(2, plan.stepCount)

        val steps = mutableListOf<Pair<Int, String>>()
        val result = SourcePreparation.prepare(
            plan = plan,
            out = temp.newFolder("out"),
            ops = ops,
            onStep = { n, title -> steps += n to title },
            onProgress = { _, _, _ -> },
            onGogChosen = {},
        )
        assertEquals(SourcePreparation.PreparedSource.Ready(depot), result)
        assertTrue(steps.isEmpty())
        assertEquals(0, ops.cleared)
    }

    @Test
    fun steamDownloadReportsProgressAndClearsGameDerived() = runBlocking {
        val target = temp.newFolder("steam")
        val ops = FakeOps(
            downloadTarget = target,
            stagingDir = temp.newFolder("staging"),
            steamEvents = flowOf(
                DepotFetcher.Event.Status("connecting"),
                DepotFetcher.Event.Progress(0.5f, 10L * 1024 * 1024),
                DepotFetcher.Event.Done,
            ),
        )
        val plan = SourcePreparation.plan(download = creds, gog = false, ops = ops) as SourcePreparation.SourcePlan.Ready
        assertTrue(plan.needsSourceStep)
        assertEquals(3, plan.stepCount)

        val steps = mutableListOf<Pair<Int, String>>()
        val notes = mutableListOf<String>()
        val result = SourcePreparation.prepare(
            plan = plan,
            out = temp.newFolder("out"),
            ops = ops,
            onStep = { n, title -> steps += n to title },
            onProgress = { _, _, note -> notes += note },
            onGogChosen = {},
        )
        assertEquals(SourcePreparation.PreparedSource.Ready(target), result)
        assertEquals(listOf(1 to "Downloading game files from Steam"), steps)
        assertEquals(listOf("connecting", "10 MB"), notes)
        assertEquals(1, ops.cleared)
    }

    @Test
    fun folderCopyRefusesBeforeClearingWhenSpaceCheckFails() = runBlocking {
        val picked = temp.newFolder("picked")
        val dest = temp.newFolder("dest")
        val ops = FakeOps(
            depotDir = picked,
            stagingDir = temp.newFolder("staging"),
            copyNeeded = true,
            copyTarget = dest,
            copyProblem = "not enough space",
        )
        val plan = SourcePreparation.plan(download = null, gog = false, ops = ops) as SourcePreparation.SourcePlan.Ready
        assertEquals(3, plan.stepCount)

        val result = SourcePreparation.prepare(
            plan = plan,
            out = temp.newFolder("out"),
            ops = ops,
            onStep = { _, _ -> },
            onProgress = { _, _, _ -> },
            onGogChosen = {},
        )
        assertTrue(result is SourcePreparation.PreparedSource.Failed)
        assertEquals("not enough space", (result as SourcePreparation.PreparedSource.Failed).reason)
        assertEquals(0, ops.cleared)
        assertTrue(ops.logs.any { it == "copy: refused before starting: not enough space" })
    }

    @Test
    fun pendingCopyResumesWithoutPreFlightSpaceRefusal() = runBlocking {
        val picked = temp.newFolder("picked")
        val dest = temp.newFolder("dest")
        val ops = FakeOps(
            stagingDir = temp.newFolder("staging"),
            pendingCopy = picked to dest,
            copyNeeded = true,
            copyTarget = dest,
            copyProblem = "would have refused fresh copy",
            copyEvents = flowOf(SourcePreparation.Progress("copying", 0.5f, "half")),
        )
        val plan = SourcePreparation.plan(download = null, gog = false, ops = ops) as SourcePreparation.SourcePlan.Ready
        val result = SourcePreparation.prepare(
            plan = plan,
            out = temp.newFolder("out"),
            ops = ops,
            onStep = { _, _ -> },
            onProgress = { _, _, _ -> },
            onGogChosen = {},
        )
        assertEquals(SourcePreparation.PreparedSource.Ready(dest), result)
        assertEquals(1, ops.cleared)
    }

    @Test
    fun gogDownloadRemembersInstallerChecksSpaceAndUnpacks() = runBlocking {
        val target = temp.newFolder("gog-unpacked")
        val installer = temp.newFile("game.sh")
        val ops = FakeOps(
            gogTarget = target,
            stagingDir = temp.newFolder("staging"),
            gogDownloadEvents = flowOf(SourcePreparation.Progress("downloading", 0.4f, "40%")),
            gogDownloaded = installer,
            gogUnpackEvents = flowOf(SourcePreparation.Progress("unpacking", 0.8f, "80%")),
        )
        val plan = SourcePreparation.plan(download = null, gog = true, ops = ops) as SourcePreparation.SourcePlan.Ready
        assertEquals(3, plan.stepCount)

        val steps = mutableListOf<Pair<Int, String>>()
        var gogChosen = false
        val result = SourcePreparation.prepare(
            plan = plan,
            out = temp.newFolder("out"),
            ops = ops,
            onStep = { n, title -> steps += n to title },
            onProgress = { _, _, _ -> },
            onGogChosen = { gogChosen = true },
        )
        assertEquals(SourcePreparation.PreparedSource.Ready(target), result)
        assertTrue(gogChosen)
        assertEquals(Uri.fromFile(installer), ops.chosenInstaller)
        assertEquals(
            listOf(1 to "Downloading the game from GOG", 1 to "Unpacking the GOG installer"),
            steps,
        )
        assertEquals(1, ops.cleared)
    }

    @Test
    fun cancellationPropagatesOutOfPrepare() = runBlocking {
        val target = temp.newFolder("steam")
        val ops = FakeOps(
            downloadTarget = target,
            stagingDir = temp.newFolder("staging"),
            steamEvents = flow { throw CancellationException("cancelled") },
        )
        val plan = SourcePreparation.plan(download = creds, gog = false, ops = ops) as SourcePreparation.SourcePlan.Ready
        var cancelled = false
        try {
            SourcePreparation.prepare(
                plan = plan,
                out = temp.newFolder("out"),
                ops = ops,
                onStep = { _, _ -> },
                onProgress = { _, _, _ -> },
                onGogChosen = {},
            )
        } catch (_: CancellationException) {
            cancelled = true
        }
        assertTrue(cancelled)
    }

    private class FakeOps(
        private val installerSource: Uri? = null,
        private val gogTarget: File? = null,
        private val pendingCopy: Pair<File, File>? = null,
        private val downloadTarget: File? = null,
        private val depotDir: File? = null,
        private val stagingDir: File? = null,
        private val interrupted: Boolean = false,
        private val copyNeeded: Boolean = false,
        private val copyTarget: File? = null,
        private val copyProblem: String? = null,
        private val gogProblem: String? = null,
        private val steamPresent: Boolean = false,
        private val steamEvents: Flow<DepotFetcher.Event> = emptyFlow(),
        private val copyEvents: Flow<SourcePreparation.Progress> = emptyFlow(),
        private val gogDownloadEvents: Flow<SourcePreparation.Progress> = emptyFlow(),
        private val gogDownloaded: File? = null,
        private val gogUnpackEvents: Flow<SourcePreparation.Progress> = emptyFlow(),
    ) : SourcePreparation.Ops {
        val logs = mutableListOf<String>()
        var cleared = 0
        var chosenInstaller: Uri? = null

        override fun installerSource(): Uri? = installerSource
        override fun gogTarget(): File? = gogTarget
        override fun pendingCopy(): Pair<File, File>? = pendingCopy
        override fun downloadTarget(): File? = downloadTarget
        override fun depotDir(): File? = depotDir
        override fun stagingDir(): File? = stagingDir
        override fun isInterrupted(dir: File): Boolean = interrupted
        override fun isCopyNeeded(dir: File): Boolean = copyNeeded
        override fun copyTarget(dir: File): File? = copyTarget
        override fun log(message: String) {
            logs += message
        }
        override suspend fun sourcesBytes(out: File): Long = 0L
        override suspend fun copyProblem(depot: File, reclaimable: Long): String? = copyProblem
        override suspend fun gogProblem(uri: Uri, reclaimable: Long): String? = gogProblem
        override fun isSteamPresent(depot: File): Boolean = steamPresent
        override fun downloadSteam(
            creds: TokenStore.Credentials,
            depot: File,
            staging: File,
        ): Flow<DepotFetcher.Event> = steamEvents
        override suspend fun clearGameDerived(out: File) {
            cleared++
        }
        override fun copyDepot(depot: File): Flow<SourcePreparation.Progress> = copyEvents
        override fun downloadGog(): Flow<SourcePreparation.Progress> = gogDownloadEvents
        override suspend fun gogDownloaded(): File? = gogDownloaded
        override suspend fun chooseGogInstaller(uri: Uri) {
            chosenInstaller = uri
        }
        override fun unpackGog(uri: Uri): Flow<SourcePreparation.Progress> = gogUnpackEvents
    }
}
