using System;
using System.Collections.Generic;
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
    /// records the SHA-256 hash of the game save it belongs to so a foreign or downloaded save
    /// in the same slot is ignored. Writes use temp-file + rename and only run while voices are on.
    /// </summary>
    public sealed class VoiceSaveData
    {
        const string VersionHeader = "#version=1";
        const string SavePrefix = "#save=";
        const string TempSuffix = ".tmp";
        const string CorruptSuffix = ".corrupt";

        readonly object _gate = new object();
        readonly string _folder;
        readonly Dictionary<string, string> _values = new Dictionary<string, string>(StringComparer.Ordinal);

        int _activeSlot = -1;
        string _boundSaveHash;
        bool _dirty;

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
                    if (_values.Remove(cleanKey)) _dirty = true;
                    return;
                }
                string cleanVal = Sanitize(value);
                string existing;
                if (_values.TryGetValue(cleanKey, out existing) && string.Equals(existing, cleanVal, StringComparison.Ordinal))
                    return;
                _values[cleanKey] = cleanVal;
                _dirty = true;
            }
        }

        /// <summary>
        /// Loads the store for [slot] if its file matches [saveHash].
        /// A foreign save (mismatched hash) or damaged file counts as empty;
        /// a damaged file is moved aside to *.corrupt.
        /// </summary>
        public bool LoadForSlot(int slot, string saveHash)
        {
            lock (_gate)
            {
                _activeSlot = slot;
                _boundSaveHash = NormalizeHash(saveHash);
                _values.Clear();
                _dirty = false;
                if (slot < 1 || string.IsNullOrEmpty(_folder)) return false;
                return ReadFileIntoValues(SlotPath(slot), _boundSaveHash);
            }
        }

        /// <summary>
        /// Writes the active slot's data atomically (temp file + rename) when voices are on
        /// and either data changed or the save file's hash updated.
        /// </summary>
        public bool Flush(string newSaveHash, bool voicesEnabled)
        {
            if (!voicesEnabled) return false;
            string path;
            string content;
            string normalized = NormalizeHash(newSaveHash);
            lock (_gate)
            {
                if (_activeSlot < 1 || string.IsNullOrEmpty(_folder) || string.IsNullOrEmpty(normalized))
                    return false;
                bool hashChanged = !string.Equals(_boundSaveHash, normalized, StringComparison.Ordinal);
                if (!_dirty && !hashChanged) return false;
                _boundSaveHash = normalized;
                _dirty = false;
                path = SlotPath(_activeSlot);
                content = SerializeLocked(_boundSaveHash);
            }
            WriteAtomic(path, content);
            return true;
        }

        /// <summary>Queues Flush off the main thread so saving never stalls a frame.</summary>
        public void FlushAsync(string newSaveHash, bool voicesEnabled)
        {
            if (!voicesEnabled) return;
            ThreadPool.QueueUserWorkItem(_ =>
            {
                try { Flush(newSaveHash, true); }
                catch { }
            });
        }

        /// <summary>Clears a slot's stored data (and in-memory state if active).</summary>
        public void ClearSlot(int slot)
        {
            lock (_gate)
            {
                if (_activeSlot == slot)
                {
                    _values.Clear();
                    _boundSaveHash = null;
                    _dirty = false;
                }
            }
            DeleteQuietly(SlotPath(slot));
            DeleteQuietly(SlotPath(slot) + TempSuffix);
        }

        /// <summary>Copies a slot's voice data to another slot (e.g. when a save is copied).</summary>
        public void CopySlot(int fromSlot, int toSlot, string targetSaveHash)
        {
            if (fromSlot < 1 || toSlot < 1 || fromSlot == toSlot) return;
            string src = SlotPath(fromSlot);
            string dst = SlotPath(toSlot);
            lock (_gate)
            {
                if (!File.Exists(src))
                {
                    DeleteQuietly(dst);
                    return;
                }
                string content = File.ReadAllText(src, Encoding.UTF8);
                string normalized = NormalizeHash(targetSaveHash);
                if (!string.IsNullOrEmpty(normalized))
                    content = ReplaceSaveHash(content, normalized);
                WriteAtomic(dst, content);
            }
        }

        /// <summary>Copies the active save's voice data into a save-state sidecar.</summary>
        public void SaveState(int profileSlot, int stateSlot, bool voicesEnabled)
        {
            if (!voicesEnabled || profileSlot < 1) return;
            string path = StatePath(profileSlot, stateSlot);
            string content;
            lock (_gate)
            {
                if (_activeSlot != profileSlot || string.IsNullOrEmpty(_boundSaveHash)) return;
                content = SerializeLocked(_boundSaveHash);
            }
            WriteAtomic(path, content);
        }

        /// <summary>Restores voice data from a save-state sidecar after LOAD FROM SLOT.</summary>
        public bool LoadState(int profileSlot, int stateSlot, string currentSaveHash)
        {
            lock (_gate)
            {
                _activeSlot = profileSlot;
                _boundSaveHash = NormalizeHash(currentSaveHash);
                _values.Clear();
                _dirty = false;
                string path = StatePath(profileSlot, stateSlot);
                if (!File.Exists(path)) return false;
                bool ok = ReadFileIntoValues(path, null);
                if (ok) _dirty = true;
                return ok;
            }
        }

        public static string HashFile(string path)
        {
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return null;
            return HashBytes(File.ReadAllBytes(path));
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

        bool ReadFileIntoValues(string path, string expectedHash)
        {
            if (!File.Exists(path)) return false;
            string[] lines;
            try { lines = File.ReadAllLines(path, Encoding.UTF8); }
            catch
            {
                QuarantineCorrupt(path);
                return false;
            }
            if (lines.Length < 2 || !string.Equals(lines[0], VersionHeader, StringComparison.Ordinal) ||
                !lines[1].StartsWith(SavePrefix, StringComparison.Ordinal))
            {
                QuarantineCorrupt(path);
                return false;
            }
            string fileHash = NormalizeHash(lines[1].Substring(SavePrefix.Length));
            if (string.IsNullOrEmpty(fileHash))
            {
                QuarantineCorrupt(path);
                return false;
            }
            if (!string.IsNullOrEmpty(expectedHash) && !string.Equals(fileHash, expectedHash, StringComparison.Ordinal))
                return false;

            var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 2; i < lines.Length; i++)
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

        string SerializeLocked(string hash)
        {
            var sb = new StringBuilder();
            sb.Append(VersionHeader).Append('\n');
            sb.Append(SavePrefix).Append(hash).Append('\n');
            var keys = new List<string>(_values.Keys);
            keys.Sort(StringComparer.Ordinal);
            for (int i = 0; i < keys.Count; i++)
                sb.Append(keys[i]).Append('=').Append(_values[keys[i]]).Append('\n');
            return sb.ToString();
        }

        static string ReplaceSaveHash(string content, string newHash)
        {
            string[] lines = content.Replace("\r\n", "\n").Split('\n');
            if (lines.Length >= 2 && lines[1].StartsWith(SavePrefix, StringComparison.Ordinal))
                lines[1] = SavePrefix + newHash;
            return string.Join("\n", lines);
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
