// The lower screen's touches in both games. The Android surface consumes them
// before Unity can turn them into global touches, mouse clicks or anyKeyDown.
// JNI carries only pointer events; Unity still renders directly to its own
// secondary surface. Hollow Knight read them through Unity's Input System
// before, which lost all of them after a cold start with a loaded save (#164).

#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using UnityEngine;

public static partial class DsTouch
{
    const int Header = 5, Stride = 5;
    static AndroidJavaObject _activity;
    static double[] _batch = Array.Empty<double>();
    static int _frame = -1, _contacts;
    static Vector2 _last;

    public static bool Ready
    {
        get { Refresh(); return _batch.Length >= Header && _batch[3] != 0; }
    }

    public static long Generation
    {
        get { Refresh(); return _batch.Length >= Header ? (long)_batch[0] : -1; }
    }

    public static long SurfaceGeneration
    {
        get { Refresh(); return _batch.Length >= Header ? (long)_batch[4] : -1; }
    }

    public static Vector2 SurfaceSize
    {
        get
        {
            Refresh();
            return _batch.Length >= Header
                ? new Vector2((float)_batch[1], (float)_batch[2]) : Vector2.zero;
        }
    }

    public static bool Begin()
    {
        if (_activity != null) return true;
        try
        {
            using (var player = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                _activity = player.GetStatic<AndroidJavaObject>("currentActivity");
            if (_activity == null) throw new InvalidOperationException("No player activity");
            _activity.Call("setSecondaryDisplayEnabled", true);
            _frame = -1;
            _batch = Array.Empty<double>();
            return true;
        }
        catch (Exception e)
        {
            Debug.LogError("[DsTouch] cannot capture secondary input: " + e);
            Stop();
            return false;
        }
    }

    /// <summary>
    /// Asks again for a capture that is not ready. The activity's monitor ends itself after an error, and
    /// only a new request starts it (#170); while it runs, a request changes nothing.
    /// </summary>
    public static void Capture()
    {
        if (_activity == null) { Begin(); return; }
        try { _activity.Call("setSecondaryDisplayEnabled", true); }
        catch (Exception e)
        {
            Debug.LogError("[DsTouch] cannot capture secondary input again: " + e);
            Stop();
        }
    }

    public static void Stop()
    {
        if (_activity != null)
        {
            try { _activity.Call("setSecondaryDisplayEnabled", false); }
            catch (Exception e) { Debug.LogError("[DsTouch] cannot hide secondary window: " + e); }
            _activity.Dispose();
            _activity = null;
        }
        _frame = -1;
        _batch = Array.Empty<double>();
    }

    static void Refresh()
    {
        if (_activity == null || _frame == Time.frameCount) return;
        _frame = Time.frameCount;
        try
        {
            _batch = _activity.Call<double[]>("pollSecondaryDisplayTouches");
            if (_batch == null || _batch.Length < Header || (_batch.Length - Header) % Stride != 0)
                throw new InvalidOperationException("Invalid secondary touch batch");
            for (int i = Header; i < _batch.Length; i += Stride)
            {
                if ((TouchPhase)(int)_batch[i + 1] != TouchPhase.Began) continue;
                _contacts++;
                _last = new Vector2((float)_batch[i + 2], (float)_batch[i + 3]);
            }
        }
        catch (Exception e)
        {
            Debug.LogError("[DsTouch] secondary input stopped: " + e);
            Stop();
        }
    }

    public static void CollectSecondScreen(List<Point> into)
    {
        into.Clear();
        if (!Ready) return;
        for (int i = Header; i < _batch.Length; i += Stride)
        {
            into.Add(new Point
            {
                FingerId = (int)_batch[i],
                Phase = (TouchPhase)(int)_batch[i + 1],
                Position = MapToCanvas(new Vector2((float)_batch[i + 2], (float)_batch[i + 3]),
                                       DsFrame.LayoutSize, DsFrame.InputHeight),
                Time = _batch[i + 4] / 1000.0,
            });
        }
    }

    /// <summary>For the test command "touch": what the lower screen has reported since the game started.</summary>
    public static string Describe()
    {
        return "lower ready=" + Ready + " surface=" + SurfaceSize.x + "x" + SurfaceSize.y +
            " generation=" + Generation + " contacts=" + _contacts +
            " last=" + _last.x.ToString("0.000") + "," + _last.y.ToString("0.000");
    }

    // Surface-local fractions and the actual canvas rect share the same
    // viewport. No display-height guess, screen-point projection or main-screen
    // resolution enters this mapping, even with system bars or display scaling.
    public static Vector2 MapToCanvas(Vector2 normalized, Vector2 canvasSize, float layoutHeight)
    {
        return new Vector2(normalized.x * canvasSize.x, layoutHeight - normalized.y * canvasSize.y);
    }
}
#endif
