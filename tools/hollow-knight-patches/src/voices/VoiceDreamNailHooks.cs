#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using HutongGames.PlayMaker;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>What the weaver calls for enemies' thoughts, boss shouts and Pale Lurker's end. Optional, each on its own.</summary>
    public static class VoiceDreamNailHooks
    {
        const string ThoughtGateType = "DualSoulsHollowKnightVoiceThoughtGate";
        const string BossGateType = "DualSoulsHollowKnightVoiceBossGate";
        const string DeathGateType = "DualSoulsHollowKnightVoiceDeathGate";

        static bool _failed;
        static bool? _thoughtsWoven, _bossesWoven, _deathWoven;

        internal static bool ThoughtsWoven
        {
            get
            {
                if (_thoughtsWoven == null) _thoughtsWoven = typeof(HeroController).Assembly.GetType(ThoughtGateType, false) != null;
                return _thoughtsWoven.Value;
            }
        }

        internal static bool BossesWoven
        {
            get
            {
                if (_bossesWoven == null) _bossesWoven = typeof(HeroController).Assembly.GetType(BossGateType, false) != null;
                return _bossesWoven.Value;
            }
        }

        internal static bool DeathWoven
        {
            get
            {
                if (_deathWoven == null) _deathWoven = typeof(HeroController).Assembly.GetType(DeathGateType, false) != null;
                return _deathWoven.Value;
            }
        }

        public static void BeforeEnemyThought(MonoBehaviour enemy)
        {
            if (HollowKnightVoices.Active) Guard(() => VoiceDreamNail.EnemyHit(enemy.gameObject));
        }

        /// <summary>
        /// By now every state machine on the object has read its actions; one edited earlier would read
        /// them again and lose the edit.
        /// </summary>
        public static void AfterEnemyStart(MonoBehaviour enemy)
        {
            if (HollowKnightVoices.Active) Guard(() => VoiceBosses.EnemyStarted(enemy as HealthManager));
        }

        /// <summary>True when the enemy is not to die now.</summary>
        public static bool BeforeEnemyDeath(MonoBehaviour enemy)
        {
            bool spared = false;
            if (HollowKnightVoices.Active) Guard(() => spared = VoiceLurkerNpc.Spares(enemy as HealthManager));
            return spared;
        }

        // A voice must never break the fight it belongs to.
        internal static void Guard(Action run)
        {
            try { run(); }
            catch (Exception e)
            {
                if (_failed) return;
                _failed = true;
                Debug.LogError("[HK voices] thoughts and shouts: " + e);
            }
        }
    }

    /// <summary>Our own step in one of the game's state machines.</summary>
    internal sealed class VoiceStep : FsmStateAction
    {
        readonly Action _run;

        VoiceStep(Action run) { _run = run; }

        public override void OnEnter()
        {
            if (HollowKnightVoices.Active) VoiceDreamNailHooks.Guard(_run);
            Finish();
        }

        public static FsmState Find(PlayMakerFSM fsm, string name)
        {
            foreach (FsmState state in fsm.FsmStates)
                if (state != null && string.Equals(state.Name, name, StringComparison.Ordinal)) return state;
            return null;
        }

        /// <summary>Puts the step at [index]. Once per state: a second call finds the first one's step there.</summary>
        public static void Insert(FsmState state, int index, Action run)
        {
            FsmStateAction[] old = state.Actions;
            foreach (FsmStateAction action in old)
                if (action is VoiceStep) return;
            var step = new VoiceStep(run);
            step.Init(state);
            var next = new FsmStateAction[old.Length + 1];
            Array.Copy(old, 0, next, 0, index);
            next[index] = step;
            Array.Copy(old, index, next, index + 1, old.Length - index);
            state.Actions = next;
        }
    }
}
#endif
