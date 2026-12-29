using System;
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>
    /// Pure logic for V5 scene voices (rows 10 to 16): opening poem timing and skip/hold state,
    /// Elderbug's alternative intro, Kingsoul clashing key, Dreamer and Fountain plaques,
    /// and automatic Grimm/Abyss climb lines.
    ///
    /// Keys and timings come from Hallownest Vocalized's SpecialAudio and DreamNailDialogue
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public sealed class VoiceScenes
    {
        public const string OpeningSceneName = "Opening_Sequence";
        public const string OpeningPoemRecording = "RANDOM_POEM_STUFF_0";
        public const float OpeningPoemDelaySeconds = 1.164f;

        public const string ElderbugIntroKey = "ELDERBUG_INTRO_MAIN";
        public const string ElderbugIntroAltKey = "ELDERBUG_INTRO_MAIN_ALT";

        public const string KingsoulOriginalKey = "KING_FINAL_WORDS";
        public const string KingsoulUniqueKey = "KING_SOUL_PICKUP_KING_FINAL_WORDS";
        public const string KingsoulSheet = "Minor NPC";

        public const string DreamerPlaquePrefix = "DREAMERS_INSPECT_RG";
        public const string DreamerPlaqueFirst = "DREAMERS_INSPECT_RG1";
        public const string DreamerPlaqueMap = "DREAMERS_INSPECT_RG6";

        public const string FountainPlaqueRecording = "RUINS_FOUNTAIN";
        public const string BlackEggPromptRecording = "PROMPT_MAP_BLACKEGG";

        bool _openingPending;
        bool _openingPlaying;
        bool _openingSkipped;
        int _openingGeneration;
        bool _elderbugAltIntro;

        public bool OpeningPending { get { return _openingPending; } }
        public bool OpeningPlaying { get { return _openingPlaying; } }
        public bool ElderbugAltIntro { get { return _elderbugAltIntro; } }

        /// <summary>
        /// Single place for Scroll Lock on the opening poem (V5 row 11, V12).
        /// Scroll Lock is a later stage, so this is always false for now.
        /// </summary>
        public static bool IsOpeningScrollLocked()
        {
            return false;
        }

        /// <summary>
        /// Called when AnimatorSequence.Begin runs. Starts the 1.164 s opening poem window
        /// only in Opening_Sequence and never while startup intro skipping is active.
        /// Returns a generation token (> 0) when a delayed play should be scheduled, or 0 otherwise.
        /// </summary>
        public int OnOpeningBegin(string sceneName, bool skipIntroOnStartup)
        {
            if (skipIntroOnStartup || !string.Equals(sceneName, OpeningSceneName, StringComparison.Ordinal))
            {
                CancelOpening();
                return 0;
            }
            _openingGeneration++;
            _openingPending = true;
            _openingPlaying = false;
            _openingSkipped = false;
            return _openingGeneration;
        }

        /// <summary>
        /// Called when the 1.164 s opening delay elapses. Returns true if the poem should start now.
        /// </summary>
        public bool OnOpeningDelayElapsed(int generation, string sceneName, bool skipIntroOnStartup)
        {
            if (generation != _openingGeneration || !_openingPending || _openingSkipped ||
                skipIntroOnStartup || !string.Equals(sceneName, OpeningSceneName, StringComparison.Ordinal))
            {
                return false;
            }
            _openingPending = false;
            _openingPlaying = true;
            return true;
        }

        /// <summary>
        /// Called when AnimatorSequence.Skip runs. Returns true to block skipping (Scroll Lock),
        /// or false to allow the skip after cancelling/stopping the opening poem.
        /// </summary>
        public bool OnOpeningSkip(Action stopVoice)
        {
            if (IsOpeningScrollLocked()) return true;
            CancelOpening();
            if (stopVoice != null) stopVoice();
            return false;
        }

        /// <summary>
        /// Called from ChainSequence.Update. Returns true while the next cutscene must wait
        /// for the opening poem to finish.
        /// </summary>
        public bool ShouldHoldChainSequence(bool voiceStillPlaying, bool skipIntroOnStartup)
        {
            if (skipIntroOnStartup || _openingSkipped)
            {
                CancelOpening();
                return false;
            }
            if (_openingPending) return true;
            if (_openingPlaying)
            {
                if (voiceStillPlaying) return true;
                _openingPlaying = false;
            }
            return false;
        }

        public void CancelOpening()
        {
            _openingGeneration++;
            _openingPending = false;
            _openingPlaying = false;
            _openingSkipped = true;
        }

        public void ResetScene()
        {
            CancelOpening();
            _elderbugAltIntro = false;
        }

        /// <summary>Row 12: records whether Elderbug's Intro Main follows Intro 2 or Intro 3.</summary>
        public void SetElderbugAltIntro(bool useAlt)
        {
            _elderbugAltIntro = useAlt;
        }

        /// <summary>Row 12: swaps ELDERBUG_INTRO_MAIN to ELDERBUG_INTRO_MAIN_ALT when flagged.</summary>
        public string ResolveConversationKey(string conversation)
        {
            if (_elderbugAltIntro && string.Equals(conversation, ElderbugIntroKey, StringComparison.Ordinal))
                return ElderbugIntroAltKey;
            return conversation;
        }

        /// <summary>
        /// Row 14: returns only the Dreamers' plaque parts (RG1..RG5) that exist in the bundle,
        /// so missing parts (RG2..RG5) stay silent without blocking.
        /// </summary>
        public static List<string> ResolveDreamerPlaqueParts(Func<string, bool> hasRecording)
        {
            var result = new List<string>();
            if (hasRecording == null) return result;
            for (int i = 1; i <= 5; i++)
            {
                string name = DreamerPlaquePrefix + i;
                if (hasRecording(name)) result.Add(name);
            }
            return result;
        }

        /// <summary>
        /// Row 16: Grimm reminder and King's lines in the Abyss climb, spoken as they appear.
        /// </summary>
        public static bool TryResolveAutomaticLine(string key, out string recording, out VoiceEffect effect)
        {
            recording = null;
            effect = VoiceEffect.None;
            if (string.IsNullOrEmpty(key)) return false;
            if (key.StartsWith("KING_ABYSS_", StringComparison.Ordinal))
            {
                recording = key + "_0";
                effect = VoiceEffect.Cave;
                return true;
            }
            if (key.StartsWith("GRIMM_REMINDER", StringComparison.Ordinal))
            {
                recording = key + "_0";
                effect = VoiceEffect.Dream;
                return true;
            }
            return false;
        }

        /// <summary>
        /// Row 13: maps the disambiguated Kingsoul key back to the game's original text key.
        /// </summary>
        public static bool TryMapClashingTextKey(string key, string sheetTitle, out string originalKey)
        {
            originalKey = null;
            if (string.Equals(key, KingsoulUniqueKey, StringComparison.Ordinal) &&
                string.Equals(sheetTitle, KingsoulSheet, StringComparison.Ordinal))
            {
                originalKey = KingsoulOriginalKey;
                return true;
            }
            return false;
        }
    }
}
