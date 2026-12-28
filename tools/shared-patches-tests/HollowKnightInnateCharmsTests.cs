using System;
using DualSouls.Mods.HollowKnight;
using Xunit;

namespace SharedPatches.Tests;

// The charms that a row keeps active: what the game sees while it is on, and that nothing of it stays.
[Collection(HollowKnightGameApiCollection.Name)]
public sealed class HollowKnightInnateCharmsTests : IDisposable
{
    readonly PlayerData _save = new PlayerData();
    readonly HeroController _hero = new HeroController();
    bool _free, _page;

    public HollowKnightInnateCharmsTests()
    {
        PlayerData.instance = _save;
        HeroController.instance = _hero;
    }

    public void Dispose()
    {
        HollowKnightInnateCharms.AllOff();
        HollowKnightInnateCharms.SetCompass(false);
        HollowKnightCharmCosts.Leave(PlayerData.instance);
        PlayerData.instance = null;
        HeroController.instance = null;
    }

    void Tick(PlayerData save = null)
    {
        UnityEngine.Time.unscaledTime += 1f;
        HollowKnightCharmCosts.Tick(save ?? _save, _free, _page);
    }

    // The copy that is written shares the list of charms, as MemberwiseClone does in the game.
    static PlayerData Saved(PlayerData live)
    {
        var copy = new PlayerData();
        foreach (var field in typeof(PlayerData).GetFields())
            if (!field.IsStatic) field.SetValue(copy, field.GetValue(live));
        HollowKnightCharmCosts.Clean(copy);
        return copy;
    }

    // What the page, the presets and the lower page do: the choice is made with everything given back.
    void Wear(int charm, bool on)
    {
        HollowKnightInnateCharms.ReleaseAll(_save);
        typeof(PlayerData).GetField("equippedCharm_" + charm).SetValue(_save, on);
        if (on) _save.EquipCharm(charm); else _save.UnequipCharm(charm);
    }

    [Fact]
    public void ARowGivesTheEffectForNothingAndLeavesThePlayersChoiceAlone()
    {
        HollowKnightInnateCharms.Set("active_steady_body", true);
        Tick();
        Assert.Empty(_save.equippedCharms);
        Assert.True(_save.equippedCharm_14);
        Assert.Equal(0, _save.charmCost_14);
        Assert.True(HollowKnightInnateCharms.IsForced(_save, 14));
        PlayerData saved = Saved(_save);
        Assert.False(saved.equippedCharm_14);
        Assert.Equal(1, saved.charmCost_14);
        Assert.True(_save.equippedCharm_14);

        HollowKnightInnateCharms.Set("active_steady_body", false);
        Tick();
        Assert.False(_save.equippedCharm_14);
        Assert.Equal(1, _save.charmCost_14);
        Assert.False(HollowKnightInnateCharms.Any);
    }

    [Fact]
    public void PresetsKeepTheirCharmWhileItsRowIsOn()
    {
        // A is empty and B has Longnail: A, B, A, B with the row on, then off.
        HollowKnightInnateCharms.Set("active_longnail", true);
        Tick();
        for (int round = 0; round < 2; round++)
        {
            Wear(18, true);
            Assert.Equal(1, _save.charmCost_18);   // what the notches were counted with
            Tick();
            Tick();
            Assert.Equal(new[] { 18 }, _save.equippedCharms);
            Assert.Equal(1, _save.charmCost_18);
            Assert.False(HollowKnightInnateCharms.IsForced(_save, 18));
            if (round == 1) break;
            Wear(18, false);
            Tick();
            Assert.Empty(_save.equippedCharms);
            Assert.True(_save.equippedCharm_18);
            Assert.Equal(0, _save.charmCost_18);
        }
        PlayerData saved = Saved(_save);
        Assert.Equal(new[] { 18 }, saved.equippedCharms);
        Assert.True(saved.equippedCharm_18);
        HollowKnightInnateCharms.Set("active_longnail", false);
        Tick();
        Assert.Equal(new[] { 18 }, _save.equippedCharms);
        Assert.True(_save.equippedCharm_18);
        Assert.Equal(1, _save.charmCost_18);
    }

    [Fact]
    public void TheGamesOwnPageShowsAndChangesThePlayersChoice()
    {
        HollowKnightInnateCharms.Set("active_longnail", true);
        Tick();
        _page = true;
        HollowKnightCharmCosts.Tick(_save, _free, _page);   // at once, not at the next look
        Assert.False(_save.equippedCharm_18);
        Assert.Equal(1, _save.charmCost_18);
        _save.SetBool("equippedCharm_18", true);            // the page's own machine
        _save.EquipCharm(18);
        Tick();
        _page = false;
        HollowKnightCharmCosts.Tick(_save, _free, _page);
        HollowKnightInnateCharms.Set("active_longnail", false);
        Tick();
        Assert.Equal(new[] { 18 }, _save.equippedCharms);
        Assert.True(_save.equippedCharm_18);
        Assert.Equal(1, _save.charmCost_18);
    }

