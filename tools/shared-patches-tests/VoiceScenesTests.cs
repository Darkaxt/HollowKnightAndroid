using System.Collections.Generic;
using DualSouls.Voices;
using Xunit;

namespace SharedPatches.Tests
{
    public sealed class VoiceScenesTests
    {
        sealed class FakeAudioSource
        {
            public bool Muted;
            public bool Playing;
            public bool Loop;
            public int PlayCalls;
        }

        const string Opening = VoiceScenes.OpeningSceneName;

        // An opening that began at 0 s and whose poem's moment came at 1.164 s.
        static VoiceScenes AtPoemMoment(out int gen)
        {
            var scenes = new VoiceScenes();
            gen = scenes.OnOpeningBegin(Opening);
            Assert.True(gen > 0);
            Assert.True(scenes.OpeningPending);
            Assert.True(scenes.ShouldHoldChainSequence(false, 0f));
            Assert.True(scenes.OnOpeningDelayElapsed(gen, Opening, 1.164f));
            Assert.False(scenes.OpeningPending);
            Assert.True(scenes.OpeningPlaying);
            return scenes;
        }

        [Fact]
        public void OpeningPoem_HoldsTheSequenceUntilItIsHeardToTheEnd()
        {
            int gen;
            VoiceScenes scenes = AtPoemMoment(out gen);
            Assert.True(scenes.ShouldHoldChainSequence(false, 1.2f));
            Assert.True(scenes.ShouldHoldChainSequence(true, 1.3f));
            Assert.True(scenes.ShouldHoldChainSequence(true, 29f));
            Assert.False(scenes.ShouldHoldChainSequence(false, 30f));
            Assert.False(scenes.OpeningPlaying);
        }

        [Fact]
        public void OpeningPoem_HeardForLessThanTheWait_ReleasesAtItsEnd()
        {
            int gen;
            VoiceScenes scenes = AtPoemMoment(out gen);
            Assert.True(scenes.ShouldHoldChainSequence(true, 1.2f));
            Assert.False(scenes.ShouldHoldChainSequence(false, 1.5f));
        }

        [Fact]
        public void OpeningPoem_ThatNeverStarts_ReleasesTheSequenceAfterTwoSeconds()
        {
            int gen;
            VoiceScenes scenes = AtPoemMoment(out gen);
            Assert.True(scenes.ShouldHoldChainSequence(false, 3.1f));
            Assert.False(scenes.ShouldHoldChainSequence(false, 3.2f));

            // A recording that arrives now may not start, nor hold the sequence again.
            Assert.False(scenes.OpeningPlaying);
            Assert.False(scenes.ShouldHoldChainSequence(true, 3.3f));
        }

        [Fact]
        public void OpeningPoem_SkipWhileHeard_StopsTheVoiceAndReleases()
        {
            int gen;
            VoiceScenes scenes = AtPoemMoment(out gen);
            Assert.True(scenes.ShouldHoldChainSequence(true, 2f));

            bool stopped = false;
            Assert.False(scenes.OnOpeningSkip(false, () => stopped = true));
            Assert.True(stopped);
            Assert.False(scenes.OpeningPlaying);
            Assert.False(scenes.ShouldHoldChainSequence(true, 2.1f));
        }

        [Fact]
        public void OpeningPoem_SkipBeforeItsMoment_NeverStartsIt()
        {
            var scenes = new VoiceScenes();
            int gen = scenes.OnOpeningBegin(Opening);

            bool stopped = false;
            Assert.False(scenes.OnOpeningSkip(false, () => stopped = true));
            Assert.True(stopped);
            Assert.False(scenes.OpeningPending);
            Assert.False(scenes.ShouldHoldChainSequence(false, 0.5f));
            Assert.False(scenes.OnOpeningDelayElapsed(gen, Opening, 1.164f));
            Assert.False(scenes.OpeningPlaying);
        }

