using DualSouls.Voices;
using Xunit;

public class VoiceDialogueTests
{
    [Fact]
    public void Normal_conversation_uses_zero_based_page()
    {
        Assert.Equal("ELDERBUG_INTRO_MAIN_0",
            VoiceDialogue.BuildRecordingName("ELDERBUG_INTRO_MAIN", 0, "Town", false, false));
        Assert.Equal("ELDERBUG_INTRO_MAIN_2",
            VoiceDialogue.BuildRecordingName("ELDERBUG_INTRO_MAIN", 2, "Town", true, false));
    }

    [Fact]
    public void Special_v4_lines_and_pale_court_keys_match_recordings()
    {
        Assert.Null(VoiceDialogue.BuildRecordingName("JINN_OFFER", 0, "Room_Jinn", true, false));
        Assert.Equal("DREAM_JIJI_0", VoiceDialogue.BuildRecordingName("DREAM", 0, "Room_Ouiji", true, false));
        Assert.Equal("DREAM_JIJI_1", VoiceDialogue.BuildRecordingName("DREAM", 1, "Room_Ouiji", true, false));
        Assert.Equal("DREAM_0", VoiceDialogue.BuildRecordingName("DREAM", 0, "Town", true, false));

        Assert.Equal("XERO_INSPECT_ALT_0", VoiceDialogue.BuildRecordingName("XERO_INSPECT", 0, "RestingGrounds_02", false, false));
        Assert.Equal("XERO_INSPECT_0", VoiceDialogue.BuildRecordingName("XERO_INSPECT", 0, "RestingGrounds_02", true, false));

        Assert.Equal("WHITE_DEFENDER_OUTRO_1A_0", VoiceDialogue.BuildRecordingName("WHITE_DEFENDER_OUTRO_1a", 0, "Waterways_15", true, false));
        Assert.Equal("WHITE_DEFENDER_OUTRO_1B_0", VoiceDialogue.BuildRecordingName("WHITE_DEFENDER_OUTRO_1b", 0, "Waterways_15", true, false));

        Assert.Equal("GRUB_BOTTLE_DREAM_0_1", VoiceDialogue.BuildRecordingName("GRUB_BOTTLE_DREAM", 0, "Crossroads_05", true, false));
        Assert.Equal("GRUB_BOTTLE_DREAM_0_28", VoiceDialogue.BuildRecordingName("GRUB_BOTTLE_DREAM", 0, "Ruins2_11", true, false, _ => 0));
        Assert.Equal("GRUB_BOTTLE_DREAM_0_30", VoiceDialogue.BuildRecordingName("GRUB_BOTTLE_DREAM", 0, "Ruins2_11", true, false, _ => 1));
        Assert.Equal("GRUB_BOTTLE_DREAM_0_31", VoiceDialogue.BuildRecordingName("GRUB_BOTTLE_DREAM", 0, "Ruins2_11", true, false, _ => 2));
        Assert.Null(VoiceDialogue.BuildRecordingName("GRUB_BOTTLE_DREAM", 0, "Town", true, false));

        Assert.Equal("SHEO_DREAM_PC_0", VoiceDialogue.BuildRecordingName("SHEO_DREAM", 0, "Room_nailmaster_02", true, true));
        Assert.Equal("SHEO_DREAM_0", VoiceDialogue.BuildRecordingName("SHEO_DREAM", 0, "Room_nailmaster_02", true, false));
        Assert.Equal("CC_OUTRO_1A_0", VoiceDialogue.BuildRecordingName("CC_OUTRO_1a", 0, "Town", true, false));
        Assert.Equal("CC_OUTRO_1B_0", VoiceDialogue.BuildRecordingName("CC_OUTRO_1b", 0, "Town", true, false));
        Assert.Equal("RCC_OUTRO_1A_0", VoiceDialogue.BuildRecordingName("RCC_OUTRO_1a", 0, "Town", true, false));
        Assert.Equal("RCC_OUTRO_1B_0", VoiceDialogue.BuildRecordingName("RCC_OUTRO_1b", 0, "Town", true, false));
    }

