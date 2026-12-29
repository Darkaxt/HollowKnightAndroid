using System;
using System.Collections.Generic;
using System.Runtime.ExceptionServices;

namespace DualSouls.DualScreen
{
    /// <summary>
    /// Owns the pure lifecycle state around a direct-display presentation.
    /// Unity display activation and rendering remain behind injected callbacks.
    /// </summary>
    public sealed class DirectDisplayHost : IDisposable
    {
        /// <summary>
        /// Seconds between a failed attempt and the next. Nothing waits for the lower screen's surface
        /// then, so work that must not run beside its creation gets its turn (#170, #177).
        /// </summary>
        public const float RetryGap = 1f;

        readonly Action _requestActivation;
        readonly Action<bool> _setPresentationVisible;
        readonly Action<bool> _setTouchFenceActive;
        readonly Action _releasePresentation;
        readonly Func<float> _clock;
        readonly Func<bool> _isSurfaceSettled;
        readonly Action _invalidatePresentation;

        IDirectDisplayContent _content;
        bool _displayPresent;
        bool _presentationReady;
        bool _paused;
        bool _enabled = true;
        bool _active;
        bool _disposed;
        bool _activationRequested;
        bool _reconciliationPending;
        float _retryAt = float.NegativeInfinity;
        float _reapplyAt = float.NegativeInfinity;
        float _panelWidth;
        float _panelHeight;

        public DirectDisplayHost(
            Action requestActivation,
            Action<bool> setPresentationVisible,
            Action<bool> setTouchFenceActive,
            Action releasePresentation,
            Func<float> clock = null,
            Func<bool> isSurfaceSettled = null,
            Action invalidatePresentation = null)
        {
            _requestActivation = requestActivation ?? throw new ArgumentNullException(nameof(requestActivation));
            _setPresentationVisible = setPresentationVisible ?? throw new ArgumentNullException(nameof(setPresentationVisible));
            _setTouchFenceActive = setTouchFenceActive ?? throw new ArgumentNullException(nameof(setTouchFenceActive));
            _releasePresentation = releasePresentation ?? throw new ArgumentNullException(nameof(releasePresentation));
            _clock = clock;
            _isSurfaceSettled = isSurfaceSettled;
            _invalidatePresentation = invalidatePresentation;
        }

        public bool DisplayPresent => _displayPresent;
        public bool PresentationReady => _presentationReady;
        public bool IsPaused => _paused;
        public bool IsEnabled => _enabled;
        public bool IsActive => _active;
        public bool IsFallback => !_active;
        public bool IsDisposed => _disposed;
        /// <summary>Counts the attempts; one that is no longer the latest has nothing to report.</summary>
        public int ActivationAttempt { get; private set; }
        /// <summary>What the last observations ask for; a failed step can leave <see cref="IsActive"/> behind it.</summary>
        public bool ShouldBeActive => !_disposed && _enabled && _displayPresent && _presentationReady && !_paused;

        /// <summary>
        /// Records physical display presence. A transition from absent to
        /// present starts one activation attempt for that presence generation.
        /// Repeated observations of the same generation are suppressed.
        /// </summary>
        public void SetDisplayPresent(bool present)
        {
            if (_disposed) return;

            if (!present)
            {
                _displayPresent = false;
                _presentationReady = false;
                _retryAt = float.NegativeInfinity;
                CancelPendingAcquisition();
                ApplyActiveState();
                return;
            }

            if (!_displayPresent)
            {
                // Readiness and activation ownership never carry across a
                // detach/reattach boundary.
                _displayPresent = true;
                _presentationReady = false;
                _activationRequested = false;
            }

            ApplyActiveState();
            RequestActivationIfNeeded();
        }

        /// <summary>
        /// Publishes presentation readiness and its measured geometry. A stale
        /// readiness result received after display loss is ignored.
        /// </summary>
        public void SetPresentationReady(bool ready, float width = 0f, float height = 0f)
        {
            if (_disposed) return;
            if (ready && !_displayPresent) return;

            if (ready)
            {
                bool geometryChanged = !_presentationReady ||
                    width != _panelWidth || height != _panelHeight;
                if (geometryChanged && _content != null)
                {
                    try { _content.OnPanelGeometry(width, height); }
                    catch { EndFailedAttempt(); throw; }
                }

                // Geometry and readiness commit only after the content accepts
                // the publication. A throw leaves the previous state intact.
                _panelWidth = width;
                _panelHeight = height;
                _presentationReady = true;
                _activationRequested = false;
            }
            else
            {
                // A surface lost after it was ready starts again at once; only a failed attempt waits.
                if (_activationRequested && !_presentationReady) EndFailedAttempt();
                _presentationReady = false;
                _activationRequested = false;
            }

            ApplyActiveState();
        }

