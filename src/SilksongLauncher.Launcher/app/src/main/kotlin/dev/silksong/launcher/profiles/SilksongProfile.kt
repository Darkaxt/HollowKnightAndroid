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
    // A folder of the game's own, whose set of files has grown with its updates (backups, restore
    // points, shared.dat), so all of it counts except hidden files and half-written ones.
    saves = SaveLayout(
        folder = "default",
        synced = Regex("""[^.].*(?<!\.new)(?<!\.part)"""),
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
