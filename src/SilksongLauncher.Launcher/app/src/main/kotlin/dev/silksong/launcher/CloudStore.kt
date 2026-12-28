// CloudStore — one place saves can sync with, and which one that is.
//
// SaveSync decides WHAT to move -- which side changed, what to ask about,
// what may be deleted -- and that does not depend on where the
// saves go. Where they go is this: a list of the cloud's save files, and
// download, upload and delete for one of them. Steam Cloud and GOG's cloud
// storage each implement it (SteamCloudStore here, GogCloudStore), and only
// they know their own paths, protocols and sign-ins.
//
// One account at a time. Cloud saves have to go to one place or the question
// "which copy is newest" has two answers, so signing in to Steam signs out of
// GOG and the other way round -- wherever the sign-in happens, setup included.
// See CloudAccount.

package dev.silksong.launcher

import android.content.Context
import dev.silksong.launcher.profiles.GameProfile
import java.io.Closeable
import java.io.IOException

/**
 * A save file in the cloud. [path] is the store's own name for it; [basename] is its name in the save folder on the
 * device. [hash] is of the content, in whatever way the store lists it, to tell two versions with one time and size apart.
 */
data class CloudFile(val path: String, val basename: String, val size: Long, val timestampUnix: Long, val hash: String = "")

interface CloudStore : Closeable {
    /** For the log: "Steam Cloud", "GOG cloud". */
    val label: String

    /**
     * Every file in the game's save folder and below it: Silksong keeps its
     * restore points in a folder for each slot. Which of them are synced is
     * the profile's rule, and the rest still takes up room.
     */
    fun list(): List<CloudFile>

    /** Where a file that is not in the cloud yet goes. */
    fun pathFor(basename: String): String

    fun download(file: CloudFile): ByteArray

    fun upload(path: String, content: ByteArray, mtimeUnix: Long)

    fun delete(file: CloudFile)
}

/** The account cloud saves sync with. */
sealed class CloudAccount {
    /** What the sign-in button calls it: "Steam", "GOG". */
    abstract val label: String

    /** Signs in to the store. Network: not on the main thread. */
    abstract suspend fun open(context: Context, profile: GameProfile): CloudStore

    /** Tells this account from others in the names of files kept for it. Holds no part of the sign-in. */
    abstract fun key(context: Context): String

    data class Steam(val credentials: TokenStore.Credentials) : CloudAccount() {
        override val label get() = "Steam"
        override suspend fun open(context: Context, profile: GameProfile): CloudStore =
            SteamCloudStore(credentials, profile)
        override fun key(context: Context) = "steam-" + shortHash(credentials.accountName)
    }

    data class Gog(val userId: String) : CloudAccount() {
        override val label get() = "GOG"
        override suspend fun open(context: Context, profile: GameProfile): CloudStore =
            GogCloudStore.open(context, profile, userId)
        override fun key(context: Context) = "gog-" + shortHash(userId)
    }

    companion object {
        private fun shortHash(name: String) = SaveMarkFile.hash(name.lowercase().toByteArray()).take(16)

        /**
         * The signed-in account, if there is one.
         *
         * Steam first only for installs from before one-account-at-a-time,
         * which could be signed in to both; any sign-in since leaves one.
         */
        fun current(context: Context): CloudAccount? =
            TokenStore(context).read()?.let(::Steam) ?: if (GogAuth.isSignedIn(context)) Gog(GogAuth.userId(context)) else null

        /** Keeps a new Steam sign-in, and drops GOG's. */
        fun signedInToSteam(context: Context, credentials: TokenStore.Credentials) {
            TokenStore(context).write(credentials)
            if (GogAuth.isSignedIn(context)) GogAuth.signOut(context)
            LauncherLog.log("Signed in to Steam")
        }

        /** After a GOG sign-in (GogAuth keeps it): drops Steam's. */
        fun signedInToGog(context: Context) {
            val steam = TokenStore(context)
            if (steam.read() != null) {
                steam.clear()
                LauncherLog.log("Signed out of Steam: signed in to GOG instead")
            }
        }

        fun signOut(context: Context, account: CloudAccount) {
            when (account) {
                is Steam -> TokenStore(context).clear()
                is Gog -> GogAuth.signOut(context, account.userId)
            }
            LauncherLog.log("Signed out of ${account.label}")
        }

        /**
         * Whether [t] -- or what it wraps -- says the sign-in itself is gone,
         * rather than that something failed while using it: the cue to sign
         * out and ask for a new one instead of failing the same way forever.
         */
        fun isSignInLost(t: Throwable): Boolean =
            generateSequence(t) { it.cause }.take(8).any { it is GogAuth.SignInNeeded || it is SteamSession.SignInExpired }
    }
}

