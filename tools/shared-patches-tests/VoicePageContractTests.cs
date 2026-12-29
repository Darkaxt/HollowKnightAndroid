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

    static string ReadVoiceFile(string name)
    {
        return File.ReadAllText(Path.Combine(RepoRoot(),
            "tools", "hollow-knight-patches", "src", "voices", name));
    }

    [Fact]
    public void Mods_menu_hooks_up_voice_page_and_teardown()
    {
        string modsMenu = File.ReadAllText(Path.Combine(RepoRoot(),
            "tools", "hollow-knight-patches", "src", "mods", "HollowKnightNativeModsMenu.cs"));
        Assert.Contains("VoicePage.AttachModsScreen(_modsScreen);", modsMenu);
        Assert.Contains("VoicePage.DetachModsScreen(_modsScreen);", modsMenu);
    }

    [Fact]
    public void Voice_page_uses_show_and_hide_menu_and_deselects_before_opening()
    {
        string page = ReadVoiceFile("VoicePage.cs");
        Assert.Contains("yield return _ui.HideMenu(caller);", page);
        Assert.Contains("yield return _ui.ShowMenu(_voicesScreen);", page);
        Assert.Contains("yield return _ui.HideMenu(_voicesScreen);", page);
        Assert.Contains("yield return _ui.ShowMenu(returnScreen);", page);
        Assert.Contains("_ui.HideMenuInstant(_voicesScreen);", page);
        Assert.Contains("selected.ForceDeselect();", page);
    }

    [Fact]
    public void Voice_page_handles_cancel_on_every_row_and_neutralizes_clones()
    {
        string page = ReadVoiceFile("VoicePage.cs");
        Assert.Contains("sealed class VoicePageRowDriver : MonoBehaviour, ICancelHandler", page);
        Assert.Contains("sealed class VoicePageBackDriver : MonoBehaviour,", page);
        Assert.Contains("sealed class VoicePageEntryDriver : MonoBehaviour,", page);
        Assert.Contains("cancelAction = CancelAction.DoNothing;", page);
        Assert.Contains("Instantiate(template, _stagingRoot.transform, false);", page);
        Assert.Contains("DestroyImmediate(oldList);", page);
        Assert.Contains("DisableForeignDrivers(", page);
    }

    [Fact]
    public void Voice_page_finds_back_by_structure_and_strips_slider_listeners()
    {
        string page = ReadVoiceFile("VoicePage.cs");
        Assert.Contains("FindBackButtonByStructure(", page);
        Assert.DoesNotContain("\"BACK\"", page);
        Assert.Contains("DestroyImmediate(audioSlider);", page);
        Assert.Contains("slider.onValueChanged = new Slider.SliderEvent();", page);
        Assert.DoesNotContain("masterVolume =", page);
        Assert.DoesNotContain("soundVolume =", page);
        Assert.DoesNotContain("musicVolume =", page);
    }

    [Fact]
    public void Runtime_mutes_by_current_clip_and_fixed_name_conversations_have_one_page()
    {
        string runtime = ReadVoiceFile("HollowKnightVoiceRuntime.cs");
        Assert.Contains("src => src.clip != null && VoiceAudioMute.IsMutedClip(src.clip.name),", runtime);

        string dialogue = ReadVoiceFile("VoiceDialogue.cs");
        Assert.Contains("if (count > 0 && string.Equals(name, firstName, StringComparison.Ordinal)) break;", dialogue);
    }
}
