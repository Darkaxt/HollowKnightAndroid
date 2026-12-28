#if (UNITY_ANDROID && !UNITY_EDITOR) || HOLLOW_KNIGHT_GAMEPLAY_TESTS
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// Charms that work without a notch and without being owned: INNATE COMPASS, GEO MAGNET and the
    /// ACTIVE CHARMS rows, Hollow Knight's side of Silksong's ACTIVE TOOLS. The game asks for the effect
    /// of a charm by its equipped flag, and keeps what the player wears in the list equippedCharms. A row
    /// only sets the flag, so the list stays the player's own choice for the save, the presets and the
    /// lower page. Whoever changes that choice calls <see cref="ReleaseAll"/> first, and so does the
    /// game's own Charms page while it is open: the choice is then made with the true costs and state,
    /// and the row takes the charm again afterwards.
    /// </summary>
    internal static class HollowKnightInnateCharms
    {
        const int Compass = 2, GatheringSwarm = 1, FragileHeart = 23, FragileGreed = 24, FragileStrength = 25, Glory = 26;

        static readonly Dictionary<string, int> Rows = new Dictionary<string, int>(StringComparer.Ordinal)
        {
            { "active_steady_body", 14 }, { "active_fragile_strength", FragileStrength }, { "active_spell_twister", 33 },
            { "active_dashmaster", 31 }, { "active_dream_wielder", 30 }, { "active_sprintmaster", 37 },
            { "active_fragile_greed", FragileGreed }, { "active_longnail", 18 }, { "active_nailmasters_glory", Glory },
            { "active_quick_slash", 32 }, { "active_soul_catcher", 20 }, { "active_baldur_shell", 5 },
        };

        // Not worn like the others: that would need Grimmchild's story to have ended with its banishment.
        const string CarefreeMelody = "active_carefree_melody";

        /// <summary>What the save says about a charm while its row holds it.</summary>
        sealed class Before { public int Cost; public bool Broken; }

        static readonly Dictionary<int, Before> Held = new Dictionary<int, Before>();
        static readonly HashSet<int> Wanted = new HashSet<int>();
        static readonly FieldInfo NailChargeTime =
            typeof(global::HeroController).GetField("nailChargeTime", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
        static bool _carefree;
        static global::HeroController _carefreeHero;
        static float _nextLook;
        static bool _pageOpen;

        public static bool Any => Held.Count != 0;

        /// <summary>It works only because of a row: the player does not wear it.</summary>
        public static bool IsForced(global::PlayerData player, int charm) =>
            Held.ContainsKey(charm) && !player.equippedCharms.Contains(charm);

        /// <summary>The notch cost without a row, for whoever changes the costs of all charms.</summary>
        public static int TrueCost(global::PlayerData player, int charm)
        {
            Before before;
            return Held.TryGetValue(charm, out before) ? before.Cost : Cost(player, charm);
        }

        /// <summary>The notch cost to show: the true one, or none while CHARM COSTS is free.</summary>
        public static int ShownCost(global::PlayerData player, int charm) =>
            HollowKnightCharmCosts.Free ? 0 : TrueCost(player, charm);

        /// <summary>Whether a fragile charm is broken by the save, also while its row makes it work.</summary>
        public static bool IsBroken(global::PlayerData player, int charm)
        {
            Before before;
            return Held.TryGetValue(charm, out before) ? StillBroken(player, charm, before) : LooksBroken(player, charm);
        }

        /// <summary>A repair that is meant to last, also after the row is switched off.</summary>
        public static void Repair(global::PlayerData player, int charm)
        {
            Before before;
            if (Held.TryGetValue(charm, out before)) before.Broken = false;
            if (LooksBroken(player, charm)) Put(player, "brokenCharm_" + charm, false);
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

        /// <param name="pageOpen">The game's own Charms page is in front: it shows and changes the player's choice.</param>
        /// <returns>True when a charm was put on or taken off.</returns>
        public static bool Tick(global::PlayerData player, bool pageOpen)
        {
            MaintainCarefree(player);
            if (pageOpen != _pageOpen) { _pageOpen = pageOpen; _nextLook = 0f; }
            if (Time.unscaledTime < _nextLook) return false;
            _nextLook = Time.unscaledTime + 0.25f;
            if (player.equippedCharms == null) return false;
            bool changed = false;
            foreach (int charm in new List<int>(Held.Keys))
                if (pageOpen || !Wanted.Contains(charm)) { Release(player, charm); changed = true; }
            if (!pageOpen)
                foreach (int charm in Wanted) changed |= Hold(player, charm);
            if (changed) Refresh(player);
            return changed;
        }

        static bool Hold(global::PlayerData player, int charm)
        {
            bool chosen = player.equippedCharms.Contains(charm), broken = LooksBroken(player, charm);
            bool working = (bool)Field("equippedCharm_" + charm).GetValue(player) && !broken;
            Before before;
            if (!Held.TryGetValue(charm, out before))
            {
                if (chosen && working) return false;   // the player's own
                before = new Before { Broken = broken, Cost = HollowKnightCharmCosts.Of(player, charm) };
                Held.Add(charm, before);
            }
            else if (chosen && !StillBroken(player, charm, before))
            {
                Release(player, charm);   // the player wears it himself now
                return true;
            }
            int cost = chosen && !HollowKnightCharmCosts.Free ? before.Cost : 0;
            if (working && Cost(player, charm) == cost) return false;
            // Dying breaks a fragile charm. The player's own copy stays as it was before the row.
            if (broken) Put(player, "brokenCharm_" + charm, false);
            Put(player, "charmCost_" + charm, cost);
            Put(player, "equippedCharm_" + charm, true);
            return true;
        }

        static void Release(global::PlayerData player, int charm)
        {
            Before before = Held[charm];
            Restore(player, charm, before, HollowKnightCharmCosts.Free ? 0 : before.Cost);
            Held.Remove(charm);
        }

        /// <summary>The equipped flag by the player's own list, and the true cost and state.</summary>
        static void Restore(global::PlayerData data, int charm, Before before, int cost)
        {
            Put(data, "equippedCharm_" + charm, data.equippedCharms.Contains(charm));
            Put(data, "charmCost_" + charm, cost);
            if (IsFragile(charm)) Put(data, "brokenCharm_" + charm, StillBroken(data, charm, before));
        }

        /// <summary>
        /// Gives everything back: before the save is left or replaced by a stored state, and before the
        /// player's choice of charms is changed. A row that is still on takes its charm again at the next look.
        /// </summary>
        public static void ReleaseAll(global::PlayerData player)
        {
            _nextLook = 0f;
            ReleaseCarefree();
            if (Held.Count == 0) return;
            foreach (int charm in new List<int>(Held.Keys)) Release(player, charm);
            Refresh(player);
        }

        /// <summary>Puts what the save says into the copy that is saved. Its list of charms is only read.</summary>
        public static void Clean(global::PlayerData copy)
        {
            foreach (KeyValuePair<int, Before> held in Held) Restore(copy, held.Key, held.Value, held.Value.Cost);
        }

        // PlayerData.SetBool and its like write the save that is loaded now, whichever object they are
        // called on. After a change of saves that would be the wrong one, so the fields are used directly.
        static FieldInfo Field(string name) => typeof(global::PlayerData).GetField(name, BindingFlags.Instance | BindingFlags.Public);
        internal static void Put(global::PlayerData data, string name, object value) { Field(name).SetValue(data, value); }
        internal static int Cost(global::PlayerData data, int charm) => (int)Field("charmCost_" + charm).GetValue(data);

        static bool IsFragile(int charm) => charm == FragileGreed || charm == FragileStrength;

        static bool LooksBroken(global::PlayerData player, int charm) =>
            charm >= FragileHeart && charm <= FragileStrength && (bool)Field("brokenCharm_" + charm).GetValue(player);

        // Divine makes a fragile charm unbreakable, which mends it as well.
        static bool StillBroken(global::PlayerData player, int charm, Before before) => before.Broken &&
            !(charm == FragileGreed ? player.fragileGreed_unbreakable : charm == FragileStrength && player.fragileStrength_unbreakable);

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
                held.Add(one.Key + (one.Value.Broken ? "(broken)" : ""));
            return "innateCharms=[" + string.Join(",", held.ToArray()) + "] carefree=" + (_carefreeHero != null);
        }
    }
}
#endif
