#if (UNITY_ANDROID && !UNITY_EDITOR) || HOLLOW_KNIGHT_GAMEPLAY_TESTS
namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// CHARM COSTS, and the one place where the costs and the charms of the rows are applied to a save
    /// and taken back from it. The fields are written directly: PlayerData.SetInt writes the save that
    /// is loaded now, which after a change of saves is not the one that has to be put right.
    ///
    /// The game changes two costs itself while every charm is free: Kingsoul, 5, becomes Void Heart, 0,
    /// and Grimmchild, 2, becomes Carefree Melody, 3. What it writes is the save's true cost from then on.
    /// </summary>
    internal static class HollowKnightCharmCosts
    {
        const int Charms = 40, Royal = 36, Grimm = 40;
        static int[] _true;   // the costs of the save while every charm costs nothing

        public static bool Free => _true != null;

        /// <summary>What a charm costs by the save, whatever CHARM COSTS makes of it.</summary>
        public static int Of(global::PlayerData player, int charm)
        {
            int written = HollowKnightInnateCharms.Cost(player, charm);
            if (_true == null || written != 0) return written;   // the game wrote it, as we only write 0
            return charm == Royal && player.royalCharmState > 3 ? 0 : _true[charm - 1];
        }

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
            if (free && Free)
            {
                if (player.charmCost_36 == 0 && player.charmCost_40 == 0) return;
                TakeOver(player, Royal);
                TakeOver(player, Grimm);
            }
            else if (free == Free) return;
            else if (free)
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
                        HollowKnightInnateCharms.Put(player, "charmCost_" + charm, Of(player, charm));
                _true = null;
            }
            player.CalculateNotchesUsed();
        }

        static void TakeOver(global::PlayerData player, int charm)
        {
            _true[charm - 1] = Of(player, charm);
            HollowKnightInnateCharms.Put(player, "charmCost_" + charm, 0);
        }

        /// <summary>Puts the costs and what the rows changed right in the copy that is saved.</summary>
        public static void Clean(global::PlayerData copy)
        {
            HollowKnightInnateCharms.Clean(copy);
            if (_true == null) return;
            for (int charm = 1; charm <= Charms; charm++)
                HollowKnightInnateCharms.Put(copy, "charmCost_" + charm, Of(copy, charm));
        }
    }
}
#endif
