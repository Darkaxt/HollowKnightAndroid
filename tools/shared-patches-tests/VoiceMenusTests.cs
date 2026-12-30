using DualSouls.Voices;
using Xunit;

namespace SharedPatches.Tests;

public sealed class VoiceMenusTests
{
    static bool AllExist(string name) => !string.IsNullOrEmpty(name);

    [Fact]
    public void BuildRecordingNameAlwaysAppendsPageZero()
    {
        Assert.Equal("INV_DESC_HEARTPIECE_0_0", VoiceMenus.BuildRecordingName("INV_DESC_HEARTPIECE_0"));
        Assert.Equal("INV_DESC_SOULORBS_0_0", VoiceMenus.BuildRecordingName("INV_DESC_SOULORBS_0"));
        Assert.Equal("INV_DESC_NAIL1_0", VoiceMenus.BuildRecordingName("INV_DESC_NAIL1"));
        Assert.Equal("CHARM_DESC_23_BROKEN_0", VoiceMenus.BuildRecordingName("CHARM_DESC_23_BROKEN"));
        Assert.Equal("SHOP_DESC_LANTERN_0", VoiceMenus.BuildRecordingName("SHOP_DESC_LANTERN"));
        Assert.Null(VoiceMenus.BuildRecordingName(""));
        Assert.Null(VoiceMenus.BuildRecordingName("   "));
    }

    [Fact]
    public void InventoryOpenWaitsOneSecondThenSelectWaitsPointThree()
    {
        var menus = new VoiceMenus();
        menus.OnInventoryOpened(10.0f);

        var r1 = menus.Request(VoiceMenuSource.Inventory, "INV_DESC_NAIL1", VoiceEffect.Cave, 10.0f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.None, r1.Kind);
        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(10.9f, true, true, null).Kind);

        var p1 = menus.Tick(11.0f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, p1.Kind);
        Assert.Equal("INV_DESC_NAIL1_0", p1.Recording);
        Assert.Equal(VoiceEffect.Cliffs, p1.Effect);

