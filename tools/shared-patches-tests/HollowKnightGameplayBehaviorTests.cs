using DualSouls.Mods;
using DualSouls.Mods.HollowKnight;
using Xunit;

namespace SharedPatches.Tests;

[CollectionDefinition(Name, DisableParallelization = true)]
public sealed class HollowKnightGameApiCollection
{
    public const string Name = "Hollow Knight game API";
}

[Collection(HollowKnightGameApiCollection.Name)]
public sealed class HollowKnightGameplayBehaviorTests : System.IDisposable
{
    public HollowKnightGameplayBehaviorTests()
    {
        ResetGame();
    }

    [Theory]
    [InlineData("damage_cap", "on")]
    [InlineData("one_hit_kills", "on")]
    [InlineData("one_hit_kills", "bosses_too")]
    [InlineData("keep_geo_on_death", "on")]
    [InlineData("journal_one_kill", "on")]
    [InlineData("geo_multiplier", "x2")]
    [InlineData("auto_map", "on")]
    public void MissingNativeWeaveCannotAdvertiseOrAcceptRequiredRow(string id, string value)
    {
        DualSoulsHollowKnightHookGate.Mask = 0;
        try
        {
            var api = new HollowKnightGameTweakApi();
            var adapter = new HollowKnightTweakAdapter(api);
            Assert.False(System.Linq.Enumerable.Single(adapter.Descriptors, r => r.Id == id).IsAvailable);
            var result = adapter.Apply(id,value);
            Assert.False(result.Success); Assert.False(result.Pending);
            Assert.False(api.Readback(id).Success);
            Assert.Empty(adapter.TickWithOutcomes());
        }
        finally { DualSoulsHollowKnightHookGate.Mask = 127; }
    }

    static readonly string[] RequiredRows =
    {
        "damage_cap", "one_hit_kills", "keep_geo_on_death",
        "journal_one_kill", "geo_multiplier", "auto_map"
    };

    [Theory]
    [InlineData(1)] [InlineData(2)] [InlineData(4)]
    [InlineData(8)] [InlineData(16)] [InlineData(32)] [InlineData(64)]
    [InlineData(126)] [InlineData(125)] [InlineData(123)]
    [InlineData(119)] [InlineData(111)] [InlineData(95)]
    [InlineData(63)] [InlineData(255)] [InlineData(-1)]
    public void IncompleteOrUnknownProofRejectsEveryRequiredRow(int mask)
    {
        DualSoulsHollowKnightHookGate.Mask = mask;
        AssertRequiredRows(new HollowKnightGameTweakApi(), false);
        Assert.Equal(1, DualSoulsHollowKnightHookGate.Reads);
    }

    [Fact]
    public void ThrowingProofFailsClosedAndIsNotRetriedWithinGeneration()
    {
        DualSoulsHollowKnightHookGate.FailRead = true;
        var api = new HollowKnightGameTweakApi();
        AssertRequiredRows(api, false);
        DualSoulsHollowKnightHookGate.FailRead = false;
        AssertRequiredRows(api, false);
        Assert.Equal(1, DualSoulsHollowKnightHookGate.Reads);
        AssertRequiredRows(new HollowKnightGameTweakApi(), true);
        Assert.Equal(2, DualSoulsHollowKnightHookGate.Reads);
    }

    [Fact]
    public void CompleteProofIsCachedExactlyOncePerApiGeneration()
    {
        var api = new HollowKnightGameTweakApi();
        AssertRequiredRows(api, true);
        DualSoulsHollowKnightHookGate.Mask = 0;
        AssertRequiredRows(api, true);
        Assert.Equal(1, DualSoulsHollowKnightHookGate.Reads);
        var unavailable = new HollowKnightGameTweakApi();
        AssertRequiredRows(unavailable, false);
        DualSoulsHollowKnightHookGate.Mask = 127;
        AssertRequiredRows(unavailable, false);
        Assert.Equal(2, DualSoulsHollowKnightHookGate.Reads);
    }

