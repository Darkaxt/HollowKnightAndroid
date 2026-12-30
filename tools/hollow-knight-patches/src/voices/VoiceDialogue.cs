using System;
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>
    /// Pure dialogue logic: page mapping, special conversation keys (V4),
    /// two-part conversation hide rule (V3 row 2), and English text patches (V8).
    ///
    /// Keys, grub rooms and text patches come from Hallownest Vocalized
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public static class VoiceDialogue
    {
        public const string JinnOfferKey = "JINN_OFFER";
        public const string JinnOfferRecording = "JINN_OFFER_TALK_0";
        public const string SheoDreamKey = "SHEO_DREAM";
        public const string SheoDreamPaleCourtRecording = "SHEO_DREAM_PC_0";
        public const float JinnOfferTrim = 0.6f;

        static readonly int[] CollectorGrubVoices = { 28, 30, 31 };

        static readonly HashSet<string> DreamWarriorInspects = new HashSet<string>(StringComparer.Ordinal)
        {
            "ALADAR_INSPECT",
            "GALIEN_INSPECT",
            "HU_INSPECT",
            "MARKOTH_INSPECT",
            "MUMCAT_INSPECT",
            "NOEYES_INSPECT",
            "XERO_INSPECT",
        };

        static readonly Dictionary<string, int> GrubRooms = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "Crossroads_05", 1 },
            { "Crossroads_48", 2 },
            { "Crossroads_03", 3 },
            { "Crossroads_31", 4 },
            { "Crossroads_35", 5 },
            { "Fungus1_06", 6 },
            { "Fungus1_07", 7 },
            { "Fungus1_13", 8 },
            { "Fungus1_21", 9 },
            { "Mines_03", 10 },
            { "Mines_35", 11 },
            { "Mines_19", 12 },
            { "Mines_04", 13 },
            { "Mines_31", 14 },
            { "Mines_16", 15 },
            { "Mines_24", 16 },
            { "Fungus2_18", 17 },
            { "Fungus2_20", 18 },
            { "Fungus3_47", 19 },
            { "Waterways_04", 20 },
            { "Waterways_13", 21 },
            { "Waterways_14", 22 },
            { "Ruins1_05", 23 },
            { "Ruins1_32", 24 },
            { "Ruins2_03", 25 },
            { "Ruins_House_01", 26 },
            { "Ruins2_07", 27 },
            { "Deepnest_East_11", 29 },
            { "Deepnest_East_14", 32 },
            { "Hive_04", 33 },
            { "Hive_03", 34 },
            { "Fungus3_10", 35 },
            { "Fungus3_22", 36 },
            { "Fungus3_48", 37 },
            { "Deepnest_Spider_Town", 38 },
            { "Deepnest_31", 39 },
            { "Deepnest_03", 40 },
            { "Deepnest_36", 41 },
            { "Deepnest_39", 42 },
            { "Abyss_17", 43 },
            { "RestingGrounds_10", 44 },
            { "Fungus1_28", 45 },
        };

        /// <summary>
        /// Counts logical &lt;page&gt; segments in a raw conversation string.
        /// </summary>
        public static int CountLogicalPages(string rawText)
        {
            if (string.IsNullOrEmpty(rawText)) return 0;
            int count = 1;
            int index = 0;
            while ((index = rawText.IndexOf("<page>", index, StringComparison.OrdinalIgnoreCase)) >= 0)
            {
                count++;
                index += 6;
            }
            return count;
        }

        /// <summary>
        /// Maps a character index in the raw conversation text to its 0-based &lt;page&gt; segment.
        /// </summary>
        public static int LogicalPageForCharIndex(string rawText, int charIndex)
        {
            if (string.IsNullOrEmpty(rawText) || charIndex <= 0) return 0;
            int limit = charIndex < rawText.Length ? charIndex : rawText.Length;
            int segment = 0;
            int index = 0;
            while ((index = rawText.IndexOf("<page>", index, StringComparison.OrdinalIgnoreCase)) >= 0 && index < limit)
            {
                segment++;
                index += 6;
            }
            return segment;
        }

        /// <summary>
        /// How much of its &lt;page&gt; is shown when the next page of the box begins at nextChar,
        /// 0 to 1. 1 when nothing of it follows, or when the layout is not known (-1).
        /// </summary>
        public static float ShareShown(string rawText, int firstChar, int nextChar)
        {
            if (string.IsNullOrEmpty(rawText) || firstChar < 0 || nextChar <= firstChar || nextChar >= rawText.Length ||
                LogicalPageForCharIndex(rawText, firstChar) != LogicalPageForCharIndex(rawText, nextChar))
                return 1f;
            int start = rawText.Substring(0, firstChar).LastIndexOf("<page>", StringComparison.OrdinalIgnoreCase);
            start = start < 0 ? 0 : start + 6;
            int end = rawText.IndexOf("<page>", nextChar, StringComparison.OrdinalIgnoreCase);
            if (end < 0) end = rawText.Length;
            return (nextChar - start) / (float)(end - start);
        }

        /// <summary>
        /// Counts consecutive English recordings for a conversation starting from page 0.
        /// </summary>
        public static int CountRecordingPages(
            string conversation,
            string scene,
            bool hasDreamNail,
            bool hasPaleCourtSheoKey,
            Func<string, bool> hasRecording)
        {
            if (string.IsNullOrEmpty(conversation) || hasRecording == null) return 0;
            int count = 0;
            string firstName = null;
            while (count < 64)
            {
                string name = BuildRecordingName(conversation, count, scene, hasDreamNail, hasPaleCourtSheoKey);
                if (string.IsNullOrEmpty(name) || !hasRecording(name)) break;
                // Fixed-name conversations (warrior graves, outros, Pale Court Sheo) have one page.
                if (count > 0 && string.Equals(name, firstName, StringComparison.Ordinal)) break;
                if (count == 0) firstName = name;
                count++;
            }
            return count;
        }

        /// <summary>
        /// Resolves which 0-based English recording page corresponds to a displayed page.
        /// In non-English languages, if the text's &lt;page&gt; count differs from the English
        /// recording count, returns -1 so no mismatched recording plays. The same without the
        /// text layout, except for a page 1 that is certain: shown pages are not &lt;page&gt; segments.
        /// </summary>
        public static int ResolveRecordingPage(
            int shownPageOneBased,
            string rawText,
            int firstCharStringIndex,
            int englishLogicalPages,
            int lastPlayedLogicalPage,
            out bool isOverflowContinuation,
            bool isEnglish = true)
        {
            isOverflowContinuation = false;
            if (shownPageOneBased < 1) return -1;

            bool hasText = !string.IsNullOrEmpty(rawText);
            if (!isEnglish && hasText && englishLogicalPages > 0 &&
                CountLogicalPages(rawText) != englishLogicalPages)
                return -1;

            int segment;
            if (hasText && firstCharStringIndex >= 0)
                segment = LogicalPageForCharIndex(rawText, firstCharStringIndex);
            else if (shownPageOneBased == 1 && (isEnglish || hasText))
                segment = 0;
            else
                return -1;

            if (englishLogicalPages > 0 && segment >= englishLogicalPages)
                return -1;

            if (segment == lastPlayedLogicalPage)
            {
                isOverflowContinuation = true;
                return -1;
            }

            return segment;
        }

        /// <summary>
        /// Row 2: in the middle of a two-part conversation, Use Stop is false and the voice continues.
        /// </summary>
        public static bool ShouldStopOnHide(bool useStop) { return useStop; }

        /// <summary>
        /// Builds the recording name for a dialogue page, applying V4 special rules and Pale Court keys.
        /// Returns null when the conversation should not play a dialogue-box recording (e.g. JINN_OFFER).
        /// </summary>
        public static string BuildRecordingName(
            string conversation,
            int pageZeroBased,
            string scene,
            bool hasDreamNail,
            bool hasPaleCourtSheoKey,
            Func<int, int> nextRandomInt = null)
        {
            if (string.IsNullOrEmpty(conversation) || pageZeroBased < 0) return null;
            if (conversation == JinnOfferKey) return null;

            if (DreamWarriorInspects.Contains(conversation))
                return hasDreamNail ? conversation + "_0" : conversation + "_ALT_0";

            if (conversation == "DREAM" && scene == "Room_Ouiji")
                return "DREAM_JIJI_" + pageZeroBased;

            if (conversation == "WHITE_DEFENDER_OUTRO_1a") return "WHITE_DEFENDER_OUTRO_1A_0";
            if (conversation == "WHITE_DEFENDER_OUTRO_1b") return "WHITE_DEFENDER_OUTRO_1B_0";

            if (conversation == "GRUB_BOTTLE_DREAM")
            {
                int vaNo;
                if (scene == "Ruins2_11")
                {
                    int pick = nextRandomInt != null ? Math.Abs(nextRandomInt(CollectorGrubVoices.Length)) % CollectorGrubVoices.Length : 0;
                    vaNo = CollectorGrubVoices[pick];
                    return conversation + "_" + pageZeroBased + "_" + vaNo;
                }
                if (scene != null && GrubRooms.TryGetValue(scene, out vaNo))
                    return conversation + "_" + pageZeroBased + "_" + vaNo;
                return null;
            }

            if (conversation == SheoDreamKey && hasPaleCourtSheoKey)
                return SheoDreamPaleCourtRecording;

            switch (conversation)
            {
                case "CC_OUTRO_1a": return "CC_OUTRO_1A_0";
                case "CC_OUTRO_1b": return "CC_OUTRO_1B_0";
                case "RCC_OUTRO_1a": return "RCC_OUTRO_1A_0";
                case "RCC_OUTRO_1b": return "RCC_OUTRO_1B_0";
            }

            return conversation + "_" + pageZeroBased;
        }

        /// <summary>
        /// V8 (row 22): five English-only text changes to match the spoken recordings.
        /// </summary>
        public static string PatchText(string key, string original, bool isEnglish)
        {
            if (!isEnglish || string.IsNullOrEmpty(key) || original == null) return original;
            switch (key)
            {
                case "SHOP_DESC_NOTCH_4":
                    return original.Replace("more charms", "more of your charms");
                case "HORNET_FOUNTAIN_1":
                    return "Again we meet little ghost.<page>I'm normally quite perceptive. You I underestimated, though I've since guessed the truth.<page>You've seen beyond this kingdom's bounds. Yours is resilience born of two voids.<page>It's no surprise then you've managed to reach the heart of this world. In doing so, you shall know the sacrifice that keeps it standing.";
                case "WITCH_REWARD_2A":
                    return "Ahhh... Your Dream Nail holds over 200 Essence. You're proving your talent in its collection.<page>Have you seen that great door just outside? My tribe closed it long ago and forbade its opening.<page>Ah, but as far as I can tell I'm the only member of my tribe still breathing. That means I mustn't feel bad about breaking a taboo. As proof of my belief in you, I'll open the door.";
                case "WATERWAYS_GREET":
                    return "Ho ho! Aren't these waterways thrilling? A labyrinth of pipes and tunnels.<page>I couldn't have asked for a better place to employ my talents. It's all so orderly, so considered, nothing like the crude irregularity of those caverns.<page>Ahh but so sad, my trunk is telling me those Fungal Wastes are close and I sense my damp adventure may have reached its end. Guess I'll be calling this one done.";
                case "WATERWAYS_BOUGHT":
                    return "I'd wager these pipes and chambers were once used to carry the city's waste. Would've been a horrid stench down here. Thankfully that constant rain has flushed them clean. ";
                default:
                    return original;
            }
        }
    }
}
