using System;
using System.Collections.Generic;
using DualSouls.Mods.HollowKnight;

internal static class HkStageHooks
{
    internal static void ClearPresentationOverrides() { }
    internal static void SetFlashOverride(HollowKnightFlashMode mode) { }
    internal static void OpenSkins() { }
    internal static void OpenBenchTeleport(Action<DualSouls.Mods.TweakActionResult> completed) { }
    internal static void CancelBenchTeleport() { }
    internal static int OpenBenchTeleport(long token, Action<DualSouls.Mods.TweakActionResult> completed) => 1;
    internal static void CancelBenchTeleport(long token, int generation) { }
}

public sealed class PlayerData
{
    public static PlayerData instance;

    public bool isInvincible;
    public int health;
    public int healthBlue;
    public bool overcharmed;
    public int nailDamage;
    public int nailSmithUpgrades;
    public int charmSlots;
    public int MPCharge;
    public int geo;
    public int geoPool;
    public List<int> equippedCharms = new List<int>();
    public int grimmChildLevel, royalCharmState;
    public int NotchesCounted;
    public bool brokenCharm_23, brokenCharm_24, brokenCharm_25, fragileGreed_unbreakable, fragileStrength_unbreakable;
    public bool equippedCharm_2, equippedCharm_14, equippedCharm_18, equippedCharm_24, equippedCharm_25, equippedCharm_26, equippedCharm_40;
    public int charmCost_1 = 1, charmCost_2 = 1, charmCost_3 = 1, charmCost_4 = 1, charmCost_5 = 1, charmCost_6 = 1, charmCost_7 = 1, charmCost_8 = 1,
        charmCost_9 = 1, charmCost_10 = 1, charmCost_11 = 1, charmCost_12 = 1, charmCost_13 = 1, charmCost_14 = 1, charmCost_15 = 1, charmCost_16 = 1,
        charmCost_17 = 1, charmCost_18 = 1, charmCost_19 = 1, charmCost_20 = 1, charmCost_21 = 1, charmCost_22 = 1, charmCost_23 = 1, charmCost_24 = 2,
        charmCost_25 = 1, charmCost_26 = 1, charmCost_27 = 1, charmCost_28 = 1, charmCost_29 = 1, charmCost_30 = 1, charmCost_31 = 1, charmCost_32 = 1,
        charmCost_33 = 1, charmCost_34 = 1, charmCost_35 = 1, charmCost_36 = 1, charmCost_37 = 1, charmCost_38 = 1, charmCost_39 = 1, charmCost_40 = 1;
    public void EquipCharm(int charm) => equippedCharms.Add(charm);
    public void UnequipCharm(int charm) => equippedCharms.Remove(charm);
    public void CalculateNotchesUsed() => NotchesCounted++;
    readonly Dictionary<string, bool> bools = new Dictionary<string, bool>();
    readonly Dictionary<string, int> ints = new Dictionary<string, int>();
    public bool GetBool(string name) => bools.TryGetValue(name, out bool value) && value;
    public void SetBool(string name, bool value) { if (!Write(name, value)) bools[name] = value; }
    public int GetInt(string name) => ints.TryGetValue(name, out int value) ? value : 0;
    public void SetInt(string name, int value) { if (!Write(name, value)) ints[name] = value; }

    // As the game: a field that exists is written in the save that is loaded now, not in this one.
    static bool Write(string name, object value)
    {
        System.Reflection.FieldInfo field = instance != null ? typeof(PlayerData).GetField(name) : null;
        if (field == null || field.IsStatic) return false;
        field.SetValue(instance, value);
        return true;
    }
}

public sealed class HeroController : UnityEngine.Object
{
    public static HeroController instance;
    public static HeroController UnsafeInstance => instance;

    public float RUN_SPEED;
    public float WALK_SPEED;
    public float NAIL_CHARGE_TIME_DEFAULT = 1.35f, NAIL_CHARGE_TIME_CHARM = 0.75f;
    public bool carefreeShieldEquipped;
    float nailChargeTime = 1.35f;
    public float NailChargeTime => nailChargeTime;
    public int HealthAdded { get; private set; }
    public int SoulAdded { get; private set; }

    public void AddHealth(int amount)
    {
        HealthAdded += amount;
        if (PlayerData.instance != null) PlayerData.instance.health += amount;
    }

    public void AddMPCharge(int amount)
    {
        SoulAdded += amount;
        if (PlayerData.instance != null)
            PlayerData.instance.MPCharge = Math.Min(99, PlayerData.instance.MPCharge + amount);
    }
}

public sealed class GameManager : UnityEngine.Object
{
    public static GameManager UnsafeInstance { get; set; }

    public PlayerData playerData;
    public HeroController hero_ctrl;
    public bool NonGameplayScene;
    public bool IsNonGameplayScene() => NonGameplayScene;
}

public struct HitInstance
{
    public int DamageDealt;
    public float Multiplier;
}

public sealed class HealthManager : UnityEngine.Object
{
    public int hp;
    public bool isDead;

    public void Hit(HitInstance hit)
    {
        HollowKnightOneHitDamagePatch.BeforeHit(this, ref hit);
        if (isDead || hit.DamageDealt <= 0) return;
        hp -= (int)System.MathF.Round(hit.DamageDealt * hit.Multiplier);
        if (hp <= 0) isDead = true;
    }
}

public static class CheatManager
{
    public static bool IsInstaKillEnabled { get; set; }
}

// Both games: writing the game's own scale works out the engine's scale again, never above 1.
public static class TimeManager
{
    static float own = 1f;

    public static float TimeScale
    {
        get => own;
        set
        {
            own = Math.Max(0f, value);
            ModsRuntimeNativeModel.Time.timeScale = Math.Min(own, 1f);
        }
    }
}

public static class PlayMakerFSM
{
    public static List<string> Broadcasts { get; } = new List<string>();

    public static void BroadcastEvent(string eventName)
    {
        Broadcasts.Add(eventName);
    }
}

namespace DualSouls.Mods.HollowKnight
{
    // The Android-only owner of the row, as it is with FAST TRANSITIONS off: a frame counts for its real time.
    // Its real bodies run in ModsRuntimeNativeModel (HollowKnightFastTransitionsTests).
    internal static class HollowKnightGameplayFeatures
    {
        internal static float FadeDelta() => UnityEngine.Time.unscaledDeltaTime;
    }
}

namespace UnityEngine
{
    public static class Time
    {
        public static float unscaledTime, unscaledDeltaTime;
    }

    public class Object
    {
        static int nextIdentity;
        readonly int identity=++nextIdentity;
        public int GetInstanceID() => identity;
    }
}
