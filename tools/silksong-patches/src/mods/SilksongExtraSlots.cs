#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using UnityEngine;

namespace DualSouls.Mods.Silksong
{
    /// <summary>UNLIMITED TOOL SLOTS: the extra slots, what they were before, and keeping them out of the save.</summary>
    static class SilksongExtraSlots
    {
        static readonly Dictionary<string, CrestBaseline> crestBaselines = new Dictionary<string, CrestBaseline>(StringComparer.Ordinal);
        static bool extraSlotsCaptured;
        static bool extraBlueBaseline;
        static bool extraYellowBaseline;
        // #43: crest slot arrays as shipped, while UNLIMITED TOOL SLOTS adds its extra row.
        static readonly Dictionary<ToolCrest, ToolCrest.SlotInfo[]> crestSlotOriginals = new Dictionary<ToolCrest, ToolCrest.SlotInfo[]>();
        static FieldInfo crestSlotsField;
        static bool toolSlotsTidy;
        const int ExtraSlotsPerColour = 3;
        const string FloatingMarker = "@floating";
        static bool droppedEquipsRestored;
        internal static string RestoreReport = "-";

        sealed class CrestBaseline
        {
            public int Count;
            public bool[] Unlocked;
        }

        // Something here is not the save's own.
        internal static bool HoldsAny
        {
            get { return extraSlotsCaptured || crestBaselines.Count != 0 || crestSlotOriginals.Count != 0; }
        }

        internal static void ForNewSave()
        {
            toolSlotsTidy = false;
            droppedEquipsRestored = false;
        }

        // Without a save there is nothing to put back but the crests themselves.
        internal static void Forget()
        {
            crestBaselines.Clear();
            extraSlotsCaptured = false;
            RestoreCrestSlots();
        }

        // The game itself gives the slot, so it stays when the row is turned off.
        internal static void BeforeAuthoritativeBoolSet(string boolName)
        {
            if (!extraSlotsCaptured) return;
            if (boolName == "UnlockedExtraBlueSlot") extraBlueBaseline = true;
            else if (boolName == "UnlockedExtraYellowSlot") extraYellowBaseline = true;
        }

        // The copy that is saved gets the slots as they were; returns the tools that were taken out.
        internal static List<string> Clean(PlayerData live, PlayerData copy)
        {
            // Tools taken out of slots the row added or unlocked are kept in a sidecar file and put
            // back when the save is loaded with the row on.
            var dropped = new List<string>();
            if (extraSlotsCaptured)
            {
                copy.UnlockedExtraBlueSlot = extraBlueBaseline;
                copy.UnlockedExtraYellowSlot = extraYellowBaseline;
                // IsToolEquipped reads every floating slot entry whatever the flags say.
                if ((!extraBlueBaseline || !extraYellowBaseline) && live.ExtraToolEquips != null)
                {
                    var floating = new FloatingCrestSlotsData();
                    foreach (string id in live.ExtraToolEquips.GetValidNames())
                    {
                        ToolCrestsData.SlotData slot = live.ExtraToolEquips.GetData(id);
                        ToolItem tool = string.IsNullOrEmpty(slot.EquippedTool) ? null : ToolItemManager.GetToolByName(slot.EquippedTool);
                        if (tool != null && ((tool.Type == ToolItemType.Blue && !extraBlueBaseline)
                            || (tool.Type == ToolItemType.Yellow && !extraYellowBaseline)))
                        {
                            dropped.Add(FloatingMarker + "\t" + id + "\t" + slot.EquippedTool);
                            continue;
                        }
                        floating.SetData(id, slot);
                    }
                    copy.ExtraToolEquips = floating;
                }
            }
            if ((crestBaselines.Count == 0 && crestSlotOriginals.Count == 0) || live.ToolEquips == null) return dropped;
            // Crest entries as they were before the row: slots it added are dropped and slots it
            // unlocked are locked again.
            var equips = new ToolCrestsData();
            foreach (KeyValuePair<string, ToolCrestsData.Data> pair in live.ToolEquips.Enumerate())
            {
                ToolCrestsData.Data data = pair.Value;
                if (data.Slots != null)
                {
                    var slots = new List<ToolCrestsData.SlotData>(data.Slots);
                    CrestBaseline baseline;
                    bool hasBaseline = crestBaselines.TryGetValue(pair.Key, out baseline);
                    ToolCrest crest = hasBaseline ? null : ToolItemManager.GetCrestByName(pair.Key);
                    int keep = hasBaseline ? baseline.Count : crest != null ? OriginalSlotCount(crest) : slots.Count;
                    for (int i = 0; i < slots.Count; i++)
                    {
                        ToolCrestsData.SlotData slot = slots[i];
                        bool locked = i < keep && hasBaseline && i < baseline.Unlocked.Length && !baseline.Unlocked[i];
                        if (i < keep && !locked) continue;
                        if (!string.IsNullOrEmpty(slot.EquippedTool))
                            dropped.Add(pair.Key + "\t" + i + "\t" + slot.EquippedTool);
                        slot.EquippedTool = null;
                        slot.IsUnlocked = false;
                        slots[i] = slot;
                    }
                    if (slots.Count > keep) slots.RemoveRange(keep, slots.Count - keep);
                    data.Slots = slots;
                }
                equips.SetData(pair.Key, data);
            }
            copy.ToolEquips = equips;
            return dropped;
        }

