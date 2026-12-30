#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GlobalEnums;
using UnityEngine;

namespace DualSouls.Mods.Silksong
{
    /// <summary>State transfer (save/load slots), recall transport, pause exit, and recorded bench travel.</summary>
    static partial class SilksongGameplayFeatures
    {
        const int MaximumStateBytes = 4 * 1024 * 1024;
        const int MaximumBenches = 256;
        const int BenchType = 1;

        static bool lastAtBench;
        // The slot the list belongs to, and the one it was last shown for; 0 is none.
        static int benchSlot = -1, benchListSlot;
        static readonly Dictionary<string, BenchRecord> benches = new Dictionary<string, BenchRecord>(StringComparer.Ordinal);

        public static void SaveState(int slot)
        {
            ValidateSlot(slot);
            GameManager game = RequireGame();
            HeroController hero = HeroController.instance;
            if (hero == null) throw new InvalidOperationException("Hornet is not ready for a save state.");
            WriteStateSidecar(StatePath(slot, game.profileID), CaptureStateJson(game, hero));
        }

        public static void LoadState(int slot, Action<string> completed = null)
        {
            ValidateSlot(slot);
            GameManager game = RequireGame();
            LoadStateFile(StatePath(slot, game.profileID), completed);
        }

        public static void DeleteState(int slot)
        {
            ValidateSlot(slot);
            GameManager game = RequireGame();
            string path = StatePath(slot, game.profileID);
            if (File.Exists(path)) File.Delete(path);
        }

        public static bool StateExists(int slot)
        {
            ValidateSlot(slot);
            GameManager game = RequireGame();
            return File.Exists(StatePath(slot, game.profileID));
        }

        static string CaptureStateJson(GameManager game, HeroController hero)
        {
            stateTransferPreparation?.Invoke();
            game.SaveLevelState();
            Vector3 position = hero.transform.position;
            string saveJson = SaveDataUtility.SerializeSaveData(new SaveGameData(game.playerData, game.sceneData));
            var envelope = new StateEnvelope
            {
                profileId = game.profileID,
                scene = game.sceneName,
                x = position.x,
                y = position.y,
                z = position.z,
                poisonHealth = hero.PoisonHealthCount,
                blueMasks = SilksongHealthRow.BlueMaskOrder(game.playerData),
                saveJson = saveJson,
            };
            string json = JsonUtility.ToJson(envelope);
            if (System.Text.Encoding.UTF8.GetByteCount(json) > MaximumStateBytes)
                throw new InvalidDataException("The save-state sidecar exceeds the 4 MiB limit.");
            return json;
        }

        static void LoadStateFile(string path, Action<string> completed = null)
        {
            if (!File.Exists(path)) throw new FileNotFoundException("The selected save-state slot is empty.", path);
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > MaximumStateBytes)
                throw new InvalidDataException("The selected save-state sidecar is invalid.");
            var envelope = JsonUtility.FromJson<StateEnvelope>(File.ReadAllText(path));
            if (envelope == null || envelope.version != 1 || string.IsNullOrEmpty(envelope.scene) || string.IsNullOrEmpty(envelope.saveJson))
                throw new InvalidDataException("The selected save-state sidecar is incomplete.");
            GameManager game = RequireGame();
            int profile = game.profileID;
            if (envelope.profileId != profile)
                throw new InvalidDataException("The selected save-state belongs to another profile.");
            SaveGameData save = SaveDataUtility.DeserializeSaveData<SaveGameData>(envelope.saveJson);
            if (save == null || save.playerData == null || save.sceneData == null || (save.playerData.profileID != profile && save.playerData.profileID != 0))
                throw new InvalidDataException("The selected save-state payload is incomplete or belongs to another profile.");
            MethodInfo load = typeof(GameManager).GetMethod("SetLoadedGameData", BindingFlags.Instance | BindingFlags.NonPublic,
                null, new[] { typeof(SaveGameData), typeof(int) }, null);
            if (load == null) throw new MissingMethodException("GameManager.SetLoadedGameData(SaveGameData,int)");
            EndPause(game);
            stateTransferPreparation?.Invoke();
            // Before the first change: a load that fails from here on has still used the tool.
            DualSouls.Saves.SaveMarks.ToolUsed("load_from_slot");
            EndRest(game.playerData);
            // A state saved on a bench is loaded standing beside it.
            save.playerData.atBench = false;
            save.playerData = DualSouls.Saves.LiveSave.Fill(game.playerData, save.playerData);
            load.Invoke(game, new object[] { save, profile });
            // The hero reads PlayerData.instance only in Start and Respawn, so without
            // this its health and silk would keep going to the replaced object.
            HeroController hero = HeroController.UnsafeInstance;
            if (hero != null) hero.playerData = game.playerData;
            owner = null;
            ResetBossRuntime();
            game.BeginSceneTransition(new StateSceneLoadInfo
            {
                SceneName = envelope.scene,
                EntryGateName = HeroEntry,
                PreventCameraFadeOut = true,
                WaitForSceneTransitionCameraFade = false,
                AlwaysUnloadUnusedAssets = true,
                Visualization = GameManager.SceneLoadVisualizations.ContinueFromSave,
                Position = new Vector3(envelope.x, envelope.y, envelope.z),
                NewData = true,
                PoisonHealth = envelope.poisonHealth,
                BlueMasks = envelope.blueMasks,
                Completed = completed,
            });
        }

