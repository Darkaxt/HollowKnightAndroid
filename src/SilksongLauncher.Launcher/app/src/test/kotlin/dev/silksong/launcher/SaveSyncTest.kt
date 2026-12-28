package dev.silksong.launcher

import dev.silksong.launcher.SaveQuestions.Side
import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.GameProfiles
import kotlinx.coroutines.runBlocking
import org.junit.After
import org.junit.Assert.assertArrayEquals
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotNull
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import org.junit.runner.RunWith
import org.junit.runners.Parameterized
import java.io.File
import java.io.IOException
import java.nio.file.Files
import java.util.Base64
import javax.crypto.Cipher
import javax.crypto.spec.SecretKeySpec

/** Every rule for both games: they differ only in their folder and file names. */
@RunWith(Parameterized::class)
class SaveSyncTest(private val game: String) {

    companion object {
        @JvmStatic
        @Parameterized.Parameters(name = "{0}")
        fun games() = listOf("hollow-knight", "silksong")
    }

    private val profile: GameProfile = GameProfiles.find(game)!!
    private val root = Files.createTempDirectory("save-sync").toFile()
    private val folder = File(root, "saves").apply { mkdirs() }
    private val marksFile = File(root, "marks.txt")
    private val cloud = FakeCloud()
    private val ask = Answers()
    private var time = 1_000L

    @After
    fun clean() { root.deleteRecursively() }

    /** Synchronized: the sync transfers several files at a time. */
    private class FakeCloud : CloudStore {
        val files = java.util.concurrent.ConcurrentSkipListMap<String, Pair<ByteArray, Long>>()
        val deletes = java.util.Collections.synchronizedList(mutableListOf<String>())
        var broken = false
        var brokenDownloads = false
        var clock = 50_000L
        override val label = "test"
        override fun list(): List<CloudFile> {
            if (broken) throw IOException("no connection")
            return files.map { (name, file) -> CloudFile("root/$name", name, file.first.size.toLong(), file.second) }
        }
        override fun pathFor(basename: String) = "root/$basename"
        override fun download(file: CloudFile): ByteArray {
            if (brokenDownloads) throw IOException("no connection")
            return files.getValue(file.basename).first
        }
        override fun upload(path: String, content: ByteArray, mtimeUnix: Long) { put(path.removePrefix("root/"), content) }
        override fun delete(file: CloudFile) { files.remove(file.basename); deletes += file.basename }
        override fun close() = Unit
        @Synchronized fun put(name: String, content: ByteArray) { files[name] = content to clock++ }
        fun put(name: String, content: String) = put(name, content.toByteArray())
        fun text(name: String) = files[name]?.first?.let(::String)
    }

    private class Answers : SaveQuestions {
        val asked = mutableListOf<String>()
        var side: Side? = null
        var tools: Boolean? = false
        var marked = false
        var older = false
        var unchecked = false
        var delete = false
        var during: () -> Unit = {}
        private fun <T> note(what: String, answer: T): T { asked += what; during(); return answer }
        override suspend fun conflict(slot: Int, files: List<String>, deviceTime: Long, cloudTime: Long, synced: Boolean) =
            note("conflict $slot", side)
        override suspend fun toolsUsed(slot: Int) = note("tools $slot", tools)
        override suspend fun uploadMarked(slot: Int) = note("marked $slot", marked)
        override suspend fun olderReplacesNewer(slot: Int, replaced: Side, older: String, newer: String) =
            note("older $slot $replaced $older $newer", this.older)
        override suspend fun uploadUnchecked(slots: List<Int>) = note("unchecked $slots", unchecked)
        override suspend fun deleteFromCloud(slot: Int, files: List<String>) = note("delete $slot $files", delete)
    }

    private val record get() = SyncRecord(File(root, "record.json"))
    private val kept get() = KeptSaves(File(root, "kept")) { time++ }
    private val marks get() = SaveMarkFile(marksFile)

    private fun sync(account: String = "record") = SaveSync(
        folder, profile.saves.synced::matches, profile.saves.steamMaximumFiles,
        SyncRecord(File(root, "$account.json")), marks, kept, ask, { cloud }, { },
    )

