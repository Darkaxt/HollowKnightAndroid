using DualSouls.Mods;
using Xunit;

namespace SharedPatches.Tests;

public sealed class BenchRestTests
{
    [Theory]
    // Both games: seated by hand, after a load, asleep, with the map.
    [InlineData("Resting")] [InlineData("Start Rest")] [InlineData("Init Resting")] [InlineData("Startle")]
    [InlineData("Fall Asleep")] [InlineData("Map Idle")]
    // Silksong only.
    [InlineData("Idle Anim")] [InlineData("Craft Tools Anim")] [InlineData("Wait for control?")]
    public void ASeatedPlayerGetsUpThroughTheGamesOwnStates(string state)
    {
        Assert.Equal(new[] { "Get Off", "Regain Control", "Reactivate" }, Entered(state, true));
    }

    [Theory]
    [InlineData("Wake?")] [InlineData("Tilt translate")] [InlineData("Get Off")] [InlineData("Idle Pause")]
    public void OneWhoIsGettingUpIsLetGoToo(string state)
    {
        // The flag is down by then, but not yet the hold on the controls.
        Assert.Equal(new[] { "Get Off", "Regain Control", "Reactivate" }, Entered(state, false));
    }

    [Theory]
    [InlineData(null)] [InlineData("")] [InlineData("Idle")] [InlineData("In Range")] [InlineData("Inactive")]
    [InlineData("Inert")] [InlineData("Regain Control")] [InlineData("Reactivate")]
    public void AFreeBenchIsLeftAloneWhateverTheFlagSays(string state)
    {
        Assert.Empty(Entered(state, true));
        Assert.Empty(Entered(state, false));
    }

    [Theory]
    [InlineData("Pause Frame")] [InlineData("Init")] [InlineData("Idle Start Pause")]
    public void ABenchThatOnlyStartsIsLeftAloneWhenNobodySits(string state)
    {
        Assert.Empty(Entered(state, false));
    }

    static List<string> Entered(string state, bool atBench)
    {
        var entered = new List<string>();
        Assert.Equal(BenchRest.GetUp(state, atBench, entered.Add), entered.Count > 0);
        return entered;
    }
}
