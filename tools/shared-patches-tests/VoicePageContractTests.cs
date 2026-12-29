using System;
using System.IO;
using Xunit;

public class VoicePageContractTests
{
    static string RepoRoot()
    {
        string dir = AppContext.BaseDirectory;
        while (!string.IsNullOrEmpty(dir))
        {
            if (Directory.Exists(Path.Combine(dir, "tools", "hollow-knight-patches")))
                return dir;
            dir = Path.GetDirectoryName(dir);
        }
        throw new DirectoryNotFoundException("Could not locate repository root.");
    }

    [Fact]
    public void Mods_menu_hooks_up_voice_page_and_teardown()
    {
        string modsMenu = File.ReadAllText(Path.Combine(RepoRoot(),
            "tools", "hollow-knight-patches", "src", "mods", "HollowKnightNativeModsMenu.cs"));
        Assert.Contains("VoicePage.Attach(_ui, _modsScreen);", modsMenu);
        Assert.Contains("VoicePage.Detach();", modsMenu);
    }

    [Fact]
    public void Voice_page_is_gated_on_active_and_never_writes_game_volumes()
    {
        string page = File.ReadAllText(Path.Combine(RepoRoot(),
            "tools", "hollow-knight-patches", "src", "voices", "VoicePage.cs"));
        Assert.Contains("if (!HollowKnightVoices.Active", page);
        Assert.Contains("UnityEngine.Object.Destroy(template);", page);
        Assert.DoesNotContain("masterVolume =", page);
        Assert.DoesNotContain("soundVolume =", page);
        Assert.DoesNotContain("musicVolume =", page);
        Assert.Contains("HollowKnightVoices.MarkPageOpened();", page);
    }
}
