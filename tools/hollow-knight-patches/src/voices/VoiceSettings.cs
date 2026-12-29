using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace DualSouls.Voices
{
    /// <summary>
    /// Reads and writes voices/settings.txt, shared with the launcher.
    /// Unknown lines are preserved and writes go through a temporary file and rename.
    /// </summary>
    public sealed class VoiceSettings
    {
        public const string FileName = "settings.txt";
        public const string VolumeKey = "volume";
        public const string PageOpenedKey = "page_opened";
        public const int MinVolume = 0;
        public const int MaxVolume = 10;
        public const int DefaultVolume = 10;

        static readonly UTF8Encoding Utf8NoBom = new UTF8Encoding(false);

        readonly string _path;
        readonly List<string> _lines = new List<string>();
        int _volume = DefaultVolume;
        bool _pageOpened;
        bool _fileKnown;
        DateTime _lastWriteUtc;
        long _lastLength;

        public VoiceSettings(string path)
        {
            _path = path ?? "";
            Load();
        }

        public string FilePath { get { return _path; } }

        public int Volume
        {
            get { return _volume; }
            set { _volume = ClampVolume(value); }
        }

        public bool PageOpened
        {
            get { return _pageOpened; }
            set { _pageOpened = value; }
        }

        /// <summary>Steps the volume bar by delta (e.g. -1 or +1 on pad), clamped to 0..10.</summary>
        public static int StepVolume(int current, int delta)
        {
            return ClampVolume(current + delta);
        }

        /// <summary>Maps a normalized horizontal touch/drag position (0..1) on the bar to 0..10.</summary>
        public static int VolumeFromNormalized(float normalized)
        {
            if (float.IsNaN(normalized) || normalized <= 0f) return MinVolume;
            if (normalized >= 1f) return MaxVolume;
            return ClampVolume((int)Math.Round(normalized * MaxVolume, MidpointRounding.AwayFromZero));
        }

        /// <summary>Maps a volume value (0..10) to a normalized bar position (0..1).</summary>
        public static float NormalizedFromVolume(int value)
        {
            return ClampVolume(value) / (float)MaxVolume;
        }

        public static int ClampVolume(int value)
        {
            if (value < MinVolume) return MinVolume;
            if (value > MaxVolume) return MaxVolume;
            return value;
        }

        public static bool TryParseVolume(string text, out int value)
        {
            value = DefaultVolume;
            if (string.IsNullOrEmpty(text)) return false;
            int parsed;
            if (!int.TryParse(text.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed))
                return false;
            if (parsed < MinVolume || parsed > MaxVolume) return false;
            value = parsed;
            return true;
        }

        /// <summary>Multiplies the voice volume (0-10) with the game's master volume (0-10).</summary>
        public static float EffectiveVolume(int voiceVolume, float masterVolume)
        {
            float voice = ClampVolume(voiceVolume) / (float)MaxVolume;
            float master = masterVolume / (float)MaxVolume;
            if (master < 0f) master = 0f;
            else if (master > 1f) master = 1f;
            return voice * master;
        }

        public bool Load()
        {
            _lines.Clear();
            _volume = DefaultVolume;
            _pageOpened = false;
            if (string.IsNullOrEmpty(_path) || !File.Exists(_path))
            {
                _fileKnown = false;
                _lastWriteUtc = DateTime.MinValue;
                _lastLength = -1;
                return false;
            }
            try
            {
                var info = new FileInfo(_path);
                string raw = File.ReadAllText(_path, Utf8NoBom);
                ParseLines(raw);
                _fileKnown = true;
                _lastWriteUtc = info.LastWriteTimeUtc;
                _lastLength = info.Length;
                return true;
            }
            catch (Exception)
            {
                _lines.Clear();
                _volume = DefaultVolume;
                return false;
            }
        }

        public bool ReloadIfChanged()
        {
            if (string.IsNullOrEmpty(_path)) return false;
            bool exists = File.Exists(_path);
            if (!exists)
            {
                if (!_fileKnown) return false;
                Load();
                return true;
            }
            try
            {
                var info = new FileInfo(_path);
                if (_fileKnown && info.LastWriteTimeUtc == _lastWriteUtc && info.Length == _lastLength)
                    return false;
            }
            catch (Exception)
            {
                return false;
            }
            Load();
            return true;
        }

        public bool Save()
        {
            if (string.IsNullOrEmpty(_path)) return false;
            try
            {
                string dir = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string content = FormatLines();
                string tmp = _path + ".tmp";
                File.WriteAllText(tmp, content, Utf8NoBom);
                ReplaceFile(tmp, _path);

                var info = new FileInfo(_path);
                _fileKnown = true;
                _lastWriteUtc = info.LastWriteTimeUtc;
                _lastLength = info.Length;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        void ParseLines(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return;
            string[] split = raw.Split('\n');
            for (int i = 0; i < split.Length; i++)
            {
                string line = split[i].TrimEnd('\r');
                if (i == split.Length - 1 && line.Length == 0) continue;
                _lines.Add(line);
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string key = line.Substring(0, eq).Trim();
                string val = line.Substring(eq + 1).Trim();
                if (string.Equals(key, VolumeKey, StringComparison.Ordinal))
                {
                    int parsed;
                    if (TryParseVolume(val, out parsed))
                        _volume = parsed;
                }
                else if (string.Equals(key, PageOpenedKey, StringComparison.Ordinal))
                {
                    _pageOpened = val == "1" || string.Equals(val, "true", StringComparison.OrdinalIgnoreCase);
                }
            }
        }

        string FormatLines()
        {
            var sb = new StringBuilder();
            bool wroteVolume = false;
            bool wroteOpened = false;
            for (int i = 0; i < _lines.Count; i++)
            {
                string line = _lines[i];
                int eq = line.IndexOf('=');
                if (eq > 0)
                {
                    string key = line.Substring(0, eq).Trim();
                    if (string.Equals(key, VolumeKey, StringComparison.Ordinal))
                    {
                        if (!wroteVolume)
                        {
                            sb.Append(VolumeKey).Append('=').Append(_volume.ToString(CultureInfo.InvariantCulture)).Append('\n');
                            wroteVolume = true;
                        }
                        continue;
                    }
                    if (string.Equals(key, PageOpenedKey, StringComparison.Ordinal))
                    {
                        if (_pageOpened && !wroteOpened)
                        {
                            sb.Append(PageOpenedKey).Append("=1\n");
                            wroteOpened = true;
                        }
                        continue;
                    }
                }
                sb.Append(line).Append('\n');
            }
            if (!wroteVolume)
                sb.Append(VolumeKey).Append('=').Append(_volume.ToString(CultureInfo.InvariantCulture)).Append('\n');
            if (_pageOpened && !wroteOpened)
                sb.Append(PageOpenedKey).Append("=1\n");
            return sb.ToString();
        }

        static void ReplaceFile(string tempPath, string targetPath)
        {
            if (File.Exists(targetPath))
            {
                try
                {
                    File.Replace(tempPath, targetPath, null);
                    return;
                }
                catch (Exception)
                {
                    File.Delete(targetPath);
                }
            }
            File.Move(tempPath, targetPath);
        }
    }
}
