using System;
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>Lines a boss may shout when one of its state machines enters a state.</summary>
    public sealed class VoiceShoutMoment
    {
        public string Boss, Fsm, State;
        public string[] Keys;
        public float Chance, Wait;
    }

    /// <summary>Lines said one after the other, each a while after the one before has ended.</summary>
    public sealed class VoiceShoutSequence
    {
        public string Boss, Fsm, State;
        public float Wait, Gap;
        /// <summary>Speaker and key by turns.</summary>
        public string[] Lines;
    }

    /// <summary>A line at a share of the boss's full health.</summary>
    public struct VoiceHealthMark
    {
        public readonly float Share;
        public readonly string Key;
        public VoiceHealthMark(float share, string key) { Share = share; Key = key; }
    }

    /// <summary>
    /// What bosses shout without the Dream Nail, and when (V10, rows 31 to 33).
    ///
    /// Bosses, states, waits, chances and marks come from Hallownest Vocalized's AutomaticBossDialogue
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT). Names are those of the
    /// game's objects, without the number a copy gets.
    /// </summary>
    public static class VoiceBossLines
    {
        public const int MostRandomLines = 3;

        sealed class FixedMarks
        {
            public string Scene;
            public VoiceHealthMark[] Marks;
        }

        sealed class RandomLines
        {
            public string[] Keys;
            public bool NeedsDreamNail;
        }

        public static readonly VoiceShoutMoment[] Moments =
        {
            Moment("False Knight New", "FalseyControl", "Start Fall", 1f, 5f, "FALSE_KNIGHT_1"),
            Moment("False Knight New", "FalseyControl", "Recover", 1f, 1f, "FALSE_KNIGHT_2", "FALSE_KNIGHT_3"),
            Moment("False Knight Dream", "FalseyControl", "Start Fall", 1f, 5f, "FALSE_KNIGHT_D_1"),
            Moment("False Knight Dream", "FalseyControl", "Recover", 1f, 1f, "FALSE_KNIGHT_D_2", "FALSE_KNIGHT_D_3"),
            Moment("Jar Collector", "Control", "Slam", 0.4f, 0f, Numbered("JAR_COLLECTOR", 3)),
            Moment("Dream Mage Lord Phase2", "Mage Lord 2", "Music", 1f, 0f, "MAGELORD_D_1"),
            Moment("Grey Prince", "Control", "Jump", 0.2f, 0f, Numbered("GREY_PRINCE", 5)),
            Moment("Grey Prince", "Control", "Spit Dir", 0.2f, 0f, Numbered("GREY_PRINCE", 5)),
            Moment("Absolute Radiance", "Control", "Set Arena 1", 1f, 5f, "RADIANCE_1"),
            Moment("Absolute Radiance", "Phase Control", "Set Phase 2", 1f, 0f, "RADIANCE_2"),
            Moment("Absolute Radiance", "Control", "Rage1 Tele", 1f, 0f, "RADIANCE_3"),
            Moment("Absolute Radiance", "Control", "Tendrils1", 1f, 0f, "RADIANCE_4"),
            Moment("Absolute Radiance", "Control", "Arena 2 Start", 1f, 2f, "RADIANCE_5"),
            Moment("Absolute Radiance", "Control", "Scream", 1f, 5f, "RADIANCE_6"),
            Moment("Radiance", "Control", "Set Arena 1", 1f, 5f, "RADIANCE_1"),
            Moment("Radiance", "Phase Control", "Set Phase 2", 1f, 0f, "RADIANCE_2"),
            Moment("Radiance", "Control", "Rage1 Tele", 1f, 0f, "RADIANCE_3"),
            Moment("Radiance", "Control", "Tendrils1", 1f, 0f, "RADIANCE_4"),
            Moment("Radiance", "Control", "Arena 2 Start", 1f, 2f, "RADIANCE_5"),
            Moment("Radiance", "Control", "Ascend Tele", 1f, 5f, "RADIANCE_6"),
        };

        public static readonly VoiceShoutSequence[] Sequences =
        {
            new VoiceShoutSequence
            {
                Boss = "Oro", Fsm = "nailmaster", State = "Death Start", Wait = 10f, Gap = 0.5f,
                Lines = new[] { "Mato", "MATO_1", "Oro", VoiceDreamNailLines.OroOtherKey, "Mato", "MATO_2" },
            },
            new VoiceShoutSequence
            {
                Boss = "Dung Defender", Fsm = "Dung Defender", State = "Wake", Wait = 5f, Gap = 4f,
                Lines = new[]
                {
                    "Dung Defender", "DUNG_DEF_1", "Dung Defender", "DUNG_DEF_2", "Dung Defender", "DUNG_DEF_3",
                },
            },
        };

        static readonly Dictionary<string, FixedMarks> Fixed = new Dictionary<string, FixedMarks>(StringComparer.Ordinal)
        {
            { "Dream Mage Lord", Marks(null, new VoiceHealthMark(2f / 3f, "MAGELORD_D_2"), new VoiceHealthMark(1f / 3f, "MAGELORD_D_3")) },
            { "Hornet Boss 1", Marks("Fungus1_04_boss", Quarters("HORNET_GREENPATH")) },
            { "Hornet Boss 2", Marks("GG_Hornet_2", Quarters("HORNET_GG")) },
            { "Oro", Marks(null, new VoiceHealthMark(0.3f, "ORO_1")) },
        };

        static readonly Dictionary<string, RandomLines> Random = new Dictionary<string, RandomLines>(StringComparer.Ordinal)
        {
            { "Hive Knight", Lines(true, Numbered("HIVE_KNIGHT", 3)) },
            { "Mawlek Body", Lines(true, Numbered("MAWLEK", 3)) },
            { "Mawlek Col", Lines(true, Numbered("MAWLEK", 3)) },
            { "Fluke Mother", Lines(true, Numbered("FLUKEMOTHER", 3)) },
            { "Lobster", Lines(true, Numbered("GENERIC", 8)) },
            { "Giant Fly", Lines(true, Numbered("GRUZMOTHER", 3)) },
            { "Giant Fly Col", Lines(true, Numbered("GRUZMOTHER", 3)) },
            { "Mega Moss Charger", Lines(true, Numbered("GENERIC", 8)) },
            { "Mage Knight", Lines(true, Numbered("MAGE_KNIGHT", 3)) },
            { "Mega Jellyfish", Lines(true, Numbered("MEGAJELLYFISH", 3)) },
            { "Mega Jellyfish GG", Lines(true, Numbered("MEGAJELLYFISH", 3)) },
            { "Mega Zombie Beam Miner", Lines(false, Numbered("ZOMBIE_MEGA_MINER", 3)) },
            { "Lancer", Lines(false, Numbered("ZOMBIE", 10)) },
            { "Sly Boss", Lines(false, Numbered("SLY", 3)) },
            { "Grimm Boss", Lines(false, Numbered("GRIMM", 3), Numbered("GRIMM_GG", 3)) },
            { "Nightmare Grimm Boss", Lines(false, Numbered("NIGHTMARE_GRIMM", 3), Numbered("NIGHTMARE_GRIMM_GG", 3)) },
            { "Sheo Boss", Lines(false, Numbered("SHEO", 3)) },
            { "Mantis Traitor Lord", Lines(false, Numbered("MANTIS_TRAITOR", 3)) },
            { "Zote Boss", Lines(false, Numbered("ZOTE", 3)) },
        };

        public static IEnumerable<string> BossesWithRandomLines { get { return Random.Keys; } }

        /// <summary>"Mega Zombie Beam Miner (1)" and "Lancer(Clone)" without the bracket; a number of its own stays.</summary>
        public static string BossName(string objectName)
        {
            if (string.IsNullOrEmpty(objectName)) return "";
            int bracket = objectName.IndexOf('(');
            return (bracket < 0 ? objectName : objectName.Substring(0, bracket)).Trim();
        }

        /// <summary>Every key a boss can say at a health mark.</summary>
        public static List<string> KeysAtMarks(string boss)
        {
            var keys = new List<string>();
            FixedMarks marks;
            if (Fixed.TryGetValue(boss, out marks))
                foreach (VoiceHealthMark mark in marks.Marks) keys.Add(mark.Key);
            RandomLines lines;
            if (Random.TryGetValue(boss, out lines)) keys.AddRange(lines.Keys);
            return keys;
        }

        public static IEnumerable<string> BossesWithFixedMarks { get { return Fixed.Keys; } }

        /// <summary>
        /// The marks of one fight, or null for an enemy without any. Random lines are drawn anew each
        /// time, no line twice, at even shares of the boss's health.
        /// </summary>
        public static VoiceHealthMark[] MarksFor(string boss, string scene, Func<int, int> random, out bool needsDreamNail)
        {
            needsDreamNail = false;
            FixedMarks marks;
            if (Fixed.TryGetValue(boss, out marks))
                return marks.Scene == null || marks.Scene == scene ? marks.Marks : null;
            RandomLines lines;
            if (!Random.TryGetValue(boss, out lines)) return null;
            needsDreamNail = lines.NeedsDreamNail;
            var left = new List<string>(lines.Keys);
            var drawn = new VoiceHealthMark[Math.Min(left.Count, MostRandomLines)];
            for (int i = 0; i < drawn.Length; i++)
            {
                int pick = random(left.Count);
                drawn[i] = new VoiceHealthMark((i + 1f) / (drawn.Length + 1f), left[pick]);
                left.RemoveAt(pick);
            }
            return drawn;
        }

        /// <summary>Row 34: the shouts have a setting of their own and come with the Dream Nail's too.</summary>
        public static bool Allowed(bool bossShouts, bool dreamNail) { return bossShouts || dreamNail; }

        static VoiceShoutMoment Moment(string boss, string fsm, string state, float chance, float wait, params string[] keys)
        {
            return new VoiceShoutMoment { Boss = boss, Fsm = fsm, State = state, Keys = keys, Chance = chance, Wait = wait };
        }

        static FixedMarks Marks(string scene, params VoiceHealthMark[] marks)
        {
            return new FixedMarks { Scene = scene, Marks = marks };
        }

        static VoiceHealthMark[] Quarters(string key)
        {
            return new[]
            {
                new VoiceHealthMark(0.75f, key + "_1"), new VoiceHealthMark(0.5f, key + "_2"), new VoiceHealthMark(0.25f, key + "_3"),
            };
        }

        static RandomLines Lines(bool needsDreamNail, params string[][] keys)
        {
            var all = new List<string>();
            foreach (string[] some in keys) all.AddRange(some);
            return new RandomLines { Keys = all.ToArray(), NeedsDreamNail = needsDreamNail };
        }

        static string[] Numbered(string key, int count)
        {
            var keys = new string[count];
            for (int i = 0; i < count; i++) keys[i] = key + "_" + (i + 1);
            return keys;
        }
    }

    /// <summary>
    /// Follows one boss's health and says which line is due. It reads the health the game shows, so it
    /// does not matter what lowered it. A hit that passes several marks gives the lowest one only.
    /// </summary>
    public sealed class VoiceBossHealth
    {
        readonly VoiceHealthMark[] _marks;
        int _full, _last;

        public VoiceBossHealth(VoiceHealthMark[] marks, int health)
        {
            _marks = marks;
            _full = _last = health;
        }

        /// <summary>The key of the line to say now, or null.</summary>
        public string Update(int health)
        {
            if (health == _last) return null;
            // Health scaled after the start, or a second phase with more of it.
            if (health > _full) _full = health;
            string due = null;
            float lowest = float.MaxValue;
            foreach (VoiceHealthMark mark in _marks)
            {
                float at = mark.Share * _full;
                if (_last <= at || health > at || mark.Share >= lowest) continue;
                lowest = mark.Share;
                due = mark.Key;
            }
            _last = health;
            return due;
        }
    }
}
