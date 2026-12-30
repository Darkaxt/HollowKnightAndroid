using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Threading;

namespace DualSouls.Voices
{
    /// <summary>
    /// Per-save key/value store for voice state (lines heard for Scroll Lock, enemy Dream Nail
    /// voice picks, grub and Pale Lurker state).
    ///
    /// Stored in the app's own voices/saves folder, never in the game's save file. Each file
    /// records the SHA-256 hash of the game save it belongs to (plus the previous hash written
    /// just before the game saves) so a crash between our write and the game's save, or a session
    /// with voices off, never drops voice data while a foreign save in the same slot is ignored.
    /// </summary>
    public sealed class VoiceSaveData
    {
        const string VersionHeader = "#version=1";
        const string SavePrefix = "#save=";
        const string PrevPrefix = "#prev=";
        const string ProfilePrefix = "#profile=";
        const string TempSuffix = ".tmp";
        const string CorruptSuffix = ".corrupt";

        sealed class PendingWrite
        {
            public string Content;
            public int Slot;
            public int Version;
            public bool TrackDirty;
        }

        readonly object _gate = new object();
        readonly object _writeGate = new object();
        readonly string _folder;
        readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);
        readonly Dictionary<string, PendingWrite> _pendingWrites = new Dictionary<string, PendingWrite>(StringComparer.Ordinal);

        int _activeSlot = -1;
        string _boundSaveHash;
        string _previousSaveHash;
        bool _dirty;
        int _editVersion;
        bool _writerRunning;
        bool _reportedWriteError;

        /// <summary>Reported at most once per session when a disk write fails.</summary>
        public Action<string> Problem;

        /// <summary>Optional hook for tests to intercept atomic file writes.</summary>
        internal Action<string, string> WriteOverride;

        public VoiceSaveData(string folder)
        {
            _folder = folder;
        }

        public int ActiveSlot { get { lock (_gate) return _activeSlot; } }
        public string BoundSaveHash { get { lock (_gate) return _boundSaveHash; } }
        public bool IsDirty { get { lock (_gate) return _dirty; } }

        public string SlotPath(int slot)
        {
            return Path.Combine(_folder, "slot_" + slot + ".txt");
        }

        public string StatePath(int profileSlot, int stateSlot)
        {
            return Path.Combine(_folder, "state_" + profileSlot + "_" + stateSlot + ".txt");
        }

        public string Get(string key, string fallback = null)
        {
            if (string.IsNullOrEmpty(key)) return fallback;
            lock (_gate)
            {
                string value;
                return _values.TryGetValue(key, out value) ? value : fallback;
            }
        }

        public void Set(string key, string value)
        {
            if (string.IsNullOrEmpty(key)) return;
            string cleanKey = Sanitize(key);
            if (string.IsNullOrEmpty(cleanKey)) return;
            lock (_gate)
            {
                if (value == null)
                {
                    if (_values.Remove(cleanKey)) { _dirty = true; _editVersion++; }
                    return;
                }
                string cleanVal = Sanitize(value);
                string existing;
                if (_values.TryGetValue(cleanKey, out existing) && string.Equals(existing, cleanVal, StringComparison.Ordinal))
                    return;
                _values[cleanKey] = cleanVal;
                _dirty = true;
                _editVersion++;
            }
        }

        /// <summary>
        /// Loads the store for [slot] if its file matches [saveHash] (either #save= or #prev=).
        /// A foreign save or damaged file counts as empty; a damaged file is moved to *.corrupt.
        /// </summary>
        public bool LoadForSlot(int slot, string saveHash)
        {
            DrainPendingWrites();
            lock (_gate)
            {
                _activeSlot = slot;
                _boundSaveHash = NormalizeHash(saveHash);
                _previousSaveHash = null;
                _values.Clear();
                _dirty = false;
                if (slot < 1 || string.IsNullOrEmpty(_folder) || string.IsNullOrEmpty(_boundSaveHash)) return false;
                return ReadFileIntoValues(SlotPath(slot), _boundSaveHash, true, -1);
            }
        }

