using System.Collections.Generic;
using DualSouls.Voices;
using Xunit;

namespace SharedPatches.Tests
{
    public sealed class VoiceScenesTests
    {
        [Fact]
        public void OpeningPoem_HoldsChainSequenceUntilPoemEnds()
        {
            var scenes = new VoiceScenes();
            int gen = scenes.OnOpeningBegin("Opening_Sequence", false);
            Assert.True(gen > 0);
            Assert.True(scenes.ShouldHoldChainSequence(false, false));

            Assert.True(scenes.OnOpeningDelayElapsed(gen, "Opening_Sequence", false));
            Assert.True(scenes.ShouldHoldChainSequence(true, false));
            Assert.False(scenes.ShouldHoldChainSequence(false, false));
        }

        [Fact]
        public void OpeningPoem_SkipCancelsPendingAndStopsVoice()
        {
            var scenes = new VoiceScenes();
            int gen = scenes.OnOpeningBegin("Opening_Sequence", false);
            Assert.True(gen > 0);

            bool stopped = false;
            Assert.False(scenes.OnOpeningSkip(() => stopped = true));
            Assert.True(stopped);
            Assert.False(scenes.OnOpeningDelayElapsed(gen, "Opening_Sequence", false));
            Assert.False(scenes.ShouldHoldChainSequence(true, false));
        }

        [Fact]
        public void OpeningPoem_IntroSkipperLeavesNothingPlayingOrWaiting()
        {
            var scenes = new VoiceScenes();
            Assert.Equal(0, scenes.OnOpeningBegin("Opening_Sequence", true));
            Assert.False(scenes.ShouldHoldChainSequence(true, true));
            Assert.False(scenes.OpeningPending);
            Assert.False(scenes.OpeningPlaying);
        }

        [Fact]
        public void OpeningPoem_ScrollLockHookPointIsOffForNow()
        {
            Assert.False(VoiceScenes.IsOpeningScrollLocked());
        }

        [Fact]
        public void Elderbug_ChoosesMainOrAltByPriorGreeting()
        {
            var scenes = new VoiceScenes();
            Assert.Equal("ELDERBUG_INTRO_MAIN", scenes.ResolveConversationKey("ELDERBUG_INTRO_MAIN"));

            scenes.SetElderbugAltIntro(true);
            Assert.Equal("ELDERBUG_INTRO_MAIN_ALT", scenes.ResolveConversationKey("ELDERBUG_INTRO_MAIN"));
            Assert.Equal("OTHER_CONVO", scenes.ResolveConversationKey("OTHER_CONVO"));

            scenes.SetElderbugAltIntro(false);
            Assert.Equal("ELDERBUG_INTRO_MAIN", scenes.ResolveConversationKey("ELDERBUG_INTRO_MAIN"));

            scenes.SetElderbugAltIntro(true);
            scenes.ResetScene();
            Assert.Equal("ELDERBUG_INTRO_MAIN", scenes.ResolveConversationKey("ELDERBUG_INTRO_MAIN"));
        }

        [Fact]
        public void DreamerPlaque_PlaysOnlyPresentPartsAndSkipsSilentOnes()
        {
            var present = new HashSet<string> { "DREAMERS_INSPECT_RG1" };
            List<string> parts = VoiceScenes.ResolveDreamerPlaqueParts(present.Contains);
            Assert.Single(parts);
            Assert.Equal("DREAMERS_INSPECT_RG1", parts[0]);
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
        public void Kingsoul_MapsClashingKeyBackToOriginalTextKey()
        {
            string orig;
            Assert.True(VoiceScenes.TryMapClashingTextKey("KING_SOUL_PICKUP_KING_FINAL_WORDS", "Minor NPC", out orig));
            Assert.Equal("KING_FINAL_WORDS", orig);
            Assert.False(VoiceScenes.TryMapClashingTextKey("KING_SOUL_PICKUP_KING_FINAL_WORDS", "Other", out orig));
        }

        [Fact]
        public void Row21_IseldaGreetingSilentFirstTimeQuieterAfterAndUntouchedWithoutRecording()
        {
            bool enable;
            float vol;
            bool schedule;

            VoiceShops.ResolveIseldaGreeting(false, true, 1f, out enable, out vol, out schedule);
            Assert.False(enable);
            Assert.Equal(VoiceShops.IseldaGreetingVolume, vol);
            Assert.True(schedule);

            VoiceShops.ResolveIseldaGreeting(true, true, 1f, out enable, out vol, out schedule);
            Assert.True(enable);
            Assert.Equal(VoiceShops.IseldaGreetingVolume, vol);
            Assert.False(schedule);

            VoiceShops.ResolveIseldaGreeting(false, false, 0.9f, out enable, out vol, out schedule);
            Assert.True(enable);
            Assert.Equal(0.9f, vol);
            Assert.False(schedule);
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
    }
}
