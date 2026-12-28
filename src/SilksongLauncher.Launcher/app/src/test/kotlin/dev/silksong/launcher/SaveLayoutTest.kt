package dev.silksong.launcher

import dev.silksong.launcher.profiles.GameProfiles
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test

class SaveLayoutTest {
    private val hollowKnight = GameProfiles.find("hollow-knight")!!
    private val silksong = GameProfiles.find("silksong")!!

    @Test
    fun hollowKnightsSavesAreToldFromTheAppsOwnFiles() {
        val synced = hollowKnight.saves.synced
        for (name in listOf("user1.dat", "user4.dat", "user1_1.5.12620.dat", "shared.dat")) assertTrue(name, synced.matches(name))
        for (name in listOf("user5.dat", "user1.dat.bak1", "user1.dat.new", "shared.dat.bak", "shared.dat.new", "myshared.dat", "launcher.log", "preset.dat", "user1_slot2.dat", "voices")) {
            assertFalse(name, synced.matches(name))
        }
    }

    @Test
    fun silksongSyncsItsSlotsTheirVersionCopiesAndWhatTheyShare() {
        val synced = silksong.saves.synced
        for (name in listOf("user1.dat", "user4.dat", "user1_1.0.29980.dat", "user2_1.1.33502.dat", "shared.dat",
            "Restore_Points1/restoreData2.dat", "Restore_Points4/NODELrestoreData12.dat")) {
            assertTrue(name, synced.matches(name))
        }
        for (name in listOf(
            "user.dat", "user0.dat", "user5.dat", "user10.dat", "user12_1.0.29980.dat", "user5_1.0.29980.dat", "user1_slot2.dat",
            "user1.dat.bak1", "user1.dat.new", ".user1.dat.part", "user1.dat.part", "shared.dat.bak", "myshared.dat",
            "settings.json", "restoreData2.dat", ".thumbs", "Restore_Points5/restoreData2.dat", "Restore_Points1/user1.dat",
            "Restore_Points1/restoreData2.dat.bak", "Restore_Points1/.restoreData2.dat.part", "Restore_Points1/../user1.dat",
            "Restore_Points1/a/restoreData2.dat", "Restore_Points1",
        )) assertFalse(name, synced.matches(name))
    }

    @Test
    fun aFileNameTellsItsSlot() {
        assertEquals(1, SaveName.slot("user1.dat"))
        assertEquals(2, SaveName.slot("user2.dat.bak11"))
        assertEquals(3, SaveName.slot("user3_1.5.12620.dat"))
        assertEquals(0, SaveName.slot("shared.dat"))
        assertEquals(0, SaveName.slot("user10.dat"))
        assertEquals(2, SaveName.slot("Restore_Points2/restoreData14.dat"))
        for (name in listOf("user3_1.5.12620.dat", "Restore_Points2/restoreData14.dat")) assertTrue(name, SaveName.isCopy(name))
        for (name in listOf("user3.dat", "shared.dat")) assertFalse(name, SaveName.isCopy(name))
    }

    @Test
    fun eachGameHasItsOwnFolderOnSteam() {
        val hk = "%WinAppDataLocalLow%Team Cherry/Hollow Knight/"
        val ss = "%WinAppDataLocalLow%Team Cherry/Hollow Knight Silksong/"
        fun prefix(profile: dev.silksong.launcher.profiles.GameProfile, vararg names: String) =
            SteamCloudStore.cloudPrefix(profile, 42, names.toList())

        assertEquals(hk, prefix(hollowKnight))
        assertEquals("elsewhere is not its saves", hk, prefix(hollowKnight, "user1.dat"))
        assertEquals("${ss}42/", prefix(silksong))
        assertEquals("${ss}42/", prefix(silksong, "${ss}7/user1.dat", "${ss}42/user1.dat"))
        assertEquals("${ss}7/", prefix(silksong, "${ss}7/Restore_Points1/user1.dat", "${ss}7/user1.dat"))

        assertEquals("restore points alone", "${ss}7/", prefix(silksong, "${ss}7/Restore_Points1/restoreData1.dat"))
        assertEquals("${ss}42/", prefix(silksong, "${ss}8/user1.dat", "${ss}7/user1.dat", "${ss}42/Restore_Points1/restoreData1.dat"))
        assertEquals("no account's folder", "${ss}42/", prefix(silksong, "${ss}user1.dat", "${ss}Restore_Points1/restoreData1.dat", "${ss}7"))
        try {
            prefix(silksong, "${ss}7/user1.dat", "${ss}8/Restore_Points1/restoreData1.dat")
            fail("two accounts, and neither is this one")
        } catch (_: java.io.IOException) { }

        assertTrue(SteamCloudStore.inFolder("${hk}user1.dat", hk))
        assertFalse(SteamCloudStore.inFolder("${ss}42/user1.dat", hk))
        assertTrue(SteamCloudStore.inFolder("${ss}42/Restore_Points1/restoreData1.dat", "${ss}42/"))
        assertFalse(SteamCloudStore.inFolder("${ss}7/user1.dat", "${ss}42/"))
        assertFalse(SteamCloudStore.inFolder("user1.dat", hk))
    }
}
