using System;
using System.Collections.Generic;

namespace DualSouls.Voices
{
    public enum VoiceScenePatchOutcome
    {
        NotReady,
        Patched,
        Skipped,
    }

    /// <summary>
    /// Pure logic for V5 scene voices (rows 10 to 16): opening poem timing and skip/hold state,
    /// Elderbug's alternative intro, Kingsoul clashing key, Dreamer and Fountain plaques,
    /// Iselda first-meeting flag, and automatic Grimm/Abyss climb lines.
    ///
    /// Keys and timings come from Hallownest Vocalized's SpecialAudio and DreamNailDialogue
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public sealed class VoiceScenes
    {
        public const string OpeningSceneName = "Opening_Sequence";
        public const string OpeningPoemRecording = "RANDOM_POEM_STUFF_0";
        public const float OpeningPoemDelaySeconds = 1.164f;
        /// <summary>
        /// How long the opening waits, after the poem's moment, for a poem that has not started.
        /// Counted on a VoiceClock: a pause is not waiting.
        /// </summary>
        public const float OpeningPoemWaitSeconds = 2f;

        public const string ElderbugIntroKey = "ELDERBUG_INTRO_MAIN";
        public const string ElderbugIntroAltKey = "ELDERBUG_INTRO_MAIN_ALT";

        public const string KingsoulOriginalKey = "KING_FINAL_WORDS";
        public const string KingsoulUniqueKey = "KING_SOUL_PICKUP_KING_FINAL_WORDS";
        public const string KingsoulPickupSheet = "Minor NPC";
        public const string KingsoulQueenScene = "Room_Queen";

        public const string DreamerPlaquePrefix = "DREAMERS_INSPECT_RG";
        public const string DreamerPlaqueFirst = "DREAMERS_INSPECT_RG1";
        public const string DreamerPlaqueMap = "DREAMERS_INSPECT_RG6";

        public const string FountainPlaqueRecording = "RUINS_FOUNTAIN";
        public const string BlackEggPromptRecording = "PROMPT_MAP_BLACKEGG";

        bool _openingPending;
        bool _openingPlaying;
        bool _openingHeard;
        float _openingDeadline;
        bool _openingSkipped;
        int _openingGeneration;
        bool _elderbugAltIntro;
        bool _iseldaFirstMeeting;
        bool _kingsoulPickupPending;

        public bool OpeningPending { get { return _openingPending; } }
        /// <summary>The poem's moment has come and the opening still waits for it: it may start or be heard.</summary>
        public bool OpeningPlaying { get { return _openingPlaying; } }
        public bool ElderbugAltIntro { get { return _elderbugAltIntro; } }

        /// <summary>
        /// Row 11: with Scroll Lock the opening cannot be skipped while the poem is due or heard.
        /// ShouldHoldChainSequence ends both, also for a poem that never starts.
        /// </summary>
        public bool IsOpeningScrollLocked(bool scrollLock)
        {
            return scrollLock && (_openingPending || _openingPlaying);
        }

        /// <summary>
        /// The game offers to skip now, but OnOpeningSkip would refuse it. The game's own notice that
        /// it is still loading stays: it promises nothing.
        /// </summary>
        public bool HidesSkipPrompt(bool scrollLock, bool skipOffered)
        {
            return skipOffered && IsOpeningScrollLocked(scrollLock);
        }

        public int OnOpeningBegin(string sceneName)
        {
            if (!string.Equals(sceneName, OpeningSceneName, StringComparison.Ordinal))
            {
                CancelOpening();
                return 0;
            }
            _openingGeneration++;
            _openingPending = true;
            _openingPlaying = false;
            _openingHeard = false;
            _openingSkipped = false;
            return _openingGeneration;
        }

        public bool OnOpeningDelayElapsed(int generation, string sceneName, float nowSeconds)
        {
            if (generation != _openingGeneration || !_openingPending || _openingSkipped ||
                !string.Equals(sceneName, OpeningSceneName, StringComparison.Ordinal))
            {
                return false;
            }
            _openingPending = false;
            _openingPlaying = true;
            _openingDeadline = nowSeconds + OpeningPoemWaitSeconds;
            return true;
        }

        public bool OnOpeningSkip(bool scrollLock, Action stopVoice)
        {
            if (IsOpeningScrollLocked(scrollLock)) return true;
            CancelOpening();
            if (stopVoice != null) stopVoice();
            return false;
        }

        /// <summary>
        /// poemHeard: the poem has started and not ended, also while it is paused. A poem that is
        /// still being read does not count: its load may be waiting for the opening to go on.
        /// </summary>
        public bool ShouldHoldChainSequence(bool poemHeard, float nowSeconds)
        {
            if (_openingSkipped)
            {
                CancelOpening();
                return false;
            }
            if (_openingPending) return true;
            if (_openingPlaying)
            {
                if (poemHeard)
                {
                    _openingHeard = true;
                    return true;
                }
                if (!_openingHeard && nowSeconds < _openingDeadline) return true;
                _openingPlaying = false;
            }
            return false;
        }

        /// <summary>The poem of this opening ended or was replaced. A newer opening is left alone.</summary>
        public void CancelOpening(int generation)
        {
            if (generation == _openingGeneration) CancelOpening();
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
            _iseldaFirstMeeting = false;
            _kingsoulPickupPending = false;
        }

        /// <summary>Row 12: records whether Elderbug's Intro Main follows Intro 2 or Intro 3.</summary>
        public void SetElderbugAltIntro(bool useAlt)
        {
            _elderbugAltIntro = useAlt;
        }

        /// <summary>Row 21: marks that Iselda's Meet state just ran, without touching PlayerData.</summary>
        public void MarkIseldaFirstMeeting()
        {
            _iseldaFirstMeeting = true;
        }

        public bool ConsumeIseldaFirstMeeting()
        {
            bool was = _iseldaFirstMeeting;
            _iseldaFirstMeeting = false;
            return was;
        }

        /// <summary>
        /// Row 13: KING_FINAL_WORDS is used both by the White Palace lore tablet (sheet "Lore Tablets"
        /// in White_Palace_09) and by Shiny Item RoyalCharm (sheet "Minor NPC" in White_Palace_09 and
        /// Room_Queen). Capturing the sheet in Language.Get distinguishes them with no FSM edit.
        /// </summary>
        public void OnLanguageGet(string key, string sheetTitle)
        {
            if (string.Equals(key, KingsoulOriginalKey, StringComparison.Ordinal))
                _kingsoulPickupPending = string.Equals(sheetTitle, KingsoulPickupSheet, StringComparison.Ordinal);
        }

        /// <summary>
        /// Resolves row 12 (Elderbug alt intro), row 13 (Kingsoul pickup vs White Palace tablet) and row 48.
        /// </summary>
        public string ResolveConversationKey(string conversation, string sceneName = null)
        {
            if (_elderbugAltIntro && string.Equals(conversation, ElderbugIntroKey, StringComparison.Ordinal))
                return ElderbugIntroAltKey;
            if (string.Equals(conversation, KingsoulOriginalKey, StringComparison.Ordinal))
            {
                bool pickup = _kingsoulPickupPending ||
                    string.Equals(sceneName, KingsoulQueenScene, StringComparison.Ordinal);
                _kingsoulPickupPending = false;
                return pickup ? KingsoulUniqueKey : KingsoulOriginalKey;
            }
            return VoiceGrub.ConversationFor(conversation);
        }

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
    }

