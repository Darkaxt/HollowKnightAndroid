// FrameDeadlineHint -- report each frame's work to Android's performance
// hints, so the CPU runs fast enough for frames to make the compositor's
// pickup (issue #17).
//
// The deciding half is in the game shell (tools/depot-to-apk/shell/
// FrameDeadline.java): it knows the system's per-frame deadline and owns the
// hint session. All it is missing is how long each frame actually took, and
// only the engine knows that, so this hands it over once per frame.
//
// "Work" is the previous frame's main-thread time (Unity's CPU Main Thread
// Frame Time, which leaves out the wait for the frame cap) plus its GPU time,
// plus RenderTailNs for the render thread finishing after the main thread
// does. On the Thor at 60 fps that adds up to within a millisecond of the
// measured time from a frame starting to it being done.
//
// One cached JNI call per frame and no allocation. Off with Direct present,
// since that is the mode that needs the deadline.

#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using Unity.Profiling;
using Unity.Profiling.LowLevel.Unsafe;
using UnityEngine;

namespace DualSouls.Controllers
{
    public class FrameDeadlineHint : MonoBehaviour
    {
        const string Tag = "[FrameDeadline] ";
        const long RenderTailNs = 1_500_000;

        ProfilerRecorder _main, _gpu;
        IntPtr _class, _report;
        readonly jvalue[] _args = new jvalue[1];

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        static void Bootstrap()
        {
            var go = new GameObject("FrameDeadlineHint");
            DontDestroyOnLoad(go);
            go.AddComponent<FrameDeadlineHint>();
        }

        void Start()
        {
            try
            {
                // Asked first: where it is off, nothing may be left recording.
                using (var cls = new AndroidJavaClass("dev.silksong.shell.FrameDeadline"))
                {
                    // Off with Direct present off, and before Android 13.
                    if (!cls.CallStatic<bool>("enabled"))
                    {
                        Stop();
                        return;
                    }
                    _class = AndroidJNI.NewGlobalRef(cls.GetRawClass());
                }
                _main = Recorder("CPU Main Thread Frame Time");
                _gpu = Recorder("GPU Frame Time");
                if (!_main.Valid)
                {
                    Debug.LogWarning(Tag + "no main-thread frame time in this player; not reporting");
                    Stop();
                    return;
                }
                _report = AndroidJNI.GetStaticMethodID(_class, "report", "(J)V");
                if (_report == IntPtr.Zero) throw new MissingMethodException("FrameDeadline.report");
                Debug.Log(Tag + "reporting frame work (gpu " + (_gpu.Valid ? "included" : "unavailable") + ")");
            }
            catch (Exception e)
            {
                Debug.LogWarning(Tag + "off: " + e.Message);
                Stop();
            }
        }

        // OnDestroy releases whatever had been started; no LateUpdate before it.
        void Stop()
        {
            enabled = false;
            Destroy(gameObject);
        }

        // Unity's built-in counters are listed by name, not by a fixed category,
        // so look the handle up the same way ProfilerTopMarkers does.
        static ProfilerRecorder Recorder(string name)
        {
            var handles = new List<ProfilerRecorderHandle>();
            ProfilerRecorderHandle.GetAvailable(handles);
            foreach (var h in handles)
            {
                try
                {
                    if (ProfilerRecorderHandle.GetDescription(h).Name != name) continue;
                    var rec = new ProfilerRecorder(h, 1);
                    rec.Start();
                    return rec;
                }
                catch (Exception) { }
            }
            return default(ProfilerRecorder);
        }

        void LateUpdate()
        {
            long main = _main.LastValue;
            if (main <= 0) return;
            long gpu = _gpu.Valid ? Math.Max(0, _gpu.LastValue) : 0;
            _args[0].j = main + gpu + RenderTailNs;
            AndroidJNI.CallStaticVoidMethod(_class, _report, _args);
        }

        void OnDestroy()
        {
            _main.Dispose();
            _gpu.Dispose();
            if (_class != IntPtr.Zero) AndroidJNI.DeleteGlobalRef(_class);
        }
    }
}
#endif
