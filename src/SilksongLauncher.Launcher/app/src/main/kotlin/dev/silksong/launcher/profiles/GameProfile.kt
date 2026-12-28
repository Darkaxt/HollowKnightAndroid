package dev.silksong.launcher.profiles

enum class ContentLayout {
    ADDRESSABLES,
    CLASSIC_PLAYER,
}

/** Where a game keeps its saves, here and on Steam, and which files count. GOG calls the same folder "saves". */
data class SaveLayout(
    /** Below the app's files folder; empty for that folder itself. */
    val folder: String,
    /** The files that are synced. Everything else in the folder is left alone, here and in the cloud. */
    val synced: Regex,
    val steamFolder: String,
    /** Whether the saves are one folder deeper, in one named after the Steam account. */
    val steamAccountFolder: Boolean,
    /** How many files Steam keeps for the game. */
    val steamMaximumFiles: Int,
)

data class GameProfile(
    val id: String,
    val runtimeStorageKey: String,
    val displayName: String,
    val steamAppId: Int,
    val steamDepotId: Int,
    /** The game on GOG, whose Linux installer holds the same files as the Steam depot. */
    val gogProductId: String,
    /** About how big GOG's installer and the unpacked game are, for the setup screen's texts. */
    val gogInstallerGb: Double,
    val gameFilesGb: Double,
    val saves: SaveLayout,
    val unityVersion: String,
    val currentGameVersion: String,
    val backwardCompatibilityVersions: Set<String> = emptySet(),
    val acceptedPlatforms: Set<String>,
    val dataDirectoryName: String,
    val executableNames: Set<String>,
    val contentLayout: ContentLayout,
    val patchSet: String,
    val addressablesRoot: String? = null,
)
