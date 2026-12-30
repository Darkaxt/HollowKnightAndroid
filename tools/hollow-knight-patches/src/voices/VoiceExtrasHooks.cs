#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// What the weaver calls from the game for the achievements and the menu extras. Every group is
    /// optional and woven on its own (Builtin.VoicesExtras.cs). With the voices off each one answers what
    /// the game would have done, and none ever throws into the game.
    /// </summary>
    public static class VoiceExtrasHooks
    {
        static bool _failed;

        // ── achievements ───────────────────────────────────────────────────

        /// <summary>The list the menu shows. The game's own list, which it awards from, is never changed.</summary>
        public static IReadOnlyList<Achievement> WithAchievements(IReadOnlyList<Achievement> games)
        {
            if (!HollowKnightVoices.Active || games == null) return games;
            try { return VoiceAchievements.With(games); }
            catch (Exception e) { Failed(e); return games; }
        }

        public static bool IsAwarded(GameManager game, string key)
        {
            if (HollowKnightVoices.Active && VoiceAchievementBook.ByKey(key) != null) return VoiceAchievements.Has(key);
            return game.IsAchievementAwarded(key);
        }

        public static string AchievementText(string key, string sheet)
        {
            string ours = HollowKnightVoices.Active ? VoiceAchievementBook.TextOf(key) : null;
            return ours ?? TeamCherry.Localization.Language.Get(key, sheet);
        }

        public static void BeforeDreamImpact(MonoBehaviour enemy)
        {
            if (!HollowKnightVoices.Active || enemy == null) return;
            try
            {
                // Copies have a number after the name.
                if (enemy.gameObject.name.StartsWith("Lazy Flyer Enemy", StringComparison.Ordinal))
                    VoiceAchievements.Award(VoiceAchievementBook.Aluba);
            }
            catch (Exception e) { Failed(e); }
        }

        // ── menu style and title ───────────────────────────────────────────

        public static void BeforeLoadStyle()
        {
            if (!HollowKnightVoices.Active) return;
            try { VoiceMenuStyle.Loading(); }
            catch (Exception e) { Failed(e); }
        }

        public static void AfterLoadStyle(MenuStyles styles)
        {
            if (!HollowKnightVoices.Active || styles == null) return;
            try { VoiceMenuStyle.Loaded(styles); }
            catch (Exception e) { Failed(e); }
        }

        /// <summary>Whether the game writes this style into its settings.</summary>
        public static bool BeforeSetStyle(MenuStyles styles, int index, bool save)
        {
            if (!save) return false;
            try { return VoiceMenuStyle.GameMaySave(styles, index); }
            catch (Exception e) { Failed(e); return true; }
        }

        public static string StyleText(string key, string sheet)
        {
            return key == VoiceMenuStyle.DisplayName ? key : TeamCherry.Localization.Language.Get(key, sheet);
        }

        public static void AfterSetTitle(MenuStyleTitle title)
        {
            if (!HollowKnightVoices.Active || title == null) return;
            try { VoiceTitle.Show(title); }
            catch (Exception e) { Failed(e); }
        }

        internal static void Failed(Exception e)
        {
            if (_failed) return;
            _failed = true;
            Debug.LogError("[HK voices] extras: " + e);
        }
    }
}
#endif
