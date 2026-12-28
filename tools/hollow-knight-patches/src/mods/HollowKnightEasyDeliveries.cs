#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;
using HutongGames.PlayMaker.Actions;
using UnityEngine;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// EASY DELIVERIES, as in Silksong (#39): the Delicate Flower survives hits, the Stag and the
    /// Dreamgate. Each of them has a state with "Flower" in its name that goes on to break it when
    /// hasXunFlower is set and xunFlowerBroken is not. While the row is on, that test asks for a flower
    /// that is broken and not broken, so the state leaves by its other exit. Dying still breaks it.
    /// </summary>
    internal sealed class HollowKnightEasyDeliveries
    {
        const string Carried = "hasXunFlower", Broken = "xunFlowerBroken";

        static bool _on;
        static readonly List<PlayerDataBoolTrueAndFalse> _closed = new List<PlayerDataBoolTrueAndFalse>();
        readonly HashSet<int> _seen = new HashSet<int>();
        float _nextLook;

        public void Set(bool on)
        {
            _on = on;
            _nextLook = 0f;
            HollowKnightGameplayHooks.DeathStarted = on ? BreakOnDeath : (System.Action)null;
            if (on) Tick(); else Restore();
        }

        public void Tick()
        {
            if (!_on || Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 0.5f;   // a Stag brings its own machine with the room
            global::PlayerData data = global::PlayerData.instance;
            if (data == null || !data.hasXunFlower || data.xunFlowerBroken) return;
            List<PlayMakerFSM> machines = PlayMakerFSM.FsmList;
            for (int i = 0; i < machines.Count; i++)
                if (machines[i] != null && _seen.Add(machines[i].GetInstanceID())) Close(machines[i]);
        }

        static void Close(PlayMakerFSM machine)
        {
            foreach (HutongGames.PlayMaker.FsmState state in machine.FsmStates)
            {
                PlayerDataBoolTrueAndFalse test = BreakTest(state);
                if (test == null || test.trueBool.Value != Carried) continue;
                test.trueBool.Value = Broken;
                _closed.Add(test);
                Debug.Log("[DualSouls] flower kept in " + machine.gameObject.name + "|" + machine.FsmName + "|" + state.Name);
            }
        }

        /// <summary>The question a state asks before it breaks the flower, or null when it does no such thing.</summary>
        static PlayerDataBoolTrueAndFalse BreakTest(HutongGames.PlayMaker.FsmState state)
        {
            if (state.Name == null || state.Name.IndexOf("Flower", System.StringComparison.Ordinal) < 0) return null;
            PlayerDataBoolTrueAndFalse test = null;
            bool breaks = false;
            foreach (HutongGames.PlayMaker.FsmStateAction action in state.Actions)
            {
                var asks = action as PlayerDataBoolTrueAndFalse;
                if (asks != null && asks.falseBool.Value == Broken) test = asks;
                var sets = action as SetPlayerDataBool;
                breaks |= sets != null && sets.boolName.Value == Broken && sets.value.Value;
            }
            return breaks ? test : null;
        }

        /// <summary>QA: asks every loaded machine that can break the flower its own question, and breaks it when one says so.</summary>
        public static string Travel()
        {
            global::PlayerData data = global::PlayerData.instance;
            var said = new System.Text.StringBuilder();
            bool broken = false;
            foreach (PlayMakerFSM machine in PlayMakerFSM.FsmList)
                foreach (HutongGames.PlayMaker.FsmState state in machine.FsmStates)
                {
                    PlayerDataBoolTrueAndFalse test = BreakTest(state);
                    if (test == null) continue;
                    bool breaks = data.GetBool(test.trueBool.Value) && !data.GetBool(test.falseBool.Value);
                    broken |= breaks;
                    said.Append(' ').Append(machine.gameObject.name).Append('|').Append(state.Name).Append(breaks ? "=breaks" : "=keeps");
                }
            if (broken) Break(data);
            return said.Length == 0 ? "no machine here can break it" : said.ToString().Trim();
        }

        static void Break(global::PlayerData data)
        {
            data.SetBool(Broken, true);
            data.IncrementInt("xunFlowerBrokeTimes");
        }

        void Restore()
        {
            foreach (PlayerDataBoolTrueAndFalse test in _closed) test.trueBool.Value = Carried;
            _closed.Clear();
            _seen.Clear();
        }

        static readonly System.Action BreakOnDeath = () =>
        {
            global::PlayerData data = global::PlayerData.instance;
            if (data == null || !data.hasXunFlower || data.xunFlowerBroken) return;
            Break(data);
        };

        public static string Report()
        {
            global::PlayerData data = global::PlayerData.instance;
            return "easyDeliveries=" + _on + " kept=" + _closed.Count +
                (data == null ? "" : " flower=" + data.hasXunFlower + " broken=" + data.xunFlowerBroken + " times=" + data.xunFlowerBrokeTimes);
        }
    }
}
#endif
