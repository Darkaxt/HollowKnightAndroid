using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using Xunit;

namespace SharedPatches.Tests;

using HkMainScreenModel;   // in here, so that its types win over the global stand-ins of other tests

/// <summary>
/// The Mods runtime's own Update without a lower screen; only the tests of the hero light say that one is
/// shown. That a running one adds no second call is in HollowKnightModsSourceContractTests.
/// </summary>
public sealed class HollowKnightMainScreenTests : IDisposable
{
    static readonly string[] Always = { "presets", "pins", "rows", "flash", "tilemap", "spells" };
    readonly string _root = Directory.CreateTempSubdirectory("dualsouls-main-screen").FullName;
    readonly HollowKnightModsRuntime _runtime;

    public HollowKnightMainScreenTests()
    {
        World.Calls.Clear(); World.Failing.Clear(); World.Warnings.Clear();
        Application.persistentDataPath = _root;
        Time.unscaledTime = 0f;
        Input.Pads = Array.Empty<string>(); Input.Pressed = null;
        GameManager.UnsafeInstance = new GameManager();
        HeroController.SilentInstance = new HeroController();
        GameCameras.Existing = new GameCameras();
        HollowKnightModsSession.EquipAnywhere = false; HollowKnightModsSession.Ready = true;
        // The production statics live as long as the process; each test starts a new one.
        Set(typeof(HollowKnightMainScreen), "layoutTick", 0);
        Set(typeof(HollowKnightMainScreen), "layoutTime", 0L);
        Set(typeof(HollowKnightMainScreen), "<Layout>k__BackingField", new HKLayout());
        HKDualScreen.IsShown = false;
        HollowKnightGameplayFeatures.BenchHere = true;
        GameObject.Scene.Clear(); GameObject.HeroLight = null;
        HkHeroLight.GiveBack();
        Set(typeof(HkHeroLight), "heroLight", null);
        Set(typeof(HkHeroLight), "darknessCam", null);
        Set(typeof(HkHeroLight), "scan", 0);
        Set(typeof(HkStageHooks), "benchSlot", -1);
        Set(typeof(HkStageHooks), "nextJoyPoll", 0f);
        Set(typeof(HkStageHooks), "joySlot", 1);
        Set(typeof(HkStageHooks), "joyBase", KeyCode.Joystick1Button0);
        Set(typeof(HkStageHooks), "_legacyFlashMode", null);
        ((IDictionary)Field(typeof(HkStageHooks), "benches").GetValue(null)).Clear();
        HollowKnightModsRuntime.EnsureStarted();
        _runtime = HollowKnightModsRuntime.Current;
    }

    [Fact]
    public void EveryFunctionRunsOncePerFrame()
    {
        Frame(); Frame(); Frame();
        foreach (string name in Always) Assert.Equal(3, World.Calls[name]);
        Assert.False(World.Calls.ContainsKey("counters"));   // only while the inventory is up
        Machine.ActiveStateName = "Opened";
        Frame();
        Assert.Equal(1, World.Calls["counters"]);
        Assert.Empty(World.Warnings);
    }

    [Fact]
    public void ARestIsRecordedOnce()
    {
        Assert.Empty(Benches());
        Sit("Room_A");
        Frame(); Frame();
        Assert.Equal(new[] { "Room_A" }, Benches());
        string file = Path.Combine(_root, "dualsouls-recorded-benches", "hollow-knight-profile-1.json");
        File.Delete(file);
        Frame();
        Assert.False(File.Exists(file));   // the same rest is not written again
    }

    [Fact]
    public void EquipAnywhereHoldsTheBenchWhileTheInventoryIsOpen()
    {
        HollowKnightModsSession.EquipAnywhere = true;
        Frame();
        Assert.False(Player.atBench);
        Machine.ActiveStateName = "Opened";
        Frame();
        Assert.True(Player.atBench);
        Machine.ActiveStateName = "Closed";
        Frame();
        Assert.False(Player.atBench);
    }

    [Theory]
    [InlineData("Can Close?")]
    [InlineData("Close")]
    [InlineData("Charm Equip Check?")]
    [InlineData("Regain Control")]
    [InlineData("Regain Control 2")]
    [InlineData("Damage Close")]
    [InlineData("R Lock Close")]
    public void EquipAnywhereGivesTheBenchBackAsSoonAsTheInventoryCloses(string state)
    {
        HollowKnightModsSession.EquipAnywhere = true;
        Machine.ActiveStateName = "Opened";
        Frame();
        Machine.ActiveStateName = state;
        Frame();
        Assert.False(Player.atBench);
        Assert.True(HollowKnightMainScreen.InventoryUp);   // still on the screen
    }

