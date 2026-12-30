#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using HutongGames.PlayMaker;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Leads a conversation in the game's own boxes for somebody who has no state machine for it. The steps,
    /// events and waits are those of the game's characters. Release and Abort give the hero back to the player.
    ///
    /// Does the work of FrogCore's DialogueNPC as Hallownest Vocalized uses it
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    internal sealed class VoiceTalk
    {
        const string BoxFsm = "Dialogue Page Control";
        const string TextVariable = "DialogueText", ChoiceVariable = "DialogueTextYN";
        const string ChosenVariable = "Item Number";
        const float BoxSeconds = 0.3f;
        const float WalkSpeed = 6f, WalkLimit = 1.5f;
        const float ChoiceLimit = 5f;

        static readonly FieldInfo Hidden =
            typeof(DialogueBox).GetField("hidden", BindingFlags.Instance | BindingFlags.NonPublic);

        bool _holding, _dream;
        string _closing; // the event that closes the open box

        /// <summary>Null when the game has all a conversation needs.</summary>
        public static string Problem()
        {
            if (Hidden == null) return "no DialogueBox.hidden";
            if (Box(TextVariable) == null) return "no " + TextVariable;
            DialogueBox choice = Box(ChoiceVariable);
            return choice == null || FSMUtility.LocateFSM(choice.gameObject, BoxFsm) == null ? "no " + ChoiceVariable : null;
        }

        static DialogueBox Box(string variable)
        {
            FsmGameObject box = FsmVariables.GlobalVariables.FindFsmGameObject(variable);
            return box != null && box.Value != null ? box.Value.GetComponent<DialogueBox>() : null;
        }

        /// <summary>[side] is where the hero has to stand: -1 left, 1 right, 0 where he is.</summary>
        public IEnumerator Begin(Transform speaker, float distance, int side)
        {
            HeroController hero = HeroController.SilentInstance;
            Hold(hero, false);
            hero.StopAnimationControl();
            if (side == 0) side = hero.transform.position.x < speaker.position.x ? -1 : 1;
            yield return Walk(hero, speaker.position.x + side * distance, side);
            if (side < 0) hero.FaceRight(); else hero.FaceLeft();
            Animate(hero, "Idle");
            PlayMakerFSM.BroadcastEvent("NPC CONVO START");
            yield return Open("BOX UP", "BOX DOWN", BoxSeconds);
        }

        public IEnumerator BeginDream()
        {
            HeroController hero = HeroController.SilentInstance;
            Hold(hero, true);
            PlayMakerFSM nail = FSMUtility.LocateFSM(hero.gameObject, "Dream Nail");
            FsmBool talks = nail != null ? nail.FsmVariables.FindFsmBool("Dream Convo") : null;
            if (talks != null) talks.Value = true;
            GameCameras cameras = GameCameras.instance;
            if (cameras != null && cameras.cameraShakeFSM != null) cameras.cameraShakeFSM.SendEvent("AverageShake");
            PlayMakerFSM.BroadcastEvent("DREAM DIALOGUE START");
            yield return Open("BOX UP DREAM", "BOX DOWN DREAM", BoxSeconds);
        }

        void Hold(HeroController hero, bool dream)
        {
            _holding = true;
            _dream = dream;
            PlayerData.instance.disablePause = true;
            hero.RelinquishControl();
        }

        // Only somebody standing too near walks, away from the speaker.
        static IEnumerator Walk(HeroController hero, float x, int side)
        {
            var body = hero.GetComponent<Rigidbody2D>();
            if (body == null || (x - hero.transform.position.x) * side <= 0f) yield break;
            if (side < 0) hero.FaceLeft(); else hero.FaceRight();
            Animate(hero, "Walk");
            float limit = Time.time + WalkLimit;
            while ((x - hero.transform.position.x) * side > 0f && Time.time < limit)
            {
                body.velocity = new Vector2(WalkSpeed * side, body.velocity.y);
                yield return null;
            }
            body.velocity = new Vector2(0f, body.velocity.y);
        }

        static void Animate(HeroController hero, string clip)
        {
            var animator = hero.GetComponent<tk2dSpriteAnimator>();
            if (animator != null) animator.Play(clip);
        }

        IEnumerator Open(string opening, string closing, float seconds)
        {
            _closing = closing;
            PlayMakerFSM.BroadcastEvent(opening);
            yield return new WaitForSeconds(seconds);
        }

        IEnumerator Close()
        {
            if (_closing == null) yield break;
            PlayMakerFSM.BroadcastEvent(_closing);
            _closing = null;
            yield return new WaitForSeconds(BoxSeconds);
        }

        /// <summary>Ends when the player has read it all, or the box is closed for another reason.</summary>
        public IEnumerator Say(string key)
        {
            DialogueBox box = Box(TextVariable);
            box.StartConversation(key, VoiceStory.Sheet);
            while (box != null && !(bool)Hidden.GetValue(box)) yield return null;
        }

        /// <summary>Asks in the box with Yes and No, and closes it. Anything but a yes counts as no.</summary>
        public IEnumerator Ask(string key, GameObject speaker, Action<bool> answered)
        {
            yield return Close();
            DialogueBox box = Box(ChoiceVariable);
            PlayMakerFSM fsm = FSMUtility.LocateFSM(box.gameObject, BoxFsm);
            FsmInt chosen = fsm.FsmVariables.FindFsmInt(ChosenVariable);
            FsmInt cost = fsm.FsmVariables.FindFsmInt("Toll Cost");
            FsmGameObject requester = fsm.FsmVariables.FindFsmGameObject("Requester");
            if (cost != null) cost.Value = 0;
            if (requester != null) requester.Value = speaker;
            if (chosen != null) chosen.Value = 0;
            yield return Open("BOX UP YN", "BOX DOWN YN", BoxSeconds);
            box.StartConversation(key, VoiceStory.Sheet);
            float limit = Time.time + ChoiceLimit;
            while (fsm.ActiveStateName != "Ready for Input" && Time.time < limit) yield return null;
            while (fsm.ActiveStateName == "Ready for Input") yield return null;
            // The first entry of the list is Yes.
            answered(chosen != null && chosen.Value == 1);
            yield return Close();
        }

        public IEnumerator OpenAgain() { return Open("BOX UP", "BOX DOWN", BoxSeconds); }

        public IEnumerator End()
        {
            yield return Close();
            Release();
        }

        /// <summary>Breaks off at any point, also when the speaker or the room is gone.</summary>
        public void Abort()
        {
            if (!_holding) return;
            DialogueBox text = Box(TextVariable), choice = Box(ChoiceVariable);
            PlayMakerFSM textFsm = text != null ? FSMUtility.LocateFSM(text.gameObject, BoxFsm) : null;
            PlayMakerFSM choiceFsm = choice != null ? FSMUtility.LocateFSM(choice.gameObject, BoxFsm) : null;
            if (textFsm != null) textFsm.SendEvent("CONVO CANCEL");
            // The box with the choice knows no other way out.
            if (choiceFsm != null && _closing == "BOX DOWN YN") choiceFsm.SendEvent("HERO DAMAGED");
            if (_closing != null) PlayMakerFSM.BroadcastEvent(_closing);
            _closing = null;
            Release();
        }

        void Release()
        {
            if (!_holding) return;
            _holding = false;
            if (_dream) PlayMakerFSM.BroadcastEvent("DREAM AREA DISABLE");
            if (PlayerData.instance != null) PlayerData.instance.disablePause = false;
            HeroController hero = HeroController.SilentInstance;
            if (hero != null)
            {
                hero.RegainControl();
                hero.StartAnimationControl();
                if (!_dream) hero.PreventCastByDialogueEnd();
            }
            if (_dream) PlayMakerFSM.BroadcastEvent("DREAM DIALOGUE END");
        }

        /// <summary>
        /// Runs a coroutine and those it waits for. An error in Unity's own would leave the hero without control
        /// for good; here it ends in [failed].
        /// </summary>
        public static IEnumerator Guarded(IEnumerator run, Action failed)
        {
            var running = new Stack<IEnumerator>();
            running.Push(run);
            while (running.Count > 0)
            {
                object step = null;
                bool goesOn = false, broken = false;
                try
                {
                    goesOn = running.Peek().MoveNext();
                    if (goesOn) step = running.Peek().Current;
                }
                catch (Exception e)
                {
                    Debug.LogError("[HK voices] conversation: " + e);
                    broken = true;
                }
                if (broken)
                {
                    failed();
                    yield break;
                }
                if (!goesOn) running.Pop();
                else if (step is IEnumerator) running.Push((IEnumerator)step);
                else yield return step;
            }
        }
    }

    /// <summary>The game's sign over somebody the hero can talk to.</summary>
    internal sealed class VoicePrompt
    {
        const string Label = "Listen";
        const string ArrowFsm = "Prompt Control";

        PromptMarker _markerPrefab, _marker;
        GameObject _arrowPrefab, _arrow;
        bool _searched, _shown, _arrowReady;

        public string Kind
        {
            get { return !_searched ? "not searched" : _markerPrefab != null ? "marker" : _arrowPrefab != null ? "arrow" : "none"; }
        }

        /// <summary>Asked in every frame in which it is to be seen.</summary>
        public void Show(GameObject owner, Vector3 at)
        {
            if (!_searched) Search();
            if (_shown) return;
            if (_markerPrefab != null)
            {
                _marker = _markerPrefab.gameObject.Spawn(at).GetComponent<PromptMarker>();
                _marker.SetLabel(Label);
                _marker.SetOwner(owner);
                _marker.Show();
                _shown = true;
            }
            else if (_arrowPrefab != null) ShowArrow(at);
        }

        // Older signs are moved by events, which they hear only from the frame after their first on.
        void ShowArrow(Vector3 at)
        {
            if (_arrow == null)
            {
                _arrow = _arrowPrefab.Spawn(at);
                PlayMakerFSM fsm = FSMUtility.LocateFSM(_arrow, ArrowFsm);
                FsmString name = fsm != null ? fsm.FsmVariables.FindFsmString("Prompt Name") : null;
                if (name != null) name.Value = Label;
                _arrowReady = false;
            }
            else if (!_arrowReady) _arrowReady = true;
            else
            {
                _arrow.transform.position = at;
                FSMUtility.SendEventToGameObject(_arrow, "UP");
                _shown = true;
            }
        }

        public void Hide()
        {
            if (!_shown) return;
            _shown = false;
            if (_marker != null) _marker.Hide();
            _marker = null;
            if (_arrow != null) FSMUtility.SendEventToGameObject(_arrow, "DOWN");
        }

        public void Remove()
        {
            Hide();
            if (_arrow != null) _arrow.Recycle();
            _arrow = null;
        }

        // Neither is in the room, but what a room refers to is loaded with it.
        void Search()
        {
            _searched = true;
            foreach (PromptMarker marker in Resources.FindObjectsOfTypeAll<PromptMarker>())
                if (!marker.gameObject.scene.IsValid()) { _markerPrefab = marker; return; }
            foreach (PlayMakerFSM fsm in Resources.FindObjectsOfTypeAll<PlayMakerFSM>())
                if (!fsm.gameObject.scene.IsValid() && fsm.FsmName == ArrowFsm) { _arrowPrefab = fsm.gameObject; return; }
        }
    }
}
#endif
