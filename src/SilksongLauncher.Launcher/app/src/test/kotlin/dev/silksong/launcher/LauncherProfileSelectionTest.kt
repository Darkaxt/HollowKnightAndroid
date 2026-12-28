package dev.silksong.launcher

import android.content.Context
import android.content.Intent
import android.os.Looper
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.FrameLayout
import android.widget.ImageView
import android.widget.TextView
import androidx.test.core.app.ApplicationProvider
import dev.silksong.launcher.profiles.GameProfiles
import dev.silksong.launcher.profiles.ProfileBuildPaths
import dev.silksong.launcher.profiles.SelectedGameStore
import dev.silksong.launcher.runtime.GameLifecycleAuthority
import dev.silksong.launcher.runtime.GameProcessState
import dev.silksong.launcher.skins.ui.SkinsActivity
import dev.silksong.launcher.shortcuts.GameShortcutContract
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf

@RunWith(RobolectricTestRunner::class)
class LauncherProfileSelectionTest {
    private lateinit var context: Context

    @Before
    fun setUp() {
        context = ApplicationProvider.getApplicationContext()
        GameLifecycleAuthority.clearProcessLaunchPending()
        SelectedGameStore(context).set(GameProfiles.require("silksong"))
    }

    @Test
    fun `launcher renders both registered games and persisted selection`() {
        val activity = Robolectric.buildActivity(LauncherActivity::class.java).setup().get()

        val hollowKnight = activity.findViewById<GameCardView>(R.id.radio_hollow_knight)
        val silksong = activity.findViewById<GameCardView>(R.id.radio_silksong)
        assertFalse(hollowKnight.isChecked)
        assertTrue(silksong.isChecked)
        assertTrue(collectText(hollowKnight).none { it == "Hollow Knight" })
        assertTrue(collectText(silksong).none { it == "Hollow Knight: Silksong" })
        assertEquals(
            "Not ported",
            activity.findViewById<TextView>(R.id.txt_hollow_knight_status).text.toString(),
        )
        assertEquals(
            requireNotNull(activity.getDrawable(R.drawable.game_card_hollow_knight_hero)).constantState,
            activity.findViewById<ImageView>(R.id.img_hollow_knight_hero).drawable.constantState,
        )
        assertEquals(
            requireNotNull(activity.getDrawable(R.drawable.game_card_silksong_logo)).constantState,
            activity.findViewById<ImageView>(R.id.img_silksong_logo).drawable.constantState,
        )
        val hollowKnightLogo = activity.findViewById<ImageView>(R.id.img_hollow_knight_logo)
        val silksongLogo = activity.findViewById<ImageView>(R.id.img_silksong_logo)
        assertEquals(Gravity.CENTER, (hollowKnightLogo.layoutParams as FrameLayout.LayoutParams).gravity)
        assertEquals(0, (hollowKnightLogo.layoutParams as FrameLayout.LayoutParams).bottomMargin)
        assertEquals(Gravity.CENTER, (silksongLogo.layoutParams as FrameLayout.LayoutParams).gravity)
        assertEquals(0, (silksongLogo.layoutParams as FrameLayout.LayoutParams).bottomMargin)
        // The shortcut pin moved off the card face to a long-press on the card.
        for (id in listOf("btn_pin_hollow_knight", "btn_pin_silksong", "txt_log", "log_scroll")) {
            assertEquals(id, 0, activity.resources.getIdentifier(id, "id", activity.packageName))
        }
        assertTrue(hollowKnight.isLongClickable)
        assertTrue(silksong.isLongClickable)
        assertTrue(hollowKnight.contentDescription.toString().contains("Long-press to pin"))
        assertEquals(
            0,
            activity.resources.getIdentifier(
                "txt_selected_game_status",
                "id",
                activity.packageName,
            ),
        )
        assertEquals(
            0,
            activity.resources.getIdentifier("btn_shortcut", "id", activity.packageName),
        )
    }

