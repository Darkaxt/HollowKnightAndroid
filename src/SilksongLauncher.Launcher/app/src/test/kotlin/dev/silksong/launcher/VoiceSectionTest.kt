package dev.silksong.launcher

import android.app.Activity
import android.app.AlertDialog
import android.content.Context
import android.content.Intent
import android.view.KeyEvent
import android.view.View
import android.widget.Button
import android.widget.SeekBar
import android.widget.Switch
import android.widget.TextView
import androidx.test.core.app.ApplicationProvider
import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.HollowKnightProfile
import dev.silksong.launcher.profiles.ProfileBuildPaths
import dev.silksong.launcher.profiles.SelectedGameStore
import dev.silksong.launcher.profiles.SilksongProfile
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.Shadows.shadowOf
import org.robolectric.annotation.Config
import org.robolectric.shadows.ShadowAlertDialog
import java.io.File
import java.io.IOException
import java.io.InputStream
import java.util.concurrent.CopyOnWriteArrayList
import java.util.concurrent.CountDownLatch

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [28])
class VoiceSectionTest {

    private val context: Context = ApplicationProvider.getApplicationContext()
    private val external get() = context.getExternalFilesDir(null)!!
    private val voices get() = File(external, "voices")
    private val volume get() = File(voices, "settings.txt")

    @Before fun setUp() {
        voices.deleteRecursively()
        SettingsStore(context, HollowKnightProfile).voices = false
        asked.clear()
        serve { VoiceNetwork.Answer(404, null, ByteArray(0).inputStream()) }
    }

    @After fun tearDown() {
        VoiceImport.cancel()
        until { !VoiceImport.state.value.busy }
        setUp()
        VoiceImport.network = VoiceHttps
    }

    private val asked = CopyOnWriteArrayList<String>()

    private fun serve(answer: () -> VoiceNetwork.Answer) {
        VoiceImport.network = object : VoiceNetwork {
            override val pauses = emptyList<Long>()
            override fun open(url: String, from: Long): VoiceNetwork.Answer {
                asked += url
                return answer()
            }
        }
    }

    /** The import runs in other threads, and what it says reaches the screen through the main one. */
    private fun until(reached: () -> Boolean) {
        val deadline = System.nanoTime() + 10_000_000_000
        while (true) {
            shadowOf(android.os.Looper.getMainLooper()).idle()
            if (reached()) return
            assertTrue("still ${VoiceImport.state.value}", System.nanoTime() < deadline)
            Thread.sleep(10)
        }
    }

    private fun status(activity: Activity) = activity.findViewById<TextView>(R.id.tv_voices_status).text.toString()

    private fun install() {
        voices.mkdirs()
        File(voices, "recordings.bundle").writeText("sound")
    }

    private fun installMenu() {
        File(voices, "extras").mkdirs()
        File(voices, "extras/credits.bundle").writeText("scene")
        File(voices, "extras/pictures.txt").writeText("taken")
    }

    private fun exported(profile: GameProfile): List<String> {
        val file = File(external, "game-settings.txt")
        // Windows, where these tests run, does not rename over a file that is there. Android does.
        file.delete()
        SettingsStore(context, profile).exportForGame(context)
        return file.readLines().filter { it.startsWith("voices") }
    }

    private fun settings(profile: GameProfile, block: (Activity) -> Unit) {
        SelectedGameStore(context).set(profile)
        val controller = Robolectric.buildActivity(SettingsActivity::class.java).setup()
        try {
            block(controller.get())
        } finally {
            controller.pause().stop().destroy()
        }
    }

    @Test fun `the switch is off by default and only Hollow Knight is told about it`() {
        assertEquals(listOf("voices=false"), exported(HollowKnightProfile))
        SettingsStore(context, HollowKnightProfile).voices = true
        assertEquals(listOf("voices=true"), exported(HollowKnightProfile))
        assertEquals(emptyList<String>(), exported(SilksongProfile))
    }

    @Test fun `Silksong shows nothing of the voices`() {
        settings(SilksongProfile) { assertEquals(View.GONE, it.findViewById<View>(R.id.group_voices).visibility) }
        settings(HollowKnightProfile) { assertEquals(View.VISIBLE, it.findViewById<View>(R.id.group_voices).visibility) }
    }

    @Test fun `without recordings the switch downloads them and is off again when that fails`() = settings(HollowKnightProfile) { activity ->
        val switch = activity.findViewById<Switch>(R.id.sw_voices)
        switch.performClick()
        assertNull(shadowOf(activity).nextStartedActivityForResult)
        until { status(activity) == activity.getString(R.string.settings_voices_not_found) }
        assertEquals(listOf(VoiceRemote.RECORDINGS.url), asked.toList())
        assertFalse(switch.isChecked)
        assertFalse(SettingsStore(context, HollowKnightProfile).voices)
    }

