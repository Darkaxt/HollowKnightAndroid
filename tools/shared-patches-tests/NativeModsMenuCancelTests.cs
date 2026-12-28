using Xunit;

namespace SharedPatches.Tests;

// #173: Back on the selected MODS or SKINS entry does what it does on the game's own Options entries.
[Collection("Native menu production bodies")]
public sealed class NativeModsMenuCancelTests
{
    static dynamic SelectedEntry(NativeMenuFixture f, bool skins)
    {
        f.Bind();
        dynamic entry = f.Field(skins ? "_skinsEntrySelectable" : "_entrySelectable");
        entry.Select();
        Assert.Same((object)entry.gameObject, Selected(f));
        return entry;
    }

    static object Selected(NativeMenuFixture f) =>
        f.Static("EventSystems.EventSystem", "current").currentSelectedGameObject;

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void BackOnASelectedEntryReachesTheNativeOptionOnce(bool ss, bool skins)
    {
        var game = new NativeMenuFixture(ss); game.Bind();
        game.Static("World", "Cancel", game.GameButton.gameObject);
        int once = game.Count("ForeignCancelActions");
        Assert.True(once > 0);

        var f = new NativeMenuFixture(ss);
        dynamic entry = SelectedEntry(f, skins);
        f.Static("World", "Cancel", entry.gameObject);
        Assert.Equal(once, f.Count("ForeignCancelActions"));
        Assert.Null(Selected(f));
        Assert.Equal(0, f.Count("NativeGameActions"));
        Assert.False((bool)f.Field("_nativeOpen"));
    }

    [Theory]
    [InlineData(false, false)] [InlineData(false, true)] [InlineData(true, false)] [InlineData(true, true)]
    public void BackOnAnEntryThatIsOffDoesNothing(bool ss, bool skins)
    {
        var f = new NativeMenuFixture(ss);
        dynamic entry = SelectedEntry(f, skins);
        entry.interactable = false;
        f.Static("World", "Cancel", entry.gameObject);
        Assert.Equal(0, f.Count("ForeignCancelActions"));
        Assert.Same((object)entry.gameObject, Selected(f));
    }
}
