package dev.silksong.launcher

import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test

class GogCloudStoreTest {

    @Test fun listsTheLiveFilesOfTheSavesFolder() {
        val json = """[
            {"name": "saves/user1.dat", "hash": "0123456789abcdef0123456789abcdef", "bytes": 120, "last_modified": "2026-04-02T20:34:00.123456+00:00"},
            {"name": "saves/user2.dat", "hash": "${GogCloudStore.DELETED_MD5}", "bytes": 20, "last_modified": "2026-04-02T20:34:00+00:00"},
            {"name": "saves/Restore_Points1/restoreData3.dat", "hash": "fedcba9876543210fedcba9876543210", "bytes": 120, "last_modified": "2026-04-02T20:34:00+00:00"},
            {"name": "config/settings.dat", "hash": "fedcba9876543210fedcba9876543210", "bytes": 5, "last_modified": "2026-04-02T20:34:00+00:00"}
        ]"""
        val files = GogCloudStore.parseListing(json)
        assertEquals(listOf(
            CloudFile("saves/user1.dat", "user1.dat", 120, 1775162040L, "0123456789abcdef0123456789abcdef"),
            CloudFile("saves/Restore_Points1/restoreData3.dat", "Restore_Points1/restoreData3.dat", 120, 1775162040L, "fedcba9876543210fedcba9876543210"),
        ), files)
    }

    @Test fun uploadsTheSameGzipEveryTimeWithItsMd5AsTheEtag() {
        val save = "the same save, twice".toByteArray()
        val first = GogCloudStore.gzip(save)
        // Galaxy compares the listed hash with the MD5 of its own gzip: an
        // upload whose bytes change with nothing but the time would read to
        // it as a conflict.
        Thread.sleep(1100)
        assertArrayEquals(first, GogCloudStore.gzip(save))
        assertEquals(32, GogCloudStore.md5Hex(first).length)
        assertArrayEquals(save, GogCloudStore.ungzipIfGzipped(first))
    }

    /** Two accounts on one device; [now] is who is signed in. */
    private class Accounts(var now: String) : GogSignIn {
        var duringToken: () -> Unit = {}
        val signedOut = mutableListOf<String>()
        override fun userId() = now
        override suspend fun gameToken(clientId: String, clientSecret: String, force: Boolean): GogAuth.Credentials {
            val asked = now
            duringToken()
            return GogAuth.Credentials("token of $asked", asked)
        }
        override fun signOut(userId: String) { signedOut += userId }
    }

    @Test fun aTransferStaysWithTheAccountItBeganWith() = kotlinx.coroutines.runBlocking {
        val accounts = Accounts("A")
        assertEquals("token of A", GogCloudStore.tokenFor(accounts, "A", "id", "secret"))
        suspend fun refused() = try {
            GogCloudStore.tokenFor(accounts, "A", "id", "secret", force = true); false
        } catch (_: GogAuth.AccountChanged) { true }
        accounts.duringToken = { accounts.now = "B" }
        assertEquals("changed while the token was asked for", true, refused())
        accounts.duringToken = {}
        assertEquals("changed before", true, refused())
        accounts.now = ""
        assertEquals("signed out", true, refused())
        // Not a lost sign-in: B stays signed in.
        assertEquals(false, CloudAccount.isSignInLost(GogAuth.AccountChanged()))
        assertEquals(emptyList<String>(), accounts.signedOut)
    }

    @Test fun leavesADownloadThatIsNotGzipAlone() {
        val plain = byteArrayOf(0, 1, 0, 0, 0, -1, -1, -1, -1)
        assertArrayEquals(plain, GogCloudStore.ungzipIfGzipped(plain))
    }

    @Test fun timestampsAsGalaxyWritesAndReadsThem() {
        assertEquals("2026-04-02T20:34:00+00:00", GogCloudStore.localLastModified(1775162040L))
        assertEquals(1775162040L, GogCloudStore.parseTimestamp("2026-04-02T20:34:00.987654+00:00"))
        assertNull(GogCloudStore.parseTimestamp("yesterday"))
    }
}