        // Next item cuts our playing menu voice and waits 0.3 s.
        var r2 = menus.Request(VoiceMenuSource.Inventory, "INV_DESC_LANTERN", VoiceEffect.Cave, 12.0f, true, true, AllExist, "INV_DESC_NAIL1_0");
        Assert.Equal(VoiceMenuActionKind.Stop, r2.Kind);
        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(12.2f, true, true, null).Kind);

        var p2 = menus.Tick(12.3f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, p2.Kind);
        Assert.Equal("INV_DESC_LANTERN_0", p2.Recording);
        Assert.Equal(VoiceEffect.Cliffs, p2.Effect);
    }

    [Fact]
    public void ShopUsesSceneEffectAndRespectsShopSetting()
    {
        var menus = new VoiceMenus();
        menus.OnShopOpened(1.0f);

        var disabled = menus.Request(VoiceMenuSource.Shop, "SHOP_DESC_LANTERN", VoiceEffect.Room, 1.0f, false, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.None, disabled.Kind);
        Assert.False(menus.HasPending);

        menus.Request(VoiceMenuSource.Shop, "SHOP_DESC_LANTERN", VoiceEffect.Room, 2.0f, true, true, AllExist, null);
        var play = menus.Tick(3.0f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, play.Kind);
        Assert.Equal("SHOP_DESC_LANTERN_0", play.Recording);
        Assert.Equal(VoiceEffect.Room, play.Effect);

        var close = menus.OnShopClosed("SHOP_DESC_LANTERN_0");
        Assert.Equal(VoiceMenuActionKind.Stop, close.Kind);
    }

    [Fact]
    public void FastScrollingOnlySpeaksRestedItem()
    {
        var menus = new VoiceMenus();
        menus.Request(VoiceMenuSource.LowerCharms, "CHARM_DESC_1", VoiceEffect.None, 1.0f, true, true, AllExist, null);
        menus.Request(VoiceMenuSource.LowerCharms, "CHARM_DESC_2", VoiceEffect.None, 1.1f, true, true, AllExist, null);
        menus.Request(VoiceMenuSource.LowerCharms, "CHARM_DESC_3", VoiceEffect.None, 1.2f, true, true, AllExist, null);

        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(1.4f, true, true, null).Kind);
        var play = menus.Tick(1.5f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, play.Kind);
        Assert.Equal("CHARM_DESC_3_0", play.Recording);
    }

    [Fact]
    public void SameItemSpeaksAgainAfterItsLineEnds()
    {
        var menus = new VoiceMenus();
        menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_DASH", VoiceEffect.None, 1.0f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.Play, menus.Tick(1.3f, true, true, null).Kind);

        // While still playing, re-requesting does not restart.
        Assert.Equal(VoiceMenuActionKind.None, menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_DASH", VoiceEffect.None, 1.5f, true, true, AllExist, "INV_DESC_DASH_0").Kind);
        Assert.False(menus.HasPending);

        // Once the line ends (currentLine == null), tapping the same item speaks again.
        Assert.Equal(VoiceMenuActionKind.None, menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_DASH", VoiceEffect.None, 5.0f, true, true, AllExist, null).Kind);
        var replay = menus.Tick(5.3f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, replay.Kind);
        Assert.Equal("INV_DESC_DASH_0", replay.Recording);
    }

    [Fact]
    public void ForeignVoiceIsNeitherCutNorStopped()
    {
        var menus = new VoiceMenus();
        menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_DASH", VoiceEffect.None, 1.0f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.Play, menus.Tick(1.3f, true, true, null).Kind);

        // A Dream Nail or scene line replaces CurrentLine.
        const string foreign = "$CRAWLID$_CRAWLID_1_0_1";
        Assert.Equal(VoiceMenuActionKind.None, menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_LANTERN", VoiceEffect.None, 2.0f, true, true, AllExist, foreign).Kind);
        Assert.False(menus.HasPending);
        Assert.Equal(VoiceMenuActionKind.None, menus.OnLowerPageHidden(foreign).Kind);
        Assert.Equal(VoiceMenuActionKind.None, menus.OnInventoryClosed(foreign).Kind);
        Assert.Equal(VoiceMenuActionKind.None, menus.OnShopClosed(foreign).Kind);
    }

    [Fact]
    public void DialogueAlwaysWinsOverMenu()
    {
        var menus = new VoiceMenus();
        menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_DASH", VoiceEffect.None, 1.0f, true, true, AllExist, null);
        menus.OnDialogueStarted();

        Assert.False(menus.HasPending);
        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(2.0f, true, true, null).Kind);
        Assert.Equal(VoiceMenuActionKind.None, menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_LANTERN", VoiceEffect.None, 2.5f, true, true, AllExist, null).Kind);
        Assert.Equal(VoiceMenuActionKind.None, menus.OnLowerPageHidden("ELDERBUG_1_0").Kind);

        menus.OnDialogueHidden();
        menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_LANTERN", VoiceEffect.None, 3.0f, true, true, AllExist, null);
        var play = menus.Tick(3.3f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, play.Kind);
        Assert.Equal("INV_DESC_LANTERN_0", play.Recording);
    }

    [Fact]
    public void BothScreensShowingSameItemSpeakOnce()
    {
        var menus = new VoiceMenus();
        menus.Request(VoiceMenuSource.Charms, "CHARM_DESC_23_BROKEN", VoiceEffect.None, 5.0f, true, true, AllExist, null);
        menus.Request(VoiceMenuSource.LowerCharms, "CHARM_DESC_23_BROKEN", VoiceEffect.None, 5.05f, true, true, AllExist, null);

        var play = menus.Tick(5.3f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, play.Kind);
        Assert.Equal("CHARM_DESC_23_BROKEN_0", play.Recording);

        var dup = menus.Request(VoiceMenuSource.LowerCharms, "CHARM_DESC_23_BROKEN", VoiceEffect.None, 5.4f, true, true, AllExist, "CHARM_DESC_23_BROKEN_0");
        Assert.Equal(VoiceMenuActionKind.None, dup.Kind);
        Assert.False(menus.HasPending);
    }

    [Fact]
    public void MissingRecordingStaysSilentAndStopsPreviousMenuVoice()
    {
        var menus = new VoiceMenus();
        menus.Request(VoiceMenuSource.LowerJournal, "DESC_CRAWLID", VoiceEffect.None, 1.0f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.Play, menus.Tick(1.3f, true, true, null).Kind);

        var missing = menus.Request(VoiceMenuSource.LowerJournal, "DESC_UNKNOWN", VoiceEffect.None, 2.0f, true, true, name => false, "DESC_CRAWLID_0");
        Assert.Equal(VoiceMenuActionKind.Stop, missing.Kind);
        Assert.False(menus.HasPending);
    }

    [Fact]
    public void EmptyKeyStopsOurMenuLineAndCancelsPending()
    {
        var menus = new VoiceMenus();
        menus.Request(VoiceMenuSource.Inventory, "INV_DESC_DASH", VoiceEffect.None, 1.0f, true, true, AllExist, null);
        Assert.True(menus.HasPending);
        Assert.Equal(VoiceMenuActionKind.None, menus.Request(VoiceMenuSource.Inventory, "", VoiceEffect.None, 1.1f, true, true, AllExist, null).Kind);
        Assert.False(menus.HasPending);

        menus.Request(VoiceMenuSource.Inventory, "INV_DESC_DASH", VoiceEffect.None, 2.0f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.Play, menus.Tick(2.3f, true, true, null).Kind);
        var stop = menus.Request(VoiceMenuSource.Inventory, "", VoiceEffect.None, 2.5f, true, true, AllExist, "INV_DESC_DASH_0");
        Assert.Equal(VoiceMenuActionKind.Stop, stop.Kind);
        Assert.False(menus.HasPending);
    }

    [Fact]
    public void UnvoicedLowerItemCancelsPendingAndStopsPlayingPriorItem()
    {
        var menus = new VoiceMenus();
        // Tap a voiced item, then tap an unvoiced item (e.g. Essence) during its delay: prior item never starts.
        menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_DREAMNAIL_A", VoiceEffect.None, 1.0f, true, true, AllExist, null);
        Assert.True(menus.HasPending);
        Assert.Equal(VoiceMenuActionKind.None,
            menus.Request(VoiceMenuSource.LowerInventory, "", VoiceEffect.None, 1.1f, true, true, AllExist, null).Kind);
        Assert.False(menus.HasPending);
        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(1.5f, true, true, null).Kind);

        // Tap a voiced item, let it start playing, then tap an unvoiced item: prior item stops immediately.
        menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_DREAMNAIL_A", VoiceEffect.None, 2.0f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(2.25f, true, true, null).Kind);
        Assert.Equal(VoiceMenuActionKind.Play, menus.Tick(2.35f, true, true, null).Kind);
        var stop = menus.Request(VoiceMenuSource.LowerInventory, "", VoiceEffect.None, 2.5f, true, true, AllExist, "INV_DESC_DREAMNAIL_A_0");
        Assert.Equal(VoiceMenuActionKind.Stop, stop.Kind);
        Assert.False(menus.HasPending);
    }

    [Fact]
    public void CharmDescriptionKeyCoversBrokenUnbreakableRoyalAndGrimm()
    {
        Assert.Equal("CHARM_DESC_23_BROKEN", VoiceMenus.CharmDescriptionKey(23, true, false, 0, 0));
        Assert.Equal("CHARM_DESC_23_G", VoiceMenus.CharmDescriptionKey(23, false, true, 0, 0));
        Assert.Equal("CHARM_DESC_23", VoiceMenus.CharmDescriptionKey(23, false, false, 0, 0));
        Assert.Equal("CHARM_DESC_36_A", VoiceMenus.CharmDescriptionKey(36, false, false, 1, 0));
        Assert.Equal("CHARM_DESC_36_A", VoiceMenus.CharmDescriptionKey(36, false, false, 2, 0));
        Assert.Equal("CHARM_DESC_36_B", VoiceMenus.CharmDescriptionKey(36, false, false, 3, 0));
        Assert.Equal("CHARM_DESC_36_C", VoiceMenus.CharmDescriptionKey(36, false, false, 4, 0));
        Assert.Equal("CHARM_DESC_40_F", VoiceMenus.CharmDescriptionKey(40, false, false, 0, 4));
        Assert.Equal("CHARM_DESC_40_N", VoiceMenus.CharmDescriptionKey(40, false, false, 0, 5));
        Assert.Equal("CHARM_DESC_40", VoiceMenus.CharmDescriptionKey(40, false, false, 0, 2));
    }

    [Fact]
    public void JournalDescriptionKeySwitchesBetweenDescAndNote()
    {
        Assert.Equal("DESC_CRAWLID", VoiceMenus.JournalDescriptionKey("CRAWLID", false));
        Assert.Equal("NOTE_CRAWLID", VoiceMenus.JournalDescriptionKey("CRAWLID", true));
    }

    [Fact]
    public void FlowerDescriptionKeyFollowsBrokenAndTheExtraFlower()
    {
        Assert.Equal("INV_DESC_FLOWER", VoiceMenus.FlowerDescriptionKey(false, false));
        Assert.Equal("INV_DESC_FLOWER_BROKEN", VoiceMenus.FlowerDescriptionKey(true, false));
        Assert.Equal("INV_DESC_FLOWER_QG", VoiceMenus.FlowerDescriptionKey(false, true));
        Assert.Equal("INV_DESC_FLOWER_BROKEN_QG", VoiceMenus.FlowerDescriptionKey(true, true));
    }

    [Fact]
    public void LowerInventoryAsksForTheExtraFlowerAsTheGamesPageDoes()
    {
        string screen = System.IO.File.ReadAllText(System.IO.Path.Combine(
            System.AppContext.BaseDirectory, "source-contracts", "HkInventoryScreen.cs"));
        Assert.Contains("FlowerDescriptionSuffix(pd.xunFlowerBroken, pd.extraFlowerAppear)", screen);
        // Also in the signature, or the page would keep the old text.
        Assert.Contains("B(pd.extraFlowerAppear)", screen);
        Assert.DoesNotContain("xunFlowerGiven", screen);
    }

    [Fact]
    public void QuickSwitchFromJournalToInventoryCancelsDelayedJournalLookup()
    {
        var menus = new VoiceMenus();
        menus.OnInventoryOpened(0.0f);

        // Select a Journal entry at 2.0 s (lookup due at 2.3 s).
        Assert.Equal(VoiceMenuActionKind.None, menus.BeginJournalLookup(2.0f, true, null).Kind);
        Assert.True(menus.HasPendingJournalLookup);

        // Within 0.3 s, select an Inventory item (due at 2.4 s).
        Assert.Equal(VoiceMenuActionKind.None,
            menus.Request(VoiceMenuSource.Inventory, "INV_DESC_LANTERN", VoiceEffect.Cave, 2.1f, true, true, AllExist, null).Kind);
        Assert.False(menus.HasPendingJournalLookup);

        // Even if the late lookup fires after 2.3 s, it is ignored and cannot replace the Inventory item.
        Assert.False(menus.IsJournalLookupDue(2.35f));
        Assert.Equal(VoiceMenuActionKind.None,
            menus.CompleteJournalLookup("DESC_CRAWLID", VoiceEffect.Cave, 2.35f, true, true, AllExist, null).Kind);

        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(2.35f, true, true, null).Kind);
        var play = menus.Tick(2.45f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, play.Kind);
        Assert.Equal("INV_DESC_LANTERN_0", play.Recording);
    }

    [Fact]
    public void QuickSwitchFromInventoryToJournalCancelsPendingItem()
    {
        var menus = new VoiceMenus();
        menus.OnInventoryOpened(0.0f);

        // Select an Inventory item at 2.0 s (due at 2.3 s).
        Assert.Equal(VoiceMenuActionKind.None,
            menus.Request(VoiceMenuSource.LowerInventory, "INV_DESC_LANTERN", VoiceEffect.Cave, 2.0f, true, true, AllExist, null).Kind);
        Assert.True(menus.HasPending);

        // Within 0.3 s, switch to a Journal entry at 2.1 s (lookup due at 2.4 s).
        Assert.Equal(VoiceMenuActionKind.None, menus.BeginJournalLookup(2.1f, true, null).Kind);
        Assert.False(menus.HasPending);
        Assert.True(menus.HasPendingJournalLookup);

        // The old Inventory item does not fire after 2.3 s.
        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(2.35f, true, true, null).Kind);

        // Lookup completes at 2.45 s and speaks the Journal entry after the normal selection delay (2.75 s).
        Assert.False(menus.IsJournalLookupDue(2.35f));
        Assert.True(menus.IsJournalLookupDue(2.45f));
        Assert.Equal(VoiceMenuActionKind.None,
            menus.CompleteJournalLookup("DESC_CRAWLID", VoiceEffect.Cave, 2.45f, true, true, AllExist, null).Kind);
        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(2.7f, true, true, null).Kind);
        var play = menus.Tick(2.8f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, play.Kind);
        Assert.Equal("DESC_CRAWLID_0", play.Recording);
    }

    [Fact]
    public void LatePatchSpeaksFirstItemOnceWithRemainingOpenDelayAndIgnoresFollowUpState()
    {
        var menus = new VoiceMenus();
        menus.OnShopOpened(10.0f);

        // Shop list initializes 0.4 s after Open Window and requests its current item.
        var r1 = menus.Request(VoiceMenuSource.Shop, "SHOP_DESC_LANTERN", VoiceEffect.Room, 10.4f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.None, r1.Kind);

        // State runs right after with the same item: deduplicated while pending.
        var dup = menus.Request(VoiceMenuSource.Shop, "SHOP_DESC_LANTERN", VoiceEffect.Room, 10.45f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.None, dup.Kind);

        // Open delay counts from 10.0f (fires at 11.0f, not 11.4f).
        Assert.Equal(VoiceMenuActionKind.None, menus.Tick(10.95f, true, true, null).Kind);
        var play = menus.Tick(11.0f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, play.Kind);
        Assert.Equal("SHOP_DESC_LANTERN_0", play.Recording);
    }

    [Fact]
    public void ChangingItemsDuringOpeningKeepsOneSecondDeadlineInShopAndInventory()
    {
        // Shop: open at 0, select A at 0, B at 0.1 s -> B waits until 1.0 s (not 0.4 s).
        var shop = new VoiceMenus();
        shop.OnShopOpened(0.0f);
        shop.Request(VoiceMenuSource.Shop, "SHOP_DESC_LANTERN", VoiceEffect.Room, 0.0f, true, true, AllExist, null);
        shop.Request(VoiceMenuSource.Shop, "SHOP_DESC_QUILL", VoiceEffect.Room, 0.1f, true, true, AllExist, null);

        Assert.Equal(VoiceMenuActionKind.None, shop.Tick(0.45f, true, true, null).Kind);
        Assert.Equal(VoiceMenuActionKind.None, shop.Tick(0.95f, true, true, null).Kind);
        var shopPlay = shop.Tick(1.0f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, shopPlay.Kind);
        Assert.Equal("SHOP_DESC_QUILL_0", shopPlay.Recording);

        // Inventory: open at 0, select A at 0, B at 0.1 s -> B waits until 1.0 s (not 0.4 s).
        var inv = new VoiceMenus();
        inv.OnInventoryOpened(0.0f);
        inv.Request(VoiceMenuSource.Inventory, "INV_DESC_NAIL1", VoiceEffect.Cave, 0.0f, true, true, AllExist, null);
        inv.Request(VoiceMenuSource.Inventory, "INV_DESC_LANTERN", VoiceEffect.Cave, 0.1f, true, true, AllExist, null);

        Assert.Equal(VoiceMenuActionKind.None, inv.Tick(0.45f, true, true, null).Kind);
        Assert.Equal(VoiceMenuActionKind.None, inv.Tick(0.95f, true, true, null).Kind);
        var invPlay = inv.Tick(1.0f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, invPlay.Kind);
        Assert.Equal("INV_DESC_LANTERN_0", invPlay.Recording);

        // Selecting late in the opening window still waits the full 0.3 s selection delay.
        var late = new VoiceMenus();
        late.OnInventoryOpened(0.0f);
        late.Request(VoiceMenuSource.Inventory, "INV_DESC_NAIL1", VoiceEffect.Cave, 0.85f, true, true, AllExist, null);
        Assert.Equal(VoiceMenuActionKind.None, late.Tick(1.0f, true, true, null).Kind);
        // Not at 1.15 s itself: 0.85f + 0.3f rounds to just above 1.15f.
        Assert.Equal(VoiceMenuActionKind.None, late.Tick(1.1f, true, true, null).Kind);
        var latePlay = late.Tick(1.2f, true, true, null);
        Assert.Equal(VoiceMenuActionKind.Play, latePlay.Kind);
        Assert.Equal("INV_DESC_NAIL1_0", latePlay.Recording);
    }

    [Fact]
    public void AllReachableInventoryCharmAndShopStemsAreProducedExactly()
    {
        // All 56 INV_DESC_* stems produced by HkInventoryScreen + BuildRecordingName.
        string[] invKeys =
        {
            "INV_DESC_ACIDARMOUR", "INV_DESC_ART_CYCLONE", "INV_DESC_ART_DASH", "INV_DESC_ART_UPPER",
            "INV_DESC_CITYKEY", "INV_DESC_DASH", "INV_DESC_DOUBLEJUMP", "INV_DESC_DREAMGATE",
            "INV_DESC_DREAMNAIL_A", "INV_DESC_DREAMNAIL_B", "INV_DESC_FLOWER", "INV_DESC_FLOWER_BROKEN",
            "INV_DESC_FLOWER_BROKEN_QG", "INV_DESC_FLOWER_QG",
            "INV_DESC_GEO", "INV_DESC_GODFINDER", "INV_DESC_HEARTPIECE_0", "INV_DESC_HEARTPIECE_1",
            "INV_DESC_HEARTPIECE_2", "INV_DESC_HEARTPIECE_3", "INV_DESC_HEARTPIECE_ALL", "INV_DESC_KINGSBRAND",
            "INV_DESC_LANTERN", "INV_DESC_LOVEKEY", "INV_DESC_MAP", "INV_DESC_MAPQUILL",
            "INV_DESC_NAIL1", "INV_DESC_NAIL2", "INV_DESC_NAIL3", "INV_DESC_NAIL4", "INV_DESC_NAIL5",
            "INV_DESC_ORE", "INV_DESC_QUILL", "INV_DESC_RANCIDEGG", "INV_DESC_SHADOWDASH",
            "INV_DESC_SIMPLEKEY", "INV_DESC_SOULORBS_0", "INV_DESC_SOULORBS_1", "INV_DESC_SOULORBS_2",
            "INV_DESC_SOULORBS_ALL", "INV_DESC_SPELL_FIREBALL1", "INV_DESC_SPELL_FIREBALL2",
            "INV_DESC_SPELL_FOCUS", "INV_DESC_SPELL_QUAKE1", "INV_DESC_SPELL_QUAKE2",
            "INV_DESC_SPELL_SCREAM1", "INV_DESC_SPELL_SCREAM2", "INV_DESC_STOREKEY", "INV_DESC_SUPERDASH",
            "INV_DESC_TRAM_PASS", "INV_DESC_TRINKET1", "INV_DESC_TRINKET2", "INV_DESC_TRINKET3",
            "INV_DESC_TRINKET4", "INV_DESC_WALLJUMP", "INV_DESC_WHITEKEY"
        };
        foreach (string key in invKeys)
            Assert.Equal((key + "_0").ToLowerInvariant(), VoiceMenus.BuildRecordingName(key).ToLowerInvariant());

        // All 50 CHARM_DESC_* stems produced by VoiceMenus.CharmDescriptionKey + BuildRecordingName.
        for (int n = 1; n <= 40; n++)
        {
            if (n == 36)
            {
                Assert.Equal("charm_desc_36_a_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(36, false, false, 1, 0)).ToLowerInvariant());
                Assert.Equal("charm_desc_36_a_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(36, false, false, 2, 0)).ToLowerInvariant());
                Assert.Equal("charm_desc_36_b_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(36, false, false, 3, 0)).ToLowerInvariant());
                Assert.Equal("charm_desc_36_c_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(36, false, false, 4, 0)).ToLowerInvariant());
            }
            else if (n == 40)
            {
                Assert.Equal("charm_desc_40_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(40, false, false, 0, 1)).ToLowerInvariant());
                Assert.Equal("charm_desc_40_f_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(40, false, false, 0, 4)).ToLowerInvariant());
                Assert.Equal("charm_desc_40_n_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(40, false, false, 0, 5)).ToLowerInvariant());
            }
            else
            {
                Assert.Equal("charm_desc_" + n + "_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(n, false, false, 0, 0)).ToLowerInvariant());
                if (n == 23 || n == 24 || n == 25)
                {
                    Assert.Equal("charm_desc_" + n + "_broken_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(n, true, false, 0, 0)).ToLowerInvariant());
                    Assert.Equal("charm_desc_" + n + "_g_0", VoiceMenus.BuildRecordingName(VoiceMenus.CharmDescriptionKey(n, false, true, 0, 0)).ToLowerInvariant());
                }
            }
        }

        // All 40 SHOP_DESC_* stems produced by BuildRecordingName from the shop FSM's Item Desc Convo.
        string[] shopKeys =
        {
            "SHOP_DESC_BLUEHEALTHSMALL", "SHOP_DESC_ENEMYRECOILUP", "SHOP_DESC_GEOGATHERER",
            "SHOP_DESC_GLASS_ATTACK", "SHOP_DESC_GLASS_ATTACK_BRK", "SHOP_DESC_GLASS_GEO",
            "SHOP_DESC_GLASS_GEO_BRK", "SHOP_DESC_GLASS_HP", "SHOP_DESC_GLASS_HP_BRK",
            "SHOP_DESC_HEARTPIECE_1", "SHOP_DESC_HEARTPIECE_2", "SHOP_DESC_HEARTPIECE_3", "SHOP_DESC_HEARTPIECE_4",
            "SHOP_DESC_LANTERN", "SHOP_DESC_LONGNAIL", "SHOP_DESC_NORECOIL",
            "SHOP_DESC_NOTCH_1", "SHOP_DESC_NOTCH_1_NE", "SHOP_DESC_NOTCH_2", "SHOP_DESC_NOTCH_2_NE",
            "SHOP_DESC_NOTCH_3", "SHOP_DESC_NOTCH_3_NE", "SHOP_DESC_NOTCH_4", "SHOP_DESC_NOTCH_4_NE",
            "SHOP_DESC_PHANTOM", "SHOP_DESC_QUICKFOCUS", "SHOP_DESC_QUILL", "SHOP_DESC_SIMPLEKEY",
            "SHOP_DESC_SLYEGG", "SHOP_DESC_SOULORBS_1", "SHOP_DESC_SOULORBS_2", "SHOP_DESC_SPELLDMGUP",
            "SHOP_DESC_SPRINTMASTER", "SHOP_DESC_STALWARTSHELL", "SHOP_DESC_TRINKET1", "SHOP_DESC_TRINKET2",
            "SHOP_DESC_TRINKET3", "SHOP_DESC_TRINKET4", "SHOP_DESC_WAYWARDCOMPASS", "SHOP_DESC_WHITEKEY"
        };
        foreach (string key in shopKeys)
            Assert.Equal((key + "_0").ToLowerInvariant(), VoiceMenus.BuildRecordingName(key).ToLowerInvariant());
    }

    [Fact]
    public void MenuDampenHoldsAndReleasesEvenWithShopAndInventoryNarrationOff()
    {
        var menus = new VoiceMenus();
        var dampen = new VoiceDampen();
        bool allowed = VoiceDampen.Allowed(10f, 10f, 10f, 10);
        Assert.True(allowed);

        // Open inventory with both Shop and Inventory narration off: menu stays silent, but dampening holds.
        menus.OnInventoryOpened(1.0f);
        Assert.Equal(VoiceMenuActionKind.None,
            menus.Request(VoiceMenuSource.Inventory, "INV_DESC_NAIL1", VoiceEffect.Cave, 1.0f, false, false, AllExist, null).Kind);
        Assert.False(menus.HasPending);

        bool menuOpen = menus.IsShopOpen || menus.IsInventoryOpen;
        Assert.True(VoiceDampen.Wanted(true, allowed, false, menuOpen, false));
        Assert.Equal(VoiceDampen.LowGain, dampen.Advance(VoiceDampen.Seconds, true), 3);

        // Closing inventory releases dampening.
        menus.OnInventoryClosed(null);
        menuOpen = menus.IsShopOpen || menus.IsInventoryOpen;
        Assert.False(VoiceDampen.Wanted(true, allowed, false, menuOpen, false));
        Assert.Equal(1.0f, dampen.Advance(VoiceDampen.Seconds, false), 3);

        // Same for shop with both switches off.
        menus.OnShopOpened(5.0f);
        menuOpen = menus.IsShopOpen || menus.IsInventoryOpen;
        Assert.True(VoiceDampen.Wanted(true, allowed, false, menuOpen, false));
        Assert.Equal(VoiceDampen.LowGain, dampen.Advance(VoiceDampen.Seconds, true), 3);

        menus.OnShopClosed(null);
        menuOpen = menus.IsShopOpen || menus.IsInventoryOpen;
        Assert.False(VoiceDampen.Wanted(true, allowed, false, menuOpen, false));
        Assert.Equal(1.0f, dampen.Advance(VoiceDampen.Seconds, false), 3);
    }
}