        [Fact]
        public void OpeningPoem_ReplacedByAnotherLine_Releases()
        {
            // While it is heard.
            int gen;
            VoiceScenes scenes = AtPoemMoment(out gen);
            Assert.True(scenes.ShouldHoldChainSequence(true, 2f));
            scenes.CancelOpening(gen);
            Assert.False(scenes.ShouldHoldChainSequence(false, 2.1f));

            // Before its moment.
            gen = scenes.OnOpeningBegin(Opening);
            scenes.CancelOpening(gen);
            Assert.False(scenes.ShouldHoldChainSequence(false, 3f));
            Assert.False(scenes.OnOpeningDelayElapsed(gen, Opening, 4f));

            // The poem of an older opening does not take the newer one with it.
            int older = scenes.OnOpeningBegin(Opening);
            int newer = scenes.OnOpeningBegin(Opening);
            scenes.CancelOpening(older);
            Assert.True(scenes.OpeningPending);
            Assert.True(scenes.OnOpeningDelayElapsed(newer, Opening, 6f));
        }

        [Fact]
        public void OpeningPoem_AppPausedWhileHeard_KeepsTheSequenceHeld()
        {
            int gen;
            VoiceScenes scenes = AtPoemMoment(out gen);
            Assert.True(scenes.ShouldHoldChainSequence(true, 2f));
            // The clock went on for ten minutes; the paused poem still counts as heard.
            Assert.True(scenes.ShouldHoldChainSequence(true, 602f));
            Assert.False(scenes.ShouldHoldChainSequence(false, 630f));
        }

        [Fact]
        public void OpeningPoem_AppPausedBeforeItStarts_KeepsItsTwoSeconds()
        {
            var clock = new VoiceClock();
            var scenes = new VoiceScenes();
            int gen = scenes.OnOpeningBegin(Opening);
            Assert.True(scenes.OnOpeningDelayElapsed(gen, Opening, clock.Now));
            clock.Advance(0.5f, false);

            // The pause and the resume come between two frames; the next frame lasts as long as the pause.
            clock.Interrupted();
            clock.Interrupted();
            clock.Advance(600f, false);
            Assert.True(scenes.ShouldHoldChainSequence(false, clock.Now));

            // The game's own pause is seen every frame.
            clock.Advance(300f, true);
            Assert.True(scenes.ShouldHoldChainSequence(false, clock.Now));
            clock.Advance(1f, false);
            Assert.True(scenes.ShouldHoldChainSequence(true, clock.Now));

            // A load that is really stuck still runs into the limit.
            gen = scenes.OnOpeningBegin(Opening);
            Assert.True(scenes.OnOpeningDelayElapsed(gen, Opening, clock.Now));
            clock.Advance(2f, false);
            Assert.False(scenes.ShouldHoldChainSequence(false, clock.Now));
        }

        [Fact]
        public void OpeningPoem_SceneChangeOrNewerOpeningCancelsTheWaitingPoem()
        {
            var scenes = new VoiceScenes();
            Assert.Equal(0, scenes.OnOpeningBegin("Tutorial_01"));

            int left = scenes.OnOpeningBegin(Opening);
            Assert.False(scenes.OnOpeningDelayElapsed(left, "Tutorial_01", 1.164f));
            scenes.ResetScene();
            Assert.False(scenes.OnOpeningDelayElapsed(left, Opening, 1.164f));
            Assert.False(scenes.ShouldHoldChainSequence(true, 1.2f));

            int older = scenes.OnOpeningBegin(Opening);
            int newer = scenes.OnOpeningBegin(Opening);
            Assert.False(scenes.OnOpeningDelayElapsed(older, Opening, 3f));
            Assert.True(scenes.OnOpeningDelayElapsed(newer, Opening, 3f));
        }

        [Fact]
        public void OpeningPoem_ScrollLockKeepsItFromBeingSkippedWhileItIsDueOrHeard()
        {
            var scenes = new VoiceScenes();
            Assert.False(scenes.IsOpeningScrollLocked(true));
            int gen = scenes.OnOpeningBegin(Opening);
            bool stopped = false;
            Assert.True(scenes.OnOpeningSkip(true, () => stopped = true));
            Assert.True(scenes.OnOpeningDelayElapsed(gen, Opening, 1f));
            Assert.True(scenes.ShouldHoldChainSequence(true, 1.5f));
            Assert.True(scenes.OnOpeningSkip(true, () => stopped = true));
            Assert.False(stopped);

            // Heard to the end.
            Assert.False(scenes.ShouldHoldChainSequence(false, 30f));
            Assert.False(scenes.IsOpeningScrollLocked(true));

            // A poem that never starts holds the player for its two seconds only.
            gen = scenes.OnOpeningBegin(Opening);
            Assert.True(scenes.OnOpeningDelayElapsed(gen, Opening, 1f));
            Assert.False(scenes.ShouldHoldChainSequence(false, 3f));
            Assert.False(scenes.OnOpeningSkip(true, () => stopped = true));
            Assert.True(stopped);
        }

