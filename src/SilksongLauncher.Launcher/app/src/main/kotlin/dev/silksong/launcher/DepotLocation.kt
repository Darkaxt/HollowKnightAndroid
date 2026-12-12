// DepotLocation — where the game's own files are, and how the user says so.
//
// The profile's own depot directory in the app's external storage
// (profiles/<id>/depot) is where the game lives: a download goes there, and a
// folder the user picks anywhere else on the device is copied there (DepotCopy)
// when the port starts. The picked folder is remembered only until then -- and
// installs set up before the copy existed, which read it in place, are copied
// at their next build.
//
// Why a picked folder needs saying at all is that it cannot be a Storage
// Access Framework URI. Everything downstream of here wants a real path:
//
//   * DepotCopy reads the data directory with File, gigabytes of it;
//   * the catalog is repointed at <files>/aa, a symlink to the depot's
//     StreamingAssets/aa, and the engine open()s bundles through it from
//     native code that has never heard of a content provider;
//   * retargetContent rewrites all ~2000 bundles IN PLACE, by handing
//     absolute paths to bundle-surgery, which is a .NET process;
//   * PlayerImage.depotData and both build stamps walk the tree with File.
//
// So the picker is UI and nothing more: the tree URI it returns is resolved to
// a path, and the path is what is kept. That works because the app targets SDK
// 28 -- forced by SELinux, so that the fetched clang may exec at all (see
// tools/depot-to-apk/build.sh) -- and an app targeting below 29 is given the
// legacy storage view, which is plain file access to the whole volume once
// READ_EXTERNAL_STORAGE is granted. The two constraints happen to agree.
//
// Downloads deliberately do NOT go to a picked folder. DepotFetcher.dropUnwritten
// deletes zero-block files anywhere under the directory it is downloading into,
// which is right in a directory that only ever holds our download and very
// wrong in a folder of someone's own making.
//
// The chosen path is kept in a file rather than in preferences, for two
// reasons: the game runs in another process and cannot read our preferences,
// and BuildReset clears the launcher's preferences, which must not cost the
// user an eight gigabyte copy.

package dev.silksong.launcher

import android.content.Context
import android.content.Intent
import android.net.Uri
import android.os.Environment
import android.provider.DocumentsContract
import java.io.File
import dev.silksong.launcher.profiles.ProfileBuildPaths
import dev.silksong.launcher.profiles.ContentLayout
import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.GameProfiles

object DepotLocation {

    /**
     * Left in a picked folder by versions that used the folder in place, to
     * say that it belonged to the game. Removed when the folder is forgotten.
     */
    private const val MARKER = "SILKSONG-DO-NOT-DELETE.txt"

    /**
     * The only authority whose tree URIs map to a path.
     *
     * A USB stick or a network share arrives through some other provider, and
     * for those there is no path to resolve and nothing this can do.
     */
    private const val EXTERNAL_STORAGE = "com.android.externalstorage.documents"

    /** What legacy file access is granted by. Both, so the retarget can write. */
    val PERMISSIONS = arrayOf(
        android.Manifest.permission.READ_EXTERNAL_STORAGE,
        android.Manifest.permission.WRITE_EXTERNAL_STORAGE,
    )

    fun hasPermission(context: Context): Boolean = PERMISSIONS.all {
        context.checkSelfPermission(it) == android.content.pm.PackageManager.PERMISSION_GRANTED
    }

    // ── where to look ──────────────────────────────────────────────────────

    /**
     * Everywhere the game's files might be, best first.
     *
     * The picked folder leads, and the app's own external directories follow
     * unchanged -- one per volume, which is what makes a copy onto an SD card
     * work. An install that predates any of this has no pointer file, so the
     * list is exactly what it always was and nothing about it is rebuilt.
     */
    fun candidates(context: Context, paths: ProfileBuildPaths): List<File> =
        (listOfNotNull(picked(paths)) + appDirs(context, paths.profile) +
            legacyAppDirs(context, paths.profile)).distinctBy { it.absolutePath }

