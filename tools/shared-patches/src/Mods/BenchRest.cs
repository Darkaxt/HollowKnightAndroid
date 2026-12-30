using System;

namespace DualSouls.Mods
{
    /// <summary>
    /// A journey of ours takes the player off a bench without the getting up the game waits for (#256). Until
    /// then PlayerData.atBench stays true, and the inventory keeps the control it took when it closes.
    /// Both games' "Bench Control" machines have the same states for it, so they do the work themselves.
    /// </summary>
    public static class BenchRest
    {
        public const string Machine = "Bench Control";

        /// <summary>Whether a bench in this state still has the player: he sits, or is on his way up.</summary>
        public static bool Holds(string state, bool atBench)
        {
            switch (state)
            {
                case null: case "":
                case "Idle": case "In Range": case "Inactive": case "Inert":
                case "Regain Control": case "Reactivate":
                    return false;
                // The flag is down already here, but control comes back only at the end.
                case "Wake?": case "Tilt translate": case "Get Off": case "Idle Pause":
                    return true;
                default:
                    return atBench;
            }
        }

        /// <summary>
        /// Lets a bench that has the player go at once. Each state does its work on entry: gravity, rotation, the
        /// flag and the HUD, then control and the pause, then the bench itself. Only the animations are left out.
        /// </summary>
        public static bool GetUp(string state, bool atBench, Action<string> enter)
        {
            if (!Holds(state, atBench)) return false;
            enter("Get Off");
            enter("Regain Control");
            enter("Reactivate");
            return true;
        }
    }
}