        [Fact]
        public void OpeningPoem_SkipPromptIsHiddenOnlyWhileTheSkipIsRefused()
        {
            var scenes = new VoiceScenes();
            Assert.False(scenes.HidesSkipPrompt(true, true));
            int gen = scenes.OnOpeningBegin(Opening);
            Assert.True(scenes.HidesSkipPrompt(true, true));
            Assert.False(scenes.HidesSkipPrompt(false, true));
            // Nothing to hide: the game is still loading, or offers no skip itself.
            Assert.False(scenes.HidesSkipPrompt(true, false));

            // Scroll Lock changed in the middle of the poem, both ways.
            Assert.True(scenes.OnOpeningDelayElapsed(gen, Opening, 1f));
            Assert.True(scenes.ShouldHoldChainSequence(true, 1.5f));
            Assert.True(scenes.HidesSkipPrompt(true, true));
            Assert.False(scenes.HidesSkipPrompt(false, true));
            Assert.True(scenes.HidesSkipPrompt(true, true));
            Assert.True(scenes.OnOpeningSkip(true, null));

            // Heard to the end: the rest of the opening is the game's.
            Assert.False(scenes.ShouldHoldChainSequence(false, 30f));
            Assert.False(scenes.HidesSkipPrompt(true, true));
            Assert.False(scenes.OnOpeningSkip(true, null));
        }

        [Fact]
        public void OpeningPoem_WithoutARecordingOrPastItsWait_ShowsTheSkipPrompt()
        {
            var scenes = new VoiceScenes();
            int gen = scenes.OnOpeningBegin(Opening);
            scenes.CancelOpening(gen);
            Assert.False(scenes.HidesSkipPrompt(true, true));

            gen = scenes.OnOpeningBegin(Opening);
            Assert.True(scenes.OnOpeningDelayElapsed(gen, Opening, 1f));
            Assert.True(scenes.ShouldHoldChainSequence(false, 2.5f));
            Assert.True(scenes.HidesSkipPrompt(true, true));
            Assert.False(scenes.ShouldHoldChainSequence(false, 3f));
            Assert.False(scenes.HidesSkipPrompt(true, true));
        }

        [Fact]
        public void Elderbug_ChoosesMainOrAltByPriorGreeting()
        {
            var scenes = new VoiceScenes();
            Assert.Equal("ELDERBUG_INTRO_MAIN", scenes.ResolveConversationKey("ELDERBUG_INTRO_MAIN", "Town"));

            scenes.SetElderbugAltIntro(true);
            Assert.Equal("ELDERBUG_INTRO_MAIN_ALT", scenes.ResolveConversationKey("ELDERBUG_INTRO_MAIN", "Town"));
            Assert.Equal("OTHER_CONVO", scenes.ResolveConversationKey("OTHER_CONVO", "Town"));

            scenes.SetElderbugAltIntro(false);
            Assert.Equal("ELDERBUG_INTRO_MAIN", scenes.ResolveConversationKey("ELDERBUG_INTRO_MAIN", "Town"));

            scenes.SetElderbugAltIntro(true);
            scenes.ResetScene();
            Assert.Equal("ELDERBUG_INTRO_MAIN", scenes.ResolveConversationKey("ELDERBUG_INTRO_MAIN", "Town"));
        }

