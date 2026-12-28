package dev.silksong.launcher.profiles

internal val SilksongProfile = GameProfile(
    id = "silksong",
    runtimeStorageKey = "ss",
    displayName = "Hollow Knight: Silksong",
    steamAppId = 1030300,
    steamDepotId = 1030303,
    gogProductId = "1558393671",
    gogInstallerGb = 3.0,
    gameFilesGb = 9.0,
    // The four slots, the copy the game writes of each per game version, its restore points, and what all
    // slots share: every *.dat, as Steam's own rule has it, but for our extra slots and files of others.
    saves = SaveLayout(
        folder = "default",
        synced = Regex("""user[1-4](_[0-9]+(\.[0-9]+)*)?\.dat|shared\.dat|Restore_Points[1-4]/(NODEL)?restoreData[0-9]+\.dat"""),
        steamFolder = "%WinAppDataLocalLow%Team Cherry/Hollow Knight Silksong/",
        steamAccountFolder = true,
        steamMaximumFiles = 256,
    ),
    unityVersion = "6000.0.52f1",
    currentGameVersion = "1.0.29980",
    acceptedPlatforms = setOf("LinuxPlayer"),
    dataDirectoryName = "Hollow Knight Silksong_Data",
    executableNames = setOf(
        "Hollow Knight Silksong",
        "Hollow Knight Silksong.x86_64",
    ),
    contentLayout = ContentLayout.ADDRESSABLES,
    patchSet = "silksong-patches",
    addressablesRoot = "StreamingAssets/aa/StandaloneLinux64",
)
