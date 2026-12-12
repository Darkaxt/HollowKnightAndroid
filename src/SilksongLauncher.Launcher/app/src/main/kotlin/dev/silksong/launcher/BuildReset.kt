// BuildReset — throw away the ported game, keep everything expensive.
//
// A port can end up wrong in ways nothing detects: a build interrupted at the
// wrong moment, a patch that changed under a stamp, an engine that loads and
// then misbehaves. The answer was to uninstall the app, which also threw away
// the depot -- around 8 GB fetched from Steam -- and the player's saves. That
// is a bad trade for "try building it again".
//
// So this deletes what the build PRODUCED and nothing that was DOWNLOADED:
//
//   gone    build/          the on-device build: generated C++, objects,
//                           libil2cpp.so, the player image, and the stamps
//                           that say those are current
//           pkg/            the packaged player the engine actually loads
//           aa              the symlink to the content tree, remade every run
//           staging/        transient, and only ever holds a partial copy
//           depot-staging/
//           the game's settings   volumes, language, brightness, resolution,
//                           frame cap -- and the marker that says the
//                           first-run resolution has been decided
//           the launcher's settings
//
//   kept    depot/          the game, ~8 GB -- unless asked for, below
//           the game's files wherever the user put them, untouched
//           source.pointer  the selected profile's path to those game files
//           unity/          Unity's Android player module, ~640 MB
//           unity-dex/      shared dex output for that player module
//           toolchain/      clang and .NET, several hundred MB
//           default/        THE SAVES
//           the Steam sign-in
//
// The kept list is the point. Everything in it is either expensive to fetch
// again or impossible to replace, and none of it is what a bad port is made
// of -- the depot is verified against Steam's manifest, and the toolchain
// against a marker written only after a real compile and link succeeded.
//
// The game itself goes only when the user ticks the box for it, which is how
// a new version of Silksong gets in: every depot directory the app holds is
// deleted, a folder the user picked is forgotten (but never touched), and the
// porting screen asks for the game again. See removeGameFiles.
//
// The sign-in is kept for the same reason: it is a QR scan on a phone, it has
// nothing to do with how the game was built, and losing it is a worse
// interruption than the one being fixed. It also lives in its own file, is
// encrypted with a key from the Android Keystore, and is the only thing here
// that cannot be reconstructed from what is on disk.
//
// Anything not named here is left alone. Directories from older layouts of
// this app are still on some devices, and deleting a directory because it is
// unfamiliar is how a feature meant to save a download costs one.

package dev.silksong.launcher

import android.content.Context
import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.ProfileBuildPaths
import dev.silksong.launcher.profiles.ProfileSettingsStore
import dev.silksong.launcher.build.GenerationPublisher
import dev.silksong.launcher.build.UnityToolchainRegistry
import java.io.File

object BuildReset {

    /**
     * Deletes the build, and the game's files too when [removeGameFiles].
     * Returns roughly how many bytes it freed.
     *
     * Slow -- the build is gigabytes across thousands of small files -- so
     * this must not be called on the main thread.
     */
    fun clear(context: Context, paths: ProfileBuildPaths, removeGameFiles: Boolean = false): Long {
        // Invalidate first so an interrupted reset can never leave a package
        // that the launcher still accepts as complete.
        BuildInstallation.invalidate(paths.packageDir)
        var freed = clearGenerated(paths)

        if (removeGameFiles) {
            // A folder the user picked is forgotten, never deleted: whatever is
            // still in it is theirs. The copies in the app's own directories
            // are the app's, and are what is in the way of a new version.
            DepotLocation.forget(paths)
            if (paths.profile.id == GogInstaller.PROFILE_ID) {
                GogInstaller.forgetChoice(context)
                GogFetcher.clear(context)
            }
            freed += removeGameFiles(context, paths.profile)
        }

        clearPreferences(context, paths)

        LauncherLog.log(
            "clear: ${paths.profile.id} freed ${freed / 1024 / 1024} MB; " +
                "the game will be built again" +
                if (removeGameFiles) " from new game files" else "",
        )
        return freed
    }

    /**
     * Deletes every copy of [profile]'s game in the app's own depot
     * directories, on every volume.
     *
     * Every volume, because [DepotLocation.resolve] takes the first usable copy
     * it finds: leaving one behind on a memory card would quietly bring the old
     * game back. The rest of each external files dir -- the saves above all --
     * is not touched, and neither is another profile's game.
     */
    internal fun removeGameFiles(context: Context, profile: GameProfile): Long {
        var freed = 0L
        for (dir in DepotLocation.ownedDirs(context, profile)) freed += remove(dir)
        return freed
    }

