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

    [Fact]
    public void Silent_conversation_does_not_hold_back_later_sounds_until_hide()
    {
        var mute = new VoiceAudioMute();
        int played = 0;
        Assert.True(mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk" }, () => played++, () => true, 10f));
        mute.ResolveFirstPage(recordingPlayed: false, nowSeconds: 10.2f);
        Assert.Equal(1, played);

        // Mid-conversation sound in a silent conversation must not be held back.
        Assert.False(mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk_02" }, () => played++, () => true, 11f));

        // After the box hides, holding back resumes for the next conversation.
        mute.ClearHeldBack();
        Assert.True(mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk_03" }, () => played++, () => true, 12f));
    }

    [Fact]
    public void Stale_or_inactive_held_sounds_are_not_replayed()
    {
        var mute = new VoiceAudioMute();
        int stalePlayed = 0, deadPlayed = 0, freshPlayed = 0;
        mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk" }, () => stalePlayed++, () => true, 1f);
        mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk_02" }, () => deadPlayed++, () => false, 4.5f);
        mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk_03" }, () => freshPlayed++, () => true, 4.5f);

        mute.ResolveFirstPage(recordingPlayed: false, nowSeconds: 5f);
        Assert.Equal(0, stalePlayed);
        Assert.Equal(0, deadPlayed);
        Assert.Equal(1, freshPlayed);
    }

    [Fact]
    public void Held_sound_is_dropped_when_no_page_follows()
    {
        var mute = new VoiceAudioMute();
        int older = 0, newer = 0;
        mute.ShouldHoldBack("Conversation Control", new[] { "plaque_open" }, () => older++, () => true, 1f);
        mute.ShouldHoldBack("Conversation Control", new[] { "Sly_talk" }, () => newer++, () => true, 3f);

        mute.DropExpired(3.9f);
        Assert.Equal(2, mute.HeldBackCount);
        mute.DropExpired(4f);
        Assert.Equal(1, mute.HeldBackCount);

        // A dialogue that opens in time still gives its sound back.
        mute.ResolveFirstPage(recordingPlayed: false, nowSeconds: 4.1f);
        Assert.Equal(0, older);
        Assert.Equal(1, newer);
        Assert.Equal(0, mute.HeldBackCount);
    }

    sealed class FakeSource
    {
        public string Clip = "Sly_talk";
        public bool Muted;
        public bool Playing;
        public bool Loop;
        public int PlayCalls;
    }

    [Fact]
    public void Tracked_sources_only_unmute_what_we_muted_and_only_restart_loops_we_interrupted()
    {
        var tracked = new VoiceTrackedSources<FakeSource>();
        var alreadyMuted = new FakeSource { Muted = true, Playing = false, Loop = true };
        var playingLoop = new FakeSource { Muted = false, Playing = true, Loop = true };
        var stoppedLoop = new FakeSource { Muted = false, Playing = false, Loop = true };
        var heldLoop = new FakeSource { Muted = false, Playing = false, Loop = true };
        var sharedAllowed = new FakeSource { Clip = "dream_enter", Muted = false, Playing = true, Loop = false };

        tracked.Track(alreadyMuted);
        tracked.Track(playingLoop);
        tracked.Track(stoppedLoop);
        tracked.Track(heldLoop, heldByUs: true);
        tracked.Track(sharedAllowed);

        tracked.MuteAll(_ => true, s => VoiceAudioMute.IsMutedClip(s.Clip), s => s.Muted, s => s.Playing, (s, m) => s.Muted = m);
        Assert.True(alreadyMuted.Muted);
        Assert.True(playingLoop.Muted);
        Assert.True(stoppedLoop.Muted);
        Assert.False(sharedAllowed.Muted);

        // Simulate playingLoop stopping while muted.
        playingLoop.Playing = false;

        tracked.RestoreAll(_ => true, s => s.Loop, s => s.Playing, (s, m) => s.Muted = m, s => { s.Playing = true; s.PlayCalls++; });
        Assert.True(alreadyMuted.Muted);
        Assert.Equal(0, alreadyMuted.PlayCalls);
        Assert.False(playingLoop.Muted);
        Assert.Equal(1, playingLoop.PlayCalls);
        Assert.False(stoppedLoop.Muted);
        Assert.Equal(0, stoppedLoop.PlayCalls);
        Assert.Equal(1, heldLoop.PlayCalls);
    }
}