        /// <summary>
        /// Called from SaveMarks.BeforeWrite with the hash of the bytes about to be written and
        /// the previous hash on disk. With voices on, writes both hashes and current values;
        /// with voices off, only refreshes the hash header if a store file already exists for this save.
        /// </summary>
        public bool OnBeforeSaveWritten(int slot, string newSaveHash, string previousSaveHash, bool voicesEnabled)
        {
            string normNew = NormalizeHash(newSaveHash);
            string normPrev = NormalizeHash(previousSaveHash);
            if (slot < 1 || string.IsNullOrEmpty(_folder) || string.IsNullOrEmpty(normNew)) return false;

            if (voicesEnabled)
                return FlushForSlot(slot, normNew, normPrev, true);

            return RefreshHashesWhenVoicesOff(slot, normNew, normPrev);
        }

        public bool Flush(string newSaveHash, bool voicesEnabled, string previousSaveHash = null)
        {
            int slot;
            lock (_gate) slot = _activeSlot;
            return FlushForSlot(slot, NormalizeHash(newSaveHash), NormalizeHash(previousSaveHash), voicesEnabled);
        }

        bool FlushForSlot(int slot, string normNew, string normPrev, bool voicesEnabled)
        {
            if (!voicesEnabled || slot < 1 || string.IsNullOrEmpty(_folder) || string.IsNullOrEmpty(normNew))
                return false;
            string path;
            string content;
            int version;
            lock (_gate)
            {
                if (_activeSlot != slot) return false;
                bool hashChanged = !string.Equals(_boundSaveHash, normNew, StringComparison.Ordinal);
                if (!_dirty && !hashChanged) return false;
                string prev = normPrev ?? (!string.Equals(_boundSaveHash, normNew, StringComparison.Ordinal) ? _boundSaveHash : _previousSaveHash);
                _previousSaveHash = prev;
                _boundSaveHash = normNew;
                version = _editVersion;
                path = SlotPath(slot);
                content = SerializeLocked(_boundSaveHash, _previousSaveHash, -1);
            }
            if (!ExecuteWrite(path, content)) return false;
            lock (_gate)
            {
                if (_activeSlot == slot && _editVersion == version) _dirty = false;
            }
            return true;
        }

        /// <summary>
        /// Serializes background writes so only one writer touches a path's .tmp at a time
        /// and the newest snapshot always wins.
        /// </summary>
        public void FlushAsync(string newSaveHash, bool voicesEnabled, string previousSaveHash = null)
        {
            if (!voicesEnabled) return;
            string normNew = NormalizeHash(newSaveHash);
            string normPrev = NormalizeHash(previousSaveHash);
            if (string.IsNullOrEmpty(normNew) || string.IsNullOrEmpty(_folder)) return;

            string path;
            PendingWrite work;
            lock (_gate)
            {
                if (_activeSlot < 1) return;
                bool hashChanged = !string.Equals(_boundSaveHash, normNew, StringComparison.Ordinal);
                if (!_dirty && !hashChanged) return;
                string prev = normPrev ?? (!string.Equals(_boundSaveHash, normNew, StringComparison.Ordinal) ? _boundSaveHash : _previousSaveHash);
                _previousSaveHash = prev;
                _boundSaveHash = normNew;
                path = SlotPath(_activeSlot);
                work = new PendingWrite
                {
                    Content = SerializeLocked(_boundSaveHash, _previousSaveHash, -1),
                    Slot = _activeSlot,
                    Version = _editVersion,
                    TrackDirty = true,
                };
            }
            EnqueueWrite(path, work);
        }

        /// <summary>Waits until any queued async writes have finished (useful in tests and shutdown).</summary>
        public void DrainPendingWrites()
        {
            lock (_writeGate)
            {
                while (_writerRunning) Monitor.Wait(_writeGate);
            }
        }