        void EndFailedAttempt()
        {
            _activationRequested = false;
            if (_clock != null) _retryAt = _clock() + RetryGap;
        }

        public void SetPaused(bool paused)
        {
            if (_disposed) return;
            _paused = paused;
            if (paused)
            {
                // Returning from pause must settle the recreated surface again (#190).
                _presentationReady = false;
                if (_activationRequested) CancelPendingAcquisition();
                else if (_invalidatePresentation != null) _invalidatePresentation();
            }
            try { ApplyActiveState(); }
            finally { RequestActivationIfNeeded(); }
        }

        /// <summary>
        /// Per-frame reconciliation shared by both games: verifies the settled
        /// surface (polling touches every frame), retries a failed activation,
        /// and reapplies a failed activation step at most once a second (#170, #190).
        /// </summary>
        public bool Tick(float now)
        {
            if (_disposed) return false;
            if (!VerifySurface()) return false;
            if (!ShouldBeActive) { RetryActivation(); return false; }
            if (_active) return true;
            if (now < _reapplyAt) return false;
            _reapplyAt = now + RetryGap;
            Reapply();
            return _active;
        }

        /// <summary>
        /// Checks that the currently reported surface is still the one that was
        /// settled. If not, drops readiness in both host and presentation in this
        /// same frame, turns cameras off, and starts a fresh settle (#190).
        /// </summary>
        public bool VerifySurface()
        {
            if (_disposed || !_presentationReady || _isSurfaceSettled == null) return true;
            if (_isSurfaceSettled()) return true;
            _presentationReady = false;
            _activationRequested = false;
            if (_invalidatePresentation != null) _invalidatePresentation();
            ApplyActiveState();
            RequestActivationIfNeeded();
            return false;
        }

        /// <summary>
        /// Enables or disables product ownership of the secondary display.
        /// Disabling is the same ordered transition used for pause and loss:
        /// touch is released first, then content restores, then presentation
        /// visibility is removed. Presence/readiness remain available so an
        /// enabled toggle can resume without rebuilding the display.
        /// </summary>
        public void SetEnabled(bool enabled)
        {
            if (_disposed) return;
            if (_enabled != enabled) _enabled = enabled;
            if (!enabled) CancelPendingAcquisition();
            // Reconcile even when the desired value is unchanged. A prior
            // activation/deactivation callback may have thrown after the
            // desired flag was committed, leaving actual state retryable.
            ApplyActiveState();
            RequestActivationIfNeeded();
        }

        void CancelPendingAcquisition()
        {
            if (!_activationRequested) return;
            _activationRequested = false;
            ActivationAttempt++;
            _retryAt = float.NegativeInfinity;
            var failures = new List<Exception>();
            TryStep(() => { if (_invalidatePresentation != null) _invalidatePresentation(); }, failures);
            TryStep(() => _setTouchFenceActive(false), failures);
            TryStep(() => _setPresentationVisible(false), failures);
            if (failures.Count > 0) ThrowFailures(failures);
        }

        /// <summary>
        /// Commits a content owner's successful out-of-band deactivation
        /// retry, then reconciles the current desired state. This closes the
        /// gap left when an earlier Deactivate callback threw after the other
        /// transport layers had already been released.
        /// </summary>
        public void AcknowledgeContentInactiveAndReconcile()
        {
            if (_disposed) return;
            // A failed deactivation may have left touch, content, or
            // presentation in different states. Force one complete replay in
            // the direction currently desired instead of trusting any layer.
            _reconciliationPending = true;
            ApplyActiveState();
            RequestActivationIfNeeded();
        }

        /// <summary>Tries once more what a failed step left undone.</summary>
        public void Reapply()
        {
            if (!_disposed) ApplyActiveState();
        }

        /// <summary>
        /// Starts another attempt when the lower screen is wanted, not ready, and no attempt runs.
        /// Safe to call every frame: <see cref="RetryGap"/> is kept.
        /// </summary>
        public void RetryActivation()
        {
            RequestActivationIfNeeded();
        }

        void RequestActivationIfNeeded()
        {
            if (_disposed || !_enabled || !_displayPresent || _paused ||
                _presentationReady || _activationRequested)
                return;
            if (_clock != null && _clock() < _retryAt) return;

            _activationRequested = true;
            ActivationAttempt++;
            try
            {
                _requestActivation();
            }
            catch
            {
                // Presence was observed, but this generation has not acquired
                // an activation request and the same observation must retry.
                EndFailedAttempt();
                throw;
            }
        }

