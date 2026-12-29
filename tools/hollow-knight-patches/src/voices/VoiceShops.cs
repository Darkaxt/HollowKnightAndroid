using System;

namespace DualSouls.Voices
{
    /// <summary>
    /// Pure rules for V7 row 21 special audio cases: Iselda's shop greeting,
    /// Lemm/Sly shop greetings, relic talks, Mask Maker's voice loop, and Fluke Hermit.
    ///
    /// Rules come from Hallownest Vocalized's MuteOriginalAudio
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public static class VoiceShops
    {
        public const float IseldaGreetingVolume = 0.4f;
        public const float IseldaFirstMeetDelaySeconds = 2f;
        public const string IseldaMeetRecording = "ISELDA_MEET_0";

        /// <summary>
        /// Returns true for shop/relic FSM states whose audio actions should be held back
        /// by VoiceAudioMute until the first dialogue page resolves, so they stay silent
        /// under a recording and replay when the recording is missing.
        /// </summary>
        public static bool IsHeldShopAudioState(string fsmName, string stateName)
        {
            if (string.IsNullOrEmpty(fsmName) || string.IsNullOrEmpty(stateName)) return false;
            if (string.Equals(fsmName, "Shop Region", StringComparison.Ordinal))
            {
                return string.Equals(stateName, "Lemm", StringComparison.Ordinal) ||
                    string.Equals(stateName, "Sly", StringComparison.Ordinal) ||
                    string.Equals(stateName, "Convo Relic", StringComparison.Ordinal);
            }
            if (string.Equals(fsmName, "Relic Discussions", StringComparison.Ordinal))
            {
                return string.Equals(stateName, "Convo", StringComparison.Ordinal);
            }
            return false;
        }

        /// <summary>
        /// Decides how Iselda's "Shop Start" greeting audio should behave.
        /// When her meeting recording is missing, the game's original greeting is left untouched.
        /// </summary>
        public static void ResolveIseldaGreeting(
            bool metIselda,
            bool hasMeetRecording,
            float defaultVolume,
            out bool enableGreeting,
            out float volume,
            out bool scheduleSetMetIselda)
        {
            if (!hasMeetRecording)
            {
                enableGreeting = true;
                volume = defaultVolume;
                scheduleSetMetIselda = false;
                return;
            }
            volume = IseldaGreetingVolume;
            if (!metIselda)
            {
                enableGreeting = false;
                scheduleSetMetIselda = true;
            }
            else
            {
                enableGreeting = true;
                scheduleSetMetIselda = false;
            }
        }
    }
}