    @Test
    fun `choosing hollow knight persists before activity recreation`() {
        val controller = Robolectric.buildActivity(LauncherActivity::class.java).setup()
        val activity = controller.get()

        activity.findViewById<GameCardView>(R.id.radio_hollow_knight).performClick()

        assertEquals("hollow-knight", SelectedGameStore(context).get().id)
    }

    @Test
    fun `mods skins and settings are direct selected profile routes`() {
        SelectedGameStore(context).set(GameProfiles.require("hollow-knight"))
        val launcher = Robolectric.buildActivity(LauncherActivity::class.java).setup().get()

        val pluginsButton = launcher.findViewById<Button>(R.id.btn_mods)
        assertEquals("Plugins", pluginsButton.text.toString())
        pluginsButton.performClick()
        val modsIntent = shadowOf(launcher).nextStartedActivity
        assertEquals(ModsActivity::class.java.name, modsIntent.component?.className)

        launcher.findViewById<Button>(R.id.btn_skins).performClick()
        assertEquals(
            SkinsActivity::class.java.name,
            shadowOf(launcher).nextStartedActivity.component?.className,
        )

        launcher.findViewById<Button>(R.id.btn_settings).performClick()
        assertEquals(
            SettingsActivity::class.java.name,
            shadowOf(launcher).nextStartedActivity.component?.className,
        )

        val mods = Robolectric.buildActivity(ModsActivity::class.java, modsIntent).setup().get()
        val packageManagerCopy = collectText(mods.findViewById(android.R.id.content))
        assertTrue(packageManagerCopy.contains("Plugins — Hollow Knight"))
        assertTrue(packageManagerCopy.contains("Install a plugin from a folder"))
        assertEquals("hollow-knight", SelectedGameStore(context).get().id)
    }

    @Test
    fun `settings does not duplicate the home screen routes`() {
        val settings = Robolectric.buildActivity(SettingsActivity::class.java).setup().get()
        for (id in listOf("btn_settings_skins", "btn_settings_mods", "btn_settings_logs")) {
            assertEquals(id, 0, settings.resources.getIdentifier(id, "id", settings.packageName))
        }
        val launcher = Robolectric.buildActivity(LauncherActivity::class.java).setup().get()
        launcher.findViewById<Button>(R.id.btn_logs).performClick()
        assertEquals(LogActivity::class.java.name, shadowOf(launcher).nextStartedActivity.component?.className)
    }

    @Test
    fun `every game setting is offered for both games`() {
        for (game in listOf("hollow-knight", "silksong")) {
            SelectedGameStore(context).set(GameProfiles.require(game))
            val settings = Robolectric.buildActivity(SettingsActivity::class.java).setup().get()
            for (id in listOf(
                R.id.group_show_top_hud, R.id.sw_show_top_hud, R.id.sw_dual_screen, R.id.sw_wide_aspect,
                R.id.sw_skip_intro, R.id.sw_direct_present, R.id.sp_perf_overlay,
            )) {
                assertEquals(game, View.VISIBLE, settings.findViewById<View>(id).visibility)
            }
        }
    }

    @Test
    fun `production runtime does not show fake evidence banner`() {
        val activity = Robolectric.buildActivity(LauncherActivity::class.java).setup().get()

        assertEquals(View.GONE, activity.findViewById<TextView>(R.id.txt_runtime_banner).visibility)
    }

    @Test
    fun `unready selected profile opens shared setup instead of game`() {
        SelectedGameStore(context).set(GameProfiles.require("hollow-knight"))
        val activity = Robolectric.buildActivity(LauncherActivity::class.java).setup().get()

        activity.findViewById<Button>(R.id.btn_launch).performClick()

        val started = shadowOf(activity).nextStartedActivity
        assertEquals(SetupActivity::class.java.name, started.component?.className)
    }

    @Test
    fun `hollow knight setup does not invoke silksong legacy adoption`() {
        SelectedGameStore(context).set(GameProfiles.require("hollow-knight"))

        Robolectric.buildActivity(SetupActivity::class.java).setup().get()
    }