    static void AssertRequiredRows(HollowKnightGameTweakApi api, bool available)
    {
        var adapter = new HollowKnightTweakAdapter(api);
        foreach (string id in RequiredRows)
        {
            Assert.Equal(available, api.IsHookAvailable(id));
            Assert.Equal(available, System.Linq.Enumerable.Single(
                adapter.Descriptors, r => r.Id == id).IsAvailable);
            Assert.Equal(available, api.Readback(id).Success);
            if (!available)
            {
                var result = adapter.Apply(id, id == "geo_multiplier" ? "x2" : "on");
                Assert.False(result.Success);
                Assert.False(result.Pending);
            }
        }
        api.TickGameplay();
        Assert.Empty(adapter.TickWithOutcomes());
    }

    [Theory]
    [InlineData("damage_cap")] [InlineData("one_hit_kills")]
    [InlineData("keep_geo_on_death")] [InlineData("journal_one_kill")]
    [InlineData("geo_multiplier")] [InlineData("auto_map")]
    public void DirectEnableNeedsProofButOffAndBaselineCleanupRemainSafe(string id)
    {
        DualSoulsHollowKnightHookGate.Mask = 0;
        var api = new HollowKnightGameTweakApi();
        api.CaptureBaseline();
        void Set(bool on)
        {
            switch (id)
            {
                case "damage_cap": api.SetDamageCap(on); break;
                case "one_hit_kills": api.SetOneHitKills(on ? OneHitMode.Regular : OneHitMode.Off); break;
                case "keep_geo_on_death": api.SetKeepGeoOnDeath(on); break;
                case "journal_one_kill": api.SetJournalOneKill(on); break;
                case "geo_multiplier": api.SetGeoMultiplier(on ? 2 : 1); break;
                case "auto_map": api.SetAutoMap(on); break;
            }
        }
        Assert.Throws<System.InvalidOperationException>(() => Set(true));
        Set(false);
        api.RestoreBaseline();
        Assert.False(HollowKnightGameplayHooks.DamageCapEnabled);
        Assert.False(HollowKnightGameplayHooks.KeepGeoEnabled);
        Assert.False(HollowKnightGameplayHooks.JournalOneKillEnabled);
        Assert.Equal(1, HollowKnightGameplayHooks.GeoMultiplier);
        Assert.False(api.Readback(id).Success);
        Assert.Equal(1, DualSoulsHollowKnightHookGate.Reads);
    }