        static string DroppedEquipsPath(int profile) { return Path.Combine(Application.persistentDataPath, "dualsouls-extra-tool-slots", "silksong-profile-" + profile + ".txt"); }

        internal static void WriteDroppedEquips(int profile, List<string> dropped)
        {
            string path = DroppedEquipsPath(profile);
            if (dropped == null || dropped.Count == 0)
            {
                if (File.Exists(path)) File.Delete(path);
                return;
            }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, string.Join("\n", dropped.ToArray()));
        }

        // With the row on, put back the tools a clean save took out of the crests (#48).
        static bool RestoreDroppedEquips(PlayerData player)
        {
            string path = DroppedEquipsPath(SilksongGameplayFeatures.Slot());
            RestoreReport = "profile=" + SilksongGameplayFeatures.Slot() + " scene=" + (GameManager.SilentInstance != null ? GameManager.SilentInstance.sceneName : "-");
            if (!File.Exists(path)) { RestoreReport += " no-file"; return false; }
            bool changed = false;
            foreach (string line in File.ReadAllLines(path))
            {
                string[] parts = line.Split('\t');
                int index;
                if (parts.Length != 3) continue;
                if (parts[0] == FloatingMarker)
                {
                    ToolItem floatingTool = ToolItemManager.GetToolByName(parts[2]);
                    string floatingSkip = floatingTool == null ? "no-tool" : !floatingTool.IsUnlocked ? "locked-tool"
                        : ToolItemManager.IsToolEquipped(floatingTool.name) ? "already-equipped"
                        : !string.IsNullOrEmpty(player.ExtraToolEquips.GetData(parts[1]).EquippedTool) ? "slot-taken" : null;
                    RestoreReport += " " + parts[2] + "@" + parts[1] + "=" + (floatingSkip ?? "restored");
                    if (floatingSkip != null) continue;
                    ToolItemManager.SetExtraEquippedTool(parts[1], floatingTool.name);
                    changed = true;
                    continue;
                }
                if (!int.TryParse(parts[1], out index) || index < 0) continue;
                ToolCrest crest = ToolItemManager.GetCrestByName(parts[0]);
                ToolItem tool = ToolItemManager.GetToolByName(parts[2]);
                ToolCrestsData.Data data = crest != null ? player.ToolEquips.GetData(crest.name) : default(ToolCrestsData.Data);
                string skip = crest == null || crest.Slots == null ? "no-crest" : index >= crest.Slots.Length ? "no-slot"
                    : tool == null ? "no-tool" : !tool.IsUnlocked ? "locked-tool" : tool.Type != crest.Slots[index].Type ? "wrong-type"
                    : ToolItemManager.IsToolEquipped(tool.name) ? "already-equipped"
                    : data.Slots == null || index >= data.Slots.Count ? "no-entry"
                    : !string.IsNullOrEmpty(data.Slots[index].EquippedTool) ? "slot-taken" : null;
                RestoreReport += " " + parts[2] + "@" + parts[0] + "/" + index + "=" + (skip ?? "restored");
                if (skip != null) continue;
                ToolCrestsData.SlotData slot = data.Slots[index];
                slot.EquippedTool = tool.name;
                data.Slots[index] = slot;
                player.ToolEquips.SetData(crest.name, data);
                changed = true;
            }
            return changed;
        }

