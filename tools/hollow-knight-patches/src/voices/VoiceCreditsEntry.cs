#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DualSouls.Voices
{
    /// <summary>The credits' own line in the Extras menu, below the game's credits (V17, row 56).</summary>
    static class VoiceCreditsEntry
    {
        const string Label = "Hallownest Vocalized Credits";

        static UIManager _tried;
        static GameObject _row;
        static Selectable _games, _ours;

        /// <summary>Called on every frame of the title.</summary>
        internal static void Tick()
        {
            UIManager ui = GameManager.UnsafeInstance != null ? GameManager.UnsafeInstance.ui : null;
            if (ui == null || ui.extrasMenuScreen == null) return;
            if (!ReferenceEquals(ui, _tried))
            {
                Remove();
                _tried = ui;
                if (HollowKnightVoiceExtras.CreditsScene.Installed) Build(ui);
            }
            if (_row != null && _row.activeInHierarchy) KeepNavigation();
        }

        static void Build(UIManager ui)
        {
            Transform games = ui.extrasMenuScreen.transform.Find("Content/Credits");
            Transform button = games != null ? games.Find("CreditsButton") : null;
            _games = button != null ? button.GetComponent<Selectable>() : null;
            if (_games == null)
            {
                Debug.LogWarning("[HK voices] no Credits line in the Extras menu to put ours below");
                return;
            }
            _row = Object.Instantiate(games.gameObject, games.parent, false);
            _row.name = "HallownestVocalizedCredits";
            _row.transform.SetSiblingIndex(games.GetSiblingIndex() + 1);

            foreach (EventTrigger trigger in _row.GetComponentsInChildren<EventTrigger>(true)) Object.DestroyImmediate(trigger);
            foreach (AutoLocalizeTextUI text in _row.GetComponentsInChildren<AutoLocalizeTextUI>(true)) Object.DestroyImmediate(text);
            var ours = _row.GetComponentInChildren<MenuButton>(true);
            var label = _row.GetComponentInChildren<Text>(true);
            if (ours == null || label == null)
            {
                Object.Destroy(_row);
                _row = null;
                return;
            }
            label.text = Label;
            ours.cancelAction = GlobalEnums.CancelAction.DoNothing;
            _ours = ours;
            var driver = ours.gameObject.AddComponent<VoiceCreditsEntryDriver>();
            driver.Button = ours;
            driver.Games = _games.gameObject;
        }

        // The menu's own list sets it anew whenever it opens.
        static void KeepNavigation()
        {
            Selectable below = _games.navigation.selectOnDown;
            if (ReferenceEquals(below, _ours)) return;
            Navigate(_games, _games.navigation.selectOnUp, _ours);
            Navigate(_ours, _games, below);
            if (below != null) Navigate(below, _ours, below.navigation.selectOnDown);
        }

        static void Navigate(Selectable one, Selectable up, Selectable down)
        {
            Navigation navigation = one.navigation;
            navigation.mode = Navigation.Mode.Explicit;
            navigation.selectOnUp = up;
            navigation.selectOnDown = down;
            one.navigation = navigation;
        }

        internal static void Remove()
        {
            if (_row != null)
            {
                Selectable below = _ours.navigation.selectOnDown;
                if (_games != null && ReferenceEquals(_games.navigation.selectOnDown, _ours))
                {
                    Navigate(_games, _games.navigation.selectOnUp, below);
                    if (below != null) Navigate(below, _games, below.navigation.selectOnDown);
                }
                Object.Destroy(_row);
            }
            _row = null;
            _games = _ours = null;
            _tried = null;
        }

        internal static string Describe()
        {
            return "extras entry: " + (_row == null ? "none" : _row.activeInHierarchy ? "shown" : "ready");
        }
    }

    /// <summary>Pad and touch on that line. Back does what it does on the game's own line.</summary>
    sealed class VoiceCreditsEntryDriver : MonoBehaviour, ISubmitHandler, IPointerClickHandler, ICancelHandler
    {
        internal MenuButton Button;
        internal GameObject Games;

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            if (Button != null && Button.interactable) VoiceCredits.OpenFromExtras();
        }

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            ((ISubmitHandler)this).OnSubmit(eventData);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Button == null || !Button.interactable || Games == null) return;
            Button.ForceDeselect();
            ExecuteEvents.Execute(Games, eventData, ExecuteEvents.cancelHandler);
        }
    }
}
#endif
