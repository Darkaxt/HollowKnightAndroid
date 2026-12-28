#if UNITY_ANDROID && !UNITY_EDITOR
using System;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// #25 Hollow Knight backport of mod 19's collectable picker. PREVIOUS/NEXT ITEM
    /// step through the countable inventory items; ADD/TAKE/SET apply PICKER AMOUNT
    /// to the selection as a saved edit, within each item's own limit. The charm rows are
    /// what Silksong's picker does with one Tool at a time.
    /// </summary>
    internal sealed class HollowKnightItemPicker
    {
        public const string AmountId = "picker_amount";
        const string Notches = "charmSlots";
        public static readonly string[] Amounts = { "1", "5", "10", "50", "99" };

        // Display name, count field, "found" flag that shows it in the inventory, limit.
        static readonly object[][] Items =
        {
            new object[] { "Wanderer's Journal", "trinket1", "foundTrinket1", 99 },
            new object[] { "Hallownest Seal", "trinket2", "foundTrinket2", 99 },
            new object[] { "King's Idol", "trinket3", "foundTrinket3", 99 },
            new object[] { "Arcane Egg", "trinket4", "foundTrinket4", 99 },
            new object[] { "Simple Key", "simpleKeys", null, 99 },
            new object[] { "Rancid Egg", "rancidEggs", null, 99 },
            new object[] { "Pale Ore", "ore", null, 99 },
            new object[] { "Essence", "dreamOrbs", null, 9999 },
            new object[] { "Charm Notches", Notches, null, 11 },
        };

        int _item = -1, _charm, _amount = 1;

        public static bool IsCommand(string id) =>
            id == "item_prev" || id == "item_next" || id == "item_add" || id == "item_take" || id == "item_set" ||
            id == "charm_prev" || id == "charm_next" || id == "charm_unlock";

        public void SetAmount(string value)
        {
            int amount;
            if (Array.IndexOf(Amounts, value) < 0 || !int.TryParse(value, out amount))
                throw new ArgumentException("Unknown picker amount: " + value);
            _amount = amount;
        }

        public void RestoreAll() => _amount = 1;

        public TweakActionResult Run(string id, global::PlayerData data)
        {
            if (id.StartsWith("charm_", StringComparison.Ordinal)) return RunCharm(id, data);
            if (id == "item_prev" || id == "item_next")
            {
                int step = id == "item_next" ? 1 : -1;
                _item = _item < 0 ? (step > 0 ? 0 : Items.Length - 1) : ((_item + step) % Items.Length + Items.Length) % Items.Length;
                object[] entry = Items[_item];
                return Text((_item + 1) + "/" + Items.Length + " " + entry[0] + ": " + Count((string)entry[1], data) + " owned");
            }
            if (_item < 0) return TweakActionResult.Fail("Pick an item first with NEXT ITEM.");
            object[] item = Items[_item];
            string field = (string)item[1];
            int limit = (int)item[3];
            int before = Count(field, data);
            int target = id == "item_add" ? before + _amount : id == "item_take" ? before - _amount : _amount;
            target = Math.Max(0, Math.Min(limit, target));
            if (field == Notches) HollowKnightNotches.Set(data, target);
            else data.SetInt(field, target);
            if (target > 0 && item[2] != null) data.SetBool((string)item[2], true);
            return Text(item[0] + ": " + before + " to " + target);
        }

        // By the save, also while UNLIMITED NOTCHES shows the game 99.
        static int Count(string field, global::PlayerData data) =>
            field == Notches ? HollowKnightNotches.Of(data) : data.GetInt(field);

        const int Charms = 40;

        TweakActionResult RunCharm(string id, global::PlayerData data)
        {
            if (id == "charm_unlock")
            {
                if (_charm == 0) return TweakActionResult.Fail("Pick a charm first with NEXT CHARM.");
                bool was = data.GetBool("gotCharm_" + _charm), broken = IsBroken(_charm, data);
                UnlockCharm(_charm, data);
                return Text(CharmName(data) + (!was ? " unlocked" : broken ? " repaired" : " was already unlocked"));
            }
            int step = id == "charm_next" ? 1 : -1;
            _charm = _charm == 0 ? (step > 0 ? 1 : Charms) : (_charm - 1 + step + Charms) % Charms + 1;
            return Text(_charm + "/" + Charms + " " + CharmName(data) + ": " + (!data.GetBool("gotCharm_" + _charm) ? "locked" :
                IsBroken(_charm, data) ? "broken" : data.equippedCharms != null && data.equippedCharms.Contains(_charm) ? "equipped" : "unlocked"));
        }

        string CharmName(global::PlayerData data) => HollowKnightPatches.Lower.HkCharmsScreen.CharmName(_charm, data);

        // By the save: a row of ACTIVE CHARMS makes a broken charm work without mending it.
        static bool IsBroken(int charm, global::PlayerData data) => HollowKnightInnateCharms.IsBroken(data, charm);

        /// <summary>Adds one charm, whole. True when it was not owned before.</summary>
        public static bool UnlockCharm(int charm, global::PlayerData data)
        {
            bool added = !data.GetBool("gotCharm_" + charm);
            if (added)
            {
                data.SetBool("gotCharm_" + charm, true);
                data.SetBool("newCharm_" + charm, true);
            }
            HollowKnightInnateCharms.Repair(data, charm);
            // Charm icons read these states: Kingsoul whole (not Void Heart) and
            // Grimmchild at its first level, so both quests continue from there.
            if (charm == 36 && data.royalCharmState < 3) data.SetInt("royalCharmState", 3);
            if (charm == 40 && data.grimmChildLevel < 1) data.SetInt("grimmChildLevel", 1);
            if (!data.hasCharm) data.SetBool("hasCharm", true);
            data.CountCharms();
            return added;
        }

        // FILL COLLECTABLES: up to 99 more of every countable item, within each item's own
        // limit, as Silksong's row does with Collect(99). Charm Notches are progression,
        // not a collectable, so they are left alone. Returns how many items changed.
        public static int FillAll(global::PlayerData data)
        {
            int filled = 0;
            foreach (object[] item in Items)
            {
                string field = (string)item[1];
                if (field == Notches) continue;
                int limit = (int)item[3];
                int before = data.GetInt(field);
                if (before >= limit) continue;
                data.SetInt(field, Math.Min(limit, before + 99));
                if (item[2] != null) data.SetBool((string)item[2], true);
                filled++;
            }
            return filled;
        }

        static TweakActionResult Text(string value) => TweakActionResult.Ok(TweakReadback.Text(value));
    }
}
#endif