        internal static void BeforeAuthoritativeCrestSlotSet(
            InventoryToolCrestSlot slot, ToolCrestsData.SlotData value)
        {
            if (!PlayerData.HasInstance || !SilksongGameplayFeatures.Owns(PlayerData.instance)) return;
            if (!value.IsUnlocked || slot == null || slot.Crest == null || slot.Crest.CrestData == null) return;
            CrestBaseline baseline;
            if (!crestBaselines.TryGetValue(slot.Crest.CrestData.name, out baseline)) return;
            if (slot.SlotIndex >= OriginalSlotCount(slot.Crest.CrestData)) return;
            int required = slot.SlotIndex + 1;
            if (required <= 0) return;
            if (baseline.Unlocked.Length < required) Array.Resize(ref baseline.Unlocked, required);
            if (baseline.Count < required) baseline.Count = required;
            baseline.Unlocked[slot.SlotIndex] = true;
        }

        internal static void Maintain(PlayerData player, bool enabled)
        {
            if (!enabled) { Restore(player); return; }
            toolSlotsTidy = false;
            ExtendCrestSlots();
            bool changed = false;
            if (!extraSlotsCaptured)
            {
                extraBlueBaseline = player.UnlockedExtraBlueSlot;
                extraYellowBaseline = player.UnlockedExtraYellowSlot;
                extraSlotsCaptured = true;
            }
            if (!player.UnlockedExtraBlueSlot) { player.UnlockedExtraBlueSlot = true; changed = true; }
            if (!player.UnlockedExtraYellowSlot) { player.UnlockedExtraYellowSlot = true; changed = true; }
            foreach (ToolCrest crest in ToolItemManager.GetAllCrests())
            {
                if (crest == null || !crest.IsUnlocked) continue;
                ToolCrestsData.Data data = player.ToolEquips.GetData(crest.name);
                if (data.Slots == null) data.Slots = new List<ToolCrestsData.SlotData>();
                CrestBaseline baseline;
                if (!crestBaselines.TryGetValue(crest.name, out baseline))
                {
                    // A save written with the row on already holds the extra entries; they are never baseline.
                    int count = Math.Min(data.Slots.Count, OriginalSlotCount(crest));
                    baseline = new CrestBaseline { Count = count, Unlocked = new bool[count] };
                    for (int i = 0; i < count; i++) baseline.Unlocked[i] = data.Slots[i].IsUnlocked;
                    crestBaselines.Add(crest.name, baseline);
                }
                bool crestChanged = false;
                while (data.Slots.Count < crest.Slots.Length)
                {
                    data.Slots.Add(new ToolCrestsData.SlotData());
                    crestChanged = true;
                }
                for (int i = 0; i < data.Slots.Count; i++)
                {
                    ToolCrestsData.SlotData slot = data.Slots[i];
                    if (slot.IsUnlocked) continue;
                    slot.IsUnlocked = true;
                    data.Slots[i] = slot;
                    crestChanged = true;
                }
                if (crestChanged) { player.ToolEquips.SetData(crest.name, data); changed = true; }
            }
            if (!droppedEquipsRestored && SilksongGameplayFeatures.Owns(player) && ToolItemManager.GetAllCrests().Count != 0)
            {
                droppedEquipsRestored = true;
                if (RestoreDroppedEquips(player)) changed = true;
            }
            if (changed && PlayerData.HasInstance && ReferenceEquals(PlayerData.instance, player))
                ToolItemManager.SendEquippedChangedEvent(true);
        }

