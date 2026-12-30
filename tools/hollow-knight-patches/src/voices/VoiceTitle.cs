#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// The title picture and the small sign beside the company's name (V17, rows 54 and 55), after Hallownest
    /// Vocalized's audio loader (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized-AudioLoader, MIT).
    /// </summary>
    static class VoiceTitle
    {
        const string Normal = "Title", Alternative = "Title_alt", Icon = "icon";
        // As many as the game's own title and sign have.
        const float PixelsPerUnit = 64f;
        static readonly Vector3 IconOffset = new Vector3(3.2f, -0.111f, 0f);
        const float IconScale = 233f;

        static MenuStyleTitle _title;
        static Sprite _games;
        static bool _alternative;
        static SpriteRenderer _icon;
        static UIManager _iconTried;

        /// <summary>The game has just put its own picture there, for the style and the language.</summary>
        internal static void Show(MenuStyleTitle title)
        {
            if (title.Title == null) return;
            if (!ReferenceEquals(_title, title))
            {
                _title = title;
                _alternative = VoiceExtraChoices.ShowsAlternativeTitle(HollowKnightVoices.PageOpened,
                    Random.Range(0, VoiceExtraChoices.AlternativeTitleOdds));
            }
            _games = title.Title.sprite;
            ShowOurs();
        }

        static void ShowOurs()
        {
            Sprite ours = _alternative ? HollowKnightVoiceExtras.Picture(Alternative, PixelsPerUnit) : null;
            if (ours == null) ours = HollowKnightVoiceExtras.Picture(Normal, PixelsPerUnit);
            if (ours != null) _title.Title.sprite = ours;
        }

        /// <summary>Called on every frame of the title.</summary>
        internal static void Tick()
        {
            if (_icon != null)
            {
                // The menu outlives the title, the picture does not.
                if (_icon.sprite == null) _icon.sprite = HollowKnightVoiceExtras.Picture(Icon, PixelsPerUnit);
                return;
            }
            UIManager ui = GameManager.UnsafeInstance != null ? GameManager.UnsafeInstance.ui : null;
            if (ui == null || ReferenceEquals(ui, _iconTried) || ui.UICanvas == null) return;
            _iconTried = ui;
            Transform logo = ui.UICanvas.transform.Find("MainMenuScreen/TeamCherryLogo/Hidden_Dreams_Logo");
            Sprite picture = HollowKnightVoiceExtras.Picture(Icon, PixelsPerUnit);
            if (logo == null || picture == null) return;
            GameObject copy = Object.Instantiate(logo.gameObject, logo.parent, true);
            copy.name = "HallownestVocalizedLogo";
            copy.transform.position = logo.position + IconOffset;
            copy.transform.localScale = new Vector3(IconScale, IconScale, copy.transform.localScale.z);
            _icon = copy.GetComponent<SpriteRenderer>();
            if (_icon != null) _icon.sprite = picture;
            copy.SetActive(true);
        }

        /// <summary>The title is gone, and with it the need for its pictures.</summary>
        internal static void Left()
        {
            if (_title == null && _games == null && _icon == null) return;
            _title = null;
            _games = null;
            HollowKnightVoiceExtras.ForgetPicture(Normal);
            HollowKnightVoiceExtras.ForgetPicture(Alternative);
            HollowKnightVoiceExtras.ForgetPicture(Icon);
        }

        internal static void Remove()
        {
            if (_title != null && _title.Title != null && _games != null) _title.Title.sprite = _games;
            if (_icon != null) Object.Destroy(_icon.gameObject);
            _icon = null;
            _iconTried = null;
            Left();
        }

        internal static string Command(string verb)
        {
            if (verb == "") return Describe();
            if (_title == null || _title.Title == null) return "error the title is not on the screen";
            switch (verb)
            {
                case "normal": _alternative = false; break;
                case "alt": _alternative = true; break;
                case "roll":
                    _alternative = VoiceExtraChoices.ShowsAlternativeTitle(HollowKnightVoices.PageOpened,
                        Random.Range(0, VoiceExtraChoices.AlternativeTitleOdds));
                    break;
                default: return "error voice extras title [normal|alt|roll]";
            }
            ShowOurs();
            return Describe();
        }

        internal static string Describe()
        {
            Sprite shown = _title != null && _title.Title != null ? _title.Title.sprite : null;
            return "title: picture=" + (shown != null ? shown.name : "none") + " icon=" + (_icon != null);
        }
    }
}
#endif
