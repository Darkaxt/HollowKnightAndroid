using System;
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>
    /// Which line is the present one, and what follows it. Every line and every end gets a number of its
    /// own, so whoever started a line can tell it from another one that plays by now.
    /// </summary>
    public sealed class VoiceLineOrder
    {
        readonly List<string> _parts = new List<string>();
        VoiceEffect _effect;
        int _line, _series;
        static int _lastSeries; // whoever keeps a number may outlive this object

        /// <summary>The line that plays or is read, or the end after it.</summary>
        public int Line { get { return _line; } }

        /// <summary>That very line still plays or is read. Never for 0.</summary>
        public bool IsCurrent(int line) { return line != 0 && line == _line; }

        /// <summary>One of the parts that PlayParts started under this number plays or is read. Never for 0.</summary>
        public bool InSeries(int series) { return series != 0 && series == _series; }

        /// <summary>Another line takes the place of the one before, and of the parts still to come.</summary>
        public int Begin()
        {
            Next();
            return _line;
        }

        /// <summary>Somebody stopped the line: nothing follows.</summary>
        public void End() { Next(); }

        void Next()
        {
            _line++;
            _series = 0;
            _parts.Clear();
        }

        /// <summary>
        /// Plays the first of these that [play] can play; the others follow it. Returns the number of
        /// the series, or 0 when there is none to play. [play] calls Begin for a line it plays.
        /// </summary>
        public int PlayParts(IList<string> names, VoiceEffect effect, Func<string, VoiceEffect, bool> play)
        {
            return PlayFirst(names, effect, play, ++_lastSeries);
        }

        /// <summary>The line has ended by itself or could not be read. Nobody stopped it, so its next part follows.</summary>
        public void LineOver(Action end, Func<string, VoiceEffect, bool> play)
        {
            var rest = new List<string>(_parts);
            VoiceEffect effect = _effect;
            int series = _series;
            end();
            PlayFirst(rest, effect, play, series);
        }

        int PlayFirst(IList<string> names, VoiceEffect effect, Func<string, VoiceEffect, bool> play, int series)
        {
            for (int i = 0; i < names.Count; i++)
            {
                if (!play(names[i], effect)) continue;
                for (int next = i + 1; next < names.Count; next++) _parts.Add(names[next]);
                _effect = effect;
                _series = series;
                return series;
            }
            return 0;
        }
    }
}
