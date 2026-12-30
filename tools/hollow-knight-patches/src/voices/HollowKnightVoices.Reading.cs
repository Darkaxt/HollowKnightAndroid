#if UNITY_ANDROID && !UNITY_EDITOR
using InControl;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>Scroll Lock and Auto Scroll: what VoiceReading needs to know, and what the dialogue box asks it.</summary>
    public sealed partial class HollowKnightVoices
    {
        // A source that still "plays" this long after its line should have ended does not count.
        const float LineGraceSeconds = 2f;
        // Less than this much of a line is a recording that broke off.
        const float HeardShare = 0.5f;

        readonly VoiceReading _reading = new VoiceReading();
        float _lineSeconds, _lineElapsed;

        /// <summary>A line has really started and not ended. False while one is only loading.</summary>
        public static bool IsHeard { get { return _current != null && _current.LineHeard; } }

        bool LineHeard { get { return _started && _lineElapsed <= _lineSeconds + LineGraceSeconds; } }

        float LineProgress { get { return _lineSeconds > 0f ? _lineElapsed / _lineSeconds : 1f; } }

        internal static bool PageLocked
        {
            get { return _current != null && _current._reading.Locked(Settings.ScrollLock, IsHeard); }
        }

        internal static bool ShowsPageMark(bool more)
        {
            return _current == null || _current._reading.ShowsMark(Settings, IsHeard, more);
        }

        internal static bool TurnsPage(bool more)
        {
            if (_current == null || _current.GamePaused()) return false;
            return _current._reading.Step(Settings, IsHeard, _current.LineProgress, more, Time.deltaTime);
        }

        internal static bool TakeSilentTurn()
        {
            return _current != null && _current._reading.TakeSilentTurn();
        }

        void ReadPage(string recording, float share)
        {
            bool heard = recording != null && VoiceSaveDataHost.Store.Get(VoiceReading.HeardPrefix + recording) != null;
            _reading.PageShown(recording, heard, share, ContinueHeld());
        }

        // How much of its <page> the box has shown at the end of this page of its own.
        static float ShareShown(MonoBehaviour box, int shown, string rawText, int firstChar)
        {
            string text;
            int next;
            HollowKnightVoiceRuntime.TryReadPageText(box, shown + 1, out text, out next);
            return VoiceDialogue.ShareShown(rawText, firstChar, next);
        }

        void LineBegan(float seconds)
        {
            _lineSeconds = seconds;
            _lineElapsed = 0f;
            _reading.LineStarted(_wanted);
        }

        void LineStopped(bool byItself)
        {
            if (_wanted == null) return;
            bool toTheEnd = byItself && _started && LineProgress >= HeardShare;
            if (_reading.LineEnded(_wanted, toTheEnd))
                VoiceSaveDataHost.Store.Set(VoiceReading.HeardPrefix + _wanted, "1");
        }

        // The buttons that turn a page (InputHandler.WasSkipButtonPressed and the box's own listeners).
        static bool ContinueHeld()
        {
            HeroActions actions = InputHandler.Instance != null ? InputHandler.Instance.inputActions : null;
            if (actions == null) return false;
            return Down(actions.menuSubmit) || Down(actions.menuCancel) || Down(actions.jump) || Down(actions.attack) ||
                Down(actions.cast) || Down(actions.dash) || Down(actions.superDash) || Down(actions.dreamNail) ||
                Down(actions.quickCast) || Down(actions.quickMap) || Down(actions.openInventory);
        }

        static bool Down(PlayerAction action) { return action != null && action.IsPressed; }
    }
}
#endif
