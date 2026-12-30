namespace DualSouls.Voices
{
    /// <summary>Seconds that really passed in the game: neither its pause nor the app's counts.</summary>
    public sealed class VoiceClock
    {
        bool _interrupted;

        public float Now { get; private set; }

        /// <summary>
        /// The app was paused or came back. Both can happen between two frames, and the
        /// frame after them lasts as long as the pause did.
        /// </summary>
        public void Interrupted() { _interrupted = true; }

        /// <summary>Once a frame. Returns the seconds that count.</summary>
        public float Advance(float frameSeconds, bool held)
        {
            float passed = held || _interrupted || !(frameSeconds > 0f) ? 0f : frameSeconds;
            _interrupted = false;
            Now += passed;
            return passed;
        }
    }
}
