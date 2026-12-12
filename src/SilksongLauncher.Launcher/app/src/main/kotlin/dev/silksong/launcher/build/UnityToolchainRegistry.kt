package dev.silksong.launcher.build

import dev.silksong.launcher.profiles.GameProfile
import dev.silksong.launcher.profiles.GameProfiles
import java.io.File
import java.nio.file.Path
import java.security.MessageDigest

object UnityToolchainRegistry {
    private const val IL2CPP_DLL = "Editor/Data/il2cpp/build/deploy/il2cpp.dll"
    private const val IL2CPP_CONFIG = "Editor/Data/il2cpp/libil2cpp/il2cpp-config.h"
    private const val MSCORLIB = "Editor/Data/MonoBleedingEdge/lib/mono/unityaot-linux/mscorlib.dll"

    private val descriptors = listOf(
        UnityToolchainDescriptor(
            unityVersion = "6000.0.52f1",
            editorUrl = "https://download.unity3d.com/download_unity/9e4086222921/" +
                "LinuxEditorInstaller/Unity-6000.0.52f1.tar.xz",
            editorSha256 = "9a51d8e666e7d917db90109da8b039deba2d824ddcded6c1dc21dc677386825b",
            androidModuleUrl = "https://download.unity3d.com/download_unity/9e4086222921/" +
                "MacEditorTargetInstaller/UnitySetup-Android-Support-for-Editor-6000.0.52f1.pkg",
            androidModuleSha256 = "cd631e77a43fb5889a7147ed5543400e5f85758ac6560b5b252ec0dd8f5ea407",
            editorArchiveBytes = 4_301_350_560L,
            androidModuleBytes = 673_854_911L,
            editorRequiredSha256 = mapOf(
                IL2CPP_DLL to "02d9d225cc8968fe39284dfbf2a9912796b3b0666d274294cfa6b90cf5e946bb",
                IL2CPP_CONFIG to "38d4d2855d372bb2a12de7dce3cde110d1ec9780232a6a298153bee96c352259",
                MSCORLIB to "488cadc98f9d6596ae954e6b9bbfbc72f6e1142ff9fa98de6cc9e8baf2034988",
            ),
        ),
        UnityToolchainDescriptor(
            unityVersion = "6000.0.61f1",
            editorUrl = "https://download.unity3d.com/download_unity/74a0adb02c31/" +
                "LinuxEditorInstaller/Unity-6000.0.61f1.tar.xz",
            editorSha256 = "cf6182370a5c8911bc750122ee033d01d43e8bcf9348a930ab97f40831eef171",
            androidModuleUrl = "https://download.unity3d.com/download_unity/74a0adb02c31/" +
                "MacEditorTargetInstaller/UnitySetup-Android-Support-for-Editor-6000.0.61f1.pkg",
            androidModuleSha256 = "af590a00ab049870c90b164ca86c1f245c01f2c22511f2a51148c566fa22afd5",
            editorArchiveBytes = 4_456_301_920L,
            androidModuleBytes = 675_183_137L,
            editorRequiredSha256 = mapOf(
                IL2CPP_DLL to "1dce82179954a6edbeb9c71cc20f05f2de3e22690c31078ee7acaa85aad0a1fe",
                IL2CPP_CONFIG to "50c73a112814ed24a9c36c067f5f0bc4fc906657bdb4d185335a15be28e2cd6d",
                MSCORLIB to "ac34797a4113d642776394e192cededc7de5b781761de8fac3725a75aa783e9b",
            ),
        ),
    )

    private val byVersion = descriptors.associateBy(UnityToolchainDescriptor::unityVersion).also {
        require(it.size == descriptors.size) { "Unity toolchain versions must be unique" }
        require(descriptors.map(UnityToolchainDescriptor::contentHash).toSet().size == descriptors.size) {
            "Unity toolchain descriptor hashes must be unique"
        }
    }

    fun resolve(profile: GameProfile): UnityToolchainDescriptor {
        require(GameProfiles.find(profile.id) == profile) {
            "Unity toolchains require an exact registered profile: ${profile.id}"
        }
        return resolve(profile.unityVersion)
    }

    fun resolve(unityVersion: String): UnityToolchainDescriptor =
        byVersion[unityVersion]
            ?: throw IllegalArgumentException("Unknown Unity toolchain version: $unityVersion")

    /** Every pinned, verified engine this app can build with. */
    val registeredVersions: List<String> get() = descriptors.map(UnityToolchainDescriptor::unityVersion)

    /** The registered descriptor a published generation was built with, by its content hash. */
    fun forContentHash(contentHash: String): UnityToolchainDescriptor? =
        descriptors.firstOrNull { it.contentHash == contentHash }

    /**
     * The game's Unity version -> the engine to build it with, for the games
     * that cannot simply have their own.
     *
     * 6000.0.50f1-uum-100966-branch1 is Silksong up to its 6000.0.61f1 update:
     * a private Unity build (an audio fix, UUM-100966) on none of Unity's
     * servers. Stock 6000.0.50f1 is no substitute: it has UUM-107650, an
     * Animator disabled and re-enabled from script writing only its default
     * pose, which leaves toll machines standing, gates shut and sand worms
     * frozen. 6000.0.52f1 is the first 6000.0 release with the fix and its
     * il2cpp.dll is byte-identical to 6000.0.50f1's.
     */
    internal val ENGINE_FOR_GAME = mapOf(
        "6000.0.50f1-uum-100966-branch1" to "6000.0.52f1",
    )

    /** A public release's version: 6000.0.61f1, without any branch suffix. */
    private val PUBLIC_VERSION = Regex("""^\d+\.\d+\.\d+[abfp]\d+""")

