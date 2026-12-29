using System;
using System.Collections.Generic;

namespace DualSouls.Mods
{
    /// <summary>
    /// Functions that each run once a frame, in the order they were added. One that throws is logged and
    /// stops neither the others nor the caller; as it may throw in every frame, the same error is logged
    /// again only now and then.
    /// </summary>
    public sealed class FrameSteps
    {
        const int Repeat = 600;   // frames

        sealed class Step
        {
            public string Name, Error;
            public Action Run;
            public int Silent;
        }

        readonly List<Step> _steps = new List<Step>();
        readonly Action<string> _log;

        public FrameSteps(Action<string> log) { _log = log; }

        public FrameSteps Add(string name, Action run)
        {
            _steps.Add(new Step { Name = name, Run = run });
            return this;
        }

        public void Run()
        {
            for (int i = 0; i < _steps.Count; i++)
            {
                try { _steps[i].Run(); }
                catch (Exception error) { Report(_steps[i], error); }
            }
        }

        void Report(Step step, Exception error)
        {
            string text = error.GetType().Name + ": " + error.Message;
            if (text == step.Error && ++step.Silent < Repeat) return;
            step.Error = text;
            step.Silent = 0;
            _log("[DualSouls] main screen, " + step.Name + ": " + error);
        }
    }
}
