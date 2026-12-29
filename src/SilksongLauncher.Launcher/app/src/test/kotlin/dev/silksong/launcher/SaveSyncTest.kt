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
    private var open: () -> CloudStore = { cloud }

    @After
    fun clean() { root.deleteRecursively() }

    /** Synchronized: the sync transfers several files at a time. */
    private class FakeCloud : CloudStore {
        val files = java.util.concurrent.ConcurrentSkipListMap<String, Pair<ByteArray, Long>>()
        val deletes = java.util.Collections.synchronizedList(mutableListOf<String>())
        var broken = false
        var brokenDownloads = false
        var clock = 50_000L

        /** What another device does at that moment. Called with how often the cloud was listed, or the file's name. */
        var onList: (Int) -> Unit = {}
        var onDownload: (String) -> Unit = {}
        var afterUpload: (String) -> Unit = {}
        private var lists = 0
        fun restartCount() { lists = 0 }
        override val label = "test"
        override fun list(): List<CloudFile> {
            if (broken) throw IOException("no connection")
            onList(++lists)
            return files.map { (name, file) -> CloudFile("root/$name", name, file.first.size.toLong(), file.second) }
        }
        override fun pathFor(basename: String) = "root/$basename"
        override fun download(file: CloudFile): ByteArray {
            if (brokenDownloads) throw IOException("no connection")
            onDownload(file.basename)
            return files.getValue(file.basename).first
        }
        override fun upload(path: String, content: ByteArray, mtimeUnix: Long) {
            put(path.removePrefix("root/"), content)
            afterUpload(path.removePrefix("root/"))
        }
        override fun delete(file: CloudFile) { files.remove(file.basename); deletes += file.basename }
        override fun close() = Unit
        @Synchronized fun put(name: String, content: ByteArray) { files[name] = content to clock++ }
        fun put(name: String, content: String) = put(name, content.toByteArray())
        /** Other content under the time the last sync recorded. */
        fun swap(name: String, content: String) { files[name] = content.toByteArray() to files.getValue(name).second }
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
        File(root, "$account.json"), marks, kept, ask, { open() }, { },
    )

    private fun up(manual: Boolean = false) = runBlocking { sync().upload(manual) }
    private fun down(manual: Boolean = false) = runBlocking { sync().download(manual) }

    private fun save(name: String, content: ByteArray, state: String? = "clean") {
        File(folder, name).apply { parentFile!!.mkdirs() }.writeBytes(content)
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
        assertEquals("one", kept.all().single { it.side == Side.CLOUD }.files.values.single().readText())
        assertEquals(0, up().uploaded)
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun aChangeInTheCloudComesDownAndTheReplacedSaveIsKept() {
        synced()
        cloud.put("user1.dat", "from the PC")
        assertEquals(1, down().downloaded)
        assertEquals("from the PC", here("user1.dat"))
        assertEquals("one", kept.all().single { it.side == Side.DEVICE }.files.values.single().readText())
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

    // ── what is called up to date ─────────────────────────────────────────

    @Test
    fun aDownloadFromAnEmptyCloudSaysSoAndMovesNothing() {
        for (manual in listOf(false, true)) {
            assertEquals(SaveSync.Outcome(cloudEmpty = true), down(manual))
        }
        save("user1.dat", "one"); save("user2.dat", "rich", "marked")
        for (manual in listOf(false, true)) {
            assertEquals(SaveSync.Outcome(cloudEmpty = true, notUploaded = 2), down(manual))
        }
        assertTrue(cloud.files.isEmpty())
        assertEquals("one", here("user1.dat"))
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun aCloudWithoutSaveFilesIsEmptyToo() {
        cloud.put("steam_autocloud.vdf", "not a save")
        assertEquals(SaveSync.Outcome(cloudEmpty = true), down())
    }

    @Test
    fun aDownloadCountsWhatOnlyThisDeviceHas() {
        synced()
        for (manual in listOf(false, true)) assertEquals("equal", SaveSync.Outcome(), down(manual))
        save("user2.dat", "new here"); save(copy, "its game's copy")
        for (manual in listOf(false, true)) assertEquals(SaveSync.Outcome(notUploaded = 1), down(manual))
        // Played on without an upload.
        save("user1.dat", "two")
        assertEquals(SaveSync.Outcome(notUploaded = 2), down())
        cloud.put("user3.dat", "from the PC")
        assertEquals(SaveSync.Outcome(downloaded = 1, notUploaded = 2), down())
        assertTrue(ask.asked.isEmpty())
        assertEquals(3, up().uploaded)
        assertEquals(SaveSync.Outcome(), down())
    }

    @Test
    fun aSaveThatWentFromTheCloudIsNotUpToDate() {
        synced()
        save("user2.dat", "two")
        up()
        cloud.files.remove("user2.dat")
        assertEquals(SaveSync.Outcome(notUploaded = 1), down())
        assertEquals("it does not go up by itself", SaveSync.Outcome(notUploaded = 1), up())
        assertEquals(SaveSync.Outcome(uploaded = 1), up(manual = true))
    }

    @Test
    fun aRefusedUploadIsNotUpToDate() {
        cloud.broken = true
        save("user1.dat", "one")
        try { down(); fail() } catch (_: IOException) { }
        cloud.broken = false
        assertEquals(SaveSync.Outcome(notUploaded = 1), up())
        assertEquals(listOf("unchecked [1]"), ask.asked)
    }

    @Test
    fun aRefusedUploadAfterASettledConflictIsNotUpToDate() {
        synced()
        record.also { it.unchecked = true }.save()
        save("user1.dat", "here")
        cloud.put("user1.dat", "there")
        ask.side = Side.DEVICE
        assertEquals(SaveSync.Outcome(notUploaded = 1), up())
        assertEquals(listOf("conflict 1", "unchecked [1]"), ask.asked)
        // Each save once, and the game's copies not at all.
        save("user2.dat", "only here"); save(copy, "a copy")
        assertEquals(SaveSync.Outcome(notUploaded = 2), up())
        // A conflict left open is reported only as that.
        ask.side = null
        assertEquals(SaveSync.Outcome(cancelled = true, notUploaded = 1), up())
        assertEquals("here", here("user1.dat"))
        assertEquals("there", cloud.text("user1.dat"))
        assertEquals(setOf("user1.dat"), cloud.files.keys.toSet())
        assertTrue(record.unchecked)
    }

    @Test
    fun aConflictLeftOpenIsReportedOnce() {
        synced()
        save("user1.dat", "here")
        cloud.put("user1.dat", "there")
        assertEquals(SaveSync.Outcome(cancelled = true), down())
    }

    @Test
    fun aFailedDownloadIsNotCountedTwice() {
        synced()
        cloud.put("user1.dat", "")
        save("user2.dat", "two")
        assertEquals(SaveSync.Outcome(failed = 1, notUploaded = 1), down())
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
        assertEquals("here", kept.all().first { it.side == Side.DEVICE }.files.values.single().readText())

        save("user1.dat", "here again")
        cloud.put("user1.dat", "there again")
        ask.side = Side.DEVICE
        assertEquals(1, up().uploaded)
        assertEquals("here again", cloud.text("user1.dat"))
        assertEquals("there again", kept.all().first { it.side == Side.CLOUD }.files.values.single().readText())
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

    // ── the other device writes at the worst moment, with no question open ──

    @Test
    fun aSaveThatArrivesBeforeTheUploadIsNotReplaced() {
        synced()
        save("user1.dat", "two")
        cloud.restartCount()
        cloud.onList = { if (it == 2) cloud.put("user1.dat", "theirs") }
        assertEquals(1, up().failed)
        assertEquals("theirs", cloud.text("user1.dat"))
        assertTrue(ask.asked.isEmpty())
        cloud.onList = {}
        up()
        assertEquals(listOf("conflict 1"), ask.asked)
    }

    /** The third listing is the one right before the write, after other files may have taken their time. */
    @Test
    fun aSaveThatArrivesWhileOtherFilesGoUpIsNotReplaced() {
        synced()
        save("user1.dat", "two")
        cloud.restartCount()
        cloud.onList = { if (it == 3) cloud.put("user1.dat", "theirs") }
        assertEquals(1, up().failed)
        assertEquals("theirs", cloud.text("user1.dat"))
        assertEquals(SaveMarkFile.hash("one".toByteArray()), record.files.getValue("user1.dat").localHash)
        cloud.onList = {}
        up()
        assertEquals(listOf("conflict 1"), ask.asked)
    }

    @Test
    fun aNewSaveThatAppearsInTheCloudWhileOtherFilesGoUpIsNotReplaced() {
        synced()
        save("user2.dat", "mine")
        cloud.restartCount()
        cloud.onList = { if (it == 3) cloud.put("user2.dat", "theirs") }
        assertEquals(1, up().failed)
        assertEquals("theirs", cloud.text("user2.dat"))
    }

    @Test
    fun aSaveThatChangesWhileOtherFilesAreDeletedStays() {
        clearedSlotTwo()
        ask.delete = true
        cloud.restartCount()
        cloud.onList = { if (it == 3) cloud.put("user2.dat", "played on the PC") }
        val result = up()
        assertEquals(0, result.deleted)
        assertEquals(1, result.failed)
        assertEquals("played on the PC", cloud.text("user2.dat"))
        assertTrue(cloud.deletes.isEmpty())
    }

    @Test
    fun aSaveThatArrivesRightAfterTheUploadIsNotTakenForOurs() {
        synced()
        save("user1.dat", "two")
        cloud.afterUpload = { cloud.put(it, "abc") }
        val result = up()
        assertEquals(0, result.uploaded)
        assertEquals(1, result.failed)
        assertEquals(SaveMarkFile.hash("one".toByteArray()), record.files.getValue("user1.dat").localHash)
        cloud.afterUpload = {}
        save("user1.dat", "played on")
        up()
        assertEquals(listOf("conflict 1"), ask.asked)
        assertEquals("abc", cloud.text("user1.dat"))
    }

    @Test
    fun otherContentWithTheSameTimeAndSizeIsAConflict() {
        synced()
        cloud.swap("user1.dat", "abc")
        save("user1.dat", "two")
        assertTrue(up().cancelled)
        assertEquals(listOf("conflict 1"), ask.asked)
        assertEquals("abc", cloud.text("user1.dat"))
    }

    // ── the folder belongs to one at a time ───────────────────────────────

    @Test
    fun aCopyCannotBeRestoredWhileATransferRuns() {
        synced()
        save("user1.dat", "two")
        up()
        cloud.put("user1.dat", "from the PC")
        var refused = false
        cloud.onDownload = {
            try { kept.restore(kept.all().first(), folder) } catch (_: KeptSaves.Busy) { refused = true }
        }
        assertEquals(1, down().downloaded)
        assertTrue(refused)
        assertEquals("from the PC", here("user1.dat"))
        assertFalse(SaveLocks.isBusy(folder))
    }

    @Test
    fun aSaveWrittenHereDuringADownloadIsNotReplaced() {
        synced()
        cloud.put("user1.dat", "from the PC")
        cloud.onDownload = { save("user1.dat", "written meanwhile") }
        assertEquals(1, down().failed)
        assertEquals("written meanwhile", here("user1.dat"))
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun theOldestCopySurvivesItsOwnRestore() {
        synced()
        for (i in 1..5) { cloud.put("user1.dat", "PC $i"); down() }
        val oldest = kept.all().filter { it.side == Side.DEVICE }.also { assertEquals(5, it.size) }.last()
        // The save folder cannot take the file, so the copy has to stay.
        File(folder, "user1.dat.part").mkdirs()
        File(folder, "user1.dat.part/in the way").writeText("x")
        try { kept.restore(oldest, folder); fail() } catch (_: IOException) { }
        assertEquals("one", oldest.files.values.single().readText())
        File(folder, "user1.dat.part").deleteRecursively()
        kept.restore(oldest, folder)
        assertEquals("one", here("user1.dat"))
        assertEquals(5, kept.all().count { it.side == Side.DEVICE })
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
    fun afterASkippedDownloadTheUploadAsksEachTime() {
        synced()
        for (i in 1..2) {
            record.also { it.unchecked = true }.save()
            save("user1.dat", "played $i")
            assertEquals(0, up().uploaded)
            assertTrue(record.unchecked)
            assertEquals(2 * i - 1, ask.asked.size)
            ask.unchecked = true
            assertEquals(1, up().uploaded)
            assertFalse(record.unchecked)
            ask.unchecked = false
        }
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

    /** Nothing can be written there while a folder has the name of the part file. */
    private fun withoutARecordToWrite(work: () -> Unit) {
        val inTheWay = File(root, "record.json.part").apply { mkdirs() }
        try { work() } finally { inTheWay.deleteRecursively() }
    }

    @Test
    fun aStartWithoutALookAtTheCloudIsRememberedWhenItCannotBeWrittenDown() {
        synced()
        withoutARecordToWrite { SyncRecord.notChecked(File(root, "record.json")) { } }
        assertFalse("the file still says otherwise", File(root, "record.json").readText().contains("\"unchecked\":true"))
        save("user1.dat", "played")
        assertEquals(0, up().uploaded)
        assertEquals(listOf("unchecked [1]"), ask.asked)
        ask.unchecked = true
        assertEquals(1, up().uploaded)
        save("user1.dat", "played on")
        assertEquals(1, up().uploaded)
        assertEquals("settled by the upload", 2, ask.asked.size)
    }

    @Test
    fun aDownloadThatCannotEvenOpenTheCloudOrWriteTheRecordMakesTheUploadAsk() {
        synced()
        open = { throw IOException("no connection") }
        withoutARecordToWrite { try { down(); fail() } catch (_: IOException) { } }
        open = { cloud }
        save("user1.dat", "played")
        assertEquals(0, up().uploaded)
        assertEquals(listOf("unchecked [1]"), ask.asked)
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
        assertEquals("two", kept.all().single { it.slot == 2 }.files.values.single().readText())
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

    @Test
    fun nothingIsDeletedWhenTheFolderEmptiesDuringTheQuestion() {
        clearedSlotTwo()
        ask.delete = true
        ask.during = { File(folder, "user1.dat").delete() }
        val result = up()
        assertEquals(0, result.deleted)
        assertEquals(1, result.failed)
        assertEquals("two", cloud.text("user2.dat"))
        ask.during = { folder.deleteRecursively() }
        save("user1.dat", "one")
        up()
        assertEquals("two", cloud.text("user2.dat"))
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
    fun aCleanSaveDownloadedAfterAMarkedUploadIsMarked() {
        save("user1.dat", "rich", "marked")
        ask.marked = true
        up(manual = true)
        cloud.put("user1.dat", "known clean")
        marks.add(SaveMarkFile.hash("known clean".toByteArray()), "clean")
        down()
        assertEquals("marked", marks.state(SaveMarkFile.hash("known clean".toByteArray())))
    }

    @Test
    fun anUnknownSaveDownloadedAfterACleanOneStaysUnknown() {
        synced()
        cloud.put("user1.dat", "another game")
        assertEquals(1, down().downloaded)
        assertNull(marks.state(SaveMarkFile.hash("another game".toByteArray())))
        save("user1.dat", "another game, played on", state = null)
        ask.tools = null
        assertEquals(mapOf(1 to SaveSync.Withheld.UNKNOWN), up().withheld)
        assertEquals("another game", cloud.text("user1.dat"))
    }

    private val copy = "user1_1.0.1.dat"

    @Test
    fun aMarkedCopyBesideACleanSaveStaysHereUntilAYes() {
        save("user1.dat", "one")
        save(copy, "rich", "marked")
        assertEquals(SaveSync.Outcome(uploaded = 1, withheld = mapOf(1 to SaveSync.Withheld.MARKED_COPY)), up())
        assertTrue(ask.asked.isEmpty())
        assertEquals(mapOf(1 to SaveSync.Withheld.MARKED_COPY), up(manual = true).withheld)
        assertEquals(listOf("marked 1"), ask.asked)
        assertNull(cloud.text(copy))
        ask.marked = true
        assertEquals(SaveSync.Outcome(uploaded = 1), up(manual = true))
        assertEquals("rich", cloud.text(copy))
    }

    @Test
    fun aMarkedCopyIsAskedAboutAfterAConflictToo() {
        for (before in listOf(true, false)) {
            save("user1.dat", "one"); save(copy, "old")
            cloud.put("user1.dat", "there"); cloud.put(copy, "old there")
            File(root, "record.json").delete()
            save(copy, "rich $before", "marked")
            ask.asked.clear()
            ask.side = Side.DEVICE
            val result = if (before) down() else up()
            assertEquals(listOf("conflict 1", "marked 1"), ask.asked)
            assertEquals(mapOf(1 to SaveSync.Withheld.MARKED_COPY), result.withheld)
            assertEquals("one", cloud.text("user1.dat"))
            assertEquals("old there", cloud.text(copy))
        }
    }

    @Test
    fun aMarkedCopyWithoutItsSaveIsAskedAboutByHandAndLeftOtherwise() {
        save("user2.dat", "two")
        save(copy, "rich", "marked")
        up()
        assertNull(cloud.text(copy))
        assertEquals(mapOf(1 to SaveSync.Withheld.MARKED_COPY), up(manual = true).withheld)
        assertEquals(listOf("marked 1"), ask.asked)
        assertNull(cloud.text(copy))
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

    // ── what the slots share, with a mark of its own ──────────────────────

    private val shared = "shared.dat"

    @Test
    fun cleanSharedProgressGoesUpByItselfAndByHand() {
        save("user1.dat", "one"); save(shared, "modes")
        assertEquals(SaveSync.Outcome(uploaded = 2), up())
        save(shared, "more modes")
        assertEquals(SaveSync.Outcome(uploaded = 1), up(manual = true))
        assertEquals("more modes", cloud.text(shared))
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun markedSharedProgressStaysHereUnlessUploadedByHandAndItsCleanSlotGoesUp() {
        save("user1.dat", "one"); save(shared, "unlocked", "marked")
        assertEquals(SaveSync.Outcome(uploaded = 1, withheld = mapOf(0 to SaveSync.Withheld.MARKED)), up())
        assertTrue(ask.asked.isEmpty())
        assertEquals("one", cloud.text("user1.dat"))
        assertNull(cloud.text(shared))
        assertEquals(mapOf(0 to SaveSync.Withheld.MARKED), up(manual = true).withheld)
        assertEquals(listOf("marked 0"), ask.asked)
        assertNull(cloud.text(shared))
        ask.marked = true
        assertEquals(SaveSync.Outcome(uploaded = 1), up(manual = true))
        assertEquals("unlocked", cloud.text(shared))
    }

    @Test
    fun aMarkedSlotDoesNotHoldBackCleanSharedProgress() {
        save("user1.dat", "rich", "marked"); save(shared, "modes")
        assertEquals(SaveSync.Outcome(uploaded = 1, withheld = mapOf(1 to SaveSync.Withheld.MARKED)), up())
        assertEquals("modes", cloud.text(shared))
        assertNull(cloud.text("user1.dat"))
    }

    @Test
    fun unknownSharedProgressIsAskedAboutOnceWhoeverStartsTheUpload() {
        for (manual in listOf(false, true)) {
            val content = "old $manual"
            save("user1.dat", "one"); save(shared, content, state = null)
            ask.asked.clear()
            ask.tools = null
            assertEquals(mapOf(0 to SaveSync.Withheld.UNKNOWN), up(manual).withheld)
            assertFalse(content == cloud.text(shared))
            ask.tools = false
            assertEquals(1, up(manual).uploaded)
            assertEquals(content, cloud.text(shared))
            up(manual)
            assertEquals(listOf("tools 0", "tools 0"), ask.asked)
        }
    }

    @Test
    fun unknownSharedProgressThatToolsWereUsedForStaysUntilAYesByHand() {
        save("user1.dat", "one"); save(shared, "old", state = null)
        ask.tools = true
        assertEquals(mapOf(0 to SaveSync.Withheld.MARKED), up().withheld)
        assertEquals("the answer is about this file only", "clean", marks.state(SaveMarkFile.hash("one".toByteArray())))
        assertEquals(listOf("tools 0"), ask.asked)
        assertNull(cloud.text(shared))
        ask.marked = true
        assertEquals(1, up(manual = true).uploaded)
        assertEquals(listOf("tools 0", "marked 0"), ask.asked)
    }

    @Test
    fun choosingThisDevicesSharedProgressBeforePlayingStillWarns() {
        save("user1.dat", "one"); save(shared, "modes")
        up()
        save(shared, "unlocked", "marked")
        cloud.put(shared, "there")
        ask.side = Side.DEVICE
        assertEquals(mapOf(0 to SaveSync.Withheld.MARKED), down().withheld)
        assertEquals(listOf("conflict 0", "marked 0"), ask.asked)
        assertEquals("there", cloud.text(shared))
        ask.marked = true
        assertEquals(1, down().uploaded)
        assertEquals("unlocked", cloud.text(shared))
    }

    @Test
    fun choosingTheCloudsSharedProgressKeepsACopyOfThisDevices() {
        save("user1.dat", "one"); save(shared, "modes")
        up()
        save(shared, "unlocked", "marked")
        cloud.put(shared, "there")
        ask.side = Side.CLOUD
        assertEquals(1, down().downloaded)
        assertEquals(listOf("conflict 0"), ask.asked)
        assertEquals("there", here(shared))
        assertNull("the last upload was clean", marks.state(SaveMarkFile.hash("there".toByteArray())))
        assertEquals("unlocked", kept.all().single { it.slot == 0 }.files.getValue(shared).readText())
    }

    @Test
    fun sharedProgressThatWentUpMarkedComesBackMarked() {
        save("user1.dat", "one"); save(shared, "unlocked", "marked")
        ask.marked = true
        up(manual = true)
        cloud.put(shared, "played on the PC"); cloud.put("user1.dat", "one, played on the PC")
        assertEquals(2, down().downloaded)
        assertEquals("marked", marks.state(SaveMarkFile.hash("played on the PC".toByteArray())))
        assertNull("the slot does not follow", marks.state(SaveMarkFile.hash("one, played on the PC".toByteArray())))
    }

    // ── only what the slots share is left on the device ───────────────────

    /** Saves and copies of both sides that the last sync knew, then every numbered save cleared here. */
    private fun onlySharedLeft(state: String?): Set<String> {
        save("user1.dat", "one"); save("user2.dat", "two"); save(copy, "older")
        if (game == "silksong") save(point(1), "point")
        up()
        File(folder, "user1.dat").delete(); File(folder, "user2.dat").delete()
        save("user3_1.0.1.dat", "an orphan"); save(point(2, slot = 3), "another")
        save(shared, "modes", state)
        ask.asked.clear()
        ask.delete = true
        return cloud.files.keys.toSet()
    }

    @Test
    fun byHandSharedProgressGoesUpAloneAndTheCloudKeepsTheRest() {
        val before = onlySharedLeft("clean")
        assertEquals(SaveSync.Outcome(uploaded = 1), up(manual = true))
        assertEquals("modes", cloud.text(shared))
        assertEquals(before + shared, cloud.files.keys.toSet())
        assertEquals("one", cloud.text("user1.dat"))
        assertTrue(cloud.deletes.isEmpty())
        assertTrue(ask.asked.isEmpty())
        assertEquals("the record still knows the saves", before + shared, record.files.keys.toSet())
    }

    @Test
    fun byItselfNothingGoesUpWithoutANumberedSave() {
        val before = onlySharedLeft("clean")
        assertTrue(up().noSaves)
        assertEquals(before, cloud.files.keys.toSet())
        assertTrue(ask.asked.isEmpty())
    }

    @Test
    fun sharedProgressAloneIsAskedAboutLikeASave() {
        onlySharedLeft(state = null)
        ask.tools = null
        assertEquals(mapOf(0 to SaveSync.Withheld.UNKNOWN), up(manual = true).withheld)
        ask.tools = true
        assertEquals(mapOf(0 to SaveSync.Withheld.MARKED), up(manual = true).withheld)
        assertNull(cloud.text(shared))
        ask.marked = true
        assertEquals(1, up(manual = true).uploaded)
        assertEquals(listOf("tools 0", "tools 0", "marked 0", "marked 0"), ask.asked)
    }

    @Test
    fun sharedProgressAloneDoesNotReplaceTheCloudsWithoutAQuestion() {
        save(shared, "here")
        cloud.put(shared, "there")
        assertTrue(up(manual = true).cancelled)
        assertEquals(listOf("conflict 0"), ask.asked)
        assertEquals("there", cloud.text(shared))
    }

    @Test
    fun sharedProgressAloneDoesNotSettleASkippedDownload() {
        onlySharedLeft("clean")
        record.also { it.unchecked = true }.save()
        assertEquals(1, up(manual = true).uploaded)
        assertTrue(record.unchecked)
        save("user1.dat", "a new game")
        assertEquals(0, up().uploaded)
        assertEquals("one", cloud.text("user1.dat"))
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
        assertEquals(SaveSync.Outcome(notUploaded = 1), up())
        assertEquals(listOf("older 1 CLOUD 1.5.100 1.5.200"), ask.asked)
        ask.older = true
        assertEquals(1, up().uploaded)
    }

    @Test
    fun aDownloadAsksBeforeGoingBackAVersionToo() {
        save("user1.dat", gameSave("1.5.200", 1))
        up()
        cloud.put("user1.dat", gameSave("1.5.100", 2))
        assertEquals(SaveSync.Outcome(notUploaded = 1), down())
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

    // ── Silksong's restore points, in a folder for each slot ──────────────

    private fun point(number: Int, slot: Int = 1) = "Restore_Points$slot/restoreData$number.dat"

    @Test
    fun restorePointsGoBothWaysAndOnlyForSilksong() {
        save("user1.dat", "one"); save(point(1), "before the boss")
        cloud.put(point(7, slot = 2), "from the PC"); cloud.put("user2.dat", "two")
        up(); down()
        assertTrue(ask.asked.isEmpty())
        val moves = game == "silksong"
        assertEquals(if (moves) "before the boss" else null, cloud.text(point(1)))
        assertEquals(if (moves) "from the PC" else null, here(point(7, slot = 2)))
        assertEquals("two", here("user2.dat"))
        assertEquals(SaveSync.Outcome(), up())
        assertEquals(SaveSync.Outcome(), down())
    }

    @Test
    fun aRestorePointHasTheMarkOfItsSave() {
        if (game != "silksong") return
        save("user1.dat", "rich", "marked"); save(point(1), "rich too", state = null)
        save("user2.dat", "new", state = null); save(point(1, slot = 2), "new too", state = null)
        ask.tools = null
        assertEquals(mapOf(1 to SaveSync.Withheld.MARKED, 2 to SaveSync.Withheld.UNKNOWN), up().withheld)
        assertEquals("one question for the slot", listOf("tools 2"), ask.asked)
        assertTrue(cloud.files.isEmpty())
        assertEquals("marked", marks.state(SaveMarkFile.hash("rich too".toByteArray())))
        assertNull(marks.state(SaveMarkFile.hash("new too".toByteArray())))
    }

    /** The save may have replaced the one the point was taken from, so its being clean says nothing about the point. */
    @Test
    fun aRestorePointNobodyKnowsIsAskedAboutBesideACleanSave() {
        if (game != "silksong") return
        save("user1.dat", "one"); save(point(1), "of another run", state = null)
        ask.tools = true
        assertEquals(mapOf(1 to SaveSync.Withheld.MARKED_COPY), up().withheld)
        assertEquals(listOf("tools 1"), ask.asked)
        assertEquals("one", cloud.text("user1.dat"))
        assertNull(cloud.text(point(1)))
        assertEquals("marked", marks.state(SaveMarkFile.hash("of another run".toByteArray())))
    }

    @Test
    fun aRestorePointWithoutItsSaveIsAskedAboutByHand() {
        if (game != "silksong") return
        save("user1.dat", "one"); save(point(1, slot = 2), "alone", state = null)
        up()
        assertTrue("not by itself", ask.asked.isEmpty())
        assertNull(cloud.text(point(1, slot = 2)))
        ask.tools = null
        assertEquals(mapOf(2 to SaveSync.Withheld.UNKNOWN_COPY), up(manual = true).withheld)
        assertEquals(listOf("tools 2"), ask.asked)
        assertNull(cloud.text(point(1, slot = 2)))
    }

    @Test
    fun noSaveHasNoMark() {
        File(root, "marks.txt").writeText("\nclean clean\n clean\n")
        assertNull(marks.state(null))
        assertNull(marks.state(""))
    }

    @Test
    fun aRestorePointTheGameDroppedWaitsForAnUploadByHand() {
        if (game != "silksong") return
        save("user1.dat", "one"); save(point(1), "early"); save(point(2), "late")
        up()
        File(folder, point(1)).delete()
        assertEquals(SaveSync.Outcome(), up())
        assertEquals("it does not come back by itself", SaveSync.Outcome(), down())
        ask.delete = true
        assertEquals(1, up(manual = true).deleted)
        assertEquals(listOf("delete 1 [${point(1)}]"), ask.asked)
        assertEquals("late", cloud.text(point(2)))
    }

    @Test
    fun aClearedSlotTakesItsRestorePointsAlongAndAllCanBeRestored() {
        if (game != "silksong") return
        save("user1.dat", "one"); save("user2.dat", "two"); save(point(1, slot = 2), "early")
        up()
        File(folder, "user2.dat").delete(); File(folder, "Restore_Points2").deleteRecursively()
        ask.delete = true
        assertEquals(2, up().deleted)
        assertEquals(listOf("delete 2 [${point(1, slot = 2)}, user2.dat]"), ask.asked)
        assertEquals(setOf("user1.dat"), cloud.files.keys.toSet())
        kept.restore(kept.all().single { it.slot == 2 }, folder)
        assertEquals("two", here("user2.dat"))
        assertEquals("early", here(point(1, slot = 2)))
    }

    @Test
    fun aReplacedRestorePointIsKept() {
        if (game != "silksong") return
        save("user1.dat", "one"); save(point(1), "early")
        up()
        cloud.put(point(1), "from the PC")
        assertEquals(1, down().downloaded)
        assertEquals("from the PC", here(point(1)))
        assertEquals("early", kept.all().single().files.getValue(point(1)).readText())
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
    fun whatTheSlotsShareGoesUpAfterTheSavesAndBeforeTheirCopies() {
        for (i in 1..profile.saves.steamMaximumFiles - 1) cloud.put("user4_1.0.$i.dat", "old $i")
        save("shared.dat", "modes")
        save("user1.dat", "one")
        save("user1_9.9.1.dat", "one")
        up()
        assertEquals("one", cloud.text("user1.dat"))
        assertNull(cloud.text("shared.dat"))
        cloud.files.remove("user4_1.0.1.dat")
        up()
        assertEquals("modes", cloud.text("shared.dat"))
        assertNull(cloud.text("user1_9.9.1.dat"))
    }

    @Test
    fun aSaveWithoutRoomInTheCloudIsReportedAndTriedAgain() {
        for (i in 1..profile.saves.steamMaximumFiles) cloud.put("user4_1.0.$i.dat", "old $i")
        save("user1.dat", "one")
        assertEquals(SaveSync.Outcome(withheld = mapOf(1 to SaveSync.Withheld.FULL)), up())
        cloud.files.remove("user4_1.0.1.dat")
        assertEquals(1, up().uploaded)
        save(copy, "older")
        assertEquals(mapOf(1 to SaveSync.Withheld.FULL_COPY), up().withheld)
    }

    @Test
    fun anAccountThatChangesDuringAQuestionGetsNothing() {
        save("user1.dat", "one", state = null)
        ask.during = { open = { throw GogAuth.AccountChanged() } }
        try { up(); fail() } catch (_: GogAuth.AccountChanged) { }
        assertTrue(cloud.files.isEmpty())
        assertTrue(record.files.isEmpty())
    }

    @Test
    fun fiveCopiesPerSlotAndSideAreKeptAndOneCanBeRestored() {
        synced()
        for (i in 1..8) { save("user1.dat", "played $i"); assertEquals(1, up().uploaded) }
        val copies = kept.all()
        assertEquals(5, copies.size)
        assertEquals("played 7", copies.first().files.values.single().readText())
        kept.restore(copies.last(), folder)
        assertEquals("played 3", here("user1.dat"))
        assertEquals("played 8", kept.all().first { it.side == Side.DEVICE }.files.values.single().readText())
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
