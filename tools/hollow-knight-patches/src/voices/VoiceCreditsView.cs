#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace DualSouls.Voices
{
    using Scene = UnityEngine.SceneManagement.Scene;

    enum VoiceCreditsWish { None, Leave, GamesCredits }

    /// <summary>
    /// What is seen of the credits, and what pad and finger do there: four cards, the names, and after an
    /// ending the page of thanks with its choice. The scene is the one of Hallownest Vocalized; its pictures
    /// and texts are found by their place in it.
    /// </summary>
    sealed class VoiceCreditsView
    {
        const int Order = 30000;
        const int ScrollAt = VoiceCreditsCards.Count, ThanksAt = ScrollAt + 1;
        const float ThanksFade = 2.5f;
        const float SkipSeconds = 3f;
        const float OtherAlpha = 0.45f, ChosenScale = 1.15f;
        // Around a choice, so that a finger finds it.
        const float TouchMargin = 60f;

        static readonly Dictionary<string, Font> Fonts = new Dictionary<string, Font>();

        readonly GameObject _canvas;
        readonly Transform _parts;
        readonly Graphic[][] _cards = new Graphic[VoiceCreditsCards.Count][];
        readonly VoiceCreditsScroll _scroll = new VoiceCreditsScroll();
        Graphic[] _thanks;
        Text _main, _own, _skip;
        int _part;
        float _seconds;
        float _skipUntil = -1f;
        bool _ownChosen;
        string _test;

        VoiceCreditsView(GameObject canvas, Transform parts)
        {
            _canvas = canvas;
            _parts = parts;
        }

        /// <summary>The game's fonts, before the scene brings its own of the same names.</summary>
        internal static void RememberFonts()
        {
            Fonts.Clear();
            foreach (Font font in Resources.FindObjectsOfTypeAll<Font>()) Fonts[font.name] = font;
        }

        /// <summary>Null when the scene is not the one we know.</summary>
        internal static VoiceCreditsView Find(Scene scene)
        {
            Canvas canvas = null;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                var found = root.GetComponent<Canvas>();
                if (found != null) canvas = found;
                // Its camera, its listener and its input would stand beside the game's.
                else root.SetActive(false);
            }
            if (canvas == null || canvas.transform.childCount < 2) return null;
            Transform parts = canvas.transform.GetChild(1);
            if (parts.childCount <= ThanksAt) return null;
            var view = new VoiceCreditsView(canvas.gameObject, parts);
            if (!view.Prepare()) return null;
            canvas.sortingOrder = Order;
            return view;
        }

        bool Prepare()
        {
            for (int i = 0; i < _parts.childCount; i++) _parts.GetChild(i).gameObject.SetActive(false);
            Transform thanks = _parts.GetChild(ThanksAt);
            _main = TextAt(thanks, "MainMenu");
            _own = TextAt(thanks, "OGCredits");
            if (_main == null || _own == null) return false;
            // They name keys of a keyboard.
            Hide(thanks, "MainMenuClick");
            Hide(thanks, "OGCreditsClick");

            foreach (Text text in _parts.GetComponentsInChildren<Text>(true)) text.font = GamesFont(text.font);
            for (int i = 0; i < _cards.Length; i++) _cards[i] = _parts.GetChild(i).GetComponentsInChildren<Graphic>(true);
            _thanks = thanks.GetComponentsInChildren<Graphic>(true);
            BuildSkip();
            return true;
        }

        static Text TextAt(Transform parent, string name)
        {
            Transform found = parent.Find(name);
            return found != null ? found.GetComponent<Text>() : null;
        }

        static void Hide(Transform parent, string name)
        {
            Transform found = parent.Find(name);
            if (found != null) found.gameObject.SetActive(false);
        }

        static Font GamesFont(Font font)
        {
            Font games;
            string name = font != null ? font.name : "";
            if (name != "TrajanPro-Regular" && name != "TrajanPro-Bold" && name != "NotoSerifCJKsc-Regular") name = "Perpetua";
            return Fonts.TryGetValue(name, out games) && games != null ? games : font;
        }

        void BuildSkip()
        {
            var holder = new GameObject("Skip", typeof(RectTransform));
            holder.layer = _canvas.layer;
            holder.transform.SetParent(_canvas.transform, false);
            var rect = (RectTransform)holder.transform;
            rect.anchorMin = rect.anchorMax = new Vector2(1f, 0f);
            rect.anchoredPosition = new Vector2(-170f, 80f);
            rect.sizeDelta = new Vector2(240f, 70f);
            _skip = holder.AddComponent<Text>();
            _skip.font = _main.font;
            _skip.fontSize = _main.fontSize;
            _skip.color = Color.white;
            _skip.alignment = TextAnchor.MiddleCenter;
            _skip.horizontalOverflow = HorizontalWrapMode.Overflow;
            _skip.verticalOverflow = VerticalWrapMode.Overflow;
            _skip.raycastTarget = false;
            _skip.text = "SKIP";
            holder.SetActive(false);
        }

        internal void Hide()
        {
            if (_canvas != null) _canvas.SetActive(false);
        }

        internal VoiceCreditsWish Step(float seconds, bool afterEnding)
        {
            _seconds += seconds;
            if (_part == ThanksAt) return StepThanks();
            if (WantsToSkip())
            {
                if (!afterEnding) return VoiceCreditsWish.Leave;
                ShowPart(ThanksAt);
                return VoiceCreditsWish.None;
            }
            if (_part < ScrollAt)
            {
                float alpha;
                int card = VoiceCreditsCards.At(_seconds, out alpha);
                if (card == VoiceCreditsCards.Count)
                {
                    ShowPart(ScrollAt);
                    return VoiceCreditsWish.None;
                }
                for (int i = 0; i < _cards.Length; i++) _parts.GetChild(i).gameObject.SetActive(i == card);
                SetAlpha(_cards[card], alpha);
                return VoiceCreditsWish.None;
            }
            if (!Scroll(seconds)) return VoiceCreditsWish.None;
            if (!afterEnding) return VoiceCreditsWish.Leave;
            ShowPart(ThanksAt);
            return VoiceCreditsWish.None;
        }

        void ShowPart(int part)
        {
            _part = part;
            _seconds = 0f;
            _skip.gameObject.SetActive(false);
            if (part == ThanksAt) SetAlpha(_thanks, 0f);
            for (int i = 0; i < _parts.childCount; i++) _parts.GetChild(i).gameObject.SetActive(i == part);
        }

        static void SetAlpha(Graphic[] graphics, float alpha)
        {
            foreach (Graphic graphic in graphics) SetAlpha(graphic, alpha);
        }

        static void SetAlpha(Graphic graphic, float alpha)
        {
            Color color = graphic.color;
            if (color.a == alpha) return;
            color.a = alpha;
            graphic.color = color;
        }

        /// <summary>True at the end of the names.</summary>
        bool Scroll(float seconds)
        {
            HeroActions actions = Actions();
            int held = actions == null ? 0 : actions.down.IsPressed ? 1 : actions.up.IsPressed ? -1 : 0;
            bool touching = Input.touchCount > 0;
            float drag = touching ? Input.GetTouch(0).deltaPosition.y : 0f;
            Transform names = _parts.GetChild(ScrollAt);
            Vector3 place = names.position;
            place.y += _scroll.Step(seconds, held, touching, drag, Input.mouseScrollDelta.y, Screen.height);
            names.position = place;
            return VoiceCreditsScroll.AtEnd(place.y, Screen.height);
        }

        static HeroActions Actions()
        {
            InputHandler input = InputHandler.Instance;
            return input != null ? input.inputActions : null;
        }

        // As in the game's own scenes: the first press asks, the second leaves. A finger has to find the word,
        // because it also moves the names.
        bool WantsToSkip()
        {
            if (_test == "skip")
            {
                _test = null;
                return true;
            }
            bool asked = Time.unscaledTime < _skipUntil;
            if (_skip.gameObject.activeSelf != asked) _skip.gameObject.SetActive(asked);
            HeroActions actions = Actions();
            bool pressed = actions != null && (actions.menuCancel.WasPressed || actions.pause.WasPressed);
            Vector2 at;
            bool tapped = Tapped(out at);
            if (asked && (pressed || tapped && IsOn(_skip, at))) return true;
            if (pressed || tapped) _skipUntil = Time.unscaledTime + SkipSeconds;
            return false;
        }

        VoiceCreditsWish StepThanks()
        {
            float alpha = Mathf.Clamp01(_seconds / ThanksFade);
            if (alpha < 1f)
            {
                SetAlpha(_thanks, alpha);
                ShowChoice(alpha);
                return VoiceCreditsWish.None;
            }
            SetAlpha(_thanks, 1f);
            string test = _test;
            _test = null;
            if (test == "main") return VoiceCreditsWish.Leave;
            if (test == "own") return VoiceCreditsWish.GamesCredits;

            Vector2 at;
            if (Tapped(out at))
            {
                if (IsOn(_main, at)) return VoiceCreditsWish.Leave;
                if (IsOn(_own, at)) return VoiceCreditsWish.GamesCredits;
            }
            HeroActions actions = Actions();
            if (actions != null)
            {
                if (actions.left.WasPressed) _ownChosen = false;
                else if (actions.right.WasPressed) _ownChosen = true;
                if (actions.menuSubmit.WasPressed) return _ownChosen ? VoiceCreditsWish.GamesCredits : VoiceCreditsWish.Leave;
            }
            ShowChoice(1f);
            return VoiceCreditsWish.None;
        }

        void ShowChoice(float alpha)
        {
            Text chosen = _ownChosen ? _own : _main, other = _ownChosen ? _main : _own;
            SetAlpha(chosen, alpha);
            SetAlpha(other, alpha * OtherAlpha);
            chosen.transform.localScale = new Vector3(ChosenScale, ChosenScale, 1f);
            other.transform.localScale = Vector3.one;
        }

        static bool Tapped(out Vector2 at)
        {
            for (int i = 0; i < Input.touchCount; i++)
            {
                Touch touch = Input.GetTouch(i);
                if (touch.phase != TouchPhase.Began) continue;
                at = touch.position;
                return true;
            }
            at = Vector2.zero;
            return false;
        }

        static bool IsOn(Text text, Vector2 at)
        {
            RectTransform rect = text.rectTransform;
            Vector2 local;
            // No camera: the canvas lies on the screen itself.
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rect, at, null, out local)) return false;
            Rect area = rect.rect;
            area.xMin -= TouchMargin;
            area.xMax += TouchMargin;
            area.yMin -= TouchMargin;
            area.yMax += TouchMargin;
            return area.Contains(local);
        }

        /// <summary>For the test commands: "skip" now, "main" or "own" as soon as the choice can be made.</summary>
        internal void Test(string wish) { _test = wish; }

        internal string Describe()
        {
            string part = _part < ScrollAt ? "card " + (_seconds > 0f ? _seconds.ToString("0") + "s" : "0s")
                : _part == ScrollAt ? "names y=" + _parts.GetChild(ScrollAt).position.y.ToString("0") : "thanks chosen=" + (_ownChosen ? "own" : "main");
            return part + " skip=" + _skip.gameObject.activeSelf;
        }
    }
}
#endif
