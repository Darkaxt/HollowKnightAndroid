using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace DualSouls.Saves
{
    /// <summary>
    /// Remembers which saves a tool that makes the game easier has touched.
    ///
    /// The launcher uploads a save to Steam or GOG by itself only when it is clean, because the PC game
    /// awards achievements from what a save contains. One line per written save, "hash state", says what
    /// it is. The hash is of the file's content, so the mark goes wherever the save goes: another slot, a
    /// backup, a copy the player made. A save without a line is unknown, and the launcher asks.
    ///
    /// The line is written before the game writes the save. A game killed in between leaves the old save,
    /// whose own line is still there.
    /// </summary>
    public static class SaveMarks
    {
        public const string Folder = "dualsouls-save-marks";
        public const string Clean = "clean";
        public const string Marked = "marked";
        const int KeptLines = 400, MaximumLines = 600;

        /// <summary>Tools that only show something, or only choose what another row works on. Every other tool marks.</summary>
        static readonly HashSet<string> Harmless = new HashSet<string>(StringComparer.Ordinal)
        {
            "health_bars", "boss_health_bars", "damage_numbers", "lifeblood_flash", "disable_vignette",
            "disable_world_rumble", "instant_dialogue", "hero_colour", "scene_colour", "achievement_popups",
            "achievement_prev", "achievement_next", "item_prev", "item_next", "tool_prev", "tool_next",
            "picker_amount", "recall_slot", "state_slot",
        };

        /// <summary>Test commands of either game that change what is played or saved.</summary>
        static readonly HashSet<string> ChangingCommands = new HashSet<string>(StringComparer.Ordinal)
        {
            "pdset", "pdlist", "mapsetup", "die", "hazard", "fly", "perform", "hit", "hurt", "dash", "travel",
            "delivery", "geo", "shards", "charm", "crest unlock", "fsm send", "fsm set", "fsm goto",
        };

        static readonly object Gate = new object();
        static readonly HashSet<string> Active = new HashSet<string>(StringComparer.Ordinal);
        static readonly HashSet<int> Used = new HashSet<int>();
        static readonly Dictionary<int, KeyValuePair<string, long>> Written = new Dictionary<int, KeyValuePair<string, long>>();
        static readonly List<string> Lines = new List<string>();
        static readonly Dictionary<string, string> States = new Dictionary<string, string>(StringComparer.Ordinal);
        static string _file;
        static long _readLength = -1;
        static DateTime _readTime;
        static Func<int> _currentSlot;
        static Func<int, string> _savePath;

        /// <summary>The last thing that went wrong, for the log of whoever set this up.</summary>
        public static Action<string> Problem;

        public static bool Marks(string tool) => !Harmless.Contains(tool);

        /// <param name="file">Where the lines are kept.</param>
        /// <param name="currentSlot">The slot being played, or a negative number in the main menu.</param>
        /// <param name="savePath">The save file of a slot.</param>
        public static void Configure(string file, Func<int> currentSlot, Func<int, string> savePath)
        {
            lock (Gate)
            {
                _file = file;
                _currentSlot = currentSlot;
                _savePath = savePath;
                _readLength = -1;
                Active.Clear();
                Used.Clear();
                Written.Clear();
                Lines.Clear();
                States.Clear();
            }
        }

        /// <summary>A switch of the tools menu was set, by the player or when the menu starts.</summary>
        public static void ToolSet(string tool, bool on)
        {
            if (!Marks(tool)) return;
            lock (Gate)
            {
                bool was = Active.Contains(tool);
                if (on) Active.Add(tool); else Active.Remove(tool);
                if (on || was) UsedNow();
            }
        }

        /// <summary>A command that changes the game was run.</summary>
        public static void ToolUsed(string tool)
        {
            if (!Marks(tool)) return;
            lock (Gate) UsedNow();
        }

        /// <summary>A test command arrived, as its words.</summary>
        public static void TestCommand(string[] words)
        {
            string name = words[0].ToLowerInvariant();
            if (ChangingCommands.Contains(name)
                || (words.Length > 1 && ChangingCommands.Contains(name + " " + words[1].ToLowerInvariant())))
                ToolUsed("test command");
        }

        /// <summary>Every switch went back to the game's own value.</summary>
        public static void ToolsOff()
        {
            lock (Gate)
            {
                if (Active.Count == 0) return;
                Active.Clear();
                UsedNow();
            }
        }

        static void UsedNow()
        {
            int slot = -1;
            try { if (_currentSlot != null) slot = _currentSlot(); }
            catch (Exception e) { Report("the slot being played", e); }
            if (slot >= 0) Used.Add(slot);
        }

        /// <summary>Woven in front of the game's own WriteSaveSlot. Never throws: a save matters more than its mark.</summary>
        public static void BeforeWrite(int slot, byte[] bytes)
        {
            if (bytes == null) return;
            try
            {
                lock (Gate)
                {
                    if (_file == null) return;
                    Read();
                    string hash = Hash(bytes);
                    string state = Active.Count != 0 || Used.Contains(slot) ? Marked : StateBefore(slot);
                    Written[slot] = new KeyValuePair<string, long>(hash, bytes.Length);
                    string known;
                    // A save that is already marked stays marked, however its content came up again.
                    if (state == null || (States.TryGetValue(hash, out known) && (known == state || known == Marked))) return;
                    Append(hash + " " + state);
                }
            }
            catch (Exception e) { Report("a mark", e); }
        }

        /// <summary>Woven in front of the game's own ClearSaveSlot: what comes next in the slot is a new game.</summary>
        public static void BeforeClear(int slot)
        {
            lock (Gate)
            {
                Used.Remove(slot);
                Written.Remove(slot);
            }
        }

        /// <summary>What the save now in the slot is; null when nobody knows. An empty slot starts clean.</summary>
        static string StateBefore(int slot)
        {
            var file = new FileInfo(_savePath(slot));
            if (!file.Exists) return Clean;
            KeyValuePair<string, long> last;
            string hash = Written.TryGetValue(slot, out last) && last.Value == file.Length
                ? last.Key : Hash(File.ReadAllBytes(file.FullName));
            string state;
            return States.TryGetValue(hash, out state) ? state : null;
        }

        static void Read()
        {
            var file = new FileInfo(_file);
            if (!file.Exists)
            {
                Lines.Clear(); States.Clear(); _readLength = -1;
                return;
            }
            if (file.Length == _readLength && file.LastWriteTimeUtc == _readTime) return;
            Lines.Clear(); States.Clear();
            foreach (string line in File.ReadAllLines(_file)) Keep(line);
            _readLength = file.Length; _readTime = file.LastWriteTimeUtc;
        }

        static void Keep(string line)
        {
            int space = line.IndexOf(' ');
            if (space != 64) return;   // a line cut short by a crash
            string state = line.Substring(space + 1).Trim();
            if (state != Clean && state != Marked) return;
            Lines.Add(line);
            States[line.Substring(0, space)] = state;
        }

        static void Append(string line)
        {
            Keep(line);
            if (Lines.Count <= MaximumLines && File.Exists(_file))
            {
                // Starts on a line of its own even after one that a crash cut short.
                File.AppendAllText(_file, "\n" + line + "\n");
            }
            else
            {
                if (Lines.Count > MaximumLines) Lines.RemoveRange(0, Lines.Count - KeptLines);
                Directory.CreateDirectory(Path.GetDirectoryName(_file));
                string part = _file + ".new";
                File.WriteAllText(part, string.Join("\n", Lines.ToArray()) + "\n");
                if (File.Exists(_file)) File.Delete(_file);
                File.Move(part, _file);
            }
            var file = new FileInfo(_file);
            _readLength = file.Length; _readTime = file.LastWriteTimeUtc;
        }

        public static string Hash(byte[] bytes)
        {
            byte[] digest;
            using (var sha = SHA256.Create()) digest = sha.ComputeHash(bytes);
            var text = new StringBuilder(64);
            foreach (byte b in digest) text.Append(b.ToString("x2"));
            return text.ToString();
        }

        static void Report(string what, Exception e)
        {
            try { if (Problem != null) Problem("could not handle " + what + ": " + e.GetType().Name + ": " + e.Message); }
            catch { }
        }
    }
}
