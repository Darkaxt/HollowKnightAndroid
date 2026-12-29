package dev.silksong.launcher

import `in`.dragonbra.javasteam.types.KeyValue
import dev.silksong.launcher.AchievementSync.Result
import dev.silksong.launcher.profiles.GameProfiles
import org.junit.After
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNotEquals
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Assert.fail
import org.junit.Test
import org.junit.runner.RunWith
import org.junit.runners.Parameterized
import java.io.File
import java.io.IOException
import java.nio.file.Files

/** Every rule for both games. Steam is a fake here: nothing in these tests signs in anywhere. */
@RunWith(Parameterized::class)
class AchievementsTest(private val game: String) {

    companion object {
        @JvmStatic
        @Parameterized.Parameters(name = "{0}")
        fun games() = listOf("hollow-knight", "silksong")
    }

    private val places = listOf(
        AchievementPlace("CHARMED", 1, 0), AchievementPlace("ENCHANTED", 1, 1), AchievementPlace("LAST_OF_ONE", 1, 31),
        AchievementPlace("Falsehood", 2, 0),
    )

    private val root = Files.createTempDirectory("achievements").toFile()
    private val external = File(root, "external")
    private val log = mutableListOf<String>()
    private val steam = FakeSteam()
    private var sending = true
    private var files = files(game)

    private fun files(id: String) = AchievementFiles(GameProfiles.find(id)!!, external, File(root, "internal"), log::add)
    private val handOver get() = File(external, "dualsouls-achievements/$game-account.txt").readLines()
    private fun label(key: String) = files.state.change { label(key) }

    @After
    fun clean() { root.deleteRecursively() }

    private inner class FakeSteam : AchievementSource {
        val stats = mutableMapOf<Int, Int>()
        val timed = mutableSetOf<Int>()
        val stores = mutableListOf<Map<Int, Int>>()
        var schema = places
        var owned = true
        var offline = false
        var answer = AchievementSource.Stored.TAKEN
        /** What Steam makes of a store, when it is not what was asked. */
        var onStore: (Map<Int, Int>) -> Unit = { stats += it }
        var session: Any = this
        var crc = 100
        override fun owned() = owned
        override fun read(): AccountStats {
            if (offline) throw IOException("no connection")
            return AccountStats(session, ++crc, schema, stats.toMap(), timed.toSet())
        }
        override fun store(read: AccountStats, changes: Map<Int, Int>): AchievementSource.Stored {
            assertEquals("the checksum of the very last read", crc, read.crc)
            stores += changes
            onStore(changes)
            return answer
        }
        override fun close() = Unit
    }

    private fun append(id: String, line: String) =
        File(external, "dualsouls-achievements/$id.txt").apply { parentFile!!.mkdirs() }.appendText("\n$line\n")

    private fun award(name: String, state: String, account: String, save: String = "-", id: String = game, slot: Int = 1) =
        append(id, "award $name $slot $state $save $account ${1_700_000_000 + name.length} .")

    /** The player's yes to the question whether an account without achievements is one. */
    private fun confirmEmpty(label: String) = files.state.change { account(label).emptyIsRight = true }

    private fun run(label: String, send: Boolean = true, of: AchievementFiles = files) = AchievementSync(
        label, of.awards(), of.state, { steam }, { sending }, { sending = false }, log::add, pause = {},
    ).run(send)

    private fun hash(text: String) = SaveMarkFile.hash(text.toByteArray())

    // ── the schema ─────────────────────────────────────────────────────

    private fun node(name: String, vararg children: KeyValue) = KeyValue(name).apply { (this.children as MutableList<KeyValue>).addAll(children) }

    private val schema = node(
        "stats",
        node("1", node("bits", node("0", KeyValue("name", "CHARMED")), node("31", KeyValue("name", "LAST_OF_ONE")))),
        node("2", KeyValue("name", "a plain number")),
        node("3", node("bits", node("32", KeyValue("name", "OUTSIDE")), node("x", KeyValue("name", "NO_NUMBER")), node("4"))),
    )

    @Test
    fun `the schema gives each name its stat and bit`() {
        val expected = listOf(AchievementPlace("CHARMED", 1, 0), AchievementPlace("LAST_OF_ONE", 1, 31))
        assertEquals(expected, SteamAchievements.places(node("367520", schema)))
        assertEquals(expected, SteamAchievements.places(node("root", node("367520", schema))))
        assertEquals(emptyList<AchievementPlace>(), SteamAchievements.places(node("367520")))
    }

    // ── sending ────────────────────────────────────────────────────────