/**
 * Steam Cloud, through a Steam session signed in for the length of one
 * operation.
 *
 * Steam names a save by its desktop path,
 *   %WinAppDataLocalLow%Team Cherry/Hollow Knight Silksong/<accountId>/user1.dat
 *   %WinAppDataLocalLow%Team Cherry/Hollow Knight/user1.dat
 * where the device has only `user1.dat`, so the folder is worked out here
 * ([prefix]) and the rest of the app sees basenames. `%WinAppDataLocalLow%` is
 * Steam's token for a folder that differs per platform; macOS and Linux use the
 * same names in the cloud. Both paths are in Steam's public settings of the games.
 */
class SteamCloudStore(credentials: TokenStore.Credentials, private val profile: GameProfile) : CloudStore {

    private val session = SteamSession()
    private val cloud: SteamCloudClient

    init {
        try {
            session.logOn(credentials)
            cloud = SteamCloudClient(session)
        } catch (t: Throwable) {
            session.close()
            throw t
        }
    }

    override val label get() = "Steam Cloud"

    /** Derived from the first listing, and kept for uploads of new files. */
    @Volatile private var prefix: String? = null

    override fun list(): List<CloudFile> {
        val all = cloud.enumerateFiles(profile.steamAppId)
        val p = cloudPrefix(profile, accountId(), all.map { it.filename })
        prefix = p
        val root = all.filter { inFolder(it.filename, p) }
        if (root.size != all.size) {
            LauncherLog.log("Cloud: ignoring ${all.size - root.size} file(s) outside ${profile.displayName}'s save folder")
        }
        return root.map { CloudFile(it.filename, it.filename.substring(p.length), it.size, it.timestampUnix, it.sha) }
    }

    override fun pathFor(basename: String): String {
        if (prefix == null) list()
        return prefix!! + basename
    }

    override fun download(file: CloudFile): ByteArray = cloud.downloadFile(profile.steamAppId, file.path)

    override fun upload(path: String, content: ByteArray, mtimeUnix: Long) {
        cloud.uploadFile(appId = profile.steamAppId, cloudPath = path, rawContent = content, timestampUnix = mtimeUnix)
    }

    override fun delete(file: CloudFile) {
        cloud.deleteFile(profile.steamAppId, file.path)
    }

    override fun close() = session.close()

    private fun accountId(): Long =
        session.steamClient.steamID?.accountID?.takeIf { it != 0L }
            ?: throw RuntimeException("Steam did not report an account id for this sign-in")

    internal companion object {
        /**
         * The folder of the user's saves in the cloud, with its last '/'.
         *
         * The game's own path wins whenever the cloud is empty or already holds
         * something there. An empty cloud used to fall back to the bare root
         * with no account folder, and Steam silently dropped every upload.
         *
         * Silksong's saves have also been seen under another account's folder,
         * which is the first one below the game's, whatever lies in it: that can
         * be restore points in their own folders and nothing else. With several
         * of them nothing says which holds the player's saves, so nothing is
         * read or written. Hollow Knight has one fixed folder, and anything
         * elsewhere is not its saves.
         */
        fun cloudPrefix(profile: GameProfile, accountId: Long, names: List<String>): String {
            val saves = profile.saves
            val own = saves.steamFolder + if (saves.steamAccountFolder) "$accountId/" else ""
            if (!saves.steamAccountFolder || names.isEmpty() || names.any { it.startsWith(own) }) return own
            val accounts = names.filter { it.startsWith(saves.steamFolder) }
                .map { it.substring(saves.steamFolder.length).substringBefore('/', "") }
                .filter { it.isNotEmpty() && it.all(Char::isDigit) }.distinct()
            if (accounts.size > 1) throw IOException("the cloud has saves of ${accounts.size} other Steam accounts and none of this one")
            return accounts.firstOrNull()?.let { "${saves.steamFolder}$it/" } ?: own
        }

        /** In the folder, or in one below it. */
        fun inFolder(name: String, prefix: String): Boolean = name.startsWith(prefix) && name.length > prefix.length
    }
}
