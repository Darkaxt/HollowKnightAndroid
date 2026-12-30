using System;
using System.IO;
using DualSouls.Voices;
using Xunit;

public class VoiceSettingsTests : IDisposable
{
    readonly string _dir;

    public VoiceSettingsTests()
    {
        _dir = Path.Combine(Path.GetTempPath(), "ds-voice-settings-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, true);
    }

    [Fact]
    public void Missing_or_invalid_values_use_default_and_unknown_lines_are_kept()
    {
        string path = Path.Combine(_dir, "settings.txt");
        var missing = new VoiceSettings(path);
        Assert.Equal(VoiceSettings.DefaultVolume, missing.Volume);

        File.WriteAllText(path, "scroll_lock=true\nvolume=99\nfuture_key=hello\n");
        var invalid = new VoiceSettings(path);
        Assert.Equal(VoiceSettings.DefaultVolume, invalid.Volume);

        invalid.Volume = 6;
        Assert.True(invalid.Save());
        Assert.False(File.Exists(path + ".tmp"));

        string saved = File.ReadAllText(path);
        Assert.Contains("scroll_lock=true\n", saved);
        Assert.Contains("volume=6\n", saved);
        Assert.Contains("future_key=hello\n", saved);
    }

    [Fact]
    public void Menu_style_is_kept_and_an_unknown_one_is_no_choice()
    {
        string path = Path.Combine(_dir, "settings.txt");
        var settings = new VoiceSettings(path);
        Assert.Equal("", settings.MenuStyle);
        Assert.True(settings.Save());
        Assert.DoesNotContain("menu_style", File.ReadAllText(path));

        settings.MenuStyle = VoiceExtraChoices.StyleGame;
        Assert.True(settings.Save());
        Assert.Equal(VoiceExtraChoices.StyleGame, new VoiceSettings(path).MenuStyle);

        File.WriteAllText(path, "menu_style=other\n");
        Assert.Equal("", new VoiceSettings(path).MenuStyle);
    }

    [Fact]
    public void Reload_if_changed_picks_up_external_edits()
    {
        string path = Path.Combine(_dir, "settings.txt");
        File.WriteAllText(path, "volume=4\n");
        var settings = new VoiceSettings(path);
        Assert.Equal(4, settings.Volume);
        Assert.False(settings.ReloadIfChanged());

        File.WriteAllText(path, "volume=8\nextra=1\n");
        File.SetLastWriteTimeUtc(path, DateTime.UtcNow.AddSeconds(5));
        Assert.True(settings.ReloadIfChanged());
        Assert.Equal(8, settings.Volume);
    }

    [Fact]
    public void Effective_volume_multiplies_voice_and_master()
    {
        Assert.Equal(0f, VoiceSettings.EffectiveVolume(0, 10f), 3);
        Assert.Equal(0.5f, VoiceSettings.EffectiveVolume(5, 10f), 3);
        Assert.Equal(0.25f, VoiceSettings.EffectiveVolume(5, 5f), 3);
        Assert.Equal(1f, VoiceSettings.EffectiveVolume(10, 10f), 3);
    }

    [Fact]
    public void Volume_bar_steps_and_touch_mapping_clamp_to_range()
    {
        Assert.Equal(0, VoiceSettings.StepVolume(0, -1));
        Assert.Equal(1, VoiceSettings.StepVolume(0, 1));
        Assert.Equal(10, VoiceSettings.StepVolume(10, 1));
        Assert.Equal(9, VoiceSettings.StepVolume(10, -1));

        Assert.Equal(0, VoiceSettings.VolumeFromNormalized(-0.2f));
        Assert.Equal(0, VoiceSettings.VolumeFromNormalized(0f));
        Assert.Equal(5, VoiceSettings.VolumeFromNormalized(0.5f));
        Assert.Equal(7, VoiceSettings.VolumeFromNormalized(0.66f));
        Assert.Equal(10, VoiceSettings.VolumeFromNormalized(1.5f));
        Assert.Equal(0.5f, VoiceSettings.NormalizedFromVolume(5), 3);
    }

    [Fact]
    public void Page_opened_flag_persists_without_losing_volume_or_unknown_lines()
    {
        string path = Path.Combine(_dir, "settings.txt");
        File.WriteAllText(path, "volume=7\nother=keep\n");
        var settings = new VoiceSettings(path);
        Assert.False(settings.PageOpened);

        settings.PageOpened = true;
        Assert.True(settings.Save());

        var reloaded = new VoiceSettings(path);
        Assert.True(reloaded.PageOpened);
        Assert.Equal(7, reloaded.Volume);
        Assert.Contains("page_opened=1\n", File.ReadAllText(path));
        Assert.Contains("other=keep\n", File.ReadAllText(path));
    }

    [Fact]
    public void Options_have_the_original_defaults_and_are_kept()
    {
        string path = Path.Combine(_dir, "settings.txt");
        var settings = new VoiceSettings(path);
        Assert.False(settings.ScrollLock);
        Assert.False(settings.AutoScroll);
        Assert.Equal(VoiceScrollSpeed.Normal, settings.AutoScrollSpeed);
        Assert.True(settings.DreamNail);
        Assert.False(settings.BossShouts);
        Assert.False(settings.Dampen);
        Assert.True(settings.Shop);
        Assert.True(settings.Inventory);

        // A default needs no line.
        Assert.True(settings.Save());
        Assert.Equal("volume=10\n", File.ReadAllText(path));

        settings.ScrollLock = settings.AutoScroll = settings.BossShouts = settings.Dampen = true;
        settings.DreamNail = settings.Shop = settings.Inventory = false;
        settings.AutoScrollSpeed = VoiceScrollSpeed.Slow;
        Assert.True(settings.Save());
        Assert.Equal(
            "volume=10\nscroll_lock=true\nauto_scroll=true\ndream_nail=false\nboss_shouts=true\ndampen=true\n" +
            "shop=false\ninventory=false\nauto_scroll_speed=slow\n", File.ReadAllText(path));

        var again = new VoiceSettings(path);
        Assert.True(again.ScrollLock && again.AutoScroll && again.BossShouts && again.Dampen);
        Assert.False(again.DreamNail || again.Shop || again.Inventory);
        Assert.Equal(VoiceScrollSpeed.Slow, again.AutoScrollSpeed);

        // Back to the default, a line that is there says so.
        again.DreamNail = true;
        again.AutoScrollSpeed = VoiceScrollSpeed.Normal;
        Assert.True(again.Save());
        Assert.Contains("dream_nail=true\n", File.ReadAllText(path));
        Assert.Contains("auto_scroll_speed=normal\n", File.ReadAllText(path));
    }

    [Fact]
    public void Options_that_cannot_be_read_are_the_default_and_the_last_line_counts()
    {
        string path = Path.Combine(_dir, "settings.txt");
        File.WriteAllText(path, "shop=maybe\ndampen=true\ndampen=\nauto_scroll=false\nauto_scroll=1\nauto_scroll_speed=9\n");
        var settings = new VoiceSettings(path);
        Assert.True(settings.Shop);
        Assert.False(settings.Dampen);
        Assert.True(settings.AutoScroll);
        Assert.Equal(VoiceScrollSpeed.Normal, settings.AutoScrollSpeed);

        Assert.True(settings.Save());
        Assert.Equal("shop=true\ndampen=false\nauto_scroll=true\nauto_scroll_speed=normal\nvolume=10\n", File.ReadAllText(path));
    }

    [Fact]
    public void Last_volume_line_alone_counts_and_invalid_last_resets_to_default()
    {
        string path = Path.Combine(_dir, "settings.txt");
        File.WriteAllText(path, "volume=3\nvolume=99\n");
        Assert.Equal(VoiceSettings.DefaultVolume, new VoiceSettings(path).Volume);

        File.WriteAllText(path, "volume=99\nvolume=4\n");
        Assert.Equal(4, new VoiceSettings(path).Volume);
    }
}
