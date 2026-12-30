#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine.SceneManagement;

namespace DualSouls.Controllers
{
    /// <summary>What MenuTouchHandOver needs to know of Silksong.</summary>
    static class MenuTouchGame
    {
        internal const string ControllerPressed = "_controllerPressed";

        internal static InputHandler Handler { get { return InputHandler.UnsafeInstance; } }

        // Where the game itself shows the cursor. Its IsMenuScene writes fields of the game, so not that.
        internal static bool MenuShown()
        {
            GameManager game = GameManager.UnsafeInstance;
            return game != null && Handler != null && Platform.Current != null &&
                Platform.Current.IsMouseSupported &&
                (game.isPaused || SceneManager.GetActiveScene().name == "Menu_Title");
        }
    }
}
#endif
