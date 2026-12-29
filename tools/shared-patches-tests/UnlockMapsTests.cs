using System;
using System.Linq;
using System.Reflection;
using Native = ModsRuntimeNativeModel;
using Silk = ModsRuntimeNativeModel.SilksongMaps;
using Xunit;

namespace SharedPatches.Tests;

/// <summary>#188: a map AUTO MAP is only holding becomes the player's own, and the answer says so.</summary>
[Collection("Mods runtime native model")]
public sealed class UnlockMapsTests : IDisposable
{
    public UnlockMapsTests() => Native.HollowKnightGameplayFeatures.RestoreAll();
    public void Dispose() => Native.HollowKnightGameplayFeatures.RestoreAll();

    [Fact]
    public void HollowKnightKeepsABorrowedMapThatWasUnlocked()
    {
        var game = new Native.GameManager();
        var player = new Native.PlayerData();
        Native.HollowKnightGameplayFeatures.MapTick(game, player, true);
        Assert.True(player.mapCrossroads);
        Native.HollowKnightGameplayFeatures.MapTick(game, player, false);
        Assert.False(player.mapCrossroads);   // only borrowed

        // All but the borrowed one are owned already.
        foreach (FieldInfo field in Areas(typeof(Native.PlayerData), "map", "")) field.SetValue(player, field.Name != "mapCrossroads");
        player.hasMap = true;
        Native.HollowKnightGameplayFeatures.MapTick(game, player, true);
        Assert.Equal("All maps unlocked", Native.HollowKnightMapCheat.Run("unlock_maps", player));
        Native.HollowKnightGameplayFeatures.MapTick(game, player, false);
        Assert.True(player.hasMap);
        Assert.All(Areas(typeof(Native.PlayerData), "map", ""), field => Assert.True((bool)field.GetValue(player), field.Name));
        Assert.Equal("All maps unlocked", Native.HollowKnightMapCheat.Run("unlock_maps", player));   // again
    }

    [Fact]
    public void SilksongKeepsABorrowedMapThatWasUnlocked()
    {
        var game = new Silk.GameManager();
        var player = new Silk.PlayerData();
        Silk.SilksongAutoMap.Tick(game, player, true);
        Assert.True(player.HasGreymoorMap);
        Silk.SilksongAutoMap.Tick(game, player, false);
        Assert.False(player.HasGreymoorMap);

        foreach (FieldInfo field in Areas(typeof(Silk.PlayerData), "Has", "Map")) field.SetValue(player, field.Name != "HasGreymoorMap");
        Silk.SilksongAutoMap.Tick(game, player, true);
        Assert.Equal("All maps unlocked", Silk.SilksongMapCheat.Run("unlock_maps", player));
        Silk.SilksongAutoMap.Tick(game, player, false);
        Assert.All(Areas(typeof(Silk.PlayerData), "Has", "Map"), field => Assert.True((bool)field.GetValue(player), field.Name));
        Assert.Equal("All maps unlocked", Silk.SilksongMapCheat.Run("unlock_maps", player));
    }

    static FieldInfo[] Areas(Type data, string start, string end)
    {
        FieldInfo[] areas = data.GetFields().Where(field => field.FieldType == typeof(bool) && field.Name != "mapUpdateQueued" &&
            field.Name.StartsWith(start, StringComparison.Ordinal) && field.Name.EndsWith(end, StringComparison.Ordinal)).ToArray();
        Assert.True(areas.Length >= 14);
        return areas;
    }
}
