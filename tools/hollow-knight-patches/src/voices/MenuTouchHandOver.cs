#if UNITY_ANDROID && !UNITY_EDITOR
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DualSouls.Voices
{
    /// <summary>
    /// Makes the first tap after the controller count in the game's menus.
    ///
    /// While the controller is in use the game hides and locks the cursor, and its menus
    /// take a touch only while the cursor shows. The finger that brings the cursor back
    /// has lost its press by then, so a tap on a volume bar did nothing. Works without the
    /// voices too: the game's own bars have the same fault.
    /// </summary>
    sealed class MenuTouchHandOver : MonoBehaviour
    {
        EventSystem _host;
        MenuTouchModule _module;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            var go = new GameObject("__MenuTouchHandOver__");
            DontDestroyOnLoad(go);
            go.AddComponent<MenuTouchHandOver>();
        }

        void Update()
        {
            EventSystem events = EventSystem.current;
            if (events == null || (_module != null && ReferenceEquals(events, _host))) return;
            if (_module != null) Destroy(_module);
            _host = events;
            _module = events.gameObject.AddComponent<MenuTouchModule>();
        }
    }

    /// <summary>
    /// Never handles input itself. The event system calls UpdateModule of every module right
    /// before the menu's own one looks at the touches: the only place that is early enough.
    /// </summary>
    sealed class MenuTouchModule : BaseInputModule
    {
        static readonly FieldInfo ControllerPressed =
            typeof(InputHandler).GetField("controllerPressed", BindingFlags.Instance | BindingFlags.NonPublic);

        public override bool IsModuleSupported() { return false; }
        public override bool ShouldActivateModule() { return false; }
        public override void Process() { }

        public override void UpdateModule()
        {
            if (Cursor.visible || !TouchBegan() || !MenuShown()) return;
            // The game sets the cursor from this flag again later in the frame.
            if (ControllerPressed == null) return;
            ControllerPressed.SetValue(InputHandler.Instance, false);
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        static bool TouchBegan()
        {
            for (int i = 0; i < Input.touchCount; i++)
                if (Input.GetTouch(i).phase == TouchPhase.Began) return true;
            return false;
        }

        // Where the game itself shows the cursor. Its IsMenuScene writes a field of the game, so not that.
        static bool MenuShown()
        {
            GameManager game = GameManager.UnsafeInstance;
            return game != null && InputHandler.Instance != null && Platform.Current != null &&
                Platform.Current.IsMouseSupported && (game.isPaused ||
                UnityEngine.SceneManagement.SceneManager.GetActiveScene().name == "Menu_Title");
        }
    }
}
#endif
