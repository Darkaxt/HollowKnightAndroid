using System;
using System.Collections.Generic;
using DualSouls.Mods;

namespace DualSouls.Mods.HollowKnight
{
    public enum HollowKnightDamageMode { NoMaskLoss, PreventDeath, Invincible }
    public enum HollowKnightFlashMode { Soft, Vanilla, Off }

    public interface IHollowKnightTweakApi
    {
        bool IsReady { get; }
        bool IsHookAvailable(string id);
        void CaptureBaseline();
        void RestoreBaseline();
        void OpenSkins();
        void SetRunSpeedMultiplier(float multiplier);
        void RestoreRunSpeed();
        void SetFastTransitions(bool enabled);
        void SetAutoMap(bool enabled);
        void SetInnateCompass(bool enabled);
        void OpenBenchTeleport(long operationToken);
        void SetSecretRadar(bool enabled);
        void SetNailDamageMultiplier(int multiplier);
        void RestoreNailDamage();
        void SetDamageMode(HollowKnightDamageMode mode);
        void RestoreDamageMode();
        void SetDamageCap(bool enabled);
        void SetOneHitKills(OneHitMode mode);
        void RestoreOneHitKills();
        void SetUnlimitedSoul(bool enabled);
        void RestoreUnlimitedSoul();
        void SetEnemyHealthBars(bool enabled);
        void SetDamageNumbers(bool enabled);
        void SetBossRetry(bool enabled);
        void SetEquipAnywhere(bool enabled);
        void SetCharmCostsFree(bool enabled);
        void SetUnlimitedNotches(bool enabled);
        void SetStateSlot(int slot);
        void SaveState();
        void LoadState(long operationToken);
        void DeleteState();
        void SetGeoMagnet(bool enabled);
        void SetKeepGeoOnDeath(bool enabled);
        void SetJournalOneKill(bool enabled);
        void SetGeoMultiplier(int multiplier);
        void SetLifebloodFlash(HollowKnightFlashMode mode);
        void TickGameplay();
        void SetCheatChoice(string id, string value);
        TweakActionResult RunCheatCommand(string id);
        TweakActionResult Readback(string id);
        IReadOnlyList<TweakAdapterCompletion> DrainCompletedOperations();
    }

    public sealed class HollowKnightTweakAdapter : ITweakAdapter, ITweakOperationAdapter
    {
        // #25 Nexus mod 19 parity rows; declared before Rows, which fills it.
        static readonly HashSet<string> CheatIds = new HashSet<string>(StringComparer.Ordinal);