        // #55 recall points: move the hero only. Unlike a save state no save data is
        // loaded, so health, items and progress stay as they are.
        public static void Transport(string scene, Vector3 position, Action<string> completed)
        {
            GameManager game = RequireGame();
            EndPause(game);
            EndRest(game.playerData);
            game.BeginSceneTransition(new StateSceneLoadInfo
            {
                SceneName = scene,
                EntryGateName = HeroEntry,
                PreventCameraFadeOut = true,
                WaitForSceneTransitionCameraFade = false,
                Visualization = GameManager.SceneLoadVisualizations.ContinueFromSave,
                Position = position,
                Completed = completed,
            });
        }

        static string StateDirectory { get { return Path.Combine(Application.persistentDataPath, "dualsouls-save-states", "silksong"); } }
        static string ProfileStateDirectory(int profile) { return Path.Combine(StateDirectory, "profile-" + profile); }
        static string StatePath(int slot, int profile) { return Path.Combine(ProfileStateDirectory(profile), "slot-" + slot + ".json"); }
        static string BossStatePath(int profile) { return Path.Combine(ProfileStateDirectory(profile), "boss-retry.json"); }
        static void ValidateSlot(int slot) { if (slot < 1 || slot > 5) throw new ArgumentOutOfRangeException(nameof(slot)); }
        static GameManager RequireGame()
        {
            GameManager game = GameManager.SilentInstance;
            if (game == null || game.playerData == null || game.sceneData == null)
                throw new InvalidOperationException("Silksong save data is not ready.");
            return game;
        }
        static void WriteStateSidecar(string path, string json)
        {
            string directory = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(directory)) throw new InvalidOperationException("The save-state directory is invalid.");
            Directory.CreateDirectory(directory);
            File.WriteAllText(path, json);
        }

        static string BenchPath(int profile) { return Path.Combine(Application.persistentDataPath, "dualsouls-recorded-benches", "silksong-profile-" + profile + ".json"); }
        // None at the title.
        static int BenchSlot()
        {
            GameManager game = GameManager.SilentInstance;
            return game == null || game.GameState == GameState.MAIN_MENU || game.profileID < 1 ? 0 : game.profileID;
        }
        static void EnsureBenches(int slot)
        {
            if (benchSlot == slot) return; benches.Clear(); benchSlot = slot; lastAtBench = false; if (slot == 0) return;
            try
            {
                string path = BenchPath(slot); if (!File.Exists(path)) return;
                var info = new FileInfo(path); if (info.Length <= 0 || info.Length > 512 * 1024) throw new InvalidDataException("The recorded-bench sidecar is invalid.");
                BenchEnvelope envelope = JsonUtility.FromJson<BenchEnvelope>(File.ReadAllText(path));
                if (envelope == null || envelope.profileId != slot || envelope.records == null) throw new InvalidDataException("The recorded-bench sidecar belongs to another profile.");
                int count = Math.Min(envelope.records.Count, MaximumBenches);
                for (int i = 0; i < count; i++) { BenchRecord record = envelope.records[i]; if (record != null && record.type == BenchType && !string.IsNullOrEmpty(record.scene) && !string.IsNullOrEmpty(record.marker)) benches[record.scene] = record; }
            }
            catch (Exception error) { Debug.LogError("Dual Souls could not load recorded benches: " + error.Message); benches.Clear(); }
        }
        static bool RespawnIsBenchHere(PlayerData player)
        {
            if (player.respawnType != BenchType || player.respawnScene != GameManager.SilentInstance.sceneName) return false;
            foreach (RespawnMarker place in RespawnMarker.Markers)
                if (place != null && place.name == player.respawnMarkerName && FSMUtility.LocateFSM(place.gameObject, "Bench Control") != null) return true;
            return false;
        }
        static void RecordBench(PlayerData player)
        {
            int slot = BenchSlot(); EnsureBenches(slot); if (slot == 0) return;
            bool atBench = player.atBench;
            if (!atBench || lastAtBench) { lastAtBench = atBench; return; }
            // The bench names itself as the respawn place around the time the flag goes up, so look again
            // until it has. A flag set away from a bench never gets that far (#216).
            if (string.IsNullOrEmpty(player.respawnScene) || string.IsNullOrEmpty(player.respawnMarkerName) || !RespawnIsBenchHere(player)) return;
            lastAtBench = true;
            benches[player.respawnScene] = new BenchRecord { scene = player.respawnScene, marker = player.respawnMarkerName, type = player.respawnType };
            var envelope = new BenchEnvelope { profileId = slot };
            foreach (BenchRecord record in benches.Values) { if (envelope.records.Count == MaximumBenches) break; envelope.records.Add(record); }
            try { string path = BenchPath(slot); Directory.CreateDirectory(Path.GetDirectoryName(path)); File.WriteAllText(path, JsonUtility.ToJson(envelope)); }
            catch (Exception error) { Debug.LogError("Dual Souls could not save recorded benches: " + error.Message); }
        }
        // The slot was cleared or starts a new game, which has not sat on the old one's benches.
        internal static void ForgetBenches(int slot)
        {
            if (benchSlot == slot) { benches.Clear(); lastAtBench = false; }
            try { string path = BenchPath(slot); if (File.Exists(path)) File.Delete(path); }
            catch (Exception error) { Debug.LogError("Dual Souls could not delete recorded benches: " + error.Message); }
        }
        public static List<BenchRecord> BenchDestinations()
        {
            benchListSlot = BenchSlot(); EnsureBenches(benchListSlot);
            var result = new List<BenchRecord>(benches.Values); result.Sort((a, b) => string.Compare(a.scene, b.scene, StringComparison.Ordinal));
            if (result.Count > MaximumBenches) result.RemoveRange(MaximumBenches, result.Count - MaximumBenches);
            return result;
        }
        // For every journey the pause menu can start: Silksong's scene change does not end a pause, so the game
        // stood still on arrival (#215). The first step of the toggle ends it at once. Called before the first
        // change, so that a refusal leaves everything as it was.
        internal static void EndPause(GameManager game)
        {
            if (game.GameState != GameState.PAUSED) return;
            game.StartCoroutine(game.PauseGameToggle(false));
            if (game.GameState == GameState.PAUSED) throw new InvalidOperationException("The game cannot end the pause right now.");
        }
        /// <summary>For every journey that can start on a bench: Hornet has got up before she leaves (#256). The game
        /// ends a rest itself only when the bench's room is unloaded, so not for a recall within the room.</summary>
        internal static void EndRest(PlayerData player)
        {
            foreach (RespawnMarker place in RespawnMarker.Markers)
            {
                PlayMakerFSM bench = place != null ? FSMUtility.LocateFSM(place.gameObject, BenchRest.Machine) : null;
                if (bench != null) BenchRest.GetUp(bench.ActiveStateName, player.atBench, bench.SetState);
            }
            player.atBench = false;
        }
        public static void WarpToBench(string scene)
        {
            GameManager game = RequireGame(); int slot = BenchSlot(); EnsureBenches(slot); BenchRecord record;
            if (benchListSlot != slot) throw new InvalidOperationException("That list belongs to another profile.");
            if (string.IsNullOrEmpty(scene) || !benches.TryGetValue(scene, out record) || record.type != BenchType) throw new InvalidOperationException("That bench has not been recorded for this profile.");
            EndPause(game);
            // Before the first change: a journey that fails or is cut off has still used the tool.
            DualSouls.Saves.SaveMarks.ToolUsed("bench_teleport");
            EndRest(game.playerData);
            game.playerData.SetBenchRespawn(record.marker, record.scene, record.type, true); game.ReadyForRespawn(false);
        }
    }
}
#endif