        [Fact]
        public void Kingsoul_DistinguishesTabletFromPickupInBothScenes()
        {
            var scenes = new VoiceScenes();

            // White_Palace_09 Lore Tablet uses sheet "Lore Tablets" -> KING_FINAL_WORDS.
            scenes.OnLanguageGet("KING_FINAL_WORDS", "Lore Tablets");
            Assert.Equal("KING_FINAL_WORDS", scenes.ResolveConversationKey("KING_FINAL_WORDS", "White_Palace_09"));

            // White_Palace_09 Shiny Item RoyalCharm uses sheet "Minor NPC" -> KING_SOUL_PICKUP_KING_FINAL_WORDS.
            scenes.OnLanguageGet("KING_FINAL_WORDS", "Minor NPC");
            Assert.Equal("KING_SOUL_PICKUP_KING_FINAL_WORDS", scenes.ResolveConversationKey("KING_FINAL_WORDS", "White_Palace_09"));

            // Room_Queen Shiny Item RoyalCharm -> KING_SOUL_PICKUP_KING_FINAL_WORDS.
            scenes.OnLanguageGet("KING_FINAL_WORDS", "Minor NPC");
            Assert.Equal("KING_SOUL_PICKUP_KING_FINAL_WORDS", scenes.ResolveConversationKey("KING_FINAL_WORDS", "Room_Queen"));

            // Room_Queen fallback even without prior Language.Get capture.
            Assert.Equal("KING_SOUL_PICKUP_KING_FINAL_WORDS", scenes.ResolveConversationKey("KING_FINAL_WORDS", "Room_Queen"));
        }

        [Fact]
        public void DreamerPlaque_PlaysOnlyPresentPartsAndSkipsSilentOnes()
        {
            var present = new HashSet<string> { "DREAMERS_INSPECT_RG1" };
            List<string> parts = VoiceScenes.ResolveDreamerPlaqueParts(present.Contains);
            Assert.Single(parts);
            Assert.Equal("DREAMERS_INSPECT_RG1", parts[0]);

            // All parts of the plaque, in order; the map prompt (6) is a line of its own.
            present = new HashSet<string>
            {
                "DREAMERS_INSPECT_RG6", "DREAMERS_INSPECT_RG5", "DREAMERS_INSPECT_RG2", "DREAMERS_INSPECT_RG1",
            };
            Assert.Equal(new[] { "DREAMERS_INSPECT_RG1", "DREAMERS_INSPECT_RG2", "DREAMERS_INSPECT_RG5" },
                VoiceScenes.ResolveDreamerPlaqueParts(present.Contains));
        }

        [Fact]
        public void AutomaticLines_ResolveGrimmAndAbyssWithEffects()
        {
            string rec;
            VoiceEffect effect;
            Assert.True(VoiceScenes.TryResolveAutomaticLine("GRIMM_REMINDER_1", out rec, out effect));
            Assert.Equal("GRIMM_REMINDER_1_0", rec);
            Assert.Equal(VoiceEffect.Dream, effect);

            Assert.True(VoiceScenes.TryResolveAutomaticLine("KING_ABYSS_01", out rec, out effect));
            Assert.Equal("KING_ABYSS_01_0", rec);
            Assert.Equal(VoiceEffect.Cave, effect);

            Assert.False(VoiceScenes.TryResolveAutomaticLine("ELDERBUG_INTRO_MAIN", out rec, out effect));
        }

        [Fact]
        public void Row21_IseldaUsesOwnFlagFirstAndLaterVisitAndRestoresWithoutRecording()
        {
            var scenes = new VoiceScenes();
            bool enable;
            float vol;
            bool useOriginal;

            // First meeting: Meet sets our flag, Shop Start consumes it -> silent first time.
            scenes.MarkIseldaFirstMeeting();
            Assert.True(scenes.ConsumeIseldaFirstMeeting());
            Assert.False(scenes.ConsumeIseldaFirstMeeting());

            VoiceShops.ResolveIseldaGreeting(true, true, 1f, out enable, out vol, out useOriginal);
            Assert.False(enable);
            Assert.Equal(VoiceShops.IseldaGreetingVolume, vol);
            Assert.False(useOriginal);

            // Later visit: enabled at 0.4f.
            VoiceShops.ResolveIseldaGreeting(false, true, 1f, out enable, out vol, out useOriginal);
            Assert.True(enable);
            Assert.Equal(VoiceShops.IseldaGreetingVolume, vol);
            Assert.False(useOriginal);

            // Recording missing: enabled and original FsmFloat restored untouched.
            VoiceShops.ResolveIseldaGreeting(true, false, 0.85f, out enable, out vol, out useOriginal);
            Assert.True(enable);
            Assert.Equal(0.85f, vol);
            Assert.True(useOriginal);
        }

