#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using GlobalEnums;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Shows the achievements of the voices in the game's list and with its popup (V16, row 52).
    ///
    /// They stay out of the game's own award: that is what the port reports to Steam. What was heard and
    /// awarded is in VoiceAchievementBook.
    /// </summary>
    static class VoiceAchievements
    {
        // The size the pictures have in Hallownest Vocalized.
        const float PixelsPerUnit = 66f;
        const BindingFlags Private = BindingFlags.Instance | BindingFlags.NonPublic;

        static readonly MethodInfo NextPopup = typeof(AchievementPopupHandler).GetMethod("GetPooledPopup", Private, null, Type.EmptyTypes, null);
        static readonly MethodInfo PopupsOver = typeof(AchievementPopupHandler).GetMethod("DisableAll", Private, null, new[] { typeof(AchievementPopup) }, null);
        static readonly FieldInfo LastPopup = typeof(AchievementPopupHandler).GetField("lastPopup", Private);

        static readonly List<VoiceAchievement> Announced = new List<VoiceAchievement>();
        static VoiceAchievementBook _book;
        static Sprite _nothing;

        static VoiceAchievementBook Book
        {
            get
            {
                if (_book == null)
                    _book = new VoiceAchievementBook(Path.Combine(Application.persistentDataPath, "voices", VoiceAchievementBook.FileName));
                return _book;
            }
        }

        internal static bool Has(string key) { return Book.Has(key); }

        /// <summary>By the name it has in Hallownest Vocalized. Only while the voices are on, and only once.</summary>
        internal static void Award(string originalName)
        {
            if (!HollowKnightVoices.Active) return;
            try
            {
                if (Book.Award(originalName)) Announce(VoiceAchievementBook.Find(originalName));
            }
            catch (Exception e) { VoiceExtrasHooks.Failed(e); }
        }

        /// <summary>The recording has just started to play.</summary>
        internal static void LineHeard(string recording)
        {
            try
            {
                foreach (VoiceAchievement one in Book.LineHeard(recording)) Announce(one);
            }
            catch (Exception e) { VoiceExtrasHooks.Failed(e); }
        }

        internal static IReadOnlyList<Achievement> With(IReadOnlyList<Achievement> games)
        {
            var all = new List<Achievement>(games);
            foreach (VoiceAchievement one in VoiceAchievementBook.All)
            {
                Sprite picture = PictureOf(one);
                all.Add(new Achievement
                {
                    key = one.Key,
                    type = one.Hidden ? AchievementType.Hidden : AchievementType.Normal,
                    earnedIcon = picture,
                    unearnedIcon = picture,
                    localizedTitle = one.Title,
                    localizedText = one.Text,
                });
            }
            return all;
        }

        // An image without a sprite is a white box.
        static Sprite PictureOf(VoiceAchievement one)
        {
            Sprite picture = HollowKnightVoiceExtras.Picture(one.Picture, PixelsPerUnit);
            if (picture != null) return picture;
            if (_nothing == null)
            {
                var clear = new Texture2D(1, 1, TextureFormat.RGBA32, false);
                clear.SetPixel(0, 0, Color.clear);
                clear.Apply();
                clear.hideFlags = HideFlags.HideAndDontSave;
                _nothing = Sprite.Create(clear, new Rect(0f, 0f, 1f, 1f), new Vector2(0.5f, 0.5f));
                _nothing.hideFlags = HideFlags.HideAndDontSave;
            }
            return _nothing;
        }

        static void Announce(VoiceAchievement one)
        {
            Debug.Log("[HK voices] achievement " + one.Key);
            Announced.Add(one);
            ShowAnnounced();
        }

        /// <summary>Also called every frame: the game may not have its popup yet.</summary>
        internal static void ShowAnnounced()
        {
            if (Announced.Count == 0) return;
            GameManager game = GameManager.UnsafeInstance;
            if (game == null || game.gameSettings == null) return;
            if (game.gameSettings.showNativeAchievementPopups != 1 || NextPopup == null)
            {
                Announced.Clear();
                return;
            }
            AchievementPopupHandler handler = AchievementPopupHandler.Instance;
            if (handler == null) return;
            VoiceAchievement[] waiting = Announced.ToArray();
            Announced.Clear();
            foreach (VoiceAchievement one in waiting)
            {
                var popup = NextPopup.Invoke(handler, null) as AchievementPopup;
                if (popup == null) return;
                popup.Setup(PictureOf(one), one.Title, one.Text);
                // As the game does it: the last popup clears all of them away. Without this each one goes by itself.
                if (LastPopup == null || PopupsOver == null) continue;
                LastPopup.SetValue(handler, popup);
                popup.OnFinish += (AchievementPopup.SelfEvent)Delegate.CreateDelegate(typeof(AchievementPopup.SelfEvent), handler, PopupsOver);
            }
        }

        /// <summary>voice extras achievements [award NAME | hear RECORDING | reset]</summary>
        internal static string Command(string verb, string argument)
        {
            switch (verb)
            {
                case "": return Book.Describe();
                case "award":
                    if (VoiceAchievementBook.Find(argument) == null) return "error no achievement " + argument;
                    if (!HollowKnightVoices.Active) return "error voices are off";
                    bool before = Has(VoiceAchievementBook.Find(argument).Key);
                    Award(argument);
                    return before ? "ok had it already" : "ok awarded";
                case "hear":
                    if (!HollowKnightVoices.Active) return "error voices are off";
                    LineHeard(argument);
                    return Book.Describe();
                case "reset":
                    Book.Reset();
                    return Book.Describe();
                default: return "error voice extras achievements [award <name>|hear <recording>|reset]";
            }
        }
    }
}
#endif
