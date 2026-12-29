#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using HollowKnightPatches.Lower;
using UnityEngine;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// What the player gets on the main screen besides the Mods rows, and the state those rows go by.
    /// HollowKnightModsRuntime runs it once a frame, so it works without a second display and with the
    /// lower screen switched off (#185, #187). HKDualScreen reads the same state and runs nothing of it.
    /// </summary>
    internal static class HollowKnightMainScreen
    {
        static readonly FrameSteps Steps = new FrameSteps(Debug.LogWarning)
            .Add("layout", PollLayout)
            .Add("inventory", ReadInventory)
            .Add("benches", HkStageHooks.RecordBench)
            .Add("gamepad", () => HkStageHooks.FindGamepad(Layout.debug == 1))
            .Add("inventory button", PressInventoryButton)
            .Add("presets", () => HkNativeCharmPresets.Tick(Cameras()))
            .Add("pins", HkCollectibles.TickLivePins)
            .Add("playing", LookWhetherPlaying)
            .Add("lifeblood flash", PublishFlash)
            .Add("tilemap", () => { if (playing) HkMainScreenFixes.FixWipedTilemap(); })
            .Add("inventory spells", () => { if (playing) HkMainScreenFixes.ApplyMainFocusLift(); })
            .Add("inventory counters", () => { if (playing && InventoryUp) HkMainScreenFixes.FixEmptyCounterDetail(); })
            .Add("hero light", LightTheHero);

        static GameCameras cameras;
        static bool playing;
        static int layoutTick;
        static long layoutTime, badLayoutTime;   // the file last read, and the last one that could not be

        /// <summary>The tuning file hkds_layout.json, of both screens.</summary>
        internal static HKLayout Layout { get; private set; } = new HKLayout();

        /// <summary>The game's own inventory is on the screen, also while it opens and closes.</summary>
        internal static bool InventoryUp { get; private set; }

        /// <summary>It is up and not closing: EQUIP ANYWHERE holds atBench as long.</summary>
        internal static bool InventoryOpen { get; private set; }

        /// <summary>Its Charms page is in front: the charms of the Mods rows step back.</summary>
        internal static bool CharmsPageOpen { get; private set; }

        internal static void Tick() { Steps.Run(); }

        /// <summary>A save is loaded and the player is in a gameplay scene.</summary>
        internal static bool InGame
        {
            get
            {
                try
                {
                    GameManager game = GameManager.UnsafeInstance;
                    return game != null && HeroController.SilentInstance != null &&
                        game.gameState != GlobalEnums.GameState.MAIN_MENU && !game.IsNonGameplayScene();
                }
                catch { return false; }
            }
        }

        // As Silksong: pause-owned Options/Mods/Skins menus keep UIState.PAUSED even where
        // the manager's own pause flag does not cover them.
        internal static bool Paused(GameManager game)
        {
            try { return game.IsGamePaused() || (game.ui != null && game.ui.uiState == GlobalEnums.UIState.PAUSED); }
            catch { return false; }
        }

        // GameCameras.instance logs an error for as long as there are none.
        static GameCameras Cameras()
        {
            if (cameras == null) cameras = UnityEngine.Object.FindFirstObjectByType<GameCameras>();
            return cameras;
        }

        static void LookWhetherPlaying()
        {
            playing = false;
            GameManager game = GameManager.UnsafeInstance;
            if (game == null || Paused(game) || game.gameState == GlobalEnums.GameState.MAIN_MENU) return;
            GameCameras all = Cameras();
            playing = all != null && all.hudCamera != null;
        }

        // A look of the dual-screen layout, not a repair: without a lower screen the game's own light stays.
        static void LightTheHero()
        {
            if (!HKDualScreen.IsShown) HkHeroLight.GiveBack();
            else if (playing) HkHeroLight.Apply();
        }

        // The fallback for as long as the Mods rows are not ready; HollowKnightModsRuntime decides.
        static void PublishFlash()
        {
            if (!playing) return;
            HkStageHooks.SetLegacyFlashMode(
                Layout.killBlueFlash == 1 ? HollowKnightFlashMode.Soft : HollowKnightFlashMode.Vanilla, Layout.flashAlpha);
        }

        /// <summary>The game's inventory machine, once it runs: at the title it exists without a state (#165).</summary>
        static PlayMakerFSM Inventory()
        {
            GameManager game = GameManager.UnsafeInstance;
            PlayMakerFSM invFsm = game != null ? game.inventoryFSM : null;
            return invFsm != null && invFsm.Fsm.Initialized && !string.IsNullOrEmpty(invFsm.ActiveStateName) ? invFsm : null;
        }

        static void ReadInventory()
        {
            InventoryUp = InventoryOpen = CharmsPageOpen = false;   // also when the machine cannot be read
            PlayMakerFSM invFsm = Inventory();
            if (invFsm == null) return;
            string state = invFsm.ActiveStateName;
            InventoryUp = state != "Closed";
            InventoryOpen = InventoryUp && !IsClosing(state);
            CharmsPageOpen = InventoryOpen && OnCharmsPage(invFsm);
        }

        // #69: the close path ("Regain Control" skips RegainControl while atBench is true), so
        // EQUIP ANYWHERE must give atBench back as soon as the inventory starts closing.
        static bool IsClosing(string state) =>
            state == "Can Close?" || state == "Close" || state == "Charm Equip Check?" ||
            state == "Regain Control" || state == "Regain Control 2" ||
            state == "Damage Close" || state == "R Lock Close";

        // The game's own inventory button never reaches this device's pad and cannot be rebound, so the
        // button of the layout sends what the game's listeners raise: BUTTON PRESSED opens, CLOSE goes
        // through "Regain Control", which gives the hero his input back (INVENTORY CANCEL does not).
        // Each is only handled in its own state, so a press during the animation does nothing.
        static void PressInventoryButton()
        {
            int button = Layout.invBtn;
            if (button < 0 || button > 19 || !Input.GetKeyDown(HkStageHooks.JoyBtn(button))) return;
            PlayMakerFSM invFsm = Inventory();
            if (invFsm == null || Paused(GameManager.UnsafeInstance)) return;
            if (invFsm.ActiveStateName == "Closed") invFsm.SendEvent("BUTTON PRESSED");
            else if (invFsm.ActiveStateName == "Opened") invFsm.SendEvent("CLOSE");
        }

        // The game's switch over its pages: event INV, CHARMS, JOURNAL or MAP for each number.
        internal static HutongGames.PlayMaker.Actions.IntSwitch PageSwitch(PlayMakerFSM fsm)
        {
            foreach (var state in fsm.FsmStates)
                if (state.Name == "Check Current Pane")
                    foreach (var action in state.Actions)
                        if (action is HutongGames.PlayMaker.Actions.IntSwitch pages) return pages;
            return null;
        }

        static PlayMakerFSM pagesOf;
        static HutongGames.PlayMaker.Actions.IntSwitch pagesSwitch;

        // Asked every frame while the inventory is open, so the switch is looked up once per inventory.
        static bool OnCharmsPage(PlayMakerFSM fsm)
        {
            // Before the machine has started its states have no actions to read (#165).
            if (fsm == null || !fsm.Fsm.Initialized) return false;
            if (!ReferenceEquals(pagesOf, fsm) || pagesSwitch == null) { pagesSwitch = PageSwitch(fsm); pagesOf = fsm; }
            for (int i = 0; pagesSwitch != null && i < pagesSwitch.sendEvent.Length; i++)
                if (pagesSwitch.sendEvent[i] != null && pagesSwitch.sendEvent[i].Name == "CHARMS")
                    return pagesSwitch.intVariable.Value == pagesSwitch.compareTo[i].Value;
            return false;
        }

        // Config hot-reload: check the file's mtime a few times a second and only re-parse on change
        // (avoids per-frame disk I/O + GC while keeping the adb-push live-tuning workflow).
        static void PollLayout()
        {
            if ((layoutTick++ % 20) != 0) return;
            try
            {
                string p = Path.Combine(Application.persistentDataPath, "hkds_layout.json");
                if (!File.Exists(p)) return;
                long mt = File.GetLastWriteTimeUtc(p).ToFileTimeUtc();
                if (mt == layoutTime) return;
                // Parse into a TEMP and only then commit Layout + layoutTime. Previously layoutTime was advanced BEFORE the parse,
                // so a half-written / truncated / empty file (adb push mid-write, bad edit) threw, was swallowed, and the
                // mtime gate then rejected that same file forever -> hot-reload silently WEDGED until the file was touched
                // again. (JsonUtility.FromJson("") THROWS rather than returning null, so the old `?? new HKLayout()` guard
                // never helped.) Now a bad file keeps the previous config and is retried on the next tick.
                string txt = File.ReadAllText(p);
                if (string.IsNullOrWhiteSpace(txt)) return;   // mid-write / empty -> retry next tick, keep layoutTime
                // Overlay the file onto a fully initialized layout. FromJson<T>
                // zeroes fields omitted by a partial tuning file on this IL2CPP
                // runtime, despite HKLayout's field initializers; that can turn a
                // harmless {"debug":1} edit into a collapsed/disabled companion.
                HKLayout parsed = new HKLayout();
                try { JsonUtility.FromJsonOverwrite(txt, parsed); }
                catch (Exception pe)
                {
                    if (mt != badLayoutTime) { badLayoutTime = mt; Debug.Log($"HKDS cfg parse error (keeping previous config, will retry): {pe.Message}"); }   // once per bad file version, not 3x/s
                    return;
                }
                Layout = parsed; layoutTime = mt;
                LogUnknownConfigKeys(txt);
            }
            catch (Exception e) { Debug.Log($"HKDS cfg error {e.Message}"); }
        }

        // Unknown-key audit: JsonUtility silently IGNORES keys that don't match an HKLayout field, so a stale/renamed key
        // in hkds_layout.json is an invisible no-op (the deployed file already carried 7 such keys). Log them once per
        // reload so a live-tuning edit that "does nothing" is diagnosable, and so pruned keys can be cleaned out.
        static HashSet<string> _cfgFieldNames;

        static void LogUnknownConfigKeys(string json)
        {
            try
            {
                if (_cfgFieldNames == null)
                {
                    _cfgFieldNames = new HashSet<string>();
                    foreach (var f in typeof(HKLayout).GetFields(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public)) _cfgFieldNames.Add(f.Name);
                }
                var unknown = new List<string>();
                // top-level keys only: `"name"` followed by optional whitespace and ':' (values are flat scalars/strings)
                foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(json, "\"([A-Za-z_][A-Za-z0-9_]*)\"\\s*:"))
                { var k = m.Groups[1].Value; if (!_cfgFieldNames.Contains(k) && !unknown.Contains(k)) unknown.Add(k); }
                if (unknown.Count > 0) Debug.Log($"HKDS cfg unknown keys ({unknown.Count}, ignored): {string.Join(", ", unknown)}");
            }
            catch { }
        }
    }
}
#endif
