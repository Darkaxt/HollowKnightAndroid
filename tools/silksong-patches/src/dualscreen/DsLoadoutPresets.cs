// DsLoadoutPresets -- #56/#69 loadout presets for the game's own Tools pane (behaviour
// reference: Nexus mod HK130 CharmPresets; no mod code). A preset is the crest,
// the tool in each of its slots and the tools in the extra slots, stored per
// save profile. Loading equips through the game's own ToolItemManager paths.

#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

public static class DsLoadoutPresets
{
    public const int Count = 3;

    [Serializable]
    sealed class Preset
    {
        public string crest;
        public List<string> slots = new List<string>();
        public List<string> extraIds = new List<string>();
        public List<string> extraTools = new List<string>();
    }

    static string PathFor(int profile, int preset) =>
        Path.Combine(Application.persistentDataPath, "dualsouls-loadout-presets", "silksong",
                     "profile-" + profile, "preset-" + preset + ".json");

    /// <summary>
    /// Why presets cannot be loaded right now, or null when they can: at a bench,
    /// or anywhere with EQUIP ANYWHERE, which is the game's own CanChangeEquips rule.
    /// </summary>
    public static string BlockReason()
    {
        if (!DsGameData.InGame) return "Unavailable";
        try
        {
            if (!PlayerData.instance.atBench && !CheatManager.CanChangeEquipsAnywhere) return "Rest at a bench";
        }
        catch { return "Unavailable"; }
        return null;
    }

    static int _activeProfile = -1, _active = 1;

    /// <summary>#69: the preset the Tools-pane selector shows, per save profile (1 when never set).</summary>
    public static int Active
    {
        get
        {
            if (!DsGameData.InGame) return 1;
            int profile = GameManager.instance.profileID;
            if (profile != _activeProfile)
            {
                _activeProfile = profile;
                _active = 1;
                try
                {
                    int n;
                    string path = ActivePath(profile);
                    if (File.Exists(path) && int.TryParse(File.ReadAllText(path).Trim(), out n) && n >= 1 && n <= Count) _active = n;
                }
                catch { }
            }
            return _active;
        }
    }

    static string ActivePath(int profile) =>
        Path.Combine(Application.persistentDataPath, "dualsouls-loadout-presets", "silksong",
                     "profile-" + profile, "active.txt");

    /// <summary>
    /// #69, from the game's own Tools pane: keep the current loadout in the active
    /// preset, then equip <paramref name="to"/>. A preset never used before starts
    /// as a copy of the current loadout. Refused away from a bench, as the game's
    /// own crest change is. The selection moves only when the switch worked:
    /// otherwise the next switch would save what is worn over the refused preset.
    /// </summary>
    public static string SwitchTo(int to, out bool switched)
    {
        switched = false;
        string reason = BlockReason();
        if (reason != null) return reason;
        if (DsLoadoutScreen.CrestChangeBlocked()) return "This crest cannot be changed now";
        if (to < 1 || to > Count) return "No such preset";
        string result;
        try
        {
            Save(Active);
            if (Exists(to))
            {
                bool changed;
                if (!TryLoad(to, out result, out changed))
                {
                    // Stopped half-way: put the loadout just saved back on.
                    string restored;
                    if (changed) TryLoad(Active, out restored, out changed);
                    return result;
                }
            }
            else result = Save(to);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[DualScreen] preset switch failed: " + e.Message);
            return "Preset " + to + " could not be used";
        }

        switched = true;
        int profile = GameManager.instance.profileID;
        _activeProfile = profile;
        _active = to;
        try
        {
            string path = ActivePath(profile);
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            File.WriteAllText(path, to.ToString());
        }
        catch (Exception e) { Debug.LogWarning("[DualScreen] active preset not saved: " + e.Message); }
        return result;
    }

    public static bool Exists(int preset)
    {
        if (!DsGameData.InGame || preset < 1 || preset > Count) return false;
        try { return File.Exists(PathFor(GameManager.instance.profileID, preset)); } catch { return false; }
    }

