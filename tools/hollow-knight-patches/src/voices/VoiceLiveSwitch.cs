#if UNITY_ANDROID && !UNITY_EDITOR
using System.Reflection;
using PolyAndCode.UI;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// "voice on" and "voice off" at a title that already stands (#259). The hooks work while the game makes
    /// its title, so the game is asked to do those steps once more. In play there is nothing to do.
    /// </summary>
    static class VoiceLiveSwitch
    {
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static readonly FieldInfo View = typeof(MenuAchievementsList).GetField("scrollRect", Private);
        static readonly FieldInfo Pool = typeof(RecyclableScrollRect).GetField("_recyclingSystem", Private);
        static readonly FieldInfo Scrolled = typeof(RecyclableScrollRect).GetField("previousScrollAmount", Private);

        internal static bool TitleStands(string scene)
        {
            return VoiceExtraChoices.FollowsTitle(scene, MenuStyles.Instance != null);
        }

        /// <summary>The voices came on. Style and title come through their hooks, or not at all without them.</summary>
        internal static void CameOn()
        {
            VoiceMenuStyle.OfferAgain();
            MenuStyles styles = MenuStyles.Instance;
            if (styles != null)
            {
                styles.LoadStyle(false, false);
                styles.UpdateTitle();
            }
            RefreshRows();
        }

        /// <summary>
        /// The menu's rows from the game's own list, with or without ours. The rows in place are used again
        /// for another place in the list and would point past the end of a shorter one, so they are made anew.
        /// </summary>
        internal static void RefreshRows()
        {
            UIManager ui = GameManager.UnsafeInstance != null ? GameManager.UnsafeInstance.ui : null;
            MenuAchievementsList list = ui != null ? ui.menuAchievementsList : null;
            if (list == null || View == null || Pool == null || Scrolled == null) return;
            // Otherwise the game fills it when it has them.
            if (Platform.Current == null || !Platform.Current.AreAchievementsFetched) return;
            var view = View.GetValue(list) as RecyclableScrollRect;
            if (view == null || view.content == null || view.PrototypeCell == null) return;

            foreach (MenuAchievement row in view.content.GetComponentsInChildren<MenuAchievement>(true))
            {
                if (row.transform.IsChildOf(view.PrototypeCell)) continue;
                row.gameObject.SetActive(false);
                Object.Destroy(row.gameObject);
            }
            Pool.SetValue(view, null);
            Scrolled.SetValue(view, 0f);
            list.PreInit();
            if (!list.isActiveAndEnabled) return;
            // The page is open: it loads its rows when it is enabled.
            list.enabled = false;
            list.enabled = true;
        }
    }
}
#endif
