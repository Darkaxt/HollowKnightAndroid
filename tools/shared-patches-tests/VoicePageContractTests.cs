using System;
using System.IO;
using Xunit;

public class VoicePageContractTests
{
    static string ReadContract(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "source-contracts", name));
    }

    static string StripLineComments(string source)
    {
        string[] lines = source.Split('\n');
        for (int i = 0; i < lines.Length; i++)
        {
            int comment = lines[i].IndexOf("//", StringComparison.Ordinal);
            if (comment >= 0) lines[i] = lines[i].Substring(0, comment);
        }
        return string.Join("\n", lines);
    }

    [Fact]
    public void Voice_page_never_polls_uimanager_instance_or_calls_hide_menu_instant()
    {
        string code = StripLineComments(ReadContract("VoicePage.cs"));
        Assert.DoesNotContain("UIManager.instance", code);
        Assert.DoesNotContain("HideMenuInstant", code);
    }

    [Fact]
    public void Voice_page_transitions_through_show_and_hide_menu()
    {
        string page = ReadContract("VoicePage.cs");
        Assert.Contains("yield return _ui.HideMenu(caller);", page);
        Assert.Contains("yield return _ui.ShowMenu(_voicesScreen);", page);
        Assert.Contains("yield return _ui.HideMenu(_voicesScreen);", page);
        Assert.Contains("yield return _ui.ShowMenu(returnScreen);", page);
    }

    [Fact]
    public void Voice_page_strips_audio_slider_and_never_writes_game_volumes()
    {
        string page = ReadContract("VoicePage.cs");
        Assert.Contains("DestroyImmediate(audioSlider);", page);
        Assert.Contains("slider.onValueChanged = new Slider.SliderEvent();", page);
        Assert.DoesNotContain("masterVolume =", page);
        Assert.DoesNotContain("soundVolume =", page);
        Assert.DoesNotContain("musicVolume =", page);
    }

    // On the device the game's layout moved every line, and the values were cut off to nothing.
    [Fact]
    public void Voice_page_places_its_own_lines_and_never_cuts_a_value()
    {
        Assert.Contains("StopLayout(_voicesScreen);", ReadContract("VoicePage.cs"));
        string options = ReadContract("VoicePageOptions.cs");
        Assert.Contains("groups[i].enabled = false;", options);
        Assert.Contains("value.verticalOverflow = VerticalWrapMode.Overflow;", options);
    }

    [Fact]
    public void Runtime_mutes_tracked_sources_by_current_clip()
    {
        string runtime = ReadContract("HollowKnightVoiceRuntime.cs");
        Assert.Contains("src => src.clip != null && VoiceAudioMute.IsMutedClip(src.clip.name),", runtime);
    }
}
