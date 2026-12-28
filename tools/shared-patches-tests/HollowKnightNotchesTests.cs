using System;
using DualSouls.Mods.HollowKnight;
using Xunit;

namespace SharedPatches.Tests;

// UNLIMITED NOTCHES and the item picker's edits of the same count.
public sealed class HollowKnightNotchesTests : IDisposable
{
    readonly PlayerData _save = new PlayerData { charmSlots = 3 };

    public HollowKnightNotchesTests() => HollowKnightNotches.Tick(_save, true);

    public void Dispose() => HollowKnightNotches.Leave(_save);

    static int Saved(PlayerData live)
    {
        var copy = new PlayerData { charmSlots = live.charmSlots };
        if (HollowKnightNotches.Held(live)) HollowKnightNotches.Clean(copy);
        return copy.charmSlots;
    }

    [Theory]
    [InlineData(5, false)]
    [InlineData(5, true)]
    [InlineData(4, false)]
    [InlineData(4, true)]
    [InlineData(2, false)]
    [InlineData(2, true)]
    public void AnEditWhileTheRowIsOnStaysInTheSave(int count, bool lookedSince)
    {
        Assert.Equal(3, HollowKnightNotches.Of(_save));
        HollowKnightNotches.Set(_save, count);
        if (lookedSince) HollowKnightNotches.Tick(_save, true);
        Assert.Equal(99, _save.charmSlots);
        Assert.Equal(count, HollowKnightNotches.Of(_save));
        Assert.Equal(count, Saved(_save));
        HollowKnightNotches.Tick(_save, false);
        Assert.Equal(count, _save.charmSlots);
        Assert.Equal(count, Saved(_save));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ANotchFromTheGameCountsOnce(bool lookedSince)
    {
        _save.charmSlots++;
        if (lookedSince) HollowKnightNotches.Tick(_save, true);
        Assert.Equal(4, Saved(_save));
        Assert.Equal(4, HollowKnightNotches.Of(_save));
        HollowKnightNotches.Set(_save, HollowKnightNotches.Of(_save) + 1);
        HollowKnightNotches.Tick(_save, true);
        Assert.Equal(5, Saved(_save));
        HollowKnightNotches.Tick(_save, false);
        Assert.Equal(5, _save.charmSlots);
    }

    [Fact]
    public void AnotherSaveKeepsItsOwnCount()
    {
        var next = new PlayerData { charmSlots = 7 };
        Assert.Equal(7, HollowKnightNotches.Of(next));
        HollowKnightNotches.Leave(_save);
        HollowKnightNotches.Tick(next, true);
        Assert.Equal(3, _save.charmSlots);
        Assert.Equal(7, Saved(next));
        HollowKnightNotches.Leave(next);
        Assert.Equal(7, next.charmSlots);
        HollowKnightNotches.Set(next, 8);
        Assert.Equal(8, next.charmSlots);
    }
}