    [Fact]
    public void Page_mapping_follows_original_page_breaks_across_box_overflow_and_translations()
    {
        string raw = "First long page part one and part two.<page>Second page text.";
        Assert.Equal(2, VoiceDialogue.CountLogicalPages(raw));

        bool overflow;
        int p1 = VoiceDialogue.ResolveRecordingPage(1, raw, 0, 2, -1, out overflow);
        Assert.Equal(0, p1);
        Assert.False(overflow);

        // Box wrapped page 0 onto a second visual page: must not advance to page 1.
        int p2 = VoiceDialogue.ResolveRecordingPage(2, raw, 20, 2, 0, out overflow);
        Assert.Equal(-1, p2);
        Assert.True(overflow);

        // Third visual page starts after <page>: maps to recording 1.
        int p3 = VoiceDialogue.ResolveRecordingPage(3, raw, raw.IndexOf("Second"), 2, 0, out overflow);
        Assert.Equal(1, p3);
        Assert.False(overflow);

        // Translation with an extra <page> beyond English's 2 pages stays silent.
        string translated = "Uno<page>Dos<page>Tres";
        int extra = VoiceDialogue.ResolveRecordingPage(3, translated, translated.IndexOf("Tres"), 2, 1, out overflow, isEnglish: false);
        Assert.Equal(-1, extra);
        Assert.False(overflow);

        // Non-English text with a different <page> count than English plays nothing even on page 1.
        int mismatchFirst = VoiceDialogue.ResolveRecordingPage(1, translated, 0, 2, -1, out overflow, isEnglish: false);
        Assert.Equal(-1, mismatchFirst);

        // Non-English text with the same <page> count maps normally.
        string translatedMatch = "Uno<page>Dos";
        int matchSecond = VoiceDialogue.ResolveRecordingPage(2, translatedMatch, translatedMatch.IndexOf("Dos"), 2, 0, out overflow, isEnglish: false);
        Assert.Equal(1, matchSecond);

        // CountRecordingPages counts consecutive recordings through BuildRecordingName.
        int count = VoiceDialogue.CountRecordingPages("DREAM", "Room_Ouiji", true, false,
            name => name == "DREAM_JIJI_0" || name == "DREAM_JIJI_1");
        Assert.Equal(2, count);

        // Fixed-name conversations (warrior graves, outros, Pale Court Sheo) have 1 page, not 64.
        Assert.Equal(1, VoiceDialogue.CountRecordingPages("XERO_INSPECT", "RestingGrounds_02", false, false,
            name => name == "XERO_INSPECT_ALT_0"));
        Assert.Equal(1, VoiceDialogue.CountRecordingPages("WHITE_DEFENDER_OUTRO_1a", "Waterways_15", true, false,
            name => name == "WHITE_DEFENDER_OUTRO_1A_0"));
        Assert.Equal(1, VoiceDialogue.CountRecordingPages("CC_OUTRO_1a", "Town", true, false,
            name => name == "CC_OUTRO_1A_0"));
        Assert.Equal(1, VoiceDialogue.CountRecordingPages("SHEO_DREAM", "Room_nailmaster_02", true, true,
            name => name == "SHEO_DREAM_PC_0"));
    }

    [Fact]
    public void Without_the_text_layout_only_a_certain_first_page_plays()
    {
        const string raw = "One.<page>Two.";
        bool overflow;
        Assert.Equal(0, VoiceDialogue.ResolveRecordingPage(1, raw, -1, 0, -1, out overflow));
        Assert.Equal(0, VoiceDialogue.ResolveRecordingPage(1, null, -1, 0, -1, out overflow));

        // The second shown page may still be the first <page>.
        Assert.Equal(-1, VoiceDialogue.ResolveRecordingPage(2, raw, -1, 0, 0, out overflow));
        Assert.False(overflow);
        Assert.Equal(-1, VoiceDialogue.ResolveRecordingPage(2, null, -1, 0, 0, out overflow));
        Assert.False(overflow);

        // A translation counts only once its text could be compared.
        Assert.Equal(0, VoiceDialogue.ResolveRecordingPage(1, raw, -1, 2, -1, out overflow, isEnglish: false));
        Assert.Equal(-1, VoiceDialogue.ResolveRecordingPage(1, null, -1, 2, -1, out overflow, isEnglish: false));
        Assert.Equal(-1, VoiceDialogue.ResolveRecordingPage(1, raw, -1, 3, -1, out overflow, isEnglish: false));
    }

    [Fact]
    public void Share_shown_counts_the_text_of_one_page_break()
    {
        const string raw = "0123456789<page>abcdefghij";
        Assert.Equal(0.4f, VoiceDialogue.ShareShown(raw, 0, 4), 3);
        Assert.Equal(0.7f, VoiceDialogue.ShareShown(raw, 4, 7), 3);
        Assert.Equal(1f, VoiceDialogue.ShareShown(raw, 7, 16));
        Assert.Equal(0.5f, VoiceDialogue.ShareShown(raw, 16, 21), 3);
        Assert.Equal(1f, VoiceDialogue.ShareShown(raw, 21, -1));
        Assert.Equal(1f, VoiceDialogue.ShareShown(null, -1, -1));
        Assert.Equal(1f, VoiceDialogue.ShareShown(raw, -1, 4));
    }

    [Fact]
    public void Two_part_conversation_continues_when_use_stop_is_false()
    {
        Assert.False(VoiceDialogue.ShouldStopOnHide(false));
        Assert.True(VoiceDialogue.ShouldStopOnHide(true));
    }

    [Fact]
    public void Text_patches_apply_only_in_english()
    {
        Assert.Equal("Hold more of your charms.",
            VoiceDialogue.PatchText("SHOP_DESC_NOTCH_4", "Hold more charms.", true));
        Assert.Equal("Hold more charms.",
            VoiceDialogue.PatchText("SHOP_DESC_NOTCH_4", "Hold more charms.", false));
        Assert.StartsWith("Again we meet little ghost.",
            VoiceDialogue.PatchText("HORNET_FOUNTAIN_1", "orig", true));
        Assert.Equal("orig",
            VoiceDialogue.PatchText("HORNET_FOUNTAIN_1", "orig", false));
    }
}
