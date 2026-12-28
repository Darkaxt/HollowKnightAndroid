using System;
using System.Collections.Generic;
using DualSouls.Mods.HollowKnight;
using Xunit;

namespace SharedPatches.Tests;

// The charms that a row keeps active: what the game sees while it is on, and that nothing of it stays.
[Collection(HollowKnightGameApiCollection.Name)]
public sealed class HollowKnightInnateCharmsTests : IDisposable
{
    readonly PlayerData _save = new PlayerData();
    readonly HeroController _hero = new HeroController();
    int[] _freeCosts;

    public HollowKnightInnateCharmsTests()
    {
        PlayerData.instance = _save;
        HeroController.instance = _hero;
    }

    public void Dispose()
    {
        HollowKnightInnateCharms.AllOff();
        HollowKnightInnateCharms.SetCompass(false);
        HollowKnightInnateCharms.ReleaseAll(PlayerData.instance, null);
        PlayerData.instance = null;
        HeroController.instance = null;
    }

    void Tick(PlayerData save = null)
    {
        UnityEngine.Time.unscaledTime += 1f;
        HollowKnightInnateCharms.Tick(save ?? _save, _freeCosts);
    }

    static PlayerData Saved(PlayerData live)
    {
        var copy = new PlayerData
        {
            equippedCharms = new List<int>(live.equippedCharms),
            equippedCharm_14 = live.equippedCharm_14, charmCost_14 = live.charmCost_14,
            equippedCharm_24 = live.equippedCharm_24, charmCost_24 = live.charmCost_24, brokenCharm_24 = live.brokenCharm_24,
        };
        HollowKnightInnateCharms.Clean(copy);
        return copy;
    }

    [Fact]
    public void ARowWearsItsCharmForNothingAndGivesEverythingBack()
    {
        HollowKnightInnateCharms.Set("active_steady_body", true);
        Tick();
        Assert.Equal(new[] { 14 }, _save.equippedCharms);
        Assert.True(_save.equippedCharm_14);
        Assert.Equal(0, _save.charmCost_14);
        Assert.True(HollowKnightInnateCharms.IsForced(14));
        PlayerData saved = Saved(_save);
        Assert.Empty(saved.equippedCharms);
        Assert.False(saved.equippedCharm_14);
        Assert.Equal(1, saved.charmCost_14);

        HollowKnightInnateCharms.Set("active_steady_body", false);
        Tick();
        Assert.Empty(_save.equippedCharms);
        Assert.False(_save.equippedCharm_14);
        Assert.Equal(1, _save.charmCost_14);
        Assert.False(HollowKnightInnateCharms.Any);
    }

    [Fact]
    public void ACharmThePlayerWearsIsLeftAlone()
    {
        _save.equippedCharms.Add(14);
        _save.equippedCharm_14 = true;
        HollowKnightInnateCharms.Set("active_steady_body", true);
        Tick();
        Assert.Equal(1, _save.charmCost_14);
        Assert.False(HollowKnightInnateCharms.IsForced(14));
        HollowKnightInnateCharms.Set("active_steady_body", false);
        Tick();
        Assert.Equal(new[] { 14 }, _save.equippedCharms);
        Assert.True(_save.equippedCharm_14);
    }

    [Fact]
    public void ABrokenFragileCharmWorksWhileItsRowIsOnAndIsStillBrokenInTheSave()
    {
        _save.brokenCharm_24 = true;
        HollowKnightInnateCharms.Set("active_fragile_greed", true);
        Tick();
        Assert.False(_save.brokenCharm_24);
        Assert.True(Saved(_save).brokenCharm_24);
        HollowKnightInnateCharms.Set("active_fragile_greed", false);
        Tick();
        Assert.True(_save.brokenCharm_24);
    }

    [Fact]
    public void ADeathDoesNotBreakAFragileCharmThatWasOnlyWornByItsRow()
    {
        HollowKnightInnateCharms.Set("active_fragile_greed", true);
        Tick();
        _save.brokenCharm_24 = true;   // the game's, at the death
        Assert.False(Saved(_save).brokenCharm_24);
        Tick();
        Assert.False(_save.brokenCharm_24);
        _save.brokenCharm_24 = true;
        HollowKnightInnateCharms.Set("active_fragile_greed", false);
        Tick();
        Assert.False(_save.brokenCharm_24);
    }

    [Fact]
    public void FreeCharmCostsAreNeverTakenForTheTrueCost()
    {
        _freeCosts = new int[40];
        _freeCosts[13] = 1;
        _save.charmCost_14 = 0;
        HollowKnightInnateCharms.Set("active_steady_body", true);
        Tick();
        Assert.Equal(1, Saved(_save).charmCost_14);
        Assert.Equal(1, HollowKnightInnateCharms.TrueCost(_save, 14));
        _freeCosts = null;
        HollowKnightInnateCharms.Set("active_steady_body", false);
        Tick();
        Assert.Equal(1, _save.charmCost_14);
    }

    [Fact]
    public void AnotherSaveIsNotTouchedWhenTheFirstIsLeft()
    {
        HollowKnightInnateCharms.SetCompass(true);
        Tick();
        var next = new PlayerData { equippedCharm_2 = true, charmCost_2 = 1 };
        next.equippedCharms.Add(2);
        PlayerData.instance = next;
        HollowKnightInnateCharms.ReleaseAll(_save, null);
        Assert.False(_save.equippedCharm_2);
        Assert.True(next.equippedCharm_2);
        Tick(next);
        Assert.False(HollowKnightInnateCharms.Any);
        Assert.Equal(new[] { 2 }, next.equippedCharms);
    }

    [Fact]
    public void NailmastersGloryChargesFasterOnlyWhileOn()
    {
        HollowKnightInnateCharms.Set("active_nailmasters_glory", true);
        Tick();
        Assert.Equal(_hero.NAIL_CHARGE_TIME_CHARM, _hero.NailChargeTime);
        HollowKnightInnateCharms.Set("active_nailmasters_glory", false);
        Tick();
        Assert.Equal(_hero.NAIL_CHARGE_TIME_DEFAULT, _hero.NailChargeTime);
    }

    [Fact]
    public void CarefreeMelodyNeedsNoCharmAndThePlayersOwnStays()
    {
        HollowKnightInnateCharms.Set("active_carefree_melody", true);
        Tick();
        Assert.True(_hero.carefreeShieldEquipped);
        Assert.Empty(_save.equippedCharms);
        HollowKnightInnateCharms.Set("active_carefree_melody", false);
        Assert.False(_hero.carefreeShieldEquipped);

        _save.equippedCharm_40 = true;
        _save.grimmChildLevel = 5;
        HollowKnightInnateCharms.Set("active_carefree_melody", true);
        Tick();
        HollowKnightInnateCharms.Set("active_carefree_melody", false);
        Assert.True(_hero.carefreeShieldEquipped);
    }
}
