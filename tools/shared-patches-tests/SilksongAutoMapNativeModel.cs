using System;
using System.Collections.Generic;

// Silksong's side of AUTO MAP and UNLOCK ALL MAPS. The bodies are the complete production ones
// (generate_mods_runtime_fixture.py); this is what they ask of the game.
namespace ModsRuntimeNativeModel.SilksongMaps;

public enum MapZone { NONE, GREYMOOR }

public sealed class GameManager
{
    public string sceneName = "Greymoor_01";
    public MapZone Zone = MapZone.GREYMOOR;
    public MapZone GetCurrentMapZoneEnum() => Zone;
}

public sealed class PlayerData
{
    public bool mapUpdateQueued;
    public List<string> scenesMapped = new();
    public bool HasMossGrottoMap, HasWildsMap, HasBoneforestMap, HasDocksMap, HasGreymoorMap,
        HasBellhartMap, HasShellwoodMap, HasCrawlMap, HasHuntersNestMap, HasJudgeStepsMap,
        HasDustpensMap, HasSlabMap, HasPeakMap, HasCitadelUnderstoreMap, HasCoralMap,
        HasSwampMap, HasCloverMap, HasAbyssMap, HasHangMap, HasSongGateMap,
        HasWardMap, HasCogMap, HasLibraryMap, HasCradleMap, HasArboriumMap,
        HasAqueductMap, HasWeavehomeMap;
    // As the woven game: the owner of the borrowed flags hears of it first.
    public void SetBool(string field, bool value)
    {
        SilksongAutoMap.BeforeAuthoritativeBoolSet(this, field, value);
        typeof(PlayerData).GetField(field).SetValue(this, value);
    }
}

// The tool slots share the hook; they are not held here.
internal static class SilksongExtraSlots
{
    public static void BeforeAuthoritativeBoolSet(string boolName) { }
}

internal static partial class SilksongAutoMap
{
    static PlayerData owner;
    static readonly HashSet<string> mappedScenesOwned = new(StringComparer.Ordinal);
    static readonly List<string> mappedScenesUnderAuthoritativeUpdate = new();
    static readonly Dictionary<string, bool> mapFlagsOwned = new(StringComparer.Ordinal);
    public static void Tick(GameManager game, PlayerData player, bool enabled)
    {
        if (!ReferenceEquals(owner, player)) { RestoreMap(owner); owner = player; }
        MaintainAutoMap(game, player, enabled);
    }
}
