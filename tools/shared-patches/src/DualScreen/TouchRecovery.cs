using System;

namespace DualSouls.DualScreen
{
    /// <summary>
    /// Brings the lower screen and its touches back, at most once a second and only while the lower screen
    /// is wanted. When the display never became ready, the host makes another attempt. A capture that fails
    /// while the display starts rolls the whole display back, so then the host starts it again; one that is
    /// lost later only needs to be asked for again (#170).
    /// </summary>
    public sealed class TouchRecovery
    {
        readonly DirectDisplayHost _host;
        readonly Func<bool> _ready;
        readonly Action _capture;
        float _next;

        public TouchRecovery(DirectDisplayHost host, Func<bool> ready, Action capture)
        {
            _host = host ?? throw new ArgumentNullException(nameof(host));
            _ready = ready ?? throw new ArgumentNullException(nameof(ready));
            _capture = capture ?? throw new ArgumentNullException(nameof(capture));
        }

        /// <summary>
        /// Called every frame. Asking whether the capture is ready takes the frame's touches from the
        /// activity, also while no page reads them, so none waits and arrives late.
        /// </summary>
        public void Tick(float now)
        {
            if (!_host.ShouldBeActive) { _host.RetryActivation(); return; }
            if (_host.IsActive && _ready()) return;
            if (now < _next) return;
            _next = now + 1f;
            if (_host.IsActive) _capture();
            else _host.Reapply();
        }
    }
}
