#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using TeamCherry.Localization;
using TMProOld;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Unity-side dialogue FSM patching, TMP page inspection, and original-audio muting (V3, V7, V8).
    /// </summary>
    internal sealed class HollowKnightVoiceRuntime
    {
        const string DialogueFsmName = "Dialogue Page Control";
        const string EndConversationState = "End Conversation";
        const string UseStopVariable = "Use Stop";

        readonly VoiceAudioMute _mute = new VoiceAudioMute();
        readonly Dictionary<string, AudioSource> _trackedSources = new Dictionary<string, AudioSource>(StringComparer.Ordinal);
        readonly HashSet<string> _skippedFsmEdits = new HashSet<string>(StringComparer.Ordinal);

        PlayMakerFSM _dialogueFsm;
        bool _dialogueFsmPatched;
        bool _replayingHeldBack;

        public VoiceAudioMute Mute { get { return _mute; } }

        public string SkippedFsmSummary
        {
            get
            {
                if (_skippedFsmEdits.Count == 0) return "none";
                var list = new List<string>(_skippedFsmEdits);
                list.Sort(StringComparer.Ordinal);
                return string.Join(",", list.ToArray());
            }
        }

        public static bool IsEnglish()
        {
            return Language.CurrentLanguage() == LanguageCode.EN;
        }

        public static bool HasDreamNail()
        {
            PlayerData pd = PlayerData.instance;
            return pd != null && pd.hasDreamNail;
        }

        /// <summary>
        /// Reads the raw conversation text and the string index of the first character on the
        /// displayed TMP page so page mapping follows the original &lt;page&gt; breaks even when
        /// the box wraps text onto extra visual pages.
        /// </summary>
        public static bool TryReadPageText(MonoBehaviour box, int shownPageOneBased, out string rawText, out int firstCharStringIndex)
        {
            rawText = null;
            firstCharStringIndex = -1;
            if (box == null || shownPageOneBased < 1) return false;
            var tmp = box.GetComponent<TextMeshPro>();
            if (tmp == null) return false;
            rawText = tmp.text;
            TMP_TextInfo info = tmp.textInfo;
            if (info == null || info.pageInfo == null || shownPageOneBased > info.pageCount ||
                shownPageOneBased > info.pageInfo.Length)
                return false;
            int charIdx = info.pageInfo[shownPageOneBased - 1].firstCharacterIndex;
            if (info.characterInfo != null && charIdx >= 0 && charIdx < info.characterInfo.Length)
                firstCharStringIndex = info.characterInfo[charIdx].index;
            return true;
        }

        /// <summary>
        /// Patches Text|"Dialogue Page Control"|"End Conversation" by state and action type
        /// so Use Stop is not reset before BeforeHideText reads it (V3 row 2, V20).
        /// </summary>
        public void EnsureDialogueFsm(MonoBehaviour box)
        {
            if (box == null) return;
            PlayMakerFSM fsm = FSMUtility.LocateFSM(box.gameObject, DialogueFsmName);
            if (fsm == null)
            {
                _skippedFsmEdits.Add(DialogueFsmName + "/" + EndConversationState);
                return;
            }
            if (ReferenceEquals(fsm, _dialogueFsm)) return;
            _dialogueFsm = fsm;
            _dialogueFsmPatched = false;

            FsmState state = FindState(fsm, EndConversationState);
            if (state == null || state.Actions == null)
            {
                _skippedFsmEdits.Add(DialogueFsmName + "/" + EndConversationState);
                return;
            }

            SetBoolValue target = null;
            for (int i = 0; i < state.Actions.Length; i++)
            {
                var setBool = state.Actions[i] as SetBoolValue;
                if (setBool != null && setBool.boolVariable != null &&
                    string.Equals(setBool.boolVariable.Name, UseStopVariable, StringComparison.Ordinal))
                {
                    target = setBool;
                    break;
                }
            }

            if (target == null)
            {
                _skippedFsmEdits.Add(DialogueFsmName + "/" + EndConversationState);
                return;
            }

            target.Enabled = false;
            _dialogueFsmPatched = true;
            _skippedFsmEdits.Remove(DialogueFsmName + "/" + EndConversationState);
        }

        /// <summary>
        /// Reads and resets Use Stop on the patched Dialogue Page Control FSM.
        /// Returns true when HideText should stop the voice; false in the middle of a two-part conversation.
        /// </summary>
        public bool ShouldStopOnHide(MonoBehaviour box)
        {
            if (!_dialogueFsmPatched || _dialogueFsm == null) return true;
            FsmBool useStop = _dialogueFsm.FsmVariables.FindFsmBool(UseStopVariable);
            if (useStop == null) return true;
            bool shouldStop = VoiceDialogue.ShouldStopOnHide(useStop.Value);
            useStop.Value = true;
            return shouldStop;
        }

        // ── V7: original character sounds ──────────────────────────────────

        public bool HandleOneShot(AudioPlayerOneShot action)
        {
            if (_replayingHeldBack || action == null || action.Fsm == null) return false;
            string[] clips = ExtractClipNames(action.audioClips);
            bool held = _mute.ShouldHoldBack(action.Fsm.Name, clips, () =>
            {
                _replayingHeldBack = true;
                try { action.OnEnter(); }
                finally { _replayingHeldBack = false; }
            });
            if (held) action.Finish();
            return held;
        }

        public bool HandleOneShotSingle(AudioPlayerOneShotSingle action)
        {
            if (_replayingHeldBack || action == null || action.Fsm == null) return false;
            var clip = action.audioClip != null ? action.audioClip.Value as AudioClip : null;
            string[] clips = clip != null ? new[] { clip.name } : new string[0];
            bool held = _mute.ShouldHoldBack(action.Fsm.Name, clips, () =>
            {
                _replayingHeldBack = true;
                try { action.OnEnter(); }
                finally { _replayingHeldBack = false; }
            });
            if (held) action.Finish();
            return held;
        }

        public bool HandlePlaySimple(AudioPlaySimple action)
        {
            if (_replayingHeldBack || action == null || action.Fsm == null) return false;
            GameObject owner = action.Fsm.GetOwnerDefaultTarget(action.gameObject);
            AudioSource source = owner != null ? owner.GetComponent<AudioSource>() : null;
            AudioClip clip = action.oneShotClip != null ? action.oneShotClip.Value as AudioClip : null;
            if (clip == null && source != null) clip = source.clip;
            if (source != null && clip != null && VoiceAudioMute.IsMutedClip(clip.name))
                TrackSource(clip.name, source);
            string[] clips = clip != null ? new[] { clip.name } : new string[0];
            bool held = _mute.ShouldHoldBack(action.Fsm.Name, clips, () =>
            {
                _replayingHeldBack = true;
                try { action.OnEnter(); }
                finally { _replayingHeldBack = false; }
            });
            if (held) action.Finish();
            return held;
        }

        /// <summary>Open interface for row 21 (shop, relic, Fluke Hermit) in the next part.</summary>
        public void TrackSource(string clipName, AudioSource source)
        {
            if (!string.IsNullOrEmpty(clipName) && source != null)
                _trackedSources[clipName] = source;
        }

        public void MuteTrackedSources()
        {
            PruneTrackedSources();
            foreach (KeyValuePair<string, AudioSource> pair in _trackedSources)
            {
                AudioSource src = pair.Value;
                if (src != null && src.clip != null && VoiceAudioMute.IsMutedClip(src.clip.name))
                    src.mute = true;
            }
        }

        public void UnmuteTrackedSources()
        {
            PruneTrackedSources();
            foreach (KeyValuePair<string, AudioSource> pair in _trackedSources)
            {
                AudioSource src = pair.Value;
                if (src == null) continue;
                src.mute = false;
                if (src.loop && !src.isPlaying && src.gameObject.activeInHierarchy)
                    src.Play();
            }
        }

        public void ResetScene()
        {
            _mute.ClearHeldBack();
            UnmuteTrackedSources();
            _trackedSources.Clear();
            _dialogueFsm = null;
            _dialogueFsmPatched = false;
        }

        void PruneTrackedSources()
        {
            List<string> dead = null;
            foreach (KeyValuePair<string, AudioSource> pair in _trackedSources)
            {
                if (pair.Value == null)
                {
                    if (dead == null) dead = new List<string>();
                    dead.Add(pair.Key);
                }
            }
            if (dead == null) return;
            for (int i = 0; i < dead.Count; i++) _trackedSources.Remove(dead[i]);
        }

        static FsmState FindState(PlayMakerFSM fsm, string name)
        {
            FsmState[] states = fsm.FsmStates;
            if (states == null) return null;
            for (int i = 0; i < states.Length; i++)
            {
                if (states[i] != null && string.Equals(states[i].Name, name, StringComparison.Ordinal))
                    return states[i];
            }
            return null;
        }

        static string[] ExtractClipNames(AudioClip[] clips)
        {
            if (clips == null || clips.Length == 0) return new string[0];
            var list = new List<string>(clips.Length);
            for (int i = 0; i < clips.Length; i++)
            {
                if (clips[i] != null && !string.IsNullOrEmpty(clips[i].name))
                    list.Add(clips[i].name);
            }
            return list.ToArray();
        }
    }
}
#endif
