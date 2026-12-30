using System;
using System.Collections.Generic;
using DualSouls.Saves;
using Xunit;

public sealed class LiveSaveTests
{
    class BaseData { int _hidden; public int Hidden { get { return _hidden; } set { _hidden = value; } } }
    class Data : BaseData { public int Geo; public List<int> Charms; public Action Changed; }
    sealed class OtherData : Data { }

    [Fact]
    public void TheRunningGameKeepsItsObjectWithTheLoadedValues()
    {
        Action listener = () => { };
        var live = new Data { Geo = 5, Hidden = 1, Charms = new List<int> { 1 }, Changed = listener };
        var loaded = new Data { Geo = 900, Hidden = 7, Charms = new List<int> { 2, 3 } };

        Assert.Same(live, LiveSave.Fill(live, loaded));
        Assert.Equal(900, live.Geo);
        Assert.Equal(7, live.Hidden);
        Assert.Equal(new[] { 2, 3 }, live.Charms);
        Assert.Same(listener, live.Changed);
    }

    [Fact]
    public void WithoutAMatchingLiveObjectTheLoadedOneIsUsed()
    {
        var loaded = new Data { Geo = 900 };
        Assert.Same(loaded, LiveSave.Fill(null, loaded));
        Assert.Same(loaded, LiveSave.Fill(loaded, loaded));
        Assert.Same(loaded, LiveSave.Fill<Data>(new OtherData(), loaded));
        Assert.Null(LiveSave.Fill(new Data(), null));
    }

    static string Row(bool[] poisoned) => string.Concat(Array.ConvertAll(poisoned, one => one ? "p" : "o"));

    // #269: the order in the row, whatever order the game lists the masks in.
    [Theory]
    [InlineData("oppp")]
    [InlineData("pppo")]
    [InlineData("opopp")]
    [InlineData("oo")]
    [InlineData("pp")]
    [InlineData("")]
    public void TheBlueMasksComeBackInTheirOrder(string row)
    {
        var masks = new List<KeyValuePair<int, bool>>();
        int poison = 0;
        for (int i = row.Length - 1; i >= 0; i--)
        {
            masks.Add(new KeyValuePair<int, bool>(i, row[i] == 'p'));
            if (row[i] == 'p') poison++;
        }
        string order = LiveSave.BlueMaskOrder(masks, row.Length);
        Assert.Equal(row, order);
        Assert.Equal(row, Row(LiveSave.PoisonedMasks(order, poison, row.Length)));
    }

    [Fact]
    public void AMaskThatIsBreakingIsNotSavedAndAMissingOneLeavesTheOrderOut()
    {
        var masks = new List<KeyValuePair<int, bool>>
        {
            new KeyValuePair<int, bool>(9999, true), new KeyValuePair<int, bool>(1, true), new KeyValuePair<int, bool>(0, false),
        };
        Assert.Equal("op", LiveSave.BlueMaskOrder(masks, 2));
        Assert.Equal("", LiveSave.BlueMaskOrder(masks, 4));
        Assert.Equal("", LiveSave.BlueMaskOrder(masks, 0));
    }

    [Theory]
    [InlineData(null, 3, 4, "pppo")]   // saved before the order was kept
    [InlineData("", 3, 4, "pppo")]
    [InlineData("op", 1, 3, "poo")]    // not the masks the save counts
    [InlineData("o?p", 1, 3, "poo")]
    [InlineData(null, 0, 2, "oo")]
    [InlineData("oppp", 3, 0, "")]
    public void WithoutAUsableOrderTheCountsAreUsed(string order, int poison, int wanted, string expected) =>
        Assert.Equal(expected, Row(LiveSave.PoisonedMasks(order, poison, wanted)));
}
