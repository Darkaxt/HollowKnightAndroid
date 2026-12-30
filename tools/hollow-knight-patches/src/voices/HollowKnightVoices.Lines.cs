#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>What follows a line: the next part of the same text, or nothing.</summary>
    public sealed partial class HollowKnightVoices
    {
        readonly List<string> _parts = new List<string>();
        VoiceEffect _partsEffect;

        /// <summary>
        /// Plays recordings one after the other, until another line, Stop or a new scene.
        /// Parts that are not there are left out; false when none is.
        /// </summary>
        public static bool PlayParts(List<string> names, VoiceEffect effect)
        {
            if (_current == null || names == null) return false;
            for (int i = 0; i < names.Count; i++)
            {
                if (!Play(names[i], effect, 0f)) continue;
                _current._parts.AddRange(names.GetRange(i + 1, names.Count - i - 1));
                _current._partsEffect = effect;
                return true;
            }
            return false;
        }

        // The line has ended by itself or could not be read. Nobody stopped it, so its next part follows.
        void LineOver()
        {
            var rest = new List<string>(_parts);
            LineStopped(true);
            End();
            PlayParts(rest, _partsEffect);
        }
    }
}
#endif
