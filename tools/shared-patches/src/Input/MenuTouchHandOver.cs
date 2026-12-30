#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.EventSystems;

namespace DualSouls.Controllers
{
    /// <summary>
    /// Makes the first tap after the controller count in the game's menus.
    ///
    /// While the controller is in use the game hides and locks the cursor, and its input module takes a
    /// press only in the one frame it lands, and only with the cursor shown and free. The finger brings the
    /// cursor back a frame later, so the tap only moved the menu's highlight. So this looks after the game's
    /// module has run: a press it did not take is given to the control under the finger here, with the same
    /// events. With the cursor hidden the menu's raycaster is off too (UIManager.Start), so the game has to
    /// show the cursor before there is a control to find. What differs per game is in its MenuTouchGame.
    /// </summary>
    sealed class MenuTouchHandOver : MonoBehaviour
    {
        const int MousePointer = PointerInputModule.kMouseLeftId;

        static readonly FieldInfo ControllerPressed = Field(typeof(InputHandler).GetField(MenuTouchGame.ControllerPressed,
            BindingFlags.Instance | BindingFlags.Static | BindingFlags.NonPublic), typeof(bool));
        static readonly MethodInfo SetCursorVisible = typeof(InputHandler).GetMethod("SetCursorVisible",
            BindingFlags.Instance | BindingFlags.NonPublic, null, new[] { typeof(bool) }, null);
        static readonly FieldInfo GamePointers = Field(typeof(PointerInputModule).GetField("m_PointerData",
            BindingFlags.Instance | BindingFlags.NonPublic), typeof(Dictionary<int, PointerEventData>));

        static MenuTouchHandOver _instance;

        readonly LostPress _press = new LostPress();
        readonly List<RaycastResult> _hits = new List<RaycastResult>();
        PointerEventData _data;
        int _finger;
        float _landed;

        // What `menutouch` answers.
        int _seen, _byGame, _handed, _dropped;
        string _state = "-", _result = "-";

        // ControllerRecovery starts it, so it needs no line of its own in the games' lists of startup methods.
        internal static void Begin()
        {
            if (GamePointers == null || SetCursorVisible == null)
                Debug.LogWarning("[MenuTouch] the game's pointers or its cursor are out of reach; " +
                    "the first tap after the controller stays with the game");
            var go = new GameObject("__MenuTouchHandOver__");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<MenuTouchHandOver>();
        }

        static FieldInfo Field(FieldInfo field, System.Type type)
        {
            return field != null && field.FieldType == type ? field : null;
        }

        // The event system works in Update, so its module has had its chance with this frame's press.
        void LateUpdate()
        {
            Touch touch;
            LostPress.Finger finger = FindFinger(out touch);
            bool landing = !_press.Held;
            if (landing && finger != LostPress.Finger.Began) return;

            var module = EventSystem.current != null
                ? EventSystem.current.currentInputModule as InControl.HollowKnightInputModule : null;
            bool shown = MenuTouchGame.MenuShown();
            // The game switches allowMouseInput off while one of its menus opens or closes.
            bool open = shown && module != null && module.allowMouseInput &&
                GamePointers != null && SetCursorVisible != null;
            if (landing)
            {
                _finger = touch.fingerId;
                _landed = Time.unscaledTime;
                Note(touch, shown, module);
            }
            bool taken = open && GameTookIt(module);

            switch (_press.Next(finger, open, taken))
            {
                case LostPress.Step.Down: Down(touch.position); break;
                case LostPress.Step.Hold: Drag(touch.position); break;
                case LostPress.Step.Click: Release(touch.position); break;
                case LostPress.Step.Drop: Drop(taken ? "the game took it too" : finger.ToString()); break;
                default:
                    if (taken) _byGame++;
                    _result = taken ? "the game took it" : "no menu takes touches";
                    break;
            }
        }

        // Only a finger that is alone: the game's module follows the first one, never a second.
        LostPress.Finger FindFinger(out Touch touch)
        {
            touch = default(Touch);
            for (int i = 0; i < Input.touchCount; i++)
            {
                touch = Input.GetTouch(i);
                if (_press.Held ? touch.fingerId != _finger : Input.touchCount != 1) continue;
                switch (touch.phase)
                {
                    case TouchPhase.Began: return LostPress.Finger.Began;
                    case TouchPhase.Ended: return LostPress.Finger.Ended;
                    case TouchPhase.Canceled: return LostPress.Finger.Canceled;
                    default: return LostPress.Finger.Held;
                }
            }
            return LostPress.Finger.None;
        }

        // The module notes time and place of each press. With the cursor locked the place is (-1, -1).
        bool GameTookIt(PointerInputModule module)
        {
            var pointers = (Dictionary<int, PointerEventData>)GamePointers.GetValue(module);
            PointerEventData mouse;
            return pointers != null && pointers.TryGetValue(MousePointer, out mouse) &&
                mouse.clickTime >= _landed && mouse.pressPosition.x >= 0f;
        }

