using System;
using System.IO;
using Xunit;

namespace SharedPatches.Tests;

public sealed class HollowKnightModsSourceContractTests
{
    [Fact]
    public void SaveStatesUseBoundedSidecarsAndGameOwnedManagedSaveLoad()
    {
        string source = Source("HollowKnightGameplayFeatures.cs");

        Assert.Contains("MaximumStateBytes = 4 * 1024 * 1024", source, StringComparison.Ordinal);
        Assert.Contains("game.SaveLevelState()", source, StringComparison.Ordinal);
        Assert.Contains("new SaveGameData(game.playerData, game.sceneData)", source, StringComparison.Ordinal);
        Assert.Contains("SetLoadedGameData", source, StringComparison.Ordinal);
        Assert.Contains("game.BeginSceneTransition", source, StringComparison.Ordinal);
        Assert.Contains("slot < 1 || slot > 5", source, StringComparison.Ordinal);
        Assert.DoesNotContain("ClearSaveFile", source, StringComparison.Ordinal);
        Assert.DoesNotContain("game.SaveGame(", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Marshal.", source, StringComparison.Ordinal);
        Assert.DoesNotContain("IntPtr", source, StringComparison.Ordinal);
        Assert.DoesNotContain("HKTW_", source, StringComparison.Ordinal);
    }

    [Fact]
    public void SaveStatesAreProfileScopedAndRebaseLiveModOwnership()
    {
        string features = Source("HollowKnightGameplayFeatures.cs");
        string api = Source("HollowKnightGameTweakApi.cs");

        Assert.Contains("public int profileId;", features, StringComparison.Ordinal);
        Assert.Contains("ProfileStateDirectory", features, StringComparison.Ordinal);
        Assert.Contains("\"profile-\" + profileId", features, StringComparison.Ordinal);
        Assert.Contains("envelope.profileId != currentProfileId", features, StringComparison.Ordinal);
        Assert.Contains("int currentProfileId = game.profileID;", features, StringComparison.Ordinal);
        Assert.Contains("(savedProfileId != currentProfileId && savedProfileId != 0)", features, StringComparison.Ordinal);
        Assert.DoesNotContain("game.playerData.profileID", features, StringComparison.Ordinal);
        Assert.Contains("new object[] { envelope.save, currentProfileId }", features, StringComparison.Ordinal);
        Assert.Contains("stateTransferPreparation?.Invoke()", features, StringComparison.Ordinal);
        Assert.Contains("SetStateTransferPreparation(PrepareForStateTransfer)", api, StringComparison.Ordinal);
        Assert.Contains("void EnsureStateTransferPreparation()", api, StringComparison.Ordinal);
        Assert.Contains("EnsureStateTransferPreparation();\n            HollowKnightGameplayFeatures.SaveState", api, StringComparison.Ordinal);
        Assert.Contains("_stateLoadOperation.Begin(operationToken", api, StringComparison.Ordinal);
        Assert.Contains("HollowKnightGameplayFeatures.LoadState(", api, StringComparison.Ordinal);
        Assert.Contains("_stateLoadOperation.Complete(", api, StringComparison.Ordinal);
        Assert.Contains("_stateLoadOperation.Poll(", api, StringComparison.Ordinal);
        Assert.Contains("_stateLoadOperation.Cancel(", api, StringComparison.Ordinal);
        Assert.Contains("\"load_from_slot\"", api, StringComparison.Ordinal);
        Assert.Contains("if (enabled) EnsureStateTransferPreparation();", api, StringComparison.Ordinal);
        Assert.Contains("RestoreDamageOwner()", api, StringComparison.Ordinal);
        Assert.Contains("RestoreNailOwner()", api, StringComparison.Ordinal);
        Assert.Contains("RestoreRunSpeedOwner()", api, StringComparison.Ordinal);
        Assert.DoesNotContain("envelope.save.playerData.profileID });", features, StringComparison.Ordinal);
    }

    [Fact]
    public void AutoMapRestoresEveryMutatedMapValue()
    {
        string source = Source("HollowKnightGameplayFeatures.cs");

        Assert.Contains("mapScenesBaseline", source, StringComparison.Ordinal);
        Assert.Contains("mapRegionBaseline", source, StringComparison.Ordinal);
        Assert.Contains("CaptureMapBaseline(player)", source, StringComparison.Ordinal);
        Assert.Contains("RestoreMapBaseline(player)", source, StringComparison.Ordinal);
    }

    [Fact]
    public void RoutesAndBenchMapSeamsHaveConcreteManagedIntegrations()
    {
        string hooks = Source("HkStageHooks.cs");
        string api = Source("HollowKnightGameTweakApi.cs");
        string companion = Source("HKDualScreen.cs");
        string lowerMap = Source("HkMapScreen.cs");
        string nativeMenu = NativeSource("HollowKnightNativeModsMenu.cs")
            + NativeSource("HollowKnightNativeModsMenu.Skins.cs")
            + NativeSource("HollowKnightNativeModsMenu.Bench.cs")
            + NativeSource("HollowKnightNativeModsMenu.Buttons.cs");

        Assert.Contains("dev.silksong.launcher.skins.ui.SkinsActivity", hooks, StringComparison.Ordinal);
        Assert.Contains("player.SetBenchRespawn", hooks, StringComparison.Ordinal);
        Assert.Contains("game.ReadyForRespawn(false)", hooks, StringComparison.Ordinal);
        Assert.Contains("pendingBenchCompletion", hooks, StringComparison.Ordinal);
        Assert.Contains("_benchOperation.Begin(operationToken", api, StringComparison.Ordinal);
        Assert.Contains("_benchOperation.Poll(", api, StringComparison.Ordinal);
        Assert.Contains("_benchOperation.Complete(", api, StringComparison.Ordinal);
        Assert.Contains("int generation = HollowKnightNativeModsMenu.BenchBindingGeneration", hooks, StringComparison.Ordinal);
        Assert.Contains("pendingBenchToken = operationToken", hooks, StringComparison.Ordinal);
        Assert.Contains("pendingBenchGeneration = generation", hooks, StringComparison.Ordinal);
        Assert.Contains("HollowKnightNativeModsMenu.OpenBenchTeleportRoute(operationToken, generation)", hooks, StringComparison.Ordinal);
        Assert.Contains("pendingBenchToken == operationToken && pendingBenchGeneration == generation", hooks, StringComparison.Ordinal);
        Assert.Contains("HollowKnightNativeModsMenu.BenchRouteIsCurrent(operationToken, generation)", hooks, StringComparison.Ordinal);
        Assert.Contains("internal static void OpenBenchTeleportRoute(long token, int generation)", nativeMenu, StringComparison.Ordinal);
        Assert.Contains("current._benchOperationToken = token", nativeMenu, StringComparison.Ordinal);
        Assert.Contains("current._benchGeneration = generation", nativeMenu, StringComparison.Ordinal);
        Assert.Contains("current.OpenBenchRoute()", nativeMenu, StringComparison.Ordinal);
        Assert.Contains("current._benchOperationToken == token && current._benchGeneration == generation", nativeMenu, StringComparison.Ordinal);
        Assert.Contains("current._nativeOpen && current._openRoute == NativeMenuRoute.Mods", nativeMenu, StringComparison.Ordinal);
        Assert.Contains("global::HkStageHooks.RecordedBenchScenes()", nativeMenu, StringComparison.Ordinal);
        Assert.Contains("if (_benchOpen) { SubmitBench(button); return; }", nativeMenu, StringComparison.Ordinal);
        Assert.Contains("global::HkStageHooks.BenchWarp(\n                    _benchRows[_benchSelected], token, generation)", nativeMenu, StringComparison.Ordinal);
        Assert.DoesNotContain("HKDualScreen.OpenBenchTeleportRoute", hooks, StringComparison.Ordinal);
        Assert.DoesNotContain("OpenBenchTeleportRoute", companion, StringComparison.Ordinal);
        Assert.DoesNotContain("HKDualScreen", nativeMenu, StringComparison.Ordinal);
        Assert.DoesNotContain("COMP_MAP", nativeMenu, StringComparison.Ordinal);
        Assert.DoesNotContain("tab.tap", nativeMenu, StringComparison.Ordinal);
        // #184: the list of the Mods menu is the only way to travel; the lower map shows the pins.
        Assert.DoesNotContain("HkStageHooks", lowerMap, StringComparison.Ordinal);
        Assert.DoesNotContain("bench", lowerMap, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TweaksMenuVisible", hooks, StringComparison.Ordinal);
        Assert.Contains("_menu.ActivateSelected()", nativeMenu, StringComparison.Ordinal);
        Assert.DoesNotContain("IsBenchRecorded", hooks, StringComparison.Ordinal);
        Assert.DoesNotContain("BenchWarp(string scene)", hooks, StringComparison.Ordinal);
    }

    static string NativeSource(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "native-skin-contracts", name));

    [Fact]
    public void LowerCharmsPaneHonoursEquipAnywhereAwayFromBenches()
    {
        // #17: the mod forces atBench only while the game's own inventory is open, and the
        // pane refuses to equip while that inventory is open, so the pane must read the mod itself.
        string features = Source("HollowKnightGameplayFeatures.cs");
        string pane = Source("HkCharmsScreen.cs");
        Assert.Contains("EquipAnywhereActive = enabled;", features, StringComparison.Ordinal);
        Assert.Contains("if (gm.inventoryFSM != null && gm.inventoryFSM.ActiveStateName != \"Closed\") return \"Close the inventory\";", pane, StringComparison.Ordinal);
        Assert.Contains("if (!pd.atBench && !DualSouls.Mods.HollowKnight.HollowKnightGameplayFeatures.EquipAnywhereActive) return HkCharmPresets.RestAtBench;", pane, StringComparison.Ordinal);
        Assert.DoesNotContain("if (!pd.atBench) return", pane, StringComparison.Ordinal);
    }

    [Fact]
    public void TheDeathCounterBindsToTheChosenSlotBeforeTheFirstSave()
    {
        // Thor, 2.0.49: the first death of a new Hollow Knight game read DEATHS 0,
        // because PlayerData.profileID is only written by the save that death makes.
        foreach (string name in new[] { "HollowKnightGameplayFeatures.cs", "SilksongGameplayFeatures.cs" })
        {
            string features = Source(name);
            Assert.Contains("int slot = game.IsGameplayScene() ? game.profileID : 0;", features, StringComparison.Ordinal);
            Assert.Contains("deathTally.Tick(player, slot,", features, StringComparison.Ordinal);
            Assert.DoesNotContain("deathTally.Tick(player, player.profileID", features, StringComparison.Ordinal);
        }
    }

    // Silksong keeps loading a state and travelling in a second file of the same class.
    static string GameplayFeatures(string game) => Source(game + "GameplayFeatures.cs")
        + (game == "Silksong" ? Source("SilksongGameplayFeatures.Travel.cs") : "");

    [Fact]
    public void BothGamesChangeSpeedFromNormalRedrawTheMasksAndKeepTheLiveSave()
    {
        foreach (string name in new[] { "HollowKnight", "Silksong" })
        {
            string cheats = Source(name + "Cheats.cs"), features = GameplayFeatures(name);
            Assert.Matches(@"RestoreSpeed\(\);\s+MaintainSpeed\(\);", cheats);                               // #168
            Assert.Contains("delta > 0 ? \"MAX HP UP\" : \"CHARM INDICATOR CHECK\"", cheats, StringComparison.Ordinal);   // #163
            Assert.Contains("DualSouls.Saves.LiveSave.Fill(game.playerData,", features, StringComparison.Ordinal);       // #162
        }
    }

    [Fact]
    public void BothGamesDrawTheHealthRowAfterALoadedState()
    {
        // #209: only a load replaces the save; a journey to a recall point keeps it, and the row with it.
        foreach (string name in new[] { "HollowKnight", "Silksong" })
        {
            string features = GameplayFeatures(name);
            Assert.Contains("if (NewData) " + name + "HealthRow.Redraw(", features, StringComparison.Ordinal);
            Assert.Single(System.Text.RegularExpressions.Regex.Matches(features, @"NewData = true,"));
        }
    }

    [Fact]
    public void AMaskAboveTheMaximumStaysOutOfTheRowInBothGames()
    {
        // #270: it hides itself only after a pause, so the redraw must not switch it on before.
        Assert.Contains("ShowOwnPicture(machine, data.maxHealth);", Source("HollowKnightHealthRow.cs"), StringComparison.Ordinal);
        Assert.Contains("SetPicture(mask, number == null || number.Value <= maximum);", Source("HollowKnightHealthRow.cs"), StringComparison.Ordinal);
        Assert.Contains("ShowOwnPicture(mask, data.CurrentMaxHealth);", Source("SilksongHealthRow.cs"), StringComparison.Ordinal);
        Assert.Contains("picture.enabled = number == null || number.Value <= maximum;", Source("SilksongHealthRow.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void SilksongKeepsTheOrderOfTheBlueMasksInAState()
    {
        // #269
        string travel = Source("SilksongGameplayFeatures.Travel.cs");
        Assert.Contains("blueMasks = SilksongHealthRow.BlueMaskOrder(game.playerData),", travel, StringComparison.Ordinal);
        Assert.Contains("BlueMasks = envelope.blueMasks,", travel, StringComparison.Ordinal);
        Assert.Contains("Redraw(GameManager.instance, hero, BlueMasks, PoisonHealth)", Source("SilksongGameplayFeatures.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void BothGamesTellWhenAPresetBeginsToChangeTheEquipment()
    {
        // #264: after the last refusal, before the first change; and a refusal is no "ok".
        Assert.Matches(@"is empty""; return false; \}(?s:.*)SaveMarks\.EquipmentChanges\(\);\s+try\s+\{\s+HollowKnightInnateCharms\.ReleaseAll\(pd\);", Source("HkCharmPresets.cs"));
        Assert.Matches(@"cannot be chosen""; return false; \}(?s:.*)SaveMarks\.EquipmentChanges\(\);\s+try\s+\{\s+if \(pd\.CurrentCrestID != data\.crest\)", Source("DsLoadoutPresets.cs"));
        foreach (string name in new[] { "HKDualScreen.Commands.cs", "DualScreenV2.Commands.cs" })
            Assert.Matches(@"Presets\.Load\(n, out said\) \? ""ok "" : ""error ""\) \+ said;", Source(name));
        // A refused step too. Hollow Knight's pane asks for the bench itself, so there the command has to.
        Assert.Matches(@"said = HkCharmPresets\.PaneBlockReason\(PlayerData\.instance\);\s+if \(said != null \|\| !Step\(s, out said\)\) return ""error "" \+ said;", Source("HkNativeCharmPresets.cs"));
        Assert.Contains("if (!Step(d)) return \"error \" + _last;", Source("SsNativeLoadoutPresets.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheFirstTapAfterTheControllerCountsInBothGames()
    {
        // #228: the hand-over was written once without anything that starts it.
        Assert.Contains("MenuTouchHandOver.Begin();", Source("ControllerRecovery.cs"), StringComparison.Ordinal);
        string handOver = Source("MenuTouchHandOver.cs");
        Assert.Contains("GetField(MenuTouchGame.ControllerPressed,", handOver, StringComparison.Ordinal);
        // With the cursor hidden the game's raycaster is off: shown first, looked for after.
        Assert.Matches(@"(?s)SetCursorVisible\.Invoke\(MenuTouchGame\.Handler, new object\[\] \{ true \}\);.*GameObject under = Aim\(at\);", handOver);
        // After the event system's Update, or the game has not had its chance with the press yet.
        Assert.Contains("void LateUpdate()", handOver, StringComparison.Ordinal);
        foreach (string commands in new[] { "HKDualScreen.Commands.cs", "DualScreenV2.Commands.cs" })
            Assert.Contains("case \"menutouch\": return DualSouls.Controllers.MenuTouchHandOver.Describe();", Source(commands), StringComparison.Ordinal);
        Assert.Contains("ControllerPressed = \"controllerPressed\";", Source("HkMenuTouch.cs"), StringComparison.Ordinal);
        Assert.Contains("ControllerPressed = \"_controllerPressed\";", Source("SsMenuTouch.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void SilksongHidesTheMaskAboveALoweredMaximum()
    {
        // #175: the mark comes before the event that makes the masks compare.
        Assert.Matches(@"MarkSurplusMasks\(data\.CurrentMaxHealth\);\s+(//.*\s+)?TellMasks\(", Source("SilksongCheats.cs"));
    }

    [Fact]
    public void BothGamesMarkTheSaveBeforeABenchJourneyOrALoadChangesTheGame()
    {
        foreach (string name in new[] { "HkStageHooks.cs", "SilksongGameplayFeatures.Travel.cs" })
            Assert.Matches(@"SaveMarks\.ToolUsed\(""bench_teleport""\);\s+(HollowKnightGameplayFeatures\.)?EndRest\((game\.playerData|player)\);\s+(game\.playerData|player)\.SetBenchRespawn\(", Source(name));
        foreach (string name in new[] { "HollowKnightGameplayFeatures.cs", "SilksongGameplayFeatures.Travel.cs" })
            Assert.Matches(@"SaveMarks\.ToolUsed\(""load_from_slot""\);\s+EndRest\(game\.playerData\);\s+//.*\s+(envelope\.)?save\.playerData\.atBench = false;\s+\S+ = DualSouls\.Saves\.LiveSave\.Fill\(", Source(name));
    }

    [Fact]
    public void ADeletedStateTakesTheVoicesFileWithIt()
    {
        // #224: the same profile and state as the save state itself.
        string features = Source("HollowKnightGameplayFeatures.cs");
        Assert.Contains("VoiceSaveDataHost.OnSaveStateSaved(game.profileID, slot);", features, StringComparison.Ordinal);
        Assert.Contains("VoiceSaveDataHost.OnSaveStateDeleted(game.profileID, slot);", features, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTravelCommandEndsTheRestInBothGames()
    {
        // #256: the journeys of the rows are held in the tests beside this one.
        foreach (string name in new[] { "HKDualScreen.Commands.cs", "DualScreenV2.Commands.cs" })
            Assert.Matches(@"GameplayFeatures\.EndRest\(gm\.playerData\);\s+gm\.BeginSceneTransition\(", Source(name));
    }

    [Fact]
    public void BothGamesEndThePauseBeforeEveryJourneyFromTheMenu()
    {
        // #215: also before the save is marked, so that a refused journey changes nothing.
        foreach (string name in new[] { "HkStageHooks.cs", "SilksongGameplayFeatures.Travel.cs" })
            Assert.Matches(@"EndPause\(game\);\s+(//.*\s+)?DualSouls\.Saves\.SaveMarks\.ToolUsed\(""bench_teleport""\);", Source(name));
        foreach (string name in new[] { "HollowKnightGameplayFeatures.cs", "SilksongGameplayFeatures.Travel.cs" })
        {
            string features = Source(name);
            Assert.Matches(@"EndPause\(game\);\s+stateTransferPreparation\?\.Invoke\(\);\s+(//.*\s+)?DualSouls\.Saves\.SaveMarks\.ToolUsed\(""load_from_slot""\);", features);
            Assert.Matches(@"EndPause\(game\);\s+EndRest\(game\.playerData\);\s+game\.BeginSceneTransition\(new StateSceneLoadInfo", features);
        }
        // #253: same-room recall ends pause before Arrive, and cross-room recall arms arrival only after Transport succeeds.
        foreach (string name in new[] { "HollowKnightExtraCheats.cs", "SilksongExtraCheats.cs" })
        {
            string extra = Source(name);
            Assert.Matches(@"EndPause\(game\);\s+(HollowKnight|Silksong)GameplayFeatures\.EndRest\(game\.playerData\);\s+Arrive\(position\);", extra);
            Assert.Matches(@"Transport\(target\.scene, position, null\);\s+_arriveScene = target\.scene;", extra);
        }
    }

    [Theory]
    [InlineData(0, 5, 0, 5)]   // old state (no stored poisonHealth): all ordinary
    [InlineData(2, 5, 2, 3)]   // mixed poisoned and ordinary masks
    [InlineData(5, 5, 5, 0)]   // all poisoned
    [InlineData(7, 4, 4, 0)]   // stored exceeds wanted: clamped
    [InlineData(3, 0, 0, 0)]   // no blue masks
    [InlineData(-1, 3, 0, 3)]  // negative stored treated as 0
    public void SplitBlueMasksSeparatesPoisonedAndOrdinaryCounts(int stored, int wanted, int expectedPoison, int expectedOrdinary)
    {
        DualSouls.Saves.LiveSave.SplitBlueMasks(stored, wanted, out int poison, out int ordinary);
        Assert.Equal(expectedPoison, poison);
        Assert.Equal(expectedOrdinary, ordinary);
    }

    [Fact]
    public void BothGamesKeepTheirBenchesPerSlot()
    {
        // #183. Silksong's part runs only in the game, so its source is held against Hollow Knight's.
        foreach (var (file, game) in new[] { ("HkStageHooks.cs", "hollow-knight"), ("SilksongGameplayFeatures.Travel.cs", "silksong") })
        {
            string source = Source(file);
            Assert.Contains("\"" + game + "-profile-\" + ", source, StringComparison.Ordinal);
            Assert.DoesNotContain("dualsouls-recorded-benches.json", source, StringComparison.Ordinal);
            Assert.Contains("GameState.MAIN_MENU || game.profileID < 1 ? 0 : game.profileID", source, StringComparison.Ordinal);
            Assert.Contains("envelope.profileId != slot", source, StringComparison.Ordinal);
            Assert.Matches(@"int slot = BenchSlot\(\);\s+EnsureBenches\(slot\);\s+if \(slot == 0\) return;", source);
            Assert.Matches(@"benchListSlot = BenchSlot\(\);\s+EnsureBenches\(benchListSlot\);", source);
            Assert.Matches(@"if \(benchListSlot != (slot|BenchSlot\(\))\)\s+throw", source);
            Assert.Matches(@"File\.Exists\(path\)\) File\.Delete\(path\)", source);
            // #216: only a bench is recorded, read back and travelled to.
            Assert.Matches(@"!(HollowKnightGameplayFeatures\.)?RespawnIsBenchHere\((game, )?player\)\) return;\s+lastAtBench = true;", source);
            Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(source, @"record\.type != (HollowKnightGameplayFeatures\.)?BenchType|record\.type == BenchType").Count);
        }
        Assert.Contains("SaveMarks.SlotCleared = HkStageHooks.ForgetBenches;", Source("HollowKnightSaveMarks.cs"), StringComparison.Ordinal);
        Assert.Contains("SaveMarks.SlotCleared = DualSouls.Mods.Silksong.SilksongGameplayFeatures.ForgetBenches;", Source("SilksongSaveMarks.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageButtonsFollowTheBenchRuleInBothGames()
    {
        // #167: no button away from a bench, and EQUIP ANYWHERE counts as one.
        Assert.Contains("if (reason == HkCharmPresets.RestAtBench) return;", Source("HkCharmsScreen.cs"), StringComparison.Ordinal);
        Assert.Contains("PlayerData.instance.atBench || CheatManager.CanChangeEquipsAnywhere", Source("DsLoadoutScreen.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void AnInventoryThatHasNotStartedIsClosed()
    {
        // #165: at the title the machine exists without a state, and every frame failed on it.
        Assert.Contains("invFsm != null && invFsm.Fsm.Initialized", Source("HollowKnightMainScreen.cs"), StringComparison.Ordinal);
    }

    [Fact]
    public void TheLowerScreenRunsNothingOfTheMainScreen()
    {
        // #185, #187: the Mods runtimes run these with or without it; a second call here would double them.
        string[] moved = { "HkNativeCharmPresets.Tick(", "HkCollectibles.TickLivePins", "HkStageHooks.RecordBench",
            "HkStageHooks.FindGamepad", "HkStageHooks.SetLegacyFlashMode", "HollowKnightMainScreen.Tick",
            "HkMainScreenFixes.", "HkHeroLight.", "SsNativeLoadoutPresets.Tick", "SsCollectibles.TickLivePins" };
        int files = 0;
        foreach (string path in Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "source-contracts")))
        {
            string name = Path.GetFileName(path);
            if (!name.StartsWith("HKDualScreen", StringComparison.Ordinal) && !name.StartsWith("DualScreenV2", StringComparison.Ordinal) &&
                name != "HkDirectDisplayAdapter.cs" && name != "DsMapView.cs" && name != "DsPresentation.cs") continue;
            files++;
            string source = File.ReadAllText(path);
            foreach (string call in moved) Assert.DoesNotContain(call, source, StringComparison.Ordinal);
        }
        Assert.True(files >= 10, "only " + files + " files of the lower screen were checked");
    }

    [Fact]
    public void SilksongsDialogueStandsOnTheLowerScreenAsInHollowKnight()
    {
        // #217: no touch reaches the covered page, and every end of the display gives the box back.
        string dialogue = Source("DualScreenV2.Dialogue.cs"), owner = Source("DualScreenV2.cs");
        Assert.Contains("CompanionOn && !DialogueShown)", owner, StringComparison.Ordinal);
        Assert.Matches(@"void Shutdown\(\)[\s\S]*?DisposeDialogue\(\);", owner);
        Assert.Contains("if (!CanShowDialogue()) { ReleaseDialogue(); return; }", dialogue, StringComparison.Ordinal);
        Assert.Contains("MoveDialogue(box, DsPresentation.CONTENT_LAYER, DsHudRouting.SourceLayer);", dialogue, StringComparison.Ordinal);
    }

    [Fact]
    public void TheAreasNameWaitsForItsOutline()
    {
        // #222: only a map drawn in this frame names the next one.
        Assert.Matches(@"_zoneName = _drawnName;\s+if \(!_view\.Drawing\) return;", Source("DsMapScreen.cs"));
    }

    [Fact]
    public void TheHollowKnightMapFadesOutWithItsPicture()
    {
        // #266: a change of room hides the page while it is still seen.
        string screen = Source("HkMapScreen.cs"), view = Source("HkMapView.cs");
        Assert.DoesNotContain("_raw.texture = null", screen, StringComparison.Ordinal);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(screen, @"SetActive\(_raw,"));
        int start = view.IndexOf("public void Hide()", StringComparison.Ordinal);
        string hide = view.Substring(start, view.IndexOf("public void Dispose()", start, StringComparison.Ordinal) - start);
        Assert.DoesNotContain("ReleaseTexture", hide, StringComparison.Ordinal);
        Assert.Contains("_cam.enabled = false;", hide, StringComparison.Ordinal);
    }

    [Fact]
    public void DualScreenIsOnInBothGamesWithoutTheSetting()
    {
        // #200: the launcher starts the game even when it could not write the settings; its own default is on.
        string hollowKnight = Source("HkDirectDisplayAdapter.cs"), silksong = Source("DualScreenV2.cs");
        Assert.Contains("const string EnabledKey = \"dualscreen_enabled\";", hollowKnight, StringComparison.Ordinal);
        Assert.Contains("IsProductionEnabled() => PortSettings.GetBool(EnabledKey, true);", hollowKnight, StringComparison.Ordinal);
        Assert.Contains("const string KEY_DUAL_SCREEN = \"dualscreen_enabled\";", silksong, StringComparison.Ordinal);
        Assert.Contains("return PortSettings.GetBool(KEY_DUAL_SCREEN, true);", silksong, StringComparison.Ordinal);
    }

    [Fact]
    public void TheTestCommandsAnswerWithDualScreenSwitchedOff()
    {
        // Hollow Knight: the object without its transport polls the commands and does nothing else.
        string adapter = Source("HkDirectDisplayAdapter.cs");
        int off = adapter.IndexOf("if (!IsProductionEnabled())", StringComparison.Ordinal);
        int start = adapter.IndexOf("HKDualScreen.EnsureStarted();", StringComparison.Ordinal);
        int end = adapter.IndexOf("return;", off, StringComparison.Ordinal);
        int transport = adapter.IndexOf("new GameObject(\"__HollowKnightDualSoulsTransport__\")", StringComparison.Ordinal);
        Assert.True(off >= 0 && off < start && start < end && end < transport);
        string screen = Source("HKDualScreen.cs");
        int wait = screen.IndexOf("while (transport == null", StringComparison.Ordinal);
        int poll = screen.IndexOf("TickTestTools();", wait, StringComparison.Ordinal);
        Assert.True(wait >= 0 && wait < poll && poll < screen.IndexOf("SetupBottomCameras();", StringComparison.Ordinal));

        // Silksong binds its GameManager only with the lower screen, so the commands must not read that one.
        string silksong = Source("DualScreenV2.Commands.cs");
        Assert.Contains("GameManager gm = GameManager.SilentInstance;", silksong, StringComparison.Ordinal);
        Assert.DoesNotContain("= _gameManager", silksong, StringComparison.Ordinal);
        Assert.DoesNotContain("NativeGamePaused()", silksong, StringComparison.Ordinal);

        // What a command changes is marked in the save, whatever runs the commands.
        foreach (string source in new[] { Source("HKDualScreen.Commands.cs"), silksong })
            Assert.Contains("DsCommandFile.Poll(line => DualSouls.Saves.SaveMarks.RunCommand(line, RunCommand))", source, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("HollowKnightCheats.cs")]
    [InlineData("SilksongCheats.cs")]
    public void UnlockingTheMapsAlsoSetsThoseAutoMapOnlyHolds(string name)
    {
        string source = Source(name).Replace("\r\n", "\n");
        int start = source.IndexOf("static void UnlockMaps(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        string body = source.Substring(start, source.IndexOf("\n        }\n", start, StringComparison.Ordinal) - start);
        Assert.DoesNotContain("GetValue(", body, StringComparison.Ordinal);
        Assert.Contains("SetBool(field.Name, true)", body, StringComparison.Ordinal);
    }

    static string Source(string name) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "source-contracts", name));
}
