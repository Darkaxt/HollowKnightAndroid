#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DualSouls.Voices
{
    /// <summary>
    /// The lines of the Voices page below the volume bar, and the help text under them.
    /// Each line is a copy of the bar's row that keeps its label, its number and its cursors.
    /// </summary>
    public sealed partial class VoicePage
    {
        const float OptionRowWidth = 960f;
        const float HelpWidth = 1200f;
        const float LockedAlpha = 0.45f;

        sealed class OptionRow
        {
            public VoiceOption Option;
            public Text Label;
            public Text Value;
            public Color LabelColor;
            public Color ValueColor;
        }

        readonly List<OptionRow> _optionRows = new List<OptionRow>();
        Text _helpText;
        VoiceOption? _helpOption;

        // The copies have to be made before the bar's row gets listeners and drivers of its own.
        List<GameObject> CloneOptionRows(GameObject sliderRow)
        {
            var rows = new List<GameObject>();
            for (int i = 0; i < VoiceOptions.All.Length; i++)
                rows.Add(CloneOwned(sliderRow, sliderRow.transform.parent, inactive: true));
            return rows;
        }

        void BuildOptions(List<GameObject> rows)
        {
            for (int i = 0; i < rows.Count; i++) ConfigureOptionRow(rows[i], VoiceOptions.All[i], i);
            if (_optionRows.Count > 0) BuildHelp(rows[0].transform.parent, _optionRows[0].Label);
            RefreshOptions();
        }

        void ConfigureOptionRow(GameObject row, VoiceOption option, int index)
        {
            row.name = "VoiceOption_" + option;
            MenuAudioSlider audioSlider = row.GetComponentInChildren<MenuAudioSlider>(true);
            Slider slider = audioSlider != null && SliderField != null ? SliderField.GetValue(audioSlider) as Slider : null;
            Text value = audioSlider != null && TextUiField != null ? TextUiField.GetValue(audioSlider) as Text : null;
            Transform labelTransform = slider != null ? slider.transform.Find("Label") : null;
            Text label = labelTransform != null ? labelTransform.GetComponent<Text>() : null;
            RectTransform rect = row.transform as RectTransform;
            if (value == null || label == null || rect == null)
            {
                // It stays hidden; the page still has its volume.
                Debug.LogWarning("[HK voices] the page has no line for " + option);
                return;
            }
            rect.anchoredPosition = new Vector2(rect.anchoredPosition.x, VoiceOptions.RowY(index));

            Animator leftCursor, rightCursor;
            FindSliderCursors(slider.transform, out leftCursor, out rightCursor);
            KeepLabelAndValue(slider, audioSlider, label.transform, value.transform);
            DisableForeignDrivers(row);

            label.text = VoiceOptions.Label(option);
            label.horizontalOverflow = HorizontalWrapMode.Overflow;
            label.raycastTarget = false;
            // A word needs more room than the number: it grows to the left from where the number ended.
            value.font = label.font;
            value.fontSize = label.fontSize;
            value.alignment = TextAnchor.MiddleRight;
            value.horizontalOverflow = HorizontalWrapMode.Overflow;
            value.raycastTarget = false;

            Image hit = AddHitArea(row.transform);
            Selectable selectable = row.AddComponent<Selectable>();
            selectable.transition = Selectable.Transition.None;
            selectable.targetGraphic = hit;
            var driver = row.AddComponent<VoicePageOptionDriver>();
            driver.Owner = this;
            driver.Option = option;
            driver.LeftCursor = leftCursor;
            driver.RightCursor = rightCursor;
            driver.Generation = _generation;

            _optionRows.Add(new OptionRow
            {
                Option = option, Label = label, Value = value, LabelColor = label.color, ValueColor = value.color,
            });
            _rows.Add(selectable);
            row.SetActive(true);
        }

        static void KeepLabelAndValue(Slider slider, MenuAudioSlider audioSlider, Transform label, Transform value)
        {
            Transform bar = slider.transform;
            DestroyImmediate(audioSlider);
            var rightStick = bar.GetComponent<SliderRightStickInput>();
            if (rightStick != null) DestroyImmediate(rightStick);
            DestroyImmediate(slider);
            var background = bar.GetComponent<Graphic>();
            if (background != null) background.enabled = false;
            for (int i = 0; i < bar.childCount; i++)
            {
                Transform child = bar.GetChild(i);
                bool keep = label.IsChildOf(child) || value.IsChildOf(child) || child.name == "CursorHotspot";
                if (!keep) child.gameObject.SetActive(false);
            }
        }

        static Image AddHitArea(Transform row)
        {
            var area = new GameObject("Hit", typeof(RectTransform));
            area.layer = row.gameObject.layer;
            var rect = (RectTransform)area.transform;
            rect.SetParent(row, false);
            rect.SetAsFirstSibling();
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = Vector2.zero;
            rect.sizeDelta = new Vector2(OptionRowWidth, VoiceOptions.RowStep);
            var image = area.AddComponent<Image>();
            image.color = Color.clear;
            return image;
        }

        void BuildHelp(Transform content, Text style)
        {
            var holder = new GameObject("VoicesHelp", typeof(RectTransform));
            holder.layer = content.gameObject.layer;
            var rect = (RectTransform)holder.transform;
            rect.SetParent(content, false);
            rect.anchorMin = rect.anchorMax = new Vector2(0f, 1f);
            rect.anchoredPosition = new Vector2(960f, VoiceOptions.HelpY);
            rect.sizeDelta = new Vector2(HelpWidth, VoiceOptions.HelpHeight);

            _helpText = holder.AddComponent<Text>();
            _helpText.font = style.font;
            _helpText.color = style.color;
            _helpText.alignment = TextAnchor.MiddleCenter;
            _helpText.raycastTarget = false;
            // Two lines at most; a font that is wider than expected gets smaller instead of cut.
            _helpText.resizeTextForBestFit = true;
            _helpText.resizeTextMinSize = 16;
            _helpText.resizeTextMaxSize = 25;
        }

        void RefreshOptions()
        {
            VoiceSettings settings = HollowKnightVoices.Settings;
            bool dampenAllowed = HollowKnightVoices.DampenAllowed;
            foreach (OptionRow row in _optionRows)
            {
                if (row.Label == null || row.Value == null) continue;
                row.Value.text = VoiceOptions.Value(row.Option, settings, dampenAllowed);
                float alpha = VoiceOptions.Locked(row.Option, settings, dampenAllowed) ? LockedAlpha : 1f;
                row.Label.color = Faded(row.LabelColor, alpha);
                row.Value.color = Faded(row.ValueColor, alpha);
            }
            if (_helpOption.HasValue) ShowHelp(_helpOption);
        }

        static Color Faded(Color color, float alpha)
        {
            color.a *= alpha;
            return color;
        }

        internal void ShowHelp(VoiceOption? option)
        {
            _helpOption = option;
            if (!option.HasValue) ShowHelpText("");
            else ShowHelpText(VoiceOptions.Help(option.Value, HollowKnightVoices.Settings, HollowKnightVoices.DampenAllowed));
        }

        internal void ShowVolumeHelp()
        {
            _helpOption = null;
            ShowHelpText(VoiceOptions.VolumeHelp);
        }

        void ShowHelpText(string text)
        {
            if (_helpText != null) _helpText.text = text;
        }

        internal void ChangeOption(VoiceOption option, int step)
        {
            HollowKnightVoices.ChangeOption(option, step);
            RefreshOptions();
        }

        void ForgetOptions()
        {
            _optionRows.Clear();
            _helpText = null;
            _helpOption = null;
        }
    }

    /// <summary>Left, right, submit and a tap change the setting; Selectable does the rest.</summary>
    sealed class VoicePageOptionDriver : MonoBehaviour, ISelectHandler, IDeselectHandler,
        IMoveHandler, ISubmitHandler, IPointerClickHandler, ICancelHandler
    {
        internal VoicePage Owner;
        internal VoiceOption Option;
        internal Animator LeftCursor;
        internal Animator RightCursor;
        internal int Generation;

        bool Usable { get { return Owner != null && Owner.DriverIsCurrent(Generation); } }

        void ISelectHandler.OnSelect(BaseEventData eventData)
        {
            ShowCursors(true);
            if (Owner != null) Owner.ShowHelp(Option);
        }

        void IDeselectHandler.OnDeselect(BaseEventData eventData) { ShowCursors(false); }

        void IMoveHandler.OnMove(AxisEventData eventData)
        {
            if (!Usable) return;
            if (eventData.moveDir == MoveDirection.Left) Owner.ChangeOption(Option, -1);
            else if (eventData.moveDir == MoveDirection.Right) Owner.ChangeOption(Option, 1);
        }

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            if (Usable) Owner.ChangeOption(Option, 1);
        }

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            if (Usable) Owner.ChangeOption(Option, 1);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (!Usable) return;
            if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            Owner.Close();
            eventData.Use();
        }

        void ShowCursors(bool show)
        {
            VoicePageRowDriver.TriggerCursor(LeftCursor, show);
            VoicePageRowDriver.TriggerCursor(RightCursor, show);
        }
    }
}
#endif