    /**
     * Every directory of the app's own that may hold a copy of [profile]'s game:
     * its depot directory on each volume, and Silksong's single-game depot
     * from before profiles. What a reset that removes the game's files deletes,
     * and what is never copied again because it already is the app's.
     */
    fun ownedDirs(context: Context, profile: GameProfile): List<File> =
        (appDirs(context, profile) + legacyAppDirs(context, profile)).distinctBy { it.absolutePath }

    private fun legacyAppDirs(context: Context, profile: GameProfile): List<File> =
        if (profile.id == "silksong") {
            context.getExternalFilesDirs(null).filterNotNull().map { File(it, "depot") }
        } else {
            emptyList()
        }

    fun appDirs(context: Context, profile: GameProfile): List<File> {
        require(GameProfiles.find(profile.id) == profile) {
            "Depot paths require an exact registered profile: ${profile.id}"
        }
        return context.getExternalFilesDirs(null).filterNotNull().map {
            File(it, "profiles/${profile.id}/depot")
        }
    }

    /**
     * The depot to use, or the primary app directory when there is none.
     *
     * Whichever candidate actually holds the game wins, so a picked folder
     * that has been emptied falls back to the app's own directory rather than
     * taking the whole app down with it.
     *
     * Another platform's build does not count as holding the game: it has the
     * same data directory and cannot be built from, so passing over it lets a
     * working Linux copy elsewhere be found instead of being shadowed by the
     * Windows one that happens to be listed first.
     */
    fun resolve(context: Context, paths: ProfileBuildPaths): File? =
        candidates(context, paths).firstOrNull { usable(paths.profile, it) }
            ?: appDirs(context, paths.profile).firstOrNull()

    /**
     * Where a Steam download is written. Always ours, never the user's.
     *
     * See the header: the resume path deletes files it did not write, which is
     * only ever safe inside a directory that holds nothing else.
     */
    fun downloadTarget(paths: ProfileBuildPaths): File = paths.downloadDepot

    /** True when the game's files are somewhere this app can reach them. */
    fun present(context: Context, paths: ProfileBuildPaths): Boolean =
        candidates(context, paths).any { usable(paths.profile, it) }

    /**
     * A folder holding a copy of the game this port can actually be built from.
     *
     * Not one that a download, a copy or a GOG unpack is still filling: each
     * has the game's data directory long before it has all of the game.
     */
    fun usable(profile: GameProfile, dir: File): Boolean {
        if (DepotFetcher.isInterrupted(dir) || DepotCopy.isUnfinished(dir) ||
            GogInstaller.isUnfinished(dir)) return false
        val data = PlayerImage.depotData(dir) ?: return false
        return data.name == profile.dataDirectoryName &&
            profile.executableNames.any { File(data.parentFile, it).isFile } &&
            PlayerImage.foreignBuild(dir) == null
    }

    /** Whether [dir] is in one of [profile]'s own depot directories, and so already the app's. */
    fun isAppOwned(context: Context, profile: GameProfile, dir: File): Boolean {
        val path = canonical(dir)
        return ownedDirs(context, profile).any {
            val root = canonical(it)
            path == root || path.startsWith("$root/")
        }
    }

    /**
     * [profile]'s depot directory on the same volume as [dir]: where a game in
     * [dir] is copied to.
     *
     * The same volume, so that a game on a memory card stays on the card
     * rather than needing room on internal storage. The primary directory
     * otherwise.
     */
    fun copyTarget(context: Context, profile: GameProfile, dir: File): File? {
        val path = canonical(dir)
        val dirs = appDirs(context, profile)
        return dirs.firstOrNull { path.startsWith(canonical(it).substringBefore("/Android/data/") + "/") }
            ?: dirs.firstOrNull()
    }

    private fun canonical(f: File): String = runCatching { f.canonicalPath }.getOrDefault(f.absolutePath)

    // ── the pointer ────────────────────────────────────────────────────────

