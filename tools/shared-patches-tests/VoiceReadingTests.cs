using DualSouls.Voices;
using Xunit;

public class VoiceReadingTests
{
    const string Name = "ELDERBUG_INTRO_MAIN_0";

    static VoiceSettings Aids(bool scrollLock, bool autoScroll, VoiceScrollSpeed speed = VoiceScrollSpeed.Normal)
    {
        return new VoiceSettings(null) { ScrollLock = scrollLock, AutoScroll = autoScroll, AutoScrollSpeed = speed };
    }

    static VoiceReading Heard(bool heardBefore = false, float share = 1f, bool holding = false)
    {
        var reading = new VoiceReading();
        reading.PageShown(Name, heardBefore, share, holding);
        reading.LineStarted(Name);
        return reading;
    }

    [Theory]
    [InlineData(VoiceScrollSpeed.Instant, 0f)]
    [InlineData(VoiceScrollSpeed.Fast, 0.25f)]
    [InlineData(VoiceScrollSpeed.Normal, 0.6f)]
    [InlineData(VoiceScrollSpeed.Slow, 1f)]
    public void Auto_scroll_turns_silently_after_the_line_and_its_wait(VoiceScrollSpeed speed, float wait)
    {
        VoiceSettings settings = Aids(false, true, speed);
        VoiceReading reading = Heard();
        Assert.False(reading.Step(settings, true, 0.99f, true, 5f));

        reading.LineEnded(Name, true);
        if (wait > 0f) Assert.False(reading.Step(settings, false, 1f, true, wait - 0.01f));
        Assert.True(reading.Step(settings, false, 1f, true, 0.02f));
        Assert.True(reading.TakeSilentTurn());
        Assert.False(reading.TakeSilentTurn());
    }

    [Fact]
    public void Auto_scroll_stops_at_the_end_and_without_a_line_heard_to_its_end()
    {
        VoiceSettings settings = Aids(false, true, VoiceScrollSpeed.Instant);
        VoiceReading reading = Heard();
        reading.LineEnded(Name, true);
        Assert.False(reading.Step(settings, false, 1f, more: false, seconds: 5f));
        Assert.True(reading.Step(settings, false, 1f, more: true, seconds: 0f));

        // Replaced, or broken off.
        reading = Heard();
        reading.LineEnded(Name, false);
        Assert.False(reading.Step(settings, false, 1f, true, 5f));

        // Never started, and no recording at all.
        reading = new VoiceReading();
        reading.PageShown(Name, false, 1f, false);
        Assert.False(reading.Step(settings, false, 0f, true, 5f));
        reading.LineEnded(Name, false);
        Assert.False(reading.Step(settings, false, 0f, true, 5f));
        reading.PageShown(null, false, 1f, false);
        Assert.False(reading.Step(settings, false, 0f, true, 5f));

        // Switched off.
        reading = Heard();
        reading.LineEnded(Name, true);
        Assert.False(reading.Step(Aids(true, false), false, 1f, true, 5f));
    }

    [Fact]
    public void Scroll_lock_holds_a_page_heard_for_the_first_time_until_its_line_ends()
    {
        VoiceReading reading = Heard();
        Assert.True(reading.Locked(true, true));
        Assert.False(reading.Locked(false, true));
        Assert.True(reading.LineEnded(Name, true));
        Assert.False(reading.Locked(true, false));

        reading = Heard(heardBefore: true);
        Assert.False(reading.Locked(true, true));
        Assert.False(reading.LineEnded(Name, true));
    }

    [Fact]
    public void Scroll_lock_never_waits_for_a_line_that_is_not_heard()
    {
        // Still loading.
        var reading = new VoiceReading();
        reading.PageShown(Name, false, 1f, false);
        Assert.False(reading.Locked(true, false));
        // Another line is heard, not this one.
        reading.LineStarted("OTHER_0");
        Assert.False(reading.Locked(true, true));
        // Could not be read.
        Assert.False(reading.LineEnded(Name, false));
        Assert.False(reading.Locked(true, true));

        // Started, but long past its length.
        reading = Heard();
        Assert.False(reading.Locked(true, false));
        // Broken off: free, and not remembered as heard.
        Assert.False(reading.LineEnded(Name, false));
        Assert.False(reading.Locked(true, true));
    }

