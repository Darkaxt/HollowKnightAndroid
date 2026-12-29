#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using GlobalEnums;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DualSouls.Voices
{
    /// <summary>
    /// In-game Voices settings page (V2a / V2), reached from Mods > VOICES and
    /// Options > Audio > VOICES (both at title and while paused). Exists only while
    /// HollowKnightVoices.Active is true and never modifies game audio volumes.
    /// </summary>
    public sealed class VoicePage : MonoBehaviour
    {
        static VoicePage _current;

        UIManager _ui;
        MenuScreen _modsScreen;
        MenuScreen _audioScreen;
        MenuScreen _voicesScreen;
        MenuScreen _returnScreen;
        Selectable _returnSelectable;

        GameObject _stagingRoot;
        readonly List<GameObject> _ownedRoots = new List<GameObject>();

        GameObject _modsEntryRoot;
        MenuButton _modsEntrySelectable;
        MenuButton _modsBackButton;

        GameObject _audioEntryRoot;
        MenuButton _audioEntrySelectable;
        MenuButton _audioBackButton;

        Slider _volumeSlider;
        Text _volumeValueText;
        MenuButton _pageBackButton;
        readonly List<Selectable> _rows = new List<Selectable>();

        VoiceFirstTimeNote _note;
        Coroutine _transitionCoroutine;
        int _generation;
        bool _isOpen;
        bool _transitioning;
        bool _suppressSlider;

        public static bool IsOpen { get { return _current != null && _current._isOpen; } }

        internal static void EnsureAttached(GameObject host)
        {
            if (!HollowKnightVoices.Active || host == null) return;
            if (_current != null) return;
            _current = host.AddComponent<VoicePage>();
        }

        public static void AttachModsScreen(MenuScreen modsScreen)
        {
            if (!HollowKnightVoices.Active || _current == null || modsScreen == null) return;
            _current.BindModsScreen(modsScreen);
        }

        public static void DetachModsScreen(MenuScreen modsScreen)
        {
            if (_current == null) return;
            if (modsScreen == null || ReferenceEquals(_current._modsScreen, modsScreen))
                _current.ClearModsEntry();
        }

        public static void Detach()
        {
            if (_current == null) return;
            VoicePage page = _current;
            _current = null;
            page.TeardownAll();
            Destroy(page);
        }

        public static string Command(string argument)
        {
            string verb = (argument ?? "").Trim().ToLowerInvariant();
            if (!HollowKnightVoices.Active) return "error voices are off";
            if (_current == null) return "error voice page unavailable";
            _current.SyncUiManager();
            switch (verb)
            {
                case "open":
                    _current.Open(
                        _current._audioScreen ?? _current._modsScreen,
                        _current._audioEntrySelectable ?? _current._modsEntrySelectable);
                    return _current.DescribeState();
                case "close":
                    _current.Close();
                    return _current.DescribeState();
                case "":
                case "state":
                    return _current.DescribeState();
                default:
                    return "error voice page [open|close|state]";
            }
        }

        void Awake()
        {
            _stagingRoot = new GameObject("__VoicePageStaging__");
            _stagingRoot.SetActive(false);
            DontDestroyOnLoad(_stagingRoot);
            _note = gameObject.AddComponent<VoiceFirstTimeNote>();
            _note.enabled = false;
            SceneManager.activeSceneChanged += OnSceneChanged;
        }

        void OnDestroy()
        {
            SceneManager.activeSceneChanged -= OnSceneChanged;
            if (ReferenceEquals(_current, this)) _current = null;
            TeardownAll();
            if (_note != null) Destroy(_note);
            if (_stagingRoot != null) Destroy(_stagingRoot);
        }

        void OnSceneChanged(Scene from, Scene to)
        {
            if (_isOpen || _transitioning) ForceAbort();
        }

        void Update()
        {
            if (!HollowKnightVoices.Active)
            {
                if (_note != null && _note.enabled) _note.enabled = false;
                return;
            }
            SyncUiManager();
            UpdateFirstTimeNote();

            if ((_isOpen || _transitioning) && (!BindingIsAlive(_generation) || !MenuStateAllowsPage(_ui.uiState)))
            {
                ForceAbort();
                return;
            }

            // Re-apply Audio menu navigation if MenuButtonList.SetupActive rebuilt it.
            if (_audioScreen != null && _audioScreen.gameObject.activeInHierarchy &&
                _audioEntrySelectable != null && _audioBackButton != null)
            {
                EnsureEntryAboveBack(_audioScreen, _audioEntrySelectable, _audioBackButton);
            }
            if (_modsScreen != null && _modsScreen.gameObject.activeInHierarchy &&
                _modsEntrySelectable != null && _modsBackButton != null)
            {
                EnsureEntryAboveBack(_modsScreen, _modsEntrySelectable, _modsBackButton);
            }
        }

        void UpdateFirstTimeNote()
        {
            if (_note == null) return;
            bool show = !HollowKnightVoices.PageOpened && _ui != null && MenuStateAllowsPage(_ui.uiState);
            if (_note.enabled != show) _note.enabled = show;
        }

        void SyncUiManager()
        {
            UIManager live = UIManager.instance;
            if (ReferenceEquals(live, _ui))
            {
                if (_ui != null && _voicesScreen == null && _ui.audioMenuScreen != null)
                    BindAudioAndPage(_ui);
                return;
            }
            TeardownUiOwned();
            _ui = live;
            _generation++;
            if (_ui != null && _ui.audioMenuScreen != null)
                BindAudioAndPage(_ui);
        }

        void BindAudioAndPage(UIManager ui)
        {
            _audioScreen = ui.audioMenuScreen;
            if (_audioScreen == null || ui.UICanvas == null) return;
            BuildVoicesScreen(_audioScreen, ui.UICanvas.transform);
            _audioBackButton = FindBackButtonByStructure(_audioScreen, ui);
            if (_audioBackButton != null)
            {
                _audioEntryRoot = BuildEntryButton(
                    _audioBackButton, _audioBackButton.transform.parent, "VOICES",
                    out _audioEntrySelectable,
                    () => Open(_audioScreen, _audioEntrySelectable),
                    _audioBackButton);
                PositionAboveButton(_audioEntryRoot, _audioBackButton.gameObject);
                EnsureEntryAboveBack(_audioScreen, _audioEntrySelectable, _audioBackButton);
            }
        }

        void BindModsScreen(MenuScreen modsScreen)
        {
            if (ReferenceEquals(_modsScreen, modsScreen) && _modsEntryRoot != null) return;
            ClearModsEntry();
            _modsScreen = modsScreen;
            _modsBackButton = FindBackButtonByStructure(modsScreen, _ui);
            if (_modsBackButton == null) return;
            _modsEntryRoot = BuildEntryButton(
                _modsBackButton, _modsBackButton.transform.parent, "VOICES",
                out _modsEntrySelectable,
                () => Open(_modsScreen, _modsEntrySelectable),
                _modsBackButton);
            PositionAboveButton(_modsEntryRoot, _modsBackButton.gameObject);
            EnsureEntryAboveBack(_modsScreen, _modsEntrySelectable, _modsBackButton);
        }

        void ClearModsEntry()
        {
            if (_modsEntryRoot != null) Destroy(_modsEntryRoot);
            _modsEntryRoot = null;
            _modsEntrySelectable = null;
            _modsBackButton = null;
            _modsScreen = null;
        }

        // ── Building & neutralizing clones ─────────────────────────────────

        GameObject CloneOwned(GameObject template, Transform parent, bool inactive)
        {
            // Clone under an inactive staging root so Awake/OnEnable never run on inherited
            // native components before we neutralize them.
            GameObject root = Instantiate(template, _stagingRoot.transform, false);
            _ownedRoots.Add(root);
            root.SetActive(false);
            root.transform.SetParent(parent, false);
            if (!inactive) root.SetActive(true);
            return root;
        }

        static void PrepareNativeButton(MenuButton button)
        {
            button.enabled = false;
            button.buttonType = MenuButton.MenuButtonType.Activate;
            button.cancelAction = CancelAction.DoNothing;
            EventTrigger trigger = button.GetComponent<EventTrigger>();
            if (trigger != null) trigger.triggers = new List<EventTrigger.Entry>();
            button.enabled = true;
        }

        static void DisableForeignDrivers(GameObject root)
        {
            Behaviour[] behaviours = root.GetComponentsInChildren<Behaviour>(true);
            for (int i = 0; i < behaviours.Length; i++)
            {
                Behaviour b = behaviours[i];
                if (b == null || b is Animator || b is Graphic || b is CanvasGroup ||
                    b is MenuScreen || b is MenuButton || b is Slider ||
                    b is LayoutGroup || b is ContentSizeFitter || b is LayoutElement ||
                    b is VoicePageEntryDriver || b is VoicePageRowDriver || b is VoicePageBackDriver)
                    continue;
                EventTrigger trigger = b as EventTrigger;
                if (trigger != null) trigger.triggers = new List<EventTrigger.Entry>();
                b.enabled = false;
            }
        }

        void BuildVoicesScreen(MenuScreen audioTemplate, Transform canvasRoot)
        {
            GameObject root = CloneOwned(audioTemplate.gameObject, canvasRoot, inactive: true);
            root.name = "VoicesMenuScreen";
            _voicesScreen = root.GetComponent<MenuScreen>();
            if (_voicesScreen == null) return;

            MenuButtonList oldList = root.GetComponent<MenuButtonList>();
            if (oldList != null) DestroyImmediate(oldList);

            if (_voicesScreen.title != null)
            {
                DisableForeignDrivers(_voicesScreen.title.gameObject);
                SetFirstText(_voicesScreen.title.gameObject, "VOICES");
            }

            _rows.Clear();
            MenuAudioSlider[] sliders = root.GetComponentsInChildren<MenuAudioSlider>(true);
            for (int i = 0; i < sliders.Length; i++)
            {
                if (i == 0)
                    SetupVolumeRow(sliders[i]);
                else
                    DestroyImmediate(sliders[i].gameObject);
            }

            // Neutralize any remaining buttons in controls/content; locate Back by structure.
            _pageBackButton = FindBackButtonByStructure(_voicesScreen, _ui);
            MenuButton[] allButtons = root.GetComponentsInChildren<MenuButton>(true);
            for (int i = 0; i < allButtons.Length; i++)
            {
                MenuButton btn = allButtons[i];
                if (btn == null) continue;
                if (ReferenceEquals(btn, _pageBackButton))
                {
                    PrepareNativeButton(btn);
                    DisableForeignDrivers(btn.gameObject);
                    var backDriver = btn.gameObject.AddComponent<VoicePageBackDriver>();
                    backDriver.Owner = this;
                    backDriver.Selectable = btn;
                    backDriver.Generation = _generation;
                }
                else
                {
                    btn.gameObject.SetActive(false);
                }
            }

            DisableForeignDrivers(root);
            WirePageNavigation();
            _voicesScreen.defaultHighlight = _rows.Count > 0 ? _rows[0] : (Selectable)_pageBackButton;
        }

        void SetupVolumeRow(MenuAudioSlider audioSlider)
        {
            GameObject row = audioSlider.gameObject;
            row.name = "VoiceVolumeRow";
            Slider slider = row.GetComponentInChildren<Slider>(true);
            // Strip MenuAudioSlider immediately so it can never load or write game volumes.
            DestroyImmediate(audioSlider);

            DisableForeignDrivers(row);

            Text[] texts = row.GetComponentsInChildren<Text>(true);
            Text labelText = null;
            Text valueText = null;
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] == null) continue;
                if (slider != null && texts[i].transform.IsChildOf(slider.transform) && valueText == null)
                    valueText = texts[i];
                else if (labelText == null)
                    labelText = texts[i];
                else if (valueText == null)
                    valueText = texts[i];
            }
            if (labelText != null) labelText.text = "VOICE VOLUME";
            _volumeValueText = valueText;

            if (slider != null)
            {
                // Replace onValueChanged to wipe all persistent game-volume listeners.
                slider.onValueChanged = new Slider.SliderEvent();
                slider.minValue = VoiceSettings.MinVolume;
                slider.maxValue = VoiceSettings.MaxVolume;
                slider.wholeNumbers = true;
                slider.onValueChanged.AddListener(OnSliderChanged);

                MenuSelectable ms = slider.GetComponent<MenuSelectable>();
                if (ms != null) ms.cancelAction = CancelAction.DoNothing;
                EventTrigger trig = slider.GetComponent<EventTrigger>();
                if (trig != null) trig.triggers = new List<EventTrigger.Entry>();

                var rowDriver = slider.gameObject.AddComponent<VoicePageRowDriver>();
                rowDriver.Owner = this;
                rowDriver.Selectable = slider;
                rowDriver.Generation = _generation;

                _volumeSlider = slider;
                _rows.Add(slider);
            }
            SyncVolumeDisplay();
        }

        GameObject BuildEntryButton(
            MenuButton template, Transform parent, string label,
            out MenuButton selectable, Action onOpen, MenuButton cancelTarget)
        {
            GameObject clone = CloneOwned(template.gameObject, parent, inactive: true);
            clone.name = "VoicesEntryButton";
            MenuButton btn = clone.GetComponent<MenuButton>() ?? clone.GetComponentInChildren<MenuButton>(true);
            selectable = btn;
            if (btn != null)
            {
                PrepareNativeButton(btn);
                var driver = btn.gameObject.AddComponent<VoicePageEntryDriver>();
                driver.Owner = this;
                driver.Selectable = btn;
                driver.OnOpen = onOpen;
                driver.CancelTarget = cancelTarget != null ? cancelTarget.gameObject : null;
                driver.Generation = _generation;
            }
            DisableForeignDrivers(clone);
            SetFirstText(clone, label);
            clone.SetActive(true);
            return clone;
        }

        // ── Structural Back lookup & navigation ────────────────────────────

        static MenuButton FindBackButtonByStructure(MenuScreen screen, UIManager ui)
        {
            if (screen == null) return null;
            if (screen.controls != null)
            {
                MenuButton[] ctrlButtons = screen.controls.GetComponentsInChildren<MenuButton>(true);
                MenuButton back = PickBackButton(ctrlButtons, ui);
                if (back != null) return back;
            }
            if (screen.content != null)
            {
                MenuButton[] contentButtons = screen.content.GetComponentsInChildren<MenuButton>(true);
                MenuButton back = PickBackButton(contentButtons, ui);
                if (back != null) return back;
            }
            return null;
        }

        static MenuButton PickBackButton(MenuButton[] buttons, UIManager ui)
        {
            if (buttons == null || buttons.Length == 0) return null;
            for (int i = 0; i < buttons.Length; i++)
            {
                MenuButton btn = buttons[i];
                if (btn == null) continue;
                EventTrigger trigger = btn.GetComponent<EventTrigger>();
                if (trigger == null || trigger.triggers == null) continue;
                for (int t = 0; t < trigger.triggers.Count; t++)
                {
                    EventTrigger.Entry entry = trigger.triggers[t];
                    if (entry == null || entry.callback == null) continue;
                    for (int p = 0; p < entry.callback.GetPersistentEventCount(); p++)
                    {
                        if (ui != null && ReferenceEquals(entry.callback.GetPersistentTarget(p), ui))
                        {
                            string method = entry.callback.GetPersistentMethodName(p);
                            if (method != null && method.IndexOf("Options", StringComparison.OrdinalIgnoreCase) >= 0)
                                return btn;
                        }
                    }
                }
            }
            return buttons[buttons.Length - 1];
        }

        static void PositionAboveButton(GameObject entry, GameObject backButton)
        {
            if (entry == null || backButton == null) return;
            int backSibling = backButton.transform.GetSiblingIndex();
            entry.transform.SetSiblingIndex(backSibling);
            RectTransform entryRect = entry.transform as RectTransform;
            RectTransform backRect = backButton.transform as RectTransform;
            if (entryRect != null && backRect != null && entry.transform.parent.GetComponent<LayoutGroup>() == null)
            {
                float step = Math.Max(backRect.sizeDelta.y, 48f);
                entryRect.anchoredPosition = new Vector2(backRect.anchoredPosition.x, backRect.anchoredPosition.y + step);
            }
        }

        static void EnsureEntryAboveBack(MenuScreen screen, Selectable entry, Selectable back)
        {
            if (screen == null || entry == null || back == null) return;
            Navigation backNav = back.navigation;
            if (ReferenceEquals(backNav.selectOnUp, entry)) return;

            Selectable prev = backNav.selectOnUp;
            if (prev == null || ReferenceEquals(prev, back) || ReferenceEquals(prev, entry))
            {
                SetVertical(entry, back, back);
                SetVertical(back, entry, entry);
                return;
            }
            SetVertical(prev, prev.navigation.selectOnUp, entry);
            SetVertical(entry, prev, back);
            SetVertical(back, entry, backNav.selectOnDown);
        }

        void WirePageNavigation()
        {
            var items = new List<Selectable>(_rows);
            if (_pageBackButton != null) items.Add(_pageBackButton);
            for (int i = 0; i < items.Count; i++)
            {
                Selectable up = items[(i - 1 + items.Count) % items.Count];
                Selectable down = items[(i + 1) % items.Count];
                SetVertical(items[i], up, down);
            }
        }

        static void SetVertical(Selectable selectable, Selectable up, Selectable down)
        {
            if (selectable == null) return;
            Navigation nav = selectable.navigation;
            nav.mode = Navigation.Mode.Explicit;
            nav.selectOnUp = up;
            nav.selectOnDown = down;
            selectable.navigation = nav;
        }

        // ── Open / Close via UIManager.ShowMenu & HideMenu ─────────────────

        internal bool DriverIsCurrent(int generation)
        {
            return generation == _generation && BindingIsAlive(generation) && MenuStateAllowsPage(_ui.uiState);
        }

        internal void Open(MenuScreen caller, Selectable opener)
        {
            if (_isOpen || _transitioning || caller == null || _voicesScreen == null ||
                !BindingIsAlive(_generation) || !MenuStateAllowsPage(_ui.uiState))
                return;

            // Deselect the current control before opening so ShowMenu's HighlightDefault reaches our slider (#159).
            GameObject current = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            MenuSelectable selected = current != null ? current.GetComponent<MenuSelectable>() : null;
            if (selected != null) selected.ForceDeselect();
            else if (current != null) EventSystem.current.SetSelectedGameObject(null);

            _returnScreen = caller;
            _returnSelectable = opener;
            _transitioning = true;
            _transitionCoroutine = StartCoroutine(OpenRoutine(caller, _generation));
        }

        IEnumerator OpenRoutine(MenuScreen caller, int generation)
        {
            yield return _ui.HideMenu(caller);
            if (!BindingIsAlive(generation) || !MenuStateAllowsPage(_ui.uiState))
            {
                ForceAbort();
                yield break;
            }

            HollowKnightVoices.MarkPageOpened();
            SyncVolumeDisplay();
            _isOpen = true;
            yield return _ui.ShowMenu(_voicesScreen);
            if (!BindingIsAlive(generation) || !MenuStateAllowsPage(_ui.uiState))
            {
                ForceAbort();
                yield break;
            }

            _transitioning = false;
            _transitionCoroutine = null;
        }

        internal void Close()
        {
            if (!_isOpen || _transitioning || !BindingIsAlive(_generation)) return;
            _transitioning = true;
            _transitionCoroutine = StartCoroutine(CloseRoutine(_returnScreen, _returnSelectable, _generation));
        }

        IEnumerator CloseRoutine(MenuScreen returnScreen, Selectable returnSelectable, int generation)
        {
            _isOpen = false;
            yield return _ui.HideMenu(_voicesScreen);
            if (!BindingIsAlive(generation))
            {
                _transitioning = false;
                _transitionCoroutine = null;
                yield break;
            }

            if (returnScreen != null && MenuStateAllowsPage(_ui.uiState))
            {
                yield return _ui.ShowMenu(returnScreen);
                if (BindingIsAlive(generation) && returnSelectable != null && returnSelectable.isActiveAndEnabled)
                    returnSelectable.Select();
            }

            _transitioning = false;
            _transitionCoroutine = null;
        }

        void ForceAbort()
        {
            if (_transitionCoroutine != null)
            {
                StopCoroutine(_transitionCoroutine);
                _transitionCoroutine = null;
            }
            _isOpen = false;
            _transitioning = false;
            if (_ui != null && _voicesScreen != null)
                _ui.HideMenuInstant(_voicesScreen);
        }

        // ── Slider & cleanup ───────────────────────────────────────────────

        void OnSliderChanged(float raw)
        {
            if (_suppressSlider) return;
            int value = VoiceSettings.ClampVolume((int)Math.Round(raw, MidpointRounding.AwayFromZero));
            HollowKnightVoices.SetVolume(value);
            if (_volumeValueText != null) _volumeValueText.text = value.ToString();
        }

        void SyncVolumeDisplay()
        {
            int vol = HollowKnightVoices.CurrentVolume;
            _suppressSlider = true;
            try
            {
                if (_volumeSlider != null) _volumeSlider.value = vol;
                if (_volumeValueText != null) _volumeValueText.text = vol.ToString();
            }
            finally { _suppressSlider = false; }
        }

        bool BindingIsAlive(int generation)
        {
            return generation == _generation && _ui != null && _voicesScreen != null;
        }

        static bool MenuStateAllowsPage(UIState state)
        {
            return state == UIState.PAUSED || state == UIState.MAIN_MENU_HOME;
        }

        void TeardownUiOwned()
        {
            ForceAbort();
            for (int i = 0; i < _ownedRoots.Count; i++)
            {
                if (_ownedRoots[i] != null) Destroy(_ownedRoots[i]);
            }
            _ownedRoots.Clear();
            _voicesScreen = null;
            _audioScreen = null;
            _audioEntryRoot = null;
            _audioEntrySelectable = null;
            _audioBackButton = null;
            _modsEntryRoot = null;
            _modsEntrySelectable = null;
            _modsBackButton = null;
            _modsScreen = null;
            _volumeSlider = null;
            _volumeValueText = null;
            _pageBackButton = null;
            _rows.Clear();
        }

        void TeardownAll()
        {
            if (_note != null) _note.enabled = false;
            TeardownUiOwned();
            _ui = null;
        }

        string DescribeState()
        {
            return "voice page: open=" + (_isOpen ? "true" : "false") +
                " volume=" + HollowKnightVoices.CurrentVolume +
                " pageOpened=" + (HollowKnightVoices.PageOpened ? "true" : "false") +
                " entries=mods:" + (_modsEntryRoot != null ? "yes" : "no") +
                ",audio:" + (_audioEntryRoot != null ? "yes" : "no");
        }

        static void SetFirstText(GameObject root, string text)
        {
            if (root == null) return;
            Text uiText = root.GetComponentInChildren<Text>(true);
            if (uiText != null) uiText.text = text;
        }
    }

    /// <summary>
    /// Minimal first-time note enabled only at the title or pause menu until the
    /// Voices page is opened once; disabled during gameplay so OnGUI never runs.
    /// </summary>
    sealed class VoiceFirstTimeNote : MonoBehaviour
    {
        const string NoteText = "Voices enabled: open Options > Audio > VOICES or Mods > VOICES to adjust volume.";
        GUIStyle _boxStyle;
        int _lastScreenHeight;

        void OnGUI()
        {
            if (_boxStyle == null || _lastScreenHeight != Screen.height)
            {
                _lastScreenHeight = Screen.height;
                _boxStyle = new GUIStyle(GUI.skin.box);
                _boxStyle.fontSize = Math.Max(16, Screen.height / 45);
                _boxStyle.alignment = TextAnchor.MiddleCenter;
                _boxStyle.wordWrap = true;
            }
            float w = Math.Min(Screen.width * 0.72f, 760f);
            float h = _boxStyle.fontSize * 2.4f;
            GUI.Box(new Rect((Screen.width - w) * 0.5f, 14f, w, h), NoteText, _boxStyle);
        }
    }

    sealed class VoicePageEntryDriver : MonoBehaviour,
        ISubmitHandler, IPointerClickHandler, ICancelHandler
    {
        internal VoicePage Owner;
        internal MenuButton Selectable;
        internal Action OnOpen;
        internal GameObject CancelTarget;
        internal int Generation;

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(Generation) || OnOpen == null) return;
            OnOpen();
        }

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            ((ISubmitHandler)this).OnSubmit(eventData);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(Generation) || CancelTarget == null) return;
            Selectable.ForceDeselect();
            ExecuteEvents.Execute(CancelTarget, eventData, ExecuteEvents.cancelHandler);
        }
    }

    sealed class VoicePageRowDriver : MonoBehaviour, ICancelHandler
    {
        internal VoicePage Owner;
        internal Selectable Selectable;
        internal int Generation;

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Owner == null || !Owner.DriverIsCurrent(Generation)) return;
            MenuSelectable ms = Selectable as MenuSelectable;
            if (ms != null) ms.ForceDeselect();
            else if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            Owner.Close();
            eventData.Use();
        }
    }

    sealed class VoicePageBackDriver : MonoBehaviour,
        ISubmitHandler, IPointerClickHandler, ICancelHandler
    {
        internal VoicePage Owner;
        internal MenuButton Selectable;
        internal int Generation;

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(Generation)) return;
            Selectable.ForceDeselect();
            Owner.Close();
        }

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            ((ISubmitHandler)this).OnSubmit(eventData);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(Generation)) return;
            Selectable.ForceDeselect();
            Owner.Close();
            eventData.Use();
        }
    }
}
#endif
