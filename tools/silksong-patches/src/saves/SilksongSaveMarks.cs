#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;

public static class SilksongSaveMarks
{
    // Silksong writes into a folder per account, which is "default" without Steam or GOG running.
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Bootstrap()
    {
        SaveMarksHost.Configure("silksong", "default");
        DualSouls.Saves.SaveMarks.SlotCleared = DualSouls.Mods.Silksong.SilksongGameplayFeatures.ForgetBenches;
    }
}
#endif
