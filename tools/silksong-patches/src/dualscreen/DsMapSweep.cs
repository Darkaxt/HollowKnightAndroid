// DsMapSweep -- the full map's cheap periodic check for newly unlocked zones.
// The map view that runs it, and the full refresh it avoids, are in DsMapView.cs.

#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Reflection;
using UnityEngine;

public partial class DsMapView
{
    static MethodInfo s_enableUnlocked;
    static bool s_enableUnlockedLooked;
    static readonly object[] s_allZones = { null };

    /// <summary>
    /// The full map's periodic sweep: switch on any zone unlocked since the
    /// last refresh, and say whether there was one.
    ///
    /// GameMap.EnableUnlockedAreas(null) is the part of WorldMap that decides
    /// what is unlocked, and on its own it is cheap: a SetActive per zone
    /// parent, which does nothing to a zone that is already on. The rest of
    /// WorldMap -- markers, the scroll bounds over every visible room -- and
    /// our own measurement only need redoing when the set actually changed,
    /// so a change returns true and the caller does the full refresh.
    ///
    /// It is private, hence the reflection. Anything going wrong also returns
    /// true: the full refresh is always correct, only slower.
    /// </summary>
    bool SweepForNewAreas()
    {
        if (!s_enableUnlockedLooked)
        {
            s_enableUnlockedLooked = true;
            s_enableUnlocked = typeof(GameMap).GetMethod("EnableUnlockedAreas",
                BindingFlags.Instance | BindingFlags.NonPublic);
            if (s_enableUnlocked == null)
                Debug.LogWarning("[DsMap] GameMap.EnableUnlockedAreas not found; the full map refreshes the slow way");
        }
        if (s_enableUnlocked == null) return true;

        // Like the full refresh, it ends by switching the game's own display
        // quads on, on the MAIN screen. See EnsureContent's finally.
        bool wasShowing = GameMapShowing;
        try
        {
            s_enableUnlocked.Invoke(_map, s_allZones);
        }
        catch (Exception e)
        {
            Debug.LogWarning("[DsMap] full-map sweep: " + (e.InnerException ?? e).Message);
            return true;
        }
        finally
        {
            CameraRenderToMesh.SetActive(CameraRenderToMesh.ActiveSources.GameMap, wasShowing);
        }

        int now = CountActiveAreas();
        if (now == _worldAreas) return false;
        Debug.Log("[DsMap] full map: " + _worldAreas + " -> " + now + " zones; refreshing");
        return true;
    }
}
#endif
