package dev.silksong.launcher.profiles

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import dev.silksong.launcher.AchievementRuns
import dev.silksong.launcher.BuildReset
import dev.silksong.launcher.CloudAccount
import dev.silksong.launcher.SettingsStore
import dev.silksong.launcher.TokenStore
import java.io.File
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class ProfileSettingsStoreTest {
    private lateinit var context: Context

    @Before
    fun setUp() {
        context = ApplicationProvider.getApplicationContext()
        context.getSharedPreferences("launcher_settings", Context.MODE_PRIVATE).edit().clear().commit()
        context.getSharedPreferences("launcher_settings.migrations", Context.MODE_PRIVATE).edit().clear().commit()
        for (profile in GameProfiles.all) {
            context.getSharedPreferences(
                ProfileSettingsStore.preferenceName(profile),
                Context.MODE_PRIVATE,
            ).edit().clear().commit()
        }
    }

    @After
    fun tearDown() = setUp()

    @Test
    fun `settings are independent for each profile`() {
        val hollowKnight = SettingsStore(context, GameProfiles.require("hollow-knight"))
        val silksong = SettingsStore(context, GameProfiles.require("silksong"))

        hollowKnight.autoPull = true
        hollowKnight.perfOverlayMode = SettingsStore.PerfOverlayMode.MINIMAL
        hollowKnight.directPresent = false

        assertTrue(hollowKnight.autoPull)
        assertEquals(SettingsStore.PerfOverlayMode.MINIMAL, hollowKnight.perfOverlayMode)
        assertFalse(hollowKnight.directPresent)
        assertFalse(silksong.autoPull)
        assertEquals(SettingsStore.PerfOverlayMode.OFF, silksong.perfOverlayMode)
        assertTrue(silksong.directPresent)
    }

    @Test
    fun `sending achievements belongs to one steam account in one game`() {
        fun key(name: String) = CloudAccount.Steam(TokenStore.Credentials(name, "token of $name")).key(context)
        for (profile in GameProfiles.all) {
            SettingsStore(context, profile).sendAchievements(key("first"), true)

            val later = SettingsStore(context, profile)
            assertTrue(later.sendsAchievements(key("first")))
            assertFalse(later.sendsAchievements(key("second")))
            for (other in GameProfiles.all - profile) {
                assertFalse(SettingsStore(context, other).sendsAchievements(key("first")))
            }

            later.sendAchievements(key("second"), false)
            assertTrue(later.sendsAchievements(key("first")))
            later.sendAchievements(key("first"), false)
            assertFalse(later.sendsAchievements(key("first")))
        }
    }

    @Test
    fun `a check without unlocked achievements names no names in the log`() {
        val none = context.getString(AchievementRuns.checkedMessage(0), 0, 63)
        assertEquals("Your Steam account has 0 of 63 achievements. Nothing was changed on the account.", none)
        val some = context.getString(AchievementRuns.checkedMessage(1), 1, 63)
        assertEquals(
            "Your Steam account has 1 of 63 achievements. Their names are in the log. Nothing was changed on the account.",
            some,
        )
    }

    @Test
    fun `legacy settings are adopted into silksong only once`() {
        context.getSharedPreferences("launcher_settings", Context.MODE_PRIVATE)
            .edit()
            .putBoolean("auto_pull", true)
            .putBoolean("dualscreen_enabled", false)
            .commit()

        val hollowKnight = SettingsStore(context, GameProfiles.require("hollow-knight"))
        val silksong = SettingsStore(context, GameProfiles.require("silksong"))

        assertFalse(hollowKnight.autoPull)
        assertTrue(silksong.autoPull)
        assertFalse(silksong.dualScreen)

        silksong.autoPull = false
        SettingsStore(context, GameProfiles.require("silksong"))
        assertFalse(SettingsStore(context, GameProfiles.require("silksong")).autoPull)
    }

    @Test
    fun `reset clears selected profile settings and preserves the other`() {
        val root = File("build/test-profile-settings-reset").absoluteFile
        root.deleteRecursively()
        val external = File(root, "external").apply { mkdirs() }
        val hollowKnightProfile = GameProfiles.require("hollow-knight")
        val silksongProfile = GameProfiles.require("silksong")
        val hollowKnight = SettingsStore(context, hollowKnightProfile)
        val silksong = SettingsStore(context, silksongProfile)
        hollowKnight.autoPush = true
        silksong.autoPush = true

        BuildReset.clear(
            context,
            ProfileBuildPaths(File(root, "files"), external, hollowKnightProfile),
        )

        assertFalse(SettingsStore(context, hollowKnightProfile).autoPush)
        assertTrue(SettingsStore(context, silksongProfile).autoPush)
        root.deleteRecursively()
    }
}
