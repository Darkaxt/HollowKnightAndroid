#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;

public static class HollowKnightSaveMarks
{
    // Hollow Knight writes user1.dat straight into the app's files folder.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        SaveMarksHost.Configure("hollow-knight", "");
        EarnedAchievementsHost.Configure("hollow-knight");
        DualSouls.Saves.SaveMarks.SlotCleared = HkStageHooks.ForgetBenches;
        DualSouls.Saves.SaveMarks.SlotCleared += DualSouls.Voices.VoiceSaveDataHost.OnSlotCleared;
        DualSouls.Saves.SaveMarks.SaveWritten += DualSouls.Voices.VoiceSaveDataHost.OnBeforeSaveWritten;
    }
}
#endif