    @Test
    fun `a clean award is added to what the account has`() {
        val me = label("me")
        steam.stats[1] = 0b10
        steam.stats[2] = 1
        award("CHARMED", "clean", me)
        award("last_of_one", "clean", me)
        val outcome = run(me)
        assertEquals(Result.SENT, outcome.result)
        assertEquals(listOf("CHARMED", "last_of_one"), outcome.sent)
        assertEquals("only the stat that changes", listOf(mapOf(1 to (0b11 or (1 shl 31)))), steam.stores)
        assertNull(files.state.read().account(me).pending)
    }

    @Test
    fun `what was sent is kept and never sent twice`() {
        val me = label("me")
        confirmEmpty(me)
        award("CHARMED", "clean", me)
        run(me)
        steam.stats[1] = 0   // reset on the PC by the player
        steam.stats[2] = 1
        assertEquals(Result.READ, run(me).result)
        assertEquals(1, steam.stores.size)
        assertEquals(1, EarnedRecord(File(external, "dualsouls-achievements/$game.txt")).awards.size)
    }

    @Test
    fun `what the account has already is not written`() {
        val me = label("me")
        steam.stats[1] = 1
        award("CHARMED", "clean", me)
        assertEquals(Result.READ, run(me).result)
        assertTrue(steam.stores.isEmpty())
        assertEquals(emptyList<String>(), files.awards().ready(me))
    }

    @Test
    fun `an unknown name is left out and logged once`() {
        val me = label("me")
        confirmEmpty(me)
        award("OF_ANOTHER_VERSION", "clean", me)
        award("CHARMED", "clean", me)
        assertEquals(listOf("CHARMED"), run(me).sent)
        assertEquals(listOf(mapOf(1 to 1)), steam.stores)
        run(me)
        assertEquals(1, log.count { "OF_ANOTHER_VERSION" in it })
    }

    @Test
    fun `an award of a marked save is never sent`() {
        val me = label("me")
        confirmEmpty(me)
        award("CHARMED", "marked", me)
        assertEquals(Result.READ, run(me).result)
        assertTrue(steam.stores.isEmpty())
        award("CHARMED", "clean", me, slot = 2)   // really earned later, in another save
        assertEquals(Result.SENT, run(me).result)
    }

    @Test
    fun `a cut off line is not an award`() {
        val me = label("me")
        confirmEmpty(me)
        append(game, "award CHARMED 1 clean - $me 17")
        append(game, "award ENCHANTED 1 clean - ${me.take(3)}")
        award("Falsehood", "clean", me)
        assertEquals(listOf("Falsehood"), run(me).sent)
    }

    @Test
    fun `the read-only run writes nothing and names what is unlocked`() {
        val me = label("me")
        steam.stats[1] = 0b10
        award("CHARMED", "clean", me)
        val outcome = run(me, send = false)
        assertEquals(Result.READ, outcome.result)
        assertEquals(1, outcome.unlocked)
        assertEquals(4, outcome.total)
        assertTrue(steam.stores.isEmpty())
        assertTrue(log.any { "1 of 4" in it && "ENCHANTED" in it && "CHARMED" !in it })
        assertTrue(log.any { "Waiting to be sent: CHARMED" in it })
        sending = false
        run(me)
        assertTrue("the switch counts at the last moment", steam.stores.isEmpty())
        sending = true
        assertEquals(listOf("CHARMED"), run(me).sent)
    }

    // ── when nothing may be written ────────────────────────────────────

    @Test
    fun `without a connection it is sent later`() {
        val me = label("me")
        confirmEmpty(me)
        award("CHARMED", "clean", me)
        steam.offline = true
        try { run(me); fail("no connection") } catch (_: IOException) { }
        assertTrue(steam.stores.isEmpty())
        assertTrue(files.due(me, send = true, waiting = files.awards().ready(me).isNotEmpty()))
        steam.offline = false
        assertEquals(listOf("CHARMED"), run(me).sent)
        assertFalse(files.due(me, send = true, waiting = files.awards().ready(me).isNotEmpty()))
    }

    @Test
    fun `an empty read for an account that has achievements stops the write`() {
        val me = label("me")
        steam.stats[1] = 0b10
        run(me)
        award("CHARMED", "clean", me)
        steam.stats.clear()
        assertEquals("seen before", Result.DOUBTFUL, run(me).result)

        val other = label("other")
        award("CHARMED", "clean", other)
        steam.timed += 2
        assertEquals("unlock times", Result.DOUBTFUL, run(other).result)
        steam.stats[1] = 0b10
        assertEquals("a part is missing", Result.DOUBTFUL, run(other).result)
        steam.schema = emptyList()
        assertEquals("no schema", Result.DOUBTFUL, run(other).result)
        assertTrue(steam.stores.isEmpty())
        assertTrue("nothing was lost, so it stays on", sending)
    }

