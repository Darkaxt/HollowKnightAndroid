namespace DualSouls.Controllers
{
    /// <summary>
    /// Decides, frame by frame, what to do with a finger on a menu when the game may not have seen it land.
    /// A press the game took stays with the game, so one tap never acts twice.
    /// </summary>
    public sealed class LostPress
    {
        public enum Finger { None, Began, Held, Ended, Canceled }

        /// <summary>Drop lets go of the control without a click.</summary>
        public enum Step { None, Down, Hold, Click, Drop }

        /// <summary>Whether the finger on the glass is ours.</summary>
        public bool Held { get; private set; }

        /// <param name="menuOpen">The menu takes touches now.</param>
        /// <param name="gameTookIt">The game's own input module has a press since this finger landed.</param>
        public Step Next(Finger finger, bool menuOpen, bool gameTookIt)
        {
            if (!Held)
            {
                if (finger != Finger.Began || !menuOpen || gameTookIt) return Step.None;
                Held = true;
                return Step.Down;
            }
            if (menuOpen && !gameTookIt && finger == Finger.Held) return Step.Hold;
            Held = false;
            return menuOpen && !gameTookIt && finger == Finger.Ended ? Step.Click : Step.Drop;
        }
    }
}
