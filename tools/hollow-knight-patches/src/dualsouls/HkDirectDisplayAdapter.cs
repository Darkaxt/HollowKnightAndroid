#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using DualSouls.DualScreen;
using DualSouls.Mods.HollowKnight;
using UnityEngine;

namespace HollowKnightPatches
{
    /// <summary>
    /// Owns the direct-display transport for the existing Dual Souls runtime.
    /// It creates no game UI; the reference partials continue to own every
    /// HUD, frame, page, overlay, and transition decision.
    /// </summary>
    public sealed class HkDirectDisplayAdapter : MonoBehaviour, IDirectDisplayContent
    {
        const int DisplayIndex = 1;
        const int AttributeLayer = 3;
        const int HudLayer = 6;
        const int TutorialLayer = 7;
        const int FallbackWidth = 1240;
        const int FallbackHeight = 1080;
        const string EnabledKey = "dualscreen_enabled";

        static HkDirectDisplayAdapter _instance;

        readonly List<Camera> _extraCameras = new List<Camera>(2);

        DirectDisplayPresentation _presentation;
        DirectDisplayHost _host;
        HKDualScreen _reference;
        int _displayCount;
        bool _shutdown;
        bool _contentDisposed;
        bool _blankOnDisable;

        internal Camera AttributeCamera =>
            _presentation != null ? _presentation.Camera : null;
        internal Camera HudCamera =>
            _presentation != null ? _presentation.OverlayCamera : null;
        internal int PanelWidth =>
            _presentation != null && _presentation.Width > 0
                ? _presentation.Width : FallbackWidth;
        internal int PanelHeight =>
            _presentation != null && _presentation.Height > 0
                ? _presentation.Height : FallbackHeight;
        internal int TargetDisplayIndex => DisplayIndex;
        internal bool IsTransportActive => _host != null && _host.IsActive;

        /// <summary>The content canvas root the lower-screen shell is built in.</summary>
        internal RectTransform ContentRoot =>
            _presentation != null && _presentation.Ready ? _presentation.Root : null;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        public static void Bootstrap()
        {
            HollowKnightModsRuntime.EnsureStarted();
            DualSouls.Voices.HollowKnightVoices.EnsureStarted();
            if (!IsProductionEnabled())
            {
                // Without a transport it only answers the test commands: no camera, touch or shell.
                HKDualScreen.EnsureStarted();
                return;
            }
            if (_instance != null) return;

            var go = new GameObject("__HollowKnightDualSoulsTransport__");
            DontDestroyOnLoad(go);
            _instance = go.AddComponent<HkDirectDisplayAdapter>();
        }

        /// <summary>On without a setting, as in the launcher and in Silksong: its export can fail.</summary>
        public static bool IsProductionEnabled() => PortSettings.GetBool(EnabledKey, true);

        static int ReadPositiveConfigInt(string key, int fallback)
        {
            return fallback;
        }

        static void TryStep(Action step, List<Exception> failures)
        {
            try { step(); }
            catch (Exception e) { failures.Add(e); }
        }

        static void LogFailures(string context, List<Exception> failures)
        {
            if (failures.Count > 0)
                Debug.LogError(new AggregateException(context, failures));
        }

        void Start()
        {
            _presentation = new DirectDisplayPresentation(
                transform,
                DisplayIndex,
                AttributeLayer,
                HudLayer,
                FallbackWidth,
                FallbackHeight,
                ReadPositiveConfigInt,
                DsTouch.Begin,
                () => DsTouch.Ready,
                () => DsTouch.SurfaceSize,
                () => DsTouch.SurfaceGeneration,
                DsTouch.Stop);
            _host = new DirectDisplayHost(
                requestActivation: RequestActivation,
                setPresentationVisible: visible =>
                {
                    if (_presentation != null) _presentation.SetVisible(visible);
                },
                setTouchFenceActive: SetTouchFenceActive,
                releasePresentation: ReleasePresentation,
                clock: () => Time.unscaledTime,
                isSurfaceSettled: () => _presentation != null && _presentation.IsCurrentSurfaceSettled(),
                invalidatePresentation: () => { if (_presentation != null) _presentation.InvalidateSurface(); });
            HKDualScreen.EnsureStarted();   // its report and test commands do not need the display
            _host.AttachContent(this);
            _host.SetEnabled(true);

            _displayCount = Display.displays.Length;
            Display.onDisplaysUpdated += OnDisplaysUpdated;
            _host.SetDisplayPresent(_displayCount > DisplayIndex);
        }