    [Fact]
    public void BenchRouteOwnerPublishesCorrelatedTimeoutInsteadOfRemainingPending()
    {
        LoadSave();
        var api = new HollowKnightGameTweakApi();
        UnityEngine.Time.unscaledTime = 10f;
        api.OpenBenchTeleport(71);

        UnityEngine.Time.unscaledTime = 129.99f;
        api.TickGameplay();
        Assert.Empty(api.DrainCompletedOperations());

        UnityEngine.Time.unscaledTime = 130f;
        api.TickGameplay();
        TweakAdapterCompletion completion = Assert.Single(
            api.DrainCompletedOperations());
        Assert.Equal("bench_teleport", completion.RowId);
        Assert.Equal(71, completion.OperationToken);
        Assert.False(completion.Result.Success);
        Assert.Contains("timed out", completion.Result.Error, System.StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SaveBoundActionsRefuseWithoutALoadedSave(bool titleScene)
    {
        if (titleScene) LoadSave().NonGameplayScene = true;
        var api = new HollowKnightGameTweakApi();

        Assert.Throws<System.InvalidOperationException>(() => api.OpenBenchTeleport(5));
        Assert.Throws<System.InvalidOperationException>(() => api.SaveState());
        Assert.Throws<System.InvalidOperationException>(() => api.LoadState(6));
        Assert.Empty(api.DrainCompletedOperations());
    }

    [Fact]
    public void NailReadbackReportsTheGameValueWhenItDiverges()
    {
        GameManager game = LoadSave();
        var api = new HollowKnightGameTweakApi();
        api.SetNailDamageMultiplier(2);
        TweakActionResult applied = api.Readback("nail_damage");
        Assert.True(applied.Success);
        Assert.Equal("x2", applied.Readback.Value);

        game.playerData.nailDamage = 7;
        TweakActionResult diverged = api.Readback("nail_damage");
        Assert.False(diverged.Success);
        Assert.Contains("is 7", diverged.Error, System.StringComparison.Ordinal);
    }

    [Fact]
    public void ReadbackOnTheTitleScreenReportsTheConfiguredValue()
    {
        var api = new HollowKnightGameTweakApi();
        api.SetNailDamageMultiplier(3);
        TweakActionResult configured = api.Readback("nail_damage");
        Assert.True(configured.Success);
        Assert.Equal("x3", configured.Readback.Value);
    }

    static GameManager LoadSave()
    {
        var player = new PlayerData { health = 5, nailDamage = 5 };
        var hero = new HeroController { RUN_SPEED = 8f, WALK_SPEED = 4f };
        PlayerData.instance = player;
        HeroController.instance = hero;
        var game = new GameManager { playerData = player, hero_ctrl = hero };
        GameManager.UnsafeInstance = game;
        return game;
    }

    [Fact]
    public void SharedBaselineRestoreRevertsEveryOwnedGameplayMutation()
    {
        var player = new PlayerData
        {
            health = 5,
            isInvincible = false,
            nailSmithUpgrades = 1,
            nailDamage = 9,
            MPCharge = 99,
        };
        var hero = new HeroController { RUN_SPEED = 8f, WALK_SPEED = 4f };
        PlayerData.instance = player;
        HeroController.instance = hero;
        GameManager.UnsafeInstance = new GameManager { playerData = player, hero_ctrl = hero };
        CheatManager.IsInstaKillEnabled = false;
        var api = new HollowKnightGameTweakApi();
        api.CaptureBaseline();

        api.SetDamageMode(HollowKnightDamageMode.Invincible);
        api.SetNailDamageMultiplier(3);
        api.SetOneHitKills(OneHitMode.BossesToo);
        api.SetRunSpeedMultiplier(1.5f);
        api.SetUnlimitedSoul(true);
        Assert.True(player.isInvincible);
        Assert.Equal(27, player.nailDamage);
        Assert.False(CheatManager.IsInstaKillEnabled);
        Assert.Equal(12f, hero.RUN_SPEED);

        api.RestoreBaseline();
        Assert.False(player.isInvincible);
        Assert.Equal(9, player.nailDamage);
        Assert.False(CheatManager.IsInstaKillEnabled);
        Assert.Equal(8f, hero.RUN_SPEED);
        Assert.Equal(4f, hero.WALK_SPEED);

        var postRestoreTarget = new HealthManager { hp = 20 };
        postRestoreTarget.Hit(new HitInstance { DamageDealt = 5, Multiplier = 1f });
        Assert.Equal(15, postRestoreTarget.hp);

        player.MPCharge = 20;
        api.TickGameplay();
        Assert.Equal(20, player.MPCharge);
    }

    [Fact]
    public void DamageReceivedRefundsNormalMaskLossButNotDeathOrScriptedDrain()
    {
        var player = new PlayerData { health = 5 };
        var hero = new HeroController();
        PlayerData.instance = player;
        HeroController.instance = hero;
        GameManager.UnsafeInstance = new GameManager { playerData = player, hero_ctrl = hero };
        var api = new HollowKnightGameTweakApi();

        api.SetDamageMode(HollowKnightDamageMode.NoMaskLoss);
        player.isInvincible = true;
        api.TickGameplay();
        Assert.True(player.isInvincible);

        player.isInvincible = false;
        player.health = 3;
        api.TickGameplay();
        Assert.Equal(5, player.health);
        Assert.Equal(2, hero.HealthAdded);

        player.health = 0;
        api.TickGameplay();
        Assert.Equal(0, player.health);

        player.health = 8;
        api.TickGameplay();
        player.health = 3;
        api.TickGameplay();
        Assert.Equal(3, player.health);
    }

    [Fact]
    public void DamageReceivedRestoresExactInvincibilityBaselineAcrossPlayerReplacement()
    {
        var first = new PlayerData { health = 5, isInvincible = false };
        var firstHero = new HeroController();
        PlayerData.instance = first;
        HeroController.instance = firstHero;
        GameManager.UnsafeInstance = new GameManager { playerData = first, hero_ctrl = firstHero };
        var api = new HollowKnightGameTweakApi();

        api.SetDamageMode(HollowKnightDamageMode.Invincible);
        Assert.True(first.isInvincible);

        var replacement = new PlayerData { health = 7, isInvincible = true };
        PlayerData.instance = replacement;
        GameManager.UnsafeInstance.playerData = replacement;
        api.TickGameplay();
        Assert.False(first.isInvincible);
        Assert.True(replacement.isInvincible);

        api.RestoreDamageMode();
        Assert.True(replacement.isInvincible);
    }

    [Fact]
    public void NailDamageRecomputesSmithUpgradeAndRestoresExactLiveBaseline()
    {
        var first = new PlayerData { nailSmithUpgrades = 1, nailDamage = 9 };
        PlayerData.instance = first;
        GameManager.UnsafeInstance = new GameManager { playerData = first };
        var api = new HollowKnightGameTweakApi();

        api.SetNailDamageMultiplier(2);
        Assert.Equal(18, first.nailDamage);

        first.nailSmithUpgrades = 2;
        first.nailDamage = 13;
        api.TickGameplay();
        Assert.Equal(26, first.nailDamage);

        var replacement = new PlayerData { nailSmithUpgrades = 3, nailDamage = 17 };
        PlayerData.instance = replacement;
        GameManager.UnsafeInstance.playerData = replacement;
        api.TickGameplay();
        Assert.Equal(13, first.nailDamage);
        Assert.Equal(34, replacement.nailDamage);

        api.RestoreNailDamage();
        Assert.Equal(17, replacement.nailDamage);
        Assert.All(PlayMakerFSM.Broadcasts, item => Assert.Equal("UPDATE NAIL DAMAGE", item));
    }

    [Fact]
    public void ASmithUpgradeJustBeforeTheRowGoesOffIsKept()
    {
        var player = new PlayerData { nailSmithUpgrades = 1, nailDamage = 9 };
        PlayerData.instance = player;
        GameManager.UnsafeInstance = new GameManager { playerData = player };
        var api = new HollowKnightGameTweakApi();
        api.SetNailDamageMultiplier(2);
        player.nailSmithUpgrades = 2;
        player.nailDamage += 4;
        api.RestoreNailDamage();
        Assert.Equal(13, player.nailDamage);
    }

    [Fact]
    public void OneHitKillsOnlyEligibleRegularEnemiesAndResetsClassificationOnDisable()
    {
        CheatManager.IsInstaKillEnabled = false;
        var api = new HollowKnightGameTweakApi();

        api.SetOneHitKills(OneHitMode.Regular);
        Assert.False(CheatManager.IsInstaKillEnabled);

        var ignored = new HealthManager { hp = 20 };
        ignored.Hit(new HitInstance { DamageDealt = 0, Multiplier = 1f });
        Assert.Equal(20, ignored.hp);
        Assert.False(ignored.isDead);

        var regular = new HealthManager { hp = 20 };
        var boss = new HealthManager { hp = 200 };
        var hit = new HitInstance { DamageDealt = 5, Multiplier = 1f };
        regular.Hit(hit);
        boss.Hit(hit);
        Assert.True(regular.isDead);
        Assert.Equal(195, boss.hp);
        Assert.False(boss.isDead);

        boss.Hit(hit);
        Assert.Equal(190, boss.hp);
        Assert.False(boss.isDead);

        api.RestoreOneHitKills();
        var disabledTarget = new HealthManager { hp = 20 };
        disabledTarget.Hit(hit);
        Assert.Equal(15, disabledTarget.hp);
        Assert.False(disabledTarget.isDead);

        api.SetOneHitKills(OneHitMode.Regular);
        disabledTarget.Hit(hit);
        Assert.True(disabledTarget.isDead);

        // A boss that is nearly beaten is still a boss, until bosses are included (#161).
        boss.hp = 200;
        boss.Hit(hit);
        boss.hp = 10;
        boss.Hit(hit);
        Assert.Equal(5, boss.hp);
        api.SetOneHitKills(OneHitMode.BossesToo);
        boss.Hit(hit);
        Assert.True(boss.isDead);
        api.RestoreOneHitKills();

        CheatManager.IsInstaKillEnabled = true;
        api.SetOneHitKills(OneHitMode.Regular);
        api.RestoreOneHitKills();
        Assert.True(CheatManager.IsInstaKillEnabled);
    }

    [Fact]
    public void RunSpeedRestoresEachHeroExactBaselineAcrossReplacement()
    {
        var first = new HeroController { RUN_SPEED = 8f, WALK_SPEED = 4f };
        HeroController.instance = first;
        var api = new HollowKnightGameTweakApi();

        api.SetRunSpeedMultiplier(1.25f);
        Assert.Equal(10f, first.RUN_SPEED);
        Assert.Equal(5f, first.WALK_SPEED);

        var replacement = new HeroController { RUN_SPEED = 12f, WALK_SPEED = 6f };
        HeroController.instance = replacement;
        api.TickGameplay();
        Assert.Equal(8f, first.RUN_SPEED);
        Assert.Equal(4f, first.WALK_SPEED);
        Assert.Equal(15f, replacement.RUN_SPEED);
        Assert.Equal(7.5f, replacement.WALK_SPEED);

        api.RestoreRunSpeed();
        Assert.Equal(12f, replacement.RUN_SPEED);
        Assert.Equal(6f, replacement.WALK_SPEED);
    }

    [Fact]
    public void UnlimitedSoulUsesNormalRefillPathAndStopsExactlyWhenDisabled()
    {
        var player = new PlayerData { health = 5, MPCharge = 30 };
        var hero = new HeroController();
        PlayerData.instance = player;
        HeroController.instance = hero;
        GameManager.UnsafeInstance = new GameManager { playerData = player, hero_ctrl = hero };
        var api = new HollowKnightGameTweakApi();

        api.SetUnlimitedSoul(true);
        Assert.Equal(63, player.MPCharge);
        Assert.Equal(33, hero.SoulAdded);

        player.MPCharge = 30;
        UnityEngine.Time.unscaledTime = 0.2f;
        api.TickGameplay();
        Assert.Equal(30, player.MPCharge);

        api.RestoreUnlimitedSoul();
        api.SetUnlimitedSoul(true);
        Assert.Equal(30, player.MPCharge);
        UnityEngine.Time.unscaledTime = 0.4f;
        api.TickGameplay();
        Assert.Equal(63, player.MPCharge);
        Assert.Equal(66, hero.SoulAdded);

        api.RestoreUnlimitedSoul();
        player.MPCharge = 20;
        api.TickGameplay();
        Assert.Equal(20, player.MPCharge);
        Assert.Equal(66, hero.SoulAdded);
        player.health = 0;
        player.MPCharge = 10;
        api.TickGameplay();
        Assert.Equal(10, player.MPCharge);
    }

    [Theory]
    [InlineData(5, 0, false, 2, 2, false)]   // not a killing hit
    [InlineData(2, 0, false, 2, 1, false)]   // would kill: one mask stays
    [InlineData(1, 0, false, 1, 1, true)]    // the last mask: the hit costs nothing
    [InlineData(1, 2, false, 4, 2, false)]   // blue masks go first
    [InlineData(4, 0, true, 2, 1, false)]    // overcharmed, the game doubles the hit
    [InlineData(2, 0, true, 1, 1, true)]
    public void PreventDeathLeavesOneMask(int health, int blue, bool overcharmed, int hit, int dealt, bool spared)
    {
        bool called = false;
        PlayerData.instance = new PlayerData { health = health, healthBlue = blue, overcharmed = overcharmed };
        HollowKnightGameplayHooks.Reset();
        HollowKnightGameplayHooks.SpareHit = () => called = true;
        HollowKnightGameplayHooks.DamageMode = HollowKnightDamageMode.PreventDeath;
        HollowKnightGameplayHooks.BeforeTakeDamage(ref hit, 1);
        Assert.Equal(dealt, hit);
        Assert.Equal(spared, called);
        HollowKnightGameplayHooks.Reset();
    }

    [Fact]
    public void KeptMasksSpareEveryHitAndHazardsOnlyHazards()
    {
        int spared = 0, hit = 1;
        HollowKnightGameplayHooks.Reset();
        HollowKnightGameplayHooks.SpareHit = () => spared++;
        HollowKnightGameplayHooks.BeforeTakeDamage(ref hit, 1);
        Assert.Equal(0, spared);
        HollowKnightGameplayHooks.NoHazardDamage = true;
        HollowKnightGameplayHooks.BeforeTakeDamage(ref hit, 1);
        Assert.Equal(0, spared);
        HollowKnightGameplayHooks.BeforeTakeDamage(ref hit, 2);
        Assert.Equal(1, spared);
        HollowKnightGameplayHooks.DamageMode = HollowKnightDamageMode.NoMaskLoss;
        HollowKnightGameplayHooks.BeforeTakeDamage(ref hit, 1);
        Assert.Equal(2, spared);
        Assert.Equal(1, hit);
        HollowKnightGameplayHooks.Reset();
    }

    [Fact]
    public void EventHooksApplyDamageCapGeoMultiplierAndJournalOneKillExactly()
    {
        int damage = 4;
        HollowKnightGameplayHooks.DamageCapEnabled = true;
        HollowKnightGameplayHooks.BeforeTakeDamage(ref damage, 1);
        Assert.Equal(1, damage);

        int geo = 7;
        HollowKnightGameplayHooks.GeoMultiplier = 3;
        HollowKnightGameplayHooks.BeforeAddGeo(ref geo);
        Assert.Equal(21, geo);

        var player = new PlayerData();
        player.SetBool("killedCrawler", true);
        int remaining = 4;
        HollowKnightGameplayHooks.JournalOneKillEnabled = true;
        HollowKnightGameplayHooks.BeforeJournalSetInt(player, "killsCrawler", ref remaining);
        Assert.Equal(0, remaining);
    }

    [Fact]
    public void DeathHookArmsOnlyExplicitKeepGeoHandling()
    {
        HollowKnightGameplayHooks.KeepGeoEnabled = true;
        HollowKnightGameplayHooks.BeforeDeath();
        Assert.True(HollowKnightGameplayHooks.DeathObserved);

        HollowKnightGameplayHooks.CompleteDeathHandling();
        Assert.False(HollowKnightGameplayHooks.DeathObserved);
    }

    // EASY DELIVERIES keeps the flower through hits, but a death breaks it as the game does.
    [Fact]
    public void DeathHookTellsWhoeverAskedOncePerDeath()
    {
        int deaths = 0;
        HollowKnightGameplayHooks.DeathStarted = () => deaths++;
        try
        {
            HollowKnightGameplayHooks.BeforeDeath();
            Assert.Equal(1, deaths);
            HollowKnightGameplayHooks.DeathStarted = null;
            HollowKnightGameplayHooks.BeforeDeath();
            Assert.Equal(1, deaths);
        }
        finally { HollowKnightGameplayHooks.DeathStarted = null; }
    }

    public void Dispose()
    {
        ResetGame();
    }

    static void ResetGame()
    {
        DualSoulsHollowKnightHookGate.Mask = 127;
        DualSoulsHollowKnightHookGate.Reads = 0;
        DualSoulsHollowKnightHookGate.FailRead = false;
        PlayerData.instance = null;
        HeroController.instance = null;
        GameManager.UnsafeInstance = null;
        CheatManager.IsInstaKillEnabled = false;
        OneHitKills.Mode = OneHitMode.Off;
        HollowKnightGameplayHooks.Reset();
        UnityEngine.Time.unscaledTime = 0f;
        PlayMakerFSM.Broadcasts.Clear();
    }
}