    @Test
    fun `hollow knight setup names the selected game instead of silksong`() {
        SelectedGameStore(context).set(GameProfiles.require("hollow-knight"))

        val activity = Robolectric.buildActivity(SetupActivity::class.java).setup().get()
        val copy = collectText(activity.findViewById(android.R.id.content))

        assertTrue(copy.any { it == "Hollow Knight" })
        assertFalse(copy.any { it == "Dual Souls" })
        assertTrue(copy.any { it == "Where is your copy of Hollow Knight?" })
        assertFalse(copy.any { it.contains("Silksong") })
    }

    @Test
    fun `recreated launcher clears process pending lease without instance return state`() {
        val pending = lifecycleAuthority("silksong")
        pending.markLaunchPending()
        val game = pending.acquireForGame()
        val controller = Robolectric.buildActivity(LauncherActivity::class.java).setup()
        try {
            assertEquals(GameProcessState.ACTIVE, pending.runIfInactive { Unit }.state)
            game.close()
            assertEquals(GameProcessState.INACTIVE, pending.runIfInactive { Unit }.state)
        } finally {
            game.close()
            controller.pause().stop().destroy()
            GameLifecycleAuthority.clearProcessLaunchPending()
        }
    }

    @Test
    fun `cross profile direct shortcut clears pending lease owned by previous profile`() {
        val pending = lifecycleAuthority("silksong")
        pending.markLaunchPending()
        val game = pending.acquireForGame()
        val shortcut = Intent(context, LauncherActivity::class.java).apply {
            action = GameShortcutContract.ACTION_DIRECT_LAUNCH
            putExtra(GameShortcutContract.PROFILE_ID_EXTRA, "hollow-knight")
        }
        val controller = Robolectric.buildActivity(LauncherActivity::class.java, shortcut).setup()
        try {
            assertEquals(GameProcessState.ACTIVE, pending.runIfInactive { Unit }.state)
            assertEquals("hollow-knight", SelectedGameStore(context).get().id)
            game.close()
            assertEquals(GameProcessState.INACTIVE, pending.runIfInactive { Unit }.state)
        } finally {
            game.close()
            controller.pause().stop().destroy()
            GameLifecycleAuthority.clearProcessLaunchPending()
        }
    }

    @Test
    fun `direct shortcut persists its exact profile then uses shared launch eligibility`() {
        val shortcut = Intent(context, LauncherActivity::class.java).apply {
            action = GameShortcutContract.ACTION_DIRECT_LAUNCH
            putExtra(GameShortcutContract.PROFILE_ID_EXTRA, "hollow-knight")
        }

        val activity = Robolectric.buildActivity(LauncherActivity::class.java, shortcut).setup().get()
        shadowOf(Looper.getMainLooper()).idle()

        assertEquals("hollow-knight", SelectedGameStore(context).get().id)
        assertEquals(
            SetupActivity::class.java.name,
            shadowOf(activity).nextStartedActivity.component?.className,
        )
    }

    @Test
    fun `direct shortcut rejects an unregistered profile without changing selection`() {
        val shortcut = Intent(context, LauncherActivity::class.java).apply {
            action = GameShortcutContract.ACTION_DIRECT_LAUNCH
            putExtra(GameShortcutContract.PROFILE_ID_EXTRA, "other-game")
        }

        val activity = Robolectric.buildActivity(LauncherActivity::class.java, shortcut).setup().get()
        shadowOf(Looper.getMainLooper()).idle()

        assertEquals("silksong", SelectedGameStore(context).get().id)
        assertEquals(null, shadowOf(activity).nextStartedActivity)
    }

    private fun lifecycleAuthority(profileId: String): GameLifecycleAuthority {
        val paths = ProfileBuildPaths(
            context.filesDir,
            requireNotNull(context.getExternalFilesDir(null)),
            GameProfiles.require(profileId),
        )
        return GameLifecycleAuthority.forModStateRoot(paths.modStateRoot)
    }

    private fun collectText(view: View): List<String> = when (view) {
        is TextView -> listOf(view.text.toString())
        is ViewGroup -> (0 until view.childCount).flatMap { collectText(view.getChildAt(it)) }
        else -> emptyList()
    }
}
