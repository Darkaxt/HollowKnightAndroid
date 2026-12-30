using System;
using System.Collections.Generic;
using System.Globalization;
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
    ///
    /// Slot 0 is shared.dat, which holds the unlocked modes, menu styles and achievements of all slots. It has
    /// lines of its own, but takes on what is earned in a slot: the worst of the two from then on.
    /// </summary>
    public static class SaveMarks
    {
        public const string Folder = "dualsouls-save-marks";
        public const string Clean = "clean";
        public const string Marked = "marked";
        public const string SharedFile = "shared.dat";
        const int Shared = 0;
        /// <summary>Silksong's folder of a slot's restore points, with the slot behind it.</summary>
        const string RestorePoints = "Restore_Points";
        // Of clean saves. A marked line is never dropped: without it the save could be declared clean.
        const int KeptLines = 400, MaximumLines = 600;

        /// <summary>Tools that only show something, or only choose what another row works on. Every other tool marks.</summary>
        static readonly HashSet<string> Harmless = new HashSet<string>(StringComparer.Ordinal)
        {
            "health_bars", "boss_health_bars", "damage_numbers", "lifeblood_flash", "disable_vignette",
            "disable_world_rumble", "instant_dialogue", "hero_colour", "scene_colour", "achievement_popups",
            "achievement_prev", "achievement_next", "item_prev", "item_next", "tool_prev", "tool_next", "charm_prev", "charm_next",
            "picker_amount", "recall_slot", "state_slot",
        };

        enum Effect
        {
            None,
            Changes,
            /// <summary>Checks a lot first and often changes nothing.</summary>
            ChangesWhenOk,
            /// <summary>Tells through <see cref="EquipmentChanges"/> when it begins, as it can also succeed in part.</summary>
            ChangesWhenBegun,
        }

        /// <summary>
        /// What the test commands of either game do to what is played or saved, by their first words: the
        /// entry with the most words counts. One that is not here changes nothing.
        /// </summary>
        static readonly Dictionary<string, Effect> Commands = EffectsOf(
            new[]
            {
                "pdset", "pdlist", "mapsetup", "die", "hazard", "fly", "perform", "hit", "hurt", "dash", "travel",
                "delivery give", "delivery hit", "delivery break", "geo", "shards", "charm give", "crest unlock", "fsm send", "fsm set", "fsm goto",
                "voice scene 48 next", "voice scene 48 reset", "voice scene grub next", "voice scene grub reset",
                "voice scene 49 beat", "voice scene 49 talk", "voice scene 49 flower", "voice scene 49 broken", "voice scene 49 reset",
                "voice scene lurker beat", "voice scene lurker talk", "voice scene lurker flower", "voice scene lurker broken", "voice scene lurker reset",
                // The game saves itself as completed at the end of them.
                "voice extras credits ending",
            },
            new[] { "crest equip", "charm equip" },
            new[] { "preset load", "preset step" },
            new[] { "dash state" });

        static readonly object Gate = new object();
        static readonly HashSet<string> Active = new HashSet<string>(StringComparer.Ordinal);
        static readonly HashSet<int> Used = new HashSet<int>();
        static readonly HashSet<int> Restoring = new HashSet<int>();
        /// <summary>Slots whose next write starts a new game, whatever file still lies there.</summary>
        static readonly HashSet<int> Fresh = new HashSet<int>();
        static readonly Dictionary<int, KeyValuePair<string, long>> Written = new Dictionary<int, KeyValuePair<string, long>>();
        /// <summary>What was read of a slot's save: its hash, for a file of this length and time.</summary>
        static readonly Dictionary<int, KeyValuePair<string, KeyValuePair<long, DateTime>>> Hashed =
            new Dictionary<int, KeyValuePair<string, KeyValuePair<long, DateTime>>>();
        static readonly List<string> Lines = new List<string>();
        static readonly Dictionary<string, string> States = new Dictionary<string, string>(StringComparer.Ordinal);
        // What the shared progress in the game's memory holds until the game ends, whenever it is written.
        static bool _sharedTooled, _sharedUnknown;
        // Tools at work: what changes meanwhile is their doing, also in the main menu.
        static int _running;
        // A command of the kind ChangesWhenBegun is at work.
        static bool _awaitsBeginning;
        static readonly HashSet<string> Pending = new HashSet<string>(StringComparer.Ordinal);
        static int _cleanLines;
        static string _file;
        static long _readLength = -1;
        static DateTime _readTime;
        static Func<int> _currentSlot;
        static Func<int, string> _savePath;

        /// <summary>The last thing that went wrong, for the log of whoever set this up.</summary>
        public static Action<string> Problem;

        /// <summary>A slot was cleared or starts a new game: what else is kept for the old one can go.</summary>
        public static Action<int> SlotCleared;

        /// <summary>A slot is about to be written: (slot, newHash, previousHash). Runs before the game writes.</summary>
        public static Action<int, string, string> SaveWritten;

        public static bool Marks(string tool) => !Harmless.Contains(tool);

        /// <param name="file">Where the lines are kept.</param>
        /// <param name="currentSlot">The slot being played, or a negative number in the main menu.</param>
        /// <param name="savePath">The save file of a slot; of slot 0 the shared one.</param>
        public static void Configure(string file, Func<int> currentSlot, Func<int, string> savePath)
        {
            lock (Gate)
            {
                _file = file;
                _currentSlot = currentSlot;
                _savePath = savePath;
                _readLength = -1;
                Active.Clear();
                Pending.Clear();
                Used.Clear();
                Restoring.Clear();
                Fresh.Clear();
                Written.Clear();
                Hashed.Clear();
                Lines.Clear();
                States.Clear();
                _cleanLines = 0;
                _sharedTooled = _sharedUnknown = false;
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

        /// <summary>
        /// Runs a tool. Shared progress that changes meanwhile is marked before the game writes it, so a game
        /// killed before the tool is reported cannot leave it clean.
        /// </summary>
        public static T While<T>(string tool, Func<T> run)
        {
            if (!Marks(tool)) return run();
            lock (Gate) _running++;
            try { return run(); }
            finally { lock (Gate) _running--; }
        }

        /// <summary>A command goes on after its call, or has ended: it is only reported when it worked.</summary>
        public static void ToolPending(string tool, bool pending)
        {
            if (!Marks(tool)) return;
            lock (Gate) if (pending) Pending.Add(tool); else Pending.Remove(tool);
        }

        /// <summary>A new tools menu starts: what an earlier one left unfinished does not count any more.</summary>
        public static void NothingPending()
        {
            lock (Gate) Pending.Clear();
        }

        /// <summary>Runs a test command of either game, and marks the save when it changes the game.</summary>
        public static string RunCommand(string line, Func<string, string> run)
        {
            Effect effect = EffectOf(line);
            if (effect == Effect.None) return run(line);
            if (effect == Effect.Changes) ToolUsed("test command");
            string reply;
            lock (Gate) _awaitsBeginning = effect == Effect.ChangesWhenBegun;
            try { reply = While("test command", () => run(line)); }
            finally { lock (Gate) _awaitsBeginning = false; }
            if (effect == Effect.ChangesWhenOk && reply != null && reply.StartsWith("ok", StringComparison.Ordinal))
                ToolUsed("test command");
            return reply;
        }

        /// <summary>
        /// A preset is about to change what is worn, with every reason to refuse it behind it. By a test command
        /// that marks the save; by the player in the game's own pages it does not.
        /// </summary>
        public static void EquipmentChanges()
        {
            lock (Gate) if (_awaitsBeginning) UsedNow();
        }

        static Effect EffectOf(string line)
        {
            var effect = Effect.None;
            string words = "";
            foreach (string word in line.Split((char[])null, StringSplitOptions.RemoveEmptyEntries))
            {
                words += (words.Length == 0 ? "" : " ") + word.ToLowerInvariant();
                Effect found;
                if (Commands.TryGetValue(words, out found)) effect = found;
            }
            return effect;
        }

        static Dictionary<string, Effect> EffectsOf(string[] changing, string[] changingWhenOk, string[] changingWhenBegun, string[] reporting)
        {
            var effects = new Dictionary<string, Effect>(StringComparer.Ordinal);
            foreach (string words in changing) effects.Add(words, Effect.Changes);
            foreach (string words in changingWhenOk) effects.Add(words, Effect.ChangesWhenOk);
            foreach (string words in changingWhenBegun) effects.Add(words, Effect.ChangesWhenBegun);
            foreach (string words in reporting) effects.Add(words, Effect.None);
            return effects;
        }

        /// <summary>
        /// Why a test must not start a new game in the slot, or null when it is empty. The game itself asks
        /// nothing: its next save replaces what is there.
        /// </summary>
        public static string WhyNotFree(int slot)
        {
            bool holdsSave;
            return Inspect(slot, out holdsSave) ??
                (holdsSave ? "slot " + slot + " holds a save; clear it in the game first" : null);
        }

        /// <summary>Why a test cannot load the slot, or null when it holds a save (#171).</summary>
        public static string WhyNotLoadable(int slot)
        {
            bool holdsSave;
            return Inspect(slot, out holdsSave) ?? (holdsSave ? null : "slot " + slot + " is empty");
        }

        /// <summary>Whether the slot holds a save; the answer is why that cannot be said, or null.</summary>
        static string Inspect(int slot, out bool holdsSave)
        {
            holdsSave = false;
            try
            {
                Func<int, string> path;
                lock (Gate) path = _savePath;
                if (path == null) return "the save folder is not known yet";
                var file = new FileInfo(path(slot));
                // Directory.Exists and File.Exists also say no to what cannot be read. Making the folder, which
                // the game does anyway, and reading its names fail then.
                Directory.CreateDirectory(file.DirectoryName);
                foreach (string name in Directory.GetFileSystemEntries(file.DirectoryName))
                {
                    if (!string.Equals(Path.GetFileName(name), file.Name, StringComparison.OrdinalIgnoreCase)) continue;
                    if ((File.GetAttributes(name) & FileAttributes.Directory) != 0)
                        return "slot " + slot + " cannot be checked: " + file.Name + " is a folder";
                    holdsSave = true;
                }
                return null;
            }
            catch (Exception e) { return "slot " + slot + " cannot be checked: " + e.Message; }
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
            if (slot >= 1) Used.Add(slot);
        }

        /// <summary>
        /// Woven in front of the game's note that a shared value changed. The slot is asked for here, because
        /// Silksong writes the file later on another thread, and Hollow Knight perhaps only in the main menu.
        /// </summary>
        public static void SharedChanged()
        {
            lock (Gate)
            {
                if (_file == null) return;
                if (_running != 0 || Pending.Count != 0) _sharedTooled = true;
                if (_sharedTooled) return;
                try
                {
                    int slot = _currentSlot();
                    if (slot < 1) return;
                    Read();
                    string state = StateOf(slot, false);
                    if (state == Marked) _sharedTooled = true;
                    else if (state == null) _sharedUnknown = true;
                }
                catch (Exception e)
                {
                    _sharedUnknown = true;
                    Report("a change of the shared progress", e);
                }
            }
        }

        /// <summary>Woven in front of the game's own write of its shared file, on any thread. Asks Unity nothing.</summary>
        public static void BeforeSharedWrite(string path, byte[] bytes)
        {
            try
            {
                if (bytes == null || Path.GetFileName(path) != SharedFile) return;
                lock (Gate)
                {
                    if (_file == null) return;
                    Written[Shared] = new KeyValuePair<string, long>(Mark(Shared, bytes, false), bytes.Length);
                }
            }
            catch (Exception e) { Report("the mark of the shared progress", e); }
        }

        /// <summary>Woven in front of the game's own WriteSaveSlot. Never throws: a save matters more than its mark.</summary>
        public static void BeforeWrite(int slot, byte[] bytes)
        {
            if (bytes == null) return;
            string newHash = null;
            string prevHash = null;
            try
            {
                lock (Gate)
                {
                    if (_file == null) return;
                    bool fresh = Fresh.Remove(slot);
                    prevHash = fresh || slot < 1 ? null : HashNow(slot);
                    newHash = Mark(slot, bytes, Restoring.Remove(slot));
                    Written[slot] = new KeyValuePair<string, long>(newHash, bytes.Length);
                    if (!States.ContainsKey(newHash)) EarnedAchievements.SaveWritten(prevHash, newHash);
                }
            }
            catch (Exception e) { Report("a mark", e); }
            if (newHash != null) NotifySaveWritten(slot, newHash, prevHash);
        }

        /// <summary>
        /// Woven in front of Silksong's own step back to a restore point or an older copy, which the slot's next
        /// write makes its save. The game does not say which one it is, so it counts as the worst of them.
        /// </summary>
        public static void BeforeRestore(int slot)
        {
            lock (Gate) Restoring.Add(slot);
        }

        /// <summary>
        /// Woven in the place of the call that writes one of Silksong's restore points, which the game takes from
        /// what is being played. On a thread of its own, so nothing here may ask Unity.
        /// </summary>
        public static void WriteRestorePoint(string path, byte[] bytes)
        {
            try
            {
                int slot = int.Parse(Path.GetFileName(Path.GetDirectoryName(path)).Substring(RestorePoints.Length), CultureInfo.InvariantCulture);
                lock (Gate) if (_file != null) Mark(slot, bytes, false);
            }
            catch (Exception e) { Report("the mark of a restore point", e); }
            File.WriteAllBytes(path, bytes);
        }

        static string Mark(int slot, byte[] bytes, bool restored)
        {
            Read();
            string hash = Hash(bytes), known;
            string state = slot == Shared ? SharedState() : StateOf(slot, restored);
            // A save that is already marked stays marked, however its content came up again.
            if (state != null && !(States.TryGetValue(hash, out known) && (known == state || known == Marked)))
                Append(hash + " " + state);
            return hash;
        }

        static string StateOf(int slot, bool restored) =>
            Active.Count != 0 || Used.Contains(slot) ? Marked : StateBefore(slot, restored);

        /// <summary>A switch that is only on, without a game played, says nothing about shared progress.</summary>
        static string SharedState()
        {
            if (_sharedTooled) return Marked;
            string before = StateBefore(Shared, false);
            return before == Marked || !_sharedUnknown ? before : null;
        }

        /// <summary>
        /// Woven in front of the game's own ClearSaveSlot and the start of a new game: what comes next in the
        /// slot is a new game. Never throws, so the game always gets to its own part.
        /// </summary>
        public static void BeforeClear(int slot)
        {
            lock (Gate)
            {
                Used.Remove(slot);
                Restoring.Remove(slot);
                Written.Remove(slot);
                Fresh.Add(slot);
            }
            Action<int> handlers = SlotCleared;
            if (handlers == null) return;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try { ((Action<int>)d)(slot); }
                catch (Exception e) { Report("what was kept for a cleared slot", e); }
            }
        }

        static void NotifySaveWritten(int slot, string newHash, string prevHash)
        {
            Action<int, string, string> handlers = SaveWritten;
            if (handlers == null) return;
            foreach (Delegate d in handlers.GetInvocationList())
            {
                try { ((Action<int, string, string>)d)(slot, newHash, prevHash); }
                catch (Exception e) { Report("what was kept for a written save", e); }
            }
        }

        /// <summary>
        /// What the save now in the slot is, or with its copies the worst of them; null when nobody knows. An
        /// empty slot starts clean.
        /// </summary>
        static string StateBefore(int slot, bool withCopies)
        {
            var file = new FileInfo(_savePath(slot));
            // The game reads its backup of the shared file when the file is gone.
            bool backup = slot == Shared && !file.Exists;
            if (backup) file = new FileInfo(file.FullName + ".bak");
            string worst = Clean, state;
            if (file.Exists)
            {
                string hash = backup ? Hash(File.ReadAllBytes(file.FullName)) : HashOf(slot, file);
                worst = States.TryGetValue(hash, out state) ? state : null;
            }
            if (withCopies)
                foreach (string copy in Copies(file.Directory, "user" + slot + "_*.dat", RestorePoints + slot))
                {
                    if (worst == Marked) break;
                    worst = !States.TryGetValue(Hash(File.ReadAllBytes(copy)), out state) ? null : state == Marked ? Marked : worst;
                }
            return worst;
        }

        static string HashOf(int slot, FileInfo file)
        {
            KeyValuePair<string, long> last;
            if (Written.TryGetValue(slot, out last) && last.Value == file.Length) return last.Key;
            // Hollow Knight asks for some 40 achievements at one rest.
            var now = new KeyValuePair<long, DateTime>(file.Length, file.LastWriteTimeUtc);
            KeyValuePair<string, KeyValuePair<long, DateTime>> read;
            if (Hashed.TryGetValue(slot, out read) && read.Value.Key == now.Key && read.Value.Value == now.Value) return read.Key;
            string hash = Hash(File.ReadAllBytes(file.FullName));
            Hashed[slot] = new KeyValuePair<string, KeyValuePair<long, DateTime>>(hash, now);
            return hash;
        }

        /// <summary>Of the save now in the slot; null for an empty one.</summary>
        static string HashNow(int slot)
        {
            var file = new FileInfo(_savePath(slot));
            return file.Exists ? HashOf(slot, file) : null;
        }

        /// <summary>
        /// The slot being played and what its save is right now, for an achievement earned in it. False when
        /// nothing earned now counts: no game is played, or a tool or a changing test command is at work. The
        /// state is null when nobody knows, and also when the save cannot be read.
        /// </summary>
        internal static bool TryNow(out int slot, out string state, out string hash)
        {
            slot = -1;
            state = hash = null;
            lock (Gate)
            {
                if (_file == null || _running != 0 || Pending.Count != 0) return false;
                slot = _currentSlot();
                if (slot < 1) return false;
                try
                {
                    Read();
                    state = StateOf(slot, false);
                    if (state == null) hash = HashNow(slot);
                }
                catch (Exception e)
                {
                    state = null;
                    Report("the save an achievement was earned in", e);
                }
                return true;
            }
        }

        static List<string> Copies(DirectoryInfo folder, string saves, string points)
        {
            var found = new List<string>();
            if (!folder.Exists) return found;
            found.AddRange(Directory.GetFiles(folder.FullName, saves));
            foreach (string below in Directory.GetDirectories(folder.FullName, points)) found.AddRange(Directory.GetFiles(below, "*.dat"));
            return found;
        }

        static void Read()
        {
            var file = new FileInfo(_file);
            // A replacement that was cut short after the old file went and before the new one had its name.
            if (!file.Exists && File.Exists(_file + ".new"))
            {
                File.Move(_file + ".new", _file);
                file.Refresh();
            }
            if (!file.Exists)
            {
                Lines.Clear(); States.Clear(); _cleanLines = 0; _readLength = -1;
                return;
            }
            if (file.Length == _readLength && file.LastWriteTimeUtc == _readTime) return;
            Lines.Clear(); States.Clear(); _cleanLines = 0;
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
            if (state == Clean) _cleanLines++;
            States[line.Substring(0, space)] = state;
        }

        static void Append(string line)
        {
            Keep(line);
            bool compact = _cleanLines > MaximumLines;
            if (!compact && File.Exists(_file))
            {
                // Starts on a line of its own even after one that a crash cut short.
                File.AppendAllText(_file, "\n" + line + "\n");
            }
            else
            {
                if (compact) Compact();
                Directory.CreateDirectory(Path.GetDirectoryName(_file));
                string part = _file + ".new";
                File.WriteAllText(part, string.Join("\n", Lines.ToArray()) + "\n");
                if (File.Exists(_file)) File.Replace(part, _file, null);
                else File.Move(part, _file);
            }
            var file = new FileInfo(_file);
            _readLength = file.Length; _readTime = file.LastWriteTimeUtc;
        }

        /// <summary>
        /// Drops the oldest clean lines, but not of a save that still lies in the save folder: a slot nobody
        /// has played for long, its backups, the shared file, and what is being written right now.
        /// </summary>
        static void Compact()
        {
            var live = new HashSet<string>(StringComparer.Ordinal);
            foreach (var written in Written.Values) live.Add(written.Key);
            DirectoryInfo folder = new FileInfo(_savePath(1)).Directory;
            foreach (string save in Copies(folder, "user*", RestorePoints + "*")) live.Add(Hash(File.ReadAllBytes(save)));
            foreach (string shared in new[] { _savePath(Shared), _savePath(Shared) + ".bak" })
                if (File.Exists(shared)) live.Add(Hash(File.ReadAllBytes(shared)));

            var kept = new List<string>();
            var seen = new HashSet<string>(StringComparer.Ordinal);
            int clean = 0;
            for (int i = Lines.Count - 1; i >= 0; i--)
            {
                string hash = Lines[i].Substring(0, 64);
                if (!seen.Add(hash)) continue;   // the last line of a save counts
                bool marked = States[hash] == Marked;
                if (!marked && !live.Contains(hash) && clean >= KeptLines) continue;
                if (!marked) clean++;
                kept.Add(Lines[i]);
            }
            kept.Reverse();
            Lines.Clear(); States.Clear(); _cleanLines = 0;
            foreach (string line in kept) Keep(line);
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
