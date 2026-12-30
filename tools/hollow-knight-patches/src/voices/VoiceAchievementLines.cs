using System;
using System.Collections.Generic;
using System.Globalization;

namespace DualSouls.Voices
{
    /// <summary>
    /// The recordings that have to be heard for the four achievements about listening (V16, row 52).
    ///
    /// The lists are those of Hallownest Vocalized
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT), its AchievementKeys, without
    /// seven names that no recording has: with them nobody could ever hear everything. They are written
    /// short: "KEY:0-2" is KEY_0, KEY_1 and KEY_2, and "KEY:1,3:0-1" is KEY_1_0, KEY_1_1, KEY_3_0 and KEY_3_1.
    /// </summary>
    static partial class VoiceAchievementLines
    {
        /// <summary>The names in capitals. A new set each time, for the caller to take from.</summary>
        internal static HashSet<string> Of(string achievement)
        {
            switch (achievement)
            {
                case VoiceAchievementBook.Consideration: return Unpack(Speech);
                case VoiceAchievementBook.Ambition: return Unpack(Dreams);
                case VoiceAchievementBook.Chronology: return Unpack(Tablets);
                case VoiceAchievementBook.Acquisition: return Unpack(Things);
                default: return new HashSet<string>();
            }
        }

        static HashSet<string> Unpack(string text)
        {
            var names = new HashSet<string>(StringComparer.Ordinal);
            foreach (string entry in text.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = entry.Split(':');
                if (parts.Length == 1) { names.Add(entry); continue; }
                foreach (int first in Numbers(parts[1]))
                {
                    string name = parts[0] + "_" + first.ToString(CultureInfo.InvariantCulture);
                    if (parts.Length == 2) { names.Add(name); continue; }
                    foreach (int second in Numbers(parts[2]))
                        names.Add(name + "_" + second.ToString(CultureInfo.InvariantCulture));
                }
            }
            return names;
        }

        static IEnumerable<int> Numbers(string ranges)
        {
            foreach (string range in ranges.Split(','))
            {
                string[] ends = range.Split('-');
                int last = int.Parse(ends[ends.Length - 1], CultureInfo.InvariantCulture);
                for (int i = int.Parse(ends[0], CultureInfo.InvariantCulture); i <= last; i++) yield return i;
            }
        }
    }
}
