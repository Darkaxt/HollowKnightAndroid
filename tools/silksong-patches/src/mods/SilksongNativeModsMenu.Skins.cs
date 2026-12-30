#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using DualSouls.Mods;
using DualSouls.Skins;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using UiText = UnityEngine.UI.Text;
using UnityObject = UnityEngine.Object;

namespace DualSouls.Mods.Silksong
{
    /// <summary>The Skins page of the menu: its rows, the controller, the test command and the skin library.</summary>
    public sealed partial class SilksongNativeModsMenu
    {
        const int MaximumSkinSnapshotBytes = 262144;
        const string SkinProfileId = "silksong";

        readonly List<SilksongNativeSkinButton> _skinButtons =
            new List<SilksongNativeSkinButton>();
        readonly List<GameObject> _skinButtonRoots = new List<GameObject>();
        readonly List<UiText> _skinLabels = new List<UiText>();
        NativeSkinMenuModel _skinMenu;
        bool _skinSnapshotReady;
        // A submitted change stays unconfirmed until a fresh snapshot (read after the
        // one-shot native writer) arrives; its expected configuration identifies it.
        bool _skinMutationInFlight;
        string _skinMutationExpected = "";
        // The submitted row and its value: a change is applied only when that value changed
        // (the configuration hash also moves on deaths and result reports).
        int _skinMutationRow = -1;
        string _skinMutationBefore = "";
        string _skinMutationRefusal;
        // Each opening reads its own snapshot: a cached one may predate a death.
        static long _skinMenuSession;
        bool _skinSessionLoaded;
        readonly SkinNativeTransportWindow _skinTransport = new SkinNativeTransportWindow();
        AndroidJavaClass _skinBridge;
        MenuScreen _skinsScreen;
        UiText _skinsTitle;
        UiText _skinsDescription;
        GameObject _skinsDescriptionRoot;
        string _skinError = "";

        void BuildSkinsScreen(GameObject optionsScreen, GameObject rowTemplate)
        {
            GameObject root = CloneOwned(optionsScreen, _ui.UICanvas.transform, inactive: true);
            root.name = "SkinsMenuScreen";
            root.SetActive(false);
            _skinsScreen = root.GetComponent<MenuScreen>();
            if (_skinsScreen == null)
                throw new InvalidOperationException("Options screen clone has no typed MenuScreen.");
            MenuButtonList oldList = root.GetComponent<MenuButtonList>();
            // Destroy, not disable: UIManager.ShowMenu calls SetupActive on any MenuButtonList,
            // and this one still lists the destroyed Options buttons. Its NullReferenceException
            // killed ShowMenu before StartUIInput, leaving UI input off and the open transition stuck.
            if (oldList != null) UnityObject.Destroy(oldList);
            _skinsScreen.backButton = null;
            Transform title = root.transform.Find("Title");
            _skinsTitle = title != null ? title.GetComponentInChildren<UiText>(true) : null;
            if (_skinsTitle == null)
                throw new InvalidOperationException("Skins title text is unavailable.");
            Transform controls = root.transform.Find("Controls");
            if (controls != null) controls.gameObject.SetActive(false);
            Transform content = root.transform.Find("Content");
            if (content == null)
                throw new InvalidOperationException("Skins content root is unavailable.");
            DisableInheritedButtonsOutsideContent(root, content);
            for (int i = content.childCount - 1; i >= 0; i--)
            {
                GameObject child = content.GetChild(i).gameObject;
                child.SetActive(false);
                UnityObject.Destroy(child);
            }
            for (int index = 0; index < VisibleRows + 3; index++)
                CreateSkinButton(content, rowTemplate, index);
            CreateSkinDescription(content, rowTemplate, VisibleRows + 3);
            DisableForeignDrivers(root);
            _skinsScreen.defaultHighlight = _skinButtons[0].Selectable;
            _skinsTitle.text = "SKINS";
            root.SetActive(false);
        }

        void CreateSkinDescription(Transform parent, GameObject template, int visualIndex)
        {
            _skinsDescriptionRoot = CreateDescriptionRow(
                this, parent, template, "SkinsDescription", visualIndex, out _skinsDescription);
        }

