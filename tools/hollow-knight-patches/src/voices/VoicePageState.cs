#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DualSouls.Voices
{
    /// <summary>What the Voices page lacks at build time (log) and what it draws (voice page state).</summary>
    public sealed partial class VoicePage
    {
        static void LogMissing(string part)
        {
            Debug.LogWarning("[HK voices] Voices page: the game's menu has no " + part);
        }

        // Read back from the components. Places are pixels from the top left, as in a screenshot,
        // and those of the last drawn frame: a page that was never open has none.
        string DescribeLines()
        {
            if (_voicesScreen == null) return "\nno page";
            var text = new StringBuilder();
            text.Append("\nscreen=").Append(Screen.width).Append('x').Append(Screen.height);
            if (_volumeSlider != null)
                AppendLine(text, "Volume", _volumeSlider, _volumeLabelText, _volumeValueText, null);
            foreach (OptionRow row in _optionRows)
            {
                if (row.Touch == null) continue;
                AppendLine(text, row.Option.ToString(), row.Touch.GetComponentInParent<Selectable>(true),
                    row.Label, row.Value, row.Touch);
            }
            if (_pageBackButton != null)
                AppendLine(text, "Back", _pageBackButton, _pageBackButton.GetComponentInChildren<Text>(true), null, null);
            text.Append("\nhelp ");
            AppendText(text, _helpText);
            return text.ToString();
        }

        void AppendLine(StringBuilder text, string name, Selectable selectable, Text label, Text value, Graphic touch)
        {
            GameObject selected = EventSystem.current != null ? EventSystem.current.currentSelectedGameObject : null;
            text.Append("\nline ").Append(name);
            if (selectable != null && selected == selectable.gameObject) text.Append(" selected");
            text.Append(" label=");
            AppendText(text, label);
            if (value != null)
            {
                text.Append(" value=");
                AppendText(text, value);
            }
            if (touch != null)
            {
                Rect area = touch.rectTransform.rect;
                text.Append(" touch=");
                AppendBox(text, touch.transform, area.min, area.max);
            }
        }

        void AppendText(StringBuilder text, Text component)
        {
            if (component == null)
            {
                text.Append("missing");
                return;
            }
            text.Append('"').Append((component.text ?? "").Trim()).Append("\"@");
            Vector2 min, max;
            if (DrawnBox(component, out min, out max)) AppendBox(text, component.transform, min, max);
            else text.Append("not-drawn");
        }

        // The letters themselves, not the box they were given: cut off text has a box, but no letters.
        static bool DrawnBox(Text component, out Vector2 min, out Vector2 max)
        {
            min = new Vector2(float.MaxValue, float.MaxValue);
            max = new Vector2(float.MinValue, float.MinValue);
            IList<UIVertex> vertices = component.cachedTextGenerator.verts;
            float scale = 1f / component.pixelsPerUnit;
            bool any = false;
            for (int i = 0; i + 3 < vertices.Count; i += 4)
            {
                Vector2 a = vertices[i].position;
                Vector2 b = vertices[i + 2].position;
                // Spaces and line ends.
                if (Mathf.Abs(a.x - b.x) < 0.01f || Mathf.Abs(a.y - b.y) < 0.01f) continue;
                min = Vector2.Min(min, Vector2.Min(a, b) * scale);
                max = Vector2.Max(max, Vector2.Max(a, b) * scale);
                any = true;
            }
            return any;
        }

        void AppendBox(StringBuilder text, Transform space, Vector2 min, Vector2 max)
        {
            Canvas canvas = _ui != null ? _ui.UICanvas : null;
            Camera camera = canvas != null && canvas.renderMode != RenderMode.ScreenSpaceOverlay ? canvas.worldCamera : null;
            Vector2 bottomLeft = RectTransformUtility.WorldToScreenPoint(camera, space.TransformPoint(min));
            Vector2 topRight = RectTransformUtility.WorldToScreenPoint(camera, space.TransformPoint(max));
            text.Append(Mathf.RoundToInt(bottomLeft.x)).Append(',')
                .Append(Mathf.RoundToInt(Screen.height - topRight.y)).Append('-')
                .Append(Mathf.RoundToInt(topRight.x)).Append(',')
                .Append(Mathf.RoundToInt(Screen.height - bottomLeft.y));
        }
    }
}
#endif
