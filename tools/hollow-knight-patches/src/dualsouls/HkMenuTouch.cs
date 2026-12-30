#if UNITY_ANDROID && !UNITY_EDITOR
namespace DualSouls.Controllers
{
    // The game has a SceneManager of its own.
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>What MenuTouchHandOver needs to know of Hollow Knight.</summary>
    static class MenuTouchGame
    {
        internal const string ControllerPressed = "controllerPressed";

        internal static InputHandler Handler { get { return InputHandler.Instance; } }

        // Where the game itself shows the cursor. Its IsMenuScene writes a field of the game, so not that.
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
