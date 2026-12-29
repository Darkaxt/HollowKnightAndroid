#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Applies optional per-scene PlayMaker FSM edits for V5 (rows 12 to 15) and V7 (row 21).
    /// Each edit locates its object, FSM, state, and action by name and type; any mismatch
    /// skips that edit alone and records the reason for `voice state` (V18, V20).
    /// </summary>
    internal sealed class VoiceScenePatcher
    {
        sealed class DelegateAction : FsmStateAction
        {
            readonly Action _run;
            public DelegateAction(Action run) { _run = run; }
            public override void OnEnter()
            {
                try { if (_run != null) _run(); }
                catch (Exception e) { Debug.LogError("[HK voices] scene action: " + e); }
                Finish();
            }
        }

        readonly VoiceScenes _scenes;
        readonly HollowKnightVoiceRuntime _runtime;
        readonly Action<IEnumerator> _startCoroutine;
        readonly HashSet<int> _patchedFsms = new HashSet<int>();
        readonly List<string> _skipped = new List<string>();
        readonly List<string> _active = new List<string>();

        public VoiceScenePatcher(
            VoiceScenes scenes,
            HollowKnightVoiceRuntime runtime,
            Action<IEnumerator> startCoroutine)
        {
            _scenes = scenes;
            _runtime = runtime;
            _startCoroutine = startCoroutine;
        }

        public string SkippedSummary
        {
            get { return _skipped.Count == 0 ? "none" : string.Join(",", _skipped.ToArray()); }
        }

        public string ActiveSummary
        {
            get { return _active.Count == 0 ? "none" : string.Join(",", _active.ToArray()); }
        }

        public void OnSceneLoaded(string sceneName)
        {
            _patchedFsms.Clear();
            _skipped.Clear();
            _active.Clear();
            if (string.IsNullOrEmpty(sceneName)) return;

            PatchElderbug();
            PatchKingsoul();
            PatchDreamerPlaque();
            PatchFountainPlaque();
            PatchIselda();
            PatchMaskMaker();
            PatchFlukeHermit();
        }

        void PatchElderbug()
        {
            PlayMakerFSM fsm = FindFsm("Elderbug", "Conversation Control");
            if (fsm == null) return;
            FsmState i1 = FindState(fsm, "Intro 1");
            FsmState i2 = FindState(fsm, "Intro 2");
            FsmState i3 = FindState(fsm, "Intro 3");
            if (i1 == null || i2 == null || i3 == null)
            {
                RecordSkip("Elderbug/Conversation Control:missing-intro-state");
                return;
            }
            PrependAction(i1, new DelegateAction(() => _scenes.SetElderbugAltIntro(false)));
            PrependAction(i2, new DelegateAction(() => _scenes.SetElderbugAltIntro(true)));
            PrependAction(i3, new DelegateAction(() => _scenes.SetElderbugAltIntro(true)));
            _active.Add("Elderbug");
        }

        void PatchKingsoul()
        {
            PlayMakerFSM fsm = FindFsm("Shiny Item RoyalCharm", "Shiny Control");
            if (fsm == null) return;
            FsmState state = FindState(fsm, "King Msg");
            if (state == null || state.Actions == null)
            {
                RecordSkip("Shiny Item RoyalCharm/Shiny Control/King Msg:missing-state");
                return;
            }
            for (int i = 0; i < state.Actions.Length; i++)
            {
                var call = state.Actions[i] as CallMethodProper;
                if (call != null && call.parameters != null && call.parameters.Length > 0 &&
                    string.Equals(call.parameters[0].stringValue, VoiceScenes.KingsoulOriginalKey, StringComparison.Ordinal))
                {
                    call.parameters[0].stringValue = VoiceScenes.KingsoulUniqueKey;
                    _active.Add("Kingsoul");
                    return;
                }
            }
            RecordSkip("Shiny Item RoyalCharm/Shiny Control/King Msg:missing-call-action");
        }

        void PatchDreamerPlaque()
        {
            PlayMakerFSM fsm = FindFsm("Dreamer Plaque Inspect", "Conversation Control");
            if (fsm == null) return;
            FsmState fadeUp = FindState(fsm, "Fade Up");
            FsmState msgDown = FindState(fsm, "Msg Down");
            FsmState updateMap = FindState(fsm, "Update Map?");
            if (fadeUp == null || msgDown == null)
            {
                RecordSkip("Dreamer Plaque Inspect/Conversation Control:missing-state");
                return;
            }
            PrependAction(fadeUp, new DelegateAction(() =>
            {
                List<string> parts = VoiceScenes.ResolveDreamerPlaqueParts(HollowKnightVoices.Has);
                if (parts.Count > 0) HollowKnightVoices.Play(parts[0], VoiceEffect.Arena, 0f);
            }));
            PrependAction(msgDown, new DelegateAction(() => HollowKnightVoices.Stop()));
            if (updateMap != null)
            {
                AppendAction(updateMap, new DelegateAction(() =>
                    HollowKnightVoices.Play(VoiceScenes.DreamerPlaqueMap, VoiceEffect.Arena, 0f)));
            }
            _active.Add("DreamerPlaque");
        }

        void PatchFountainPlaque()
        {
            PlayMakerFSM fsm = FindFsm("Fountain Inspect", "Conversation Control");
            if (fsm == null) return;
            FsmState stop = FindState(fsm, "Stop");
            FsmState fadeDown = FindState(fsm, "Fade Down");
            FsmState updateMap = FindState(fsm, "Update Map?");
            if (stop == null || fadeDown == null)
            {
                RecordSkip("Fountain Inspect/Conversation Control:missing-state");
                return;
            }
            PrependAction(stop, new DelegateAction(() =>
                HollowKnightVoices.Play(VoiceScenes.FountainPlaqueRecording, VoiceEffect.Cliffs, 0f)));
            PrependAction(fadeDown, new DelegateAction(() => HollowKnightVoices.Stop()));
            if (updateMap != null)
            {
                AppendAction(updateMap, new DelegateAction(() =>
                    HollowKnightVoices.Play(VoiceScenes.BlackEggPromptRecording, VoiceEffect.Cliffs, 0f)));
            }
            _active.Add("FountainPlaque");
        }

        void PatchIselda()
        {
            PlayMakerFSM convo = FindFsm("Iselda", "Conversation Control");
            if (convo != null)
            {
                FsmState meet = FindState(convo, "Meet");
                SetPlayerDataBool setMet = FindSetPlayerDataBool(meet, "metIselda");
                if (setMet == null)
                {
                    RecordSkip("Iselda/Conversation Control/Meet:missing-metIselda-action");
                }
                else if (HollowKnightVoices.Has(VoiceShops.IseldaMeetRecording))
                {
                    setMet.Enabled = false;
                }
            }

            PlayMakerFSM shop = FindFsm("Iselda", "Shop Anim");
            if (shop == null) return;
            FsmState start = FindState(shop, "Shop Start");
            AudioPlayerOneShotSingle greeting = FindFirstAction<AudioPlayerOneShotSingle>(start);
            if (greeting == null)
            {
                RecordSkip("Iselda/Shop Anim/Shop Start:missing-audio-action");
                return;
            }
            float defaultVol = greeting.volume != null && !greeting.volume.IsNone ? greeting.volume.Value : 1f;
            PrependAction(start, new DelegateAction(() =>
            {
                PlayerData pd = PlayerData.instance;
                bool met = pd != null && pd.metIselda;
                bool enable;
                float vol;
                bool scheduleSet;
                VoiceShops.ResolveIseldaGreeting(
                    met, HollowKnightVoices.Has(VoiceShops.IseldaMeetRecording), defaultVol,
                    out enable, out vol, out scheduleSet);
                if (greeting.volume != null) greeting.volume.Value = vol;
                greeting.Enabled = enable;
                if (scheduleSet && _startCoroutine != null)
                    _startCoroutine(SetMetIseldaDelayed());
            }));
            _active.Add("Iselda");
        }

        static IEnumerator SetMetIseldaDelayed()
        {
            yield return new WaitForSeconds(VoiceShops.IseldaFirstMeetDelaySeconds);
            PlayerData pd = PlayerData.instance;
            if (pd != null) pd.metIselda = true;
        }

        void PatchMaskMaker()
        {
            PlayMakerFSM fsm = FindFsm("Maskmaker NPC", "Conversation Control");
            if (fsm == null) return;
            FsmState maskChoice = FindState(fsm, "Mask Choice");
            FsmState playAudio = FindState(fsm, "Play Audio");
            if (maskChoice == null || playAudio == null)
            {
                RecordSkip("Maskmaker NPC/Conversation Control:missing-state");
                return;
            }
            string[] reroute = { "Mask1", "Mask 2", "Mask 3", "Mask 4" };
            for (int i = 0; i < reroute.Length; i++)
            {
                FsmState s = FindState(fsm, reroute[i]);
                if (s != null) ChangeTransition(s, "CONVO_FINISH", "Play Audio");
            }
            PrependAction(maskChoice, new DelegateAction(() =>
            {
                Transform loop = fsm.transform.Find("Voice Loop");
                AudioSource src = loop != null ? loop.GetComponent<AudioSource>() : null;
                if (src != null) _runtime.TrackSource(src, false);
            }));
            PrependAction(playAudio, new DelegateAction(() =>
            {
                Transform loop = fsm.transform.Find("Voice Loop");
                AudioSource src = loop != null ? loop.GetComponent<AudioSource>() : null;
                if (src == null) return;
                src.volume = 1f;
                src.pitch = 1f;
                if (!src.isPlaying) src.Play();
            }));
            _active.Add("MaskMaker");
        }

        void PatchFlukeHermit()
        {
            PlayMakerFSM fsm = FindFsm("Fluke Hermit", "Conversation Control");
            if (fsm == null) return;
            FsmState boxUp = FindState(fsm, "Box Up");
            if (boxUp == null)
            {
                RecordSkip("Fluke Hermit/Conversation Control/Box Up:missing-state");
                return;
            }
            PrependAction(boxUp, new DelegateAction(() =>
            {
                AudioSource src = fsm.gameObject.GetComponent<AudioSource>();
                if (src != null) _runtime.TrackSource(src, false);
            }));
            _active.Add("FlukeHermit");
        }

        PlayMakerFSM FindFsm(string objectName, string fsmName)
        {
            GameObject go = GameObject.Find(objectName);
            if (go == null) return null;
            PlayMakerFSM fsm = FSMUtility.LocateFSM(go, fsmName);
            if (fsm == null)
            {
                RecordSkip(objectName + "/" + fsmName + ":missing-fsm");
                return null;
            }
            if (!_patchedFsms.Add(fsm.GetInstanceID())) return null;
            return fsm;
        }

        void RecordSkip(string entry)
        {
            if (!_skipped.Contains(entry)) _skipped.Add(entry);
        }

        static FsmState FindState(PlayMakerFSM fsm, string name)
        {
            FsmState[] states = fsm.FsmStates;
            if (states == null) return null;
            for (int i = 0; i < states.Length; i++)
                if (states[i] != null && string.Equals(states[i].Name, name, StringComparison.Ordinal))
                    return states[i];
            return null;
        }

        static T FindFirstAction<T>(FsmState state) where T : class
        {
            if (state == null || state.Actions == null) return null;
            for (int i = 0; i < state.Actions.Length; i++)
            {
                T match = state.Actions[i] as T;
                if (match != null) return match;
            }
            return null;
        }

        static SetPlayerDataBool FindSetPlayerDataBool(FsmState state, string boolName)
        {
            if (state == null || state.Actions == null) return null;
            for (int i = 0; i < state.Actions.Length; i++)
            {
                var action = state.Actions[i] as SetPlayerDataBool;
                if (action != null && action.boolName != null &&
                    string.Equals(action.boolName.Value, boolName, StringComparison.Ordinal))
                    return action;
            }
            return null;
        }

        static void ChangeTransition(FsmState state, string eventName, string toState)
        {
            FsmTransition[] transitions = state.Transitions;
            if (transitions == null) return;
            for (int i = 0; i < transitions.Length; i++)
            {
                if (transitions[i] != null && string.Equals(transitions[i].EventName, eventName, StringComparison.Ordinal))
                {
                    transitions[i].ToState = toState;
                    return;
                }
            }
        }

        static void PrependAction(FsmState state, FsmStateAction action)
        {
            FsmStateAction[] old = state.Actions ?? new FsmStateAction[0];
            var next = new FsmStateAction[old.Length + 1];
            next[0] = action;
            Array.Copy(old, 0, next, 1, old.Length);
            state.Actions = next;
        }

        static void AppendAction(FsmState state, FsmStateAction action)
        {
            FsmStateAction[] old = state.Actions ?? new FsmStateAction[0];
            var next = new FsmStateAction[old.Length + 1];
            Array.Copy(old, 0, next, 0, old.Length);
            next[old.Length] = action;
            state.Actions = next;
        }
    }
}
#endif
