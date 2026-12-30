using System;
using System.Collections.Generic;
using System.Globalization;

namespace DualSouls.Voices
{
    /// <summary>
    /// Lines the game does not have: their texts, their order and what is kept of them per save
    /// (V14, V15). Texts, order and chances come from Hallownest Vocalized's EasterEggs
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT). There is no translation.
    /// </summary>
    public static class VoiceStory
    {
        /// <summary>A sheet every language has. The key is not in it; LanguageGot puts our text in.</summary>
        public const string Sheet = "Elderbug";

        /// <summary>Null when the text is not one of ours.</summary>
        public static string Text(string key)
        {
            return VoiceGrub.Text(key) ?? VoiceLurker.Text(key);
        }

        internal static int Number(string value)
        {
            int number;
            return int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out number) && number > 0 ? number : 0;
        }

        internal static string Kept(int number) { return number.ToString(CultureInfo.InvariantCulture); }
    }

    /// <summary>Row 48: the grub in Abyss_19 and its nine thoughts, one for each hit with the Dream Nail.</summary>
    public static class VoiceGrub
    {
        public const string SceneName = "Abyss_19";
        public const string SaveKey = "grub.thoughts";
        public const string LastKey = KeyStart + "REPEAT_0";
        public const string FirstRecording = KeyStart + "0";
        public const string Achievement = "DisdainGrub";

        const string KeyStart = "GRUB_BOTTLE_DREAM_S_";

        static readonly string[] Thoughts =
        {
            " ...Home...",
            "Why does it stare at me so?",
            "Has it not come to release me? To save me from this cruel fate?",
            "Repetitively now its fist draws back, as if readying to shatter this invisible prison. But it only swipes the air.",
            "It wishes not to destroy my confines, but my pride.",
            "Does it really intend to mock and shame a helpless grub as I? What evil bug it must be, to knowingly prolong this torture, torn from my kin.",
            "From my... Grubfather.",
            "When the time is right and this bug least expects it...",
            "I will gladly return the favor.",
        };

        /// <summary>The key of the next thought, which counts as told from now on; LastKey after all of them.</summary>
        public static string Next(Func<string, string> get, Action<string, string> set)
        {
            int told = Told(get);
            if (told >= Thoughts.Length) return LastKey;
            set(SaveKey, VoiceStory.Kept(told + 1));
            return KeyStart + told;
        }

        public static int Told(Func<string, string> get) { return VoiceStory.Number(get(SaveKey)); }

        public static string Text(string key)
        {
            if (key == null || !key.StartsWith(KeyStart, StringComparison.Ordinal)) return null;
            if (key == LastKey) return "...";
            for (int i = 0; i < Thoughts.Length; i++)
                if (key == KeyStart + i) return Thoughts[i];
            return null;
        }

        /// <summary>The first recording is named without the number of its page, the others with it.</summary>
        public static string ConversationFor(string key)
        {
            return key == FirstRecording ? KeyStart.TrimEnd('_') : key;
        }
    }

    /// <summary>
    /// Row 50: what the Zotes of the Eternal Ordeal shout when they appear. The original asks for ZOTE_1 to
    /// ZOTE_3, which do not exist. The recordings made for it are of three kinds with three takes each.
    /// </summary>
    public static class VoiceOrdeal
    {
        public const string SceneName = "GG_Mighty_Zote";
        public const string FsmName = "Control";
        public const float Chance = 0.4f;

        const int Takes = 3;
        static readonly string[] Kinds = { "INSULT", "THREAT", "RENOWN" };

        static readonly Dictionary<string, string> States = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            { "Zote Boss", "Tumble Out" },
            { "Zote Crew Normal", "Tumble Out" },
            { "Zote Crew Fat", "Tumble Out" },
            { "Zote Crew Tall", "Tumble Out" },
            { "Zote Balloon", "Appear" },
            { "Zote Balloon Ordeal", "Appear" },
            { "Ordeal Zoteling", "Ball" },
            { "Zote Fluke", "Antic" },
            { "Zote Turret", "Antic" },
            // The original waits for its "Antic", a state it does not have.
            { "Zote Salubra", "Appear" },
            { "Zote Thwomp", "Antic Shake" },
        };

        /// <summary>The state in which it may shout, by its name without the number of a copy. Null for others.</summary>
        public static string StateFor(string name)
        {
            string state;
            return name != null && States.TryGetValue(name, out state) ? state : null;
        }

        /// <summary>The recording to play, or null. [roll] is from 0 to 1.</summary>
        public static string Shout(float roll, Func<int, int> randomBelow)
        {
            return roll > Chance ? null :
                "EO_ZOTE_" + Kinds[randomBelow(Kinds.Length)] + (randomBelow(Takes) + 1) + "_0";
        }
    }

    /// <summary>Row 51: Zote's precepts in the original's order, which leaves most explanations out.</summary>
    public static class VoicePreceptList
    {
        public const int Count = 57;

        public static List<string> From(int first)
        {
            var names = new List<string>();
            for (int number = Math.Max(1, first); number <= Count; number++)
            {
                if (number == 1)
                {
                    names.Add("PRECEPT_1_R_0");
                    continue;
                }
                names.Add("PRECEPT_" + number + "_0");
                if (number == 2 || number == 55 || number == Count) names.Add("PRECEPT_" + number + "_1");
            }
            return names;
        }

        /// <summary>He goes on from room to room, but not on the title screen.</summary>
        public static bool GoesOnIn(string sceneName)
        {
            return sceneName != "Menu_Title" && sceneName != "Quit_To_Menu";
        }
    }
}