        /// <summary>
        /// Attaches the one content owner released by this host. Callers should
        /// normally attach after the presentation is measured and before they
        /// publish readiness; late attachment is safely re-ordered.
        /// </summary>
        public void AttachContent(IDirectDisplayContent content)
        {
            if (content == null) throw new ArgumentNullException(nameof(content));
            if (_disposed) throw new ObjectDisposedException(nameof(DirectDisplayHost));
            if (ReferenceEquals(_content, content)) return;
            if (_content != null)
                throw new InvalidOperationException("Direct-display content is already attached.");

            bool wasActive = _active;
            if (wasActive) Deactivate();

            Exception failure = null;
            try
            {
                if (_presentationReady)
                    content.OnPanelGeometry(_panelWidth, _panelHeight);
            }
            catch (Exception e)
            {
                failure = e;
            }

            if (failure == null)
            {
                _content = content;
                try
                {
                    ApplyActiveState();
                }
                catch (Exception e)
                {
                    // The attachment did not complete. Activation already ran
                    // its own transport rollback; ownership returns to caller.
                    _content = null;
                    failure = e;
                }
            }

            if (failure == null) return;

            var failures = new List<Exception> { failure };
            if (wasActive && !_active)
                TryStep(ApplyActiveState, failures);
            ThrowFailures(failures);
        }

        void ApplyActiveState()
        {
            bool shouldBeActive = ShouldBeActive;
            if (!_reconciliationPending && shouldBeActive == _active) return;
            if (shouldBeActive) Activate();
            else Deactivate();
        }

        void Activate()
        {
            if (_isSurfaceSettled != null && !_isSurfaceSettled())
            {
                _presentationReady = false;
                _activationRequested = false;
                if (_invalidatePresentation != null) _invalidatePresentation();
                if (_active || _reconciliationPending) Deactivate();
                RequestActivationIfNeeded();
                return;
            }

            Exception activationFailure = null;
            try
            {
                _setPresentationVisible(true);
                if (_content != null) _content.SetTransportActive(true);
                _setTouchFenceActive(true);
            }
            catch (Exception e)
            {
                activationFailure = e;
            }

            if (activationFailure == null)
            {
                _active = true;
                _reconciliationPending = false;
                return;
            }

            // Activation is transactional. Roll back every layer in the same
            // safe order as ordinary deactivation, even if rollback also fails.
            var failures = new List<Exception> { activationFailure };
            TryStep(() => _setTouchFenceActive(false), failures);
            if (_content != null)
                TryStep(() => _content.SetTransportActive(false), failures);
            TryStep(() => _setPresentationVisible(false), failures);
            _active = false;
            _reconciliationPending = failures.Count > 1;
            ThrowFailures(failures);
        }

        void Deactivate()
        {
            var failures = new List<Exception>();
            TryStep(() => _setTouchFenceActive(false), failures);
            if (_content != null)
                TryStep(() => _content.SetTransportActive(false), failures);
            TryStep(() => _setPresentationVisible(false), failures);

            if (failures.Count == 0)
            {
                _active = false;
                _reconciliationPending = false;
                return;
            }

            // Desired state was recorded by the setter, but the actual state is
            // not cleanly inactive. Keep it retryable on the same publication.
            _active = true;
            _reconciliationPending = true;
            ThrowFailures(failures);
        }

        static void TryStep(Action step, List<Exception> failures)
        {
            try { step(); }
            catch (Exception e) { failures.Add(e); }
        }

        static void ThrowFailures(List<Exception> failures)
        {
            if (failures.Count == 0) return;
            if (failures.Count == 1)
                ExceptionDispatchInfo.Capture(failures[0]).Throw();
            throw new AggregateException(failures);
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _active = false;
            _displayPresent = false;
            _presentationReady = false;
            _activationRequested = false;
            _reconciliationPending = false;

            // Teardown always attempts the complete final sequence and reports
            // every failure after the last owned resource has been released.
            var content = _content;
            var failures = new List<Exception>();
            TryStep(() => _setTouchFenceActive(false), failures);
            if (content != null)
                TryStep(() => content.SetTransportActive(false), failures);
            TryStep(() => _setPresentationVisible(false), failures);
            if (content != null)
                TryStep(content.Dispose, failures);
            _content = null;
            TryStep(_releasePresentation, failures);
            ThrowFailures(failures);
        }
    }
}
