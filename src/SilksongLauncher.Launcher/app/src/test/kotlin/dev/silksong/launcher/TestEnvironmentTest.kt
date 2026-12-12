package dev.silksong.launcher

import android.content.Context
import androidx.test.core.app.ApplicationProvider
import org.junit.Assert.assertEquals
import org.junit.Test
import org.junit.runner.RunWith
import org.robolectric.RobolectricTestRunner

@RunWith(RobolectricTestRunner::class)
class TestEnvironmentTest {
    @Test
    fun robolectric_loads_launcher_resources() {
        val context = ApplicationProvider.getApplicationContext<Context>()

        assertEquals("Dual Souls", context.getString(R.string.launcher_app_name))
    }

    @Test
    fun save_transfer_actions_name_the_cloud_without_arrows() {
        val context = ApplicationProvider.getApplicationContext<Context>()

        assertEquals("Download cloud saves", context.getString(R.string.action_pull_saves))
        assertEquals("Downloading cloud saves…", context.getString(R.string.action_pull_saves_busy))
        assertEquals("Upload cloud saves", context.getString(R.string.action_push_saves))
        assertEquals("Uploading cloud saves…", context.getString(R.string.action_push_saves_busy))
    }
}
