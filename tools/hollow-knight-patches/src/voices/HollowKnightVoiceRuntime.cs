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
        readonly VoiceTrackedSources<AudioSource> _trackedSources = new VoiceTrackedSources<AudioSource>();
        readonly HashSet<string> _skippedFsmEdits = new HashSet<string>(StringComparer.Ordinal);

        PlayMakerFSM _dialogueFsm;
        bool _dialogueFsmPatched;
        readonly List<SetBoolValue> _useStopResets = new List<SetBoolValue>();
        readonly VoiceReadingFsm _reading = new VoiceReadingFsm();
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
        public void EnsureDialogueFsm(MonoBehaviour box, bool pageShown = true)
        {
            if (box == null) return;
            PlayMakerFSM fsm = FSMUtility.LocateFSM(box.gameObject, DialogueFsmName);
            if (fsm == null)
            {
                // A box that only starts may be another kind of box.
                if (pageShown) _skippedFsmEdits.Add(DialogueFsmName + "/" + EndConversationState);
                return;
            }
            if (ReferenceEquals(fsm, _dialogueFsm) || fsm.Fsm == null || !fsm.Fsm.Initialized) return;
            _dialogueFsm = fsm;
            _dialogueFsmPatched = false;
            _reading.Patch(fsm, fsm.FsmVariables.FindFsmBool(UseStopVariable), _skippedFsmEdits);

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
            if (!_useStopResets.Contains(target)) _useStopResets.Add(target);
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

        public bool HandleOneShot(AudioPlayerOneShot action, Action<System.Collections.IEnumerator> startCoroutine)
        {
            if (_replayingHeldBack || action == null || action.Fsm == null) return false;
            string[] clips = ExtractClipNames(action.audioClips);
            GameObject owner = action.Fsm.GameObject;
            float delay = action.delay != null && !action.delay.IsNone ? action.delay.Value : 0f;
            string stateName = action.State != null ? action.State.Name : null;
            bool held = _mute.ShouldHoldBack(action.Fsm.Name, clips, () =>
            {
                if (delay > 0f && startCoroutine != null)
                    startCoroutine(ReplayDelayed(owner, delay, () => ReplayWithZeroDelay(action.delay, action.OnEnter)));
                else
                    ReplayNow(action.OnEnter);
            }, () => owner != null && owner.activeInHierarchy, Time.unscaledTime, stateName);
            if (held) action.Finish();
            return held;
        }

        public bool HandleOneShotSingle(AudioPlayerOneShotSingle action, Action<System.Collections.IEnumerator> startCoroutine)
        {
            if (_replayingHeldBack || action == null || action.Fsm == null) return false;
            var clip = action.audioClip != null ? action.audioClip.Value as AudioClip : null;
            string[] clips = clip != null ? new[] { clip.name } : new string[0];
            GameObject owner = action.Fsm.GameObject;
            float delay = action.delay != null && !action.delay.IsNone ? action.delay.Value : 0f;
            string stateName = action.State != null ? action.State.Name : null;
            bool held = _mute.ShouldHoldBack(action.Fsm.Name, clips, () =>
            {
                if (delay > 0f && startCoroutine != null)
                    startCoroutine(ReplayDelayed(owner, delay, () => ReplayWithZeroDelay(action.delay, action.OnEnter)));
                else
                    ReplayNow(action.OnEnter);
            }, () => owner != null && owner.activeInHierarchy, Time.unscaledTime, stateName);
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
            string[] clips = clip != null ? new[] { clip.name } : new string[0];
            GameObject fsmOwner = action.Fsm.GameObject;
            string stateName = action.State != null ? action.State.Name : null;
            bool held = _mute.ShouldHoldBack(action.Fsm.Name, clips, () => ReplayNow(action.OnEnter),
                () => fsmOwner != null && fsmOwner.activeInHierarchy, Time.unscaledTime, stateName);
            if (source != null && clip != null && VoiceAudioMute.IsMutedClip(clip.name))
                TrackSource(source, held);
            if (held) action.Finish();
            return held;
        }

        void ReplayNow(Action onEnter)
        {
            _replayingHeldBack = true;
            try { onEnter(); }
            finally { _replayingHeldBack = false; }
        }

        void ReplayWithZeroDelay(FsmFloat delayVar, Action onEnter)
        {
            float saved = delayVar != null ? delayVar.Value : 0f;
            if (delayVar != null) delayVar.Value = 0f;
            try { ReplayNow(onEnter); }
            finally { if (delayVar != null) delayVar.Value = saved; }
        }

        static System.Collections.IEnumerator ReplayDelayed(GameObject owner, float delay, Action replay)
        {
            yield return new WaitForSeconds(delay);
            if (owner != null && owner.activeInHierarchy) replay();
        }

        /// <summary>Open interface for row 21 (shop, relic, Mask Maker, Fluke Hermit).</summary>
        public void TrackSource(AudioSource source, bool heldByUs = false, bool alwaysMute = false)
        {
            _trackedSources.Track(source, heldByUs, alwaysMute);
        }

        /// <summary>Row 19: once on the first page with a recording, find active muted-clip sources started by the game.</summary>
        public void ScanActiveMutedSources()
        {
            AudioSource[] all = UnityEngine.Object.FindObjectsOfType<AudioSource>();
            if (all == null) return;
            for (int i = 0; i < all.Length; i++)
            {
                AudioSource src = all[i];
                if (src != null && src.isPlaying && src.clip != null && VoiceAudioMute.IsMutedClip(src.clip.name))
                    _trackedSources.Track(src, false);
            }
        }

        public void MuteTrackedSources()
        {
            _trackedSources.MuteAll(
                src => src != null,
                src => src.clip != null && VoiceAudioMute.IsMutedClip(src.clip.name),
                src => src.mute,
                src => src.isPlaying,
                (src, m) => src.mute = m);
        }

        public void UnmuteTrackedSources()
        {
            _trackedSources.RestoreAll(
                src => src != null,
                src => src.loop && src.gameObject.activeInHierarchy,
                src => src.isPlaying,
                (src, m) => src.mute = m,
                src => src.Play());
        }

        /// <summary>The dialogue box belongs to the game's camera object and stays, with our changes to it.</summary>
        public void ResetScene()
        {
            _mute.ClearHeldBack();
            UnmuteTrackedSources();
            _trackedSources.Clear();
        }

        /// <summary>Leaves the game as it is without voices, also in the middle of a conversation.</summary>
        public void Undo()
        {
            ResetScene();
            _reading.Undo();
            foreach (SetBoolValue reset in _useStopResets) reset.Enabled = true;
            _useStopResets.Clear();
            _dialogueFsm = null;
            _dialogueFsmPatched = false;
        }

        internal static FsmState FindState(PlayMakerFSM fsm, string name)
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