    public static string Save(int preset)
    {
        if (!DsGameData.InGame) return "Load a save first";
        if (preset < 1 || preset > Count) return "No such preset";
        var pd = PlayerData.instance;
        var data = new Preset { crest = pd.CurrentCrestID };
        var equipped = ToolItemManager.GetEquippedToolsForCrest(data.crest);
        var crest = ToolItemManager.GetCrestByName(data.crest);
        int length = crest != null && crest.Slots != null ? crest.Slots.Length : 0;
        int tools = 0;
        for (int i = 0; i < length; i++)
        {
            var held = equipped != null && i < equipped.Count ? equipped[i] : null;
            data.slots.Add(held != null ? held.name : string.Empty);
            if (held != null) tools++;
        }
        foreach (var extra in DsGameArt.ExtraToolSlots())
        {
            string held = pd.ExtraToolEquips.GetData(extra.Id).EquippedTool ?? string.Empty;
            data.extraIds.Add(extra.Id);
            data.extraTools.Add(held);
            if (held.Length > 0) tools++;
        }
        string path = PathFor(GameManager.instance.profileID, preset);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        File.WriteAllText(path, JsonUtility.ToJson(data));
        return "Preset " + preset + " saved (" + tools + " tools)";
    }

    /// <summary>QA: equips a preset; false when it was refused or not put on whole.</summary>
    public static bool Load(int preset, out string result)
    {
        bool changed;
        return TryLoad(preset, out result, out changed);
    }

    /// <summary>
    /// Equip a preset. False when it was not, with the reason in
    /// <paramref name="result"/>; <paramref name="changed"/> when equipping had begun.
    /// </summary>
    static bool TryLoad(int preset, out string result, out bool changed)
    {
        changed = false;
        result = BlockReason();
        if (result != null) return false;
        if (DsLoadoutScreen.CrestChangeBlocked()) { result = "This crest cannot be changed now"; return false; }
        if (preset < 1 || preset > Count) { result = "No such preset"; return false; }
        var pd = PlayerData.instance;
        string path = PathFor(GameManager.instance.profileID, preset);
        if (!File.Exists(path)) { result = "Preset " + preset + " is empty"; return false; }
        Preset data = null;
        try { data = JsonUtility.FromJson<Preset>(File.ReadAllText(path)); }
        catch (Exception e) { Debug.LogWarning("[DualScreen] preset " + preset + ": " + e.Message); }
        if (data == null || string.IsNullOrEmpty(data.crest)) { result = "Preset " + preset + " is unreadable"; return false; }

        var crest = ToolItemManager.GetCrestByName(data.crest);
        if (crest == null || !crest.IsUnlocked || crest.Slots == null) { result = "That crest is not unlocked"; return false; }
        // Saved while a story crest (Cloakless, Cursed) was locked on: never put that back.
        if (crest.IsHidden) { result = "Preset " + preset + " holds a crest that cannot be chosen"; return false; }

        int skipped = 0;
        changed = true;
        DualSouls.Saves.SaveMarks.EquipmentChanges();
        try
        {
            if (pd.CurrentCrestID != data.crest) ToolItemManager.SetEquippedCrest(data.crest);

            List<ToolCrestsData.SlotData> saved = null;
            try { saved = crest.SaveData.Slots; } catch { }
            var used = new HashSet<string>(StringComparer.Ordinal);
            var slots = new List<string>(crest.Slots.Length);
            for (int i = 0; i < crest.Slots.Length; i++)
            {
                string name = i < data.slots.Count ? data.slots[i] : string.Empty;
                bool open = !crest.Slots[i].IsLocked || (saved != null && i < saved.Count && saved[i].IsUnlocked);
                var tool = string.IsNullOrEmpty(name) ? null : ToolItemManager.GetToolByName(name);
                bool ok = tool != null && open && tool.IsUnlocked && tool.Type == crest.Slots[i].Type && used.Add(name);
                if (!string.IsNullOrEmpty(name) && !ok) skipped++;
                slots.Add(ok ? name : string.Empty);
            }
            ToolItemManager.SetEquippedTools(data.crest, slots);

            foreach (var extra in DsGameArt.ExtraToolSlots())
            {
                int index = data.extraIds.IndexOf(extra.Id);
                if (index < 0 || index >= data.extraTools.Count) continue;
                string name = data.extraTools[index] ?? string.Empty;
                var tool = name.Length == 0 ? null : ToolItemManager.GetToolByName(name);
                bool ok = tool != null && tool.IsUnlocked && tool.Type == extra.Type && used.Add(name);
                if (name.Length > 0 && !ok) skipped++;
                ToolItemManager.SetExtraEquippedTool(extra.Id, ok ? name : string.Empty);
            }
            ToolItemManager.SendEquippedChangedEvent(true);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[DualScreen] preset load failed: " + e.Message);
            result = "Preset " + preset + " could not be loaded";
            return false;
        }
        result = "Preset " + preset + " loaded" + (skipped > 0 ? ", " + skipped + " skipped" : "");
        return true;
    }
}
#endif
