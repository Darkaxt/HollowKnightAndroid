#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>What follows a line: the next part of the same text, or nothing.</summary>
    public sealed partial class HollowKnightVoices
    {
        readonly VoiceLineOrder _order = new VoiceLineOrder();

        /// <summary>The line that has just been asked for, to tell it from others later.</summary>
        internal static int LineNumber { get { return _current != null ? _current._order.Line : 0; } }

        /// <summary>That very line still plays or is read: it has neither ended nor been replaced.</summary>
        internal static bool IsCurrent(int line) { return _current != null && _current._order.IsCurrent(line); }

        /// <summary>Stops that very line, and nothing when another one plays by now.</summary>
        internal static void Stop(int line)
        {
            if (IsCurrent(line)) Stop();
        }

        internal static bool InSeries(int series) { return _current != null && _current._order.InSeries(series); }

        /// <summary>
        /// Plays recordings one after the other, until another line, Stop or a new scene.
        /// Parts that are not there are left out; false when none is.
        /// </summary>
        public static bool PlayParts(List<string> names, VoiceEffect effect)
        {
            return StartSeries(names, effect) != 0;
        }

        /// <summary>The same, for telling later whether it is still these that play. 0 when none is there.</summary>
        internal static int StartSeries(List<string> names, VoiceEffect effect)
        {
            return _current == null || names == null ? 0 : _current._order.PlayParts(names, effect, PlayPart);
        }

        static bool PlayPart(string name, VoiceEffect effect) { return Play(name, effect, 0f); }

        void LineOver()
        {
            _order.LineOver(() =>
            {
                LineStopped(true);
                End();
            }, PlayPart);
        }
    }
}
#endif