        void RequestActivation()
        {
            if (_shutdown || _host == null || _host.IsDisposed) return;
            StartCoroutine(Bringup());
        }

        IEnumerator Bringup()
        {
            var presentation = _presentation;
            var host = _host;
            if (presentation == null || host == null) yield break;

            int attempt = host.ActivationAttempt;
            yield return presentation.Bringup();
            if (_shutdown || host.IsDisposed || !ReferenceEquals(_host, host) ||
                !ReferenceEquals(_presentation, presentation) ||
                host.ActivationAttempt != attempt)
                yield break;

            bool present = Display.displays.Length > DisplayIndex;
            host.SetDisplayPresent(present);
            if (!present || !presentation.Ready)
            {
                // Publishing the display can have started the next attempt already.
                if (host.ActivationAttempt == attempt) host.SetPresentationReady(false);
                yield break;
            }

            if (_reference == null)
            {
                _reference = HKDualScreen.EnsureStarted();
                _reference.BindDirectDisplay(this);
            }

            host.SetPresentationReady(
                true,
                presentation.Width,
                presentation.Height);
            Debug.Log("[HK DualSouls] direct display ready " +
                      presentation.Width + "x" + presentation.Height);
        }

        void Update()
        {
            if (_shutdown || _host == null) return;
            try { _host.Tick(Time.unscaledTime); }
            catch (Exception e) { Debug.LogError("[HK DualSouls] lower screen could not be started again: " + e); }
        }

        void OnDisplaysUpdated()
        {
            int current = Display.displays.Length;
            _displayCount = current;
            bool present = current > DisplayIndex;
            var failures = new List<Exception>();

            if (!present)
            {
                TryStep(() =>
                {
                    if (_host != null) _host.SetDisplayPresent(false);
                }, failures);
                TryStep(() =>
                {
                    if (_presentation != null) _presentation.MarkUnavailable();
                }, failures);
            }
            else
            {
                TryStep(() =>
                {
                    if (_host != null) _host.SetDisplayPresent(true);
                }, failures);
            }
            LogFailures("[HK DualSouls] display update failed", failures);
        }

        void OnApplicationPause(bool paused)
        {
            var failures = new List<Exception>();
            bool present = Display.displays.Length > DisplayIndex;
            TryStep(() =>
            {
                if (_host != null) _host.SetDisplayPresent(present);
            }, failures);
            if (!present)
            {
                TryStep(() =>
                {
                    if (_presentation != null) _presentation.MarkUnavailable();
                }, failures);
            }
            TryStep(() =>
            {
                if (_host != null) _host.SetPaused(paused);
            }, failures);
            LogFailures("[HK DualSouls] pause transition failed", failures);
        }

        internal void SetProductEnabled(bool enabled)
        {
            if (_host == null) return;
            // Only a deliberate switch-off while the display is present and its
            // settled surface is usable may render a blank safety frame (#191).
            _blankOnDisable = !enabled && !_shutdown && _reference != null &&
                _host.IsActive && _presentation != null &&
                _presentation.IsCurrentSurfaceSettled();
            try { _host.SetEnabled(enabled); }
            finally { _blankOnDisable = false; }
        }

        internal Camera CreateRoleCamera(
            string name,
            int layer,
            int depth,
            CameraClearFlags clearFlags)
        {
            var go = new GameObject(name);
            go.transform.SetParent(transform, false);
            go.layer = layer;
            var camera = go.AddComponent<Camera>();
            camera.targetDisplay = DisplayIndex;
            camera.orthographic = true;
            camera.aspect = (float)PanelWidth / PanelHeight;
            camera.cullingMask = 1 << layer;
            camera.clearFlags = clearFlags;
            camera.backgroundColor = Color.black;
            camera.nearClipPlane = -100f;
            camera.farClipPlane = 100f;
            camera.allowHDR = false;
            camera.allowMSAA = false;
            camera.useOcclusionCulling = false;
            camera.depth = depth;
            _extraCameras.Add(camera);
            return camera;
        }

