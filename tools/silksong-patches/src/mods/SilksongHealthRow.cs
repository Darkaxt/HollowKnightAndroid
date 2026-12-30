#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections;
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

        public static void Redraw(GameManager game, HeroController hero, int storedPoison = 0)
        {
            PlayerData data = game != null ? game.playerData : null;
            if (data == null || hero == null) return;
            // The state with many blue masks belongs to the save of before; the masks below start it again.
            hero.ResetLifebloodState();
            foreach (PlayMakerFSM mask in Object.FindObjectsByType<PlayMakerFSM>(FindObjectsInactive.Include, FindObjectsSortMode.None))
                if (mask.FsmName == "health_display") ShowOwnPicture(mask);
            SilksongCheats.MarkSurplusMasks(data.CurrentMaxHealth);
            // Each white mask compares itself with the health and the maximum again, as after a tool change.
            SilksongCheats.TellMasks("CHARM INDICATOR CHECK");
            ReplaceBlueMasks(game, hero, data, storedPoison);
        }

        // A mask that comes back empty plays its breaking clip, or expects the full picture to be off already.
        static void ShowOwnPicture(PlayMakerFSM mask)
        {
            var wasFull = mask.FsmVariables.FindFsmBool("Was Full");
            if (wasFull != null) wasFull.Value = false;
            MeshRenderer picture = mask.GetComponent<MeshRenderer>();
            if (picture != null) picture.enabled = true;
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
        // Restore poisoned masks first from the saved PoisonHealthCount, then queue the remaining ordinary ones.
        static void ReplaceBlueMasks(GameManager game, HeroController hero, PlayerData data, int storedPoison)
        {
            if (activeBlueRedraw != null && activeBlueHost != null) activeBlueHost.StopCoroutine(activeBlueRedraw);
            activeBlueRedraw = null;
            activeBlueHost = null;
            int wanted = data.healthBlue;
            foreach (BlueHealth mask in Object.FindObjectsByType<BlueHealth>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                // Switched off first: that is where the game stops counting it.
                mask.gameObject.SetActive(false);
                Object.Destroy(mask.gameObject);
            }
            data.healthBlue = 0;
            game.QueuedBlueHealth = 0;
            int poison, ordinary;
            DualSouls.Saves.LiveSave.SplitBlueMasks(storedPoison, wanted, out poison, out ordinary);
            if (poison > 0)
            {
                activeBlueHost = game;
                activeBlueRedraw = game.StartCoroutine(AddMasks(game, hero, data, poison, ordinary, wanted));
                return;
            }
            if (ordinary > 0)
            {
                game.QueuedBlueHealth = ordinary;
                EventRegister.SendEvent(EventRegisterEvents.AddQueuedBlueHealth);
            }
        }

        static IEnumerator AddMasks(GameManager game, HeroController hero, PlayerData data, int poison, int ordinary, int wanted)
        {
            try
            {
                for (int i = 0; i < poison; i++)
                {
                    if (hero == null || hero.cState.dead || data.healthBlue >= wanted) yield break;
                    EventRegister.SendEvent("ADD PURPLE HEALTH");
                    yield return null;
                    yield return null;
                }
                if (ordinary > 0 && hero != null && !hero.cState.dead && data.healthBlue < wanted)
                {
                    int remaining = wanted - data.healthBlue;
                    if (remaining > ordinary) remaining = ordinary;
                    if (remaining > 0)
                    {
                        game.QueuedBlueHealth = remaining;
                        EventRegister.SendEvent(EventRegisterEvents.AddQueuedBlueHealth);
                    }
                }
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
