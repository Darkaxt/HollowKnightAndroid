using System;
using System.Collections.Generic;

namespace DualSouls.Voices
{
    public enum VoiceEffect { None, Dream, Cave, Spa, Cliffs, Room, Arena, Sewerpipe, FogCanyon }

    /// <summary>One room sound: the parameters of Unity's reverb, and the low pass before it.</summary>
    public struct VoiceReverb
    {
        public float Reflections, ReflectionsDelay, Reverb, ReverbDelay, DecayTime, DecayHfRatio,
            RoomHf, Diffusion, Density, Cutoff;

        public VoiceReverb(float reflections, float reflectionsDelay, float reverb, float reverbDelay,
            float decayTime, float decayHfRatio, float roomHf, float diffusion, float density, float cutoff)
        {
            Reflections = reflections; ReflectionsDelay = reflectionsDelay;
            Reverb = reverb; ReverbDelay = reverbDelay;
            DecayTime = decayTime; DecayHfRatio = decayHfRatio;
            RoomHf = roomHf; Diffusion = diffusion; Density = density; Cutoff = cutoff;
        }
    }

    /// <summary>
    /// How a voice sounds in each room, and which part of a recording a page starts at.
    ///
    /// The values, the room list and the trims are those of Hallownest Vocalized
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public static class VoiceRooms
    {
        public const float OpenCutoff = 22000f;

        static readonly Dictionary<string, VoiceEffect> ByScene = Build();

        public static VoiceEffect ForScene(string scene)
        {
            VoiceEffect effect;
            return scene != null && ByScene.TryGetValue(scene, out effect) ? effect : VoiceEffect.None;
        }

        /// <summary>The few tablets that do not sound like the room they stand in.</summary>
        public static VoiceEffect ForConversation(string conversation, VoiceEffect fallback)
        {
            switch (conversation)
            {
                case "TUT_TAB_01": case "TUT_TAB_02": case "TUT_TAB_02_1": case "TUT_TAB_03":
                case "ABYSS_TUT_TAB_01": case "ABYSS_TUT_TAB_01_1":
                    return VoiceEffect.Cave;
                case "CLIFF_TAB_02": case "CLIFF_TAB_02_1":
                    return VoiceEffect.Room;
                case "SENSE_TAB_01":
                    return VoiceEffect.Arena;
                default:
                    return fallback;
            }
        }

        /// <summary>Recordings open with silence. A first page skips less of it than the following ones.</summary>
        public static float TrimForPage(int page) { return page == 0 ? 0.6f : 0.75f; }

        public static VoiceReverb Reverb(VoiceEffect effect)
        {
            switch (effect)
            {
                case VoiceEffect.Spa: return new VoiceReverb(-722f, 0.01f, 730f, 0.01f, 1.49f, 0.54f, -1200f, 100f, 60f, OpenCutoff);
                case VoiceEffect.Cliffs: return new VoiceReverb(-2780f, 0.3f, -1196f, 0.1f, 1.49f, 0.21f, -2500f, 27f, 100f, OpenCutoff);
                case VoiceEffect.FogCanyon: return new VoiceReverb(-449f, 0.01f, 1700f, 0.01f, 3.5f, 0.1f, -4000f, 100f, 100f, OpenCutoff);
                case VoiceEffect.Arena: return new VoiceReverb(-1166f, 0.02f, 16f, 0.03f, 7.24f, 0.33f, -698f, 100f, 100f, OpenCutoff);
                case VoiceEffect.Room: return new VoiceReverb(-1376f, 0f, 1072f, 0f, 0.5f, 0.1f, -6000f, 100f, 100f, OpenCutoff);
                case VoiceEffect.Cave: return new VoiceReverb(-602f, 0.01f, -544f, 0.02f, 2.91f, 1.3f, 0f, 100f, 100f, OpenCutoff);
                case VoiceEffect.Sewerpipe: return new VoiceReverb(429f, 0.01f, 1023f, 0.02f, 2.81f, 0.14f, -1000f, 80f, 60f, OpenCutoff);
                case VoiceEffect.Dream: return new VoiceReverb(-722f, 0.01f, 730f, 0.01f, 1.49f, 0.54f, -1200f, 100f, 60f, 15637f);
                default: return new VoiceReverb(-10000f, 0f, -10000f, 0f, 1f, 0.5f, 0f, 100f, 100f, OpenCutoff);
            }
        }

        static Dictionary<string, VoiceEffect> Build()
        {
            var rooms = new Dictionary<string, VoiceEffect>(StringComparer.Ordinal);
            void Add(VoiceEffect effect, string scenes)
            {
                foreach (string scene in scenes.Split(' ')) rooms[scene] = effect;
            }
            Add(VoiceEffect.Cave,
                "Opening_Sequence Tutorial_01 Room_Town_Stag_Station Room_nailmaster_03 Room_Mask_Maker Room_Ouiji " +
                "Room_Jinn Room_Colosseum_01 Room_Colosseum_02 Crossroads_10 Crossroads_11_alt Crossroads_33 " +
                "Crossroads_45 Crossroads_46 Crossroads_46b Crossroads_ShamanTemple Crossroads_47 Crossroads_50 " +
                "Crossroads_52 Ruins1_02 Ruins1_04 Ruins1_05b Ruins1_06 Ruins1_23 Ruins1_24 Ruins1_29 Ruins1_31 " +
                "Ruins1_32 Ruins2_08 Fungus1_04 Fungus1_06 Fungus1_08 Fungus1_13 Fungus1_16_alt Fungus1_17 " +
                "Fungus1_19 Fungus1_20_v02 Fungus1_21 Fungus1_24 Fungus1_30 Fungus1_32 Fungus2_01 Fungus2_02 " +
                "Fungus2_04 Fungus2_07 Fungus2_09 Fungus2_12 Fungus2_14 Fungus2_18 Fungus2_20 Fungus2_21 " +
                "Fungus2_23 Fungus2_25 Fungus2_26 Fungus2_30 Fungus2_32 Fungus2_34 Fungus3_23 Fungus3_34 " +
                "Fungus3_35 Fungus3_39 Fungus3_40 Fungus3_44 Fungus3_49 Fungus3_archive_02 Cliffs_03 Cliffs_05 " +
                "Cliffs_06 RestingGrounds_02 RestingGrounds_07 RestingGrounds_08 RestingGrounds_09 Mines_13 " +
                "Mines_30 Deepnest_09 Deepnest_14 Deepnest_33 Deepnest_40 Deepnest_41 Deepnest_44 " +
                "Deepnest_Spider_Town Room_spider_small Deepnest_01b Deepnest_East_01 Deepnest_East_04 " +
                "Deepnest_East_10 Deepnest_East_17 Abyss_03 Abyss_03_b Abyss_03_c Abyss_04 Abyss_06_Core Abyss_17 " +
                "Abyss_21 Abyss_22 Room_Queen Waterways_05 Waterways_09 Waterways_15 White_Palace_08 Hive_05 " +
                "Grimm_Main_Tent Dream_01_False_Knight Dream_02_Mage_Lord Dream_04_White_Defender " +
                "GG_Brooding_Mawlek GG_Collector GG_Crystal_Guardian GG_Crystal_Guardian_2 GG_Dung_Defender " +
                "GG_False_Knight GG_God_Tamer GG_Grey_Prince_Zote GG_Grimm GG_Gruz_Mother GG_Hive_Knight " +
                "GG_Hornet_1 GG_Hornet_2 GG_Lurker GG_Mantis_Lords GG_Mega_Moss_Charger GG_Nailmasters " +
                "GG_Oblobbles GG_Painter GG_Soul_Master GG_Soul_Tyrant GG_Traitor_Lord GG_Uumuu GG_White_Defender " +
                "GG_Workshop GG_Engine GG_Mage_Knight GG_Mighty_Zote GG_Gruz_Mother_V GG_Brooding_Mawlek_V " +
                "GG_Uumuu_V GG_Mage_Knight_V GG_Collector_V hidden_reward_room");
            Add(VoiceEffect.Cliffs,
                "Town Ruins1_27 Ruins2_04 Cliffs_02 GG_Unlock_Wastes");
            Add(VoiceEffect.Room,
                "Room_Charm_Shop Room_Mender_House Room_mapper Room_nailmaster Room_nailmaster_02 Room_nailsmith " +
                "Room_shop Room_Sly_Storeroom Room_ruinhouse Room_Mansion Room_Bretta Room_Bretta_Basement " +
                "Room_Slug_Shrine Ruins_House_03 Ruins_Elevator Ruins_Bathhouse Cliffs_01 Grimm_Divine " +
                "Dream_Mighty_Zote");
            Add(VoiceEffect.Arena,
                "Room_temple Ruins2_11 Ruins2_Watcher_Room Fungus1_35 RestingGrounds_04 Deepnest_East_03 " +
                "Deepnest_East_Hornet Abyss_05 Abyss_09 Abyss_15 White_Palace_09 White_Palace_13 White_Palace_18 " +
                "Dream_Abyss Dream_Final_Boss Room_Final_Boss_Atrium GG_Waterways GG_Failed_Champion " +
                "GG_Grimm_Nightmare GG_Radiance GG_Sly GG_Vengefly GG_Watcher_Knights Room_GG_Shortcut " +
                "GG_Engine_Prime GG_Engine_Root GG_Vengefly_V GG_Entrance_Cutscene GG_Boss_Door_Entrance " +
                "GG_Mantis_Lords_V GG_Wyrm GG_Unn");
            Add(VoiceEffect.FogCanyon,
                "Fungus3_25 Fungus3_47");
            Add(VoiceEffect.Spa,
                "Deepnest_30");
            Add(VoiceEffect.Sewerpipe,
                "Waterways_03 Waterways_07 GG_Flukemarm");
            Add(VoiceEffect.Dream,
                "Dream_Nailcollection Dream_Backer_Shrine Dream_Room_Believer_Shrine");
            return rooms;
        }
    }
}
