using System;
using System.IO;
using DualSouls.Skins.HollowKnight.Runtime;
using HollowKnightPatches.Lower;
using Xunit;

public sealed class HkItemArtTests
{
    [Fact]
    public void OnlyTheShadeCloakComesFromTheMachine()
    {
        Assert.Null(HkItemArt.Cloak(false));
        Assert.Equal("Equipment>Build Equipment List>Dash", HkItemArt.Cloak(true));
    }

    [Theory]
    [InlineData(true, false, "Map")]
    [InlineData(false, true, "Quill")]
    [InlineData(true, true, "Map and Quill")]
    public void MapAndQuillHaveOnePictureEachAndOneTogether(bool map, bool quill, string state)
    {
        Assert.Equal("Equipment>Build Equipment List>" + state, HkItemArt.MapQuill(map, quill));
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, "Spell Quake>Check Active>Lv 1")]
    [InlineData(2, "Spell Quake>Check Active>Lv 2")]
    public void ASpellHasThePictureOfItsLevel(int level, string expected)
    {
        Assert.Equal(expected, HkItemArt.Spell("Spell Quake", level));
    }

    [Theory]
    [InlineData(false, false, false, HkItemArt.Tuner.Normal)]
    [InlineData(false, true, false, HkItemArt.Tuner.NewBoss)]
    [InlineData(false, true, true, HkItemArt.Tuner.AllBosses)]
    [InlineData(true, false, false, HkItemArt.Tuner.AllBosses)]
    public void TheGodTunerFollowsTheBosses(bool rush, bool newStatue, bool all, HkItemArt.Tuner expected)
    {
        Assert.Equal(expected, HkItemArt.GodTuner(rush, newStatue, () => all));
    }

    // The page has to read the very place a skin repaints.
    [Fact]
    public void ThePicturesAreTheOnesSkinsReplace()
    {
        SamePlace("Inventory/Cloak_2.png", HkItemArt.Cloak(true));
        SamePlace("Inventory/Map.png", HkItemArt.MapQuill(true, false));
        SamePlace("Inventory/Quill.png", HkItemArt.MapQuill(false, true));
        SamePlace("Inventory/MapQuill.png", HkItemArt.MapQuill(true, true));
        foreach (string spell in new[] { "Fireball", "Quake", "Scream" })
            for (int level = 1; level <= 2; level++)
                SamePlace("Inventory/" + spell + "_" + level + ".png", HkItemArt.Spell("Spell " + spell, level));
    }

    static void SamePlace(string picture, string path)
    {
        Assert.StartsWith(path + ">", HollowKnightSkinTargets.InventoryFsms[picture], StringComparison.Ordinal);
    }

    [Fact]
    public void ThePageAsksForThePictureOfWhatIsOwned()
    {
        string screen = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "source-contracts", "HkInventoryScreen.cs"));
        Assert.Contains("Art.Machine(HkItemArt.Cloak(pd.hasShadowDash))", screen);
        Assert.Contains("Art.Machine(HkItemArt.MapQuill(pd.hasMap, pd.hasQuill))", screen);
        foreach (string spell in new[] { "Fireball", "Quake", "Scream" })
            Assert.Contains("SpellArt(\"Spell " + spell + "\", pd." + spell.ToLowerInvariant() + "Level, Art." + spell + ")", screen);
        Assert.Contains("Art.Name(\"Dream Nail\", pd)", screen);
        Assert.Contains("Art.GodTuner(pd)", screen);
        // Also in the signature, or the page would keep the old picture.
        Assert.Contains("Art.TunerSignature(pd)", screen);
    }
}
