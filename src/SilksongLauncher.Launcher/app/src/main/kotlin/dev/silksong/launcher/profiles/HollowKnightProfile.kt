package dev.silksong.launcher.profiles

internal val HollowKnightProfile = GameProfile(
    id = "hollow-knight",
    runtimeStorageKey = "hk",
    displayName = "Hollow Knight",
    steamAppId = 367520,
    steamDepotId = 367523,
    gogProductId = "1308320804",
    gogInstallerGb = 1.2,
    gameFilesGb = 5.5,
    // The saves lie beside this app's own files, so only the names of the game count: the four slots, the
    // copy it writes of each per game version, and what all slots share. Steam's own rule is every *.dat.
    saves = SaveLayout(
        folder = "",
        synced = Regex("""user[1-4](_[0-9]+(\.[0-9]+)*)?\.dat|shared\.dat"""),
        steamFolder = "%WinAppDataLocalLow%Team Cherry/Hollow Knight/",
        steamAccountFolder = false,
        steamMaximumFiles = 16,
    ),
    unityVersion = "6000.0.61f1",
    currentGameVersion = "1.5.12620",
    backwardCompatibilityVersions = setOf("1.5.12612"),
    acceptedPlatforms = setOf("LinuxPlayer"),
    dataDirectoryName = "hollow_knight_Data",
    executableNames = setOf("hollow_knight.x86_64"),
    contentLayout = ContentLayout.CLASSIC_PLAYER,
    patchSet = "hollow-knight-patches",
)
