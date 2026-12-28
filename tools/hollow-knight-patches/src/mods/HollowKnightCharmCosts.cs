#if (UNITY_ANDROID && !UNITY_EDITOR) || HOLLOW_KNIGHT_GAMEPLAY_TESTS
namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// CHARM COSTS, and the one place where the costs and the charms of the rows are applied to a save
    /// and taken back from it. The fields are written directly: PlayerData.SetInt writes the save that
    /// is loaded now, which after a change of saves is not the one that has to be put right.
    /// </summary>
    internal static class HollowKnightCharmCosts
    {
        const int Charms = 40;
        static int[] _true;   // the costs of the save while every charm costs nothing

        public static bool Free => _true != null;

        /// <summary>What a charm costs by the save, whatever CHARM COSTS makes of it.</summary>
        public static int Of(global::PlayerData player, int charm) =>
            _true != null ? _true[charm - 1] : HollowKnightInnateCharms.Cost(player, charm);

        /// <returns>True when a charm of a row was put on or taken off.</returns>
        public static bool Tick(global::PlayerData player, bool free, bool charmsPageOpen)
        {
            Maintain(player, free);
            return HollowKnightInnateCharms.Tick(player, charmsPageOpen);
        }

        /// <summary>Gives a save its own charms and costs back, also when another one is loaded already.</summary>
        public static void Leave(global::PlayerData player)
        {
            HollowKnightInnateCharms.ReleaseAll(player);
            Maintain(player, false);
        }

        static void Maintain(global::PlayerData player, bool free)
        {
            if (free == Free) return;
            if (free)
            {
                var costs = new int[Charms];
                for (int charm = 1; charm <= Charms; charm++)
                {
                    costs[charm - 1] = HollowKnightInnateCharms.TrueCost(player, charm);
                    HollowKnightInnateCharms.Put(player, "charmCost_" + charm, 0);
                }
                _true = costs;
            }
            else
            {
                for (int charm = 1; charm <= Charms; charm++)
                    if (!HollowKnightInnateCharms.IsForced(player, charm))
                        HollowKnightInnateCharms.Put(player, "charmCost_" + charm, _true[charm - 1]);
                _true = null;
            }
            player.CalculateNotchesUsed();
        }

        /// <summary>Puts the costs and what the rows changed right in the copy that is saved.</summary>
        public static void Clean(global::PlayerData copy)
        {
            HollowKnightInnateCharms.Clean(copy);
            if (_true == null) return;
            for (int charm = 1; charm <= Charms; charm++)
                HollowKnightInnateCharms.Put(copy, "charmCost_" + charm, _true[charm - 1]);
        }
    }
}
#endif
