using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DualSouls.Saves
{
    /// <summary>
    /// Writes down which achievements were earned in play, and in what kind of save, for the launcher to send
    /// to Steam. The game's own list cannot serve for that: it does not say how an achievement got there.
    ///
    /// One line per award, "award name slot state save account time .". The state is what SaveMarks says of the
    /// save at that moment. For an unknown one the save's hash is kept, and a line "save before after ." for
    /// each write that follows it, so that the player's later answer about a save is found to be about this one.
    /// The dot tells a whole line from one that a crash cut short.
    ///
    /// The launcher hands over which account plays and what that account has. Those names show as unlocked in
    /// the game's list, but nothing is written into the player's files for them.
    /// </summary>
    public static class EarnedAchievements
    {
        public const string Folder = "dualsouls-achievements";
        public const string AccountSuffix = "-account.txt";
        public const string Unknown = "unknown";
        const string None = "-", End = " .";

        static readonly object Gate = new object();
        static readonly HashSet<string> OnAccount = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        static readonly HashSet<string> Recorded = new HashSet<string>(StringComparer.Ordinal);
        /// <summary>Hashes of unknown saves with an award and of what was written over them, each with the first one.</summary>
        static readonly Dictionary<string, string> Waiting = new Dictionary<string, string>(StringComparer.Ordinal);
        static string _file;
        static string _account = None;
        static int _checking, _awardingAll;
        /// <summary>What a check at a bench adds to the file, all at once at its end: the lines, and the awards in them.</summary>
        static readonly List<string> Lines = new List<string>(), Ids = new List<string>();

        public static Action<string> Problem;

        /// <param name="file">Where the lines go.</param>
        /// <param name="accountFile">What the launcher handed over; it may be missing.</param>
        public static void Configure(string file, string accountFile)
        {
            lock (Gate)
            {
                _file = file;
                _account = None;
                _checking = _awardingAll = 0;
                Lines.Clear();
                Ids.Clear();
                OnAccount.Clear();
                Recorded.Clear();
                Waiting.Clear();
                if (file == null) return;
                try
                {
                    if (File.Exists(accountFile)) ReadAccount(File.ReadAllLines(accountFile));
                }
                catch (Exception e) { Report("the account's achievements", e); }
                try
                {
                    if (File.Exists(file)) foreach (string line in File.ReadAllLines(file)) Keep(line);
                }
                catch (Exception e) { Report("the earlier awards", e); }
            }
        }

        static void ReadAccount(string[] lines)
        {
            foreach (string line in lines)
            {
                string[] words = line.Split(' ');
                if (words.Length != 2 || words[1].Length == 0) continue;
                if (words[0] == "account") _account = words[1];
                else if (words[0] == "unlocked") OnAccount.Add(words[1]);
            }
        }

        static void Keep(string line)
        {
            string[] words = line.Split(' ');
            if (words[words.Length - 1] != ".") return;
            if (words.Length == 8 && words[0] == "award")
            {
                Recorded.Add(Id(words[1], words[2], words[3], words[4], words[5]));
                if (words[3] == Unknown && words[4] != None) Follow(words[4], words[4]);
            }
            else if (words.Length == 4 && words[0] == "save" && Waiting.ContainsKey(words[1])) Follow(words[2], words[1]);
        }

        static void Follow(string hash, string from)
        {
            string first;
            if (!Waiting.ContainsKey(hash)) Waiting.Add(hash, Waiting.TryGetValue(from, out first) ? first : from);
        }

        /// <summary>One award of a save is enough. Another unknown save has its own, as an answer about one says nothing of the other.</summary>
        static string Id(string name, string slot, string state, string hash, string account)
        {
            string first;
            if (state != Unknown) hash = None;
            else if (Waiting.TryGetValue(hash, out first)) hash = first;
            return name + " " + slot + " " + state + " " + hash + " " + account;
        }

        /// <summary>
        /// Woven into the game's award call, behind its own checks whether the achievement can be had here. The
        /// game asks after this whether it is unlocked already, so an honest award after "award all" is noticed.
        /// Returns whether the game goes on with the award. Never throws.
        /// </summary>
        public static bool Awarding(string name)
        {
            try
            {
                lock (Gate)
                {
                    if (_file == null || string.IsNullOrEmpty(name) || _awardingAll != 0) return true;
                    // Asked for again at every rest. As on the PC, one the account has stays quiet.
                    if (_checking != 0 && OnAccount.Contains(name)) return false;
                }
                if (name.IndexOfAny(new[] { ' ', '\t', '\r', '\n' }) >= 0) return true;
                int slot;
                string state, hash;
                if (!SaveMarks.TryNow(out slot, out state, out hash)) return true;
                lock (Gate) Record(name, slot.ToString(CultureInfo.InvariantCulture), state ?? Unknown, hash ?? None);
            }
            catch (Exception e) { Report("the award of " + name, e); }
            return true;
        }

        static void Record(string name, string slot, string state, string hash)
        {
            string id = Id(name, slot, state, hash, _account);
            if (Recorded.Contains(id)) return;
            long time = (long)(DateTime.UtcNow - new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc)).TotalSeconds;
            Append("award " + name + " " + slot + " " + state + " " + hash + " " + _account + " " + time.ToString(CultureInfo.InvariantCulture));
            Recorded.Add(id);
            if (_checking != 0) Ids.Add(id);
            if (state == Unknown && hash != None) Follow(hash, hash);
        }

        /// <summary>Whether a save that is written over can be one with an award whose state is unknown.</summary>
        internal static bool Follows
        {
            get { lock (Gate) return Waiting.Count != 0; }
        }

        /// <summary>An unknown save was written over with one that is unknown too. Never throws.</summary>
        internal static void SaveWritten(string before, string after)
        {
            try
            {
                lock (Gate)
                {
                    if (_file == null || before == null || !Waiting.ContainsKey(before) || Waiting.ContainsKey(after)) return;
                    Append("save " + before + " " + after);
                    Follow(after, before);
                }
            }
            catch (Exception e) { Report("a save with awards", e); }
        }

        /// <summary>
        /// Woven around the game's check of everything the save has reached, which Hollow Knight makes at every
        /// rest on a bench. Some achievements are awarded nowhere else, so they count like any other.
        /// </summary>
        public static void BeforeCheck() { lock (Gate) _checking++; }

        /// <summary>Never throws. What could not be written is tried again at the next rest.</summary>
        public static void AfterCheck()
        {
            lock (Gate)
            {
                if (_checking == 0 || --_checking != 0) return;
                try
                {
                    if (Lines.Count != 0) Write(string.Concat(Lines.ToArray()));
                }
                catch (Exception e)
                {
                    foreach (string id in Ids) Recorded.Remove(id);
                    Report("the awards of a rest", e);
                }
                Lines.Clear();
                Ids.Clear();
            }
        }

        /// <summary>Woven around the game's own "award all", which it also runs at a rest when the save says so. Nothing is earned by it.</summary>
        public static void BeforeAwardAll() { lock (Gate) _awardingAll++; }

        public static void AfterAwardAll() { lock (Gate) if (_awardingAll > 0) _awardingAll--; }

        /// <summary>Woven in front of the game's question for its own list.</summary>
        public static bool ShowUnlocked(string name)
        {
            lock (Gate) return name != null && OnAccount.Contains(name);
        }

        /// <summary>
        /// Woven in the place of a question whether an award is needed at all. Always no: the award call asks the
        /// same itself, and an achievement from "award all" must not hide the real one.
        /// </summary>
        public static bool AskedBeforeAward(object game, string name) => false;

        static void Append(string line)
        {
            // Starts on a line of its own even after one that a crash cut short.
            line = "\n" + line + End + "\n";
            if (_checking != 0) Lines.Add(line);
            else Write(line);
        }

        static void Write(string text)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_file));
            byte[] bytes = new UTF8Encoding(false).GetBytes(text);
            using (var stream = new FileStream(_file, FileMode.Append, FileAccess.Write, FileShare.Read))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
        }

        static void Report(string what, Exception e)
        {
            try { if (Problem != null) Problem("could not handle " + what + ": " + e.GetType().Name + ": " + e.Message); }
            catch { }
        }
    }
}