        void EnqueueWrite(string path, PendingWrite work)
        {
            bool start = false;
            lock (_writeGate)
            {
                _pendingWrites[path] = work;
                if (!_writerRunning)
                {
                    _writerRunning = true;
                    start = true;
                }
            }
            if (start) ThreadPool.QueueUserWorkItem(_ => RunWriterLoop());
        }

        void RunWriterLoop()
        {
            while (true)
            {
                string path = null;
                PendingWrite work = null;
                lock (_writeGate)
                {
                    foreach (KeyValuePair<string, PendingWrite> pair in _pendingWrites)
                    {
                        path = pair.Key;
                        work = pair.Value;
                        break;
                    }
                    if (path == null)
                    {
                        _writerRunning = false;
                        Monitor.PulseAll(_writeGate);
                        return;
                    }
                    _pendingWrites.Remove(path);
                }

                if (ExecuteWrite(path, work.Content) && work.TrackDirty)
                {
                    lock (_gate)
                    {
                        if (_activeSlot == work.Slot && _editVersion == work.Version)
                            _dirty = false;
                    }
                }
            }
        }

        bool RefreshHashesWhenVoicesOff(int slot, string normNew, string normPrev)
        {
            // Never adopt an existing store file without a previous hash to match against.
            if (string.IsNullOrEmpty(normPrev)) return false;
            string path = SlotPath(slot);
            if (!File.Exists(path)) return false;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch { return false; }

            string fileSave, filePrev;
            int fileProfile, dataStart;
            if (!ParseHeader(lines, out fileSave, out filePrev, out fileProfile, out dataStart))
                return false;

            if (!string.Equals(fileSave, normPrev, StringComparison.Ordinal) &&
                !string.Equals(filePrev, normPrev, StringComparison.Ordinal))
                return false;

            var sb = new StringBuilder();
            sb.Append(VersionHeader).Append('\n');
            sb.Append(SavePrefix).Append(normNew).Append('\n');
            if (!string.IsNullOrEmpty(normPrev))
                sb.Append(PrevPrefix).Append(normPrev).Append('\n');
            for (int i = dataStart; i < lines.Length; i++)
                if (lines[i].Length > 0) sb.Append(lines[i]).Append('\n');
            return ExecuteWrite(path, sb.ToString());
        }

        public void ClearSlot(int slot)
        {
            DrainPendingWrites();
            lock (_gate)
            {
                if (_activeSlot == slot)
                {
                    _values.Clear();
                    _boundSaveHash = null;
                    _previousSaveHash = null;
                    _dirty = false;
                }
            }
            DeleteQuietly(SlotPath(slot));
            DeleteQuietly(SlotPath(slot) + TempSuffix);
        }

        /// <summary>Removes what was kept with one save state. The slot's own data stays.</summary>
        public void DeleteState(int profileSlot, int stateSlot)
        {
            DrainPendingWrites();
            DeleteQuietly(StatePath(profileSlot, stateSlot));
            DeleteQuietly(StatePath(profileSlot, stateSlot) + TempSuffix);
        }

        public void CopySlot(int fromSlot, int toSlot, string targetSaveHash)
        {
            if (fromSlot < 1 || toSlot < 1 || fromSlot == toSlot) return;
            DrainPendingWrites();
            string src = SlotPath(fromSlot);
            string dst = SlotPath(toSlot);
            if (!File.Exists(src))
            {
                DeleteQuietly(dst);
                return;
            }
            string[] lines = File.ReadAllLines(src, Encoding.UTF8);
            string fileSave, filePrev;
            int fileProfile, dataStart;
            if (!ParseHeader(lines, out fileSave, out filePrev, out fileProfile, out dataStart))
                return;
            string normalized = NormalizeHash(targetSaveHash) ?? fileSave;
            var sb = new StringBuilder();
            sb.Append(VersionHeader).Append('\n');
            sb.Append(SavePrefix).Append(normalized).Append('\n');
            for (int i = dataStart; i < lines.Length; i++)
                if (lines[i].Length > 0) sb.Append(lines[i]).Append('\n');
            ExecuteWrite(dst, sb.ToString());
        }

