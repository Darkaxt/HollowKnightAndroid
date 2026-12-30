using System;
using DualSouls.Mods;
using DualSouls.Voices;
using Xunit;

public class VoiceOptionsTests
{
    static string Value(VoiceOption option, VoiceSettings settings) { return VoiceOptions.Value(option, settings, true); }

    [Fact]
    public void Every_option_shows_its_default_and_changes_its_own_setting()
    {
        Assert.Equal(Enum.GetValues(typeof(VoiceOption)).Length, VoiceOptions.All.Length);
        foreach (VoiceOption option in VoiceOptions.All)
        {
            // Started and stopped, not set: below.
            if (option == VoiceOption.Precepts) continue;
            var settings = new VoiceSettings(null);
            if (option == VoiceOption.BossShouts) settings.DreamNail = false;
            string before = VoiceOptions.Describe(settings, true);
            string value = Value(option, settings);
            Assert.True(VoiceOptions.Change(option, settings, true, 1));
            Assert.NotEqual(value, Value(option, settings));
            Assert.True(VoiceOptions.Change(option, settings, true, -1));
            Assert.Equal(before, VoiceOptions.Describe(settings, true));
            Assert.False(string.IsNullOrEmpty(VoiceOptions.Label(option)));
            Assert.False(string.IsNullOrEmpty(VoiceOptions.Help(option, settings, true)));
        }
        Assert.Equal(
            "Dampen:OFF,ScrollLock:OFF,AutoScroll:OFF,AutoScrollSpeed:NORMAL,DreamNail:ON,BossShouts:ON(locked),Shop:ON,Inventory:ON,Precepts:OFF(locked)",
            VoiceOptions.Describe(new VoiceSettings(null), true));
    }

    [Fact]
    public void Speed_goes_round_in_both_directions()
    {
        var settings = new VoiceSettings(null);
        foreach (string expected in new[] { "SLOW", "INSTANT", "FAST", "NORMAL" })
        {
            Assert.True(VoiceOptions.Change(VoiceOption.AutoScrollSpeed, settings, true, 1));
            Assert.Equal(expected, Value(VoiceOption.AutoScrollSpeed, settings));
        }
        foreach (string expected in new[] { "FAST", "INSTANT", "SLOW" })
        {
            Assert.True(VoiceOptions.Change(VoiceOption.AutoScrollSpeed, settings, true, -1));
            Assert.Equal(expected, Value(VoiceOption.AutoScrollSpeed, settings));
        }
    }

    [Fact]
    public void Boss_shouts_change_only_without_dream_nail_dialogue_and_say_why()
    {
        var settings = new VoiceSettings(null);
        Assert.False(VoiceOptions.Change(VoiceOption.BossShouts, settings, true, 1));
        Assert.False(settings.BossShouts);
        Assert.Contains("Dream Nail Dialogue", VoiceOptions.Help(VoiceOption.BossShouts, settings, true));
        // The shouts do play now.
        Assert.Equal("ON", Value(VoiceOption.BossShouts, settings));

        Assert.True(VoiceOptions.Change(VoiceOption.DreamNail, settings, true, 1));
        Assert.Equal("OFF", Value(VoiceOption.BossShouts, settings));
        Assert.True(VoiceOptions.Change(VoiceOption.BossShouts, settings, true, 1));
        Assert.True(settings.BossShouts);
    }

    [Fact]
    public void Refused_dampening_shows_off_says_why_and_keeps_the_choice()
    {
        var settings = new VoiceSettings(null) { Dampen = true };
        Assert.Equal("OFF", VoiceOptions.Value(VoiceOption.Dampen, settings, false));
        Assert.False(VoiceOptions.Change(VoiceOption.Dampen, settings, false, 1));
        Assert.Contains("9 or 10", VoiceOptions.Help(VoiceOption.Dampen, settings, false));
        Assert.True(settings.Dampen);
        Assert.Equal("ON", VoiceOptions.Value(VoiceOption.Dampen, settings, true));
    }

    // Where the game's Back button begins and the screen ends, in the units of the page.
    const float BackTop = -928f;
    const float ScreenBottom = -1164f;

