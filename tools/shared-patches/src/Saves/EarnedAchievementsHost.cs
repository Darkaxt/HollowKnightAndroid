// Connects EarnedAchievements to the running game, the same way in both games.
#if UNITY_ANDROID && !UNITY_EDITOR
using System.IO;
using DualSouls.Saves;
using UnityEngine;

public static class EarnedAchievementsHost
{
    /// <param name="game">The launcher's name for the game.</param>
    public static void Configure(string game)
    {
        string folder = Path.Combine(Application.persistentDataPath, EarnedAchievements.Folder);
        EarnedAchievements.Problem = message => Debug.LogWarning("[Achievements] " + message);
        EarnedAchievements.Configure(
            Path.Combine(folder, game + ".txt"), Path.Combine(folder, game + EarnedAchievements.AccountSuffix));
    }
}
#endif
