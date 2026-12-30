#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;

namespace DualSouls.Voices
{
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// Zote recites his 57 precepts (V14, row 51), for the button on the Voices page. Any other line, a
    /// dialogue, the title screen and switching the voices off end it.
    ///
    /// Does the work of Hallownest Vocalized's EternalOrdeal
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT), which has two keys held for it.
    /// </summary>
    internal static class VoicePrecepts
    {
        static readonly string FirstRecording = VoicePreceptList.From(1)[0];

        static int _series;

        internal static bool Available { get { return HollowKnightVoices.Has(FirstRecording); } }

        internal static bool Playing { get { return HollowKnightVoices.InSeries(_series); } }

        internal static void Toggle()
        {
            if (Playing) HollowKnightVoices.Stop();
            else if (Available) StartFrom(1);
        }

        internal static bool StartFrom(int precept)
        {
            List<string> names = VoicePreceptList.From(precept);
            _series = HollowKnightVoices.StartSeries(names, VoiceRooms.ForScene(SceneManager.GetActiveScene().name));
            return _series != 0;
        }
    }
}
#endif