        /// <summary>
        /// Copies the active save's voice data into a save-state sidecar tagged with [profileSlot].
        /// When voices are off, removes any stale sidecar so loading it starts empty.
        /// </summary>
        public void SaveState(int profileSlot, int stateSlot, bool voicesEnabled)
        {
            if (profileSlot < 1) return;
            string path = StatePath(profileSlot, stateSlot);
            if (!voicesEnabled)
            {
                DeleteQuietly(path);
                return;
            }
            string content;
            lock (_gate)
            {
                if (_activeSlot != profileSlot || string.IsNullOrEmpty(_boundSaveHash))
                {
                    DeleteQuietly(path);
                    return;
                }
                content = SerializeLocked(_boundSaveHash, null, profileSlot);
            }
            ExecuteWrite(path, content);
        }

        /// <summary>
        /// Restores voice data from a save-state sidecar after LOAD FROM SLOT.
        /// Refuses a sidecar belonging to another profile slot; a missing sidecar leaves an empty store.
        /// </summary>
        public bool LoadState(int profileSlot, int stateSlot, string currentSaveHash)
        {
            DrainPendingWrites();
            lock (_gate)
            {
                _activeSlot = profileSlot;
                _boundSaveHash = NormalizeHash(currentSaveHash);
                _previousSaveHash = null;
                _values.Clear();
                _dirty = false;
                if (profileSlot < 1 || string.IsNullOrEmpty(_folder)) return false;
                string path = StatePath(profileSlot, stateSlot);
                if (!File.Exists(path)) return false;
                bool ok = ReadFileIntoValues(path, null, false, profileSlot);
                if (ok) { _dirty = true; _editVersion++; }
                return ok;
            }
        }

