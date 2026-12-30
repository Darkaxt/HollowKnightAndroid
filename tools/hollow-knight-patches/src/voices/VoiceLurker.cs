using System;

namespace DualSouls.Voices
{
    /// <summary>
    /// Row 49: what Pale Lurker says, and who is in its room. Our file only knows whether it has got the
    /// flower; that it was beaten and that its key was taken are the game's own facts, so a save stays
    /// whole without us.
    ///
    /// Texts and order come from Hallownest Vocalized's PaleFlower
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public static class VoiceLurker
    {
        public const string SceneName = "GG_Lurker";
        public const string FlowerKey = "lurker.flower";
        public const string TalkKey = "lurker.talk";
        public const string Achievement = "KindnessPaleLurker";
        public const string FirstRecording = Beaten + "_0";

        public const string Beaten = "LURKER_DEFEAT";
        public const string Request = "LURKER_REQUEST";
        public const string NothingToGive = "LURKER_UNINTERESTED";
        public const string BrokenFlower = "LURKER_BROKENFLOWER";
        public const string Flower = "LURKER_FLOWER";
        public const string FlowerAgain = "LURKER_FLOWER_REPEAT";
        public const string DreamBefore = "LURKER_B4_0";
        public const string DreamWithFlower = "LURKER_FLOWER_DREAM";
        public const string DreamAtHome = "LURKER_IDLE_DREAM";

        const string Idle = "LURKER_IDLE_";
        const int IdleLines = 6, RepeatLines = 3;

        public static bool HasFlower(Func<string, string> get) { return get(FlowerKey) != null; }

        public static void GiveFlower(Action<string, string> set) { set(FlowerKey, "1"); }

        public static void Forget(Action<string, string> set)
        {
            set(FlowerKey, null);
            set(TalkKey, null);
        }

        /// <summary>Beaten once, by the game's own account; otherwise the fight comes first, flower or not.</summary>
        public static bool IsHome(bool hasFlower, bool beaten) { return hasFlower && beaten; }

        /// <summary>The body holds the Simple Key, so it stays until the game knows the key as taken.</summary>
        public static bool HidesBody(bool hasFlower, bool beaten, bool keyTaken)
        {
            return IsHome(hasFlower, beaten) && keyTaken;
        }

        /// <summary>What it says to a yes.</summary>
        public static string AnswerTo(bool hasXunFlower, bool broken)
        {
            return !hasXunFlower ? NothingToGive : broken ? BrokenFlower : Flower;
        }

        /// <summary>Six lines once, in order, over all visits; then three by turns, from the first on each visit.</summary>
        public static string NextIdle(Func<string, string> get, Action<string, string> set, ref int repeated)
        {
            int told = VoiceStory.Number(get(TalkKey));
            if (told < IdleLines)
            {
                set(TalkKey, VoiceStory.Kept(told + 1));
                return Idle + told;
            }
            string key = Idle + "REPEAT_" + repeated % RepeatLines;
            repeated = (repeated + 1) % RepeatLines;
            return key;
        }

        public static string Text(string key)
        {
            switch (key)
            {
                case Beaten:
                    return "...King!... Treasure!... Mine! Mine!...<page>Tired... Treasure! Shiny treasure...";
                case Request:
                    return "Give an item?";
                case NothingToGive:
                    return "Trinkets! ...Huaghhh, dull treasures...<page>Key! Mine! Begone, begone!";
                case BrokenFlower:
                    return "...Huagh?... Stem! Stripped. Sad flower...<page>Ooagh! Sad Treasure! To dirt!<page>" +
                        "King! Mine! Begone, begone!";
                case Flower:
                    return "Oooogh! Treasure! Pretty treasure! Shiny flower...<page>" +
                        "Pale thing! Frail? Careful! Careful, careful!<page>Delicate thing. Soft petals. Oooogh...";
                case FlowerAgain: return "Pale thing! Shiny treasure...";
                case DreamWithFlower: return "...Oooooh, aaaaah...";
                case DreamBefore: return "Key! Treasure! Begone, begone!";
                case DreamAtHome: return "Hehehehehee. Small thing, tiny thing!<page>But warm...";
                case Idle + "0":
                case Idle + "REPEAT_1":
                    return "Flower! Treasure!... Soft flower...";
                case Idle + "1":
                case Idle + "REPEAT_2":
                    return "Never, never wilt. Pale thing...";
                case Idle + "2": return "Grow? No! Mine, mine!";
                case Idle + "3": return "For me! For you? For... King?";
                case Idle + "4": return "No. For me. For me!";
                case Idle + "5": return "Frail... Soft... Pure...";
                case Idle + "REPEAT_0": return "Ooogh... Pale thing...";
                default: return null;
            }
        }
    }
}
