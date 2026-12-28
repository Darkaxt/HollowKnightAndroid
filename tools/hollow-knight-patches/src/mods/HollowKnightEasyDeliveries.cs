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
                if (state.Name == null || state.Name.IndexOf("Flower", System.StringComparison.Ordinal) < 0) continue;
                PlayerDataBoolTrueAndFalse test = null;
                bool breaks = false;
                foreach (HutongGames.PlayMaker.FsmStateAction action in state.Actions)
                {
                    var asks = action as PlayerDataBoolTrueAndFalse;
                    if (asks != null && asks.trueBool.Value == Carried && asks.falseBool.Value == Broken) test = asks;
                    var sets = action as SetPlayerDataBool;
                    breaks |= sets != null && sets.boolName.Value == Broken && sets.value.Value;
                }
                if (test == null || !breaks) continue;
                test.trueBool.Value = Broken;
                _closed.Add(test);
                Debug.Log("[DualSouls] flower kept in " + machine.gameObject.name + "|" + machine.FsmName + "|" + state.Name);
            }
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
            data.SetBool(Broken, true);
            data.IncrementInt("xunFlowerBrokeTimes");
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