    /// <summary>
    /// Tracks which per-scene FSM targets belong to the active scene, retries targets that
    /// activate after scene load (~twice a second), and reports any that never appeared or failed.
    /// </summary>
    public sealed class VoiceSceneTargetTracker
    {
        public const float PollIntervalSeconds = 0.5f;

        static readonly Dictionary<string, string[]> SceneTargets = new Dictionary<string, string[]>(StringComparer.Ordinal)
        {
            { "Town", new[] { "Elderbug" } },
            { "Room_mapper", new[] { "Iselda" } },
            { "Room_Mask_Maker", new[] { "MaskMaker" } },
            { "RestingGrounds_04", new[] { "DreamerPlaque" } },
            { "Ruins1_27", new[] { "FountainPlaque" } },
            { "Room_GG_Shortcut", new[] { "FlukeHermit" } },
            { VoiceGrub.SceneName, new[] { "Grub" } },
        };

        readonly List<string> _pending = new List<string>();
        readonly List<string> _active = new List<string>();
        readonly List<string> _skipped = new List<string>();
        float _nextPollSeconds;

        public bool HasPending { get { return _pending.Count > 0; } }

        public string ActiveSummary
        {
            get { return _active.Count == 0 ? "none" : string.Join(",", _active.ToArray()); }
        }

        public string SkippedSummary
        {
            get
            {
                if (_skipped.Count == 0 && _pending.Count == 0) return "none";
                var all = new List<string>(_skipped.Count + _pending.Count);
                all.AddRange(_skipped);
                for (int i = 0; i < _pending.Count; i++)
                    all.Add(_pending[i] + ":not-found");
                return string.Join(",", all.ToArray());
            }
        }

        public void EnterScene(string sceneName, float nowSeconds)
        {
            _pending.Clear();
            _active.Clear();
            _skipped.Clear();
            _nextPollSeconds = nowSeconds;
            string[] targets;
            if (!string.IsNullOrEmpty(sceneName) && SceneTargets.TryGetValue(sceneName, out targets))
                _pending.AddRange(targets);
        }

        public void TryPatchPending(
            float nowSeconds,
            Func<string, KeyValuePair<VoiceScenePatchOutcome, string>> tryPatch,
            bool force = false)
        {
            if (_pending.Count == 0 || tryPatch == null) return;
            if (!force && nowSeconds < _nextPollSeconds) return;
            _nextPollSeconds = nowSeconds + PollIntervalSeconds;

            for (int i = _pending.Count - 1; i >= 0; i--)
            {
                string target = _pending[i];
                KeyValuePair<VoiceScenePatchOutcome, string> result = tryPatch(target);
                if (result.Key == VoiceScenePatchOutcome.Patched)
                {
                    _active.Add(target);
                    _pending.RemoveAt(i);
                }
                else if (result.Key == VoiceScenePatchOutcome.Skipped)
                {
                    _skipped.Add(string.IsNullOrEmpty(result.Value) ? target + ":skipped" : result.Value);
                    _pending.RemoveAt(i);
                }
            }
        }
    }
}
