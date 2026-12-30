#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace DualSouls.Voices
{
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// Lets bosses shout at set moments and at health marks (V10). A boss is known from the start of its
    /// own health, so a retry or a loaded slot, which make a new boss, begin anew.
    ///
    /// Does the work of Hallownest Vocalized's AutomaticBossDialogue
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    internal sealed class VoiceBosses : MonoBehaviour
    {
        // A line that has not begun by then is not waited for; one that never ends, no longer than this.
        const float StartLimit = 3f;
        const float LineLimit = 30f;

        sealed class Boss
        {
            public HealthManager Health;
            public VoiceBossHealth Marks;
            public bool NeedsDreamNail;
        }

        static VoiceBosses _current;

        readonly List<Boss> _bosses = new List<Boss>();
        readonly List<string> _skipped = new List<string>();

        public static void Attach(GameObject voices) { _current = voices.AddComponent<VoiceBosses>(); }

        public static string Report
        {
            get
            {
                if (_current == null) return "off";
                return (VoiceDreamNailHooks.BossesWoven ? "woven" : "not woven") + "(bosses:" + _current._bosses.Count +
                    " skipped:" + (_current._skipped.Count == 0 ? "none" : string.Join(",", _current._skipped.ToArray())) + ")";
            }
        }

        public static void SceneChanged()
        {
            if (_current != null) _current.StopAllCoroutines();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(_current, this)) _current = null;
        }

        public static void EnemyStarted(HealthManager health)
        {
            if (_current == null || health == null) return;
            VoiceDreamNail.PrepareBox();
            GameObject go = health.gameObject;
            string name = VoiceBossLines.BossName(go.name);
            foreach (VoiceShoutMoment moment in VoiceBossLines.Moments)
            {
                if (moment.Boss != name) continue;
                VoiceShoutMoment at = moment;
                _current.WhenEntered(go, at.Boss, at.Fsm, at.State, () => _current.MomentCame(go, at));
            }
            foreach (VoiceShoutSequence sequence in VoiceBossLines.Sequences)
            {
                if (sequence.Boss != name) continue;
                VoiceShoutSequence lines = sequence;
                bool begun = false;
                _current.WhenEntered(go, lines.Boss, lines.Fsm, lines.State, () =>
                {
                    // Oro falls twice in one fight; the brothers talk only the first time.
                    if (begun || _current == null) return;
                    begun = true;
                    _current.StartCoroutine(SaySequence(go, lines));
                });
            }
            string appears = VoiceOrdeal.StateFor(name);
            if (appears != null && InOrdeal(go)) _current.WhenEntered(go, name, VoiceOrdeal.FsmName, appears, ZoteAppears);
            bool needsDreamNail;
            VoiceHealthMark[] marks = VoiceBossLines.MarksFor(
                name, go.scene.name, VoiceDreamNail.RandomBelow, out needsDreamNail);
            if (marks != null)
                _current._bosses.Add(new Boss
                {
                    Health = health, Marks = new VoiceBossHealth(marks, health.hp), NeedsDreamNail = needsDreamNail,
                });
        }

        // One of them, by its name, also fights elsewhere. A copy from the game's pool is in no room of its own.
        static bool InOrdeal(GameObject zote)
        {
            return zote.scene.name == VoiceOrdeal.SceneName || SceneManager.GetActiveScene().name == VoiceOrdeal.SceneName;
        }

        /// <summary>Row 50. Without a text, and in the sound of the arena, as it is no thought.</summary>
        static void ZoteAppears()
        {
            VoiceSettings settings = HollowKnightVoices.Settings;
            if (!VoiceBossLines.Allowed(settings.BossShouts, settings.DreamNail) || VoicePrecepts.Playing) return;
            string shout = VoiceOrdeal.Shout(UnityEngine.Random.value, VoiceDreamNail.RandomBelow);
            if (shout != null) HollowKnightVoices.Play(shout, VoiceRooms.ForScene(VoiceOrdeal.SceneName), 0f);
        }

        void WhenEntered(GameObject boss, string bossName, string fsmName, string stateName, Action run)
        {
            PlayMakerFSM fsm = FSMUtility.LocateFSM(boss, fsmName);
            FsmState state = fsm != null && fsm.Fsm.Initialized ? VoiceStep.Find(fsm, stateName) : null;
            if (state != null)
            {
                VoiceStep.Insert(state, 0, run);
                return;
            }
            string missing = bossName + "/" + fsmName + "/" + stateName;
            if (!_skipped.Contains(missing)) _skipped.Add(missing);
        }

        void MomentCame(GameObject boss, VoiceShoutMoment moment)
        {
            string key = moment.Keys[VoiceDreamNail.RandomBelow(moment.Keys.Length)];
            if (UnityEngine.Random.value <= moment.Chance) StartCoroutine(SayAfter(boss, key, moment.Wait));
        }

        static IEnumerator SayAfter(GameObject boss, string key, float wait)
        {
            yield return new WaitForSeconds(wait);
            VoiceDreamNailHooks.Guard(() => VoiceDreamNail.Shout(boss, key));
        }

        static IEnumerator SaySequence(GameObject boss, VoiceShoutSequence sequence)
        {
            yield return new WaitForSeconds(sequence.Wait);
            for (int i = 0; i < sequence.Lines.Length; i += 2)
            {
                if (boss == null) yield break;
                GameObject speaker = sequence.Lines[i] == sequence.Boss ? boss : GameObject.Find(sequence.Lines[i]);
                string key = sequence.Lines[i + 1];
                bool said = false;
                VoiceDreamNailHooks.Guard(() => said = VoiceDreamNail.Shout(speaker, key));
                if (said)
                {
                    // Game time: a pause stops the line and these limits alike.
                    float limit = Time.time + StartLimit;
                    while (!HollowKnightVoices.IsHeard && Time.time < limit) yield return null;
                    limit = Time.time + LineLimit;
                    while (HollowKnightVoices.IsHeard && Time.time < limit) yield return null;
                }
                yield return new WaitForSeconds(sequence.Gap);
            }
        }

        void Update()
        {
            for (int i = _bosses.Count - 1; i >= 0; i--)
            {
                Boss boss = _bosses[i];
                if (boss.Health == null)
                {
                    _bosses.RemoveAt(i);
                    continue;
                }
                if (boss.Health.isDead) continue;
                string key = boss.Marks.Update(boss.Health.hp);
                if (key == null || (boss.NeedsDreamNail && !HollowKnightVoiceRuntime.HasDreamNail())) continue;
                GameObject go = boss.Health.gameObject;
                VoiceDreamNailHooks.Guard(() => VoiceDreamNail.Shout(go, key));
            }
        }
    }
}
#endif