    /**
     * Which engine version builds a game made with Unity [gameVersion]: the one
     * [ENGINE_FOR_GAME] names, otherwise the public release of the game's own
     * version. Whether that engine is registered is [resolveForGame]'s question.
     */
    fun engineVersionFor(gameVersion: String): String =
        ENGINE_FOR_GAME[gameVersion] ?: PUBLIC_VERSION.find(gameVersion)?.value ?: gameVersion

    /**
     * The registered engine for [profile]'s game files, made with Unity
     * [gameVersion] (null when the files cannot be read yet: the profile's own
     * [GameProfile.unityVersion], its expected engine, is used).
     *
     * Only pinned, verified engines are ever used. A game made with any other
     * Unity version fails with [UnsupportedUnityVersionException] rather than
     * fetching an unpinned release.
     */
    fun resolveForGame(profile: GameProfile, gameVersion: String?): UnityToolchainDescriptor {
        require(GameProfiles.find(profile.id) == profile) {
            "Unity toolchains require an exact registered profile: ${profile.id}"
        }
        if (gameVersion == null) return resolve(profile)
        val engine = engineVersionFor(gameVersion)
        return byVersion[engine] ?: throw UnsupportedUnityVersionException(profile, gameVersion, engine)
    }

    /**
     * The Unity version in a serialized file's header (globalgamemanagers).
     *
     * The format version is the big-endian int at 8. From 22 the header grew
     * 64-bit sizes and the version string starts at 48; before that it starts
     * at 20. Either way it is NUL-terminated ASCII.
     */
    fun serializedFileVersion(header: ByteArray): String? {
        if (header.size < 12) return null
        val format = java.nio.ByteBuffer.wrap(header, 8, 4).order(java.nio.ByteOrder.BIG_ENDIAN).int
        val start = if (format >= 22) 48 else 20
        if (format !in 9..100 || header.size <= start) return null
        val end = (start until header.size).firstOrNull { header[it].toInt() == 0 } ?: return null
        return String(header, start, end - start, Charsets.US_ASCII)
            .takeIf { PUBLIC_VERSION.containsMatchIn(it) }
    }

    /** The Unity version [globalgamemanagers] was written by, or null when it cannot be read. */
    fun gameVersion(globalgamemanagers: File): String? = runCatching {
        globalgamemanagers.inputStream().use { input ->
            val header = ByteArray(128)
            var n = 0
            while (n < header.size) {
                val r = input.read(header, n, header.size - n)
                if (r <= 0) break
                n += r
            }
            serializedFileVersion(header.copyOf(n))
        }
    }.getOrNull()

    fun rootFor(filesDir: File, descriptor: UnityToolchainDescriptor): File {
        require(resolve(descriptor.unityVersion) == descriptor) {
            "Unity toolchain descriptor is not registered: ${descriptor.unityVersion}"
        }
        return File(File(filesDir, "toolchains"), descriptor.contentHash)
    }

    /**
     * Delete toolchain roots that no registered descriptor owns any more.
     *
     * Roots are content addressed, so an app update that moves a profile to
     * another engine (Silksong 6000.0.50f1 -> 6000.0.52f1) leaves the old one
     * behind, about 5 GB nobody can use. Registered roots are never touched.
     * Returns the bytes freed.
     */
    fun pruneUnregistered(filesDir: File): Long {
        val registered = descriptors.map(UnityToolchainDescriptor::contentHash).toSet()
        var freed = 0L
        for (child in File(filesDir, "toolchains").listFiles().orEmpty()) {
            if (child.name in registered) continue
            val bytes = child.walkBottomUp().filter(File::isFile).sumOf(File::length)
            if (child.deleteRecursively()) freed += bytes
        }
        return freed
    }

    /**
     * Verify one resumable download in its owning staging directory.
     * A mismatch evicts only that exact file; immutable neighboring toolchains are untouched.
     */
    fun verifyStagedComponent(stagingDir: File, relativePath: String, expectedSha256: String): Boolean {
        require(expectedSha256.matches(Regex("[0-9a-f]{64}"))) { "Invalid expected SHA-256" }
        val owner = stagingDir.toPath().toAbsolutePath().normalize()
        val candidate = contained(owner.resolve(relativePath), owner).toFile()
        if (!candidate.isFile) return false
        if (sha256(candidate) == expectedSha256) return true
        check(candidate.delete()) { "Could not delete invalid staged component: $candidate" }
        return false
    }

    fun sha256(file: File): String {
        val digest = MessageDigest.getInstance("SHA-256")
        file.inputStream().use { input ->
            val buffer = ByteArray(1 shl 16)
            while (true) {
                val read = input.read(buffer)
                if (read <= 0) break
                digest.update(buffer, 0, read)
            }
        }
        return digest.digest().joinToString("") { "%02x".format(it) }
    }

    private fun contained(candidate: Path, owner: Path): Path {
        val normalized = candidate.toAbsolutePath().normalize()
        require(normalized.startsWith(owner)) { "Staged component escapes its owner: $candidate" }
        return normalized
    }
}

/**
 * The game's files were made with a Unity version no registered (pinned and
 * verified) engine builds. An IOException, so the porting screen shows it as
 * the reason the port stopped.
 */
class UnsupportedUnityVersionException(
    profile: GameProfile,
    val gameVersion: String,
    val engineVersion: String,
) : java.io.IOException(
    "These ${profile.displayName} files were made with Unity $gameVersion, which needs the " +
        "Unity $engineVersion engine. This version of Dual Souls can only build with the engines " +
        "it has verified (${UnityToolchainRegistry.registeredVersions.joinToString()}). " +
        "Update Dual Souls, or supply game files of a supported version.",
)
