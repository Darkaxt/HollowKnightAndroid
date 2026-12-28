#if (UNITY_ANDROID && !UNITY_EDITOR) || HOLLOW_KNIGHT_GAMEPLAY_TESTS
using System;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// UNLIMITED NOTCHES: the game sees 99 while the save keeps its own count. Whoever reads or edits
    /// that count while the row is on does it here, as the field only holds the 99.
    /// </summary>
    internal static class HollowKnightNotches
    {
        const int Plenty = 99;
        static global::PlayerData _player;
        static int _true;

        public static bool Held(global::PlayerData player) => player != null && ReferenceEquals(_player, player);

        /// <summary>The count by the save. A notch that the game added since the last look is part of it.</summary>
        public static int Of(global::PlayerData player) => Held(player) ? Known(player) : player.charmSlots;

        /// <summary>An edit of the save, which stays when the row goes off.</summary>
        public static void Set(global::PlayerData player, int count)
        {
            if (Held(player)) { _true = count; player.charmSlots = Plenty; }
            else player.charmSlots = count;
        }

        public static void Tick(global::PlayerData player, bool unlimited)
        {
            if (unlimited)
            {
                Set(player, Hold(player));
                player.overcharmed = false;
            }
            else Leave(player);
        }

        /// <summary>Gives a save its own count back.</summary>
        public static void Leave(global::PlayerData player)
        {
            if (!Held(player)) return;
            player.charmSlots = Known(player);
            _player = null;
            player.CalculateNotchesUsed();
        }

        /// <summary>Puts the count right in the copy of the held save that is written.</summary>
        public static void Clean(global::PlayerData copy) { copy.charmSlots = Known(copy); }

        static int Hold(global::PlayerData player)
        {
            int count = Of(player);
            _player = player;
            return count;
        }

        static int Known(global::PlayerData player) => _true + Math.Max(0, player.charmSlots - Plenty);
    }
}
#endif