    [Fact]
    public void AJourneyEndsTheRestAlsoWhileEquipAnywhereHoldsIt()
    {
        // #256: the flag is not lost while the inventory is open, and not put back when it closes.
        HollowKnightModsSession.EquipAnywhere = true;
        Sit("Room_A");
        Machine.ActiveStateName = "Opened";
        Frame();
        HollowKnightGameplayFeatures.EndRest(Player);
        Assert.True(Player.atBench);
        Assert.False(HollowKnightGameplayFeatures.AtBench(Player));
        Machine.ActiveStateName = "Can Close?";
        Frame();
        Assert.False(Player.atBench);

        Sit("Room_A");
        Frame();
        HollowKnightGameplayFeatures.EndRest(Player);   // nothing holds it now
        Assert.False(Player.atBench);
    }

    [Fact]
    public void EquipAnywhereWithoutABenchRecordsNothing()
    {
        Player.respawnScene = "Room_A"; Player.respawnMarkerName = "marker";
        HollowKnightModsSession.EquipAnywhere = true;
        foreach (string state in new[] { "Closed", "Opened", "Opened", "Close", "Closed", "Opened" })
        {
            Machine.ActiveStateName = state;
            Frame();
        }
        Assert.True(Player.atBench);
        HollowKnightModsSession.EquipAnywhere = false;   // the row goes off while it holds the flag
        Frame(); Frame();
        Assert.False(Player.atBench);
        Assert.Empty(Benches());
    }

    [Fact]
    public void ARealRestWithEquipAnywhereOnIsRecordedOnce()
    {
        HollowKnightModsSession.EquipAnywhere = true;
        Frame();
        Sit("Room_A");
        Frame();
        Assert.Equal(new[] { "Room_A" }, Benches());
        string file = Path.Combine(_root, "dualsouls-recorded-benches", "hollow-knight-profile-1.json");
        File.Delete(file);
        foreach (string state in new[] { "Opened", "Opened", "Close", "Closed" })
        {
            Machine.ActiveStateName = state;
            Frame();
            Assert.True(Player.atBench);
        }
        Assert.False(File.Exists(file));
        Player.atBench = false;
        Frame();
        Sit("Room_B");
        Frame();
        Assert.Equal(new[] { "Room_A", "Room_B" }, Benches());
    }

    [Fact]
    public void ABenchIsRecordedOnceTheRespawnPlaceIsOne()
    {
        // #216: the flag alone is no bench. A real one sets the flag first and the respawn place after it.
        HollowKnightGameplayFeatures.BenchHere = false;
        Sit("Room_Before");
        Frame(); Frame();
        Assert.Empty(Benches());
        Sit("Room_A");
        HollowKnightGameplayFeatures.BenchHere = true;
        Frame();
        Assert.Equal(new[] { "Room_A" }, Benches());
    }

    [Fact]
    public void AMachineThatHasNotStartedIsAClosedInventory()
    {
        HollowKnightModsSession.EquipAnywhere = true;
        Machine.Fsm.Initialized = false; Machine.ActiveStateName = "Opened";
        Frame();
        Machine.Fsm.Initialized = true; Machine.ActiveStateName = "";
        Frame();
        Assert.False(HollowKnightMainScreen.InventoryUp);
        Assert.False(Player.atBench);
        Assert.Empty(World.Warnings);
    }

    [Fact]
    public void TheCharmsPageCountsOnlyWhileTheInventoryIsOpen()
    {
        Machine.Pages.intVariable.Value = 1;
        Frame();
        Assert.False(HollowKnightMainScreen.CharmsPageOpen);
        Machine.ActiveStateName = "Opened";
        Frame();
        Assert.True(HollowKnightMainScreen.CharmsPageOpen);
        Machine.Pages.intVariable.Value = 0;
        Frame();
        Assert.False(HollowKnightMainScreen.CharmsPageOpen);
    }