    /**
     * Forgets every step that was built from the game's own files, and only
     * those, for when new ones arrive.
     *
     * The steps that read the depot are skipped when THEIR inputs have not
     * changed, and the conversion's inputs are taken to be our own assemblies
     * and the mods: the depot was assumed fixed. A new copy of the game -- most
     * likely a new version -- would otherwise be built with the previous one's
     * converted code. That code is deleted rather than merely marked stale: it
     * will be regenerated, and until then it is 1.4 GB in the way of a copy of
     * the game. Native objects are left alone: they are keyed by content, so
     * whatever did not change is still reused.
     */
    fun clearGameDerived(root: File) {
        Il2cppConverter.dropSources(root)
        PackageCompiler.invalidate(root)
        PlayerImage.invalidateImage(root)
        PlayerImage.invalidateContent(root)
    }

    /**
     * Deletes what a finished build leaves behind and no later build reads,
     * and returns how much that freed.
     *
     * The generated C++ first (see [Il2cppConverter.dropSources]), and once
     * that is gone the next build converts again, which regenerates the rest of
     * this list too -- so none of it is a cache any more:
     *
     *   asm/            the assemblies staged for the conversion
     *   data/           the conversion's metadata, copied into the image
     *   image/          the player image, packed into pkg/data.apk
     *   libil2cpp.so    relinked by every build, and installed in pkg/
     *
     * Kept: obj/, the compile cache that makes a rebuild minutes rather than
     * twenty, and the stamps and records beside it.
     */
    fun clearIntermediates(root: File): Long {
        var freed = Il2cppConverter.dropSources(root)
        for (name in listOf("asm", "data", "image", "libil2cpp.so")) freed += remove(File(root, name))
        return freed
    }
    /**
     * Removes only generated state owned by one profile.
     *
     * The source pointer and downloaded depot are deliberately excluded. A
     * reset rebuilds the selected game from the same validated source; it must
     * not affect another profile or force the user to find the depot again.
     * Shared Unity/toolchain state is outside [ProfileBuildPaths] and is also
     * retained.
     */
    fun clearGenerated(paths: ProfileBuildPaths): Long {
        val publisher = GenerationPublisher(paths.profilePaths)
        val generated = listOf(
            paths.buildRoot,
            paths.installStaging,
            paths.depotStaging,
            paths.packageDir,
            paths.contentLink,
        )
        return publisher.clearStaged() + publisher.clearPublished() + generated.sumOf(::remove)
    }

    /**
     * Deletes the porting tools and the compile cache, to give the space back
     * between ports. The game that was built from them is left alone and still
     * plays: nothing it runs from lives in any of these.
     *
     *   gone    toolchains/<hash>/  each registered Unity engine's IL2CPP,
     *                           Android module and Input System, ~1 GB each
     *           toolchain/      clang, lld and the NDK sysroot
     *           build/obj/      the selected game's compiled objects, which
     *                           make a rebuild minutes rather than twenty
     *
     * The next port fetches the tools again (each fetcher's isPresent goes
     * false) and compiles everything from cold; build-il2cpp.sh recreates obj/
     * and its hash manifest on its own. Engines are content-addressed, so there
     * is no stamp to keep: the next port fetches the one its game needs.
     *
     * One thing does depend on the engine after a build: [UnityDex.repair]
     * redexes the player classes from the module's jar. Without the module it
     * reports that it cannot, and a re-port fetches it again.
     */
    fun clearCache(context: Context, paths: ProfileBuildPaths): Long {
        var freed = 0L
        for (root in engineRoots(context)) freed += remove(root)
        freed += remove(Toolchain.rootFor(context))
        freed += remove(File(paths.buildRoot, "obj"))
        LauncherLog.log("clear cache: freed ${freed / 1024 / 1024} MB; the next port fetches the tools again")
        return freed
    }

    /** True when [clearCache] would find something to delete. */
    fun hasCache(context: Context, paths: ProfileBuildPaths): Boolean {
        if (engineRoots(context).any { it.list().orEmpty().isNotEmpty() }) return true
        // Not the directory itself: the exec probe recreates toolchain/probe
        // on every launch, and a few KB is nothing to offer to clear.
        if (File(Toolchain.rootFor(context), "usr").exists()) return true
        return File(paths.buildRoot, "obj").exists()
    }

    /** Every registered engine's content-addressed root. */
    private fun engineRoots(context: Context): List<File> =
        UnityToolchainRegistry.registeredVersions.map {
            UnityToolchainRegistry.rootFor(context.filesDir, UnityToolchainRegistry.resolve(it))
        }.distinctBy { it.absolutePath }