    [Fact]
    public void ACharmThePlayerWearsIsLeftAlone()
    {
        _save.equippedCharms.Add(14);
        _save.equippedCharm_14 = true;
        HollowKnightInnateCharms.Set("active_steady_body", true);
        Tick();
        Assert.Equal(1, _save.charmCost_14);
        Assert.False(HollowKnightInnateCharms.IsForced(_save, 14));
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

    [Theory]
    [InlineData(24, "active_fragile_greed")]
    [InlineData(25, "active_fragile_strength")]
    public void ARepairWhileTheRowIsOnLasts(int charm, string row)
    {
        var broken = typeof(PlayerData).GetField("brokenCharm_" + charm);
        broken.SetValue(_save, true);
        HollowKnightInnateCharms.Set(row, true);
        Tick();
        Assert.True(HollowKnightInnateCharms.IsBroken(_save, charm));
        HollowKnightInnateCharms.Repair(_save, charm);
        Assert.False(HollowKnightInnateCharms.IsBroken(_save, charm));
        Assert.False((bool)broken.GetValue(Saved(_save)));
        HollowKnightInnateCharms.Set(row, false);
        Tick();
        Assert.False((bool)broken.GetValue(_save));
    }

    [Fact]
    public void ACharmMadeUnbreakableWhileItsRowIsOnIsMended()
    {
        _save.brokenCharm_24 = true;
        HollowKnightInnateCharms.Set("active_fragile_greed", true);
        Tick();
        _save.fragileGreed_unbreakable = true;
        Assert.False(Saved(_save).brokenCharm_24);
        HollowKnightInnateCharms.Set("active_fragile_greed", false);
        Tick();
        Assert.False(_save.brokenCharm_24);
    }

    [Fact]
    public void AWornFragileCharmThatBreaksIsBrokenInTheSave()
    {
        Wear(24, true);
        HollowKnightInnateCharms.Set("active_fragile_greed", true);
        Tick();
        Assert.False(HollowKnightInnateCharms.Any);
        _save.brokenCharm_24 = true;   // the game's, at the death
        Tick();
        Assert.False(_save.brokenCharm_24);
        Assert.True(Saved(_save).brokenCharm_24);
        HollowKnightInnateCharms.Set("active_fragile_greed", false);
        Tick();
        Assert.True(_save.brokenCharm_24);
    }

    [Fact]
    public void FreeCharmCostsAreNeverTakenForTheTrueCost()
    {
        _free = true;
        HollowKnightInnateCharms.Set("active_steady_body", true);
        Tick();
        Assert.Equal(0, _save.charmCost_14);
        Assert.Equal(1, Saved(_save).charmCost_14);
        Assert.Equal(1, HollowKnightInnateCharms.TrueCost(_save, 14));
        _free = false;
        Tick();
        Assert.Equal(0, _save.charmCost_14);
        Assert.Equal(2, _save.charmCost_24);
        HollowKnightInnateCharms.Set("active_steady_body", false);
        Tick();
        Assert.Equal(1, _save.charmCost_14);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void ASaveKeepsItsOwnCostsWhenAnotherIsLeft(bool rowOn)
    {
        _free = true;
        if (rowOn) HollowKnightInnateCharms.Set("active_steady_body", true);
        _save.charmCost_36 = 5;
        _save.charmCost_14 = 1;
        Tick();
        var next = new PlayerData { charmCost_36 = 0, charmCost_14 = 3 };
        PlayerData.instance = next;             // loaded already when the first is left
        HollowKnightCharmCosts.Leave(_save);
        Assert.Equal(5, _save.charmCost_36);
        Assert.Equal(1, _save.charmCost_14);
        Tick(next);
        Assert.Equal(0, next.charmCost_14);
        Assert.Equal(0, Saved(next).charmCost_36);
        Assert.Equal(3, Saved(next).charmCost_14);
        _free = false;
        HollowKnightInnateCharms.Set("active_steady_body", false);
        Tick(next);
        Assert.Equal(0, next.charmCost_36);
        Assert.Equal(3, next.charmCost_14);
    }

    // The game changes the cost in the save that is being played, while every charm is free.
    [Theory]
    [InlineData(36, 5, 0, false)]    // Kingsoul becomes Void Heart
    [InlineData(36, 5, 0, true)]
    [InlineData(40, 2, 3, false)]    // Grimmchild becomes Carefree Melody
    [InlineData(40, 2, 3, true)]
    public void ACostThatTheGameChangesMeanwhileIsTheTrueOne(int charm, int before, int after, bool lookedSince)
    {
        var cost = typeof(PlayerData).GetField("charmCost_" + charm);
        _save.royalCharmState = 3;
        cost.SetValue(_save, before);
        _free = true;
        Tick();
        Assert.Equal(0, cost.GetValue(_save));
        Assert.Equal(before, cost.GetValue(Saved(_save)));

        if (charm == 36) _save.royalCharmState = 4;
        cost.SetValue(_save, after);
        if (lookedSince) { Tick(); Assert.Equal(0, cost.GetValue(_save)); }
        Assert.Equal(after, cost.GetValue(Saved(_save)));
        _free = false;
        Tick();
        Assert.Equal(after, cost.GetValue(_save));
        Assert.Equal(after, cost.GetValue(Saved(_save)));
    }

    [Fact]
    public void LeavingASaveKeepsTheCostThatTheGameChanged()
    {
        _save.royalCharmState = 3;
        _save.charmCost_36 = 5;
        _free = true;
        Tick();
        _save.royalCharmState = 4;
        _save.charmCost_36 = 0;
        HollowKnightCharmCosts.Leave(_save);
        Assert.Equal(0, _save.charmCost_36);
        Assert.Equal(1, _save.charmCost_14);
    }

    [Fact]
    public void AnotherSaveIsNotTouchedWhenTheFirstIsLeft()
    {
        HollowKnightInnateCharms.SetCompass(true);
        Tick();
        var next = new PlayerData { equippedCharm_2 = true };
        next.equippedCharms.Add(2);
        PlayerData.instance = next;
        HollowKnightCharmCosts.Leave(_save);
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
