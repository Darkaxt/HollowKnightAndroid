using System;

namespace DualSouls.Mods
{
    /// <summary>
    /// GAME SPEED and FAST TRANSITIONS both set the game's time scale; this decides whose turn it is (#179).
    /// A room change takes over the normal speed and the speed GAME SPEED set, and gives back the speed that
    /// is selected when it ends. Every other scale belongs to the game (a pause, a hit) and is left alone.
    /// </summary>
    public sealed class SpeedRule
    {
        public const float TransitionScale = 2.5f;

        float _selected = 1f;
        float _written;      // the selected speed while the game still runs at it, otherwise 0
        bool _changing;      // the scale of the room change was set and not yet given back
        bool _used;

        /// <summary>The speed chosen in GAME SPEED; 1 is normal.</summary>
        public void Select(float speed) { _selected = speed; }

        /// <summary>GAME SPEED, every frame before <see cref="Change"/>: the scale to run at.</summary>
        public float Play(float scale)
        {
            // The game wrote something else since; the same number later is then the game's own.
            if (!Same(scale, _written)) _written = 0f;
            return _selected != 1f && Same(scale, 1f) ? Write() : scale;
        }

        /// <summary>FAST TRANSITIONS, every frame: the scale to run at.</summary>
        public float Change(float scale, bool running)
        {
            if (running)
            {
                if (!Same(scale, 1f) && !(_written != 0f && Same(scale, _written))) return scale;
                _changing = true;
                _written = 0f;
                return TransitionScale;
            }
            bool giveBack = _changing && Same(scale, TransitionScale);
            _changing = false;
            return giveBack ? Write() : scale;
        }

        /// <summary>True once after a speed was set: the game then has to work out its own scale again.</summary>
        public bool Release()
        {
            bool used = _used;
            _used = false;
            return used;
        }

        float Write()
        {
            if (_selected != 1f)
            {
                _written = _selected;
                _used = true;
            }
            return _selected;
        }

        static bool Same(float a, float b) { return Math.Abs(a - b) < 0.0001f; }
    }
}
