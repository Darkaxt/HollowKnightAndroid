#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>
    /// Draws the health row anew after a save state replaced the save (#209). The game does that only at a
    /// bench, so the masks of before stayed. Both displays show the same masks.
    /// </summary>
    static class HollowKnightHealthRow
    {
        public static void Redraw(PlayerData data)
        {
            GameCameras cameras = GameCameras.instance;
            if (data == null || cameras == null || cameras.hudCanvas == null) return;
            PlayMakerFSM[] machines = cameras.hudCanvas.GetComponentsInChildren<PlayMakerFSM>(true);
            foreach (PlayMakerFSM machine in machines)
                if (machine.FsmName == "health_display") ShowOwnPicture(machine.transform);
            // Each white mask compares itself with the health and the maximum again, as after a charm.
            PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
            ReplaceBlueMasks(data, machines);
        }

        // A mask that comes back empty only plays its clip: it expects the full picture to be off already.
        static void ShowOwnPicture(Transform mask)
        {
            SetPicture(mask, true);
            SetPicture(mask.Find("Idle"), false);
            SetPicture(mask.Find("Idle Hive"), false);
        }

        static void SetPicture(Transform part, bool on)
        {
            MeshRenderer picture = part != null ? part.GetComponent<MeshRenderer>() : null;
            if (picture != null) picture.enabled = on;
        }

        // The game's own redraw sets the number to what the charms give, so the masks are added one by one,
        // as from a cocoon.
        static void ReplaceBlueMasks(PlayerData data, PlayMakerFSM[] machines)
        {
            int wanted = data.healthBlue;
            foreach (PlayMakerFSM machine in machines)
            {
                if (machine.FsmName != "blue_health_display") continue;
                // Joni's Blessing's own first mask has no number and stays.
                var number = machine.FsmVariables.FindFsmInt("Health Number");
                if (number == null || number.Value < 1) continue;
                machine.gameObject.SetActive(false);
                Object.Destroy(machine.gameObject);
            }
            data.healthBlue = 0;
            try
            {
                // Rebuild Joni's Blessing (and Hiveblood-Joni) masks through the HUD's own charm path.
                if (data.equippedCharm_27 && data.joniHealthBlue > 0)
                    EventRegister.SendEvent("UPDATE BLUE HEALTH");
                for (int mask = 0; mask < wanted; mask++) EventRegister.SendEvent("ADD BLUE HEALTH");
            }
            finally { data.healthBlue = wanted; }
        }
    }
}
#endif
