using System;
using System.Collections.Generic;
using System.IO;
using DualSouls.Mods.HollowKnight;
using UnityEngine;

// Explicit boundary for staged runtime delegation and joystick ownership.
static class HkStageHooks
{
    static KeyCode joyBase = KeyCode.Joystick1Button0;
    static int joySlot = 1;
    static float nextJoyPoll;
    static HollowKnightFlashMode? _flashOverride;
    static HollowKnightFlashMode? _legacyFlashMode;
    static float? _legacyFlashAlpha;
    const int MaximumBenches = 256;
    // The slot the list belongs to, and the one it was last shown for; 0 is none.
    static int benchSlot = -1;
    static int benchListSlot;
    static Action<DualSouls.Mods.TweakActionResult> pendingBenchCompletion;
    static long pendingBenchToken;
    static int pendingBenchGeneration;
    static float pendingBenchDeadline;
    static bool lastAtBench;
    static readonly Dictionary<string, BenchRecord> benches =
        new Dictionary<string, BenchRecord>(StringComparer.Ordinal);

    [Serializable]
    sealed class BenchRecord
    {
        public string scene;
        public string marker;
        public int type;
        public bool facingRight;
    }

    [Serializable]
    sealed class BenchEnvelope
    {
        public int profileId;
        public List<BenchRecord> records = new List<BenchRecord>();
    }

    static string BenchPath(int slot) => Path.Combine(Application.persistentDataPath,
        "dualsouls-recorded-benches", "hollow-knight-profile-" + slot + ".json");

    internal static bool TweaksAvailable =>
        HollowKnightModsRuntime.Current != null &&
        HollowKnightModsRuntime.Current.Session.IsReady;
    internal static bool TweaksMenuVisible =>
        TweaksAvailable && HollowKnightModsRuntime.Current.Session.Menu.IsOpen;
    internal static HollowKnightFlashMode? FlashOverride => _flashOverride;
    internal static HollowKnightFlashMode? LegacyFlashMode => _legacyFlashMode;
    internal static float? LegacyFlashAlpha => _legacyFlashAlpha;
    internal static int SkinStamp => DualSouls.Skins.HollowKnight.Runtime.HollowKnightSkinRuntime.SkinStamp;

    internal static void SetFlashOverride(HollowKnightFlashMode mode)
    {
        switch (mode)
        {
            case HollowKnightFlashMode.Soft:
            case HollowKnightFlashMode.Vanilla:
            case HollowKnightFlashMode.Off:
                _flashOverride = mode;
                return;
            default:
                throw new ArgumentOutOfRangeException(
                    nameof(mode), mode, "Unsupported Hollow Knight flash mode.");
        }
    }

    internal static void SetLegacyFlashMode(
        HollowKnightFlashMode mode,
        float softAlpha)
    {
        if (mode != HollowKnightFlashMode.Soft &&
            mode != HollowKnightFlashMode.Vanilla)
            throw new ArgumentOutOfRangeException(
                nameof(mode), mode, "Unsupported legacy Hollow Knight flash mode.");

        _legacyFlashMode = mode;
        _legacyFlashAlpha = softAlpha;
    }

    internal static void ClearLegacyFlashMode()
    {
        _legacyFlashMode = null;
        _legacyFlashAlpha = null;
    }

    internal static void ClearPresentationOverrides()
    {
        _flashOverride = null;
    }

    internal static void Tick(HKLayout layout, bool debug)
    {
        RecordBench();
        if (Time.unscaledTime < nextJoyPoll) return;
        nextJoyPoll = Time.unscaledTime + 2f;
        try
        {
            string[] names = Input.GetJoystickNames();
            int slot = 1;
            for (int i = 0; i < names.Length; i++)
            {
                if (string.IsNullOrEmpty(names[i])) continue;
                slot = i + 1;
                break;
            }
            if (slot == joySlot) return;
            joySlot = slot;
            joyBase = (KeyCode)((int)KeyCode.Joystick1Button0 +
                                (slot - 1) * 20);
            if (debug)
                Debug.Log("HKDS active pad -> joystick slot " + slot);
        }
        catch { }
    }
    internal static void PushInputSettings(HKLayout layout) { }