    private fun up(manual: Boolean = false) = runBlocking { sync().upload(manual) }
    private fun down(manual: Boolean = false) = runBlocking { sync().download(manual) }

    private fun save(name: String, content: ByteArray, state: String? = "clean") {
        File(folder, name).writeBytes(content)
        if (state != null) marks.add(SaveMarkFile.hash(content), state)
    }
    private fun save(name: String, content: String, state: String? = "clean") = save(name, content.toByteArray(), state)
    private fun here(name: String) = File(folder, name).takeIf { it.isFile }?.readText()

    /** Slot 1 with "one", equal on both sides and known to be. */
    private fun synced() {
        save("user1.dat", "one")
        assertEquals(1, up().uploaded)
        assertTrue(ask.asked.isEmpty())
    }

    // ── nothing lost, nothing asked without need ──────────────────────────

    @Test
    fun aChangeHereGoesUpAndTheReplacedSaveIsKept() {
        synced()
        save("user1.dat", "two")
        assertEquals(1, up().uploaded)
        assertEquals("two", cloud.text("user1.dat"))
        assertEquals("one", kept.all().single { it.side == Side.CLOUD }.files.single().readText())
        assertEquals(0, up().uploaded)
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun aChangeInTheCloudComesDownAndTheReplacedSaveIsKept() {
        synced()
        cloud.put("user1.dat", "from the PC")
        assertEquals(1, down().downloaded)
        assertEquals("from the PC", here("user1.dat"))
        assertEquals("one", kept.all().single { it.side == Side.DEVICE }.files.single().readText())
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun aDownloadLeavesAChangeHereAlone() {
        synced()
        save("user1.dat", "two")
        assertEquals(0, down().downloaded)
        assertEquals("two", here("user1.dat"))
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun anEmptyDeviceGetsEverything() {
        cloud.put("user1.dat", "one")
        cloud.put("user2.dat", "two")
        assertEquals(2, down().downloaded)
        assertEquals("two", here("user2.dat"))
    }

    @Test
    fun aMissingFolderIsMade() {
        cloud.put("user1.dat", "one")
        folder.deleteRecursively()
        assertEquals(1, down().downloaded)
        assertEquals("one", here("user1.dat"))
    }

    @Test
    fun anEmptiedDeviceGetsKnownSavesBack() {
        synced()
        File(folder, "user1.dat").delete()
        assertEquals(1, down().downloaded)
        assertEquals("one", here("user1.dat"))
    }

    @Test
    fun anEmptyFolderNeitherUploadsNorDeletes() {
        synced()
        File(folder, "user1.dat").delete()
        ask.delete = true
        assertTrue(up(manual = true).noSaves)
        assertTrue(folder.deleteRecursively())
        assertTrue(up(manual = true).noSaves)
        assertEquals("one", cloud.text("user1.dat"))
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun anEmptyDownloadIsNotASave() {
        synced()
        cloud.put("user1.dat", "")
        assertEquals(1, down().failed)
        assertEquals("one", here("user1.dat"))
    }

    // ── both sides differ ─────────────────────────────────────────────────

    @Test
    fun withoutARecordEqualSavesAreRecordedAndOthersAskedAbout() {
        save("user1.dat", "same")
        save("user2.dat", "here")
        cloud.put("user1.dat", "same")
        cloud.put("user2.dat", "there")
        assertTrue(up().cancelled)
        assertEquals(listOf("conflict 2"), ask.asked)
        assertEquals("there", cloud.text("user2.dat"))
        assertEquals("here", here("user2.dat"))
        assertEquals(setOf("user1.dat"), record.files.keys)
    }

    @Test
    fun bothChangedAsksAndEitherSideCanWin() {
        synced()
        save("user1.dat", "here")
        cloud.put("user1.dat", "there")
        assertTrue(down().cancelled)
        assertEquals("here", here("user1.dat"))

        ask.side = Side.CLOUD
        assertEquals(1, down().downloaded)
        assertEquals("there", here("user1.dat"))
        assertEquals("here", kept.all().first { it.side == Side.DEVICE }.files.single().readText())

        save("user1.dat", "here again")
        cloud.put("user1.dat", "there again")
        ask.side = Side.DEVICE
        assertEquals(1, up().uploaded)
        assertEquals("here again", cloud.text("user1.dat"))
        assertEquals("there again", kept.all().first { it.side == Side.CLOUD }.files.single().readText())
    }

    @Test
    fun keepingThisDevicesSaveBeforePlayingUploadsIt() {
        synced()
        save("user1.dat", "here")
        cloud.put("user1.dat", "there")
        ask.side = Side.DEVICE
        val result = down()
        assertFalse(result.cancelled)
        assertEquals("here", cloud.text("user1.dat"))
        assertEquals(listOf("conflict 1"), ask.asked)
    }

    @Test
    fun theSameChangeOnBothSidesIsNoConflict() {
        synced()
        save("user1.dat", "two")
        cloud.put("user1.dat", "two")
        up()
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun theRecordOfAnotherAccountDoesNotCount() {
        synced()
        save("user1.dat", "two")
        runBlocking { sync("other").upload(false) }
        assertEquals(listOf("conflict 1"), ask.asked)
        assertEquals("one", cloud.text("user1.dat"))
    }

    @Test
    fun aRecordThatCannotBeReadReplacesNothingWithoutAQuestion() {
        synced()
        File(root, "record.json").writeText("{ broken")
        save("user1.dat", "two")
        up()
        assertEquals("conflict 1", ask.asked.first())
        assertEquals("one", cloud.text("user1.dat"))
    }

    @Test
    fun aChangeWhileAQuestionIsOpenStopsTheTransfer() {
        synced()
        save("user1.dat", "here")
        cloud.put("user1.dat", "there")
        ask.side = Side.DEVICE
        ask.during = { cloud.put("user1.dat", "newer still") }
        assertEquals(1, up().failed)
        assertEquals("newer still", cloud.text("user1.dat"))
    }

    // ── a session that began without a look at the cloud ──────────────────

    @Test
    fun afterAFailedDownloadTheUploadAsks() {
        synced()
        cloud.broken = true
        try { down(); fail() } catch (_: IOException) { }
        cloud.broken = false
        save("user1.dat", "played")
        assertEquals(0, up().uploaded)
        assertEquals(listOf("unchecked [1]"), ask.asked)
        ask.unchecked = true
        assertEquals(1, up().uploaded)
        save("user1.dat", "played on")
        assertEquals(1, up().uploaded)
        assertEquals(2, ask.asked.size)
    }

    @Test
    fun aNewGameAfterAFailedDownloadDoesNotReplaceTheCloudsSave() {
        cloud.put("user1.dat", "years of play")
        cloud.broken = true
        try { down(); fail() } catch (_: IOException) { }
        cloud.broken = false
        save("user1.dat", "new game")
        assertTrue(up().cancelled)
        assertEquals("years of play", cloud.text("user1.dat"))
    }

    @Test
    fun aFileThatCouldNotBeFetchedStaysAsItWas() {
        synced()
        cloud.put("user1.dat", "from the PC")
        cloud.brokenDownloads = true
        assertEquals(1, down().failed)
        assertEquals("one", here("user1.dat"))
        assertTrue(record.unchecked)
        cloud.brokenDownloads = false
        assertEquals(1, down().downloaded)
        assertFalse(record.unchecked)
    }

    // ── deleting ──────────────────────────────────────────────────────────

    private fun clearedSlotTwo() {
        save("user1.dat", "one"); save("user2.dat", "two")
        assertEquals(2, up().uploaded)
        File(folder, "user2.dat").delete()
    }

    @Test
    fun aClearedSlotIsDeletedOnlyAfterAYesAndKept() {
        clearedSlotTwo()
        ask.delete = true
        assertEquals(1, up().deleted)
        assertEquals(listOf("delete 2 [user2.dat]"), ask.asked)
        assertEquals(listOf("user2.dat"), cloud.deletes)
        assertEquals("two", kept.all().single { it.slot == 2 }.files.single().readText())
        assertEquals(0, up().deleted)
        assertEquals(1, ask.asked.size)
    }

    @Test
    fun aNoIsRememberedUntilTheCloudsFileChanges() {
        clearedSlotTwo()
        up(); up(); up(manual = true)
        assertEquals(1, ask.asked.size)
        assertEquals("two", cloud.text("user2.dat"))
        assertEquals(0, down().downloaded)
        cloud.put("user2.dat", "played on the PC")
        up()
        assertEquals("a file that changed is news, not a deletion", 1, ask.asked.size)
        assertEquals(1, down().downloaded)
        assertEquals("played on the PC", here("user2.dat"))
    }

    @Test
    fun whatTheRecordDoesNotKnowIsNeverOfferedForDeletion() {
        save("user1.dat", "one")
        cloud.put("user2.dat", "from the PC")
        ask.delete = true
        up(manual = true)
        assertTrue(ask.asked.isEmpty())
        assertNotNull(cloud.text("user2.dat"))
    }

    @Test
    fun aFileThatChangedInTheCloudIsNotOfferedForDeletion() {
        clearedSlotTwo()
        cloud.put("user2.dat", "changed")
        ask.delete = true
        assertEquals(0, up(manual = true).deleted)
    }

    @Test
    fun nothingIsDeletedThatCouldNotBeKept() {
        clearedSlotTwo()
        ask.delete = true
        cloud.brokenDownloads = true
        assertEquals(0, up().deleted)
        assertNotNull(cloud.text("user2.dat"))
    }

    // ── saves that tools were used in ─────────────────────────────────────

    @Test
    fun aMarkedSaveStaysHereUnlessUploadedByHand() {
        synced()
        save("user1.dat", "rich", "marked")
        assertEquals(mapOf(1 to SaveSync.Withheld.MARKED), up().withheld)
        assertTrue(ask.asked.isEmpty())
        assertEquals("one", cloud.text("user1.dat"))
        assertEquals(mapOf(1 to SaveSync.Withheld.MARKED), up(manual = true).withheld)
        assertEquals(listOf("marked 1"), ask.asked)
        ask.marked = true
        assertEquals(1, up(manual = true).uploaded)
        assertEquals("rich", cloud.text("user1.dat"))
    }

    @Test
    fun aMarkedSlotDoesNotHoldBackTheOthers() {
        save("user1.dat", "rich", "marked")
        save("user2.dat", "two")
        val result = up()
        assertEquals(1, result.uploaded)
        assertNull(cloud.text("user1.dat"))
        assertEquals("two", cloud.text("user2.dat"))
    }

    @Test
    fun aMarkedSaveThatWentUpComesBackMarked() {
        save("user1.dat", "rich", "marked")
        ask.marked = true
        up(manual = true)
        cloud.put("user1.dat", "rich, played on the PC")
        assertEquals(1, down().downloaded)
        assertEquals("marked", marks.state(SaveMarkFile.hash("rich, played on the PC".toByteArray())))
        assertFalse(ask.asked.any { it.startsWith("tools") })
    }

    @Test
    fun anUnknownSaveIsAskedAboutOnce() {
        save("user1.dat", "old", state = null)
        ask.tools = null
        assertEquals(mapOf(1 to SaveSync.Withheld.UNKNOWN), up().withheld)
        assertNull(cloud.text("user1.dat"))
        ask.tools = false
        assertEquals(1, up().uploaded)
        assertEquals("clean", marks.state(SaveMarkFile.hash("old".toByteArray())))
        assertEquals(2, ask.asked.size)
        File(folder, "user1.dat").setLastModified(1)
        up()
        assertEquals(2, ask.asked.size)
    }

    @Test
    fun anUnknownSaveThatToolsWereUsedInStays() {
        save("user1.dat", "old", state = null)
        ask.tools = true
        assertEquals(mapOf(1 to SaveSync.Withheld.MARKED), up().withheld)
        assertNull(cloud.text("user1.dat"))
        assertEquals(mapOf(1 to SaveSync.Withheld.MARKED), up().withheld)
        assertEquals(1, ask.asked.size)
    }

    @Test
    fun keepingAMarkedSaveInAConflictStillWarns() {
        synced()
        save("user1.dat", "rich", "marked")
        cloud.put("user1.dat", "there")
        ask.side = Side.DEVICE
        down()
        assertEquals(listOf("conflict 1", "marked 1"), ask.asked)
        assertEquals("there", cloud.text("user1.dat"))
    }

    // ── game versions ─────────────────────────────────────────────────────

    private fun gameSave(version: String, geo: Int): ByteArray {
        val cipher = Cipher.getInstance("AES/ECB/PKCS5Padding")
        cipher.init(Cipher.ENCRYPT_MODE, SecretKeySpec("UKu52ePUBwetZ9wNX88o54dnfKRu0T1l".toByteArray(), "AES"))
        val text = Base64.getEncoder().encode(cipher.doFinal("""{"playerData":{"version":"$version","geo":$geo}}""".toByteArray()))
        var length = text.size
        val size = mutableListOf<Byte>()
        do { size += ((length and 0x7f) or (if (length > 0x7f) 0x80 else 0)).toByte(); length = length ushr 7 } while (length > 0)
        val head = byteArrayOf(0, 1, 0, 0, 0, -1, -1, -1, -1, 1, 0, 0, 0, 0, 0, 0, 0, 6, 1, 0, 0, 0)
        return head + size.toByteArray() + text + byteArrayOf(11)
    }

    @Test
    fun theVersionIsReadFromASave() {
        for (geo in listOf(1, 12345, 1234567890)) assertEquals("1.5.12620", SaveVersion.of(gameSave("1.5.12620", geo)))
        assertNull(SaveVersion.of("no save".toByteArray()))
        assertNull(SaveVersion.of(ByteArray(0)))
        assertTrue(SaveVersion.compare("1.5.12620", "1.5.9999") > 0)
        assertEquals(0, SaveVersion.compare("1.5", "1.5.0"))
    }

    @Test
    fun anOlderGameDoesNotReplaceANewerOnesSaveWithoutAQuestion() {
        save("user1.dat", gameSave("1.5.200", 1))
        up()
        save("user1.dat", gameSave("1.5.100", 2))
        assertEquals(0, up().uploaded)
        assertEquals(listOf("older 1 CLOUD 1.5.100 1.5.200"), ask.asked)
        ask.older = true
        assertEquals(1, up().uploaded)
    }

    @Test
    fun aDownloadAsksBeforeGoingBackAVersionToo() {
        save("user1.dat", gameSave("1.5.200", 1))
        up()
        cloud.put("user1.dat", gameSave("1.5.100", 2))
        assertEquals(0, down().downloaded)
        assertEquals(listOf("older 1 DEVICE 1.5.100 1.5.200"), ask.asked)
    }

    // ── files ─────────────────────────────────────────────────────────────

    @Test
    fun onlyTheGamesOwnFilesTakePart() {
        save("user1.dat", "one")
        File(folder, "user1.dat.new").writeText("half")
        File(folder, ".hidden").writeText("x")
        File(folder, "depot").mkdirs()
        up(manual = true)
        assertEquals(listOf("user1.dat"), cloud.files.keys.toList())
    }

    @Test
    fun aFullCloudTakesTheSavesFirst() {
        for (i in 1..profile.saves.steamMaximumFiles - 1) cloud.put("user4_1.0.$i.dat", "old $i")
        save("user1.dat", "one")
        save("user1_9.9.1.dat", "one")
        up()
        assertEquals("one", cloud.text("user1.dat"))
        assertNull(cloud.text("user1_9.9.1.dat"))
    }

    @Test
    fun fiveCopiesPerSlotAndSideAreKeptAndOneCanBeRestored() {
        synced()
        for (i in 1..8) { save("user1.dat", "played $i"); assertEquals(1, up().uploaded) }
        val copies = kept.all()
        assertEquals(5, copies.size)
        assertEquals("played 7", copies.first().files.single().readText())
        kept.restore(copies.last(), folder)
        assertEquals("played 3", here("user1.dat"))
        assertEquals("played 8", kept.all().first { it.side == Side.DEVICE }.files.single().readText())
        assertArrayEquals("played 8".toByteArray(), cloud.files.getValue("user1.dat").first)
    }

    @Test
    fun byHandTheOtherSidesOlderSaveCanBeChosen() {
        synced()
        save("user1.dat", "a bad run")
        ask.side = Side.CLOUD
        assertEquals(1, down(manual = true).downloaded)
        assertEquals("one", here("user1.dat"))
    }
}
