#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Applies optional per-scene PlayMaker FSM edits for V5 (rows 12, 14, 15), V7 (row 21) and V14 (row 48).
    /// Only inspects scenes listed in VoiceSceneTargetTracker, retries late-activating objects
    /// roughly twice a second, patches only active initialized FSMs, and reports any target
    /// that never appeared or did not match (V18, V20).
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
        readonly VoiceSceneTargetTracker _tracker = new VoiceSceneTargetTracker();

        public VoiceScenePatcher(VoiceScenes scenes, HollowKnightVoiceRuntime runtime)
        {
            _scenes = scenes;
            _runtime = runtime;
        }

        public bool HasPending { get { return _tracker.HasPending; } }
        public string ActiveSummary { get { return _tracker.ActiveSummary; } }
        public string SkippedSummary { get { return _tracker.SkippedSummary; } }

        public void OnSceneLoaded(string sceneName)
        {
            _tracker.EnterScene(sceneName, Time.unscaledTime);
            _tracker.TryPatchPending(Time.unscaledTime, TryPatchTarget, true);
        }

        public void Poll()
        {
            if (!_tracker.HasPending) return;
            _tracker.TryPatchPending(Time.unscaledTime, TryPatchTarget, false);
        }

        KeyValuePair<VoiceScenePatchOutcome, string> TryPatchTarget(string target)
        {
            switch (target)
            {
                case "Elderbug": return PatchElderbug();
                case "DreamerPlaque": return PatchDreamerPlaque();
                case "FountainPlaque": return PatchFountainPlaque();
                case "Iselda": return PatchIselda();
                case "MaskMaker": return PatchMaskMaker();
                case "FlukeHermit": return PatchFlukeHermit();
                case "Grub": return PatchGrub();
                default: return Result(VoiceScenePatchOutcome.Skipped, target + ":unknown");
            }
        }

        KeyValuePair<VoiceScenePatchOutcome, string> PatchElderbug()
        {
            PlayMakerFSM fsm;
            VoiceScenePatchOutcome lookup = TryFindReadyFsm("Elderbug", "Conversation Control", out fsm);
            if (lookup != VoiceScenePatchOutcome.Patched)
                return Result(lookup, "Elderbug/Conversation Control:missing-fsm");
            FsmState i1 = FindState(fsm, "Intro 1");
            FsmState i2 = FindState(fsm, "Intro 2");
            FsmState i3 = FindState(fsm, "Intro 3");
            if (i1 == null || i2 == null || i3 == null)
                return Result(VoiceScenePatchOutcome.Skipped, "Elderbug/Conversation Control:missing-intro-state");
            PrependAction(i1, new DelegateAction(() => _scenes.SetElderbugAltIntro(false)));
            PrependAction(i2, new DelegateAction(() => _scenes.SetElderbugAltIntro(true)));
            PrependAction(i3, new DelegateAction(() => _scenes.SetElderbugAltIntro(true)));
            return Result(VoiceScenePatchOutcome.Patched, null);
        }

        KeyValuePair<VoiceScenePatchOutcome, string> PatchDreamerPlaque()
        {
            PlayMakerFSM fsm;
            VoiceScenePatchOutcome lookup = TryFindReadyFsm("Dreamer Plaque Inspect", "Conversation Control", out fsm);
            if (lookup != VoiceScenePatchOutcome.Patched)
                return Result(lookup, "Dreamer Plaque Inspect/Conversation Control:missing-fsm");
            FsmState fadeUp = FindState(fsm, "Fade Up");
            FsmState msgDown = FindState(fsm, "Msg Down");
            FsmState updateMap = FindState(fsm, "Update Map?");
            if (fadeUp == null || msgDown == null)
                return Result(VoiceScenePatchOutcome.Skipped, "Dreamer Plaque Inspect/Conversation Control:missing-state");
            PrependAction(fadeUp, new DelegateAction(() =>
            {
                List<string> parts = VoiceScenes.ResolveDreamerPlaqueParts(HollowKnightVoices.Has);
                PlaqueShown(HollowKnightVoices.PlayParts(parts, VoiceEffect.Arena));
            }));
            PrependAction(msgDown, new DelegateAction(PlaqueClosed));
            if (updateMap != null)
            {
                AppendAction(updateMap, new DelegateAction(() =>
                    HollowKnightVoices.Play(VoiceScenes.DreamerPlaqueMap, VoiceEffect.Arena, 0f)));
            }
            return Result(VoiceScenePatchOutcome.Patched, null);
        }

        // A plaque has no dialogue page to decide about the sounds held back for it.
        void PlaqueShown(bool voiced)
        {
            _runtime.Mute.ResolveFirstPage(voiced, Time.unscaledTime);
        }

        void PlaqueClosed()
        {
            HollowKnightVoices.Stop();
            _runtime.Mute.ClearHeldBack();
        }

        KeyValuePair<VoiceScenePatchOutcome, string> PatchFountainPlaque()
        {
            PlayMakerFSM fsm;
            VoiceScenePatchOutcome lookup = TryFindReadyFsm("Fountain Inspect", "Conversation Control", out fsm);
            if (lookup != VoiceScenePatchOutcome.Patched)
                return Result(lookup, "Fountain Inspect/Conversation Control:missing-fsm");
            FsmState stop = FindState(fsm, "Stop");
            FsmState fadeDown = FindState(fsm, "Fade Down");
            FsmState updateMap = FindState(fsm, "Update Map?");
            if (stop == null || fadeDown == null)
                return Result(VoiceScenePatchOutcome.Skipped, "Fountain Inspect/Conversation Control:missing-state");
            PrependAction(stop, new DelegateAction(() =>
                PlaqueShown(HollowKnightVoices.Play(VoiceScenes.FountainPlaqueRecording, VoiceEffect.Cliffs, 0f))));
            PrependAction(fadeDown, new DelegateAction(PlaqueClosed));
            if (updateMap != null)
            {
                AppendAction(updateMap, new DelegateAction(() =>
                    HollowKnightVoices.Play(VoiceScenes.BlackEggPromptRecording, VoiceEffect.Cliffs, 0f)));
            }
            return Result(VoiceScenePatchOutcome.Patched, null);
        }

        KeyValuePair<VoiceScenePatchOutcome, string> PatchIselda()
        {
            PlayMakerFSM convo;
            VoiceScenePatchOutcome convoLookup = TryFindReadyFsm("Iselda", "Conversation Control", out convo);
            if (convoLookup == VoiceScenePatchOutcome.NotReady)
                return Result(VoiceScenePatchOutcome.NotReady, null);
            PlayMakerFSM shop;
            VoiceScenePatchOutcome shopLookup = TryFindReadyFsm("Iselda", "Shop Anim", out shop);
            if (shopLookup == VoiceScenePatchOutcome.NotReady)
                return Result(VoiceScenePatchOutcome.NotReady, null);
            if (convo == null || shop == null)
                return Result(VoiceScenePatchOutcome.Skipped, "Iselda:missing-fsm");

            FsmState meet = FindState(convo, "Meet");
            FsmState start = FindState(shop, "Shop Start");
            AudioPlayerOneShotSingle greeting = FindFirstAction<AudioPlayerOneShotSingle>(start);
            if (meet == null || start == null || greeting == null)
                return Result(VoiceScenePatchOutcome.Skipped, "Iselda/Shop Anim/Shop Start:missing-audio-action");

            // Never touch PlayerData.metIselda; only note that Meet just ran.
            PrependAction(meet, new DelegateAction(() => _scenes.MarkIseldaFirstMeeting()));

            FsmFloat originalVolume = greeting.volume;
            float defaultVol = originalVolume != null && !originalVolume.IsNone ? originalVolume.Value : 1f;
            PrependAction(start, new DelegateAction(() =>
            {
                bool firstMeeting = _scenes.ConsumeIseldaFirstMeeting();
                bool enable;
                float vol;
                bool useOriginal;
                VoiceShops.ResolveIseldaGreeting(
                    firstMeeting, HollowKnightVoices.Has(VoiceShops.IseldaMeetRecording), defaultVol,
                    out enable, out vol, out useOriginal);
                // Replace the FsmFloat rather than mutating a possibly shared FSM variable.
                greeting.volume = useOriginal ? originalVolume : new FsmFloat { Value = vol };
                greeting.Enabled = enable;
            }));
            return Result(VoiceScenePatchOutcome.Patched, null);
        }

        KeyValuePair<VoiceScenePatchOutcome, string> PatchMaskMaker()
        {
            PlayMakerFSM fsm;
            VoiceScenePatchOutcome lookup = TryFindReadyFsm("Maskmaker NPC", "Conversation Control", out fsm);
            if (lookup != VoiceScenePatchOutcome.Patched)
                return Result(lookup, "Maskmaker NPC/Conversation Control:missing-fsm");
            FsmState maskChoice = FindState(fsm, "Mask Choice");
            if (maskChoice == null)
                return Result(VoiceScenePatchOutcome.Skipped, "Maskmaker NPC/Conversation Control/Mask Choice:missing-state");
            PrependAction(maskChoice, new DelegateAction(() =>
            {
                Transform loop = fsm.transform.Find("Voice Loop");
                AudioSource src = loop != null ? loop.GetComponent<AudioSource>() : null;
                if (src != null) _runtime.TrackSource(src, false, true);
            }));
            return Result(VoiceScenePatchOutcome.Patched, null);
        }

        KeyValuePair<VoiceScenePatchOutcome, string> PatchFlukeHermit()
        {
            PlayMakerFSM fsm;
            VoiceScenePatchOutcome lookup = TryFindReadyFsm("Fluke Hermit", "Conversation Control", out fsm);
            if (lookup != VoiceScenePatchOutcome.Patched)
                return Result(lookup, "Fluke Hermit/Conversation Control:missing-fsm");
            FsmState boxUp = FindState(fsm, "Box Up");
            if (boxUp == null)
                return Result(VoiceScenePatchOutcome.Skipped, "Fluke Hermit/Conversation Control/Box Up:missing-state");
            PrependAction(boxUp, new DelegateAction(() =>
            {
                AudioSource src = fsm.gameObject.GetComponent<AudioSource>();
                if (src != null) _runtime.TrackSource(src, false, false);
            }));
            return Result(VoiceScenePatchOutcome.Patched, null);
        }

        KeyValuePair<VoiceScenePatchOutcome, string> PatchGrub()
        {
            const string grub = "Grub Bottle/Bottle Physical/Dream Dialogue", fsmName = "npc_dream_dialogue";
            PlayMakerFSM fsm;
            VoiceScenePatchOutcome lookup = TryFindReadyFsm(grub, fsmName, out fsm);
            if (lookup != VoiceScenePatchOutcome.Patched)
                return Result(lookup, "Grub/" + fsmName + ":missing-fsm");
            FsmState hit = FindState(fsm, "Take Control");
            FsmString conversation = fsm.FsmVariables.FindFsmString("Convo Name");
            FsmString sheet = fsm.FsmVariables.FindFsmString("Sheet Name");
            if (hit == null || conversation == null || sheet == null)
                return Result(VoiceScenePatchOutcome.Skipped, "Grub/" + fsmName + "/Take Control:missing");
            string itsConversation = conversation.Value, itsSheet = sheet.Value;
            PrependAction(hit, new DelegateAction(() =>
            {
                // Asked at every hit: the voices may have been switched off since the last one.
                string key = !HollowKnightVoices.TellsStory(VoiceGrub.FirstRecording) ? null :
                    VoiceGrub.Next(id => VoiceSaveDataHost.Store.Get(id), (id, told) => VoiceSaveDataHost.Store.Set(id, told));
                conversation.Value = key ?? itsConversation;
                sheet.Value = key != null ? VoiceStory.Sheet : itsSheet;
                if (key == VoiceGrub.LastKey) VoiceAchievements.Award(VoiceGrub.Achievement);
            }));
            return Result(VoiceScenePatchOutcome.Patched, null);
        }

        VoiceScenePatchOutcome TryFindReadyFsm(string objectName, string fsmName, out PlayMakerFSM fsm)
        {
            fsm = null;
            GameObject go = GameObject.Find(objectName);
            if (go == null || !go.activeInHierarchy) return VoiceScenePatchOutcome.NotReady;
            fsm = FSMUtility.LocateFSM(go, fsmName);
            if (fsm == null) return VoiceScenePatchOutcome.Skipped;
            if (!fsm.enabled || fsm.Fsm == null || !fsm.Fsm.Initialized)
            {
                fsm = null;
                return VoiceScenePatchOutcome.NotReady;
            }
            return VoiceScenePatchOutcome.Patched;
        }

        static KeyValuePair<VoiceScenePatchOutcome, string> Result(VoiceScenePatchOutcome outcome, string reason)
        {
            return new KeyValuePair<VoiceScenePatchOutcome, string>(outcome, reason);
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

        static void PrependAction(FsmState state, FsmStateAction action)
        {
            action.Init(state);
            FsmStateAction[] old = state.Actions ?? new FsmStateAction[0];
            var next = new FsmStateAction[old.Length + 1];
            next[0] = action;
            Array.Copy(old, 0, next, 1, old.Length);
            state.Actions = next;
        }

        static void AppendAction(FsmState state, FsmStateAction action)
        {
            action.Init(state);
            FsmStateAction[] old = state.Actions ?? new FsmStateAction[0];
            var next = new FsmStateAction[old.Length + 1];
            Array.Copy(old, 0, next, 0, old.Length);
            next[old.Length] = action;
            state.Actions = next;
        }
    }
}
#endif