    @Test
    fun `an empty first read never writes without the player's word`() {
        val me = label("me")
        award("CHARMED", "clean", me)
        repeat(2) { assertEquals(Result.EMPTY, run(me).result) }
        assertTrue(steam.stores.isEmpty())
        assertEquals(listOf("CHARMED"), files.awards().ready(me))
        confirmEmpty(me)
        assertEquals(Result.SENT, run(me).result)

        val other = label("other")
        award("CHARMED", "clean", other)
        steam.stats.clear()
        assertEquals("the word was about one account", Result.EMPTY, run(other).result)
        assertEquals(1, steam.stores.size)
    }

    @Test
    fun `the player is asked about an empty account once a day`() {
        val me = label("me")
        val day = 24 * 60 * 60 * 1000L
        val start = System.currentTimeMillis()
        award("CHARMED", "clean", me)
        run(me)
        assertTrue(files.due(me, send = true, waiting = true, now = start + day / 4))
        assertTrue(files.mayAskAboutEmpty(me, start))
        assertFalse(files.mayAskAboutEmpty(me, start + day / 2))
        assertFalse("nor is Steam asked in vain", files.due(me, send = true, waiting = true, now = start + day / 4))
        assertTrue(files.due(me, send = true, waiting = true, now = start + 2 * day))
        assertTrue(files.mayAskAboutEmpty(me, start + 2 * day))
        confirmEmpty(me)
        assertTrue(files.due(me, send = true, waiting = true, now = start + day / 4))
    }

    @Test
    fun `with the switch off Steam is not asked, whatever is old or waits`() {
        val me = label("me")
        assertFalse("never read", files.due(me, send = false, waiting = true))
        steam.stats[1] = 0b10
        award("CHARMED", "clean", me)
        steam.onStore = { steam.stats[1] = 0b01; steam.offline = true }
        try { run(me); fail("no connection") } catch (_: IOException) { }
        assertFalse("a write that was not checked", files.due(me, send = false, waiting = true))
        assertTrue("checked once it is on again", files.due(me, send = true, waiting = false))
        steam.offline = false
        assertEquals(Result.LOST, run(me).result)
    }

    @Test
    fun `turning the switch on asks again whether the game is owned`() {
        val me = label("me")
        steam.owned = false
        run(me)
        files.askAgainWhetherOwned()
        assertTrue(files.due(me, send = true, waiting = false))
    }

    @Test
    fun `a read from an earlier session is not written from`() {
        val me = label("me")
        confirmEmpty(me)
        award("CHARMED", "clean", me)
        steam.session = Any()
        try { run(me); fail("an earlier session") } catch (_: IOException) { }
        assertTrue(steam.stores.isEmpty())
    }

    @Test
    fun `a game the account does not own is asked for once`() {
        val me = label("me")
        award("CHARMED", "clean", me)
        steam.owned = false
        assertEquals(Result.NOT_OWNED, run(me).result)
        assertFalse(files.due(me, send = true, waiting = true))
        assertTrue(sending)
        assertTrue(steam.stores.isEmpty())
    }

    // ── the read after a write ─────────────────────────────────────────

    @Test
    fun `a lost bit switches the sending off`() {
        val me = label("me")
        steam.stats[1] = 0b10
        award("CHARMED", "clean", me)
        steam.onStore = { steam.stats[1] = 0b01 }
        assertEquals(Result.LOST, run(me).result)
        assertFalse(sending)
    }

    @Test
    fun `a write that could not be checked is checked by the next run`() {
        val me = label("me")
        steam.stats[1] = 0b10
        award("CHARMED", "clean", me)
        steam.onStore = { steam.stats[1] = 0b01; steam.offline = true }
        try { run(me); fail("no connection") } catch (_: IOException) { }
        assertTrue(sending)
        assertTrue(files.due(me, send = true, waiting = false))
        steam.offline = false
        assertEquals(Result.LOST, run(me, send = false).result)
        assertFalse(sending)
        assertEquals(1, steam.stores.size)
    }

    @Test
    fun `a write that shows only later is not sent off as failed`() {
        val me = label("me")
        confirmEmpty(me)
        award("CHARMED", "clean", me)
        steam.onStore = { }
        assertEquals(Result.LATER, run(me).result)
        assertTrue(sending)
        steam.stats[1] = 1
        assertEquals(Result.READ, run(me).result)
        assertEquals(1, steam.stores.size)
    }