        internal void ConfigureSharedRoleCameras()
        {
            ConfigureRoleCamera(AttributeCamera, AttributeLayer, 99,
                                CameraClearFlags.Nothing);
            ConfigureRoleCamera(HudCamera, HudLayer, 100,
                                CameraClearFlags.Nothing);
        }

        static void ConfigureRoleCamera(
            Camera camera,
            int layer,
            int depth,
            CameraClearFlags clearFlags)
        {
            if (camera == null) return;
            camera.gameObject.layer = layer;
            camera.targetDisplay = DisplayIndex;
            camera.orthographic = true;
            camera.cullingMask = 1 << layer;
            camera.clearFlags = clearFlags;
            camera.backgroundColor = Color.black;
            camera.depth = depth;
        }

        internal void RenderBlackSafetyFrame(Camera clearCamera)
        {
            if (clearCamera == null) return;
            bool wasEnabled = clearCamera.enabled;
            CameraClearFlags oldFlags = clearCamera.clearFlags;
            int oldMask = clearCamera.cullingMask;
            try
            {
                clearCamera.enabled = false;
                clearCamera.targetDisplay = DisplayIndex;
                clearCamera.rect = new Rect(0f, 0f, 1f, 1f);
                clearCamera.clearFlags = CameraClearFlags.SolidColor;
                clearCamera.backgroundColor = Color.black;
                clearCamera.cullingMask = 0;
                clearCamera.Render();
            }
            finally
            {
                clearCamera.clearFlags = oldFlags;
                clearCamera.cullingMask = oldMask;
                clearCamera.enabled = wasEnabled;
            }
        }

        void SetTouchFenceActive(bool active)
        {
            if (!active) { DsTouch.Stop(); return; }
            if (!DsTouch.Begin())
                throw new InvalidOperationException("Secondary display input could not be captured");
        }

        public void SetTransportActive(bool active)
        {
            bool blank = !active && _blankOnDisable;
            _blankOnDisable = false;
            try
            {
                if (_reference != null) _reference.SetDirectDisplayActive(active);
            }
            finally
            {
                if (blank && _reference != null)
                    RenderBlackSafetyFrame(_reference.ClearCamera);
            }
        }

        public void OnPanelGeometry(float width, float height)
        {
            if (_reference != null)
                _reference.OnDirectPanelGeometry(width, height);
        }

        public void Dispose()
        {
            if (_contentDisposed) return;
            if (_reference != null)
                _reference.ShutdownDirectDisplayAndRestore();
            if (!_contentDisposed) OnReferenceTeardownComplete(_reference);
        }

        internal void OnReferenceTeardownComplete(HKDualScreen reference)
        {
            if (_contentDisposed) return;
            if (_reference != null && reference != null &&
                !ReferenceEquals(_reference, reference))
                throw new InvalidOperationException(
                    "unexpected Hollow Knight teardown owner");
            _reference = null;
            for (int i = 0; i < _extraCameras.Count; i++)
                if (_extraCameras[i] != null)
                    Destroy(_extraCameras[i].gameObject);
            _extraCameras.Clear();
            _contentDisposed = true;
        }

        internal void OnReferenceRestoreCompleted()
        {
            if (_host != null && !_host.IsDisposed)
                _host.AcknowledgeContentInactiveAndReconcile();
        }

        void ReleasePresentation()
        {
            if (_presentation == null) return;
            _presentation.Dispose();
            _presentation = null;
        }

        void OnApplicationQuit() { Shutdown(); }
        void OnDestroy() { Shutdown(); }

        void Shutdown()
        {
            if (_shutdown) return;
            _shutdown = true;
            if (ReferenceEquals(_instance, this)) _instance = null;

            var failures = new List<Exception>();
            TryStep(() => Display.onDisplaysUpdated -= OnDisplaysUpdated, failures);
            if (_host != null) TryStep(() => _host.Dispose(), failures);
            _host = null;
            TryStep(DsTouch.Stop, failures);
            TryStep(ReleasePresentation, failures);
            LogFailures("[HK DualSouls] shutdown failed", failures);
        }
    }
}
#endif
