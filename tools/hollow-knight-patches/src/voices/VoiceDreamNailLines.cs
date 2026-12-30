using System;
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>
    /// Which recording belongs to an enemy's thought (V9, rows 24 to 29).
    ///
    /// Groups, names and the way an enemy is told apart come from Hallownest Vocalized's
    /// DreamNailDialogue (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public static class VoiceDreamNailLines
    {
        public const string StorePrefix = "dream.";
        public const string TextSheet = "Enemy Dreams";
        public const string MaceKey = "FK_MACE_1";
        public const int MaceLines = 4;
        public const string OroOtherKey = "ORO_ALT_2";
        public const string OroUsualKey = "ORO_2";
        const int MostVoices = 64;

        static readonly Dictionary<string, string> Groups = BuildGroups();

        public static IEnumerable<string> GroupedEnemies { get { return Groups.Keys; } }

        /// <summary>"Zombie Runner (3)" and "Hornet Boss 1" without what follows the first digit or bracket.</summary>
        public static string EnemyName(string objectName)
        {
            if (string.IsNullOrEmpty(objectName)) return "";
            int start = 0;
            while (start < objectName.Length && IsNumbering(objectName[start])) start++;
            int end = start;
            while (end < objectName.Length && !IsNumbering(objectName[end])) end++;
            return objectName.Substring(start, end - start).Trim();
        }

        static bool IsNumbering(char c) { return (c >= '0' && c <= '9') || c == '(' || c == ')'; }

        public static string VoiceGroup(string enemyName)
        {
            string group;
            return enemyName != null && Groups.TryGetValue(enemyName, out group) ? group : enemyName;
        }

        /// <summary>The same enemy after a reload: its room and the names from itself up to its topmost parent.</summary>
        public static string EnemyId(string scene, IEnumerable<string> namesUpwards)
        {
            return scene + ":" + string.Join("/", new List<string>(namesUpwards).ToArray());
        }

        /// <summary>
        /// The recording of a thought, or null. An enemy keeps the voice it got; where a thought has
        /// fewer voices than that number, it takes the same one of those every time.
        /// </summary>
        public static string Resolve(
            string objectName, string enemyId, string key,
            Func<string, bool> has, Func<string, string> get, Action<string, string> set, Func<int, int> random)
        {
            string group = VoiceGroup(EnemyName(objectName));
            if (string.IsNullOrEmpty(group) || string.IsNullOrEmpty(key)) return null;
            string line = "$" + group + "$_" + key + "_0_";
            int voices = 0;
            while (voices < MostVoices && has(line + (voices + 1))) voices++;
            if (voices == 0) return null;

            int voice;
            if (!int.TryParse(get(StorePrefix + enemyId), out voice) || voice < 1)
            {
                voice = random(voices) + 1;
                set(StorePrefix + enemyId, voice.ToString(System.Globalization.CultureInfo.InvariantCulture));
            }
            return line + ((voice - 1) % voices + 1);
        }

        /// <summary>Row 27: the bug on the mace has one text and four recordings of it. Null for any other key.</summary>
        public static string MaceRecording(string key, Func<int, int> random)
        {
            return key == MaceKey ? "$Mace Head Bug$_FK_MACE_" + (random(MaceLines) + 1) + "_0_1" : null;
        }

        /// <summary>Row 28: Oro's other delivery has no text of its own.</summary>
        public static string TextKey(string key) { return key == OroOtherKey ? OroUsualKey : key; }

        /// <summary>
        /// Row 29. Compared with the moment it began to speak: a boss may speak while it already counts as
        /// beaten, or before it is shown.
        /// </summary>
        public static bool HasGone(bool exists, bool active, bool dead, bool wasActive, bool wasDead)
        {
            return !exists || (wasActive && !active) || (!wasDead && dead);
        }

        static Dictionary<string, string> BuildGroups()
        {
            var groups = new Dictionary<string, string>(StringComparer.Ordinal);
            void Add(string group, string enemies)
            {
                foreach (string enemy in enemies.Split('|')) groups[enemy] = group;
            }
            Add("GB1",
                "Crawler|Climber|Buzzer|Spitter|Hatcher|Roller|Mosquito|Fat Fly|Acid Walker|Acid Flyer|" +
                "Ceiling Dropper|Flip Hopper|Inflater|Mines Crawler|Crystal Flyer|Baby Centipede|" +
                "Centipede Hatcher|Tiny Spider|Spider Mini|Super Spitter|Hopper|Grass Hopper|" +
                "Colosseum_Armoured_Roller|Blobble|Colosseum Grass Hopper|Colosseum_Armoured_Mosquito|" +
                "Spawn Roller v|Spitter R|Buzzer R|Roller R|Super Spitter Col|Buzzer Col|Ceiling Dropper Col|" +
                "Baby Centipede Spawner|Super Spitter R|Colosseum_Armoured_Roller R|Colosseum_Armoured_Mosquito R");
            Add("GB2", "Worm|Big Centipede|Crystal Crawler|Blow Fly|Giant Hopper|Big Centipede Col");
            Add("GH",
                "Zombie Runner|Zombie Hornhead|Zombie Leaper|Zombie Barger|Zombie Shield|Zombie Guard|" +
                "Garden Zombie|Zombie Fungus A|Zombie Fungus B|Zombie Runner Sp|Zombie Hornhead Sp");
            return groups;
        }
    }
}
