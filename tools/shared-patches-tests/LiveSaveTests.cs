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
}
