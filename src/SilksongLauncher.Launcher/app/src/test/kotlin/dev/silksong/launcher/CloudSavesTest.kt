package dev.silksong.launcher

import android.app.Activity
import dev.silksong.launcher.profiles.HollowKnightProfile
import dev.silksong.launcher.profiles.SilksongProfile
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.Robolectric
import org.robolectric.RobolectricTestRunner
import org.robolectric.annotation.Config

@RunWith(RobolectricTestRunner::class)
@Config(sdk = [28])
class CloudSavesTest {

    @Test
    fun onlyEqualSidesAreCalledUpToDate() {
        val activity = Robolectric.buildActivity(Activity::class.java).get()
        for (profile in listOf(HollowKnightProfile, SilksongProfile)) {
            fun told(result: SaveSync.Outcome) = CloudSaves(activity, profile).describe(result)
            assertEquals("cloud saves up to date", told(SaveSync.Outcome()))
            assertEquals("no saves in the cloud yet", told(SaveSync.Outcome(cloudEmpty = true)))
            assertEquals("said once", "no saves in the cloud yet", told(SaveSync.Outcome(cloudEmpty = true, notUploaded = 2)))
            assertEquals("2 save file(s) on this device not uploaded yet", told(SaveSync.Outcome(notUploaded = 2)))
            assertEquals(
                "1 save file(s) downloaded, 2 save file(s) on this device not uploaded yet",
                told(SaveSync.Outcome(downloaded = 1, notUploaded = 2)),
            )
        }
    }
}
