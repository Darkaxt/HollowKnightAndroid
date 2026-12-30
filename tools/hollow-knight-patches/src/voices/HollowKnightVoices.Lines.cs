#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>What follows a line: the next part of the same text, or nothing.</summary>
    public sealed partial class HollowKnightVoices
    {
        readonly VoiceLineOrder _order = new VoiceLineOrder();

        /// <summary>
        /// Plays recordings one after the other, until another line, Stop or a new scene.
        /// Parts that are not there are left out; false when none is.
        /// </summary>
        public static bool PlayParts(List<string> names, VoiceEffect effect)
        {
            return StartSeries(names, effect) != 0;
        }

        static int StartSeries(List<string> names, VoiceEffect effect)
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
