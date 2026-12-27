// DsLoadoutActions -- what the loadout screen can do to the thing under the
// cursor: change crest, equip, unequip, unlock a socket, change the lure. The
// screen itself (layout, drawing, the crest picker) is DsLoadoutScreen.cs.

#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public partial class DsLoadoutScreen
{
    // ── EQUIP / UNEQUIP ─────────────────────────────────────────────────────

    /// <summary>
    /// Offer what can be done to the thing under the cursor.
    ///
    /// That is the game's own rule -- InventoryItemToolManager.CanChangeEquips
    /// is `playerData.atBench` with a cheat override -- and the v3 notes ask for
    /// the button to be absent rather than greyed when it does not apply. This
    /// differs from USE on the Inventory tab deliberately: a consumable you
    /// cannot drink yet is still a consumable, and saying so is useful, while a
    /// tool away from a bench is simply not something the panel can act on.
    ///
    /// UNLOCK is the one exception, because it is one in the game too:
    /// InventoryToolCrestSlot.Submit answers a LOCKED socket and returns before
    /// it ever reaches CanChangeEquips, so opening a socket with a Memory
    /// Locket is something the player can do anywhere. Only what goes IN the
    /// socket afterwards needs a bench.
    /// </summary>
    public void CollectActions(List<DsAction> into)
    {
        // While choosing, the only things to offer are a way out and a way to
        // take what is under the arrows. Equipping a TOOL into a crest you are
        // in the middle of replacing is not a useful thing to be able to do.
        if (_choosingCrest)
        {
            into.Add(new DsAction("BACK", () => ShowCrestPicker(false), false,
                                  DsActionPlace.Pane));

            // Second, so it lands at the BOTTOM of the strip and nearest the
            // thumb -- the same rule EQUIP follows on the tab itself. Tapping
            // the centre card does the same thing; this is what says so.
            string picked = PickedCrestId();
            if (!string.IsNullOrEmpty(picked))
                into.Add(new DsAction("EQUIP", () => ChooseCrest(picked), false,
                                      DsActionPlace.Pane));
            return;
        }

        bool atBench = AtBench();

        // Greyed rather than withdrawn when the crest is locked in (the Slab's
        // Cloakless crest, the Cursed crest), as the game dims its prompts.
        if (atBench)
        {
            bool crestBlocked = CrestChangeBlocked();
            into.Add(new DsAction("CREST", crestBlocked ? null : (Action)(() => ShowCrestPicker(true)),
                                  crestBlocked, DsActionPlace.Pane));
        }

        // A locked socket replaces EQUIP with the only thing that can be done
        // to it. Shown greyed rather than withdrawn when there is nothing to
        // spend, which is the game's own treatment -- InventoryToolCrestSlot
        // draws the prompt either way and reads manager.CanUnlockSlot to decide
        // whether it responds. It is also the more useful of the two: "this
        // needs a Memory Locket" is worth knowing, and a button that simply
        // vanished would leave the socket looking like a dead end.
        int locked = LockedPick();
        if (locked >= 0)
        {
            bool can = CanUnlockSocket();
            into.Add(new DsAction("UNLOCK",
                                  can ? (Action)(() => UnlockSocket(locked)) : null,
                                  !can, DsActionPlace.Pane));
            return;
        }

        var tool = SelectedTool();
        if (tool == null) return;

        // The tool's own X action -- CHANGE LURE on the Linecaster. Greyed off
        // the bench rather than withdrawn, as the game draws its prompt: it is
        // a property of the tool worth knowing about, not just a bench control.
        string toggle = ToggleLabel(tool);
        if (toggle != null)
            into.Add(new DsAction(toggle, atBench ? (Action)(() => Toggle(tool)) : null,
                                  !atBench, DsActionPlace.Pane));

        if (!atBench) return;

        bool equipped = false;
        try { equipped = ToolItemManager.IsToolEquipped(tool.name); } catch { }

        bool cursed = HeroCursed();

        // Second, so it lands at the BOTTOM of the strip: it is the one that
        // acts on what the cursor is actually on, and the nearest the thumb.
        into.Add(equipped
            ? new DsAction("UNEQUIP", cursed ? null : (Action)(() => Unequip(tool)), cursed, DsActionPlace.Pane)
            : new DsAction("EQUIP", cursed ? null : (Action)(() => Equip(tool)), cursed, DsActionPlace.Pane));
    }

    /// <summary>
    /// The Cursed crest (the curse that later becomes the Witch crest) is on,
    /// so tools can be neither equipped nor removed:
    /// InventoryItemToolManager.CanChangeEquips refuses Regular changes while
    /// Gameplay.CursedCrest.IsEquipped.
    /// </summary>
    static bool HeroCursed()
    {
        if (!DsGameData.InGame) return false;
        try
        {
            var cursed = GlobalSettings.Gameplay.CursedCrest;
            return cursed != null && cursed.IsEquipped;
        }
        catch { return false; }
    }

    /// <summary>
    /// The equipped crest may not be swapped out. InventoryToolCrestList
    /// refuses the switch when the current crest IsHidden, which both the
    /// Slab's Cloakless crest and the Cursed crest are.
    /// </summary>
    internal static bool CrestChangeBlocked()
    {
        if (!DsGameData.InGame) return false;
        if (HeroCursed()) return true;
        try
        {
            var crest = ToolItemManager.GetCrestByName(PlayerData.instance.CurrentCrestID);
            return crest != null && crest.IsHidden;
        }
        catch { return false; }
    }

    // ── unlocking a socket ──────────────────────────────────────────────────

    /// <summary>
    /// Whether a socket can be opened right now, which is the game's own test:
    /// InventoryItemToolManager.CanUnlockSlot is `slotUnlockItem.CollectedAmount
    /// > 0` and nothing else.
    /// </summary>
    bool CanUnlockSocket()
    {
        var item = DsGameArt.SlotUnlockItem();
        if (item == null) return false;
        try { return item.CollectedAmount > 0; } catch { return false; }
    }

    /// <summary>The locked socket under the cursor, or -1.</summary>
    int LockedPick()
    {
        if (_lockedPick < 0 || _lockedPick >= _slotLocked.Count) return -1;
        if (!_slotLocked[_lockedPick]) return -1;
        // Superseded by a choice in the list.
        if (!string.IsNullOrEmpty(_grid.SelectedKey)) return -1;
        return _lockedPick;
    }

    /// <summary>
    /// Open the socket, which is the whole of what the game's own unlock
    /// coroutine does to the save:
    ///
    ///     ToolCrestsData.SlotData saveData = SaveData;
    ///     saveData.IsUnlocked = true;
    ///     SaveData = saveData;
    ///     manager.SlotUnlockItem.Take(1, showCounter: false);
    ///
    /// Everything else in that routine is the hold-to-open animation -- the
    /// shake, the particles, the rumble -- and belongs to a pane we are not
    /// drawing.
    ///
    /// The write-back is spelled out because SlotData is a STRUCT: reading it,
    /// setting the flag and dropping it would change a copy and save nothing.
    /// The list-growing is the game's too, from InventoryToolCrestSlot's own
    /// setter, and it matters for a crest whose slots have never been written.
    /// </summary>
    void UnlockSocket(int drawnIndex)
    {
        if (drawnIndex < 0 || drawnIndex >= _slotIndex.Count) return;
        int slot = _slotIndex[drawnIndex];
        if (slot < 0) return;

        var item = DsGameArt.SlotUnlockItem();
        if (item == null) return;

        try
        {
            if (item.CollectedAmount <= 0) return;

            var crest = ToolItemManager.GetCrestByName(_crestId);
            if (crest == null) return;

            var pd = PlayerData.instance;
            var data = pd.ToolEquips.GetData(crest.name);
            var list = data.Slots;
            if (list == null)
            {
                list = data.Slots = new List<ToolCrestsData.SlotData>();
                pd.ToolEquips.SetData(crest.name, data);
            }
            while (list.Count < slot + 1) list.Add(default(ToolCrestsData.SlotData));

            var sd = list[slot];
            if (sd.IsUnlocked) return;       // already open; do not spend a second
            sd.IsUnlocked = true;
            list[slot] = sd;

            item.Take(1, showCounter: false);
            Debug.Log("[DualScreen] unlocked socket " + slot + " on " + crest.name);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[DualScreen] unlock failed: " + e.Message);
            return;
        }

        _lockedPick = -1;
        Refresh(force: true);
    }

    // ── CHANGE LURE ─────────────────────────────────────────────────────────

    string _toggleLabelTool, _toggleLabel;

    /// <summary>
    /// The button for the tool's own X action, in the game's words ("Change
    /// Lure"), or null for a tool that has none. Cached per tool: this is asked
    /// every frame, and the label is a localisation lookup.
    /// </summary>
    string ToggleLabel(ToolItem tool)
    {
        try
        {
            // InventoryItemToolBase.Extra's own conditions for offering it.
            if (!tool.IsUnlockedNotHidden || !tool.DisplayTogglePrompt) return null;
        }
        catch { return null; }

        if (_toggleLabelTool != tool.name)
        {
            string text = null;
            try { text = tool.CustomToggleText; } catch { }
            _toggleLabel = string.IsNullOrEmpty(text) ? "CHANGE" : text.ToUpperInvariant();
            _toggleLabelTool = tool.name;
        }
        return _toggleLabel;
    }

    /// <summary>
    /// Do what X does on the tool in the game's own pane.
    ///
    /// With that pane open, its item is pressed for real, so the top screen
    /// plays the change exactly as the game does -- the icon flash, the sound,
    /// the selector sliding to the next lure. Otherwise the tool is toggled
    /// directly: InventoryItemToolBase.DoExtraPress is DoToggle plus that
    /// presentation, and the presentation belongs to a pane nobody is looking at.
    /// Either way the HUD is told, since the bound tool's icon is the lure's.
    /// </summary>
    void Toggle(ToolItem tool)
    {
        try
        {
            if (!AtBench() || !tool.CanToggle) return;

            bool done = PressInGamePane(tool);
            if (!done)
            {
                bool changedVisually;
                done = tool.DoToggle(out changedVisually);
            }
            if (!done) return;

            ToolItemManager.SendEquippedChangedEvent(force: true);
            Refresh(force: true);
        }
        catch (Exception e) { Debug.LogWarning("[DualScreen] toggle failed: " + e.Message); }
    }

    static bool PressInGamePane(ToolItem tool)
    {
        // Extra() on a one-for-one tool starts a hold-to-reload instead.
        if (tool.ReplenishUsage == ToolItem.ReplenishUsages.OneForOne) return false;

        // Active objects only, so this finds the pane only while it is open.
        foreach (var item in UnityEngine.Object.FindObjectsOfType<InventoryItemTool>())
        {
            if (item == null || item.ItemData != tool || !item.isActiveAndEnabled) continue;
            return item.Extra();
        }
        return false;
    }

    void Unequip(ToolItem tool)
    {
        try
        {
            Sprite sprite = null;
            Rect from = default(Rect), to = default(Rect);
            int drawn = _slotTools.IndexOf(tool);
            Sprite art = ToolSprite(tool);
            if (drawn >= 0 && art != null && _slots[drawn] != null && _slots[drawn].sprite == art &&
                _grid.IconBox(tool.name, out to))
            {
                sprite = art;
                from = DsWidgets.PlacedRect(_host, _slots[drawn].rectTransform);
            }

            ToolItemManager.UnequipTool(tool);
            Refresh(force: true);

            if (sprite != null) _tween.Return(sprite, from, to);
        }
        catch (Exception e) { Debug.LogWarning("[DualScreen] unequip failed: " + e.Message); }
    }

    static Sprite ToolSprite(ToolItem tool)
    {
        try { return tool != null ? tool.InventorySpriteBase : null; } catch { return null; }
    }

    void FlyIn(ToolItem tool, int drawn, Rect from)
    {
        if (drawn < 0 || drawn >= _slots.Count || _slotTools[drawn] != tool) return;

        var icon = _slots[drawn];
        Sprite art = ToolSprite(tool);
        if (icon == null || art == null || icon.sprite != art) return;

        icon.enabled = false;
        _tween.Place(art, from, DsWidgets.PlacedRect(_host, icon.rectTransform), tool.Type,
                     () => { if (icon != null) icon.enabled = true; });
    }

    /// <summary>
    /// Put the tool in a slot of its own type, preferring an empty one.
    ///
    /// This is ToolItemManager.AutoEquip's slot arithmetic, done here rather
    /// than by calling it, because AutoEquip also does two things that belong to
    /// the game's own inventory and not to us: it sets UnlockedTool, which is
    /// the "newly unlocked" presentation state, and it calls
    /// InventoryPaneList.SetNextOpen("Tools"), which decides which pane the
    /// player's NEXT press of the inventory button lands on. Equipping from the
    /// second screen should not reach into either.
    ///
    /// What is left -- SetEquippedTools and the changed event -- is the part
    /// that actually equips, and both are public and free of that baggage.
    /// </summary>
    void Equip(ToolItem tool)
    {
        try
        {
            string crestId = PlayerData.instance.CurrentCrestID;
            var crest = ToolItemManager.GetCrestByName(crestId);
            if (crest == null || crest.Slots == null) return;

            var equipped = ToolItemManager.GetEquippedToolsForCrest(crestId);
            var slots = new List<string>(crest.Slots.Length);
            for (int i = 0; i < crest.Slots.Length; i++)
            {
                var held = (equipped != null && i < equipped.Count) ? equipped[i] : null;
                slots.Add(held != null ? held.name : string.Empty);
            }

            // Which sockets are actually open. A locked one is not a candidate
            // for anything: without this the panel would happily equip into a
            // socket the player has not bought, which is both wrong and a
            // quiet way to make the UNLOCK button pointless.
            List<ToolCrestsData.SlotData> saved = null;
            try { saved = crest.SaveData.Slots; } catch { }
            var open = new bool[crest.Slots.Length];
            for (int i = 0; i < crest.Slots.Length; i++)
            {
                bool locked = false;
                try
                {
                    if (crest.Slots[i].IsLocked)
                        locked = saved == null || i >= saved.Count || !saved[i].IsUnlocked;
                }
                catch { }
                open[i] = !locked;
            }

            int free = -1, taken = -1;
            if (tool.Type == ToolItemType.Skill)
            {
                // Skills go in the one neutral skill slot, not in any of them.
                for (int i = 0; i < crest.Slots.Length; i++)
                {
                    if (!open[i]) continue;
                    if (crest.Slots[i].Type == ToolItemType.Skill &&
                        crest.Slots[i].AttackBinding == AttackToolBinding.Neutral)
                    {
                        if (string.IsNullOrEmpty(slots[i])) free = i; else taken = i;
                        break;
                    }
                }
            }
            else
            {
                // An empty slot of the right colour if there is one; otherwise
                // the last of that colour, which is then replaced.
                for (int i = 0; i < crest.Slots.Length; i++)
                {
                    if (!open[i] || crest.Slots[i].Type != tool.Type) continue;
                    taken = i;
                    if (string.IsNullOrEmpty(slots[i])) free = i;
                }
            }

            string extraFree = null, extraTaken = null;
            foreach (var extra in DsGameArt.ExtraToolSlots())
            {
                if (extra.Type != tool.Type) continue;
                bool empty = string.IsNullOrEmpty(
                    PlayerData.instance.ExtraToolEquips.GetData(extra.Id).EquippedTool);
                if (empty && extraFree == null) extraFree = extra.Id;
                if (extraTaken == null) extraTaken = extra.Id;
            }

            int target = free;
            string extraTarget = null;
            if (target < 0)
            {
                if (extraFree != null) extraTarget = extraFree;
                else if (taken >= 0) target = taken;
                else extraTarget = extraTaken;
            }
            if (target < 0 && extraTarget == null) return;      // nowhere to put it

            Rect from;
            bool fly = _grid.IconBox(tool.name, out from);

            if (target >= 0)
            {
                slots[target] = tool.name;
                ToolItemManager.SetEquippedTools(crestId, slots);
            }
            else ToolItemManager.SetExtraEquippedTool(extraTarget, tool);
            ToolItemManager.SendEquippedChangedEvent();
            Refresh(force: true);

            if (fly)
                FlyIn(tool, target >= 0 ? _slotIndex.IndexOf(target) : _slotExtra.IndexOf(extraTarget), from);
        }
        catch (Exception e) { Debug.LogWarning("[DualScreen] equip failed: " + e.Message); }
    }
}
#endif