    /** The folder the user picked for this profile, if they have picked one. */
    fun picked(paths: ProfileBuildPaths): File? {
        val f = paths.profilePaths.sourcePointer.takeIf { it.isFile } ?: return null
        val path = runCatching { f.readText().trim() }.getOrNull().orEmpty()
        return path.takeIf { it.isNotEmpty() }?.let(::File)?.absoluteFile
    }

    /**
     * Remembers a picked folder, for this process and for the game's.
     *
     * Written whole and atomically: a half-written path is a path to nowhere,
     * and the game process reads this without any way to ask again.
     */
    fun remember(paths: ProfileBuildPaths, dir: File) {
        writePointer(paths.profilePaths.sourcePointer, dir)
    }

    private fun writePointer(out: File, dir: File) {
        out.parentFile?.mkdirs()
        val tmp = File(out.parentFile, "${out.name}.part")
        try {
            tmp.writeText(dir.absolutePath)
            if (!tmp.renameTo(out)) {
                tmp.delete()
                throw java.io.IOException("rename to $out")
            }
            LauncherLog.log("depot folder: $dir")
        } catch (t: Throwable) {
            LauncherLog.log("could not record the depot folder", t)
        }
    }

    /**
     * Forgets where the game is, without touching the game.
     *
     * Both pointers, because they are one fact written twice: a depot path
     * this process resolves from, and the content path the game's process
     * repairs its link from. Leaving the second would have the game linking
     * into a folder the launcher no longer knows about.
     *
     * Only ever the app's memory of the folder, and the note an older version
     * left in it, which stops being true here. The folder and whatever is in
     * it are the user's own and are not this function's business -- and a
     * depot in the app's own directory is not affected at all, since that one
     * is found by looking rather than by being remembered.
     */
    fun forget(paths: ProfileBuildPaths) {
        picked(paths)?.let { File(it, MARKER).delete() }
        paths.profilePaths.sourcePointer.delete()
        paths.contentPointer.delete()
    }

    /**
     * Points the game's process at the content tree, and links it here.
     *
     * Both together, because they are the same fact written twice: the link is
     * what the catalog resolves through, and the pointer is how the game's own
     * process rebuilds that link if it ever has to. Called before every launch
     * as well as at the end of a build, so that moving the game to a different
     * folder does not need a rebuild to take effect.
     */
    fun relink(paths: ProfileBuildPaths, depot: File) {
        if (paths.profile.contentLayout != ContentLayout.ADDRESSABLES) return
        PlayerImage.linkContent(paths, depot)
        val content = contentDir(paths.profile, depot) ?: return
        val out = paths.contentPointer
        try {
            if (out.isFile && out.readText().trim() == content.absolutePath) return
            out.parentFile?.mkdirs()
            val tmp = File(out.parentFile, "${out.name}.part")
            tmp.writeText(content.absolutePath)
            if (!tmp.renameTo(out)) {
                tmp.delete()
                throw java.io.IOException("rename to $out")
            }
            LauncherLog.log("content for ${paths.profile.id}: $content")
        } catch (t: Throwable) {
            LauncherLog.log("could not record the content path for ${paths.profile.id}", t)
        }
    }

    // ── picking one ────────────────────────────────────────────────────────

    /**
     * The system folder picker, opened somewhere useful.
     *
     * Without a starting point it opens at the volume root, which is one of
     * the few places Android refuses to grant -- so the first thing the user
     * sees is "Can't use this folder" in red, on a screen they were sent to by
     * a button that promised to work. Documents is a real folder, is not on
     * the refused list (the root, Download, and other apps' data are), and is
     * a plausible place to have put eight gigabytes. It is only where the
     * picker starts; anywhere reachable from there is still pickable.
     */
    fun pickIntent(): Intent =
        Intent(Intent.ACTION_OPEN_DOCUMENT_TREE).apply {
            addFlags(
                Intent.FLAG_GRANT_READ_URI_PERMISSION or
                    Intent.FLAG_GRANT_WRITE_URI_PERMISSION or
                    Intent.FLAG_GRANT_PERSISTABLE_URI_PERMISSION,
            )
            putExtra(
                DocumentsContract.EXTRA_INITIAL_URI,
                DocumentsContract.buildDocumentUri(EXTERNAL_STORAGE, "primary:Documents"),
            )
        }

