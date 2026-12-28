package dev.silksong.launcher

import dev.silksong.launcher.profiles.GameProfiles
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test

class SaveLayoutTest {
    private val hollowKnight = GameProfiles.find("hollow-knight")!!
    private val silksong = GameProfiles.find("silksong")!!

    @Test
    fun hollowKnightsSavesAreToldFromTheAppsOwnFiles() {
        val synced = hollowKnight.saves.synced
        for (name in listOf("user1.dat", "user4.dat", "user1_1.5.12620.dat")) assertTrue(name, synced.matches(name))
        for (name in listOf("user5.dat", "user1.dat.bak1", "user1.dat.new", "shared.dat", "launcher.log", "preset.dat", "user1_slot2.dat", "voices")) {
            assertFalse(name, synced.matches(name))
        }
    }

    @Test
    fun silksongKeepsSyncingWhatItDid() {
        val synced = silksong.saves.synced
        for (name in listOf("user1.dat", "user1.dat.bak12", "user1_1.0.29980.dat", "shared.dat", "shared.dat.bak", "restoreData2.dat", "NodeLrestoreData1.dat")) {
            assertTrue(name, synced.matches(name))
        }
        for (name in listOf(".thumbs", "user1.dat.new", ".user1.dat.part", "user1.dat.part")) assertFalse(name, synced.matches(name))
    }

    @Test
    fun aFileNameTellsItsSlot() {
        assertEquals(1, SaveName.slot("user1.dat"))
        assertEquals(2, SaveName.slot("user2.dat.bak11"))
        assertEquals(3, SaveName.slot("user3_1.5.12620.dat"))
        assertEquals(2, SaveName.slot("restoreData2.dat"))
        assertEquals(1, SaveName.slot("NodeLrestoreData1.dat"))
        assertEquals(0, SaveName.slot("shared.dat"))
        assertEquals(0, SaveName.slot("user10.dat"))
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

        assertTrue(SteamCloudStore.inFolder("${hk}user1.dat", hk))
        assertFalse(SteamCloudStore.inFolder("${ss}42/user1.dat", hk))
        assertFalse(SteamCloudStore.inFolder("${ss}42/Restore_Points1/user1.dat", "${ss}42/"))
        assertFalse(SteamCloudStore.inFolder("user1.dat", hk))
    }
}
