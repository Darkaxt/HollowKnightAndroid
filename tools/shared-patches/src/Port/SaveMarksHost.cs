// Connects SaveMarks to the running game. Both games have the same members, only the folder differs.
#if UNITY_ANDROID && !UNITY_EDITOR
using System.IO;
using DualSouls.Saves;
using UnityEngine;

public static class SaveMarksHost
{
    /// <param name="game">The launcher's name for the game.</param>
    /// <param name="saves">The game's save folder below the app's files; empty for the files folder itself.</param>
    public static void Configure(string game, string saves)
    {
        string root = Application.persistentDataPath;
        SaveMarks.Problem = message => Debug.LogWarning("[SaveMarks] " + message);
        SaveMarks.Configure(
            Path.Combine(root, SaveMarks.Folder, game + ".txt"),
            CurrentSlot,
            slot => Path.Combine(root, saves, slot == 0 ? SaveMarks.SharedFile : "user" + slot + ".dat"));
        Debug.Log("[SaveMarks] ready for " + game);
    }

    static int CurrentSlot()
    {
        var game = GameManager.UnsafeInstance;
        return game == null || game.IsMenuScene() ? -1 : game.profileID;
    }
}
#endif
