#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;
using HutongGames.PlayMaker;
using HutongGames.PlayMaker.Actions;
using TeamCherry.Localization;
using UnityEngine;

namespace DualSouls.Voices
{
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// Speaks what the game's "Enemy Dream Msg" box shows (V9), and shows and speaks a boss's shout in it (V10).
    ///
    /// Does the work of Hallownest Vocalized's DreamNailDialogue and CancelDreamDialogueOnDeath
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    internal sealed class VoiceDreamNail : MonoBehaviour
    {
        const string BoxVariable = "Enemy Dream Msg";
        const string BoxFsm = "Display";
        const string ThoughtState = "Set Convo";
        const string KeyVariable = "Convo Title";
        const string SheetVariable = "Sheet";
        const string IdleState = "Idle";
        const float StartLimit = 10f;

        static VoiceDreamNail _current;

        PlayMakerFSM _box;
        string _problem;
        GameObject _asked; // the enemy whose thought the box is about to choose

        // The enemy that speaks. It stays known until its line and its text are over.
        bool _following, _speaking, _heard, _wasActive, _wasDead;
        GameObject _speaker;
        HealthManager _speakerHealth;
        string _shownKey;
        float _startDeadline;

        public static void Attach(GameObject voices)
        {
            _current = voices.AddComponent<VoiceDreamNail>();
            VoiceBosses.Attach(voices);
        }

        /// <summary>Row 30: without the Dream Nail setting a page in the dream dialogue box stays silent.</summary>
        public static bool AllowsPage(bool inDreamBox) { return !inDreamBox || HollowKnightVoices.Settings.DreamNail; }

        public static void SceneChanged()
        {
            if (_current == null) return;
            _current._asked = null;
            _current._following = false;
            VoiceBosses.SceneChanged();
            VoiceDreamNailHooks.Guard(() => _current.FindBox());
        }

        public static string Report
        {
            get
            {
                if (_current == null) return "off";
                return (VoiceDreamNailHooks.ThoughtsWoven ? "woven" : "not woven") +
                    "(box:" + (_current._problem ?? (_current._box != null ? "ok" : "not seen")) + ")" +
                    " shouts=" + VoiceBosses.Report;
            }
        }

        void OnDestroy()
        {
            if (ReferenceEquals(_current, this)) _current = null;
        }

        // ── The box ────────────────────────────────────────────────────────

        /// <summary>The box lives as long as the game's HUD, so it is looked up and edited once.</summary>
        public static void PrepareBox()
        {
            if (_current != null) _current.FindBox();
        }

        bool FindBox()
        {
            if (_box != null) return true;
            FsmGameObject variable = FsmVariables.GlobalVariables.FindFsmGameObject(BoxVariable);
            GameObject box = variable != null ? variable.Value : null;
            if (box == null) return false;
            PlayMakerFSM fsm = FSMUtility.LocateFSM(box, BoxFsm);
            if (fsm == null) { _problem = "no " + BoxFsm; return false; }
            // Before its first Awake a state machine reads its actions again and drops an edit.
            if (!fsm.Fsm.Initialized) return false;
            _box = fsm;
            _problem = EditBox(fsm);
            return true;
        }

        string EditBox(PlayMakerFSM fsm)
        {
            FsmState state = VoiceStep.Find(fsm, ThoughtState);
            if (state == null) return "no " + ThoughtState;
            FsmStateAction[] actions = state.Actions;
            for (int i = 0; i < actions.Length; i++)
            {
                // It turns the enemy's title and a random number into the key of the text.
                var build = actions[i] as BuildString;
                if (build == null || build.storeResult == null || build.storeResult.Name != KeyVariable) continue;
                VoiceStep.Insert(state, i + 1, () => { if (_current != null) _current.ThoughtChosen(); });
                return null;
            }
            return ThoughtState + " has no key";
        }

        bool TextShown()
        {
            if (_box == null || _shownKey == null || _box.ActiveStateName == IdleState) return false;
            FsmString key = _box.FsmVariables.FindFsmString(KeyVariable);
            return key != null && key.Value == _shownKey;
        }

        void ShowText(string key)
        {
            if (!FindBox() || !Language.Has(key, VoiceDreamNailLines.TextSheet)) return;
            FsmString title = _box.FsmVariables.FindFsmString(KeyVariable);
            FsmString sheet = _box.FsmVariables.FindFsmString(SheetVariable);
            if (title == null || sheet == null) return;
            title.Value = key;
            sheet.Value = VoiceDreamNailLines.TextSheet;
            _box.SendEvent("DISPLAY DREAM MSG");
        }

        // ── Thoughts and shouts ────────────────────────────────────────────

        public static void EnemyHit(GameObject enemy)
        {
            if (_current == null) return;
            _current.FindBox();
            _current._asked = enemy;
        }

        void ThoughtChosen()
        {
            GameObject enemy = _asked;
            _asked = null;
            FsmString title = _box != null ? _box.FsmVariables.FindFsmString(KeyVariable) : null;
            if (title == null || !HollowKnightVoices.Settings.DreamNail) return;
            string key = title.Value;
            // The mace is not an enemy like the others: only its text tells it.
            string recording = VoiceDreamNailLines.MaceRecording(key, RandomBelow);
            if (recording == null && enemy != null) recording = RecordingFor(enemy, key);
            // The thought before this one has lost its text, so its voice ends as well.
            if (_following && _speaking) HollowKnightVoices.Stop();
            _following = false;
            if (recording != null) Speak(enemy, key, recording);
        }

        /// <summary>Row 31 to 34: false when the boss is gone, shouts are off or there is no recording.</summary>
        public static bool Shout(GameObject boss, string key)
        {
            VoiceSettings settings = HollowKnightVoices.Settings;
            if (_current == null || boss == null || settings == null ||
                !VoiceBossLines.Allowed(settings.BossShouts, settings.DreamNail)) return false;
            var health = boss.GetComponent<HealthManager>();
            if (health != null && health.isDead) return false;
            string recording = RecordingFor(boss, key);
            string text = VoiceDreamNailLines.TextKey(key);
            if (recording == null || !_current.Speak(boss, text, recording)) return false;
            _current._asked = null;
            _current.ShowText(text);
            return true;
        }

        bool Speak(GameObject speaker, string shownKey, string recording)
        {
            if (!HollowKnightVoices.Play(recording, VoiceEffect.Dream, 0f)) return false;
            _speaker = speaker;
            _speakerHealth = speaker != null ? speaker.GetComponent<HealthManager>() : null;
            _wasActive = speaker != null && speaker.activeInHierarchy;
            _wasDead = _speakerHealth != null && _speakerHealth.isDead;
            _shownKey = shownKey;
            _following = speaker != null;
            _speaking = true;
            _heard = false;
            _startDeadline = Time.unscaledTime + StartLimit;
            return true;
        }

        static string RecordingFor(GameObject enemy, string key)
        {
            var names = new List<string>();
            for (Transform at = enemy.transform; at != null; at = at.parent) names.Add(at.name);
            return VoiceDreamNailLines.Resolve(
                enemy.name, VoiceDreamNailLines.EnemyId(SceneManager.GetActiveScene().name, names), key,
                HollowKnightVoices.Has, id => VoiceSaveDataHost.Store.Get(id),
                (id, voice) => VoiceSaveDataHost.Store.Set(id, voice), RandomBelow);
        }

        public static int RandomBelow(int count) { return Random.Range(0, count); }

        void Update()
        {
            if (!_following) return;
            if (HollowKnightVoices.IsHeard) _heard = true;
            // Ended or replaced: what is heard from now on is not this enemy's.
            else if (_heard || Time.unscaledTime > _startDeadline) _speaking = false;
            bool text = TextShown();
            if (!_speaking && !text)
            {
                _following = false;
                return;
            }
            bool exists = _speaker != null;
            if (!VoiceDreamNailLines.HasGone(exists, exists && _speaker.activeInHierarchy,
                _speakerHealth != null && _speakerHealth.isDead, _wasActive, _wasDead)) return;
            _following = false;
            if (_speaking) HollowKnightVoices.Stop();
            if (text) _box.SendEvent("CANCEL ENEMY DREAM");
        }
    }
}
#endif
