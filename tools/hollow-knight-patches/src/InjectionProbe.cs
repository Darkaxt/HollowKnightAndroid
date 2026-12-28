using UnityEngine;

namespace HollowKnightPatches
{
    // Proof in the log that our code runs inside the game, and which settings reached it.
    public static class InjectionProbe
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void AfterSceneLoad()
        {
            Debug.Log("[DualSouls][HK] injection probe loaded; settings: " + PortSettings.Describe());
        }
    }
}
