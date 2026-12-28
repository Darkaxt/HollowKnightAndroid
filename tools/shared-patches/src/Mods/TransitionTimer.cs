using System.Globalization;

namespace DualSouls.Mods
{
    /// <summary>What the last room change took, with FAST TRANSITIONS on or off, for the test commands (#160).</summary>
    public sealed class TransitionTimer
    {
        bool _running;
        float _since, _scale;
        string _last = "none";

        public bool Running { get { return _running; } }

        /// <summary>Called every frame; <paramref name="now"/> is unscaled time.</summary>
        public void Note(bool transitioning, float timeScale, float now)
        {
            if (transitioning && !_running) { _since = now; _scale = timeScale; }
            else if (transitioning && timeScale > _scale) _scale = timeScale;
            else if (!transitioning && _running)
                _last = (now - _since).ToString("0.00", CultureInfo.InvariantCulture) + "s@x" +
                    _scale.ToString("0.##", CultureInfo.InvariantCulture);
            _running = transitioning;
        }

        public override string ToString() { return _last; }
    }
}
