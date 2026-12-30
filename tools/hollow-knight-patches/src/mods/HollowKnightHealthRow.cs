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
                if (machine.FsmName == "health_display") ShowOwnPicture(machine, data.maxHealth);
            // Each white mask compares itself with the health and the maximum again, as after a charm.
            PlayMakerFSM.BroadcastEvent("CHARM INDICATOR CHECK");
            ReplaceBlueMasks(data, machines);
        }

        // A mask that comes back empty only plays its clip: it expects the full picture to be off already.
        // One above the maximum stays out of the row: it only hides itself after a pause, and was seen until then (#270).
        static void ShowOwnPicture(PlayMakerFSM machine, int maximum)
        {
            Transform mask = machine.transform;
            var number = machine.FsmVariables.FindFsmInt("Health Number");
            SetPicture(mask, number == null || number.Value <= maximum);
            SetPicture(mask.Find("Idle"), false);
            SetPicture(mask.Find("Idle Hive"), false);
        }

        static void SetPicture(Transform part, bool on)
        {
            MeshRenderer picture = part != null ? part.GetComponent<MeshRenderer>() : null;
            if (picture != null) picture.enabled = on;
        }

        // Blue Health Control's UPDATE BLUE HEALTH rebuilds Joni's Blessing (and Hiveblood-Joni when charm 29
        // is equipped) from joniHealthBlue and increments healthBlue for each one, while ADD BLUE HEALTH adds
        // ordinary blue masks on top. Temporarily clamp joniHealthBlue to min(joniHealthBlue, wanted) and
        // suppress charms 8/9 during UPDATE BLUE HEALTH so the exact loaded count and look are restored.
        static void ReplaceBlueMasks(PlayerData data, PlayMakerFSM[] machines)
        {
            int wanted = data.healthBlue;
            int savedJoni = data.joniHealthBlue;
            int joniToDraw = data.equippedCharm_27 && wanted > 0 ? System.Math.Min(savedJoni, wanted) : 0;
            int extraBlue = wanted - joniToDraw;
            foreach (PlayMakerFSM machine in machines)
            {
                if (machine.FsmName != "blue_health_display") continue;
                // Joni's Blessing's own first mask has no number and stays.
                var number = machine.FsmVariables.FindFsmInt("Health Number");
                if (number == null || number.Value < 1) continue;
                machine.gameObject.SetActive(false);
                Object.Destroy(machine.gameObject);
            }
            bool charm8 = data.equippedCharm_8, charm9 = data.equippedCharm_9;
            data.healthBlue = 0;
            try
            {
                if (joniToDraw > 0)
                {
                    data.equippedCharm_8 = false;
                    data.equippedCharm_9 = false;
                    data.joniHealthBlue = joniToDraw;
                    EventRegister.SendEvent("UPDATE BLUE HEALTH");
                }
                for (int mask = 0; mask < extraBlue; mask++) EventRegister.SendEvent("ADD BLUE HEALTH");
            }
            finally
            {
                data.equippedCharm_8 = charm8;
                data.equippedCharm_9 = charm9;
                data.joniHealthBlue = savedJoni;
                data.healthBlue = wanted;
            }
        }
    }
}
#endif
