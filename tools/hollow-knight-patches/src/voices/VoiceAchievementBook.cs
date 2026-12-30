using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace DualSouls.Voices
{
    public sealed class VoiceAchievement
    {
        /// <summary>The name it is awarded by, its title, what it asks for, and its picture in voices/extras.</summary>
        public readonly string Key, Title, Text, Picture;
        /// <summary>The list says only that there is one until it is awarded.</summary>
        public readonly bool Hidden;

        internal VoiceAchievement(string key, string title, string text, string picture, bool hidden)
        {
            Key = key;
            Title = title;
            Text = text;
            Picture = picture;
            Hidden = hidden;
        }
    }

    /// <summary>
    /// The achievements of the voices, what was heard for them and what was awarded (V16, row 52).
    ///
    /// Names, texts and conditions come from Hallownest Vocalized
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT). Two of its achievements cannot
    /// be earned there either and are not here.
    ///
    /// All of it is in a file of our own and in no save, so it counts for every save. The game's achievements,
    /// its shared data and the record for Steam never hear of these. The file only grows, a line at a time:
    /// "heard NAME ." and "award KEY .". The dot tells a whole line from one that a crash cut short.
    /// </summary>
    public sealed class VoiceAchievementBook
    {
        public const string FileName = "achievements.txt";
        public const string Consideration = "Consideration", Ambition = "Ambition";
        public const string Chronology = "Chronology", Acquisition = "Acquisition";
        public const string Compendium = "CompendiumVocalization";
        public const string Aluba = "AlubafarDreamnail";
        const string HeardLine = "heard ", AwardLine = "award ", End = " .";

        /// <summary>In the order of the list.</summary>
        public static readonly VoiceAchievement[] All =
        {
            new VoiceAchievement("DisdainGrub", "Disdain", "Read the dreams of a particularly ungrateful Grub.", "Distain", true),
            new VoiceAchievement("KindnessPaleLurker", "Kindness", "Show the Pale Lurker a new perspective on life.", "Kindness", true),
            new VoiceAchievement(Aluba, "Alubafar", "Listen to what an Aluba has to say", "Alubafar", true),
            new VoiceAchievement(Compendium, "Compendium Vocalization", "Listen to every line of vocalized dialogue in Hallownest.", "Full_compendium", false),
            new VoiceAchievement(Consideration, "Consideration", "Listen to every word of Hallownest\u2019s living inhabitants.", "All_Dialogue", false),
            new VoiceAchievement(Ambition, "Ambition", "Uncover every dream, of bug and spirit alike.", "All_Dreams", false),
            new VoiceAchievement(Chronology, "Chronology", "Find every lore tablet buried under this dead Kingdom.", "All_Lore_Tablets", false),
            new VoiceAchievement(Acquisition, "Acquisition", "Review every item and journal entry there is to acquire.", "All_Items_and_Journal", false),
        };

        static readonly string[] Listening = { Consideration, Ambition, Chronology, Acquisition };

        readonly string _path;
        readonly HashSet<string> _awarded = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>What is still to be heard, by achievement.</summary>
        readonly Dictionary<string, HashSet<string>> _missing = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
        readonly Dictionary<string, int> _total = new Dictionary<string, int>(StringComparer.Ordinal);
        /// <summary>Lines that could not be written yet.</summary>
        readonly StringBuilder _unwritten = new StringBuilder();

        /// <summary>Why the file could not be read or written the last time; null when all is well.</summary>
        public string Problem { get; private set; }

        public VoiceAchievementBook(string path)
        {
            _path = path;
            Forget();
            try
            {
                if (File.Exists(path)) foreach (string line in File.ReadAllLines(path)) Keep(line);
            }
            catch (Exception e) { Problem = e.GetType().Name + ": " + e.Message; }
        }

        /// <summary>By its key, or by the title the player sees; null for any other name.</summary>
        public static VoiceAchievement Find(string name)
        {
            foreach (VoiceAchievement one in All)
                if (string.Equals(one.Key, name, StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(one.Title, name, StringComparison.OrdinalIgnoreCase)) return one;
            return null;
        }

        public static VoiceAchievement ByKey(string key)
        {
            foreach (VoiceAchievement one in All) if (one.Key == key) return one;
            return null;
        }

        /// <summary>The game looks its texts up; ours are their own keys. Null when it is none of ours.</summary>
        public static string TextOf(string key)
        {
            foreach (VoiceAchievement one in All) if (one.Title == key || one.Text == key) return key;
            return null;
        }

        void Forget()
        {
            _awarded.Clear();
            foreach (string key in Listening)
            {
                _missing[key] = VoiceAchievementLines.Of(key);
                _total[key] = _missing[key].Count;
            }
        }

        void Keep(string line)
        {
            if (!line.EndsWith(End, StringComparison.Ordinal)) return;
            if (line.StartsWith(HeardLine, StringComparison.Ordinal))
            {
                string name = Between(line, HeardLine);
                foreach (HashSet<string> set in _missing.Values) set.Remove(name);
            }
            else if (line.StartsWith(AwardLine, StringComparison.Ordinal))
            {
                VoiceAchievement one = ByKey(Between(line, AwardLine));
                if (one != null) _awarded.Add(one.Key);
            }
        }

        static string Between(string line, string start)
        {
            int length = line.Length - start.Length - End.Length;
            return length > 0 ? line.Substring(start.Length, length) : "";
        }

        public bool Has(string key) { return key != null && _awarded.Contains(key); }

        /// <summary>True the first time only.</summary>
        public bool Award(string name)
        {
            VoiceAchievement one = Find(name);
            if (one == null || !_awarded.Add(one.Key)) return false;
            Write(AwardLine + one.Key);
            return true;
        }

        /// <summary>A recording is being heard. The achievements it completes, each once; mostly none.</summary>
        public List<VoiceAchievement> LineHeard(string recording)
        {
            var completed = new List<VoiceAchievement>();
            if (string.IsNullOrEmpty(recording)) return completed;
            string name = recording.ToUpperInvariant();
            bool first = false;
            foreach (HashSet<string> set in _missing.Values) first |= set.Remove(name);
            if (first) Write(HeardLine + name);

            bool all = true;
            foreach (string key in Listening)
            {
                if (_missing[key].Count == 0 && Award(key)) completed.Add(ByKey(key));
                all &= Has(key);
            }
            if (all && Award(Compendium)) completed.Add(ByKey(Compendium));
            return completed;
        }

        /// <summary>For tests: everything can be heard and awarded again.</summary>
        public void Reset()
        {
            Forget();
            _unwritten.Length = 0;
            try
            {
                if (!string.IsNullOrEmpty(_path)) File.Delete(_path);
                Problem = null;
            }
            catch (Exception e) { Problem = e.GetType().Name + ": " + e.Message; }
        }

        // What cannot be written now goes with the next line. It counts all the same until the game is closed.
        void Write(string line)
        {
            // Starts on a line of its own even after one that a crash cut short.
            _unwritten.Append('\n').Append(line).Append(End).Append('\n');
            if (string.IsNullOrEmpty(_path)) return;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(_path));
                File.AppendAllText(_path, _unwritten.ToString(), new UTF8Encoding(false));
                _unwritten.Length = 0;
                Problem = null;
            }
            catch (Exception e) { Problem = e.GetType().Name + ": " + e.Message; }
        }

        public string Describe()
        {
            var text = new StringBuilder("achievements:");
            foreach (VoiceAchievement one in All)
            {
                text.Append("\n  ").Append(one.Key).Append(Has(one.Key) ? " awarded" : " open");
                if (_total.ContainsKey(one.Key))
                    text.Append(" heard=").Append(_total[one.Key] - _missing[one.Key].Count).Append('/').Append(_total[one.Key]);
            }
            if (Problem != null) text.Append("\nproblem: ").Append(Problem);
            return text.ToString();
        }
    }
}
