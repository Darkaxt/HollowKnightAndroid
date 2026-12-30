namespace DualSouls.Voices
{
    /// <summary>
    /// Decides when a dialogue page may be passed and when it turns by itself (V12, rows 41 to 45).
    ///
    /// Everything counts from a line that is really heard. While one is only loading nothing is
    /// locked: Unity finishes loads in order, and a missing or broken recording never starts.
    ///
    /// The rules and waits come from Hallownest Vocalized's AutoScroll and ScrollLock
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public sealed class VoiceReading
    {
        /// <summary>Before the recording's name in what is kept per save.</summary>
        public const string HeardPrefix = "heard.";

        enum Line { None, Waiting, Heard, Over }

        string _name;
        Line _line;
        bool _firstTime;
        float _share = 1f;
        float _waited;
        bool _wasLocked;
        bool _holding, _holdUsed;
        bool _silentTurn;
        bool _conversation, _halfway;

        public static float WaitSeconds(VoiceScrollSpeed speed)
        {
            switch (speed)
            {
                case VoiceScrollSpeed.Instant: return 0f;
                case VoiceScrollSpeed.Fast: return 0.25f;
                case VoiceScrollSpeed.Slow: return 1f;
                default: return 0.6f;
            }
        }

        // ── What happens ───────────────────────────────────────────────────

        /// <summary>
        /// recording: null when the page has none. share: how much of the recording's text has been
        /// shown at the end of this page; less than 1 when the box needs another page for it.
        /// holding: a continue button is down, the one that brought this page.
        /// </summary>
        public void PageShown(string recording, bool heardBefore, float share, bool holding)
        {
            _name = recording;
            _line = recording == null ? Line.None : Line.Waiting;
            _firstTime = !heardBefore;
            if (recording != null) _conversation = true;
            _halfway = false;
            PageContinued(share, holding);
        }

        /// <summary>Another page of the box with the text of the same recording.</summary>
        public void PageContinued(float share, bool holding)
        {
            _share = share;
            _waited = 0f;
            _wasLocked = false;
            _silentTurn = false;
            _holding = _holdUsed = holding;
        }

        public void LineStarted(string name)
        {
            if (_line == Line.Waiting && name == _name) _line = Line.Heard;
        }

        /// <summary>True when the page's recording has now been heard to its end for the first time.</summary>
        public bool LineEnded(string name, bool toTheEnd)
        {
            if (name != _name || (_line != Line.Waiting && _line != Line.Heard)) return false;
            if (_line != Line.Heard || !toTheEnd)
            {
                _line = Line.None;
                return false;
            }
            _line = Line.Over;
            bool first = _firstTime;
            _firstTime = false;
            return first;
        }

        /// <summary>closed: false in the middle of a two-part conversation.</summary>
        public void BoxHidden(bool closed)
        {
            if (!closed)
            {
                _halfway = true;
                return;
            }
            _line = Line.None;
            _conversation = _halfway = false;
        }

        /// <summary>Every frame: a button that was let go may turn a page again.</summary>
        public void Hold(bool holding)
        {
            _holding = holding;
            if (!holding) _holdUsed = false;
        }

        // ── What follows from it ───────────────────────────────────────────

        /// <summary>
        /// A spoken conversation is open, also between its two parts. The second part does not
        /// always come: then it is over when the player can move again.
        /// </summary>
        public bool InConversation(bool playerIsFree)
        {
            return _conversation && !(_halfway && playerIsFree);
        }

        /// <summary>heard: a line can be heard now; false also for one that should have ended long ago.</summary>
        public bool Locked(bool scrollLock, bool heard)
        {
            // Where the text goes on, the next page is locked instead.
            return scrollLock && heard && _firstTime && _line == Line.Heard && _share >= 1f;
        }

        /// <summary>The mark for "go on" shows once the page may be passed, and not where it turns by itself.</summary>
        public bool ShowsMark(VoiceSettings settings, bool heard, bool more)
        {
            if (Locked(settings.ScrollLock, heard)) return false;
            return !(settings.ScrollLock && settings.AutoScroll && more && _line != Line.None);
        }

        /// <summary>
        /// Every frame while a finished page waits. True: turn it now. more: false at the end of the
        /// conversation, which Auto Scroll leaves to the player. progress: played share of the line.
        /// </summary>
        public bool Step(VoiceSettings settings, bool heard, float progress, bool more, float seconds)
        {
            bool locked = Locked(settings.ScrollLock, heard);
            bool released = _wasLocked && !locked;
            _wasLocked = locked;
            if (released && _holding && !_holdUsed)
            {
                _holdUsed = true;
                return true;
            }
            bool spoken = _line == Line.Over || (_line == Line.Heard && _share < 1f && progress >= _share);
            if (!settings.AutoScroll || !more || !spoken)
            {
                _waited = 0f;
                return false;
            }
            _waited += seconds;
            if (_waited < WaitSeconds(settings.AutoScrollSpeed)) return false;
            _waited = 0f;
            _silentTurn = true;
            return true;
        }

        /// <summary>The page that turns now does so without the game's sound. Asked once per turn.</summary>
        public bool TakeSilentTurn()
        {
            bool silent = _silentTurn;
            _silentTurn = false;
            return silent;
        }
    }
}
