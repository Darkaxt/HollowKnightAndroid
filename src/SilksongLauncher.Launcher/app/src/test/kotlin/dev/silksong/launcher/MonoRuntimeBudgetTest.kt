package dev.silksong.launcher

import android.app.ApplicationExitInfo
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Test

class MonoRuntimeBudgetTest {

    private val pkg = "dev.silksong.launcher"
    private val initial = MonoRuntime.Budget(cores = 8, heapMb = 0)
    private val inputHash = "abc123"

    @Test
    fun firstRunUsesInitialBudget() {
        val (budget, note) = MonoRuntime.resumeBudget(
            initial = initial,
            previous = null,
            inputHash = inputHash,
            packageName = pkg,
            exits = listOf(MonoRuntime.ExitRecord(pkg, ApplicationExitInfo.REASON_LOW_MEMORY, 2_000L)),
        )
        assertEquals(initial, budget)
        assertNull(note)
    }

    @Test
    fun launcherLowMemoryKillTightensBudget() {
        val attempt = MonoRuntime.BudgetAttempt(1_000L, initial, inputHash)
        val (budget, note) = MonoRuntime.resumeBudget(
            initial = initial,
            previous = attempt,
            inputHash = inputHash,
            packageName = pkg,
            exits = listOf(MonoRuntime.ExitRecord(pkg, ApplicationExitInfo.REASON_LOW_MEMORY, 1_500L)),
        )
        assertEquals(initial.tighter(), budget)
        assertNotNull(note)
    }

    @Test
    fun builderLowMemoryKillTightensBudget() {
        val attempt = MonoRuntime.BudgetAttempt(1_000L, initial, inputHash)
        val (budget, note) = MonoRuntime.resumeBudget(
            initial = initial,
            previous = attempt,
            inputHash = inputHash,
            packageName = pkg,
            exits = listOf(MonoRuntime.ExitRecord("$pkg:mono_a", ApplicationExitInfo.REASON_LOW_MEMORY, 1_500L)),
        )
        assertEquals(initial.tighter(), budget)
        assertNotNull(note)
    }

    @Test
    fun repeatedLowMemoryKillsStepDownToFloor() {
        val step1 = initial.tighter()!!
        val step2 = step1.tighter()!!
        val floor = step2.tighter()!!
        assertNull(floor.tighter())

        val exits = listOf(MonoRuntime.ExitRecord(pkg, ApplicationExitInfo.REASON_LOW_MEMORY, 2_000L))
        assertEquals(step2, MonoRuntime.resumeBudget(initial, MonoRuntime.BudgetAttempt(1_000L, step1, inputHash), inputHash, pkg, exits).first)
        assertEquals(floor, MonoRuntime.resumeBudget(initial, MonoRuntime.BudgetAttempt(1_000L, step2, inputHash), inputHash, pkg, exits).first)
        assertEquals(floor, MonoRuntime.resumeBudget(initial, MonoRuntime.BudgetAttempt(1_000L, floor, inputHash), inputHash, pkg, exits).first)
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
            val (budget, note) = MonoRuntime.resumeBudget(
                initial = initial,
                previous = attempt,
                inputHash = inputHash,
                packageName = pkg,
                exits = listOf(MonoRuntime.ExitRecord(pkg, reason, 1_500L)),
            )
            assertEquals("reason $reason should keep initial budget", initial, budget)
            assertNull(note)
        }
    }

    @Test
    fun exitBeforeConversionStartedIsIgnored() {
        val attempt = MonoRuntime.BudgetAttempt(2_000L, initial, inputHash)
        val (budget, note) = MonoRuntime.resumeBudget(
            initial = initial,
            previous = attempt,
            inputHash = inputHash,
            packageName = pkg,
            exits = listOf(MonoRuntime.ExitRecord(pkg, ApplicationExitInfo.REASON_LOW_MEMORY, 1_999L)),
        )
        assertEquals(initial, budget)
        assertNull(note)
    }

    @Test
    fun changedInputResetsToInitialBudget() {
        val attempt = MonoRuntime.BudgetAttempt(1_000L, initial, "older-input")
        val (budget, note) = MonoRuntime.resumeBudget(
            initial = initial,
            previous = attempt,
            inputHash = inputHash,
            packageName = pkg,
            exits = listOf(MonoRuntime.ExitRecord(pkg, ApplicationExitInfo.REASON_LOW_MEMORY, 1_500L)),
        )
        assertEquals(initial, budget)
        assertNull(note)
    }
}
