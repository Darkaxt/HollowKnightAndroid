// AchievementState — what the launcher remembers about achievements, one file per game.

package dev.silksong.launcher

import org.json.JSONArray
import org.json.JSONException
import org.json.JSONObject
import java.io.File
import java.io.IOException
import java.util.UUID

class AchievementState(private val file: File, private val log: (String) -> Unit = {}) {

    /** One Steam account. */
    class Account {
        /** What the last good read showed as unlocked. */
        val seen = sortedSetOf<String>()
        /** Awards of ours that are on the account; never sent again. */
        val done = sortedSetOf<String>()
        /** Awards the game's schema does not know. */
        val dropped = sortedSetOf<String>()
        /** The stats as they were before a write that has not been checked yet. */
        var pending: Map<Int, Int>? = null
        /** When Steam was last read, 0 for never. */
        var readAt = 0L
        var notOwned = false
        /** The player says that this account has no achievements in the game, as Steam does. */
        var emptyIsRight = false
        /** When the player was last asked that, 0 for never. */
        var emptyAskedAt = 0L
    }

    class Content {
        /** The name each account has in the game's record, which lies on shared storage and says nothing about whose it is. */
        val labels = mutableMapOf<String, String>()
        /** Whose the awards are from before any Steam sign-in. */
        var owner: String? = null
        /** The last Steam account: a sign-in that expired still counts while playing. */
        var last: String? = null
        /** Awards of unknown saves the player has answered for: whether the save was clean. */
        val settled = mutableMapOf<String, Boolean>()
        val accounts = mutableMapOf<String, Account>()
        /** Something the player has to be told at the next opportunity. */
        var notice: String? = null

        fun account(label: String) = accounts.getOrPut(label) { Account() }

        fun label(key: String): String {
            val label = labels.getOrPut(key) { UUID.randomUUID().toString().take(8) }
            if (owner == null) owner = label
            last = label
            return label
        }
    }

    fun read(): Content = synchronized(LOCK) {
        val content = Content()
        if (!file.isFile) return content
        try {
            content.apply { load(JSONObject(file.readText())) }
        } catch (e: JSONException) {
            // Accounts get new names then, and awards from before a sign-in get no owner: nothing may go to a wrong account.
            log("Achievements: what was remembered cannot be read (${e.message}); starting afresh")
            Content().apply { owner = EarnedRecord.OTHER_SERVICE }
        }
    }

    fun <T> change(work: Content.() -> T): T = synchronized(LOCK) {
        val content = read()
        val result = content.work()
        val parent = file.parentFile!!
        if (!parent.isDirectory && !parent.mkdirs()) throw IOException("could not create ${parent.name}")
        val part = File(parent, file.name + ".part")
        part.writeText(content.json().toString())
        replaceFile(part, file)
        result
    }

    private fun Content.load(json: JSONObject) {
        json.getJSONObject("labels").let { all -> for (key in all.keys()) labels[key] = all.getString(key) }
        json.getJSONObject("settled").let { all -> for (key in all.keys()) settled[key] = all.getBoolean(key) }
        owner = json.text("owner")
        last = json.text("last")
        notice = json.text("notice")
        val all = json.getJSONObject("accounts")
        for (label in all.keys()) {
            val one = all.getJSONObject(label)
            account(label).apply {
                seen += one.names("seen")
                done += one.names("done")
                dropped += one.names("dropped")
                pending = one.optJSONObject("pending")?.let { stats -> stats.keys().asSequence().associate { it.toInt() to stats.getInt(it) } }
                readAt = one.getLong("readAt")
                notOwned = one.getBoolean("notOwned")
                emptyIsRight = one.getBoolean("emptyIsRight")
                emptyAskedAt = one.getLong("emptyAskedAt")
            }
        }
    }

    private fun Content.json(): JSONObject {
        val all = JSONObject()
        for ((label, one) in accounts) {
            val json = JSONObject().put("seen", JSONArray(one.seen)).put("done", JSONArray(one.done))
                .put("dropped", JSONArray(one.dropped)).put("readAt", one.readAt).put("notOwned", one.notOwned)
                .put("emptyIsRight", one.emptyIsRight).put("emptyAskedAt", one.emptyAskedAt)
            one.pending?.let { before -> json.put("pending", JSONObject().also { for ((stat, value) in before) it.put(stat.toString(), value) }) }
            all.put(label, json)
        }
        val names = JSONObject().also { for ((key, label) in labels) it.put(key, label) }
        val answers = JSONObject().also { for ((id, clean) in settled) it.put(id, clean) }
        // Null leaves the key out.
        return JSONObject().put("labels", names).put("settled", answers).put("accounts", all)
            .put("owner", owner).put("last", last).put("notice", notice)
    }

    private fun JSONObject.text(key: String): String? = if (has(key)) getString(key) else null

    private fun JSONObject.names(key: String): List<String> = getJSONArray(key).let { all -> List(all.length()) { all.getString(it) } }

    private companion object {
        /** The home screen and Settings can both be at it. */
        val LOCK = Any()
    }
}
