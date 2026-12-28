// InventoryTouchInput — touch control for the in-game inventory on the main screen.
//
// The counterpart of Silksong's file of the same name, with the same gestures:
//
//   * TWO-TAP on an item: the first tap highlights it and shows its description,
//     a second tap on the highlighted item activates it (equips a charm, zooms
//     into a map area). What the game or the pad highlighted waits for a first tap
//     too; see TwoTap.
//   * TAP on an arrow at the edge, or on a page's name beside the title: goes to that
//     page. Hollow Knight has these where Silksong has tabs.
//   * DRAG on the zoomed map pans it.
//
// Hollow Knight's inventory is a set of PlayMaker state machines. Each page has one
// that knows only "UI LEFT/RIGHT/UP/DOWN/CONFIRM", beside an "Update Cursor" machine
// that holds the selected object in its variable "Item". There is no call that
// selects an item, so a tap walks the game's own cursor to it with the events the
// controller sends. Every item the cursor can reach has a BoxCollider2D: the cursor
// takes its size from it. Two pages differ:
//
//   * The journal is a list that scrolls under a fixed selector, so a tap on a row
//     sends as many steps as the row is away.
//   * The map's machine has an event for each area, whose state sends SELECT to the
//     area's object. That tells which object belongs to which event.
//
// This is the MAIN screen's touch support. The lower screen's Android surface
// consumes its own touches before they reach Unity.

#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using DualSouls.Controllers;
using HutongGames.PlayMaker;
using UnityEngine;
using SendEventByName = HutongGames.PlayMaker.Actions.SendEventByName;

namespace HollowKnightPatches
{
    public class InventoryTouchInput : MonoBehaviour
    {
        const float TapMoveTolerance = 28f;   // px; beyond this a touch is a drag, not a tap
        const float MapDragThreshold = 12f;   // px before a map drag starts
        const int MaxSteps = 60;              // more than the longest way across the charm page
        const int MaxRows = 200;              // more than the journal has entries
        const float StepSeconds = 0.25f;      // how long one step of the cursor may take

        static readonly string[] Events = { "UI LEFT", "UI RIGHT", "UI UP", "UI DOWN" };
        static readonly Vector2[] Directions = { Vector2.left, Vector2.right, Vector2.up, Vector2.down };

        int _finger = -1;
        Vector2 _down;
        bool _moved;
        bool _wasOpen;
        Coroutine _walk;
        readonly TwoTap _taps = new TwoTap();
        Page _tappedPage;

        GameMap _map;
        bool _dragging;
        Vector3 _mapStart;
        Vector3 _mapDownWorld;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            var go = new GameObject("__InventoryTouchInput__");
            DontDestroyOnLoad(go);
            go.AddComponent<InventoryTouchInput>();
            Debug.Log("[InvTouch] registered");
        }

