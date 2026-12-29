using System;
using System.Collections.Generic;

namespace DualSouls.Voices
{
    /// <summary>
    /// Data and hold-back logic for muting original character sounds under a voice recording (V7).
    ///
    /// Both clip lists come from Hallownest Vocalized's MuteOriginalAudio
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public sealed class VoiceAudioMute
    {
        static readonly HashSet<string> MutedClips = new HashSet<string>(StringComparer.Ordinal)
        {
            "Salubra_Laugh_Loop",
            "Sly_talk",
            "Sly_talk_02",
            "Sly_talk_03",
            "Sly_talk_04",
            "Sly_talk_05",
            "Banker_talk_01",
            "Stag_ambient_loop",
            "junk_fluke_long_loop",
            "junk_fluke_long_loop_nervous",
            "Moss_Cultist_Loop",
            "Grimm_talk_02",
            "Grimm_talk_03",
            "Grimm_talk_05",
            "Grimm_talk_06",
            "Nailmsith_greet",
            "Nailmsith_talk_02",
            "Nailmsith_talk_03",
            "Nailmsith_talk_04",
            "Nailmsith_talk_05",
            "Hornet_Dialogue_Generic_02",
            "Hornet_Dialogue_Generic_03",
            "Hornet_Dialogue_Generic_04",
            "Hornet_Dialogue_Generic_05",
            "Bow_Repeat",
            "WD_outro",
            "Stag_02",
            "Hornet_Greenpath_01",
            "Salubra_Talk",
            "Mr_Mush_talk_03",
            "GS_standard_01",
            "GS_standard_02",
            "GS_standard_05",
            "GS_standard_06",
            "GS_standard_07",
            "GS_engine_room",
            "GS_engine_room_03",
            "GS_engine_room_04",
            "Hunter_journal_02",
            "Relic_Dealer_04",
        };

        static readonly HashSet<string> IncludedClips = new HashSet<string>(StringComparer.Ordinal)
        {
            "switch_gate_gate",
            "dream_enter",
            "dream_ghost_appear",
            "Grey_Mourner_wake",
            "stalactite_break",
            "dream_plant_hit",
            "dream_orb_pickup",
            "dream_enter_pt_2",
            "shaman_charging_spell",
            "shaman_spell",
            "shiny_item_pickup",
            "misc_rumble_loop",
            "misc_rumble_impact",
            "mage_lord_summon_projectiles",
            "mawlek_spit",
            "HK_Cloth_Battle_Cry",
            "Nailmaster_roar_01",
            "Nailmaster_roar_02",
            "Nailmaster_Bama_01",
            "Nailmaster_Bama_02",
            "new_heartpiece_puzzle_bit",
            "manhole_key_turn",
            "coccoon_burst_open",
            "coccoon_god_body_fall_out",
            "godseeker_groan_01",
            "godseeker_ground_hit",
            "bathhouse_door_open",
            "jiji_door_open_pt_1",
            "jiji_door_open_pt_2",
            "focus_health_charging",
            "GS_engine_hum_loop",
            "Sly_dazed_loop",
            "Bretta_scared_loop",
            "HK_Cloth_Burst01",
            "hornet_wall_land",
            "hornet_small_jump",
            "hornet_jump",
            "Mr_Mush_Talk_Loop",
            "Jiji_Summon",
            "dark_spell_absorb",
            "dark_spell_get",
            "Jiji_retreat_01",
            "hornet_ground_land",
            "boss_explode_clean",
            "ghost_dialogue_death_initial_white",
            "ghost_dialogue_death_explode",
            "ghost_absorb",
            "ghost_absorb_final_impact",
            "hollow_knight_rumble_pre_chain_break",
            "final_boss_atrium_white_4",
            "S83-14 Accordion",
            "shiny_item_loop",
            "manhole_open",
            "grimm_teleport_in",
            "accordion_sting_03",
            "Grimm_click",
            "nightmare_lantern_powering_up",
            "nightmare_lantern_flame_burst",
            "grimm_teleport_out",
            "Brumm_flame_give_short",
            "flamebearer_fire_spiral_prepare",
            "flamebearer_fire_spiral_cast",
            "Brumm_grunt_01",
            "Brumm_grunt_double",
            "nightmare_bg_eye_break_1",
            "nightmare_bg_eye_break_2",
            "spell_information_screen",
            "mawlek_scream",
            "ruin_sentry_sword_1",
            "Divine_eat_01",
            "hatcher_give_birth",
            "Divine_post_eat_sigh",
            "Divine_poop_long",
            "spider_zombie_shake",
            "Divine_poop_end",
            "Leg_Eater_angry_01",
            "GS_engine_room_02",
            "Iselda_Shop_Open",
        };

        readonly List<Action> _heldBack = new List<Action>();

        public static bool IsMutedClip(string clipName)
        {
            return !string.IsNullOrEmpty(clipName) && MutedClips.Contains(clipName);
        }

        public static bool IsIncludedClip(string clipName)
        {
            return !string.IsNullOrEmpty(clipName) && IncludedClips.Contains(clipName);
        }

        public static int MutedClipCount { get { return MutedClips.Count; } }
        public static int IncludedClipCount { get { return IncludedClips.Count; } }

        /// <summary>
        /// Decides whether a PlayMaker audio action should be held back until the first
        /// dialogue page resolves. Returns true when held back (the caller must not play now).
        /// </summary>
        public bool ShouldHoldBack(string fsmName, string[] clipNames, Action replayWhenSilent)
        {
            if (clipNames != null)
            {
                for (int i = 0; i < clipNames.Length; i++)
                {
                    if (IsIncludedClip(clipNames[i])) return false;
                }
            }

            bool isConversation = string.Equals(fsmName, "Conversation Control", StringComparison.Ordinal);
            bool matchesMuteList = false;
            if (clipNames != null)
            {
                for (int i = 0; i < clipNames.Length; i++)
                {
                    if (IsMutedClip(clipNames[i])) { matchesMuteList = true; break; }
                }
            }

            if (!isConversation && !matchesMuteList) return false;
            if (replayWhenSilent != null) _heldBack.Add(replayWhenSilent);
            return true;
        }

        /// <summary>
        /// Called once the first page of a dialogue resolves. When a recording played,
        /// held-back sounds are discarded; otherwise they are released and played now.
        /// </summary>
        public void ResolveFirstPage(bool recordingPlayed)
        {
            if (_heldBack.Count == 0) return;
            if (!recordingPlayed)
            {
                var pending = new List<Action>(_heldBack);
                _heldBack.Clear();
                for (int i = 0; i < pending.Count; i++)
                    pending[i]();
                return;
            }
            _heldBack.Clear();
        }

        public void ClearHeldBack()
        {
            _heldBack.Clear();
        }

        public int HeldBackCount { get { return _heldBack.Count; } }
    }
}
