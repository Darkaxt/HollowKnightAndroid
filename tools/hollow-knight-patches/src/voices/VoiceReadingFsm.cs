#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Puts VoiceReading into the dialogue box's "Dialogue Page Control". Actions are found by state
    /// and type; what does not fit is left as it is and named (V20). Undo gives everything back.
    /// </summary>
    internal sealed class VoiceReadingFsm
    {
        const string Next = "NEXT";

        // Last in its state, so that its answer about an event is the one that counts.
        sealed class WaitAction : FsmStateAction
        {
            readonly VoiceReadingFsm _owner;
            readonly Func<bool> _more;
            readonly Func<SendEventByName> _mark;
            bool _marked;

            public WaitAction(VoiceReadingFsm owner, Func<bool> more, Func<SendEventByName> mark)
            {
                _owner = owner;
                _more = more;
                _mark = mark;
            }

            public override void OnEnter() { _marked = false; }

            // Not in OnEnter: without the typewriter the page ends before we have heard of it.
            public override void OnUpdate()
            {
                // The player's own press may have turned the page in this very frame.
                if (Fsm.IsSwitchingState) return;
                bool more = _more();
                if (!_marked && (_owner._undone || HollowKnightVoices.ShowsPageMark(more)))
                {
                    _marked = true;
                    SendEventByName mark = _mark();
                    if (mark != null) mark.OnEnter();
                }
                if (!_owner._undone && HollowKnightVoices.TurnsPage(more)) Fsm.ProcessEvent(FsmEvent.GetFsmEvent(Next));
            }

            // True swallows the event.
            public override bool Event(FsmEvent fsmEvent)
            {
                return !_owner._undone && fsmEvent != null && fsmEvent.Name == Next && HollowKnightVoices.PageLocked;
            }
        }

        sealed class RunAction : FsmStateAction
        {
            readonly Action _run;
            public RunAction(Action run) { _run = run; }
            public override void OnEnter()
            {
                _run();
                Finish();
            }
        }

        struct ChangedState { public FsmState State; public FsmStateAction[] Actions; }

        readonly List<PlayMakerFSM> _patched = new List<PlayMakerFSM>();
        readonly List<ChangedState> _states = new List<ChangedState>();
        readonly List<FsmStateAction> _disabled = new List<FsmStateAction>();
        bool _undone;

        public void Patch(PlayMakerFSM fsm, FsmBool useStop, ICollection<string> skipped)
        {
            if (_patched.Contains(fsm)) return;
            _patched.Add(fsm);

            SendEventByName pageMark = FindMark(fsm, "Page End", skipped);
            SendEventByName arrow = FindMark(fsm, "Arrow", skipped);
            SendEventByName stop = FindMark(fsm, "Stop", skipped);
            if (Wait(fsm, "Page End", () => true, () => pageMark, skipped)) TakeOver(pageMark);
            // The game asks the same variable whether another part follows (Arrow) or not (Stop).
            Func<bool> more = () => useStop != null && !useStop.Value;
            if (Wait(fsm, "Conversation End", more, () => more() ? arrow : stop, skipped))
            {
                TakeOver(arrow);
                TakeOver(stop);
            }
            SilenceOwnTurns(fsm, "Show Next Page", skipped);
            SilenceOwnTurns(fsm, "SFX", skipped);
            // Damage closes the box for good, also between the parts of a conversation.
            FsmState pause = HollowKnightVoiceRuntime.FindState(fsm, "Pause");
            if (pause != null && useStop != null) Insert(pause, new RunAction(() => { if (!_undone) useStop.Value = true; }), first: true);
            else skipped.Add(fsm.FsmName + "/Pause");
        }

        public void Undo()
        {
            _undone = true;
            for (int i = _states.Count - 1; i >= 0; i--) _states[i].State.Actions = _states[i].Actions;
            foreach (FsmStateAction action in _disabled) action.Enabled = true;
            _states.Clear();
            _disabled.Clear();
            _patched.Clear();
        }

        static SendEventByName FindMark(PlayMakerFSM fsm, string state, ICollection<string> skipped)
        {
            FsmState found = HollowKnightVoiceRuntime.FindState(fsm, state);
            if (found != null && found.Actions != null)
            {
                foreach (FsmStateAction action in found.Actions)
                {
                    var send = action as SendEventByName;
                    if (send == null || send.sendEvent == null || send.sendEvent.Value != "UP") continue;
                    // PlayMaker prepares an action when its state runs it, and skips a disabled one.
                    send.Init(found);
                    return send;
                }
            }
            skipped.Add(fsm.FsmName + "/" + state + ":mark");
            return null;
        }

        void TakeOver(SendEventByName mark)
        {
            if (mark == null) return;
            mark.Enabled = false;
            _disabled.Add(mark);
        }

        bool Wait(PlayMakerFSM fsm, string name, Func<bool> more, Func<SendEventByName> mark, ICollection<string> skipped)
        {
            FsmState state = HollowKnightVoiceRuntime.FindState(fsm, name);
            if (state == null || state.Actions == null || !HasNext(state))
            {
                skipped.Add(fsm.FsmName + "/" + name);
                return false;
            }
            Insert(state, new WaitAction(this, more, mark), first: false);
            return true;
        }

        static bool HasNext(FsmState state)
        {
            if (state.Transitions == null) return false;
            foreach (FsmTransition transition in state.Transitions)
                if (transition != null && transition.EventName == Next) return true;
            return false;
        }

        void SilenceOwnTurns(PlayMakerFSM fsm, string name, ICollection<string> skipped)
        {
            FsmState state = HollowKnightVoiceRuntime.FindState(fsm, name);
            AudioPlayerOneShotSingle sound = null;
            if (state != null && state.Actions != null)
                foreach (FsmStateAction action in state.Actions)
                    if (sound == null) sound = action as AudioPlayerOneShotSingle;
            if (sound == null)
            {
                skipped.Add(fsm.FsmName + "/" + name + ":sound");
                return;
            }
            _disabled.Add(sound);
            Insert(state, new RunAction(() => sound.Enabled = _undone || !HollowKnightVoices.TakeSilentTurn()), first: true);
        }

        void Insert(FsmState state, FsmStateAction action, bool first)
        {
            FsmStateAction[] old = state.Actions ?? new FsmStateAction[0];
            _states.Add(new ChangedState { State = state, Actions = old });
            action.Init(state);
            var next = new FsmStateAction[old.Length + 1];
            Array.Copy(old, 0, next, first ? 1 : 0, old.Length);
            next[first ? 0 : old.Length] = action;
            state.Actions = next;
        }
    }
}
#endif
