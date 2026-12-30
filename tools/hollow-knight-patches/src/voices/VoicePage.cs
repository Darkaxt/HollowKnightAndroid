#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using GlobalEnums;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace DualSouls.Voices
{
    // The game has a SceneManager of its own.
    using Scene = UnityEngine.SceneManagement.Scene;
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// In-game Voices settings page (V2a / V2), reached from Mods > VOICES and
    /// Options > Audio > VOICES (both at title and while paused). Exists only while
    /// the voices are on and never modifies game audio volumes. In a port without
    /// the dialogue hooks it has one line that says so instead of the settings.
    /// </summary>
    public sealed partial class VoicePage : MonoBehaviour
    {
        const float AudioRowFirstY = -80f;
        const float AudioRowStep = 120f;
        const float UiScanIntervalSeconds = 1f;
        const float AbortSuppressSeconds = 2.5f;

        static readonly FieldInfo SliderField =
            typeof(MenuAudioSlider).GetField("slider", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo TextUiField =
            typeof(MenuAudioSlider).GetField("textUI", BindingFlags.Instance | BindingFlags.NonPublic);
        static readonly FieldInfo IsFadingMenuField =
            typeof(UIManager).GetField("isFadingMenu", BindingFlags.Instance | BindingFlags.NonPublic);

        const string UnavailableLine = "Voices unavailable: this game version does not fit";

        static VoicePage _current;


        UIManager _ui;
        bool _buildAttemptedForUi;
        float _nextUiScanTime;

        MenuScreen _modsScreen;
        Selectable _modsVoicesSelectable;

        MenuScreen _audioScreen;
        MenuScreen _voicesScreen;
        MenuScreen _returnScreen;
        Selectable _returnSelectable;

        GameObject _stagingRoot;
        readonly List<GameObject> _ownedRoots = new List<GameObject>();

        GameObject _audioEntryRoot;
        MenuButton _audioEntrySelectable;
        MenuButton _audioBackButton;
        Selectable _audioLastSlider;

        Slider _volumeSlider;
        Text _volumeLabelText;
        Text _volumeValueText;
        MenuButton _pageBackButton;
        readonly List<Selectable> _rows = new List<Selectable>();

        VoiceFirstTimeNote _note;
        Coroutine _transitionCoroutine;
        float _suppressHiddenUntil;
        int _generation;
        bool _isOpen;
        bool _transitioning;
        bool _suppressSlider;

        public static bool IsOpen { get { return _current != null && (_current._isOpen || _current._transitioning); } }

        static bool Wanted { get { return HollowKnightVoices.Active || HollowKnightVoices.Unavailable; } }

        internal static void EnsureAttached(GameObject host)
        {
            if (!Wanted || host == null) return;
            if (_current != null) return;
            _current = host.AddComponent<VoicePage>();
        }

        public static void RegisterModsMenu(MenuScreen modsScreen, Selectable voicesSelectable)
        {
            if (!Wanted || _current == null || modsScreen == null) return;
            _current._modsScreen = modsScreen;
            _current._modsVoicesSelectable = voicesSelectable;
        }

        public static void UnregisterModsMenu(MenuScreen modsScreen)
        {
            if (_current == null) return;
            if (modsScreen == null || ReferenceEquals(_current._modsScreen, modsScreen))
            {
                _current._modsScreen = null;
                _current._modsVoicesSelectable = null;
            }
        }

        public static void OpenFromMods(MenuScreen modsScreen, Selectable opener)
        {
            if (!Wanted || _current == null) return;
            _current.SyncUiManager(forceScan: true);
            _current.Open(modsScreen, opener);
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
            if (!Wanted) return "error voices are off";
            if (_current == null) return "error voice page unavailable";
            _current.SyncUiManager(forceScan: true);
            switch (verb)
            {
                case "open":
                {
                    MenuScreen caller = null;
                    Selectable opener = null;
                    if (_current._audioScreen != null && _current._audioScreen.gameObject.activeInHierarchy)
                    {
                        caller = _current._audioScreen;
                        opener = _current._audioEntrySelectable;
                    }
                    else if (_current._modsScreen != null && _current._modsScreen.gameObject.activeInHierarchy)
                    {
                        caller = _current._modsScreen;
                        opener = _current._modsVoicesSelectable;
                    }
                    if (caller == null) return "error open Audio or Mods menu first";
                    _current.Open(caller, opener);
                    return _current.DescribeState();
                }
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
            _nextUiScanTime = 0f;
        }

        void Update()
        {
            if (!Wanted)
            {
                if (_note != null && _note.enabled) _note.enabled = false;
                return;
            }
            SyncUiManager(forceScan: false);
            UpdateFirstTimeNote();

            if (!_isOpen && !_transitioning && Time.unscaledTime < _suppressHiddenUntil &&
                _voicesScreen != null && _voicesScreen.gameObject.activeSelf)
            {
                HideScreenDirectly(_voicesScreen);
            }

            if ((_isOpen || _transitioning) && (!BindingIsAlive(_generation) || !MenuStateAllowsPage(_ui.uiState)))
            {
                ForceAbort();
                return;
            }

            // Re-apply Audio menu navigation if MenuButtonList.SetupActive rebuilt it.
            if (_audioScreen != null && _audioScreen.gameObject.activeInHierarchy &&
                _audioEntrySelectable != null && _audioBackButton != null)
            {
                EnsureAudioEntryNavigation(_audioScreen, _audioEntrySelectable, _audioBackButton);
            }
        }

        void UpdateFirstTimeNote()
        {
            if (_note == null) return;
            bool show = HollowKnightVoices.Active && !HollowKnightVoices.PageOpened && _ui != null && MenuStateAllowsPage(_ui.uiState);
            if (_note.enabled != show) _note.enabled = show;
        }

        // Never calls UIManager.instance (which logs an error every frame during startup).
        static UIManager FindResidentUiManager()
        {
            UIManager[] managers = Resources.FindObjectsOfTypeAll<UIManager>();
            UIManager match = null;
            for (int i = 0; i < managers.Length; i++)
            {
                UIManager candidate = managers[i];
                if (candidate == null || candidate.gameObject == null) continue;
                if (!candidate.gameObject.scene.IsValid() || !candidate.gameObject.scene.isLoaded) continue;
                if (candidate.audioMenuScreen == null || candidate.UICanvas == null) continue;
                if (match != null && !ReferenceEquals(match, candidate)) return null;
                match = candidate;
            }
            return match;
        }

        void SyncUiManager(bool forceScan)
        {
            if (_ui != null && _ui.gameObject != null && _ui.audioMenuScreen != null)
            {
                if (!_buildAttemptedForUi) BindAudioAndPage(_ui);
                return;
            }
            if (!forceScan && Time.unscaledTime < _nextUiScanTime) return;
            _nextUiScanTime = Time.unscaledTime + UiScanIntervalSeconds;

            UIManager live = FindResidentUiManager();
            if (ReferenceEquals(live, _ui)) return;

            TeardownUiOwned();
            _ui = live;
            _buildAttemptedForUi = false;
            _generation++;
            if (_ui != null) BindAudioAndPage(_ui);
        }

        void BindAudioAndPage(UIManager ui)
        {
            _buildAttemptedForUi = true;
            try
            {
                _audioScreen = ui.audioMenuScreen;
                if (_audioScreen == null || ui.UICanvas == null)
                {
                    LogMissing(_audioScreen == null ? "AudioMenuScreen" : "UICanvas");
                    return;
                }
                BuildVoicesScreen(_audioScreen, ui.UICanvas.transform);
                _audioBackButton = FindAudioBackButton(_audioScreen, ui);
                if (_audioBackButton == null)
                {
                    Debug.LogWarning("[HK voices] AudioMenuScreen Back button (ApplyAudioMenuSettings) not found; skipping Audio entry.");
                    return;
                }
                Transform content = _audioScreen.content != null ? _audioScreen.content.transform : null;
                if (content == null)
                {
                    LogMissing("Content of AudioMenuScreen, so no VOICES entry there");
                    return;
                }
                _audioLastSlider = FindLastAudioSlider(_audioScreen);
                _audioEntryRoot = BuildAudioEntryButton(content, _audioBackButton, "VOICES", out _audioEntrySelectable);
                EnsureAudioEntryNavigation(_audioScreen, _audioEntrySelectable, _audioBackButton);
            }
            catch (Exception e)
            {
                Debug.LogError("[HK voices] failed to build Voices page: " + e);
            }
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
                    b is MenuScreen || b is MenuButton || b is Slider || b is SliderRightStickInput ||
                    b is LayoutGroup || b is ContentSizeFitter || b is LayoutElement ||
                    b.GetType() == typeof(Selectable) || b is VoicePageOptionDriver ||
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
            if (_voicesScreen == null)
            {
                LogMissing("MenuScreen of the copied AudioMenuScreen");
                return;
            }

            MenuButtonList oldList = root.GetComponent<MenuButtonList>();
            if (oldList != null) DestroyImmediate(oldList);

            if (_voicesScreen.title != null)
            {
                DisableForeignDrivers(_voicesScreen.title.gameObject);
                SetFirstText(_voicesScreen.title.gameObject, "VOICES");
            }
            else LogMissing("Title");
            StopLayout(_voicesScreen);

            _rows.Clear();
            MenuAudioSlider[] sliders = root.GetComponentsInChildren<MenuAudioSlider>(true);
            GameObject sliderRowTemplate = null;
            for (int i = 0; i < sliders.Length; i++)
            {
                // MasterVolume/SoundVolume/MusicVolume are the parent wrappers of MasterSlider/SoundSlider/MusicSlider.
                GameObject rowWrapper = sliders[i].transform.parent != null
                    ? sliders[i].transform.parent.gameObject
                    : sliders[i].gameObject;
                if (i == 0)
                    sliderRowTemplate = rowWrapper;
                else
                    DestroyImmediate(rowWrapper);
            }

            if (sliderRowTemplate == null) LogMissing("row with a MenuAudioSlider");
            if (sliderRowTemplate != null && HollowKnightVoices.Unavailable)
            {
                ReplaceRowWithLine(sliderRowTemplate, UnavailableLine);
            }
            else if (sliderRowTemplate != null)
            {
                List<GameObject> optionRows = CloneOptionRows(sliderRowTemplate);
                ConfigureSliderRow(sliderRowTemplate);
                BuildOptions(optionRows);
            }

            _pageBackButton = FindAudioBackButton(_voicesScreen, _ui);
            if (_pageBackButton == null) LogMissing("ApplyButton (Back)");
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

        // Looks like the row's own label, at the place of the row.
        static void ReplaceRowWithLine(GameObject row, string line)
        {
            var holder = new GameObject("VoicesUnavailable", typeof(RectTransform));
            holder.layer = row.layer;
            holder.transform.SetParent(row.transform.parent, false);
            RectTransform rect = (RectTransform)holder.transform;
            rect.anchorMin = new Vector2(0f, 1f);
            rect.anchorMax = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(960f, AudioRowFirstY);
            rect.sizeDelta = new Vector2(1920f, AudioRowStep);

            Text text = holder.AddComponent<Text>();
            Text style = row.GetComponentInChildren<Text>(true);
            if (style != null)
            {
                text.font = style.font;
                text.fontSize = style.fontSize;
                text.color = style.color;
            }
            text.alignment = TextAnchor.MiddleCenter;
            text.raycastTarget = false;
            text.text = line;
            DestroyImmediate(row);
        }

        void ConfigureSliderRow(GameObject rowWrapper)
        {
            rowWrapper.name = "VoiceRow_Volume";
            RectTransform rowRect = rowWrapper.transform as RectTransform;
            if (rowRect != null)
                rowRect.anchoredPosition = new Vector2(rowRect.anchoredPosition.x, AudioRowFirstY);

            MenuAudioSlider audioSlider = rowWrapper.GetComponentInChildren<MenuAudioSlider>(true);
            Slider slider = audioSlider != null && SliderField != null ? SliderField.GetValue(audioSlider) as Slider : null;
            Text valueText = audioSlider != null && TextUiField != null ? TextUiField.GetValue(audioSlider) as Text : null;
            if (slider == null) slider = rowWrapper.GetComponentInChildren<Slider>(true);
            if (audioSlider != null) DestroyImmediate(audioSlider);

            DisableForeignDrivers(rowWrapper);

            // Label sits at MasterSlider/Label in the AudioMenuScreen hierarchy; value text is textUI.
            Transform labelTransform = slider != null ? slider.transform.Find("Label") : null;
            Text labelText = labelTransform != null ? labelTransform.GetComponent<Text>() : null;
            if (labelText == null)
            {
                Text[] texts = rowWrapper.GetComponentsInChildren<Text>(true);
                for (int i = 0; i < texts.Length; i++)
                {
                    if (texts[i] != null && !ReferenceEquals(texts[i], valueText))
                    {
                        labelText = texts[i];
                        break;
                    }
                }
            }
            if (labelText != null) labelText.text = "VOICE VOLUME";
            else LogMissing("Label of the volume row");
            if (valueText == null) LogMissing("MenuAudioSlider.textUI of the volume row");
            if (slider == null) LogMissing("Slider of the volume row");
            _volumeLabelText = labelText;
            _volumeValueText = valueText;

            if (slider != null)
            {
                slider.onValueChanged = new Slider.SliderEvent();
                slider.minValue = VoiceSettings.MinVolume;
                slider.maxValue = VoiceSettings.MaxVolume;
                slider.wholeNumbers = true;
                slider.onValueChanged.AddListener(OnSliderChanged);

                EventTrigger trig = slider.GetComponent<EventTrigger>();
                if (trig != null) trig.triggers = new List<EventTrigger.Entry>();
                if (slider.GetComponent<SliderRightStickInput>() == null)
                    slider.gameObject.AddComponent<SliderRightStickInput>();

                Animator leftCursor, rightCursor;
                FindSliderCursors(slider.transform, out leftCursor, out rightCursor);
                if (leftCursor == null || rightCursor == null) LogMissing("CursorHotspot cursors of the volume row");

                var rowDriver = slider.gameObject.AddComponent<VoicePageRowDriver>();
                rowDriver.Owner = this;
                rowDriver.Selectable = slider;
                rowDriver.LeftCursor = leftCursor;
                rowDriver.RightCursor = rightCursor;
                rowDriver.Generation = _generation;

                _volumeSlider = slider;
                _rows.Add(slider);
            }
            SyncVolumeDisplay();
        }

        static void FindSliderCursors(Transform sliderTransform, out Animator left, out Animator right)
        {
            left = right = null;
            Transform hotspot = sliderTransform.Find("CursorHotspot");
            if (hotspot == null) return;
            Transform l = hotspot.Find("CursorLeft");
            Transform r = hotspot.Find("CursorRight");
            if (l != null) left = l.GetComponent<Animator>();
            if (r != null) right = r.GetComponent<Animator>();
        }

        GameObject BuildAudioEntryButton(
            Transform content, MenuButton template, string label, out MenuButton selectable)
        {
            // Place in AudioMenuScreen/Content at the 4th row (y = -440, below Master -80, Sound -200, Music -320),
            // leaving Controls/DefaultsButton (+77) and Controls/ApplyButton (-64) untouched.
            var wrapper = new GameObject("VoicesAudioOption", typeof(RectTransform));
            _ownedRoots.Add(wrapper);
            wrapper.transform.SetParent(content, false);
            RectTransform wrapperRect = (RectTransform)wrapper.transform;
            wrapperRect.anchorMin = new Vector2(0f, 1f);
            wrapperRect.anchorMax = new Vector2(0f, 1f);
            wrapperRect.anchoredPosition = new Vector2(960f, AudioRowFirstY - AudioRowStep * 3f);
            wrapperRect.sizeDelta = new Vector2(1920f, 0f);

            GameObject clone = CloneOwned(template.gameObject, wrapper.transform, inactive: true);
            clone.name = "VoicesAudioButton";
            RectTransform btnRect = clone.transform as RectTransform;
            if (btnRect != null)
            {
                btnRect.anchorMin = new Vector2(0.5f, 0.5f);
                btnRect.anchorMax = new Vector2(0.5f, 0.5f);
                btnRect.anchoredPosition = Vector2.zero;
            }
            MenuButton btn = clone.GetComponent<MenuButton>() ?? clone.GetComponentInChildren<MenuButton>(true);
            selectable = btn;
            if (btn != null)
            {
                PrepareNativeButton(btn);
                var driver = btn.gameObject.AddComponent<VoicePageEntryDriver>();
                driver.Owner = this;
                driver.Selectable = btn;
                driver.OnOpen = () => Open(_audioScreen, btn);
                driver.CancelTarget = template.gameObject;
                driver.Generation = _generation;
            }
            DisableForeignDrivers(clone);
            SetFirstText(clone, label);
            clone.SetActive(true);
            return wrapper;
        }

        // ── Structural Back lookup & navigation ────────────────────────────

        static MenuButton FindAudioBackButton(MenuScreen screen, UIManager ui)
        {
            if (screen == null || screen.controls == null) return null;
            MenuButton[] buttons = screen.controls.GetComponentsInChildren<MenuButton>(true);
            MenuButton byName = null;
            for (int i = 0; i < buttons.Length; i++)
            {
                MenuButton btn = buttons[i];
                if (btn == null) continue;
                if (string.Equals(btn.gameObject.name, "ApplyButton", StringComparison.Ordinal))
                    byName = btn;
                EventTrigger trigger = btn.GetComponent<EventTrigger>();
                if (trigger == null || trigger.triggers == null) continue;
                for (int t = 0; t < trigger.triggers.Count; t++)
                {
                    EventTrigger.Entry entry = trigger.triggers[t];
                    if (entry == null || (entry.eventID != EventTriggerType.Submit &&
                        entry.eventID != EventTriggerType.PointerClick) || entry.callback == null) continue;
                    for (int p = 0; p < entry.callback.GetPersistentEventCount(); p++)
                    {
                        if (ui != null && ReferenceEquals(entry.callback.GetPersistentTarget(p), ui) &&
                            string.Equals(entry.callback.GetPersistentMethodName(p),
                                nameof(UIManager.ApplyAudioMenuSettings), StringComparison.Ordinal))
                            return btn;
                    }
                }
            }
            return byName;
        }

        static Selectable FindLastAudioSlider(MenuScreen audioScreen)
        {
            if (audioScreen == null || audioScreen.content == null) return null;
            Slider[] sliders = audioScreen.content.GetComponentsInChildren<Slider>(false);
            return sliders.Length > 0 ? (Selectable)sliders[sliders.Length - 1] : null;
        }

        void EnsureAudioEntryNavigation(MenuScreen audioScreen, Selectable entry, Selectable back)
        {
            if (audioScreen == null || entry == null || back == null) return;
            if (_audioLastSlider == null || !_audioLastSlider.gameObject.activeInHierarchy)
                _audioLastSlider = FindLastAudioSlider(audioScreen);
            Selectable lastSlider = _audioLastSlider;
            if (lastSlider == null) return;
            if (ReferenceEquals(lastSlider.navigation.selectOnDown, entry)) return;

            Selectable below = lastSlider.navigation.selectOnDown ?? back;
            SetVertical(lastSlider, lastSlider.navigation.selectOnUp, entry);
            SetVertical(entry, lastSlider, below);
            SetVertical(below, entry, below.navigation.selectOnDown);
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

            // Deselect before opening so ShowMenu's HighlightDefault reaches our slider (#159).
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
            bool wasTransitioning = _transitioning;
            if (_transitionCoroutine != null)
            {
                StopCoroutine(_transitionCoroutine);
                _transitionCoroutine = null;
            }
            _isOpen = false;
            _transitioning = false;
            _suppressHiddenUntil = Time.unscaledTime + AbortSuppressSeconds;

            if (_voicesScreen != null)
            {
                EventSystem events = EventSystem.current;
                if (events != null && events.currentSelectedGameObject != null &&
                    events.currentSelectedGameObject.transform.IsChildOf(_voicesScreen.transform))
                    events.SetSelectedGameObject(null);
                HideScreenDirectly(_voicesScreen);
            }

            // If we cut off ShowMenu/HideMenu mid-fade, clear UIManager.isFadingMenu, and only
            // re-enable UI input if the game is still in a menu state (never during gameplay).
            if (wasTransitioning && _ui != null)
            {
                if (IsFadingMenuField != null) IsFadingMenuField.SetValue(_ui, false);
                if (MenuStateAllowsPage(_ui.uiState) && InputHandler.Instance != null)
                    InputHandler.Instance.StartUIInput();
            }
        }

        static void HideScreenDirectly(MenuScreen screen)
        {
            if (screen == null) return;
            CanvasGroup cg = screen.screenCanvasGroup;
            if (cg != null)
            {
                cg.alpha = 0f;
                cg.interactable = false;
                cg.blocksRaycasts = false;
            }
            screen.gameObject.SetActive(false);
        }

        // ── Slider & cleanup ───────────────────────────────────────────────

        void OnSliderChanged(float raw)
        {
            if (_suppressSlider) return;
            int value = VoiceSettings.ClampVolume((int)Math.Round(raw, MidpointRounding.AwayFromZero));
            HollowKnightVoices.SetVolume(value);
            if (_volumeValueText != null) _volumeValueText.text = value.ToString();
            // Dampen Audio depends on the voice volume.
            RefreshOptions();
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
            RefreshOptions();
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
            _audioLastSlider = null;
            _volumeSlider = null;
            _volumeLabelText = null;
            _volumeValueText = null;
            _pageBackButton = null;
            _rows.Clear();
            ForgetOptions();
        }

        void TeardownAll()
        {
            if (_note != null) _note.enabled = false;
            TeardownUiOwned();
            _modsScreen = null;
            _modsVoicesSelectable = null;
            _ui = null;
            _buildAttemptedForUi = false;
        }

        string DescribeState()
        {
            return "voice page: open=" + (_isOpen ? "true" : "false") +
                (HollowKnightVoices.Unavailable ? " unavailable" : "") +
                " volume=" + HollowKnightVoices.CurrentVolume +
                " options=" + VoiceOptions.Describe(HollowKnightVoices.Settings, HollowKnightVoices.DampenAllowed) +
                " pageOpened=" + (HollowKnightVoices.PageOpened ? "true" : "false") +
                " entries=mods:" + (_modsVoicesSelectable != null ? "yes" : "no") +
                ",audio:" + (_audioEntryRoot != null ? "yes" : "no") +
                DescribeLines();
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

        void OnGUI()
        {
            VoiceNoteBox.Draw(0, NoteText);
        }
    }

    /// <summary>
    /// Tells that the recordings are still being opened. Added only when there is
    /// something to say and removed afterwards, so OnGUI never stays behind.
    /// </summary>
    sealed class VoiceLoadingNote : MonoBehaviour
    {
        VoiceLoading _loading;
        string _text;

        internal static void ShowIfNeeded(GameObject host, VoiceLoading loading)
        {
            if (loading.Text(Time.realtimeSinceStartup) == null || host.GetComponent<VoiceLoadingNote>() != null) return;
            host.AddComponent<VoiceLoadingNote>()._loading = loading;
        }

        void Update()
        {
            _text = _loading.Text(Time.realtimeSinceStartup);
            if (_text == null) Destroy(this);
        }

        void OnGUI()
        {
            if (_text != null) VoiceNoteBox.Draw(1, _text);
        }
    }

    /// <summary>The box of the notes above the game; each line has its own place, so none covers another.</summary>
    static class VoiceNoteBox
    {
        const float Top = 14f;
        const float Gap = 8f;
        static GUIStyle _style;
        static int _lastScreenHeight;

        internal static void Draw(int line, string text)
        {
            if (_style == null || _lastScreenHeight != Screen.height)
            {
                _lastScreenHeight = Screen.height;
                _style = new GUIStyle(GUI.skin.box);
                _style.fontSize = Math.Max(16, Screen.height / 45);
                _style.alignment = TextAnchor.MiddleCenter;
                _style.wordWrap = true;
            }
            float w = Math.Min(Screen.width * 0.72f, 760f);
            float h = _style.fontSize * 2.4f;
            GUI.Box(new Rect((Screen.width - w) * 0.5f, Top + line * (h + Gap), w, h), text, _style);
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

    sealed class VoicePageRowDriver : MonoBehaviour,
        ISelectHandler, IDeselectHandler, ICancelHandler
    {
        static readonly int ShowId = Animator.StringToHash("show");
        static readonly int HideId = Animator.StringToHash("hide");

        internal VoicePage Owner;
        internal Selectable Selectable;
        internal Animator LeftCursor;
        internal Animator RightCursor;
        internal int Generation;

        void ISelectHandler.OnSelect(BaseEventData eventData)
        {
            TriggerCursor(LeftCursor, show: true);
            TriggerCursor(RightCursor, show: true);
            if (Owner != null) Owner.ShowVolumeHelp();
        }

        void IDeselectHandler.OnDeselect(BaseEventData eventData)
        {
            TriggerCursor(LeftCursor, show: false);
            TriggerCursor(RightCursor, show: false);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Owner == null || !Owner.DriverIsCurrent(Generation)) return;
            TriggerCursor(LeftCursor, show: false);
            TriggerCursor(RightCursor, show: false);
            MenuSelectable ms = Selectable as MenuSelectable;
            if (ms != null) ms.ForceDeselect();
            else if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            Owner.Close();
            eventData.Use();
        }

        internal static void TriggerCursor(Animator cursor, bool show)
        {
            if (cursor == null) return;
            cursor.ResetTrigger(show ? HideId : ShowId);
            cursor.SetTrigger(show ? ShowId : HideId);
        }
    }

    sealed class VoicePageBackDriver : MonoBehaviour,
        ISelectHandler, ISubmitHandler, IPointerClickHandler, ICancelHandler
    {
        internal VoicePage Owner;
        internal MenuButton Selectable;
        internal int Generation;

        void ISelectHandler.OnSelect(BaseEventData eventData)
        {
            if (Owner != null) Owner.ShowHelp(null);
        }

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
