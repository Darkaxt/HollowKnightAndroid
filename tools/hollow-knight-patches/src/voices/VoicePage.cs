#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DualSouls.Voices
{
    /// <summary>
    /// In-game Voices settings page (V2a / V2), reached from Mods > VOICES and
    /// Options > Audio > VOICES. Only exists while HollowKnightVoices.Active is true.
    /// Never modifies the game's master, sound or music volume.
    /// </summary>
    public sealed class VoicePage
    {
        static VoicePage _current;

        UIManager _ui;
        MenuScreen _modsScreen;
        MenuScreen _audioScreen;
        MenuScreen _voicesScreen;
        MenuScreen _returnScreen;
        Selectable _returnSelectable;

        GameObject _modsEntryRoot;
        Selectable _modsEntrySelectable;
        GameObject _audioEntryRoot;
        Selectable _audioEntrySelectable;

        Slider _volumeSlider;
        Text _volumeValueText;
        Selectable _backSelectable;
        readonly List<Selectable> _rows = new List<Selectable>();
        bool _isOpen;
        bool _suppressSlider;

        public static bool IsOpen { get { return _current != null && _current._isOpen; } }

        public static void Attach(UIManager ui, MenuScreen modsScreen)
        {
            if (!HollowKnightVoices.Active || ui == null) return;
            if (_current == null) _current = new VoicePage();
            _current.Bind(ui, modsScreen);
        }

        public static void Detach()
        {
            if (_current == null) return;
            _current.Teardown();
            _current = null;
        }

        public static string Command(string argument)
        {
            string verb = (argument ?? "").Trim().ToLowerInvariant();
            if (!HollowKnightVoices.Active) return "error voices are off";
            if (_current == null)
            {
                UIManager ui = UIManager.instance;
                if (ui != null) Attach(ui, null);
            }
            if (_current == null) return "error voice page unavailable";
            switch (verb)
            {
                case "open":
                    _current.Open(_current._audioScreen ?? _current._modsScreen, _current._audioEntrySelectable ?? _current._modsEntrySelectable);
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

        /// <summary>First-time note shown while voices are on until the Voices page has been opened once.</summary>
        public static void DrawFirstTimeNote()
        {
            if (!HollowKnightVoices.Active || HollowKnightVoices.PageOpened) return;
            const string text = "Voices enabled: open Options > Audio > VOICES or Mods > VOICES to adjust volume.";
            var style = new GUIStyle(GUI.skin.box);
            style.fontSize = Math.Max(16, Screen.height / 45);
            style.alignment = TextAnchor.MiddleCenter;
            style.wordWrap = true;
            float w = Math.Min(Screen.width * 0.72f, 760f);
            float h = style.fontSize * 2.4f;
            GUI.Box(new Rect((Screen.width - w) * 0.5f, 14f, w, h), text, style);
        }

        void Bind(UIManager ui, MenuScreen modsScreen)
        {
            _ui = ui;
            _modsScreen = modsScreen;
            _audioScreen = ui.audioMenuScreen;
            if (_voicesScreen == null && _audioScreen != null)
                BuildVoicesScreen(_audioScreen);
            if (_modsEntryRoot == null && _modsScreen != null)
                _modsEntryRoot = AddEntryButton(_modsScreen, "VOICES", out _modsEntrySelectable, () => Open(_modsScreen, _modsEntrySelectable));
            if (_audioEntryRoot == null && _audioScreen != null)
                _audioEntryRoot = AddEntryButton(_audioScreen, "VOICES", out _audioEntrySelectable, () => Open(_audioScreen, _audioEntrySelectable));
        }

        void BuildVoicesScreen(MenuScreen audioTemplate)
        {
            GameObject root = UnityEngine.Object.Instantiate(audioTemplate.gameObject, _ui.UICanvas.transform);
            root.name = "VoicesMenuScreen";
            root.SetActive(false);
            _voicesScreen = root.GetComponent<MenuScreen>();
            if (_voicesScreen == null) return;

            MenuButtonList oldList = root.GetComponent<MenuButtonList>();
            if (oldList != null) UnityEngine.Object.Destroy(oldList);

            SetFirstText(_voicesScreen.title != null ? _voicesScreen.title.gameObject : null, "VOICES");

            _rows.Clear();
            MenuAudioSlider[] sliders = root.GetComponentsInChildren<MenuAudioSlider>(true);
            for (int i = 0; i < sliders.Length; i++)
            {
                if (i == 0)
                {
                    SetupVolumeRow(sliders[i]);
                }
                else
                {
                    UnityEngine.Object.Destroy(sliders[i].gameObject);
                }
            }

            // Wire Back button
            MenuButton[] buttons = root.GetComponentsInChildren<MenuButton>(true);
            for (int i = 0; i < buttons.Length; i++)
            {
                MenuButton btn = buttons[i];
                if (btn == null) continue;
                Text label = btn.GetComponentInChildren<Text>(true);
                if (label != null && string.Equals(label.text.Trim(), "BACK", StringComparison.OrdinalIgnoreCase))
                {
                    btn.onClick = new Button.ButtonClickedEvent();
                    btn.onClick.AddListener(Close);
                    _backSelectable = btn;
                    break;
                }
            }

            WirePageNavigation();
        }

        void SetupVolumeRow(MenuAudioSlider template)
        {
            GameObject row = template.gameObject;
            row.name = "VoiceVolumeRow";
            Slider slider = template.slider != null ? template.slider : row.GetComponentInChildren<Slider>(true);
            Text valueText = template.textUI;
            // Remove MenuAudioSlider so this slider never touches game master/sound/music volume.
            UnityEngine.Object.Destroy(template);

            Text[] texts = row.GetComponentsInChildren<Text>(true);
            for (int i = 0; i < texts.Length; i++)
            {
                if (texts[i] != valueText)
                {
                    texts[i].text = "VOICE VOLUME";
                    break;
                }
            }

            _volumeSlider = slider;
            _volumeValueText = valueText;
            if (_volumeSlider != null)
            {
                _volumeSlider.minValue = VoiceSettings.MinVolume;
                _volumeSlider.maxValue = VoiceSettings.MaxVolume;
                _volumeSlider.wholeNumbers = true;
                _volumeSlider.onValueChanged = new Slider.SliderEvent();
                _volumeSlider.onValueChanged.AddListener(OnSliderChanged);
                _rows.Add(_volumeSlider);
            }
            SyncVolumeDisplay();
        }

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

        void WirePageNavigation()
        {
            var items = new List<Selectable>(_rows);
            if (_backSelectable != null) items.Add(_backSelectable);
            for (int i = 0; i < items.Count; i++)
            {
                Navigation nav = items[i].navigation;
                nav.mode = Navigation.Mode.Explicit;
                nav.selectOnUp = items[(i - 1 + items.Count) % items.Count];
                nav.selectOnDown = items[(i + 1) % items.Count];
                items[i].navigation = nav;
            }
        }

        GameObject AddEntryButton(MenuScreen screen, string label, out Selectable selectable, Action onClick)
        {
            selectable = null;
            MenuButton[] buttons = screen.GetComponentsInChildren<MenuButton>(true);
            MenuButton template = buttons != null && buttons.Length > 0 ? buttons[buttons.Length - 1] : null;
            if (template == null) return null;

            GameObject clone = UnityEngine.Object.Instantiate(template.gameObject, template.transform.parent);
            clone.name = "VoicesEntryButton";
            SetFirstText(clone, label);
            MenuButton btn = clone.GetComponent<MenuButton>();
            if (btn != null)
            {
                btn.onClick = new Button.ButtonClickedEvent();
                btn.onClick.AddListener(() => onClick());
                selectable = btn;
            }
            clone.SetActive(true);
            return clone;
        }

        void Open(MenuScreen returnScreen, Selectable returnSelectable)
        {
            if (_voicesScreen == null) return;
            _returnScreen = returnScreen;
            _returnSelectable = returnSelectable;
            HollowKnightVoices.MarkPageOpened();
            SyncVolumeDisplay();
            if (_returnScreen != null) _returnScreen.gameObject.SetActive(false);
            _voicesScreen.gameObject.SetActive(true);
            _isOpen = true;
            Selectable first = _rows.Count > 0 ? _rows[0] : _backSelectable;
            if (first != null && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(first.gameObject);
        }

        void Close()
        {
            if (!_isOpen) return;
            _isOpen = false;
            if (_voicesScreen != null) _voicesScreen.gameObject.SetActive(false);
            if (_returnScreen != null) _returnScreen.gameObject.SetActive(true);
            if (_returnSelectable != null && EventSystem.current != null)
                EventSystem.current.SetSelectedGameObject(_returnSelectable.gameObject);
        }

        void Teardown()
        {
            Close();
            if (_voicesScreen != null) UnityEngine.Object.Destroy(_voicesScreen.gameObject);
            if (_modsEntryRoot != null) UnityEngine.Object.Destroy(_modsEntryRoot);
            if (_audioEntryRoot != null) UnityEngine.Object.Destroy(_audioEntryRoot);
            _voicesScreen = null;
            _modsEntryRoot = null;
            _audioEntryRoot = null;
            _rows.Clear();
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
}
#endif
