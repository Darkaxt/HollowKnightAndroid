using System;

namespace HollowKnightPatches.Lower
{
    /// <summary>
    /// Which picture an item has for what the player owns, where the game leaves the
    /// choice to the inventory pane's machines or a component. A picture is named
    /// "object&gt;machine&gt;state", as in the skins' table.
    /// </summary>
    public static class HkItemArt
    {
        const string Equipment = "Equipment>Build Equipment List>";

        /// <summary>The Shade Cloak; null for the Mothwing Cloak, which is the object's own picture.</summary>
        public static string Cloak(bool shade) { return shade ? Equipment + "Dash" : null; }

        public static string MapQuill(bool map, bool quill)
        {
            return Equipment + (map && quill ? "Map and Quill" : quill ? "Quill" : "Map");
        }

        /// <summary>The spell on this object of the pane; null while it is not learnt.</summary>
        public static string Spell(string item, int level)
        {
            return level <= 0 ? null : item + ">Check Active>" + (level >= 2 ? "Lv 2" : "Lv 1");
        }

        public enum Tuner { Normal, NewBoss, AllBosses }

        /// <summary>The God Tuner. allUnlocked is only asked when it decides.</summary>
        public static Tuner GodTuner(bool bossRush, bool newStatue, Func<bool> allUnlocked)
        {
            if (bossRush || allUnlocked()) return Tuner.AllBosses;
            return newStatue ? Tuner.NewBoss : Tuner.Normal;
        }
    }
}
