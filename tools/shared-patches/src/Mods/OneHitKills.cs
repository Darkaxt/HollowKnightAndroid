using System.Runtime.CompilerServices;

namespace DualSouls.Mods
{
    public enum OneHitMode { Off, Regular, BossesToo }

    /// <summary>
    /// ONE-HIT KILLS for both games: regular enemies, or bosses too. An enemy is judged by the health it
    /// has at the first hit, so a boss that was beaten down below the limit stays a boss (#161).
    /// </summary>
    public static class OneHitKills
    {
        /// <summary>From this much health an enemy counts as a boss, as for BOSS RETRY.</summary>
        public const int BossHealth = 200;
        // Above any enemy's health, and far from an overflow when the game multiplies it.
        const int Lethal = 999999;

        sealed class Judged { public bool Boss; }

        static OneHitMode _mode;
        static ConditionalWeakTable<object, Judged> _judged = new ConditionalWeakTable<object, Judged>();

        public static OneHitMode Mode
        {
            get { return _mode; }
            set
            {
                if (_mode != value || value == OneHitMode.Off) _judged = new ConditionalWeakTable<object, Judged>();
                _mode = value;
            }
        }

        public static OneHitMode Parse(string value)
        {
            return value == "on" ? OneHitMode.Regular : value == "bosses_too" ? OneHitMode.BossesToo : OneHitMode.Off;
        }

        public static string Value(OneHitMode mode)
        {
            return mode == OneHitMode.Regular ? "on" : mode == OneHitMode.BossesToo ? "bosses_too" : "off";
        }

        /// <summary>The damage a hit does to this enemy with the row as it is set.</summary>
        public static int Damage(object enemy, int health, int damage)
        {
            if (_mode == OneHitMode.Off || damage <= 0 || damage >= Lethal) return damage;
            Judged known;
            if (!_judged.TryGetValue(enemy, out known))
            {
                known = new Judged { Boss = health >= BossHealth };
                _judged.Add(enemy, known);
            }
            return known.Boss && _mode != OneHitMode.BossesToo ? damage : Lethal;
        }
    }
}