    /**
     * Resets the game's settings and the launcher's, but not the sign-in.
     *
     * Through the SharedPreferences API rather than by deleting the files, and
     * that is not a stylistic choice. Android keeps a crash-recovery journal
     * beside each preferences file, "<name>.xml.bak", and restores it over the
     * real one on the next load -- so a file deleted behind the API's back can
     * simply come back, with the values that were being reset. (Learned the
     * hard way: a copy made as a "backup" was restored over the edit it was
     * meant to protect.) The API also updates the in-memory copy, so nothing
     * writes the old values out again at process exit.
     *
     * The game's file is Unity's PlayerPrefs, which it names after the package.
     * It holds volumes, language, brightness, the video settings and the marker
     * that says the first-run resolution has been chosen -- so clearing it is
     * what makes a re-port feel like a first one. It does NOT hold saves; those
     * are files under the external files dir and are not touched by any of this.
     */
    private fun clearPreferences(context: Context, paths: ProfileBuildPaths) {
        // Unity's own naming. Matches the file seen on device:
        // shared_prefs/<package>.v2.playerprefs.xml
        clear(context, "${context.packageName}.v2.playerprefs", "the game's settings")
        clear(
            context,
            ProfileSettingsStore.preferenceName(paths.profile),
            "${paths.profile.displayName} launcher settings",
        )
    }

    private fun clear(context: Context, name: String, what: String) {
        try {
            val prefs = context.applicationContext
                .getSharedPreferences(name, Context.MODE_PRIVATE)
            // commit, not apply: this is followed by starting the port, and an
            // asynchronous write racing a process restart is how a reset that
            // reported success comes back.
            val ok = prefs.edit().clear().commit()
            LauncherLog.log("clear: ${if (ok) "reset" else "could not reset"} $what")
        } catch (t: Throwable) {
            LauncherLog.log("clear: could not reset $what: ${t.message}")
        }
    }

    /** True once there is something worth clearing. */
    fun hasBuild(paths: ProfileBuildPaths): Boolean =
        paths.profilePaths.currentPointer.isFile || paths.profilePaths.generations.isDirectory ||
            File(paths.packageDir, ".built").isFile || paths.buildRoot.isDirectory

    /** Deletes [target] without following links, and says what it freed. */
    internal fun remove(target: File): Long {
        val tally = Tally()
        deleteTree(target, tally)
        if (tally.bytes > 0 || tally.failures > 0) {
            LauncherLog.log(
                "clear: ${if (tally.failures == 0) "removed" else "could not fully remove"} " +
                    "${target.name} (${tally.bytes / 1024 / 1024} MB" +
                    if (tally.failures > 0) ", ${tally.failures} left behind)" else ")",
            )
        }
        return tally.bytes
    }

    /** Carried down the walk, so nothing is accumulated in shared state. */
    private class Tally {
        var bytes = 0L
        var failures = 0
    }

    /**
     * Deletes a tree WITHOUT ever following a symbolic link.
     *
     * File.deleteRecursively cannot be used here, and the reason is not
     * theoretical. filesDir/aa is a link to the depot's StreamingAssets/aa
     * (PlayerImage.linkContent), and a walker that lists a linked directory
     * gets the TARGET's children -- so deleting the link recursively deletes
     * several gigabytes of the game this is trying not to touch. Older builds
     * have the same shape inside build/, where usr and sysroot were links into
     * the toolchain on devices whose filesystem allowed it.
     *
     * So every entry is lstat'ed, and a link is unlinked rather than entered.
     */
    private fun deleteTree(target: File, tally: Tally) {
        val kind = kindOf(target) ?: return   // already gone

        when (kind) {
            // Unlink. Whatever it pointed at is left exactly as it was.
            Kind.Link -> if (!target.delete()) tally.failures++

            Kind.Directory -> {
                val children = target.listFiles()
                if (children != null) for (child in children) deleteTree(child, tally)
                if (!target.delete()) tally.failures++
            }

            Kind.File -> {
                val size = target.length()
                if (target.delete()) tally.bytes += size else tally.failures++
            }
        }
    }

    private enum class Kind { File, Directory, Link }

    /**
     * What this path is, without resolving it.
     *
     * lstat rather than File.isDirectory, because isDirectory answers for the
     * link's TARGET and so calls a link to a directory a directory. Null means
     * the path does not exist.
     */
    private fun kindOf(f: File): Kind? =
        try {
            val mode = android.system.Os.lstat(f.absolutePath).st_mode
            when {
                android.system.OsConstants.S_ISLNK(mode) -> Kind.Link
                android.system.OsConstants.S_ISDIR(mode) -> Kind.Directory
                else -> Kind.File
            }
        } catch (e: android.system.ErrnoException) {
            null
        }
}
