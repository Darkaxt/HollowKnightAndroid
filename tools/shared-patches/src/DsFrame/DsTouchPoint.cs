// The pointer event the shared gesture recogniser consumes, filled from the
// activity's JNI batch (DsTouch.cs).

#if UNITY_ANDROID && !UNITY_EDITOR
using UnityEngine;

public static partial class DsTouch
{
    public struct Point
    {
        public int FingerId;
        public TouchPhase Phase;
        public Vector2 Position;
        public double Time;
    }
}
#endif
