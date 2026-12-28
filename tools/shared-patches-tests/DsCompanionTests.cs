using Xunit;

namespace SharedPatches.Tests;

public sealed class DsCompanionTests
{
    string _taken;
    readonly DsCompanion _companion;

    public DsCompanionTests() { _companion = new DsCompanion(name => name == "DUALSOULS_STICKS_TAKEN" ? _taken : null); }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void Both_sticks_switch_once_however_long_they_are_held(bool configured)
    {
        Assert.Equal(configured, _companion.On(configured));
        Assert.True(_companion.Poll(true, configured));
        Assert.False(_companion.Poll(true, configured));
        Assert.Equal(!configured, _companion.On(configured));
        Assert.False(_companion.Poll(false, configured));
        Assert.True(_companion.Poll(true, configured));
        Assert.Equal(configured, _companion.On(configured));
    }

    [Fact]
    public void A_plugin_with_a_settings_window_has_the_sticks_to_itself()
    {
        _taken = "1";
        Assert.False(_companion.Poll(true, true));
        Assert.True(_companion.On(true));
        _taken = "0";   // its shortcut was switched off while the sticks were still held
        Assert.False(_companion.Poll(true, true));
        _companion.Poll(false, true);
        Assert.True(_companion.Poll(true, true));
        Assert.False(_companion.On(true));
    }

    [Fact]
    public void The_choice_outlives_a_reload_of_the_configuration()
    {
        _companion.Poll(true, true);
        Assert.False(_companion.On(true));
        Assert.False(_companion.On(false));
    }

    [Fact]
    public void The_test_command_sets_it_and_hands_it_back()
    {
        Assert.Equal("ok companion=0", _companion.Command(new[] { "companion", "0" }));
        Assert.False(_companion.On(true));
        Assert.Equal("ok companion=1", _companion.Command(new[] { "companion", "1" }));
        Assert.True(_companion.On(false));
        Assert.Equal("ok companion=-1", _companion.Command(new[] { "companion", "config" }));
        Assert.False(_companion.On(false));
        Assert.Equal(DsCompanion.Usage, _companion.Command(new[] { "companion" }));
        Assert.Equal(DsCompanion.Usage, _companion.Command(new[] { "companion", "yes" }));
    }
}
