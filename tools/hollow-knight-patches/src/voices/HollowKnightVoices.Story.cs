#if UNITY_ANDROID && !UNITY_EDITOR
using System;

namespace DualSouls.Voices
{
    /// <summary>The scenes of our own (V14, V15): when they are told, and the test commands for them.</summary>
    public sealed partial class HollowKnightVoices
    {
        const string StoryHelp = "48 [next|reset]|49 [beat|talk|dream|flower|broken|reset]|50|51 [1-57]";

        /// <summary>
        /// Their texts are not the game's, so they need the language hook, and recordings that have them.
        /// </summary>
        internal static bool TellsStory(string firstRecording)
        {
            return Active && HollowKnightVoiceHooks.LanguageWoven && Has(firstRecording);
        }

        static string StoryStatus()
        {
            return " grub=" + VoiceGrub.Told(Kept) + " lurker=" + (VoiceLurker.HasFlower(Kept) ? "flower" : "no") +
                " precepts=" + VoicePrecepts.Playing;
        }

        static string Kept(string key) { return VoiceSaveDataHost.Store.Get(key); }

        static void Keep(string key, string value) { VoiceSaveDataHost.Store.Set(key, value); }

        /// <summary>Null when the scene is not one of these.</summary>
        static string StoryCommand(string argument)
        {
            string[] words = argument.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            string action = words.Length > 1 ? words[1] : "";
            switch (words[0])
            {
                case "48":
                case "grub":
                    return GrubCommand(action);
                case "49":
                case "lurker":
                    return VoiceLurkerNpc.Command(action);
                case "50":
                case "ordeal":
                {
                    string shout = VoiceOrdeal.Shout(0f, VoiceDreamNail.RandomBelow);
                    return Played(shout, VoiceRooms.ForScene(VoiceOrdeal.SceneName));
                }
                case "51":
                case "precepts":
                {
                    if (!VoicePrecepts.Available) return "error no recordings of the precepts";
                    int first;
                    if (action == "") VoicePrecepts.Toggle();
                    else if (int.TryParse(action, out first) && first >= 1 && first <= VoicePreceptList.Count)
                        VoicePrecepts.StartFrom(first);
                    else return "error voice scene 51 [1-57]";
                    return "ok playing=" + VoicePrecepts.Playing + " line=" + (CurrentLine ?? "-");
                }
                default:
                    return null;
            }
        }

        /// <summary>Without a word the state; "next" does what the next hit with the Dream Nail would, without the box.</summary>
        static string GrubCommand(string action)
        {
            if (action == "reset") Keep(VoiceGrub.SaveKey, null);
            else if (action == "next")
            {
                string key = VoiceGrub.Next(Kept, Keep);
                string recording = VoiceDialogue.BuildRecordingName(
                    VoiceGrub.ConversationFor(key), 0, VoiceGrub.SceneName, true, false);
                bool played = Play(recording, VoiceEffect.Dream, 0f);
                return "ok " + key + " played=" + played + " text=" + VoiceGrub.Text(key);
            }
            else if (action != "") return "error voice scene 48 [next|reset]";
            return "grub told=" + VoiceGrub.Told(Kept) + "/9 tells=" + TellsStory(VoiceGrub.FirstRecording);
        }

        static string Played(string recording, VoiceEffect effect)
        {
            return Play(recording, effect, 0f) ? "ok " + recording : "error no recording " + recording;
        }
    }
}
#endif