        internal static void Restore(PlayerData player)
        {
            bool arraysRestored = RestoreCrestSlots();
            if (player == null) { crestBaselines.Clear(); extraSlotsCaptured = false; return; }
            bool changed = arraysRestored || crestBaselines.Count != 0 || extraSlotsCaptured;
            foreach (KeyValuePair<string, CrestBaseline> pair in crestBaselines)
            {
                ToolCrest crest = ToolItemManager.GetCrestByName(pair.Key);
                if (crest == null) continue;
                ToolCrestsData.Data data = player.ToolEquips.GetData(crest.name);
                if (data.Slots == null) continue;
                CrestBaseline baseline = pair.Value;
                while (data.Slots.Count > baseline.Count) data.Slots.RemoveAt(data.Slots.Count - 1);
                for (int i = 0; i < data.Slots.Count && i < baseline.Unlocked.Length; i++)
                {
                    ToolCrestsData.SlotData slot = data.Slots[i];
                    slot.IsUnlocked = baseline.Unlocked[i];
                    data.Slots[i] = slot;
                }
                player.ToolEquips.SetData(crest.name, data);
            }
            crestBaselines.Clear();
            if (extraSlotsCaptured)
            {
                player.UnlockedExtraBlueSlot = extraBlueBaseline;
                player.UnlockedExtraYellowSlot = extraYellowBaseline;
            }
            extraSlotsCaptured = false;
            // Once per save with the row off: entries past a crest's shipped slots (a save written
            // with the row on) are dropped, because IsToolEquipped reads every entry and would keep
            // those tools acting.
            List<ToolCrest> crests;
            if (!toolSlotsTidy && SilksongGameplayFeatures.Owns(player) && (crests = ToolItemManager.GetAllCrests()).Count != 0)
            {
                foreach (ToolCrest crest in crests)
                {
                    if (crest == null || crest.Slots == null) continue;
                    ToolCrestsData.Data data = player.ToolEquips.GetData(crest.name);
                    if (data.Slots == null || data.Slots.Count <= crest.Slots.Length) continue;
                    data.Slots.RemoveRange(crest.Slots.Length, data.Slots.Count - crest.Slots.Length);
                    player.ToolEquips.SetData(crest.name, data);
                    changed = true;
                }
                toolSlotsTidy = true;
            }
            if (changed && PlayerData.HasInstance && ReferenceEquals(PlayerData.instance, player))
                ToolItemManager.SendEquippedChangedEvent(true);
        }

        internal static int OriginalSlotCount(ToolCrest crest)
        {
            ToolCrest.SlotInfo[] original;
            if (crestSlotOriginals.TryGetValue(crest, out original)) return original.Length;
            return crest.Slots != null ? crest.Slots.Length : 0;
        }

        // #43: a row of blue and yellow slots under every crest. The crest assets change only in
        // memory; the shipped arrays come back when the row is turned off.
        static void ExtendCrestSlots()
        {
            if (crestSlotOriginals.Count != 0) return;
            if (crestSlotsField == null)
                crestSlotsField = typeof(ToolCrest).GetField("slots", BindingFlags.Instance | BindingFlags.NonPublic);
            if (crestSlotsField == null) return;
            foreach (ToolCrest crest in ToolItemManager.GetAllCrests())
            {
                ToolCrest.SlotInfo[] original = crest != null ? crest.Slots : null;
                if (original == null || original.Length == 0 || crestSlotOriginals.ContainsKey(crest)) continue;
                crestSlotOriginals.Add(crest, original);
                crestSlotsField.SetValue(crest, WithExtraSlots(original));
            }
        }