    [Fact]
    public void Lines_help_and_back_stand_below_each_other_on_the_screen()
    {
        float half = VoiceOptions.RowStep / 2f;
        float above = VoiceOptions.VolumeY;
        for (int i = 0; i < VoiceOptions.All.Length; i++)
        {
            float y = VoiceOptions.RowY(i);
            Assert.True(above - y >= VoiceOptions.RowStep);
            above = y;
        }
        float helpTop = VoiceOptions.HelpY + VoiceOptions.HelpHeight / 2f;
        float helpBottom = VoiceOptions.HelpY - VoiceOptions.HelpHeight / 2f;
        Assert.True(above - half >= helpTop);
        Assert.True(helpBottom >= BackTop);
        Assert.True(BackTop > ScreenBottom);
    }

    [Fact]
    public void Groups_have_a_wider_gap()
    {
        foreach (VoiceOption first in new[] { VoiceOption.ScrollLock, VoiceOption.DreamNail, VoiceOption.Shop, VoiceOption.Precepts })
        {
            int i = Array.IndexOf(VoiceOptions.All, first);
            Assert.True(VoiceOptions.RowY(i - 1) - VoiceOptions.RowY(i) > VoiceOptions.RowStep);
        }
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(false, false)]
    public void Every_line_has_a_value_and_a_help_text_that_fits(bool dreamNail, bool dampenAllowed)
    {
        var settings = new VoiceSettings(null) { DreamNail = dreamNail };
        foreach (VoiceOption option in VoiceOptions.All)
        {
            Assert.False(string.IsNullOrEmpty(VoiceOptions.Value(option, settings, dampenAllowed)));
            AssertHelpFits(VoiceOptions.Help(option, settings, dampenAllowed));
        }
        AssertHelpFits(VoiceOptions.VolumeHelp);
    }

    [Theory]
    [InlineData(VoicePreceptsState.Unavailable, "OFF", true)]
    [InlineData(VoicePreceptsState.Silent, "OFF", false)]
    [InlineData(VoicePreceptsState.Playing, "ON", false)]
    public void The_precepts_show_whether_they_run_and_are_no_setting(VoicePreceptsState state, string value, bool locked)
    {
        var settings = new VoiceSettings(null);
        Assert.Equal(value, VoiceOptions.Value(VoiceOption.Precepts, settings, true, state));
        Assert.Equal(locked, VoiceOptions.Locked(VoiceOption.Precepts, settings, true, state));
        Assert.Equal(locked, VoiceOptions.Help(VoiceOption.Precepts, settings, true, state).Contains("not there"));
        AssertHelpFits(VoiceOptions.Help(VoiceOption.Precepts, settings, true, state));
        Assert.False(VoiceOptions.Change(VoiceOption.Precepts, settings, true, 1));
    }

    static void AssertHelpFits(string help)
    {
        Assert.False(string.IsNullOrEmpty(help));
        int lines = TweakMenuPresenterLayout.DescriptionLineCount(help);
        Assert.True(lines * TweakMenuPresenterLayout.DescriptionLineHeight <= VoiceOptions.HelpHeight, help);
    }

    [Fact]
    public void Dampening_is_refused_below_nine_or_above_the_voice()
    {
        Assert.True(VoiceDampen.Allowed(10f, 10f, 10f, 10));
        Assert.True(VoiceDampen.Allowed(9f, 9f, 9f, 9));
        Assert.False(VoiceDampen.Allowed(8f, 10f, 10f, 10));
        Assert.False(VoiceDampen.Allowed(10f, 8f, 10f, 10));
        Assert.False(VoiceDampen.Allowed(10f, 10f, 0f, 10));
        Assert.False(VoiceDampen.Allowed(9f, 9f, 10f, 9));
    }

    [Fact]
    public void Dampening_takes_one_second_down_to_55_percent_and_one_back()
    {
        var dampen = new VoiceDampen();
        Assert.Equal(1f, dampen.Advance(0.1f, false));
        float half = dampen.Advance(0.5f, true);
        Assert.InRange(half, 0.74f, 0.75f);
        Assert.Equal(0.55f, dampen.Advance(0.6f, true), 3);
        Assert.Equal(0.55f, dampen.Advance(5f, true), 3);

        // Turned round on the way, it goes on from where it is.
        Assert.Equal(half, dampen.Advance(0.5f, false), 3);
        Assert.Equal(0.55f, dampen.Advance(0.5f, true), 3);
        Assert.Equal(1f, dampen.Advance(1f, false));

        dampen.Advance(1f, true);
        dampen.Release();
        Assert.Equal(1f, dampen.Gain);
    }
}
