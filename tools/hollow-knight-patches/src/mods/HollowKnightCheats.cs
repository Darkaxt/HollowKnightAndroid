#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Reflection;
using DualSouls.Mods;
using UnityEngine;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// #25 Hollow Knight backports of Nexus Silksong mod 19 (Simple Cheats). Choice
    /// effects are overlays restored by <see cref="RestoreAll"/>; commands are
    /// deliberate, persistent save edits like the reference mod's buttons.
    /// </summary>
    internal sealed class HollowKnightCheats
    {
        static readonly string[] Stations =
        {
            "openedTown", "openedCrossroads", "openedGreenpath", "openedRuins1", "openedRuins2",
            "openedFungalWastes", "openedRoyalGardens", "openedRestingGrounds", "openedDeepnest",
            "openedStagNest", "openedHiddenStation",
        };

        // Command, ownership flag, and the "can" flag the game's own pickup sets with it
        // (HeroController.CanDash reads canDash, not hasDash).
        static readonly string[,] Abilities =
        {
            { "ability_double_jump", "hasDoubleJump", null },
            { "ability_dash", "hasDash", "canDash" },
            { "ability_wall_jump", "hasWalljump", "canWallJump" },
            { "ability_crystal_heart", "hasSuperDash", "canSuperDash" },
            { "ability_shade_cloak", "hasShadowDash", "canShadowDash" },
            { "ability_ismas_tear", "hasAcidArmour", null },
            { "ability_dream_nail", "hasDreamNail", null },
        };

        // Command and level of each spell; 1 is the spell, 2 its shade form.
        static readonly string[,] Spells =
        {
            { "ability_vengeful_spirit", "fireballLevel", "Vengeful Spirit", "Shade Soul" },
            { "ability_desolate_dive", "quakeLevel", "Desolate Dive", "Descending Dark" },
            { "ability_howling_wraiths", "screamLevel", "Howling Wraiths", "Abyss Shriek" },
        };

        bool _airJump;
        global::PlayerData _airJumpPlayer;
        bool _airJumpBaseline;
        bool _quickAttacks;
        global::HeroController _quickHero;
        float[] _quickBaseline;
        // #42 assists.
        // Static so the QA assists report can read them; there is one cheat owner.
        static float _regenInterval;
        static int _regenHealth = -1;
        static float _regenAt;
        static bool _dashInvincible;
        static global::HeroController _dashHero;
        static bool _dashOwned;
        static int _dashFrames;
        static int _regenGrants;

        public void SetChoice(string id, string value)
        {
            switch (id)
            {
                case "game_speed":
                    SetSpeed(value == "x0_5" ? 0.5f : value == "x0_75" ? 0.75f :
                        value == "x1_5" ? 1.5f : value == "x2" ? 2f : 1f);
                    break;
                case "infinite_air_jump":
                    _airJump = value == "on";
                    if (_airJump) MaintainAirJump(); else RestoreAirJump();
                    break;
                case "quick_attacks":
                    _quickAttacks = value == "on";
                    if (_quickAttacks) MaintainQuickAttacks(); else RestoreQuickAttacks();
                    break;
                case "all_damage":
                    HollowKnightOneHitDamagePatch.DamageMultiplier = value == "x2" ? 2 : value == "x3" ? 3 : value == "x5" ? 5 : value == "x10" ? 10 : 1;
                    break;
                case HeroTint.Id:
                    _tint.Set(value);
                    break;
                case HeroTint.SceneId:
                    _tint.SetScene(value == "on");
                    break;
                case HollowKnightItemPicker.AmountId:
                    _picker.SetAmount(value);
                    break;
                case CombatOverlay.BossBarsId:
                    CombatOverlay.BossBars = value == "on";
                    break;
                case "health_regen":
                    _regenInterval = value == "fast" ? 3f : value == "slow" ? 8f : 0f;
                    _regenHealth = -1;
                    break;
                case "dash_invincibility":
                    _dashInvincible = value == "on";
                    MaintainDashInvincibility();
                    break;
                case "rebirth_in_scene":
                    HollowKnightGameplayFeatures.RebirthEnabled = value == "on";
                    break;
                default:
                    if (id.StartsWith("active_", StringComparison.Ordinal))
                    {
                        HollowKnightInnateCharms.Set(id, value == "on");
                        break;
                    }
                    if (!HollowKnightExtraCheats.IsChoice(id))
                        throw new ArgumentException("Not a Hollow Knight cheat choice: " + id);
                    _extra.SetChoice(id, value);
                    break;
            }
        }

        readonly HeroTint _tint = new HeroTint();
        readonly HollowKnightItemPicker _picker = new HollowKnightItemPicker();
        readonly HollowKnightExtraCheats _extra = new HollowKnightExtraCheats();

        public void Tick()
        {
            _tint.Tick(global::HeroController.UnsafeInstance);
            MaintainSpeed();
            MaintainAirJump();
            MaintainQuickAttacks();
            MaintainRegeneration();
            MaintainDashInvincibility();
            _extra.Tick();
        }

        // #42: one mask back after a quiet spell. Scaled time, so pause stops the clock;
        // any change of health, including a hit, starts it again.
        void MaintainRegeneration()
        {
            if (_regenInterval <= 0f) return;
            global::HeroController hero = global::HeroController.UnsafeInstance;
            global::PlayerData data = global::PlayerData.instance;
            if (hero == null || data == null) return;
            int health = data.health;
            if (health <= 0 || health >= data.maxHealth || hero.cState.dead || health != _regenHealth)
            {
                _regenHealth = health;
                _regenAt = Time.time + _regenInterval;
                return;
            }
            if (Time.time < _regenAt) return;
            hero.AddHealth(1);
            _regenGrants++;
            _regenHealth = data.health;
            _regenAt = Time.time + _regenInterval;
        }

        // #42: Hollow Knight has no invincibility set, so the hero's own invulnerable
        // flag is held for the dash. It is taken only when the game had not already
        // set it, and given back only if it is still ours.
        void MaintainDashInvincibility()
        {
            global::HeroController hero = global::HeroController.UnsafeInstance;
            if (!ReferenceEquals(hero, _dashHero)) { ReleaseDashInvincibility(); _dashHero = hero; }
            if (hero == null) return;
            bool want = _dashInvincible && hero.cState.dashing && !hero.cState.dead;
            if (want && !_dashOwned && !hero.cState.invulnerable)
            {
                hero.cState.invulnerable = true;
                _dashOwned = true;
            }
            else if (!want && _dashOwned) ReleaseDashInvincibility();
            if (_dashOwned) _dashFrames++;
        }

        void ReleaseDashInvincibility()
        {
            if (_dashOwned && _dashHero != null) _dashHero.cState.invulnerable = false;
            _dashOwned = false;
        }

        internal static string AssistReport()
        {
            global::HeroController hero = global::HeroController.UnsafeInstance;
            return "regen=" + _regenInterval + " regenHealth=" + _regenHealth + " dash=" + _dashInvincible +
                " dashOwned=" + _dashOwned + " dashFrames=" + _dashFrames + " regenGrants=" + _regenGrants +
                " invulnerable=" + (hero != null && hero.cState.invulnerable) + " attackCooldown=" + (hero != null ? hero.ATTACK_COOLDOWN_TIME : 0f) + " " + HollowKnightExtraCheats.Report() + " " + HollowKnightEasyDeliveries.Report() +
                " " + HollowKnightInnateCharms.Report();
        }

        public void RestoreAll()
        {
            _extra.RestoreAll();
            HollowKnightInnateCharms.AllOff();
            _regenInterval = 0f;
            _regenHealth = -1;
            _dashInvincible = false;
            ReleaseDashInvincibility();
            HollowKnightGameplayFeatures.RebirthEnabled = false;
            _tint.Set("off");
            _tint.SetScene(false);
            _picker.RestoreAll();
            CombatOverlay.BossBars = false;
            HollowKnightOneHitDamagePatch.DamageMultiplier = 1;
            SetSpeed(1f);
            _airJump = false;
            RestoreAirJump();
            _quickAttacks = false;
            RestoreQuickAttacks();
        }

        public void PrepareForStateTransfer()
        {
            _extra.PrepareForStateTransfer();
            ReleaseDashInvincibility();
            RestoreAirJump();
            RestoreQuickAttacks();
        }

        // TimeManager clamps computed scales above 1 and owns pause/hit-stop; only
        // the game's own normal-speed frames are adjusted.
        void SetSpeed(float speed)
        {
            HollowKnightGameplayFeatures.Speed.Select(speed);
            // Back to the game's own speed first: only a normal-speed frame is changed (#168).
            RestoreSpeed();
            MaintainSpeed();
        }

        void MaintainSpeed()
        {
            float now = Time.timeScale, wanted = HollowKnightGameplayFeatures.Speed.Play(now);
            if (wanted != now) Time.timeScale = wanted;
        }

        void RestoreSpeed()
        {
            if (!HollowKnightGameplayFeatures.Speed.Release()) return;
            // Re-run the game's own computation; it rewrites Time.timeScale when ours differs.
            global::TimeManager.TimeScale = global::TimeManager.TimeScale;
        }

        void MaintainAirJump()
        {
            if (!_airJump) return;
            global::PlayerData data = global::PlayerData.instance;
            if (data == null) return;
            if (!ReferenceEquals(_airJumpPlayer, data))
            {
                RestoreAirJump();
                _airJumpPlayer = data;
                _airJumpBaseline = data.infiniteAirJump;
            }
            data.infiniteAirJump = true;
        }

        // Save copy-and-clean (see HollowKnightGameplayFeatures.PrepareSaveData): the only
        // saved PlayerData value a cheat choice overlays is infiniteAirJump.
        internal bool OwnsSaveValues(global::PlayerData live) { return _airJumpPlayer != null && ReferenceEquals(_airJumpPlayer, live); }
        internal void CleanSaveValues(global::PlayerData live, global::PlayerData copy)
        {
            if (OwnsSaveValues(live)) copy.infiniteAirJump = _airJumpBaseline;
        }

        void RestoreAirJump()
        {
            if (_airJumpPlayer != null) _airJumpPlayer.infiniteAirJump = _airJumpBaseline;
            _airJumpPlayer = null;
            _airJumpBaseline = false;
        }

        // Mod 19's quick-attack values, applied to the Knight's own timing fields.
        void MaintainQuickAttacks()
        {
            if (!_quickAttacks) return;
            global::HeroController hero = global::HeroController.UnsafeInstance;
            if (hero == null || ReferenceEquals(_quickHero, hero)) return;
            RestoreQuickAttacks();
            _quickHero = hero;
            _quickBaseline = new[]
            {
                hero.ATTACK_COOLDOWN_TIME, hero.ATTACK_COOLDOWN_TIME_CH, hero.ATTACK_DURATION,
                hero.ATTACK_DURATION_CH, hero.ATTACK_RECOVERY_TIME,
            };
            hero.ATTACK_COOLDOWN_TIME = 0.01f;
            hero.ATTACK_COOLDOWN_TIME_CH = 0.01f;
            hero.ATTACK_DURATION = 0.01f;
            hero.ATTACK_DURATION_CH = 0.01f;
            hero.ATTACK_RECOVERY_TIME = 0.01f;
        }

        void RestoreQuickAttacks()
        {
            global::HeroController hero = _quickHero;
            if (hero != null && _quickBaseline != null)
            {
                hero.ATTACK_COOLDOWN_TIME = _quickBaseline[0];
                hero.ATTACK_COOLDOWN_TIME_CH = _quickBaseline[1];
                hero.ATTACK_DURATION = _quickBaseline[2];
                hero.ATTACK_DURATION_CH = _quickBaseline[3];
                hero.ATTACK_RECOVERY_TIME = _quickBaseline[4];
            }
            _quickHero = null;
            _quickBaseline = null;
        }

        public TweakActionResult Run(string id)
        {
            if (id == "award_all_achievements" || id == "reset_achievements")
                return Achievements(id == "award_all_achievements");
            if (id.StartsWith("achievement_", StringComparison.Ordinal))
                return AchievementPicker(id);
            if (HollowKnightExtraCheats.IsCommand(id)) return _extra.Run(id);
            global::HeroController hero = global::HeroController.UnsafeInstance;
            global::PlayerData data = global::PlayerData.instance;
            if (hero == null || data == null)
                return TweakActionResult.Fail("Load a save before using " + id + ".");
            if (HollowKnightItemPicker.IsCommand(id)) return _picker.Run(id, data);
            switch (id)
            {
                case "refill_health":
                    hero.MaxHealthKeepBlue();
                    return Text("health " + data.health + "/" + data.maxHealth);
                case "max_health_up":
                case "max_health_down":
                {
                    int delta = id == "max_health_up" ? 1 : -1;
                    if (delta < 0 && data.maxHealthBase <= 1)
                        return TweakActionResult.Fail("Max health is already 1.");
                    // PlayerData's own path: no PROTECTED/MASKED achievement is awarded.
                    int before = data.maxHealth;
                    data.AddToMaxHealth(delta);
                    data.heartPieceMax = data.maxHealthBase >= data.maxHealthCap;
                    hero.MaxHealthKeepBlue();
                    // The game has no event for one mask less; the second one draws the row anew,
                    // as after a charm that changes the masks (#163).
                    global::PlayMakerFSM.BroadcastEvent(delta > 0 ? "MAX HP UP" : "CHARM INDICATOR CHECK");
                    MoveBlueMasks(data.maxHealth - before);
                    return Text("max health " + data.maxHealth);
                }
                case "add_geo":
                {
                    // An explicit grant is exact: the Geo multiplier applies to earned awards only.
                    int multiplier = HollowKnightGameplayHooks.GeoMultiplier;
                    HollowKnightGameplayHooks.GeoMultiplier = 1;
                    try { hero.AddGeo(1000); }
                    finally { HollowKnightGameplayHooks.GeoMultiplier = multiplier; }
                    return Text("geo " + data.geo);
                }
                case "unlock_stags":
                {
                    int opened = 0;
                    for (int index = 0; index < Stations.Length; index++)
                    {
                        if (!data.GetBool(Stations[index])) data.SetBool(Stations[index], true);
                        opened++;
                    }
                    if (!data.metStag) data.SetBool("metStag", true);
                    if (data.stationsOpened < opened) data.SetInt("stationsOpened", opened);
                    return Text(opened + " stag stations open");
                }
                case "unlock_maps":
                    UnlockMaps(data);
                    return Text("All maps unlocked");
                case "unlock_all_charms":
                {
                    int granted = 0;
                    for (int charm = 1; charm <= 40; charm++)
                    {
                        if (HollowKnightItemPicker.UnlockCharm(charm, data)) granted++;
                    }
                    return Text(granted + " charms added, " + data.charmsOwned + "/40 owned");
                }
                case "max_collectables":
                    return Text(HollowKnightItemPicker.FillAll(data) + " collectables filled");
                default:
                    return ToggleAbility(id, data);
            }
        }

        // The game places a blue mask behind the white ones once, when it appears. Left there, the next white
        // mask covers it, or a gap stays (#203). The game's own redraw would reset their number to the charms'.
        static void MoveBlueMasks(int places)
        {
            global::GameCameras cameras = global::GameCameras.instance;
            if (places == 0 || cameras == null || cameras.hudCanvas == null) return;
            foreach (global::PlayMakerFSM mask in cameras.hudCanvas.GetComponentsInChildren<global::PlayMakerFSM>(true))
            {
                if (mask.FsmName != "blue_health_display") continue;
                // Joni's Blessing's own first mask has no number and keeps its place.
                var number = mask.FsmVariables.FindFsmInt("Health Number");
                if (number == null || number.Value < 1) continue;
                mask.transform.localPosition += new Vector3(places * BlueMaskStep, 0f, 0f);
            }
        }

        // The distance between two masks in the game's row.
        const float BlueMaskStep = 0.94f;

        // Achievements live in the platform's roaming shared data on Android (no
        // online subsystem); the game's own ResetAllAchievements only clears that
        // subsystem, so reset clears the local records directly.
        static int _achievement = -1;

        // #25 mod 19 picker: one achievement at a time, and the game's own popup setting.
        static TweakActionResult AchievementPicker(string id)
        {
            global::GameManager game = global::GameManager.instance;
            global::AchievementHandler handler = game == null ? null : game.achievementHandler;
            if (handler == null || handler.AchievementsList == null)
                return TweakActionResult.Fail("The achievement list is not loaded yet.");
            if (id == "achievement_popups")
            {
                global::GameSettings settings = game.gameSettings;
                settings.showNativeAchievementPopups = settings.showNativeAchievementPopups == 1 ? 0 : 1;
                settings.SaveGameOptionsSettings();
                return Text("achievement popups " + (settings.showNativeAchievementPopups == 1 ? "on" : "off"));
            }
            var list = new System.Collections.Generic.List<global::Achievement>(handler.AchievementsList.Achievements);
            if (list.Count == 0) return TweakActionResult.Fail("This game has no achievements loaded.");
            if (id == "achievement_award")
            {
                if (_achievement < 0 || _achievement >= list.Count) return TweakActionResult.Fail("Pick an achievement first with NEXT ACHIEVEMENT.");
            }
            else
            {
                int step = id == "achievement_next" ? 1 : -1;
                _achievement = _achievement < 0 ? (step > 0 ? 0 : list.Count - 1) : ((_achievement + step) % list.Count + list.Count) % list.Count;
            }
            global::Achievement achievement = list[_achievement];
            if (id == "achievement_award") handler.AwardAchievementToPlayer(achievement.key);
            string title = TeamCherry.Localization.Language.Get(achievement.localizedTitle, "Achievements");
            return Text((_achievement + 1) + "/" + list.Count + " " + title + ": " + (handler.AchievementWasAwarded(achievement.key) ? "unlocked" : "locked"));
        }

        static TweakActionResult Achievements(bool award)
        {
            global::GameManager game = global::GameManager.instance;
            global::AchievementHandler handler = game == null ? null : game.achievementHandler;
            if (handler == null || handler.AchievementsList == null)
                return TweakActionResult.Fail("The achievement list is not loaded yet.");
            global::Platform.ISharedData shared = global::Platform.Current.RoamingSharedData;
            if (award) handler.AwardAllAchievements();
            int unlocked = 0, total = 0;
            foreach (global::Achievement achievement in handler.AchievementsList.Achievements)
            {
                total++;
                if (!award && shared.HasKey(achievement.key)) shared.DeleteKey(achievement.key);
                if (handler.AchievementWasAwarded(achievement.key)) unlocked++;
            }
            shared.Save();
            return Text(unlocked + "/" + total + " achievements unlocked");
        }

        static TweakActionResult Text(string value) => TweakActionResult.Ok(TweakReadback.Text(value));

        static void UnlockMaps(global::PlayerData data)
        {
            // Set also what shows as owned: AUTO MAP may only be holding it, and would take it back.
            data.SetBool("hasMap", true);
            foreach (FieldInfo field in typeof(global::PlayerData).GetFields(BindingFlags.Instance | BindingFlags.Public))
            {
                if (field.FieldType != typeof(bool) || field.Name.Length <= 3 ||
                    !field.Name.StartsWith("map", StringComparison.Ordinal) ||
                    !char.IsUpper(field.Name[3]) || field.Name == "mapAllRooms") continue;
                data.SetBool(field.Name, true);
            }
        }

        // As the Nailmasters and the shamans leave it: the flag for each, and the one that opens the page.
        static TweakActionResult ToggleNailArts(global::PlayerData data)
        {
            bool next = !(data.hasCyclone && data.hasDashSlash && data.hasUpwardSlash);
            foreach (string field in new[] { "hasCyclone", "hasDashSlash", "hasUpwardSlash", "hasNailArt", "hasAllNailArts" })
                data.SetBool(field, next);
            return Text("nail arts " + (next ? "on" : "off"));
        }

        static TweakActionResult StepSpell(int spell, global::PlayerData data)
        {
            string field = Spells[spell, 1];
            int next = (data.GetInt(field) + 1) % 3;
            data.SetInt(field, next);
            data.SetBool("hasSpell", data.fireballLevel + data.quakeLevel + data.screamLevel > 0);
            return Text(next == 0 ? Spells[spell, 2] + " off" : Spells[spell, 1 + next] + " on");
        }

        static TweakActionResult ToggleAbility(string id, global::PlayerData data)
        {
            if (id == "ability_nail_arts") return ToggleNailArts(data);
            for (int spell = 0; spell < Spells.GetLength(0); spell++)
                if (Spells[spell, 0] == id) return StepSpell(spell, data);
            for (int index = 0; index < Abilities.GetLength(0); index++)
            {
                if (Abilities[index, 0] != id) continue;
                string field = Abilities[index, 1];
                bool next = !data.GetBool(field);
                data.SetBool(field, next);
                if (Abilities[index, 2] != null) data.SetBool(Abilities[index, 2], next);
                // Shade Cloak upgrades Mothwing Cloak, so granting it grants the dash.
                if (next && field == "hasShadowDash") { data.SetBool("hasDash", true); data.SetBool("canDash", true); }
                return Text(field + " " + (next ? "on" : "off"));
            }
            return TweakActionResult.Fail("No Hollow Knight cheat command exists for " + id + ".");
        }
    }
}
#endif
