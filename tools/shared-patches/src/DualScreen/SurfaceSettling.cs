using System;

namespace DualSouls.DualScreen
{
    /// <summary>
    /// Decides when the lower screen's surface may be used: it was ready for ten frames in a row and stayed
    /// the same surface. Android can take it away or replace it at any moment, also by one of the same size,
    /// and then the count starts again (#177). One limit covers the wait for it and the count.
    /// </summary>
    public sealed class SurfaceSettling
    {
        public const int Frames = 10;
        /// <summary>Seconds before a bring-up that never gets a stable surface gives up.</summary>
        public const float Limit = 5f;
        // One long frame, such as a load, must not use up the time Android had no chance to answer in.
        const float LongestFrame = 0.1f;

        int _frames;
        long _generation;
        float _waited;

        public bool Expired { get { return _waited > Limit; } }
        public long Generation { get { return _generation; } }

        /// <summary>Called once a frame. True on the frame that completes the count.</summary>
        public bool Observe(bool ready, long generation, float frameTime)
        {
            _waited += Math.Min(frameTime, LongestFrame);
            if (Expired) return false;
            if (!ready) { _frames = 0; return false; }
            if (_frames > 0 && generation != _generation) _frames = 0;
            _generation = generation;
            return ++_frames >= Frames;
        }
    }
}