    @Test fun `the switch and Cancel both end a download that hangs`() {
        for (button in listOf(R.id.sw_voices, R.id.btn_voices_cancel)) settings(HollowKnightProfile) { activity ->
            serve {
                val closed = CountDownLatch(1)
                val hanging = object : InputStream() {
                    override fun read(): Int {
                        closed.await()
                        throw IOException("closed")
                    }
                }
                VoiceNetwork.Answer(200, null, hanging) { closed.countDown() }
            }
            asked.clear()
            val switch = activity.findViewById<Switch>(R.id.sw_voices)
            switch.performClick()
            until { asked.isNotEmpty() && status(activity) == activity.getString(R.string.settings_voices_downloading, 0) }
            assertTrue(switch.isChecked)
            assertFalse(SettingsStore(context, HollowKnightProfile).voices)
            activity.findViewById<View>(button).performClick()
            until { status(activity) == activity.getString(R.string.settings_voices_cancelled) }
            assertFalse(switch.isChecked)
            assertFalse(SettingsStore(context, HollowKnightProfile).voices)
            assertEquals(emptyList<String>(), voices.list()!!.toList())
        }
    }

    @Test fun `opening Settings tries missing menu extras once and leaves the voices on`() {
        install()
        VoiceFiles(voices).want(VoiceFiles.Kind.MENU)
        SettingsStore(context, HollowKnightProfile).voices = true
        settings(HollowKnightProfile) { activity ->
            until { status(activity) == activity.getString(R.string.settings_voices_menu_missing) }
            assertEquals(listOf(VoiceRemote.MENU.url), asked.toList())
            assertTrue(activity.findViewById<Switch>(R.id.sw_voices).isChecked)
            assertTrue(SettingsStore(context, HollowKnightProfile).voices)
        }
    }

    @Test fun `a file of the player's own is chosen with the button`() = settings(HollowKnightProfile) { activity ->
        activity.findViewById<Button>(R.id.btn_voices_choose).performClick()
        val picker = shadowOf(activity).nextStartedActivityForResult.intent
        assertEquals(Intent.ACTION_OPEN_DOCUMENT, picker.action)
        assertEquals("*/*", picker.type)
        assertNull(shadowOf(activity).nextStartedActivityForResult)
    }

    @Test fun `with recordings the switch goes on and removing them turns it off`() {
        install()
        installMenu()
        settings(HollowKnightProfile) { activity ->
            val switch = activity.findViewById<Switch>(R.id.sw_voices)
            switch.performClick()
            assertTrue(SettingsStore(context, HollowKnightProfile).voices)
            assertEquals(emptyList<String>(), asked.toList())
            activity.findViewById<Button>(R.id.btn_voices_remove).performClick()
            // The recordings, the menu's extras, everything.
            shadowOf(ShadowAlertDialog.getLatestAlertDialog()).clickOnItem(2)
            assertTrue(File(voices, "recordings.bundle").exists())
            ShadowAlertDialog.getLatestAlertDialog().getButton(AlertDialog.BUTTON_POSITIVE).performClick()
            shadowOf(android.os.Looper.getMainLooper()).idle()
            assertFalse(File(voices, "recordings.bundle").exists())
            assertFalse(switch.isChecked)
            assertFalse(SettingsStore(context, HollowKnightProfile).voices)
        }
    }

    @Test fun `the pad changes the volume and showing it writes nothing`() {
        voices.mkdirs()
        volume.writeText("scroll-lock=true\nvolume=7\n")
        settings(HollowKnightProfile) { activity ->
            val bar = activity.findViewById<SeekBar>(R.id.sb_voices_volume)
            assertEquals(7, bar.progress)
            assertEquals("7", activity.findViewById<TextView>(R.id.tv_voices_volume).text.toString())
            assertEquals("scroll-lock=true\nvolume=7\n", volume.readText())
            bar.onKeyDown(KeyEvent.KEYCODE_DPAD_LEFT, KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_DPAD_LEFT))
            assertEquals("scroll-lock=true\nvolume=6\n", volume.readText())
            bar.onKeyDown(KeyEvent.KEYCODE_DPAD_RIGHT, KeyEvent(KeyEvent.ACTION_DOWN, KeyEvent.KEYCODE_DPAD_RIGHT))
            assertEquals("scroll-lock=true\nvolume=7\n", volume.readText())
        }
    }

    @Test fun `coming back shows what the game set meanwhile`() {
        SelectedGameStore(context).set(HollowKnightProfile)
        val controller = Robolectric.buildActivity(SettingsActivity::class.java).setup()
        try {
            controller.pause()
            voices.mkdirs()
            volume.writeText("volume=2\n")
            controller.resume()
            assertEquals(2, controller.get().findViewById<SeekBar>(R.id.sb_voices_volume).progress)
            assertEquals("volume=2\n", volume.readText())
        } finally {
            controller.pause().stop().destroy()
        }
    }

    @Test fun `a reset with or without the game files and a cleared cache keep recordings and volume`() {
        install()
        volume.writeText("volume=3\n")
        val paths = ProfileBuildPaths(context.filesDir, external, HollowKnightProfile)
        BuildReset.clearCache(context, paths)
        BuildReset.clearGenerated(paths)
        BuildReset.clear(context, paths, removeGameFiles = true)
        assertEquals("sound", File(voices, "recordings.bundle").readText())
        assertEquals("volume=3\n", volume.readText())
    }

    @Test fun `a copy that was cut off is thrown away and says so`() {
        install()
        File(voices, "incoming.part").writeText("half")
        VoiceImport.resume(context)
        until { !VoiceImport.state.value.busy }
        assertEquals(VoiceImport.State.Failed(VoiceImport.Problem.INTERRUPTED), VoiceImport.state.value)
        assertFalse(File(voices, "incoming.part").exists())
        assertEquals("sound", File(voices, "recordings.bundle").readText())
    }
}