    [Fact]
    public void OneThatFailsStopsNeitherTheOthersNorTheRows()
    {
        World.Failing.Add("presets"); World.Failing.Add("tilemap");
        Frame(); Frame();
        foreach (string name in Always) Assert.Equal(2, World.Calls[name]);
        Assert.Equal(2, World.Warnings.Count);   // each reported once, not in every frame
    }

    [Fact]
    public void WithoutALowerScreenTheKnightsLightStaysTheGames()
    {
        GameObject ring = InScene("white_light_donut");
        for (int i = 0; i < 25; i++) Frame();
        Assert.True(ring.activeSelf);
        Assert.False(World.Calls.ContainsKey("light"));
    }

    [Fact]
    public void WithALowerScreenTheLightIsAppliedOncePerFrameAndGivenBackWhenItGoes()
    {
        File.WriteAllText(Path.Combine(_root, "hkds_layout.json"), "{\"killIdleGlow\": 1, \"killDarkness\": 1}");
        GameObject[] off = { InScene("white_light_donut"), InScene("white_light_donut2"), InScene("Idle Glow") };
        GameObject darkness = InScene("Darkness Camera");
        HKDualScreen.IsShown = true;
        Frame(); Frame(); Frame();
        Assert.Equal(3, World.Calls["light"]);
        Assert.All(off, item => Assert.False(item.activeSelf));
        Assert.False(darkness.camera.enabled);
        HKDualScreen.IsShown = false;
        GameManager.UnsafeInstance.ui.uiState = GlobalEnums.UIState.PAUSED;   // also while paused
        Frame();
        Assert.All(off, item => Assert.True(item.activeSelf));
        Assert.True(darkness.camera.enabled);
        off[0].SetActive(false);   // now the game's own doing
        darkness.camera.enabled = false;
        Frame();
        Assert.False(off[0].activeSelf);
        Assert.False(darkness.camera.enabled);
        Assert.Equal(3, World.Calls["light"]);
    }

    [Fact]
    public void AChangedHeroLightIsGivenBackToo()
    {
        File.WriteAllText(Path.Combine(_root, "hkds_layout.json"), "{\"haloSolid\": 1, \"haloAlpha\": 0.5, \"haloScale\": 2}");
        var light = new GameObject("light");
        GameObject.HeroLight = light;
        Sprite sprite = light.renderer.sprite;
        HKDualScreen.IsShown = true;
        Frame(); Frame();
        Assert.NotSame(sprite, light.renderer.sprite);
        Assert.Equal(0.5f, light.renderer.color.a);
        Assert.Equal(2f, light.transform.localScale.x);
        HKDualScreen.IsShown = false;
        Frame();
        Assert.Same(sprite, light.renderer.sprite);
        Assert.Equal(1f, light.renderer.color.a);
        Assert.Equal(1f, light.transform.localScale.x);
    }

    [Fact]
    public void AReloadWithoutTheChangesGivesTheLightBackInThatFrame()
    {
        GameObject ring = InScene("white_light_donut"), glow = InScene("Idle Glow"), darkness = InScene("Darkness Camera");
        var light = new GameObject("light");
        GameObject.HeroLight = light;
        Sprite sprite = light.renderer.sprite;
        HKDualScreen.IsShown = true;
        WriteLayout("{\"killIdleGlow\": 1, \"killDarkness\": 1, \"haloSolid\": 1, \"haloScale\": 2}");
        Frame(); Frame(); Frame();
        Assert.False(ring.activeSelf || glow.activeSelf || darkness.camera.enabled);
        Assert.NotSame(sprite, light.renderer.sprite);
        WriteLayout("{\"killDonut\": 0}");
        Frame();
        Assert.True(ring.activeSelf && glow.activeSelf && darkness.camera.enabled);
        Assert.Same(sprite, light.renderer.sprite);
        Assert.Equal(1f, light.renderer.color.a);
        Assert.Equal(1f, light.transform.localScale.x);
    }

