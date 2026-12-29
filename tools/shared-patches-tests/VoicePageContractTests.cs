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
    public void Mods_menu_uses_button_role_voices_and_registers_with_voice_page()
    {
        string modsMenu = File.ReadAllText(Path.Combine(RepoRoot(),
            "tools", "hollow-knight-patches", "src", "mods", "HollowKnightNativeModsMenu.cs"));
        Assert.Contains("enum ButtonRole { Group, Row, Reset, Voices, Back }", modsMenu);
        Assert.Contains("VoicePage.RegisterModsMenu(_modsScreen,", modsMenu);
        Assert.Contains("VoicePage.OpenFromMods(_modsScreen, button.Selectable);", modsMenu);
        Assert.Contains("VoicePage.UnregisterModsMenu(_modsScreen);", modsMenu);
    }

    [Fact]
    public void Voice_page_never_polls_uimanager_instance_and_aborts_without_hide_menu_instant()
    {
        string page = ReadVoiceFile("VoicePage.cs");
        Assert.DoesNotContain("UIManager.instance", page);
        Assert.Contains("Resources.FindObjectsOfTypeAll<UIManager>()", page);
        Assert.DoesNotContain("HideMenuInstant", page);
        Assert.Contains("IsFadingMenuField.SetValue(_ui, false);", page);
        Assert.Contains("if (MenuStateAllowsPage(_ui.uiState) && _ui.ih != null) _ui.ih.StartUIInput();", page);
        Assert.Contains("_suppressHiddenUntil", page);
    }

    [Fact]
    public void Voice_page_uses_show_and_hide_menu_and_deselects_before_opening()
    {
        string page = ReadVoiceFile("VoicePage.cs");
        Assert.Contains("yield return _ui.HideMenu(caller);", page);
        Assert.Contains("yield return _ui.ShowMenu(_voicesScreen);", page);
        Assert.Contains("yield return _ui.HideMenu(_voicesScreen);", page);
        Assert.Contains("yield return _ui.ShowMenu(returnScreen);", page);
        Assert.Contains("selected.ForceDeselect();", page);
        Assert.Contains("if (caller == null) return \"error open Audio or Mods menu first\";", page);
    }

    [Fact]
    public void Voice_page_handles_cancel_cursors_and_right_stick_on_slider_row()
    {
        string page = ReadVoiceFile("VoicePage.cs");
        Assert.Contains("sealed class VoicePageRowDriver : MonoBehaviour,", page);
        Assert.Contains("ISelectHandler, IDeselectHandler, ICancelHandler", page);
        Assert.Contains("SliderRightStickInput", page);
        Assert.Contains("CursorHotspot", page);
        Assert.Contains("CursorLeft", page);
        Assert.Contains("CursorRight", page);
        Assert.Contains("cancelAction = CancelAction.DoNothing;", page);
        Assert.Contains("Instantiate(template, _stagingRoot.transform, false);", page);
        Assert.Contains("DestroyImmediate(oldList);", page);
    }

    [Fact]
    public void Voice_page_finds_audio_back_by_apply_audio_settings_and_strips_slider_listeners()
    {
        string page = ReadVoiceFile("VoicePage.cs");
        Assert.Contains("nameof(UIManager.ApplyAudioMenuSettings)", page);
        Assert.DoesNotContain("CancelAction.ApplyAudioSettings", page);
        Assert.Contains("\"ApplyButton\"", page);
        Assert.DoesNotContain("\"BACK\"", page);
        Assert.Contains("_audioLastSlider", page);
        Assert.Contains("typeof(MenuAudioSlider).GetField(\"slider\"", page);
        Assert.Contains("typeof(MenuAudioSlider).GetField(\"textUI\"", page);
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