    [Fact]
    public void A_button_held_when_the_line_ends_turns_one_page()
    {
        VoiceSettings settings = Aids(true, false);
        VoiceReading reading = Heard();
        reading.Hold(true);
        Assert.False(reading.Step(settings, true, 0.5f, true, 0.1f));
        reading.LineEnded(Name, true);
        Assert.True(reading.Step(settings, false, 1f, true, 0.1f));
        // Pressed by the player, so with the sound.
        Assert.False(reading.TakeSilentTurn());
        Assert.False(reading.Step(settings, false, 1f, true, 0.1f));

        // The same hold brings the next page and does not turn it.
        reading.PageShown("ELDERBUG_INTRO_MAIN_1", false, 1f, holding: true);
        reading.LineStarted("ELDERBUG_INTRO_MAIN_1");
        reading.Hold(true);
        Assert.False(reading.Step(settings, true, 0.5f, true, 0.1f));
        reading.LineEnded("ELDERBUG_INTRO_MAIN_1", true);
        Assert.False(reading.Step(settings, false, 1f, true, 0.1f));
    }

    [Fact]
    public void A_button_let_go_and_held_again_turns_the_next_page_too()
    {
        VoiceSettings settings = Aids(true, false);
        VoiceReading reading = Heard(holding: true);
        reading.Hold(false);
        reading.Hold(true);
        Assert.False(reading.Step(settings, true, 0.5f, true, 0.1f));
        reading.LineEnded(Name, true);
        Assert.True(reading.Step(settings, false, 1f, true, 0.1f));

        // Let go before the end: the page waits for a press.
        reading = Heard();
        reading.Hold(true);
        Assert.False(reading.Step(settings, true, 0.5f, true, 0.1f));
        reading.Hold(false);
        reading.LineEnded(Name, true);
        Assert.False(reading.Step(settings, false, 1f, true, 0.1f));
    }

    [Fact]
    public void Text_on_two_box_pages_locks_only_the_last_and_turns_along_with_the_voice()
    {
        VoiceSettings settings = Aids(true, true, VoiceScrollSpeed.Instant);
        VoiceReading reading = Heard(share: 0.6f);
        Assert.False(reading.Locked(true, true));
        Assert.False(reading.Step(settings, true, 0.5f, true, 1f));
        Assert.True(reading.Step(settings, true, 0.6f, true, 0f));

        reading.PageContinued(1f, false);
        Assert.False(reading.TakeSilentTurn());
        Assert.True(reading.Locked(true, true));
        Assert.False(reading.Step(settings, true, 0.9f, true, 1f));
        Assert.True(reading.LineEnded(Name, true));
        Assert.True(reading.Step(settings, false, 1f, true, 0f));
    }

    [Fact]
    public void The_mark_is_hidden_while_locked_and_where_the_page_turns_by_itself()
    {
        VoiceReading reading = Heard();
        Assert.True(reading.ShowsMark(Aids(false, false), true, true));
        Assert.True(reading.ShowsMark(Aids(false, true), true, true));
        Assert.False(reading.ShowsMark(Aids(true, false), true, true));
        Assert.False(reading.ShowsMark(Aids(true, true), true, true));

        reading.LineEnded(Name, true);
        Assert.True(reading.ShowsMark(Aids(true, false), false, true));
        Assert.False(reading.ShowsMark(Aids(true, true), false, true));
        // The end of the conversation is left to the player.
        Assert.True(reading.ShowsMark(Aids(true, true), false, false));

        // Nothing turns a page without a line.
        reading.PageShown(null, false, 1f, false);
        Assert.True(reading.ShowsMark(Aids(true, true), false, true));
        reading = new VoiceReading();
        reading.PageShown(Name, false, 1f, false);
        reading.LineEnded(Name, false);
        Assert.True(reading.ShowsMark(Aids(true, true), false, true));
    }

    [Fact]
    public void A_conversation_lasts_through_its_middle_but_not_past_a_missing_second_part()
    {
        var reading = new VoiceReading();
        reading.PageShown(null, false, 1f, false);
        Assert.False(reading.InConversation(false));

        reading.PageShown(Name, false, 1f, false);
        Assert.True(reading.InConversation(true));
        reading.BoxHidden(closed: false);
        Assert.True(reading.InConversation(false));
        Assert.False(reading.InConversation(true));
        reading.PageShown("SECOND_0", false, 1f, false);
        Assert.True(reading.InConversation(true));
        reading.BoxHidden(closed: true);
        Assert.False(reading.InConversation(false));
    }
}
