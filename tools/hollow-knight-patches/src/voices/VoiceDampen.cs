using System;

namespace DualSouls.Voices
{
    /// <summary>
    /// How far the game's sound is lowered under a voice, and when that is refused (V13, rows 46 and 47).
    /// The caller multiplies the listener's volume with the gain; no stored volume changes.
    ///
    /// Amount, time and rule come from Hallownest Vocalized's DampenAudio
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public sealed class VoiceDampen
    {
        public const float LowGain = 0.55f;
        public const float Seconds = 1f;
        public const float LowestGameVolume = 9f;

        float _depth; // 0 = as the game wants it, 1 = lowered

        /// <summary>The game's volumes, 0 to 10, have to be nearly full and none above the voice.</summary>
        public static bool Allowed(float master, float sound, float music, int voice)
        {
            return Fits(master, voice) && Fits(sound, voice) && Fits(music, voice);
        }

        /// <summary>
        /// Dampening holds while Dampen is on, volumes are eligible, and either a voice is heard,
        /// the shop or inventory is open, or a conversation is open (independent of Shop/Inventory narration switches, row 46).
        /// </summary>
        public static bool Wanted(bool dampenEnabled, bool allowed, bool isHeard, bool menuOpen, bool inConversation)
        {
            return dampenEnabled && allowed && (isHeard || menuOpen || inConversation);
        }

        static bool Fits(float volume, int voice)
        {
            return volume >= LowestGameVolume && volume <= voice;
        }

        /// <summary>Even steps for the ear: the same share of what is left in the same time.</summary>
        public float Gain { get { return _depth <= 0f ? 1f : (float)Math.Pow(LowGain, _depth); } }

        public float Advance(float seconds, bool wanted)
        {
            float step = seconds > 0f ? seconds / Seconds : 0f;
            _depth = wanted ? Math.Min(1f, _depth + step) : Math.Max(0f, _depth - step);
            return Gain;
        }

        public void Release() { _depth = 0f; }
    }
}