    @Test
    fun `a refusal switches the sending off and passing trouble does not`() {
        val me = label("me")
        confirmEmpty(me)
        award("CHARMED", "clean", me)
        steam.onStore = { }
        steam.answer = AchievementSource.Stored.LATER
        assertEquals(Result.LATER, run(me).result)
        assertTrue(sending)
        steam.answer = AchievementSource.Stored.REFUSED
        assertEquals(Result.REFUSED, run(me).result)
        assertFalse(sending)
        assertEquals("nothing is given up", listOf("CHARMED"), files.awards().ready(me))
    }

    // ── unknown saves ──────────────────────────────────────────────────

    @Test
    fun `an award of an unknown save waits for the answer about any save that followed`() {
        val me = label("me")
        award("CHARMED", "unknown", me, hash("old"))
        append(game, "save ${hash("old")} ${hash("next")} .")
        append(game, "save ${hash("next")} ${hash("last")} .")
        award("ENCHANTED", "unknown", me, hash("another"), slot = 2)
        files.awards().settle()
        assertEquals(emptyList<String>(), files.awards().ready(me))
        val saves = File(root, "saves").apply { mkdirs() }
        File(saves, "user1.dat").writeText("last")
        File(saves, "user2.dat").writeText("something else")
        assertEquals(mapOf(1 to hash("last")), files.unanswered(saves))

        files.marks.add(hash("last"), SaveMarkFile.CLEAN)
        assertEquals(emptyMap<Int, String>(), files.unanswered(saves))
        files.awards().settle()
        assertEquals(listOf("CHARMED"), files.awards().ready(me))
        // Tools used in the save afterwards do not take the answer back.
        append(game, "save ${hash("last")} ${hash("later")} .")
        files.marks.add(hash("later"), SaveMarkFile.MARKED)
        files.awards().settle()
        assertEquals(listOf("CHARMED"), files.awards().ready(me))
    }

    @Test
    fun `one yes about tools keeps the award here for good`() {
        val me = label("me")
        award("CHARMED", "unknown", me, hash("old"))
        append(game, "save ${hash("old")} ${hash("next")} .")
        files.marks.add(hash("old"), SaveMarkFile.CLEAN)
        files.marks.add(hash("next"), SaveMarkFile.MARKED)
        files.awards().settle()
        assertEquals(emptyList<String>(), files.awards().ready(me))
    }

    // ── whose it is ────────────────────────────────────────────────────

    @Test
    fun `another account and the other game never get an award`() {
        files.prepareGame("me", otherService = false)
        val me = label("me")
        award("CHARMED", "clean", me)
        val other = label("other")
        assertNotEquals(me, other)
        assertEquals(Result.READ, run(other).result)
        val otherGame = files(games().first { it != game })
        assertEquals(Result.READ, run(otherGame.state.change { label("me") }, of = otherGame).result)
        assertTrue(steam.stores.isEmpty())
        confirmEmpty(me)
        assertEquals(listOf("CHARMED"), run(me).sent)
    }

    @Test
    fun `awards from before any sign-in are the first account's, those with GOG nobody's`() {
        files.prepareGame(null, otherService = false)
        assertEquals(listOf("account -"), handOver)
        award("CHARMED", "clean", "-")
        files.prepareGame(null, otherService = true)
        assertEquals(listOf("account none"), handOver)
        award("ENCHANTED", "clean", "none")
        val first = label("first")
        val second = label("second")
        assertEquals(listOf("CHARMED"), files.awards().ready(first))
        assertEquals(emptyList<String>(), files.awards().ready(second))
    }

    @Test
    fun `the game is told who plays and what that account has`() {
        val me = label("me")
        steam.stats[1] = 0b11
        run(me, send = false)
        files.prepareGame("me", otherService = false)
        assertEquals(listOf("account $me", "unlocked CHARMED", "unlocked ENCHANTED"), handOver)
        files.prepareGame("other", otherService = false)
        assertEquals(listOf("account ${label("other")}"), handOver)
        files.prepareGame(null, otherService = false)   // the sign-in expired
        assertEquals(listOf("account ${label("other")}"), handOver)
        assertFalse(files.state.read().labels.values.any { it == "me" || it == "other" })
    }

    @Test
    fun `state that cannot be read sends nothing old`() {
        award("CHARMED", "clean", label("me"))
        award("ENCHANTED", "clean", "-")
        File(root, "internal/achievements/$game.json").writeText("{ cut off")
        assertEquals(emptyList<String>(), files.awards().ready(label("me")))
    }
}
