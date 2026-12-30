namespace DualSouls.Voices
{
    public enum VoiceCreditsKind { Game, FromExtras, AfterEnding }

    /// <summary>
    /// What the menu extras decide, apart from showing it: title picture, menu style, which credits
    /// (V17, rows 53 to 56).
    ///
    /// The rules and numbers come from Hallownest Vocalized's audio loader
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized-AudioLoader, MIT).
    /// </summary>
    public static class VoiceExtraChoices
    {
        public const string StyleOurs = "ours", StyleGame = "game";
        public const string TitleScene = "Menu_Title", MenuCreditsScene = "Menu_Credits", EndCreditsScene = "End_Credits";
        public const int AlternativeTitleOdds = 1000;

        /// <param name="roll">From 0 up to, but without, AlternativeTitleOdds.</param>
        public static bool ShowsAlternativeTitle(bool pageOpened, int roll) { return pageOpened && roll == 0; }

        /// <summary>
        /// The style selects itself until the player has chosen one. A style the game has just unlocked is
        /// shown the way the game does it, and counts as a choice.
        /// </summary>
        public static bool SelectsOurStyle(string choice, bool gameUnlockedOne)
        {
            return !gameUnlockedOne && choice != StyleGame;
        }

        /// <summary>
        /// The voices came on when the title was there already, so its hooks saw nothing. Before the title
        /// and in play they still will.
        /// </summary>
        public static bool FollowsTitle(string scene, bool titleMade) { return titleMade && scene == TitleScene; }

        public static bool IsVoicedEnding(string scene)
        {
            return scene == "Cinematic_Ending_C" || scene == "Cinematic_Ending_D" || scene == "Cinematic_Ending_E";
        }

        /// <param name="available">The voices are on and the credits are installed.</param>
        /// <param name="ending">One of the endings with voices came before, in this game.</param>
        /// <param name="asked">Our own entry in Extras was used.</param>
        public static VoiceCreditsKind Credits(string scene, bool available, bool ending, bool asked)
        {
            if (!available) return VoiceCreditsKind.Game;
            if (scene == EndCreditsScene && ending) return VoiceCreditsKind.AfterEnding;
            if (scene == MenuCreditsScene && asked) return VoiceCreditsKind.FromExtras;
            return VoiceCreditsKind.Game;
        }
    }

    /// <summary>The four cards before the names scroll: when each is seen, and how strongly.</summary>
    public static class VoiceCreditsCards
    {
        // Seconds in black, to fade in, to be read, to fade out.
        static readonly float[,] Times =
        {
            { 3f, 0.1f, 5.5f, 0.5f },
            { 0f, 0.3f, 5.5f, 0.3f },
            { 0f, 0.3f, 6.5f, 0.3f },
            { 0f, 0.3f, 6f, 0.1f },
        };

        public const int Count = 4;

        /// <summary>The card at that moment, or Count when all are over; alpha 0 when it is not seen yet.</summary>
        public static int At(float seconds, out float alpha)
        {
            for (int card = 0; card < Count; card++)
            {
                float wait = Times[card, 0], fadeIn = Times[card, 1], seen = Times[card, 2], fadeOut = Times[card, 3];
                if (seconds < wait + fadeIn + seen + fadeOut)
                {
                    float into = seconds - wait;
                    if (into <= 0f) alpha = 0f;
                    else if (into < fadeIn) alpha = into / fadeIn;
                    else if (into < fadeIn + seen) alpha = 1f;
                    else alpha = 1f - (into - fadeIn - seen) / fadeOut;
                    if (alpha < 0f) alpha = 0f;
                    return card;
                }
                seconds -= wait + fadeIn + seen + fadeOut;
            }
            alpha = 0f;
            return Count;
        }
    }

    /// <summary>How far the names move. Distances are for a screen 1080 high and grow with it.</summary>
    public sealed class VoiceCreditsScroll
    {
        const float ScreenHeight = 1080f;
        const float Speed = 116f, HeldSpeed = 1250f, WheelStep = 200f, End = 52395f;
        const float RestSeconds = 0.8f;

        float _rest;

        /// <summary>
        /// Pixels to move up in this frame. By itself it goes on after the player let go for a moment.
        /// </summary>
        /// <param name="held">1 while down is held, -1 for up, else 0.</param>
        /// <param name="touching">A finger lies on the screen.</param>
        /// <param name="drag">Pixels that finger moved up.</param>
        public float Step(float seconds, int held, bool touching, float drag, float wheel, float height)
        {
            float scale = height / ScreenHeight;
            if (held != 0 || touching || wheel != 0f)
            {
                _rest = RestSeconds;
                return drag + (wheel * WheelStep + held * HeldSpeed * seconds) * scale;
            }
            if (_rest > 0f)
            {
                _rest -= seconds;
                return 0f;
            }
            return Speed * seconds * scale;
        }

        public static bool AtEnd(float y, float height) { return y >= End * (height / ScreenHeight); }
    }
}