        void CreateSkinButton(Transform parent, GameObject template, int visualIndex)
        {
            GameObject wrapper = CloneOwned(template, parent);
            wrapper.name = "SkinsRow" + visualIndex;
            RectTransform rect = wrapper.transform as RectTransform;
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x,
                FirstRowY - RowStep * visualIndex);
            MenuButton source = RequireNativeButton(wrapper);
            if (source == null)
                throw new InvalidOperationException("Native Skins row has no MenuButton.");
            PrepareNativeButton(source);
            var button = source.gameObject.AddComponent<SilksongNativeSkinButton>();
            button.Generation = _bindingGeneration;
            button.Owner = this;
            button.Selectable = source;
            source.navigation = new Navigation { mode = Navigation.Mode.None };
            RectTransform buttonRect = source.transform as RectTransform;
            if (buttonRect != null)
                buttonRect.sizeDelta = new Vector2(
                    buttonRect.sizeDelta.x,
                    TweakMenuPresenterLayout.FixedRowButtonHeight);
            DisableForeignDrivers(wrapper);
            _skinButtonRoots.Add(wrapper);
            _skinButtons.Add(button);
            _skinLabels.Add(SetButtonText(wrapper, "SKIN"));
        }

        void BeginSkins()
        {
            _skinError = "";
            _skinMutationInFlight = false;
            _skinMenuSession++;
            _skinSessionLoaded = false;
            _skinTransport.Start(Time.unscaledTime);
            RefreshSkinMenu();
            PaintSkins();
        }

        void TickSkins()
        {
            if (_skinTransport.Due(Time.unscaledTime)) RefreshSkinMenu();
            else if (_skinMutationInFlight && _skinTransport.TimedOut) {
                _skinMutationInFlight = false;
                _skinError = NativeSkinMenuText.NotConfirmed;
                if (BindingIsAlive()) PaintSkins();
            }
        }

        /// <summary>QA command access to the open Skins menu: <c>list</c>, <c>row N</c> (submit, like a tap),
        /// <c>left N</c>/<c>right N</c> (cycle Mode/Sprites), <c>close</c> (the BACK path). Goes through the
        /// same model and native writer as the buttons.</summary>
        internal static string SkinCommand(string verb, string argument)
        {
            SilksongNativeModsMenu current = _current;
            if (current == null || !current.BindingIsAlive(current._lifecycle.Current)) return "error no Mods menu";
            string lifecycle = "open=" + current._nativeOpen + " route=" + current._openRoute +
                               " transitioning=" + current._lifecycle.Transitioning;
            if (verb == "close")
            {
                if (!current._nativeOpen || current._lifecycle.Transitioning) return "error cannot close; " + lifecycle;
                current.Close();
                return "ok closing";
            }
            if (!current._nativeOpen || current._openRoute != NativeMenuRoute.Skins || current._skinMenu == null)
                return "error Skins menu is not open; " + lifecycle + " model=" + (current._skinMenu != null);
            NativeSkinMenuModel model = current._skinMenu;
            var report = new System.Text.StringBuilder();
            if (verb != "list")
            {
                if (current._lifecycle.Transitioning) return "error menu transitioning";
                int index;
                if (!int.TryParse(argument, out index) || index < 0 || index >= model.Rows.Count)
                    return "error row 0.." + (model.Rows.Count - 1);
                model.SelectRow(index);
                if (verb == "row")
                {
                    if (model.Selected.Kind == NativeSkinMenuRowKind.Back) { current.Close(); return "ok closing"; }
                    current.ApplySkinMutation(model.SubmitSelected());
                }
                else if (!current._skinSnapshotReady) return "error snapshot not ready";
                else
                {
                    NativeSkinMutation mutation = model.CycleSelected(verb == "left" ? -1 : 1);
                    if (mutation.Kind == NativeSkinMutationKind.None) return "error row " + index + " does not cycle";
                    current.ApplySkinMutation(mutation);
                }
                current.PaintSkins();
                report.Append("ok ").Append(verb).Append(' ').Append(index).Append('\n');
            }
            report.Append(NativeSkinMenuText.Report(model, current._skinSnapshotReady,
                current._skinMutationInFlight, current._skinError));
            return report.ToString().TrimEnd();
        }

        internal void SelectSkin(SilksongNativeSkinButton button)
        {
            if (button == null || _skinMenu == null || !DriverIsCurrent(button, button.Generation)) return;
            _skinMenu.SelectRow(button.DataIndex);
            PaintSkins();
        }

        internal void SubmitSkin(SilksongNativeSkinButton button)
        {
            if (button == null || _lifecycle.Transitioning ||
                !DriverIsCurrent(button, button.Generation)) return;
            if (_skinMenu == null) {
                if (ReferenceEquals(button, _skinButtons[0])) Close();
                return;
            }
            SelectSkin(button);
            if (_skinMenu.Selected.Kind == NativeSkinMenuRowKind.Back) { Close(); return; }
            ApplySkinMutation(_skinMenu.SubmitSelected());
        }