    internal static void OpenSkins()
    {
        using (var unity = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
        using (var activity = unity.GetStatic<AndroidJavaObject>("currentActivity"))
        using (var intent = new AndroidJavaObject("android.content.Intent"))
        using (var component = new AndroidJavaObject(
            "android.content.ComponentName",
            activity.Call<string>("getPackageName"),
            "dev.silksong.launcher.skins.ui.SkinsActivity"))
        {
            intent.Call<AndroidJavaObject>("setComponent", component);
            activity.Call("startActivity", intent);
        }
    }

    internal static int OpenBenchTeleport(long operationToken,
        Action<DualSouls.Mods.TweakActionResult> completed)
    {
        if (operationToken <= 0) throw new ArgumentOutOfRangeException(nameof(operationToken));
        if (completed == null) throw new ArgumentNullException(nameof(completed));
        if (pendingBenchCompletion != null)
            throw new InvalidOperationException(
                "Hollow Knight Bench Teleport already has a pending operation.");
        int generation = HollowKnightNativeModsMenu.BenchBindingGeneration;
        pendingBenchToken = operationToken;
        pendingBenchGeneration = generation;
        pendingBenchDeadline = Time.unscaledTime + 120f;
        pendingBenchCompletion = completed;
        try
        {
            HollowKnightNativeModsMenu.OpenBenchTeleportRoute(operationToken, generation);
            return generation;
        }
        catch
        {
            CancelBenchTeleport(operationToken, generation);
            throw;
        }
    }

    internal static void CancelBenchTeleport(long operationToken, int generation)
    {
        if (BenchOperationMatches(operationToken, generation)) RetireBenchOperation();
        // The callback may already be claimed by a typed native call. Reset or
        // timeout must still retire that exact presenter's chooser, never a retry.
        HollowKnightNativeModsMenu.RetireBenchTeleportRoute(operationToken, generation);
    }

    internal static bool BenchOperationMatches(long operationToken, int generation)
    {
        return operationToken > 0 && pendingBenchCompletion != null &&
               pendingBenchToken == operationToken && pendingBenchGeneration == generation;
    }

    // Read-only identities, not mutable BenchRecord objects or fabricated destinations.
    internal static IReadOnlyList<string> RecordedBenchScenes()
    {
        benchListSlot = BenchSlot();
        EnsureBenches(benchListSlot);
        var scenes = new List<string>(Math.Min(benches.Count, MaximumBenches));
        foreach (KeyValuePair<string, BenchRecord> item in benches) {
            if (string.IsNullOrEmpty(item.Key) || item.Value == null ||
                !string.Equals(item.Key, item.Value.scene, StringComparison.Ordinal) ||
                string.IsNullOrEmpty(item.Value.marker)) continue;
            int index = scenes.BinarySearch(item.Key, StringComparer.Ordinal);
            if (index >= 0) continue;
            index = ~index;
            if (index >= MaximumBenches) continue;
            if (scenes.Count == MaximumBenches) scenes.RemoveAt(MaximumBenches - 1);
            scenes.Insert(index, item.Key);
        }
        return scenes.AsReadOnly();
    }

    internal static bool IsBenchRecorded(string scene)
    {
        EnsureBenches(BenchSlot());
        return !string.IsNullOrEmpty(scene) && benches.ContainsKey(scene);
    }

    // Independent lower Map travel has no authority over an upper chooser callback.
    internal static void BenchWarp(string scene)
    {
        EnsureBenches(BenchSlot());
        if (string.IsNullOrEmpty(scene) || !benches.TryGetValue(scene, out BenchRecord record) ||
            record == null || string.IsNullOrEmpty(record.marker) ||
            !string.Equals(scene, record.scene, StringComparison.Ordinal))
            throw new InvalidOperationException("That bench has not been recorded for this profile.");
        GameManager game = GameManager.UnsafeInstance;
        PlayerData player = game != null ? game.playerData : null;
        if (game == null || player == null)
            throw new InvalidOperationException("Hollow Knight is not ready to travel.");
        // Before the first change: a journey that fails or is cut off has still used the tool.
        DualSouls.Saves.SaveMarks.ToolUsed("bench_teleport");
        player.SetBenchRespawn(record.marker, record.scene, record.type, record.facingRight);
        game.ReadyForRespawn(false);
    }

    internal static bool BenchWarp(string scene, long operationToken, int generation)
    {
        if (!BenchOperationMatches(operationToken, generation)) return false;
        if (Time.unscaledTime >= pendingBenchDeadline ||
            !HollowKnightNativeModsMenu.BenchRouteIsCurrent(operationToken, generation))
        {
            CompleteBenchOperation(operationToken, generation,
                DualSouls.Mods.TweakActionResult.Fail("Bench Teleport authority expired."));
            HollowKnightNativeModsMenu.RetireBenchTeleportRoute(operationToken, generation);
            return false;
        }
        Action<DualSouls.Mods.TweakActionResult> completed = pendingBenchCompletion;
        RetireBenchOperation(); // claim once before either typed call can re-enter native menu code
        try
        {
            if (benchListSlot != BenchSlot())
                throw new InvalidOperationException("That list belongs to another profile.");
            BenchWarp(scene); // recheck the live record and use the existing typed game authority
        }
        catch (Exception error)
        {
            completed(DualSouls.Mods.TweakActionResult.Fail(error.GetBaseException().Message));
            throw;
        }
        completed(DualSouls.Mods.TweakActionResult.Ok(DualSouls.Mods.TweakReadback.Text(scene)));
        return true; // typed calls returned; this does NOT claim post-respawn arrival
    }

    internal static void CancelBenchChoice(long operationToken, int generation, string reason)
    {
        CompleteBenchOperation(operationToken, generation,
            DualSouls.Mods.TweakActionResult.Fail(reason));
    }

    static void CompleteBenchOperation(long operationToken, int generation,
        DualSouls.Mods.TweakActionResult result)
    {
        if (!BenchOperationMatches(operationToken, generation)) return;
        Action<DualSouls.Mods.TweakActionResult> completed = pendingBenchCompletion;
        RetireBenchOperation(); // retire before callback, so stale/double events cannot complete twice
        completed(result);
    }

    static void RetireBenchOperation()
    {
        pendingBenchCompletion = null;
        pendingBenchToken = 0;
        pendingBenchGeneration = 0;
        pendingBenchDeadline = 0f;
    }

    static void RecordBench()
    {
        int slot = BenchSlot();
        EnsureBenches(slot);
        if (slot == 0) return;
        GameManager game = GameManager.UnsafeInstance;
        PlayerData player = game != null ? game.playerData : null;
        bool atBench = player != null && player.atBench;
        if (!atBench || lastAtBench)
        {
            lastAtBench = atBench;
            return;
        }
        lastAtBench = true;
        if (string.IsNullOrEmpty(player.respawnScene) ||
            string.IsNullOrEmpty(player.respawnMarkerName)) return;
        benches[player.respawnScene] = new BenchRecord
        {
            scene = player.respawnScene,
            marker = player.respawnMarkerName,
            type = player.respawnType,
            facingRight = player.respawnFacingRight,
        };
        SaveBenches(slot);
    }

    // The picked slot: PlayerData.profileID is 0 for a new game until its first save. None at the title.
    static int BenchSlot()
    {
        GameManager game = GameManager.UnsafeInstance;
        return game == null || game.gameState == GlobalEnums.GameState.MAIN_MENU || game.profileID < 1 ? 0 : game.profileID;
    }

    static void EnsureBenches(int slot)
    {
        if (benchSlot == slot) return;
        benches.Clear();
        benchSlot = slot;
        lastAtBench = false;
        if (slot == 0) return;
        try
        {
            string path = BenchPath(slot);
            if (!File.Exists(path)) return;
            var info = new FileInfo(path);
            if (info.Length <= 0 || info.Length > 512 * 1024)
                throw new InvalidDataException("The recorded-bench sidecar is invalid.");
            BenchEnvelope envelope = JsonUtility.FromJson<BenchEnvelope>(File.ReadAllText(path));
            if (envelope == null || envelope.profileId != slot || envelope.records == null)
                throw new InvalidDataException("The recorded-bench sidecar belongs to another profile.");
            int count = Math.Min(envelope.records.Count, MaximumBenches);
            for (int i = 0; i < count; i++)
            {
                BenchRecord record = envelope.records[i];
                if (record == null || string.IsNullOrEmpty(record.scene) ||
                    string.IsNullOrEmpty(record.marker)) continue;
                benches[record.scene] = record;
            }
        }
        catch (Exception error)
        {
            Debug.LogError("Dual Souls could not load recorded benches: " + error.Message);
            benches.Clear();
        }
    }

    static void SaveBenches(int slot)
    {
        var envelope = new BenchEnvelope { profileId = slot };
        foreach (BenchRecord record in benches.Values)
        {
            if (envelope.records.Count == MaximumBenches) break;
            envelope.records.Add(record);
        }
        try
        {
            string path = BenchPath(slot);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, JsonUtility.ToJson(envelope));
        }
        catch (Exception error)
        {
            Debug.LogError("Dual Souls could not save recorded benches: " + error.Message);
        }
    }

    // The slot was cleared or starts a new game, which has not sat on the old one's benches.
    internal static void ForgetBenches(int slot)
    {
        if (benchSlot == slot) { benches.Clear(); lastAtBench = false; }
        try
        {
            string path = BenchPath(slot);
            if (File.Exists(path)) File.Delete(path);
        }
        catch (Exception error)
        {
            Debug.LogError("Dual Souls could not delete recorded benches: " + error.Message);
        }
    }

    internal static KeyCode JoyBtn(int index)
    {
        return (KeyCode)((int)joyBase + index);
    }
}
