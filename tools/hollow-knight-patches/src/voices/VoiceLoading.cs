namespace DualSouls.Voices
{
    /// <summary>
    /// Decides what the notice about opening the recordings says, and when (V1.8).
    /// Times are seconds of any clock that only goes forward.
    /// </summary>
    public sealed class VoiceLoading
    {
        public const float DelaySeconds = 0.5f;
        public const float FailureSeconds = 4f;
        public const string FailureText = "Voices could not be loaded";

        enum Phase { Idle, Loading, Failed }

        Phase _phase;
        float _since;
        int _files;
        int _percent;
        string _text;

        public int Percent { get { return _percent; } }

        /// <summary>No file, nothing to say.</summary>
        public void Begin(int files, float now)
        {
            _files = files;
            _phase = files > 0 ? Phase.Loading : Phase.Idle;
            _since = now;
            _percent = 0;
            _text = null;
        }

        /// <summary>filesDone counts unreadable files too; current is the open request's progress, 0 to 1.</summary>
        public void Report(int filesDone, float current)
        {
            if (_phase != Phase.Loading) return;
            if (!(current > 0f)) current = 0f;
            else if (current > 1f) current = 1f;
            int percent = (int)((filesDone + current) / _files * 100f);
            if (percent > 100) percent = 100;
            // Never backwards: a request may start again from 0 before its file counts as done.
            if (percent <= _percent) return;
            _percent = percent;
            _text = null;
        }

        public void End(bool usable, float now)
        {
            if (_phase != Phase.Loading) return;
            _phase = usable ? Phase.Idle : Phase.Failed;
            _since = now;
        }

        /// <summary>The text to show now, or null for no notice.</summary>
        public string Text(float now)
        {
            float passed = now - _since;
            if (_phase == Phase.Failed) return passed < FailureSeconds ? FailureText : null;
            if (_phase != Phase.Loading || passed < DelaySeconds) return null;
            return _text ?? (_text = "Loading voices " + _percent + " %");
        }
    }
}