        internal void MoveSkin(SilksongNativeSkinButton button, MoveDirection direction)
        {
            if (button == null || !_skinSnapshotReady || _skinMenu == null || _lifecycle.Transitioning ||
                !DriverIsCurrent(button, button.Generation)) return;
            SelectSkin(button);
            if (direction == MoveDirection.Left || direction == MoveDirection.Right)
            {
                ApplySkinMutation(_skinMenu.CycleSelected(direction == MoveDirection.Left ? -1 : 1));
                return;
            }
            if (direction != MoveDirection.Up && direction != MoveDirection.Down) return;
            _skinMenu.Move(direction == MoveDirection.Up ? -1 : 1);
            PaintSkins();
            FocusSkin();
        }

        void FocusSkin(bool reselect = false)
        {
            if (_skinMenu == null) return;
            int dataIndex = _skinMenu.SelectedRowIndex;
            for (int index = 0; index < _skinButtons.Count; index++)
                if (_skinButtonRoots[index].activeInHierarchy &&
                    _skinButtons[index].DataIndex == dataIndex)
                {
                    // The row was selected while a change was in flight and not interactable,
                    // so it never lit up. Selecting the current object again is ignored, and
                    // bouncing the selection through null lets the game's end-of-frame deselect
                    // check hide the fleurs again, so light the selected row directly.
                    MenuButton button = _skinButtons[index].Selectable;
                    EventSystem events = EventSystem.current;
                    if (reselect && events != null && button.interactable &&
                        events.currentSelectedGameObject == button.gameObject)
                    {
                        button.DontPlaySelectSound = true;
                        button.OnSelect(new BaseEventData(events));
                    }
                    else button.Select();
                    return;
                }
        }

        void ApplySkinMutation(NativeSkinMutation mutation)
        {
            if (!_skinSnapshotReady || _skinMenu == null || mutation.Kind == NativeSkinMutationKind.None) return;
            string expected = _skinMenu.Snapshot.ConfigSha256;
            _skinMutationRow = _skinMenu.SelectedRowIndex;
            _skinMutationBefore = _skinMenu.Selected.Value;
            _skinMutationRefusal = _skinMenu.RefusalHint(mutation);
            _skinTransport.Start(Time.unscaledTime);
            SilksongModsRuntime currentRuntime = SilksongModsRuntime.Current;
            if (currentRuntime != null) currentRuntime.InvalidateSkinLibrary(); // queued intent is never counted as apply
            bool accepted = false;
            try
            {
                accepted = mutation.Kind == NativeSkinMutationKind.SetMode
                    ? SkinBridge.CallStatic<bool>("setMode", SkinProfileId, expected, mutation.Value)
                    : mutation.Kind == NativeSkinMutationKind.SetSpriteScope
                        ? SkinBridge.CallStatic<bool>("setSpriteScope", SkinProfileId, expected, mutation.Value)
                        : SkinBridge.CallStatic<bool>("confirmPack", SkinProfileId, expected, mutation.Value);
            }
            catch (Exception error)
            {
                _skinError = NativeSkinMenuText.Failed(error.GetBaseException().Message);
            }
            if (accepted)
            {
                SilksongModsRuntime runtime = SilksongModsRuntime.Current;
                if (runtime != null) runtime.InvalidateSkinLibrary();
            }
            if (!NativeSkinMenuText.IsFailure(_skinError))
            {
                // The native writer is asynchronous (its first call reports false): wait for the
                // next checked snapshot instead of declaring the change lost.
                _skinMutationInFlight = true;
                _skinMutationExpected = expected;
                _skinError = NativeSkinMenuText.Applying;
            }
            _skinSnapshotReady = false;
            RefreshSkinMenu();
            PaintSkins();
            FocusSkin();
        }

        AndroidJavaClass SkinBridge => _skinBridge ?? (_skinBridge = new AndroidJavaClass(
            "dev.silksong.launcher.runtime.SkinLibraryRuntimeBridge"));

