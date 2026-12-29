using DualSouls.Voices;
using Xunit;

public class VoiceAudioMuteTests
{
    [Fact]
    public void Held_back_sound_is_discarded_when_recording_plays()
    {
        var mute = new VoiceAudioMute();
        int played = 0;
        Assert.True(mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk" }, () => played++));
        Assert.Equal(1, mute.HeldBackCount);

        mute.ResolveFirstPage(recordingPlayed: true);
        Assert.Equal(0, played);
        Assert.Equal(0, mute.HeldBackCount);
    }

    [Fact]
    public void Held_back_sound_plays_when_first_page_has_no_recording()
    {
        var mute = new VoiceAudioMute();
        int played = 0;
        Assert.True(mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk_02" }, () => played++));

        mute.ResolveFirstPage(recordingPlayed: false);
        Assert.Equal(1, played);
        Assert.Equal(0, mute.HeldBackCount);
    }

    [Fact]
    public void Included_clips_and_unrelated_fsms_are_not_held_back()
    {
        var mute = new VoiceAudioMute();
        int played = 0;
        Assert.False(mute.ShouldHoldBack("Conversation Control", new[] { "dream_enter" }, () => played++));
        Assert.False(mute.ShouldHoldBack("Other FSM", new[] { "unrelated_sfx" }, () => played++));
        Assert.True(mute.ShouldHoldBack("Other FSM", new[] { "Salubra_Laugh_Loop" }, () => played++));
        Assert.Equal(1, mute.HeldBackCount);
        Assert.Equal(40, VoiceAudioMute.MutedClipCount);
    }
}
