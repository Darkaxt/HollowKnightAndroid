#if UNITY_ANDROID && !UNITY_EDITOR
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DualSouls.Controllers
{
    /// <summary>
    /// Makes the first tap after the controller count in the game's menus.
    ///
    /// While the controller is in use the game hides and locks the cursor, and its menus
    /// take a touch only while the cursor shows. The finger that brings the cursor back
    /// has lost its press by then, so a tap on a volume bar did nothing. What differs per
    /// game is in its MenuTouchGame.
    /// </summary>
    sealed class MenuTouchHandOver : MonoBehaviour
    {
        EventSystem _host;
        MenuTouchModule _module;

        // ControllerRecovery starts it, so it needs no line of its own in the games' lists of startup methods.
        internal static void Begin()
        {
            if (MenuTouchModule.ControllerPressed == null)
            {
                Debug.LogWarning("[MenuTouch] InputHandler." + MenuTouchGame.ControllerPressed +
                    " is missing; the first tap after the controller stays with the game");
                return;
            }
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
        internal static readonly FieldInfo ControllerPressed = Find();

        static FieldInfo Find()
        {
            FieldInfo field = typeof(InputHandler).GetField(MenuTouchGame.ControllerPressed,
                BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic);
            return field != null && field.FieldType == typeof(bool) ? field : null;
        }

        public override bool IsModuleSupported() { return false; }
        public override bool ShouldActivateModule() { return false; }
        public override void Process() { }

        public override void UpdateModule()
        {
            if (Cursor.visible || !TouchBegan() || !MenuTouchGame.MenuShown()) return;
            // The game sets the cursor from this flag again later in the frame.
            ControllerPressed.SetValue(ControllerPressed.IsStatic ? null : MenuTouchGame.Handler, false);
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        static bool TouchBegan()
        {
            for (int i = 0; i < Input.touchCount; i++)
                if (Input.GetTouch(i).phase == TouchPhase.Began) return true;
            return false;
        }
    }
}
#endif