        void RefreshSkinMenu()
        {
            bool inFlightRead = false;
            bool confirming = _skinMutationInFlight;
            bool opening = !_skinSessionLoaded;
            _skinSnapshotReady = false;
            try
            {
                string json = SkinBridge.CallStatic<string>("readMenuSnapshot", SkinProfileId, _skinMenuSession);
                if (string.IsNullOrEmpty(json) || json.Length > MaximumSkinSnapshotBytes)
                    throw new InvalidOperationException("Invalid native skin snapshot length.");
                WireSkinSnapshot wire = JsonUtility.FromJson<WireSkinSnapshot>(json);
                if (wire != null && !wire.ok && wire.code == "LIFECYCLE_BLOCKED") {
                    // Busy authority retires mutation; a submitted change keeps its row focused
                    // while the next checked snapshot confirms or rejects it.
                    inFlightRead = _skinMutationInFlight;
                    if (!_skinMutationInFlight)
                        _skinError = NativeSkinMenuText.Busy(_skinSessionLoaded);
                    return;
                }
                if (wire == null || !wire.ok)
                    throw new InvalidOperationException((wire != null ? wire.code : "MISSING") +
                                                        ": " + (wire != null ? wire.detail : "snapshot"));
                if (!string.Equals(wire.profileId, SkinProfileId, StringComparison.Ordinal))
                    throw new InvalidOperationException("Native skin snapshot belongs to another profile.");
                WireSkinPack[] sourcePacks = wire.packs ?? Array.Empty<WireSkinPack>();
                if (sourcePacks.Length > 2048)
                    throw new InvalidOperationException("Native skin pack count exceeds bound.");
                var packs = new NativeSkinPackDescriptor[sourcePacks.Length];
                for (int index = 0; index < sourcePacks.Length; index++)
                    packs[index] = new NativeSkinPackDescriptor(sourcePacks[index].id,
                        sourcePacks[index].name, sourcePacks[index].author);
                bool changedConfiguration = _skinMenu == null || _skinMenu.Snapshot.ConfigSha256 != wire.configSha256;
                _skinTransport.CompleteEvidence(wire.evidenceState);
                if (changedConfiguration) {
                    _skinError = "";
                    SilksongModsRuntime current = SilksongModsRuntime.Current;
                    if (current != null) current.InvalidateSkinLibrary();
                }
                var snapshot = new NativeSkinMenuSnapshot(wire.profileId, wire.configSha256,
                    wire.mode, wire.spriteScope, wire.selectedPackId,
                    wire.eligiblePackIds ?? Array.Empty<string>(), packs);
                if (_skinMenu == null) _skinMenu = new NativeSkinMenuModel(snapshot, VisibleRows);
                else _skinMenu.Replace(snapshot);
                if (_skinMutationInFlight) {
                    _skinMutationInFlight = false;
                    // Report the menu change itself, not the last death-rotation result.
                    _skinError = NativeSkinMenuText.ChangeResult(_skinMenu, wire.configSha256 != _skinMutationExpected,
                        _skinMutationRow, _skinMutationBefore, _skinMutationRefusal);
                }
                else if (!NativeSkinMenuText.IsAboutAChange(_skinError, _skinMutationRefusal))
                    _skinError = NativeSkinMenuText.Evidence(wire.evidenceState,
                        wire.observation != null ? wire.observation.status : null,
                        wire.observation != null ? wire.observation.detail : null);
                _skinSnapshotReady = true;
                _skinSessionLoaded = true;
            }
            catch (Exception error)
            {
                _skinTransport.Cancel();
                _skinMutationInFlight = false;
                _skinError = NativeSkinMenuText.Unavailable(error.GetBaseException().Message);
                Debug.LogWarning("[Silksong Skins] " + _skinError);
            }
            finally
            {
                if (!_skinSnapshotReady && _skinMenu != null && BindingIsAlive()) {
                    if (!inFlightRead) _skinMenu.SelectRow(_skinMenu.Rows.Count - 1);
                    PaintSkins();
                    if (_nativeOpen && _openRoute == NativeMenuRoute.Skins) FocusSkin();
                }
                else if (opening && _skinSnapshotReady && BindingIsAlive()) {
                    // Only BACK could hold the cursor while the list was loading (#159).
                    _skinMenu.SelectRow(0);
                    PaintSkins();
                    if (_nativeOpen && _openRoute == NativeMenuRoute.Skins) FocusSkin();
                }
                else if (confirming && _skinSnapshotReady && _skinMenu != null && BindingIsAlive() &&
                         _nativeOpen && _openRoute == NativeMenuRoute.Skins) {
                    PaintSkins();
                    FocusSkin(reselect: true);
                }
            }
        }