        static bool RestoreCrestSlots()
        {
            if (crestSlotOriginals.Count == 0) return false;
            foreach (KeyValuePair<ToolCrest, ToolCrest.SlotInfo[]> pair in crestSlotOriginals)
                if (pair.Key != null) crestSlotsField.SetValue(pair.Key, pair.Value);
            crestSlotOriginals.Clear();
            return true;
        }

        static ToolCrest.SlotInfo[] WithExtraSlots(ToolCrest.SlotInfo[] original)
        {
            int first = original.Length, extra = 2 * ExtraSlotsPerColour;
            var slots = new ToolCrest.SlotInfo[first + extra];
            Array.Copy(original, slots, first);
            float lowest = 0f;
            for (int i = 0; i < first; i++) lowest = Mathf.Min(lowest, original[i].Position.y);
            float y = Mathf.Min(-3.5f, lowest - 1.25f);
            for (int k = 0; k < extra; k++)
                slots[first + k] = new ToolCrest.SlotInfo
                {
                    Type = k < ExtraSlotsPerColour ? ToolItemType.Blue : ToolItemType.Yellow,
                    Position = new Vector2(1.5f * k - 0.75f * (extra - 1), y),
                    NavUpIndex = -1, NavDownIndex = -1, NavLeftIndex = -1, NavRightIndex = -1,
                    NavUpFallbackIndex = -1, NavDownFallbackIndex = -1, NavLeftFallbackIndex = -1, NavRightFallbackIndex = -1,
                };
            // Navigation: an extra slot links to its nearest slot in each direction; a shipped slot
            // only switches to an extra one that fits that direction better than its current link.
            for (int i = 0; i < slots.Length; i++)
                for (int dir = 0; dir < 4; dir++)
                {
                    int best = -1;
                    float bestDistance = float.MaxValue;
                    for (int j = i < first ? first : 0; j < slots.Length; j++)
                    {
                        if (j == i || NavDirection(slots[i].Position, slots[j].Position) != dir) continue;
                        float distance = Vector2.Distance(slots[i].Position, slots[j].Position);
                        if (distance < bestDistance) { bestDistance = distance; best = j; }
                    }
                    if (best < 0) continue;
                    int current = GetNav(slots[i], dir);
                    if (current >= 0 && current < slots.Length && current != i
                        && NavDirection(slots[i].Position, slots[current].Position) == dir
                        && Vector2.Distance(slots[i].Position, slots[current].Position) <= bestDistance) continue;
                    SetNav(ref slots[i], dir, best);
                }
            return slots;
        }

        // 0 up, 1 down, 2 left, 3 right (the order of InventoryToolCrestSlot.Selectables).
        static int NavDirection(Vector2 from, Vector2 to)
        {
            Vector2 d = to - from;
            if (d.sqrMagnitude < 0.0001f) return -1;
            if (Mathf.Abs(d.x) >= Mathf.Abs(d.y)) return d.x > 0f ? 3 : 2;
            return d.y > 0f ? 0 : 1;
        }

        static int GetNav(ToolCrest.SlotInfo slot, int dir)
        {
            switch (dir)
            {
                case 0: return slot.NavUpIndex;
                case 1: return slot.NavDownIndex;
                case 2: return slot.NavLeftIndex;
                default: return slot.NavRightIndex;
            }
        }

        static void SetNav(ref ToolCrest.SlotInfo slot, int dir, int index)
        {
            switch (dir)
            {
                case 0: slot.NavUpIndex = index; break;
                case 1: slot.NavDownIndex = index; break;
                case 2: slot.NavLeftIndex = index; break;
                default: slot.NavRightIndex = index; break;
            }
        }
    }
}
#endif
