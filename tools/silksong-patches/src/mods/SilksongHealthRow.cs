#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;

namespace DualSouls.Mods.Silksong
{
    /// <summary>
    /// Draws the health row anew after a save state replaced the save (#209). The game does that only at a
    /// bench, so the masks of before stayed. Both displays show the same masks.
    /// </summary>
    static class SilksongHealthRow
    {
        public static void Redraw(GameManager game, HeroController hero)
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
            ReplaceBlueMasks(game, hero, data);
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

        // The game's own redraw sets the number to 0, so the masks are added through its queue, as from a cocoon.
        static void ReplaceBlueMasks(GameManager game, HeroController hero, PlayerData data)
        {
            int wanted = data.healthBlue;
            foreach (BlueHealth mask in Object.FindObjectsByType<BlueHealth>(FindObjectsInactive.Include, FindObjectsSortMode.None))
            {
                // Switched off first: that is where the game stops counting it.
                mask.gameObject.SetActive(false);
                Object.Destroy(mask.gameObject);
            }
            data.healthBlue = 0;
            game.QueuedBlueHealth = wanted;
            if (wanted <= 0) return;
            EventRegister.SendEvent(EventRegisterEvents.AddQueuedBlueHealth);
            if (wanted >= 9 && !hero.IsInLifebloodState) hero.QueueLifeBloodStateQuick();
            if (GlobalSettings.Gameplay.PoisonPouchTool != null && GlobalSettings.Gameplay.PoisonPouchTool.IsEquipped)
            {
                foreach (BlueHealth mask in Object.FindObjectsByType<BlueHealth>(FindObjectsInactive.Exclude, FindObjectsSortMode.None))
                {
                    PlayMakerFSM fsm = mask.GetComponent<PlayMakerFSM>();
                    if (fsm != null)
                    {
                        var isPoison = fsm.FsmVariables.FindFsmBool("Is Poison");
                        if (isPoison != null) isPoison.Value = true;
                    }
                    mask.CheckPoison();
                }
            }
        }
    }
}
#endif
