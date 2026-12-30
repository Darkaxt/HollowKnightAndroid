package dev.silksong.launcher

import android.app.ApplicationExitInfo
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Rule
import org.junit.Test
import org.junit.rules.TemporaryFolder

class MonoRuntimeBudgetTest {
    @get:Rule val temp = TemporaryFolder()

    private val pkg = "io.github.darkaxt.dualsouls"
    private val launcher = "$pkg:launcher"
    private val builder = "$pkg:builder"
    private val builder2 = "$pkg:builder2"
    private val initial = MonoRuntime.Budget(cores = 8, heapMb = 0)
    private val inputHash = "abc123"

    @Test
    fun launcherLowMemoryKillTightensBudget() {
        val attempt = MonoRuntime.BudgetAttempt(1_000L, initial, inputHash)
        val exits = listOf(
            MonoRuntime.ExitRecord(builder, ApplicationExitInfo.REASON_LOW_MEMORY, 1_599L),
            MonoRuntime.ExitRecord(launcher, ApplicationExitInfo.REASON_LOW_MEMORY, 1_500L),
        )
        assertEquals(initial.tighter(), MonoRuntime.resolveInterruptedBudget(attempt, pkg, exits))
    }

    @Test
    fun barePackageNameOrBuilderOnlyDoesNotMatchLauncher() {
        val attempt = MonoRuntime.BudgetAttempt(1_000L, initial, inputHash)
        val exits = listOf(
            MonoRuntime.ExitRecord(pkg, ApplicationExitInfo.REASON_LOW_MEMORY, 1_500L),
            MonoRuntime.ExitRecord(builder, ApplicationExitInfo.REASON_LOW_MEMORY, 1_510L),
            MonoRuntime.ExitRecord(builder2, ApplicationExitInfo.REASON_LOW_MEMORY, 1_520L),
        )
        assertNull(MonoRuntime.resolveInterruptedBudget(attempt, pkg, exits))
    }

    @Test
    fun repeatedLowMemoryKillsStepDownToFloor() {
        val step1 = initial.tighter()!!
        val step2 = step1.tighter()!!
        val floor = step2.tighter()!!
        assertNull(floor.tighter())

        val exits = listOf(MonoRuntime.ExitRecord(launcher, ApplicationExitInfo.REASON_LOW_MEMORY, 2_000L))
        assertEquals(step2, MonoRuntime.resolveInterruptedBudget(MonoRuntime.BudgetAttempt(1_000L, step1, inputHash), pkg, exits))
        assertEquals(floor, MonoRuntime.resolveInterruptedBudget(MonoRuntime.BudgetAttempt(1_000L, step2, inputHash), pkg, exits))
        assertEquals(floor, MonoRuntime.resolveInterruptedBudget(MonoRuntime.BudgetAttempt(1_000L, floor, inputHash), pkg, exits))
    }

    @Test
    fun nonLowMemoryExitsKeepInitialBudget() {
        val attempt = MonoRuntime.BudgetAttempt(1_000L, initial, inputHash)
        val nonMemoryReasons = listOf(
            ApplicationExitInfo.REASON_USER_REQUESTED,
            ApplicationExitInfo.REASON_USER_STOPPED,
            ApplicationExitInfo.REASON_CRASH,
            ApplicationExitInfo.REASON_CRASH_NATIVE,
            ApplicationExitInfo.REASON_SIGNALED,
            ApplicationExitInfo.REASON_OTHER,
        )
        for (reason in nonMemoryReasons) {
            val exits = listOf(MonoRuntime.ExitRecord(launcher, reason, 1_500L))
            assertNull("reason $reason should keep initial budget", MonoRuntime.resolveInterruptedBudget(attempt, pkg, exits))
        }
    }

    @Test
    fun launcherClosedByPlayerFirstThenLowMemoryLaterKeepsInitialBudget() {
        val attempt = MonoRuntime.BudgetAttempt(1_000L, initial, inputHash)
        // Android returns newest first: a later idle low-memory kill must not
        // override the earlier player-closed exit.
        val exits = listOf(
            MonoRuntime.ExitRecord(launcher, ApplicationExitInfo.REASON_LOW_MEMORY, 5_000L),
            MonoRuntime.ExitRecord(launcher, ApplicationExitInfo.REASON_USER_REQUESTED, 1_500L),
        )
        assertNull(MonoRuntime.resolveInterruptedBudget(attempt, pkg, exits))
    }

    @Test
    fun exitBeforeConversionStartedIsIgnored() {
        val attempt = MonoRuntime.BudgetAttempt(2_000L, initial, inputHash)
        val exits = listOf(MonoRuntime.ExitRecord(launcher, ApplicationExitInfo.REASON_LOW_MEMORY, 1_999L))
        assertNull(MonoRuntime.resolveInterruptedBudget(attempt, pkg, exits))
    }

    @Test
    fun cancelledAttemptClearsMarkerSoLaterLowMemoryInBackgroundIsIgnored() {
        val root = temp.newFolder("out")
        Il2cppConverter.writeBudgetAttempt(root, MonoRuntime.BudgetAttempt(1_000L, initial, inputHash))
        // Cancellation while the launcher lives clears the attempt marker in finally.
        Il2cppConverter.clearBudgetAttempt(root)
        assertNull(Il2cppConverter.readBudgetAttempt(root))
    }

    @Test
    fun resolvedAttemptPersistsBudgetAcrossBuilderRunsUntilInputChanges() {
        val root = temp.newFolder("out")
        val tighter = initial.tighter()!!
        Il2cppConverter.writeBudgetAttempt(
            root,
            MonoRuntime.BudgetAttempt(1_000L, initial, inputHash, resolvedBudget = tighter),
        )
        val read = Il2cppConverter.readBudgetAttempt(root)
        assertEquals(tighter, read?.resolvedBudget)
        assertEquals(inputHash, read?.inputHash)
    }
}
