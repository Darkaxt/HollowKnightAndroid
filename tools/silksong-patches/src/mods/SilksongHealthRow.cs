#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace DualSouls.Mods.Silksong
{
    /// <summary>
    /// Draws the health row anew after a save state replaced the save (#209). The game does that only at a
    /// bench, so the masks of before stayed. Both displays show the same masks.
    /// </summary>
    static class SilksongHealthRow
    {
        static Coroutine activeBlueRedraw;
        static GameManager activeBlueHost;

        public static void Redraw(GameManager game, HeroController hero, string blueMasks, int storedPoison)
        {
            PlayerData data = game != null ? game.playerData : null;
            if (data == null || hero == null) return;
            // The state with many blue masks belongs to the save of before; the masks below start it again.
            hero.ResetLifebloodState();
            foreach (PlayMakerFSM mask in Object.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (mask.FsmName == "health_display") ShowOwnPicture(mask, data.CurrentMaxHealth);
            SilksongCheats.MarkSurplusMasks(data.CurrentMaxHealth);
            // Each white mask compares itself with the health and the maximum again, as after a tool change.
            SilksongCheats.TellMasks("CHARM INDICATOR CHECK");
            ReplaceBlueMasks(game, hero, data, DualSouls.Saves.LiveSave.PoisonedMasks(blueMasks, storedPoison, data.healthBlue));
        }

        /// <summary>The blue masks as they stand in the row, for a save state. Their number is their place.</summary>
        public static string BlueMaskOrder(PlayerData data)
        {
            var masks = new List<KeyValuePair<int, bool>>();
            foreach (BlueHealth mask in Object.FindObjectsByType<BlueHealth>(FindObjectsSortMode.None))
                foreach (PlayMakerFSM machine in mask.GetComponents<PlayMakerFSM>())
                {
                    if (machine.FsmName != "blue_health_display") continue;
                    var number = machine.FsmVariables.FindFsmInt("Health Number");
                    var poisoned = machine.FsmVariables.FindFsmBool("Is Poison");
                    if (number != null && poisoned != null) masks.Add(new KeyValuePair<int, bool>(number.Value, poisoned.Value));
                }
            return DualSouls.Saves.LiveSave.BlueMaskOrder(masks, data.healthBlue);
        }

        // A mask that comes back empty plays its breaking clip, or expects the full picture to be off already.
        // One above the maximum stays out of the row: it only hides itself after a pause, and was seen until then (#270).
        static void ShowOwnPicture(PlayMakerFSM mask, int maximum)
        {
            var wasFull = mask.FsmVariables.FindFsmBool("Was Full");
            if (wasFull != null) wasFull.Value = false;
            var number = mask.FsmVariables.FindFsmInt("Health Number");
            MeshRenderer picture = mask.GetComponent<MeshRenderer>();
            if (picture != null) picture.enabled = number == null || number.Value <= maximum;
            Hide(mask.transform.Find("Idle"));
            Hide(mask.transform.Find("Idle Hive"));
            Hide(mask.transform.Find("Frost Idle Effect"));
        }

        static void Hide(Transform part)
        {
            if (part != null) part.gameObject.SetActive(false);
        }

        // Blue Health Control resets Is Poison in Idle, enters lifeblood state in Hit Max at 9+ masks, and
        // spawns poisoned masks only via ADD PURPLE HEALTH (which waits a frame before returning to Idle).
        // So a row with poisoned masks is built one by one from the left, and ordinary ones at its end are queued.
        static void ReplaceBlueMasks(GameManager game, HeroController hero, PlayerData data, bool[] poisoned)
        {
            if (activeBlueRedraw != null && activeBlueHost != null) activeBlueHost.StopCoroutine(activeBlueRedraw);
            activeBlueRedraw = null;
            activeBlueHost = null;
            foreach (BlueHealth mask in Object.FindObjectsByType<BlueHealth>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                // Switched off first: that is where the game stops counting it.
                mask.gameObject.SetActive(false);
                Object.Destroy(mask.gameObject);
            }
            data.healthBlue = 0;
            game.QueuedBlueHealth = 0;
            int last = System.Array.LastIndexOf(poisoned, true);
            if (last < 0)
            {
                QueueOrdinary(game, poisoned.Length);
                return;
            }
            activeBlueHost = game;
            activeBlueRedraw = game.StartCoroutine(AddMasks(game, hero, data, poisoned, last));
        }

        static void QueueOrdinary(GameManager game, int count)
        {
            if (count <= 0) return;
            game.QueuedBlueHealth = count;
            EventRegister.SendEvent(EventRegisterEvents.AddQueuedBlueHealth);
        }

        static IEnumerator AddMasks(GameManager game, HeroController hero, PlayerData data, bool[] poisoned, int last)
        {
            try
            {
                for (int i = 0; i <= last; i++)
                {
                    if (hero == null || hero.cState.dead || data.healthBlue >= poisoned.Length) yield break;
                    if (poisoned[i]) EventRegister.SendEvent("ADD PURPLE HEALTH");
                    else QueueOrdinary(game, 1);
                    yield return null;
                    yield return null;
                }
                if (hero != null && !hero.cState.dead)
                    QueueOrdinary(game, System.Math.Min(poisoned.Length - last - 1, poisoned.Length - data.healthBlue));
            }
            finally
            {
                activeBlueRedraw = null;
                activeBlueHost = null;
            }
        }
    }
}
#endif