    [Fact]
    public void AReloadWithOtherValuesStartsFromTheGamesOwnLight()
    {
        GameObject ring = InScene("white_light_donut"), glow = InScene("Idle Glow");
        var light = new GameObject("light");
        GameObject.HeroLight = light;
        Sprite sprite = light.renderer.sprite;
        HKDualScreen.IsShown = true;
        WriteLayout("{\"haloSolid\": 1, \"haloAlpha\": 0.5, \"haloScale\": 2}");
        Frame(); Frame(); Frame();
        WriteLayout("{\"killIdleGlow\": 1, \"haloAlpha\": 0.25, \"haloScale\": 3}");
        Frame();
        Assert.False(ring.activeSelf);   // given back and hidden again in this frame
        Assert.False(glow.activeSelf);   // without waiting for the next look
        Assert.Same(sprite, light.renderer.sprite);
        Assert.Equal(0.25f, light.renderer.color.a);
        Assert.Equal(3f, light.transform.localScale.x);
        HKDualScreen.IsShown = false;
        Frame();
        Assert.True(ring.activeSelf && glow.activeSelf);
        Assert.Equal(1f, light.renderer.color.a);
        Assert.Equal(1f, light.transform.localScale.x);
    }

    [Fact]
    public void TheSameValuesReadAgainChangeNothing()
    {
        GameObject ring = InScene("white_light_donut");
        HKDualScreen.IsShown = true;
        for (int i = 0; i < 3; i++)
        {
            WriteLayout("{\"debug\": " + i + "}");
            for (int frame = 0; frame < 15; frame++) Frame();
        }
        Assert.Equal(1, ring.Switched);
    }

    [Fact]
    public void TheTitleAndAPauseTouchNothingOfTheMainScreen()
    {
        HKDualScreen.IsShown = true;
        GameManager.UnsafeInstance.gameState = GlobalEnums.GameState.MAIN_MENU;
        Frame();
        GameManager.UnsafeInstance.gameState = GlobalEnums.GameState.PLAYING;
        GameManager.UnsafeInstance.ui.uiState = GlobalEnums.UIState.PAUSED;
        Frame();
        Assert.False(World.Calls.ContainsKey("light"));
        Assert.False(World.Calls.ContainsKey("tilemap"));
        Assert.Equal(2, World.Calls["presets"]);
    }

    [Fact]
    public void TheFlashIsPublishedWhileTheRowsAreNotReady()
    {
        HollowKnightModsSession.Ready = false;
        File.WriteAllText(Path.Combine(_root, "hkds_layout.json"), "{\"killBlueFlash\": 1, \"flashAlpha\": 0.5}");
        Frame();
        Assert.Equal(DualSouls.Mods.HollowKnight.HollowKnightFlashMode.Soft, HollowKnightLifebloodFlashPolicy.Last.Mode);
        Assert.Equal(0.5f, HollowKnightLifebloodFlashPolicy.Last.SoftAlpha);
    }

    [Fact]
    public void TheInventoryButtonOfTheActivePadOpensAndCloses()
    {
        Input.Pads = new[] { "", "pad" };
        Input.Pressed = (KeyCode)((int)KeyCode.Joystick1Button0 + 20 + 6);
        Time.unscaledTime = 3f;
        Frame();
        Machine.ActiveStateName = "Opened";
        Frame();
        Machine.ActiveStateName = "Close";
        Frame();
        Assert.Equal(new[] { "BUTTON PRESSED", "CLOSE" }, Machine.Events);
    }

    PlayMakerFSM Machine => GameManager.UnsafeInstance.inventoryFSM;
    PlayerData Player => GameManager.UnsafeInstance.playerData;
    // Read by the next frame: the file is looked at every 20th one, and only when its time is another.
    void WriteLayout(string json)
    {
        string path = Path.Combine(_root, "hkds_layout.json");
        File.WriteAllText(path, json);
        File.SetLastWriteTimeUtc(path, new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMinutes(++_layouts));
        Set(typeof(HollowKnightMainScreen), "layoutTick", 0);
    }
    int _layouts;
    static GameObject InScene(string name) => GameObject.Scene[name] = new GameObject(name);
    static IReadOnlyList<string> Benches() => HkStageHooks.RecordedBenchScenes();
    void Frame() => GameObject.Invoke(_runtime, "Update");
    void Sit(string scene)
    {
        Player.respawnScene = scene; Player.respawnMarkerName = "marker of " + scene; Player.respawnType = 1;
        Player.atBench = true;
    }
    static FieldInfo Field(Type type, string name) => type.GetField(name, BindingFlags.NonPublic | BindingFlags.Static);
    static void Set(Type type, string name, object value) => Field(type, name).SetValue(null, value);

    public void Dispose()
    {
        _runtime.gameObject.Destroy();
        Directory.Delete(_root, true);
    }
}