        [Fact]
        public void Row21_MaskMakerAlwaysMuteAndFlukeHermitClipOnMuteList()
        {
            Assert.True(VoiceAudioMute.IsMutedClip("junk_fluke_long_loop"));
            Assert.True(VoiceAudioMute.IsMutedClip("junk_fluke_long_loop_nervous"));

            var tracked = new VoiceTrackedSources<FakeAudioSource>();
            var voiceLoop = new FakeAudioSource { Playing = true, Loop = true };
            tracked.Track(voiceLoop, false, true);

            // Clip is NOT on MutedClips (isMutedClip returns false), yet alwaysMute still mutes it.
            tracked.MuteAll(_ => true, _ => false, s => s.Muted, s => s.Playing, (s, m) => s.Muted = m);
            Assert.True(voiceLoop.Muted);

            tracked.RestoreAll(_ => true, s => s.Loop, s => s.Playing, (s, m) => s.Muted = m, s => { s.Playing = true; s.PlayCalls++; });
            Assert.False(voiceLoop.Muted);
            Assert.Equal(0, voiceLoop.PlayCalls);
        }

        [Fact]
        public void Row21_ShopAndRelicAudioHeldUnderRecordingAndReplayedWhenMissing()
        {
            var mute = new VoiceAudioMute();
            bool replayed = false;
            Assert.True(mute.ShouldHoldBack("Shop Region", new[] { "Sly_shop_greet" }, () => replayed = true, () => true, 1f, "Sly"));
            mute.ResolveFirstPage(true, 1.1f);
            Assert.False(replayed);
            mute.ClearHeldBack();

            Assert.True(mute.ShouldHoldBack("Shop Region", new[] { "Lemm_shop_greet" }, () => replayed = true, () => true, 2f, "Lemm"));
            mute.ResolveFirstPage(false, 2.1f);
            Assert.True(replayed);
            mute.ClearHeldBack();

            replayed = false;
            Assert.True(mute.ShouldHoldBack("Relic Discussions", new[] { "Lemm_relic" }, () => replayed = true, () => true, 3f, "Convo"));
            mute.ResolveFirstPage(false, 3.1f);
            Assert.True(replayed);
        }

        [Fact]
        public void SceneTargetTracker_RetriesLateTargetAndReportsNeverAppeared()
        {
            var tracker = new VoiceSceneTargetTracker();

            // Non-target scene has no pending work.
            tracker.EnterScene("Crossroads_01", 0f);
            Assert.False(tracker.HasPending);
            Assert.Equal("none", tracker.SkippedSummary);

            // Late-activating target in Room_Mask_Maker.
            tracker.EnterScene("Room_Mask_Maker", 1f);
            Assert.True(tracker.HasPending);
            bool ready = false;
            int attempts = 0;
            tracker.TryPatchPending(1f, t =>
            {
                attempts++;
                return new KeyValuePair<VoiceScenePatchOutcome, string>(
                    ready ? VoiceScenePatchOutcome.Patched : VoiceScenePatchOutcome.NotReady, null);
            }, true);
            Assert.Equal(1, attempts);
            Assert.True(tracker.HasPending);

            // Too early before 0.5s interval -> no poll.
            tracker.TryPatchPending(1.2f, t => { attempts++; return new KeyValuePair<VoiceScenePatchOutcome, string>(VoiceScenePatchOutcome.Patched, null); });
            Assert.Equal(1, attempts);

            // After 0.5s interval -> patches and stops polling.
            ready = true;
            tracker.TryPatchPending(1.6f, t =>
            {
                attempts++;
                return new KeyValuePair<VoiceScenePatchOutcome, string>(VoiceScenePatchOutcome.Patched, null);
            });
            Assert.Equal(2, attempts);
            Assert.False(tracker.HasPending);
            Assert.Equal("MaskMaker", tracker.ActiveSummary);
            Assert.Equal("none", tracker.SkippedSummary);

            // Target that never appears is named in SkippedSummary.
            tracker.EnterScene("Town", 5f);
            tracker.TryPatchPending(5f, t => new KeyValuePair<VoiceScenePatchOutcome, string>(VoiceScenePatchOutcome.NotReady, null), true);
            Assert.Contains("Elderbug:not-found", tracker.SkippedSummary);
        }
    }
}
