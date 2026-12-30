using System;
using System.IO;
using System.Linq;
using DualSouls.Voices;
using Xunit;

public class VoiceExtraChoicesTests
{
    [Fact]
    public void The_other_title_comes_once_in_a_thousand_and_only_after_the_page_was_opened()
    {
        var rolls = Enumerable.Range(0, VoiceExtraChoices.AlternativeTitleOdds).ToList();
        Assert.Equal(1000, rolls.Count);
        Assert.Equal(1, rolls.Count(roll => VoiceExtraChoices.ShowsAlternativeTitle(true, roll)));
        Assert.DoesNotContain(rolls, roll => VoiceExtraChoices.ShowsAlternativeTitle(false, roll));
    }

    [Theory]
    [InlineData("", false, true)]
    [InlineData(VoiceExtraChoices.StyleOurs, false, true)]
    [InlineData(VoiceExtraChoices.StyleGame, false, false)]
    // The game shows a style it has just unlocked.
    [InlineData("", true, false)]
    [InlineData(VoiceExtraChoices.StyleOurs, true, false)]
    public void The_style_selects_itself_until_the_player_or_the_game_has_chosen(string choice, bool unlocked, bool ours)
    {
        Assert.Equal(ours, VoiceExtraChoices.SelectsOurStyle(choice, unlocked));
    }

    [Theory]
    [InlineData("Menu_Title", true, true)]
    [InlineData("Menu_Title", false, false)]   // still to come, through the hooks
    [InlineData("Tutorial_01", true, false)]
    [InlineData("Tutorial_01", false, false)]
    public void Only_a_title_that_already_stands_is_asked_again(string scene, bool made, bool follows)
    {
        Assert.Equal(follows, VoiceExtraChoices.FollowsTitle(scene, made));
    }

    // #259
    [Fact]
    public void The_live_switch_repeats_the_games_own_steps_and_never_touches_its_list()
    {
        string code = Contract("VoiceLiveSwitch.cs"), style = Contract("VoiceMenuStyle.cs");
        foreach (string step in new[] { "VoiceMenuStyle.OfferAgain();", "styles.LoadStyle(false, false);", "styles.UpdateTitle();", "list.PreInit();" })
            Assert.Contains(step, code);
        foreach (string word in new[] { "AwardAchievement", "achievementHandler", ".AchievementsList", "SharedData" })
            Assert.DoesNotContain(word, code);
        // The style is added to a title in one place only, so it cannot stand there twice.
        Assert.Equal(2, style.Split("Add(styles)").Length);
        Assert.Contains("if (!ReferenceEquals(_styles, styles))", style);
        // Coming and going both renew the menu's line.
        Assert.Equal(4, style.Split("RefreshOption()").Length);
    }

    static string Contract(string name)
    {
        return File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "source-contracts", name));
    }

    [Theory]
    [InlineData("Cinematic_Ending_A", false)]
    [InlineData("Cinematic_Ending_B", false)]
    [InlineData("Cinematic_Ending_C", true)]
    [InlineData("Cinematic_Ending_D", true)]
    [InlineData("Cinematic_Ending_E", true)]
    public void Endings_with_voices(string scene, bool voiced)
    {
        Assert.Equal(voiced, VoiceExtraChoices.IsVoicedEnding(scene));
    }

    [Theory]
    [InlineData("End_Credits", true, true, false, VoiceCreditsKind.AfterEnding)]
    [InlineData("End_Credits", true, false, false, VoiceCreditsKind.Game)]
    [InlineData("End_Credits", true, false, true, VoiceCreditsKind.Game)]
    [InlineData("End_Credits", false, true, false, VoiceCreditsKind.Game)]
    [InlineData("Menu_Credits", true, false, true, VoiceCreditsKind.FromExtras)]
    [InlineData("Menu_Credits", true, true, false, VoiceCreditsKind.Game)]
    [InlineData("Menu_Credits", false, false, true, VoiceCreditsKind.Game)]
    [InlineData("Menu_Title", true, true, true, VoiceCreditsKind.Game)]
    public void Which_credits_are_shown(string scene, bool available, bool ending, bool asked, VoiceCreditsKind kind)
    {
        Assert.Equal(kind, VoiceExtraChoices.Credits(scene, available, ending, asked));
    }

    [Fact]
    public void The_cards_follow_each_other_and_end()
    {
        float alpha;
        Assert.Equal(0, VoiceCreditsCards.At(0f, out alpha));
        Assert.Equal(0f, alpha);
        Assert.Equal(0, VoiceCreditsCards.At(5f, out alpha));
        Assert.Equal(1f, alpha);

        int last = 0;
        for (float seconds = 0f; seconds < 60f; seconds += 0.05f)
        {
            int card = VoiceCreditsCards.At(seconds, out alpha);
            Assert.InRange(card, last, last + 1);
            Assert.InRange(alpha, 0f, 1f);
            last = card;
        }
        Assert.Equal(VoiceCreditsCards.Count, last);
    }

    [Fact]
    public void The_names_wait_for_the_player_and_then_go_on()
    {
        var scroll = new VoiceCreditsScroll();
        float byItself = scroll.Step(0.1f, 0, false, 0f, 0f, 1080f);
        Assert.Equal(11.6f, byItself, 3);
        // Held and dragged, both ways.
        Assert.True(scroll.Step(0.1f, 1, false, 0f, 0f, 1080f) > byItself);
        Assert.True(scroll.Step(0.1f, -1, false, 0f, 0f, 1080f) < 0f);
        Assert.Equal(-30f, scroll.Step(0.1f, 0, true, -30f, 0f, 1080f));
        // They rest for a moment after that.
        Assert.Equal(0f, scroll.Step(0.5f, 0, false, 0f, 0f, 1080f));
        Assert.Equal(0f, scroll.Step(0.5f, 0, false, 0f, 0f, 1080f));
        Assert.Equal(byItself, scroll.Step(0.1f, 0, false, 0f, 0f, 1080f), 3);
    }

    [Fact]
    public void The_names_take_as_long_on_every_screen()
    {
        Assert.Equal(new VoiceCreditsScroll().Step(0.1f, 0, false, 0f, 0f, 1080f) * 2f,
            new VoiceCreditsScroll().Step(0.1f, 0, false, 0f, 0f, 2160f), 3);
        Assert.False(VoiceCreditsScroll.AtEnd(52394f, 1080f));
        Assert.True(VoiceCreditsScroll.AtEnd(52395f, 1080f));
        Assert.False(VoiceCreditsScroll.AtEnd(52395f, 2160f));
    }
}