    /**
     * The real path behind a tree URI, or null when there is not one.
     *
     * A document id is "<volume>:<path below it>". "primary" is the emulated
     * internal volume; anything else is a volume UUID, which is mounted under
     * /storage by that name. Nothing is verified here -- the caller is better
     * placed to say why a folder is not usable than a null would be.
     */
    fun pathFor(uri: Uri): File? {
        if (uri.authority != EXTERNAL_STORAGE) return null
        val id = runCatching { DocumentsContract.getTreeDocumentId(uri) }.getOrNull() ?: return null
        val colon = id.indexOf(':')
        val volume = if (colon < 0) id else id.substring(0, colon)
        val relative = if (colon < 0) "" else id.substring(colon + 1)
        val root = when {
            volume.equals("primary", ignoreCase = true) ->
                Environment.getExternalStorageDirectory() ?: return null
            // The provider's own name for the Documents folder.
            volume.equals("home", ignoreCase = true) ->
                File(Environment.getExternalStorageDirectory() ?: return null, "Documents")
            else -> File("/storage/$volume")
        }
        return if (relative.isEmpty()) root else File(root, relative)
    }

    /**
     * Why a folder cannot be used, or null when it can.
     *
     * Only ever about reading it: the game's files are copied out of the
     * folder (DepotCopy) and the folder itself is never written to, so a
     * memory card an app may read and not write is as good as anywhere else.
     */
    fun problemWith(profile: GameProfile, dir: File): String? {
        if (!dir.isDirectory) {
            return "that folder cannot be read. If it is on a memory card or a USB stick, " +
                "try a folder in internal storage instead."
        }
        PlayerImage.wrongBuildProblem(dir)?.let {
            return "$it.\n\nIn Steam, install ${profile.displayName} for Linux, or download depot " +
                "${profile.steamDepotId} and choose that folder instead."
        }
        val data = PlayerImage.depotData(dir)
        if (data == null || data.name != profile.dataDirectoryName ||
            profile.executableNames.none { File(data.parentFile, it).isFile }) {
            return "no game files in there: ${PlayerImage.depotProblem(dir)}.\n\n" +
                "What has to be in the folder is \"${profile.dataDirectoryName}\" and " +
                "everything beside it, from the game's Linux files."
        }
        // The data directory is copied into the app whole. With the game's
        // files loose in the chosen folder, that folder IS the data directory:
        // fine when it is a folder of their own, and not when it is Documents,
        // which would be copied into the app with everything else in it.
        if (data == dir && isTopLevel(dir)) {
            return "the game's files are loose in that folder rather than in a folder of their " +
                "own, and the app copies the game's whole folder into itself.\n\n" +
                "Put them in a folder of their own first, for example " +
                "${File(dir, profile.dataDirectoryName.removeSuffix("_Data"))}, and choose that."
        }
        return null
    }

    /** A volume's root, or a folder directly in it such as Documents. */
    private fun isTopLevel(dir: File): Boolean {
        val path = canonical(dir)
        val primary = Environment.getExternalStorageDirectory()?.let(::canonical)
        val below = when {
            primary != null && path == primary -> ""
            primary != null && path.startsWith("$primary/") -> path.removePrefix("$primary/")
            path.startsWith("/storage/") -> path.removePrefix("/storage/").substringAfter('/', "")
            else -> return false
        }
        return !below.contains('/')
    }

    private fun contentDir(profile: GameProfile, depot: File): File? =
        PlayerImage.depotData(depot)
            ?.let { PlayerImage.addressablesContainer(profile, it) }
            ?.takeIf { it.isDirectory }

    /**
     * Whether a build rewrites this layout's content inside the depot. It is
     * always the app's own copy that is rewritten (see DepotCopy), never a
     * folder the user picked.
     */
    fun requiresWritableContent(profile: GameProfile): Boolean =
        profile.contentLayout == ContentLayout.ADDRESSABLES
}