        public static string HashFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            try { return HashBytes(File.ReadAllBytes(path)); }
            catch { return null; }
        }

        public static string HashBytes(byte[] bytes)
        {
            if (bytes == null) return null;
            byte[] digest;
            using (var sha = SHA256.Create()) digest = sha.ComputeHash(bytes);
            var sb = new StringBuilder(64);
            for (int i = 0; i < digest.Length; i++) sb.Append(digest[i].ToString("x2"));
            return sb.ToString();
        }

        bool ReadFileIntoValues(string path, string expectedHash, bool requireHashMatch, int expectedProfileSlot)
        {
            if (!File.Exists(path)) return false;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch
            {
                QuarantineCorrupt(path);
                return false;
            }
            string fileSave, filePrev;
            int fileProfile, dataStart;
            if (!ParseHeader(lines, out fileSave, out filePrev, out fileProfile, out dataStart))
            {
                QuarantineCorrupt(path);
                return false;
            }
            if (expectedProfileSlot >= 1 && fileProfile != expectedProfileSlot)
                return false;
            if (requireHashMatch)
            {
                if (string.IsNullOrEmpty(expectedHash) ||
                    (!string.Equals(fileSave, expectedHash, StringComparison.Ordinal) &&
                     !string.Equals(filePrev, expectedHash, StringComparison.Ordinal)))
                    return false;
            }

            var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = dataStart; i < lines.Length; i++)
            {
                string line = lines[i];
                if (line.Length == 0) continue;
                int eq = line.IndexOf('=');
                if (eq <= 0 || line.IndexOf('\0') >= 0)
                {
                    QuarantineCorrupt(path);
                    return false;
                }
                parsed[line.Substring(0, eq)] = line.Substring(eq + 1);
            }
            foreach (KeyValuePair<string, string> pair in parsed)
                _values[pair.Key] = pair.Value;
            return true;
        }

        static bool ParseHeader(string[] lines, out string saveHash, out string prevHash, out int profileSlot, out int dataStart)
        {
            saveHash = null;
            prevHash = null;
            profileSlot = -1;
            dataStart = 0;
            if (lines == null || lines.Length < 2 || !string.Equals(lines[0], VersionHeader, StringComparison.Ordinal))
                return false;
            if (!lines[1].StartsWith(SavePrefix, StringComparison.Ordinal))
                return false;
            saveHash = NormalizeHash(lines[1].Substring(SavePrefix.Length));
            if (string.IsNullOrEmpty(saveHash)) return false;

            dataStart = 2;
            while (dataStart < lines.Length && lines[dataStart].StartsWith("#", StringComparison.Ordinal))
            {
                string header = lines[dataStart];
                if (header.StartsWith(PrevPrefix, StringComparison.Ordinal))
                {
                    prevHash = NormalizeHash(header.Substring(PrevPrefix.Length));
                    if (string.IsNullOrEmpty(prevHash)) return false;
                }
                else if (header.StartsWith(ProfilePrefix, StringComparison.Ordinal))
                {
                    if (!int.TryParse(header.Substring(ProfilePrefix.Length), NumberStyles.Integer,
                        CultureInfo.InvariantCulture, out profileSlot) || profileSlot < 1)
                        return false;
                }
                else
                {
                    return false;
                }
                dataStart++;
            }
            return true;
        }

        string SerializeLocked(string hash, string prevHash, int profileSlot)
        {
            var sb = new StringBuilder();
            sb.Append(VersionHeader).Append('\n');
            sb.Append(SavePrefix).Append(hash).Append('\n');
            if (!string.IsNullOrEmpty(prevHash) && !string.Equals(prevHash, hash, StringComparison.Ordinal))
                sb.Append(PrevPrefix).Append(prevHash).Append('\n');
            if (profileSlot >= 1)
                sb.Append(ProfilePrefix).Append(profileSlot.ToString(CultureInfo.InvariantCulture)).Append('\n');
            var keys = new List<string>(_values.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
                sb.Append(keys[i]).Append('=').Append(_values[keys[i]]).Append('\n');
            return sb.ToString();
        }

        bool ExecuteWrite(string path, string content)
        {
            try
            {
                Action<string, string> custom = WriteOverride;
                if (custom != null) custom(path, content);
                else WriteAtomic(path, content);
                return true;
            }
            catch (Exception e)
            {
                ReportWriteErrorOnce(e);
                return false;
            }
        }

        void ReportWriteErrorOnce(Exception e)
        {
            bool report = false;
            lock (_gate)
            {
                if (!_reportedWriteError)
                {
                    _reportedWriteError = true;
                    report = true;
                }
            }
            if (!report) return;
            Action<string> problem = Problem;
            if (problem == null) return;
            try { problem("could not write voice save data: " + e.GetType().Name + ": " + e.Message); }
            catch { }
        }

        static void WriteAtomic(string path, string content)
        {
            string dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            string tmp = path + TempSuffix;
            File.WriteAllText(tmp, content, new UTF8Encoding(false));
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }

        static void QuarantineCorrupt(string path)
        {
            try
            {
                string dest = path + CorruptSuffix;
                if (File.Exists(dest)) File.Delete(dest);
                if (File.Exists(path)) File.Move(path, dest);
            }
            catch { }
        }

        static void DeleteQuietly(string path)
        {
            try { if (File.Exists(path)) File.Delete(path); }
            catch { }
        }

        static string NormalizeHash(string hash)
        {
            if (string.IsNullOrEmpty(hash) || hash.Length != 64) return null;
            for (int i = 0; i < 64; i++)
            {
                char c = hash[i];
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return null;
            }
            return hash.ToLowerInvariant();
        }

        static string Sanitize(string text)
        {
            return text.Replace("\r", "").Replace("\n", "").Replace("\0", "");
        }
    }
}
