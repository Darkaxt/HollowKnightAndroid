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
}