        void Down(Vector2 at)
        {
            _handed++;
            // As after a move of the mouse: the cursor comes back, and the next tap is the game's own.
            if (ControllerPressed != null)
                ControllerPressed.SetValue(ControllerPressed.IsStatic ? null : MenuTouchGame.Handler, false);
            // The game does this itself only after this frame; until then nothing is found under the finger.
            SetCursorVisible.Invoke(MenuTouchGame.Handler, new object[] { true });

            _data = new PointerEventData(EventSystem.current)
            {
                pointerId = MousePointer,
                button = PointerEventData.InputButton.Left,
                pressPosition = at,
                eligibleForClick = true,
                useDragThreshold = true,
                clickCount = 1,
                clickTime = Time.unscaledTime,
            };
            GameObject under = Aim(at);
            _data.delta = Vector2.zero;
            _data.pointerPressRaycast = _data.pointerCurrentRaycast;
            _data.rawPointerPress = under;
            _data.pointerClick = ExecuteEvents.GetEventHandler<IPointerClickHandler>(under);
            GameObject pressed = ExecuteEvents.ExecuteHierarchy(under, _data, ExecuteEvents.pointerDownHandler);
            _data.pointerPress = pressed != null ? pressed : _data.pointerClick;
            _data.pointerDrag = ExecuteEvents.GetEventHandler<IDragHandler>(under);
            ExecuteEvents.Execute(_data.pointerDrag, _data, ExecuteEvents.initializePotentialDrag);
            _result = "handed over, down on " + Name(_data.pointerPress);
        }

        void Drag(Vector2 at)
        {
            if (at == _data.position) return;
            Aim(at);
            if (_data.pointerDrag == null) return;
            float threshold = EventSystem.current.pixelDragThreshold;
            if (!_data.dragging)
            {
                if (_data.useDragThreshold && (_data.pressPosition - at).sqrMagnitude < threshold * threshold) return;
                ExecuteEvents.Execute(_data.pointerDrag, _data, ExecuteEvents.beginDragHandler);
                _data.dragging = true;
            }
            if (_data.pointerPress != _data.pointerDrag)
            {
                ExecuteEvents.Execute(_data.pointerPress, _data, ExecuteEvents.pointerUpHandler);
                _data.pointerPress = null;
                _data.eligibleForClick = false;
            }
            ExecuteEvents.Execute(_data.pointerDrag, _data, ExecuteEvents.dragHandler);
        }

        void Release(Vector2 at)
        {
            GameObject target = _data.pointerClick;
            bool click = _data.eligibleForClick && target != null &&
                target == ExecuteEvents.GetEventHandler<IPointerClickHandler>(Aim(at));
            _result = "handed over, " + (click ? "click on " + Name(target) : "no click, pressed " + Name(_data.pointerPress));
            ExecuteEvents.Execute(_data.pointerPress, _data, ExecuteEvents.pointerUpHandler);
            if (click) ExecuteEvents.Execute(target, _data, ExecuteEvents.pointerClickHandler);
            EndDrag();
        }

        void Drop(string why)
        {
            _dropped++;
            _result = "handed over, then dropped (" + why + ") on " + Name(_data.pointerPress);
            ExecuteEvents.Execute(_data.pointerPress, _data, ExecuteEvents.pointerUpHandler);
            EndDrag();
        }

        void EndDrag()
        {
            if (_data.dragging) ExecuteEvents.Execute(_data.pointerDrag, _data, ExecuteEvents.endDragHandler);
            _data = null;
        }

        /// <summary>Moves the pointer and returns what lies under it.</summary>
        GameObject Aim(Vector2 at)
        {
            _data.delta = at - _data.position;
            _data.position = at;
            _data.pointerCurrentRaycast = default(RaycastResult);
            EventSystem.current.RaycastAll(_data, _hits);
            foreach (RaycastResult hit in _hits)
            {
                if (hit.gameObject == null) continue;
                _data.pointerCurrentRaycast = hit;
                break;
            }
            _hits.Clear();
            return _data.pointerCurrentRaycast.gameObject;
        }

        static string Name(GameObject target) { return target != null ? target.name : "nothing"; }

        // Everything as the game's module found it in this frame.
        void Note(Touch touch, bool shown, InControl.HollowKnightInputModule module)
        {
            _seen++;
            BaseInputModule current = EventSystem.current != null ? EventSystem.current.currentInputModule : null;
            BaseInputModule[] all = current != null ? current.GetComponents<BaseInputModule>() : new BaseInputModule[0];
            bool readable = ControllerPressed != null && (ControllerPressed.IsStatic || MenuTouchGame.Handler != null);
            _state = "at=" + touch.position.x.ToString("0") + "," + touch.position.y.ToString("0") +
                " mouse=" + Input.mousePosition.x.ToString("0") + "," + Input.mousePosition.y.ToString("0") +
                " mouseDown=" + Input.GetMouseButtonDown(0) +
                " menu=" + shown + " cursor=" + (Cursor.visible ? "shown" : "hidden") + "," + Cursor.lockState +
                " controller=" + (readable
                    ? ControllerPressed.GetValue(ControllerPressed.IsStatic ? null : MenuTouchGame.Handler).ToString() : "?") +
                " module=" + (current != null ? current.GetType().Name : "none") +
                " " + (System.Array.IndexOf(all, current) + 1) + "/" + all.Length +
                " takesMouse=" + (module != null && module.allowMouseInput);
        }

        /// <summary>The test command `menutouch`: what became of the last finger on the main screen.</summary>
        internal static string Describe()
        {
            MenuTouchHandOver me = _instance;
            if (me == null) return "error not started";
            return "menutouch seen=" + me._seen + " game=" + me._byGame + " handed=" + me._handed +
                " dropped=" + me._dropped + " last: " + me._state + " result=" + me._result;
        }
    }
}
#endif
