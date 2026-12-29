// SteamAchievements — the achievements of one game on the signed-in account, through JavaSteam.
// The method is GamePort's; see Achievements.kt.

package dev.silksong.launcher

import `in`.dragonbra.javasteam.base.ClientMsgProtobuf
import `in`.dragonbra.javasteam.base.IPacketMsg
import `in`.dragonbra.javasteam.enums.EMsg
import `in`.dragonbra.javasteam.enums.EResult
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesClientserverUserstats.CMsgClientStoreUserStats2
import `in`.dragonbra.javasteam.protobufs.steamclient.SteammessagesClientserverUserstats.CMsgClientStoreUserStatsResponse
import `in`.dragonbra.javasteam.steam.handlers.ClientMsgHandler
import `in`.dragonbra.javasteam.steam.handlers.steamapps.SteamApps
import `in`.dragonbra.javasteam.steam.handlers.steamuserstats.SteamUserStats
import `in`.dragonbra.javasteam.types.KeyValue
import `in`.dragonbra.javasteam.types.SteamID
import java.io.IOException
import java.util.concurrent.CompletableFuture
import java.util.concurrent.ConcurrentHashMap
import java.util.concurrent.TimeUnit
import java.util.concurrent.TimeoutException

class SteamAchievements(credentials: TokenStore.Credentials, private val appId: Int) : AchievementSource {

    private val session = SteamSession()
    private val answers = StoreAnswers()

    init {
        try {
            session.steamClient.addHandler(answers)
            session.logOn(credentials)
        } catch (t: Throwable) {
            session.close()
            throw t
        }
    }

    private val account: SteamID get() = session.steamClient.steamID ?: throw IOException("Steam did not report an account")

    override fun owned(): Boolean {
        val apps = session.steamClient.getHandler(SteamApps::class.java) ?: throw IOException("SteamApps handler missing")
        val ticket = apps.getAppOwnershipTicket(appId).toFuture().get(WAIT_SECONDS, TimeUnit.SECONDS)
        return when (ticket.result) {
            EResult.OK -> true
            EResult.AccessDenied -> false
            else -> throw IOException("Steam answered ${ticket.result} when asked whether the account owns the game")
        }
    }

    override fun read(): AccountStats {
        val stats = session.steamClient.getHandler(SteamUserStats::class.java) ?: throw IOException("SteamUserStats handler missing")
        val answer = stats.getUserStats(appId, account).toFuture().get(WAIT_SECONDS, TimeUnit.SECONDS)
        if (answer.result != EResult.OK) throw IOException("Steam answered ${answer.result} when asked for the achievements")
        val places = places(answer.schemaKeyValues)
        val holders = places.map { it.stat }.toSet()
        return AccountStats(
            session = this,
            crc = answer.crcStats,
            places = places,
            values = answer.stats.associate { it.statId to it.statValue }.filterKeys { it in holders },
            timed = answer.achievementBlocks.filter { block -> block.unlockTime.any { it > 0 } }.map { it.achievementId }.filter { it in holders }.toSet(),
        )
    }

    override fun store(read: AccountStats, changes: Map<Int, Int>): AchievementSource.Stored {
        val client = session.steamClient
        val me = account.convertToUInt64()
        val message = ClientMsgProtobuf<CMsgClientStoreUserStats2.Builder>(CMsgClientStoreUserStats2::class.java, EMsg.ClientStoreUserStats2)
        val job = client.getNextJobID()
        message.sourceJobID = job
        message.body.setGameId(appId.toLong()).setSettorSteamId(me).setSetteeSteamId(me).setCrcStats(read.crc).setExplicitReset(false)
        for ((stat, value) in changes) {
            message.body.addStats(CMsgClientStoreUserStats2.Stats.newBuilder().setStatId(stat).setStatValue(value))
        }
        val waiting = answers.expect(job.value)
        val answer = try {
            client.send(message)
            waiting.get(WAIT_SECONDS, TimeUnit.SECONDS)
        } catch (_: TimeoutException) {
            LauncherLog.log("Achievements: Steam did not say whether it took them; that is checked next time")
            return AchievementSource.Stored.LATER
        } finally {
            answers.forget(job.value)
        }
        val result = EResult.from(answer.eresult) ?: EResult.Fail
        val rejected = answer.statsFailedValidationList.map { it.statId }
        LauncherLog.log("Achievements: Steam answered $result" + if (rejected.isEmpty()) "" else ", not taken: $rejected")
        return when {
            answer.statsOutOfDate || result in PASSING -> AchievementSource.Stored.LATER
            result != EResult.OK || rejected.isNotEmpty() -> AchievementSource.Stored.REFUSED
            else -> AchievementSource.Stored.TAKEN
        }
    }

    override fun close() = session.close()

    /** Matches Steam's answers to what was stored. JavaSteam has no call for this. */
    private class StoreAnswers : ClientMsgHandler() {
        private val waiting = ConcurrentHashMap<Long, CompletableFuture<CMsgClientStoreUserStatsResponse>>()

        fun expect(job: Long) = CompletableFuture<CMsgClientStoreUserStatsResponse>().also { waiting[job] = it }
        fun forget(job: Long) { waiting.remove(job) }

        override fun handleMsg(packetMsg: IPacketMsg) {
            if (packetMsg.msgType != EMsg.ClientStoreUserStatsResponse) return
            val answer = ClientMsgProtobuf<CMsgClientStoreUserStatsResponse.Builder>(CMsgClientStoreUserStatsResponse::class.java, packetMsg)
            waiting.remove(packetMsg.targetJobID)?.complete(answer.body.build())
        }
    }

    internal companion object {
        private const val WAIT_SECONDS = 20L

        /** Trouble at Steam's end that says nothing about the achievements. */
        private val PASSING = setOf(
            EResult.NoConnection, EResult.Busy, EResult.Timeout, EResult.ServiceUnavailable, EResult.NotLoggedOn, EResult.Pending,
            EResult.RemoteDisconnect, EResult.ConnectFailed, EResult.TryAnotherCM, EResult.RateLimitExceeded, EResult.TryLater,
            EResult.LogonSessionReplaced, EResult.LoggedInElsewhere,
        )

        private fun KeyValue.child(name: String): KeyValue? = children.firstOrNull { it.name.equals(name, ignoreCase = true) }

        /** The achievements the game's schema names, each with its stat and bit. The app's node is the root or one below it. */
        fun places(schema: KeyValue): List<AchievementPlace> {
            val stats = schema.child("stats") ?: schema.children.firstNotNullOfOrNull { it.child("stats") } ?: return emptyList()
            return stats.children.flatMap { block ->
                val stat = block.name?.toIntOrNull()
                val bits = block.child("bits")
                if (stat == null || bits == null) emptyList() else bits.children.mapNotNull { bit ->
                    val index = bit.name?.toIntOrNull()?.takeIf { it in 0..31 }
                    val name = bit.child("name")?.value?.takeIf { it.isNotEmpty() }
                    if (index == null || name == null) null else AchievementPlace(name, stat, index)
                }
            }
        }
    }
}