        void Update()
        {
            var inventory = OpenInventory();
            bool open = inventory != null;
            if (open != _wasOpen)
            {
                _wasOpen = open;
                Debug.Log("[InvTouch] inventory " + (open ? "OPEN" : "closed"));
                _finger = -1;
                Forget();
                Stop();
            }
            if (!open) return;
            if (_taps.Waiting)
            {
                if (_tappedPage.Alive) _taps.Observe(_tappedPage.Ui, _tappedPage.Highlighted);
                else Forget();
            }
            if (Input.touchCount == 0) { _finger = -1; return; }

            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch t = Input.GetTouch(i);
                if (t.phase == TouchPhase.Began)
                {
                    if (_finger != -1) continue;
                    _finger = t.fingerId;
                    _down = t.position;
                    _moved = false;
                    var at = Target.At(inventory, t.position);
                    _taps.Press(at.PageKey, at.Key);
                    BeginMapDrag(t.position);
                }
                else if (t.fingerId != _finger) continue;
                else if (t.phase == TouchPhase.Moved || t.phase == TouchPhase.Stationary)
                {
                    if ((t.position - _down).sqrMagnitude > TapMoveTolerance * TapMoveTolerance) _moved = true;
                    MapDrag(t.position);
                }
                else
                {
                    bool tap = t.phase == TouchPhase.Ended && !_moved && !_dragging;
                    _finger = -1;
                    _map = null;
                    _dragging = false;
                    if (tap) Tap(inventory, t.position); else Forget();
                }
            }
        }

        void Forget()
        {
            _taps.Clear();
            _tappedPage = null;
        }

        void Stop()
        {
            if (_walk != null) StopCoroutine(_walk);
            _walk = null;
        }

        /// <summary>The inventory's own state machine while a page is up and takes input.</summary>
        static PlayMakerFSM OpenInventory()
        {
            var gm = GameManager.UnsafeInstance;
            var fsm = gm != null ? gm.inventoryFSM : null;
            return fsm != null && fsm.ActiveStateName == "Opened" ? fsm : null;
        }

        static Camera InventoryCamera()
        {
            var gc = GameCameras.instance;
            return gc != null && gc.hudCamera != null && gc.hudCamera.isActiveAndEnabled ? gc.hudCamera : null;
        }

        // ── taps ─────────────────────────────────────────────────────────────────

        /// <summary>What lies under a finger: an arrow or name of a neighbouring page, a map area, a row or an item.</summary>
        struct Target
        {
            internal Page Page;
            internal int Side;
            internal string Area, AreaEvent;
            internal GameObject Object;
            internal Vector2 Point;

            internal object PageKey { get { return Page != null ? Page.Ui : null; } }
            internal object Key
            {
                get
                {
                    if (Side != 0) return Side;
                    if (Area != null) return Area;
                    return Object != null ? Object : null;
                }
            }

            internal static Target At(PlayMakerFSM inventory, Vector2 screen)
            {
                var target = new Target();
                var cam = InventoryCamera();
                if (cam == null) return target;
                target.Page = Page.Find(inventory);
                if (target.Page == null) return target;   // turning, or an area of the map is open
                target.Point = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 0f));
                target.Side = PageArrow(cam, target.Point);
                if (target.Side != 0) return target;
                if (target.Page.HasAreas) target.Area = target.Page.HitTestArea(target.Point, out target.AreaEvent);
                else if (target.Page.IsList) target.Object = target.Page.RowAt(target.Point);
                else target.Object = target.Page.HitTest(target.Point);
                return target;
            }
        }

        void Tap(PlayMakerFSM inventory, Vector2 screen)
        {
            var target = Target.At(inventory, screen);
            var page = target.Page;
            var tap = _taps.Release(target.PageKey, target.Key, page != null ? page.Highlighted : null);
            _tappedPage = page;
            if (tap == TwoTap.Result.None) return;
            Stop();
            if (target.Side != 0)
            {
                Forget();   // every tap on an arrow turns the page
                string turn = target.Side < 0 ? "MOVE PANE L" : "MOVE PANE R";
                inventory.SendEvent(turn);
                Debug.Log("[InvTouch] tab -> " + turn);
            }
            else if (page.IsList) _walk = StartCoroutine(Scroll(page, target.Point));   // nothing to confirm in the journal
            else if (tap == TwoTap.Result.Confirm) Confirm(page, target.Area ?? target.Object.name);
            else if (target.Area == null) _walk = StartCoroutine(Walk(page, target.Object));
            else
            {
                if (page.Ui.ActiveStateName != target.Area) page.Ui.SendEvent(target.AreaEvent);
                Debug.Log("[InvTouch] highlight -> " + target.Area);
            }
        }

        static void Confirm(Page page, string name)
        {
            page.Ui.SendEvent("UI CONFIRM");
            Debug.Log("[InvTouch] submit -> " + name);
        }

        /// <summary>
        /// -1 or +1 for the arrow at the left or right edge and the page name above it. Measured
        /// in the 16:9 frame that the inventory is laid out in, whatever the screen's shape.
        /// </summary>
        static int PageArrow(Camera cam, Vector2 point)
        {
            float height = cam.orthographicSize * 2f;
            float x = (point.x - cam.transform.position.x) / (height * 16f / 9f);
            float y = (point.y - cam.transform.position.y) / height;
            bool arrow = Mathf.Abs(x) > 0.42f && Mathf.Abs(y) < 0.1f;
            bool label = Mathf.Abs(x) > 0.34f && y > 0.36f;
            return !arrow && !label ? 0 : x < 0f ? -1 : 1;
        }

        /// <summary>
        /// Moves the game's cursor to the item, one step of the controller at a time: towards
        /// the item first, and never the same way twice from the same place, so it ends also
        /// where the page's own order of items leads somewhere else.
        /// </summary>
        IEnumerator Walk(Page page, GameObject target)
        {
            var tried = new HashSet<string>();
            int steps = 0;
            while (steps < MaxSteps)
            {
                var at = page.Selected;
                if (at == null || at == target) break;
                Vector2 way = target.transform.position - at.transform.position;
                int best = -1;
                float bestScore = float.MinValue;
                for (int d = 0; d < Directions.Length; d++)
                {
                    if (tried.Contains(at.GetInstanceID() + Events[d])) continue;
                    float score = Vector2.Dot(way, Directions[d]);
                    if (score > bestScore) { bestScore = score; best = d; }
                }
                if (best < 0) break;
                tried.Add(at.GetInstanceID() + Events[best]);
                page.Ui.SendEvent(Events[best]);
                steps++;
                float until = Time.unscaledTime + StepSeconds;
                do yield return null;
                while (page.Alive && (page.Selected == at || !page.Listens) && Time.unscaledTime < until);
                if (!page.Alive || target == null) yield break;
            }
            _walk = null;
            Debug.Log("[InvTouch] " + (page.Selected == target ? "highlight -> " : "not reached: ") + target.name + " steps=" + steps);
        }

        /// <summary>Scrolls the journal until the row under the finger is the selected one.</summary>
        IEnumerator Scroll(Page page, Vector2 point)
        {
            int rows = page.RowsAway(point);
            var current = page.Ui.FsmVariables.FindFsmInt("Current Item");
            if (rows == 0 || current == null) yield break;
            int target = current.Value + rows, steps = 0;
            while (current.Value != target && steps < MaxRows)
            {
                int before = current.Value;
                page.Ui.SendEvent(before < target ? "UI DOWN" : "UI UP");
                steps++;
                float until = Time.unscaledTime + StepSeconds;
                do yield return null;
                while (page.Alive && (current.Value == before || !page.Listens) && Time.unscaledTime < until);
                if (!page.Alive) yield break;
                if (current.Value == before) break;
            }
            _walk = null;
            Debug.Log("[InvTouch] highlight -> row " + current.Value + " steps=" + steps);
        }

        // ── the page on screen ───────────────────────────────────────────────────

        sealed class Page
        {
            internal PlayMakerFSM Ui, Cursor;
            Transform _root;
            List<Area> _areas;

            struct Area { internal string Event, State; internal GameObject Object; }

            internal bool Alive { get { return Ui != null && Cursor != null && Ui.gameObject.activeInHierarchy; } }
            internal bool Listens { get { return Has(Ui, "UI "); } }
            internal bool IsList { get { return Ui.FsmName == "Item List Control"; } }
            internal bool HasAreas { get { return _areas.Count > 0; } }

            internal GameObject Selected
            {
                get
                {
                    var item = Cursor != null ? Cursor.FsmVariables.FindFsmGameObject("Item") : null;
                    return item != null ? item.Value : null;
                }
            }

            /// <summary>What the game has highlighted, as <see cref="Target.Key"/> names it.</summary>
            internal object Highlighted
            {
                get
                {
                    if (HasAreas) return Ui.ActiveStateName;
                    var item = Selected;
                    return item != null ? item : null;
                }
            }

            /// <summary>The page whose machine waits for "UI ..." events now, or null.</summary>
            internal static Page Find(PlayMakerFSM inventory)
            {
                foreach (var cursor in inventory.GetComponentsInChildren<PlayMakerFSM>(false))
                {
                    if (cursor.FsmName != "Update Cursor") continue;
                    foreach (var ui in cursor.GetComponents<PlayMakerFSM>())
                    {
                        if (ui == cursor || !ui.enabled || !Has(ui, "UI LEFT")) continue;
                        var page = new Page { Ui = ui, Cursor = cursor, _root = cursor.transform, _areas = Areas(ui) };
                        while (page._root.parent != null && page._root.parent != inventory.transform) page._root = page._root.parent;
                        return page;
                    }
                }
                return null;
            }

            static bool Has(PlayMakerFSM fsm, string start)
            {
                var state = fsm != null && fsm.Fsm != null ? fsm.Fsm.ActiveState : null;
                if (state == null) return false;
                foreach (var transition in state.Transitions)
                    if (transition.EventName.StartsWith(start, System.StringComparison.Ordinal)) return true;
                return false;
            }

            /// <summary>The map's areas: an event from anywhere, and the object its state sends SELECT to.</summary>
            static List<Area> Areas(PlayMakerFSM ui)
            {
                var areas = new List<Area>();
                foreach (var transition in ui.FsmGlobalTransitions)
                    foreach (var state in ui.FsmStates)
                    {
                        if (state.Name != transition.ToState) continue;
                        foreach (var action in state.Actions)
                        {
                            var send = action as SendEventByName;
                            if (send == null || send.sendEvent == null || send.sendEvent.Value != "SELECT" || send.eventTarget == null) continue;
                            var owner = send.eventTarget.gameObject;
                            var go = owner != null && owner.OwnerOption == OwnerDefaultOption.SpecifyGameObject && owner.GameObject != null
                                ? owner.GameObject.Value : null;
                            if (go != null) areas.Add(new Area { Event = transition.EventName, State = state.Name, Object = go });
                        }
                    }
                return areas;
            }

            /// <summary>The state of the area under the finger, and the event that leads to it.</summary>
            internal string HitTestArea(Vector2 point, out string byEvent)
            {
                byEvent = null;
                string found = null;
                float best = float.MaxValue;
                foreach (var area in _areas)
                {
                    Bounds bounds;
                    if (area.Object == null || !Drawn(area.Object, out bounds) || !Inside(bounds, point)) continue;
                    float distance = ((Vector2)bounds.center - point).sqrMagnitude;
                    if (distance >= best) continue;
                    best = distance;
                    byEvent = area.Event;
                    found = area.State;
                }
                return found;
            }

            static bool Drawn(GameObject go, out Bounds bounds)
            {
                bounds = new Bounds();
                bool any = false;
                foreach (var sprite in go.GetComponentsInChildren<SpriteRenderer>(false))
                {
                    if (!sprite.enabled || sprite.sprite == null) continue;
                    if (any) bounds.Encapsulate(sprite.bounds); else bounds = sprite.bounds;
                    any = true;
                }
                return any;
            }

            static bool Inside(Bounds bounds, Vector2 point)
            {
                return point.x >= bounds.min.x && point.x <= bounds.max.x && point.y >= bounds.min.y && point.y <= bounds.max.y;
            }

            /// <summary>The item under the finger; the one whose centre is nearest when two overlap.</summary>
            internal GameObject HitTest(Vector2 point)
            {
                GameObject best = null;
                float bestDistance = float.MaxValue;
                foreach (var box in _root.GetComponentsInChildren<BoxCollider2D>(false))
                {
                    if (!box.enabled || !Inside(box.bounds, point)) continue;
                    float distance = ((Vector2)box.bounds.center - point).sqrMagnitude;
                    if (distance < bestDistance) { bestDistance = distance; best = box.gameObject; }
                }
                return best;
            }

            /// <summary>How many rows the journal entry under the finger is below the selected one.</summary>
            internal int RowsAway(Vector2 point)
            {
                var selector = Selected;
                if (selector == null) return 0;
                var rows = Rows();
                int at = -1, tapped = RowIndex(rows, point);
                float atDistance = float.MaxValue;
                for (int i = 0; i < rows.Count; i++)
                {
                    float toSelector = Mathf.Abs(rows[i].Value.center.y - selector.transform.position.y);
                    if (toSelector < atDistance) { atDistance = toSelector; at = i; }
                }
                return at < 0 || tapped < 0 ? 0 : tapped - at;
            }

            internal GameObject RowAt(Vector2 point)
            {
                var rows = Rows();
                int tapped = RowIndex(rows, point);
                return tapped < 0 ? null : rows[tapped].Key;
            }

            /// <summary>The journal's entries on screen, from the top.</summary>
            List<KeyValuePair<GameObject, Bounds>> Rows()
            {
                var rows = new List<KeyValuePair<GameObject, Bounds>>();
                foreach (var entry in _root.GetComponentsInChildren<JournalEntryStats>(false))
                {
                    Bounds bounds;
                    if (Drawn(entry.gameObject, out bounds)) rows.Add(new KeyValuePair<GameObject, Bounds>(entry.gameObject, bounds));
                }
                rows.Sort((a, b) => b.Value.center.y.CompareTo(a.Value.center.y));
                return rows;
            }

            static int RowIndex(List<KeyValuePair<GameObject, Bounds>> rows, Vector2 point)
            {
                int tapped = -1;
                float distance = 0.8f;   // half the distance between two rows
                for (int i = 0; i < rows.Count; i++)
                {
                    var row = rows[i].Value;
                    float toPoint = Mathf.Abs(row.center.y - point.y);
                    if (toPoint < distance && point.x > row.min.x - 0.5f && point.x < row.min.x + 6.5f) { distance = toPoint; tapped = i; }
                }
                return tapped;
            }

            internal void Describe(System.Text.StringBuilder sb, Camera cam)
            {
                var selected = Selected;
                sb.Append(Ui.gameObject.name).Append('|').Append(Ui.FsmName).Append(" state=").Append(Ui.ActiveStateName)
                  .Append(" item=").Append(selected != null ? selected.name : "none");
                foreach (var area in _areas)
                {
                    Bounds bounds;
                    if (area.Object != null && Drawn(area.Object, out bounds)) Line(sb, cam, area.Event, bounds.center);
                }
                foreach (var box in _root.GetComponentsInChildren<BoxCollider2D>(false))
                    if (box.enabled) Line(sb, cam, box.name, box.bounds.center);
                foreach (var entry in _root.GetComponentsInChildren<JournalEntryStats>(false))
                    Line(sb, cam, entry.name, entry.transform.position);
            }

            static void Line(System.Text.StringBuilder sb, Camera cam, string name, Vector3 world)
            {
                Vector3 at = cam.WorldToScreenPoint(world);
                if (at.x < 0 || at.y < 0 || at.x > Screen.width || at.y > Screen.height) return;
                sb.Append('\n').Append(name).Append(' ').Append((int)at.x).Append(' ').Append(Screen.height - (int)at.y);
            }
        }

        /// <summary>For the test command: the page, its selection, and where each item can be tapped.</summary>
        public static string Describe()
        {
            var inventory = OpenInventory();
            var cam = InventoryCamera();
            if (inventory == null || cam == null) return "closed";
            var page = Page.Find(inventory);
            if (page == null) return "no page takes input";
            var sb = new System.Text.StringBuilder();
            page.Describe(sb, cam);
            return sb.ToString();
        }

        // ── map ──────────────────────────────────────────────────────────────────

        void BeginMapDrag(Vector2 screen)
        {
            _dragging = false;
            _map = null;
            var gm = GameManager.UnsafeInstance;
            var go = gm != null ? gm.gameMap : null;
            var map = go != null ? go.GetComponent<GameMap>() : null;
            var cam = InventoryCamera();
            if (map == null || !map.canPan || !map.isActiveAndEnabled || cam == null) return;
            _map = map;
            _mapStart = map.transform.position;
            _mapDownWorld = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 0f));
        }

        void MapDrag(Vector2 screen)
        {
            if (_map == null || !_map.canPan) return;
            if ((screen - _down).sqrMagnitude > MapDragThreshold * MapDragThreshold) _dragging = true;
            var cam = InventoryCamera();
            if (!_dragging || cam == null) return;
            Vector3 moved = cam.ScreenToWorldPoint(new Vector3(screen.x, screen.y, 0f)) - _mapDownWorld;
            _map.transform.position = new Vector3(_mapStart.x + moved.x, _mapStart.y + moved.y, _mapStart.z);
            _map.KeepWithinBounds();   // the same limits as the stick; GameMap.Update draws the arrows
        }
    }
}
#endif