        static readonly IReadOnlyList<TweakDescriptor> Rows = Array.AsReadOnly(new[]
        {
            Row("run_speed", "run_speed", TweakControlKind.Choice, "WORLD", "RUN SPEED", "Choose the Knight's normal, +25%, +50%, or +100% movement pace.", "vanilla", "vanilla", "plus_25", "plus_50", "plus_100"),
            Row("fast_transitions", "fast_transitions", TweakControlKind.Choice, "WORLD", "FAST TRANSITIONS", "Shorten supported scene transitions.", "off", "off", "on"),
            Row("auto_map", "auto_map", TweakControlKind.Choice, "WORLD", "AUTO MAP", "Reveal visited rooms on the map automatically.", "off", "off", "on"),
            Row("innate_compass", "innate_compass", TweakControlKind.Choice, "WORLD", "INNATE COMPASS", "Show the Knight on the map without requiring Wayward Compass.", "off", "off", "on"),
            Row("bench_teleport", "bench_teleport", TweakControlKind.Route, "WORLD", "BENCH TELEPORT", "Open the recorded-bench destination list.", "open", "open"),
            Row("secret_radar", "secret_radar", TweakControlKind.Choice, "WORLD", "SECRET RADAR", "Signal nearby secrets without changing progression.", "off", "off", "on"),
            Cheat("game_speed", TweakControlKind.Choice, "WORLD", "GAME SPEED", "Slow down or speed up gameplay. Pause and hit-stop keep their normal timing.", "vanilla", "vanilla", "x0_5", "x0_75", "x1_5", "x2"),
            Cheat("recall_slot", TweakControlKind.Choice, "WORLD", "RECALL SLOT", "Choose the recall point used by the two rows below.", "1", "1", "2", "3", "4", "5"),
            Cheat("mark_recall", TweakControlKind.Command, "WORLD", "MARK RECALL POINT", "Remember this room and the Knight's position in the selected slot.", "run", "run"),
            Cheat("recall", TweakControlKind.Command, "WORLD", "RECALL", "Return the Knight to the selected recall point. Health, items and progress stay as they are now.", "run", "run"),
            Row("nail_damage", "nail_damage", TweakControlKind.Choice, "COMBAT", "NAIL DAMAGE", "Multiply nail damage while preserving smith upgrades.", "x1", "x1", "x2", "x3", "x5"),
            Row("damage_received", "damage_taken", TweakControlKind.Choice, "COMBAT", "DAMAGE TAKEN", "Choose normal damage, keep masks, prevent death, or full invincibility.", "vanilla", "vanilla", "no_mask_loss", "prevent_death", "invincible"),
            Row("damage_cap", "damage_cap", TweakControlKind.Choice, "COMBAT", "DAMAGE CAP", "Limit damage received from a single hit.", "off", "off", "on"),
            Row("one_hit_kills", "one_hit_kills", TweakControlKind.Choice, "COMBAT", "ONE-HIT KILLS", "Defeat regular enemies in one hit, or bosses too.", "off", "off", "on", "bosses_too"),
            Row("unlimited_soul", "unlimited_soul", TweakControlKind.Choice, "COMBAT", "UNLIMITED SOUL", "Keep Soul available through the game's normal refill path.", "off", "off", "on"),
            Cheat("quick_attacks", TweakControlKind.Choice, "COMBAT", "QUICK ATTACKS", "Remove nail attack cooldowns.", "off", "off", "on"),
            Cheat("all_damage", TweakControlKind.Choice, "COMBAT", "ALL DAMAGE", "Multiply every hit you deal, spells and tools included. Stacks with nail damage.", "off", "off", "x2", "x3", "x5", "x10"),
            Cheat("health_regen", TweakControlKind.Choice, "ASSISTS", "HEALTH REGENERATION", "Restore one mask after a few seconds without taking damage.", "off", "off", "slow", "fast"),
            Cheat("dash_invincibility", TweakControlKind.Choice, "ASSISTS", "DASH INVINCIBILITY", "The regular dash passes through enemies and attacks, like the Shade Cloak.", "off", "off", "on"),
            Cheat("no_hazard_damage", TweakControlKind.Choice, "ASSISTS", "NO HAZARD DAMAGE", "Spikes, acid and other hazards still send you back to the last safe spot, but take no mask.", "off", "off", "on"),
            Cheat("easy_deliveries", TweakControlKind.Choice, "ASSISTS", "EASY DELIVERIES", "The Delicate Flower survives hits, the Stag and the Dreamgate. Dying still breaks it.", "off", "off", "on"),
            Row("health_bars", "enemy_health_bars", TweakControlKind.Choice, "ENCOUNTERS", "ENEMY HEALTH BARS", "Show a health bar over each enemy you hit. Bosses use BOSS HEALTH BARS.", "off", "off", "on"),
            Cheat("boss_health_bars", TweakControlKind.Choice, "ENCOUNTERS", "BOSS HEALTH BARS", "Show the name and health of bosses you hit in a bar along the bottom of the screen.", "off", "off", "on"),
            Row("damage_numbers", "damage_numbers", TweakControlKind.Choice, "ENCOUNTERS", "DAMAGE NUMBERS", "Show the damage of each of your hits.", "off", "off", "on"),
            Row("boss_retry", "boss_retry", TweakControlKind.Choice, "ENCOUNTERS", "BOSS RETRY", "Retry supported boss encounters from a safe checkpoint.", "off", "off", "on"),
            Cheat("rebirth_in_scene", TweakControlKind.Choice, "ENCOUNTERS", "REBIRTH IN SCENE", "After a death, return to the entrance of the room you died in instead of the last bench. Bosses keep BOSS RETRY.", "off", "off", "on"),
            Row("equip_anywhere", "equip_anywhere", TweakControlKind.Choice, "CHARMS", "EQUIP ANYWHERE", "Change charms away from benches through legal game actions.", "off", "off", "on"),
            Row("charm_costs", "charm_costs", TweakControlKind.Choice, "CHARMS", "CHARM COSTS", "Remove charm notch costs while enabled.", "vanilla", "vanilla", "free"),
            Row("unlimited_notches", "unlimited_notches", TweakControlKind.Choice, "CHARMS", "UNLIMITED NOTCHES", "Equip charms without the normal notch limit.", "off", "off", "on"),
            Row("state_slot", "state_slot", TweakControlKind.Choice, "SAVE STATES", "SLOT", "Choose the save-state slot used by the commands below.", "1", "1", "2", "3", "4", "5"),
            Row("save_to_slot", "save_to_slot", TweakControlKind.Command, "SAVE STATES", "SAVE TO SLOT", "Capture the current state in the selected slot.", "run", "run"),
            Row("load_from_slot", "load_from_slot", TweakControlKind.Command, "SAVE STATES", "LOAD FROM SLOT", "Restore the state stored in the selected slot.", "run", "run"),
            Row("delete_slot", "delete_slot", TweakControlKind.Command, "SAVE STATES", "DELETE SLOT", "Delete the state stored in the selected slot.", "run", "run"),
            Row("geo_magnet", "geo_magnet", TweakControlKind.Choice, "ECONOMY", "GEO MAGNET", "Collect nearby Geo without requiring Gathering Swarm.", "off", "off", "on"),
            Row("keep_geo_on_death", "keep_geo_on_death", TweakControlKind.Choice, "ECONOMY", "KEEP GEO ON DEATH", "Keep Geo through death without duplicate Shade awards.", "off", "off", "on"),
            Row("journal_one_kill", "journal_one_kill", TweakControlKind.Choice, "ECONOMY", "JOURNAL IN ONE KILL", "Complete eligible Hunter's Journal entries after one kill.", "off", "off", "on"),
            Row("geo_multiplier", "geo_multiplier", TweakControlKind.Choice, "ECONOMY", "GEO MULTIPLIER", "Multiply supported Geo awards.", "x1", "x1", "x2", "x3", "x5"),
            Cheat("add_geo", TweakControlKind.Command, "ECONOMY", "ADD 1000 GEO", "Add 1000 Geo now.", "run", "run"),
            Row("lifeblood_flash", "lifeblood_flash", TweakControlKind.Choice, "PRESENTATION", "LIFEBLOOD FLASH", "Use the original flash, a softened flash, or no flash.", "vanilla", "vanilla", "soft", "off"),
            Cheat("disable_vignette", TweakControlKind.Choice, "PRESENTATION", "DISABLE VIGNETTE", "Hide the dark vignette drawn around the Knight, so room edges and dark areas are easier to see.", "off", "off", "on"),
            Cheat("instant_dialogue", TweakControlKind.Choice, "PRESENTATION", "INSTANT DIALOGUE", "Show dialogue text immediately instead of printing it over time.", "off", "off", "on"),
            Cheat("disable_world_rumble", TweakControlKind.Choice, "PRESENTATION", "DISABLE WORLD RUMBLE", "Prevent ambient world rumble effects.", "off", "off", "on"),

            Cheat("infinite_air_jump", TweakControlKind.Choice, "PLAYER", "INFINITE AIR JUMP", "Jump again in mid-air as often as you like.", "off", "off", "on"),
            Cheat("noclip", TweakControlKind.Choice, "PLAYER", "NOCLIP FLIGHT", "Fly through walls in any direction with the movement input, taking no damage. Turning it off drops you where you are.", "off", "off", "on"),
            Cheat("no_dash_cooldown", TweakControlKind.Choice, "PLAYER", "NO DASH COOLDOWN", "Dash again straight away, including the Shade Cloak dash.", "off", "off", "on"),
            Cheat("refill_health", TweakControlKind.Command, "PLAYER", "REFILL HEALTH", "Restore all masks now.", "run", "run"),
            Cheat("max_health_up", TweakControlKind.Command, "PLAYER", "MAX HEALTH +1", "Permanently add one mask to this save.", "run", "run"),
            Cheat("max_health_down", TweakControlKind.Command, "PLAYER", "MAX HEALTH -1", "Permanently remove one mask from this save (minimum 1).", "run", "run"),
            Cheat("hero_colour", TweakControlKind.Choice, "PLAYER", "HERO COLOUR", "Tint the hero on top of the active skin. Rainbows cycle colours; random on death picks a new colour each death.", "off", "off", "red", "blue", "green", "purple", "gold", "fire", "ice", "shadow", "red_shadow", "gold_shadow", "rainbow_1", "rainbow_2", "random_on_death"),
            Cheat("scene_colour", TweakControlKind.Choice, "PLAYER", "SCENE COLOUR", "Tint the whole scene with the hero colour as well. Needs a hero colour.", "off", "off", "on"),

            Cheat("ability_double_jump", TweakControlKind.Command, "ABILITIES", "DOUBLE JUMP", "Grant or remove Monarch Wings on this save.", "run", "run"),
            Cheat("ability_dash", TweakControlKind.Command, "ABILITIES", "DASH", "Grant or remove Mothwing Cloak on this save.", "run", "run"),
            Cheat("ability_wall_jump", TweakControlKind.Command, "ABILITIES", "WALL JUMP", "Grant or remove Mantis Claw on this save.", "run", "run"),
            Cheat("ability_crystal_heart", TweakControlKind.Command, "ABILITIES", "CRYSTAL HEART", "Grant or remove Crystal Heart on this save.", "run", "run"),
            Cheat("ability_shade_cloak", TweakControlKind.Command, "ABILITIES", "SHADE CLOAK", "Grant or remove Shade Cloak on this save (granting adds the dash).", "run", "run"),
            Cheat("ability_ismas_tear", TweakControlKind.Command, "ABILITIES", "ISMA'S TEAR", "Grant or remove Isma's Tear on this save.", "run", "run"),
            Cheat("ability_dream_nail", TweakControlKind.Command, "ABILITIES", "DREAM NAIL", "Grant or remove the Dream Nail on this save.", "run", "run"),
            Cheat("ability_nail_arts", TweakControlKind.Command, "ABILITIES", "NAIL ARTS", "Grant or remove the three Nail Arts on this save.", "run", "run"),
            Cheat("ability_vengeful_spirit", TweakControlKind.Command, "ABILITIES", "VENGEFUL SPIRIT", "Step from none to Vengeful Spirit to Shade Soul on this save.", "run", "run"),
            Cheat("ability_desolate_dive", TweakControlKind.Command, "ABILITIES", "DESOLATE DIVE", "Step from none to Desolate Dive to Descending Dark on this save.", "run", "run"),
            Cheat("ability_howling_wraiths", TweakControlKind.Command, "ABILITIES", "HOWLING WRAITHS", "Step from none to Howling Wraiths to Abyss Shriek on this save.", "run", "run"),

            Cheat("active_steady_body", TweakControlKind.Choice, "ACTIVE CHARMS", "STEADY BODY", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_fragile_strength", TweakControlKind.Choice, "ACTIVE CHARMS", "FRAGILE STRENGTH", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_spell_twister", TweakControlKind.Choice, "ACTIVE CHARMS", "SPELL TWISTER", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_carefree_melody", TweakControlKind.Choice, "ACTIVE CHARMS", "CAREFREE MELODY", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_dashmaster", TweakControlKind.Choice, "ACTIVE CHARMS", "DASHMASTER", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_dream_wielder", TweakControlKind.Choice, "ACTIVE CHARMS", "DREAM WIELDER", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_sprintmaster", TweakControlKind.Choice, "ACTIVE CHARMS", "SPRINTMASTER", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_fragile_greed", TweakControlKind.Choice, "ACTIVE CHARMS", "FRAGILE GREED", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_longnail", TweakControlKind.Choice, "ACTIVE CHARMS", "LONGNAIL", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_nailmasters_glory", TweakControlKind.Choice, "ACTIVE CHARMS", "NAILMASTER'S GLORY", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_quick_slash", TweakControlKind.Choice, "ACTIVE CHARMS", "QUICK SLASH", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_soul_catcher", TweakControlKind.Choice, "ACTIVE CHARMS", "SOUL CATCHER", "Keep this Charm active without equipping it.", "off", "off", "on"),
            Cheat("active_baldur_shell", TweakControlKind.Choice, "ACTIVE CHARMS", "BALDUR SHELL", "Keep this Charm active without equipping it.", "off", "off", "on"),

            Cheat("unlock_stags", TweakControlKind.Command, "UNLOCKS", "UNLOCK ALL STAGS", "Permanently open every Stag Station on this save.", "run", "run"),
            Cheat("unlock_maps", TweakControlKind.Command, "UNLOCKS", "UNLOCK ALL MAPS", "Permanently add every area map to this save.", "run", "run"),
            Cheat("unlock_all_charms", TweakControlKind.Command, "UNLOCKS", "UNLOCK ALL CHARMS", "Permanently add all 40 charms. Fragile charms are repaired, Kingsoul is whole and Grimmchild starts at level 1.", "run", "run"),
            Cheat("max_collectables", TweakControlKind.Command, "UNLOCKS", "FILL COLLECTABLES", "Add up to 99 of every countable item: relics, Simple Keys, Rancid Eggs, Pale Ore and Essence. Can affect quests.", "run", "run"),
            Cheat("unlock_extra_modes", TweakControlKind.Command, "UNLOCKS", "UNLOCK EXTRA MODES", "Unlock Steel Soul and Godseeker mode on the title screen, through the game's own records.", "run", "run"),

            Cheat("picker_amount", TweakControlKind.Choice, "ITEM PICKER", "PICKER AMOUNT", "How many the picker rows below add, take or set.", "1", "1", "5", "10", "50", "99"),
            Cheat("item_prev", TweakControlKind.Command, "ITEM PICKER", "PREVIOUS ITEM", "Select the previous countable item and show how many you own.", "run", "run"),
            Cheat("item_next", TweakControlKind.Command, "ITEM PICKER", "NEXT ITEM", "Select the next countable item and show how many you own.", "run", "run"),
            Cheat("item_add", TweakControlKind.Command, "ITEM PICKER", "ADD AMOUNT", "Add PICKER AMOUNT of the selected item to this save.", "run", "run"),
            Cheat("item_take", TweakControlKind.Command, "ITEM PICKER", "TAKE AMOUNT", "Take PICKER AMOUNT of the selected item from this save.", "run", "run"),
            Cheat("item_set", TweakControlKind.Command, "ITEM PICKER", "SET TO AMOUNT", "Set the selected item to exactly PICKER AMOUNT on this save.", "run", "run"),
            Cheat("charm_prev", TweakControlKind.Command, "ITEM PICKER", "PREVIOUS CHARM", "Select the previous charm and show its state.", "run", "run"),
            Cheat("charm_next", TweakControlKind.Command, "ITEM PICKER", "NEXT CHARM", "Select the next charm and show its state.", "run", "run"),
            Cheat("charm_unlock", TweakControlKind.Command, "ITEM PICKER", "UNLOCK CHARM", "Permanently unlock the selected charm, or repair it if it is broken.", "run", "run"),

            Cheat("award_all_achievements", TweakControlKind.Command, "ACHIEVEMENTS", "UNLOCK ALL ACHIEVEMENTS", "Unlock every achievement on this device.", "run", "run"),
            Cheat("reset_achievements", TweakControlKind.Command, "ACHIEVEMENTS", "RESET ACHIEVEMENTS", "Lock every achievement on this device again.", "run", "run"),
            Cheat("achievement_prev", TweakControlKind.Command, "ACHIEVEMENTS", "PREVIOUS ACHIEVEMENT", "Select the previous achievement and show whether it is unlocked.", "run", "run"),
            Cheat("achievement_next", TweakControlKind.Command, "ACHIEVEMENTS", "NEXT ACHIEVEMENT", "Select the next achievement and show whether it is unlocked.", "run", "run"),
            Cheat("achievement_award", TweakControlKind.Command, "ACHIEVEMENTS", "UNLOCK SELECTED", "Unlock the selected achievement on this device.", "run", "run"),
            Cheat("achievement_popups", TweakControlKind.Command, "ACHIEVEMENTS", "TOGGLE ACHIEVEMENT POPUPS", "Turn the game's own achievement popups on or off.", "run", "run"),
        });

        readonly struct PendingChoice
        {
            public PendingChoice(string id, long operationToken)
            {
                Id = id;
                OperationToken = operationToken;
            }

            public string Id { get; }
            public long OperationToken { get; }
        }

        readonly IHollowKnightTweakApi _api;
        readonly IReadOnlyList<TweakDescriptor> _rows;
        readonly List<PendingChoice> _pendingChoiceReadbacks = new List<PendingChoice>();
        long _nextOperationToken;
        public HollowKnightTweakAdapter(IHollowKnightTweakApi api)
        {
            _api = api ?? throw new ArgumentNullException(nameof(api));
            var rows = new TweakDescriptor[Rows.Count];
            for (int index = 0; index < rows.Length; index++)
            {
                TweakDescriptor row = Rows[index];
                rows[index] = _api.IsHookAvailable(row.Id) ? row : TweakDescriptor.Unavailable(
                    row.Id, row.ContractId, row.ControlKind, row.Group, row.Title,
                    row.Description, row.DefaultValue, row.Values,
                    "The required Hollow Knight native gameplay weave is unavailable.");
            }
            _rows = Array.AsReadOnly(rows);
        }
        public string GameId => "hollow-knight";
        public IReadOnlyList<TweakDescriptor> Descriptors => _rows;
        public void CaptureBaseline() => _api.CaptureBaseline();
        public void RestoreBaseline()
        {
            _pendingChoiceReadbacks.Clear();
            _api.RestoreBaseline();
        }
        public void Tick() => _api.TickGameplay();
        public TweakActionResult Readback(string id) => _api.Readback(id);

        public IReadOnlyList<TweakAdapterCompletion> TickWithOutcomes()
        {
            _api.TickGameplay();
            IReadOnlyList<TweakAdapterCompletion> runtime =
                _api.DrainCompletedOperations() ?? Array.Empty<TweakAdapterCompletion>();
            int completionCount = runtime.Count + _pendingChoiceReadbacks.Count;
            if (completionCount == 0)
                return Array.Empty<TweakAdapterCompletion>();

            var completed = new TweakAdapterCompletion[completionCount];
            int completedIndex = 0;
            for (int index = 0; index < runtime.Count; index++)
                completed[completedIndex++] = runtime[index];

            for (int index = 0; index < _pendingChoiceReadbacks.Count; index++)
            {
                PendingChoice pending = _pendingChoiceReadbacks[index];
                TweakActionResult readback = _api.Readback(pending.Id);
                if (readback.Pending)
                    readback = TweakActionResult.Fail(
                        "Hollow Knight runtime readback is still pending for " + pending.Id + ".");
                completed[completedIndex++] = new TweakAdapterCompletion(
                    pending.Id,
                    pending.OperationToken,
                    readback);
            }
            _pendingChoiceReadbacks.Clear();
            return completed;
        }

        public TweakActionResult Apply(string id, string value)
        {
            TweakDescriptor row = Find(id);
            if (row == null) return TweakActionResult.Fail("Unknown Hollow Knight tweak: " + id);
            if (!row.IsAvailable) return TweakActionResult.Fail(
                row.Title + " is currently unavailable: " + row.UnavailableReason);
            if (!row.Allows(value)) return TweakActionResult.Fail("Unsupported value for " + id + ": " + value);
            if (!_api.IsReady) return TweakActionResult.Fail("Hollow Knight tweak API is not ready for " + id + ".");
            long operationToken = row.ControlKind == TweakControlKind.Choice ||
                                  row.ControlKind == TweakControlKind.Route ||
                                  id == "load_from_slot"
                ? NextOperationToken()
                : 0;
            try
            {
                switch (id)
                {
                    case "run_speed":
                        if (value == "vanilla") _api.RestoreRunSpeed();
                        else _api.SetRunSpeedMultiplier(value == "plus_25" ? 1.25f : value == "plus_100" ? 2f : 1.5f);
                        break;
                    case "fast_transitions": _api.SetFastTransitions(On(value)); break;
                    case "auto_map": _api.SetAutoMap(On(value)); break;
                    case "innate_compass": _api.SetInnateCompass(On(value)); break;
                    case "bench_teleport": _api.OpenBenchTeleport(operationToken); break;
                    case "secret_radar": _api.SetSecretRadar(On(value)); break;
                    case "nail_damage":
                        if (value == "x1") _api.RestoreNailDamage(); else _api.SetNailDamageMultiplier(Multiplier(value));
                        break;
                    case "damage_received":
                        if (value == "vanilla") _api.RestoreDamageMode();
                        else _api.SetDamageMode(value == "no_mask_loss" ? HollowKnightDamageMode.NoMaskLoss :
                                                 value == "prevent_death" ? HollowKnightDamageMode.PreventDeath : HollowKnightDamageMode.Invincible);
                        break;
                    case "damage_cap": _api.SetDamageCap(On(value)); break;
                    case "one_hit_kills": if (value != "off") _api.SetOneHitKills(OneHitKills.Parse(value)); else _api.RestoreOneHitKills(); break;
                    case "unlimited_soul": if (On(value)) _api.SetUnlimitedSoul(true); else _api.RestoreUnlimitedSoul(); break;
                    case "health_bars": _api.SetEnemyHealthBars(On(value)); break;
                    case "damage_numbers": _api.SetDamageNumbers(On(value)); break;
                    case "boss_retry": _api.SetBossRetry(On(value)); break;
                    case "equip_anywhere": _api.SetEquipAnywhere(On(value)); break;
                    case "charm_costs": _api.SetCharmCostsFree(value == "free"); break;
                    case "unlimited_notches": _api.SetUnlimitedNotches(On(value)); break;
                    case "state_slot": _api.SetStateSlot(int.Parse(value, System.Globalization.CultureInfo.InvariantCulture)); break;
                    case "save_to_slot": _api.SaveState(); break;
                    case "load_from_slot": _api.LoadState(operationToken); break;
                    case "delete_slot": _api.DeleteState(); break;
                    case "geo_magnet": _api.SetGeoMagnet(On(value)); break;
                    case "keep_geo_on_death": _api.SetKeepGeoOnDeath(On(value)); break;
                    case "journal_one_kill": _api.SetJournalOneKill(On(value)); break;
                    case "geo_multiplier": _api.SetGeoMultiplier(Multiplier(value)); break;
                    case "lifeblood_flash": _api.SetLifebloodFlash(value == "soft" ? HollowKnightFlashMode.Soft : value == "off" ? HollowKnightFlashMode.Off : HollowKnightFlashMode.Vanilla); break;
                    default:
                        if (!CheatIds.Contains(id)) return TweakActionResult.Fail("No Hollow Knight dispatch exists for " + id + ".");
                        if (row.ControlKind == TweakControlKind.Command) return _api.RunCheatCommand(id);
                        _api.SetCheatChoice(id, value);
                        break;
                }
                if (row.ControlKind == TweakControlKind.Choice)
                {
                    _pendingChoiceReadbacks.Add(new PendingChoice(id, operationToken));
                    return TweakActionResult.PendingResult(operationToken);
                }
                if (id == "load_from_slot" || row.ControlKind == TweakControlKind.Route)
                    return TweakActionResult.PendingResult(operationToken);
                return _api.Readback(id);
            }
            catch (Exception e) { return TweakActionResult.Fail("Hollow Knight rejected " + id + ": " + e.Message); }
        }

        long NextOperationToken()
        {
            _nextOperationToken++;
            if (_nextOperationToken <= 0) _nextOperationToken = 1;
            return _nextOperationToken;
        }

        static bool On(string value) => value == "on";
        static int Multiplier(string value) => value == "x2" ? 2 : value == "x3" ? 3 : value == "x5" ? 5 : 1;
        static TweakDescriptor Cheat(string id, TweakControlKind kind, string group, string title, string description, string defaultValue, params string[] values)
        {
            CheatIds.Add(id);
            return Row(id, id, kind, group, title, description, defaultValue, values);
        }
        static TweakDescriptor Row(string id, string contract, TweakControlKind kind, string group, string title, string description, string defaultValue, params string[] values) =>
            new TweakDescriptor(id, contract, kind, group, title, description, defaultValue, values);
        TweakDescriptor Find(string id)
        {
            for (int i = 0; i < _rows.Count; i++) if (_rows[i].Id == id) return _rows[i];
            return null;
        }
    }
}
