#if (UNITY_ANDROID && !UNITY_EDITOR) || HOLLOW_KNIGHT_GAMEPLAY_TESTS
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// Charms that work without a notch and without being owned: INNATE COMPASS, GEO MAGNET and the
    /// ACTIVE CHARMS rows, Hollow Knight's side of Silksong's ACTIVE TOOLS. The game asks for a charm
    /// by its equipped flag, so the charm is worn at no cost while its row is on. Nothing of that
    /// reaches the save: <see cref="Clean"/> writes what was there before into the copy that is saved.
    /// </summary>
    internal static class HollowKnightInnateCharms
    {
        const int Compass = 2, GatheringSwarm = 1, FragileGreed = 24, FragileStrength = 25, Glory = 26;

        static readonly Dictionary<string, int> Rows = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "active_steady_body", 14 }, { "active_fragile_strength", FragileStrength }, { "active_spell_twister", 33 },
            { "active_dashmaster", 31 }, { "active_dream_wielder", 30 }, { "active_sprintmaster", 37 },
            { "active_fragile_greed", FragileGreed }, { "active_longnail", 18 }, { "active_nailmasters_glory", Glory },
            { "active_quick_slash", 32 }, { "active_soul_catcher", 20 }, { "active_baldur_shell", 5 },
        };

        // Not worn like the others: that would need Grimmchild's story to have ended with its banishment.
        const string CarefreeMelody = "active_carefree_melody";

        /// <summary>What a charm was before its row took it.</summary>
        sealed class Before { public int Cost; public bool Broken, Worn; }

        static readonly Dictionary<int, Before> Held = new Dictionary<int, Before>();
        static readonly HashSet<int> Wanted = new HashSet<int>();
        static readonly FieldInfo NailChargeTime =
            typeof(global::HeroController).GetField("nailChargeTime", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        static bool _carefree;
        static global::HeroController _carefreeHero;
        static float _nextLook;

        public static bool Any => Held.Count != 0;

        /// <summary>Worn only because of a row, so neither the player's choice nor part of a preset.</summary>
        public static bool IsForced(int charm)
        {
            Before before;
            return Held.TryGetValue(charm, out before) && !before.Worn;
        }

        /// <summary>The notch cost without a row, for whoever changes the costs of all charms.</summary>
        public static int TrueCost(global::PlayerData player, int charm)
        {
            Before before;
            return Held.TryGetValue(charm, out before) ? before.Cost : Cost(player, charm);
        }

        public static void SetCompass(bool on) { Want(Compass, on); }
        public static void SetMagnet(bool on) { Want(GatheringSwarm, on); }

        public static void Set(string row, bool on)
        {
            int charm;
            if (row == CarefreeMelody) { _carefree = on; if (!on) ReleaseCarefree(); }
            else if (Rows.TryGetValue(row, out charm)) Want(charm, on);
            else throw new ArgumentException("Unknown always-active charm row " + row + ".");
        }

        public static void AllOff()
        {
            foreach (int charm in Rows.Values) Want(charm, false);
            _carefree = false;
            ReleaseCarefree();
        }

        static void Want(int charm, bool on)
        {
            if (on ? Wanted.Add(charm) : Wanted.Remove(charm)) _nextLook = 0f;
        }

        /// <param name="freeCosts">The true costs while CHARM COSTS has set them all to nothing, or null.</param>
        public static void Tick(global::PlayerData player, int[] freeCosts)
        {
            MaintainCarefree(player);
            if (Time.unscaledTime < _nextLook) return;
            _nextLook = Time.unscaledTime + 0.25f;
            if (player.equippedCharms == null) return;
            bool changed = false;
            foreach (int charm in new List<int>(Held.Keys))
                if (!Wanted.Contains(charm)) { Release(player, charm, freeCosts); changed = true; }
            foreach (int charm in Wanted) changed |= Hold(player, charm, freeCosts);
            if (changed) Refresh(player);
        }

        static bool Hold(global::PlayerData player, int charm, int[] freeCosts)
        {
            bool worn = player.equippedCharms.Contains(charm), broken = IsBroken(player, charm);
            Before before;
            if (!Held.TryGetValue(charm, out before))
            {
                if (worn && !broken) return false;   // the player's own, and working
                before = new Before { Worn = worn, Broken = broken,
                    Cost = freeCosts != null ? freeCosts[charm - 1] : Cost(player, charm) };
                Held.Add(charm, before);
            }
            else if (worn && !broken && (before.Worn || Cost(player, charm) == 0)) return false;
            // Dying breaks a fragile charm. The player's own copy stays as it was before the row.
            if (broken) Put(player, "brokenCharm_" + charm, false);
            if (!before.Worn) Put(player, "charmCost_" + charm, 0);
            if (!worn) player.EquipCharm(charm);
            Put(player, "equippedCharm_" + charm, true);
            return true;
        }

        static void Release(global::PlayerData player, int charm, int[] freeCosts)
        {
            Before before = Held[charm];
            Held.Remove(charm);
            if (!before.Worn)
            {
                player.UnequipCharm(charm);
                Put(player, "equippedCharm_" + charm, false);
                Put(player, "charmCost_" + charm, freeCosts != null ? 0 : before.Cost);
            }
            if (IsFragile(charm)) Put(player, "brokenCharm_" + charm, before.Broken);
        }

        /// <summary>Gives everything back, before the save is left or replaced by a stored state.</summary>
        public static void ReleaseAll(global::PlayerData player, int[] freeCosts)
        {
            _nextLook = 0f;
            ReleaseCarefree();
            if (Held.Count == 0) return;
            foreach (int charm in new List<int>(Held.Keys)) Release(player, charm, freeCosts);
            Refresh(player);
        }

        /// <summary>Puts what was there before into the copy that is saved. Its list of charms must be its own.</summary>
        public static void Clean(global::PlayerData copy)
        {
            foreach (KeyValuePair<int, Before> held in Held)
            {
                int charm = held.Key;
                if (!held.Value.Worn)
                {
                    copy.equippedCharms.Remove(charm);
                    Put(copy, "equippedCharm_" + charm, false);
                    Put(copy, "charmCost_" + charm, held.Value.Cost);
                }
                if (IsFragile(charm)) Put(copy, "brokenCharm_" + charm, held.Value.Broken);
            }
        }

        // PlayerData.SetBool and its like write the save that is loaded now, whichever object they are
        // called on. After a change of saves that would be the wrong one, so the fields are used directly.
        static FieldInfo Field(string name) => typeof(global::PlayerData).GetField(name, BindingFlags.Instance | BindingFlags.Public);
        static void Put(global::PlayerData data, string name, object value) { Field(name).SetValue(data, value); }
        static int Cost(global::PlayerData data, int charm) => (int)Field("charmCost_" + charm).GetValue(data);

        static bool IsFragile(int charm) => charm == FragileGreed || charm == FragileStrength;

        static bool IsBroken(global::PlayerData player, int charm) =>
            (charm == FragileGreed && player.brokenCharm_24) || (charm == FragileStrength && player.brokenCharm_25);

        // What the game does when charms change, except HeroController.CharmUpdate: that also fills the
        // health up and takes Lifeblood away. Of the charms here it only matters to Nailmaster's Glory.
        static void Refresh(global::PlayerData player)
        {
            player.CalculateNotchesUsed();
            global::HeroController hero = global::HeroController.UnsafeInstance;
            if (hero == null) return;
            if (NailChargeTime != null)
                NailChargeTime.SetValue(hero, player.equippedCharm_26 ? hero.NAIL_CHARGE_TIME_CHARM : hero.NAIL_CHARGE_TIME_DEFAULT);
            PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
            PlayMakerFSM.BroadcastEvent("CHARM EQUIP CHECK");
        }

        static void MaintainCarefree(global::PlayerData player)
        {
            if (!_carefree) return;
            _carefreeHero = global::HeroController.UnsafeInstance;
            if (_carefreeHero != null) _carefreeHero.carefreeShieldEquipped = true;
        }

        static void ReleaseCarefree()
        {
            global::PlayerData player = global::PlayerData.instance;
            if (_carefreeHero != null && player != null)
                _carefreeHero.carefreeShieldEquipped = player.equippedCharm_40 && player.grimmChildLevel == 5;
            _carefreeHero = null;
        }

        public static string Report()
        {
            var held = new List<string>();
            foreach (KeyValuePair<int, Before> one in Held)
                held.Add(one.Key + (one.Value.Worn ? "(own)" : "") + (one.Value.Broken ? "(broken)" : ""));
            return "innateCharms=[" + string.Join(",", held.ToArray()) + "] carefree=" + (_carefreeHero != null);
        }
    }
}
#endif