        void PaintSkins()
        {
            if (_skinLabels.Count != VisibleRows + 3 || _skinsTitle == null ||
                _skinsDescription == null) return;
            _skinsTitle.text = "SKINS";
            _skinsDescription.text = string.IsNullOrEmpty(_skinError)
                ? NativeSkinMenuText.FocusDescription(_skinMenu)
                : _skinError.ToUpperInvariant();
            if (_skinMenu == null)
            {
                int back = 0;
                for (int index = 0; index < _skinButtonRoots.Count; index++) {
                    bool shown = index == back;
                    _skinButtonRoots[index].SetActive(shown);
                    _skinButtons[index].DataIndex = -1;
                    _skinButtons[index].Selectable.interactable = shown;
                }
                SetSkinLabel(_skinLabels[back], "BACK");
                _skinsScreen.defaultHighlight = _skinButtons[back].Selectable;
                return;
            }
            IReadOnlyList<NativeSkinMenuRow> visible = _skinMenu.VisibleRows;
            for (int slot = 0; slot < _skinButtons.Count; slot++)
            {
                bool shown = slot < visible.Count;
                GameObject root = _skinButtonRoots[slot];
                if (root.activeSelf != shown) root.SetActive(shown);
                if (!shown) { _skinButtons[slot].DataIndex = -1; continue; }
                NativeSkinMenuRow row = visible[slot];
                _skinButtons[slot].DataIndex = _skinMenu.IndexOf(row);
                _skinButtons[slot].Selectable.interactable = NativeSkinMenuModel.CanUse(row, _skinSnapshotReady);
                SetSkinLabel(_skinLabels[slot], NativeSkinMenuText.Row(row));
            }
            _skinsScreen.defaultHighlight = _skinSnapshotReady
                ? _skinButtons[0].Selectable : _skinButtons[visible.Count - 1].Selectable;
        }

        /// <summary>
        /// Sets a Skins row label and fits its width to the text. The focus fleurs hang
        /// off the label's edges, and the cloned label's own size fitter is disabled, so
        /// without this they keep the width of the Options entry the row was cloned from
        /// and sit on top of longer text.
        /// </summary>
        static void SetSkinLabel(UiText label, string value)
        {
            if (label.text != value) label.text = value;
            RectTransform rect = label.transform as RectTransform;
            if (rect == null) return;
            float width = Mathf.Ceil(label.preferredWidth);
            if (Mathf.Abs(rect.rect.width - width) > 0.5f)
                rect.SetSizeWithCurrentAnchors(RectTransform.Axis.Horizontal, width);
        }

#pragma warning disable CS0649
        [Serializable] sealed class WireSkinPack { public string id, name, author; }
        [Serializable] sealed class WireSkinObservation
        {
            public long operationGeneration;
            public string profileId, featureId, operationId, operationKind, rotationRun,
                requestConfigSha256, resultingConfigSha256, resolvedKind, resolvedPackId,
                resolvedTreeSha256, resolvedReceiptSha256, activeKind, activePackId,
                activeTreeSha256, activeReceiptSha256, status, detail;
        }
        [Serializable] sealed class WireSkinSnapshot
        {
            public bool ok;
            public long operationGeneration;
            public string code, detail, profileId, configSha256, mode, spriteScope, selectedPackId,
                operationId, featureId, operationKind, evidenceState;
            public string[] eligiblePackIds;
            public WireSkinPack[] packs;
            public WireSkinObservation observation;
        }
#pragma warning restore CS0649
    }

    public sealed class SilksongNativeSkinButton : MonoBehaviour,
        ISubmitHandler, IPointerClickHandler, IMoveHandler, ICancelHandler, ISelectHandler
    {
        internal SilksongNativeModsMenu Owner;
        internal MenuButton Selectable;
        internal int Generation;
        internal int DataIndex = -1;

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(this, Generation)) return;
            Owner.SubmitSkin(this);
        }

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            if (Owner != null && Owner.DriverIsCurrent(this, Generation)) Owner.SelectSkin(this);
            ((ISubmitHandler)this).OnSubmit(eventData);
        }

        void IMoveHandler.OnMove(AxisEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(this, Generation)) return;
            Owner.MoveSkin(this, eventData.moveDir);
            eventData.Use();
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(this, Generation)) return;
            Selectable.ForceDeselect();
            Owner.Close();
            eventData.Use();
        }

        void ISelectHandler.OnSelect(BaseEventData eventData)
        {
            if (Owner != null && Owner.DriverIsCurrent(this, Generation)) Owner.SelectSkin(this);
        }
    }
}
#endif
