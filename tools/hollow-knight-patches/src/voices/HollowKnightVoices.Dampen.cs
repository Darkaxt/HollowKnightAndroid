#if UNITY_ANDROID && !UNITY_EDITOR
using System.Collections.Generic;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Dampen Audio (V13). Lowers what the listener hears and never a volume setting or the mixer,
    /// so nothing low can be saved: after a crash or a kill the next start is as loud as before.
    /// </summary>
    public sealed partial class HollowKnightVoices
    {
        const float LongestStepSeconds = 0.1f;

        readonly VoiceDampen _dampen = new VoiceDampen();
        readonly List<AudioSource> _exempt = new List<AudioSource>();
        bool _lowered;
        float _listenerVolume = 1f; // what the game wants
        float _listenerSet;

        static bool DampenWanted()
        {
            if (!Settings.Dampen || !DampenAllowed) return false;
            // Asked only for an open conversation: without a hero the game searches for one.
            bool inConversation = !IsHeard && !VoiceMenusHost.MenuOpen &&
                _current._reading.InConversation(false) && _current._reading.InConversation(PlayerIsFree());
            return VoiceDampen.Wanted(Settings.Dampen, DampenAllowed, IsHeard, VoiceMenusHost.MenuOpen, inConversation);
        }

        static bool PlayerIsFree()
        {
            HeroController hero = HeroController.SilentInstance;
            return hero == null || !hero.controlReqlinquished;
        }

        void DampenGame()
        {
            bool wanted = DampenWanted();
            if (!wanted && !_lowered) return;
            // In real time: it also goes on while the game stands still, and does not jump after a pause.
            float gain = _dampen.Advance(Mathf.Min(Time.unscaledDeltaTime, LongestStepSeconds), wanted);
            if (!_lowered) StartLowering();
            else if (!Mathf.Approximately(AudioListener.volume, _listenerSet)) _listenerVolume = AudioListener.volume;
            if (!wanted && gain >= 1f)
            {
                GiveSoundBack();
                return;
            }
            AudioListener.volume = _listenerVolume * gain;
            _listenerSet = AudioListener.volume;
        }

        void StartLowering()
        {
            _lowered = true;
            _listenerVolume = AudioListener.volume;
            Exempt(_source);
            GameCameras cameras = GameCameras.instance;
            if (cameras != null) Exempt(SourceAt(cameras.cameraParent, "tk2dCamera/Audio/Dream Dialogue"));
            HeroController hero = HeroController.SilentInstance;
            if (hero != null) Exempt(SourceAt(hero.transform, "Sounds/Dream Nail"));
        }

        static AudioSource SourceAt(Transform root, string path)
        {
            Transform found = root != null ? root.Find(path) : null;
            return found != null ? found.GetComponent<AudioSource>() : null;
        }

        void Exempt(AudioSource source)
        {
            if (source == null || source.ignoreListenerVolume) return;
            source.ignoreListenerVolume = true;
            _exempt.Add(source);
        }

        void GiveSoundBack()
        {
            _dampen.Release();
            if (!_lowered) return;
            _lowered = false;
            AudioListener.volume = _listenerVolume;
            foreach (AudioSource source in _exempt)
                if (source != null) source.ignoreListenerVolume = false;
            _exempt.Clear();
        }

        string DescribeDampen()
        {
            return !DampenAllowed ? "refused" : _lowered ? _dampen.Gain.ToString("0.00") + "x" + _exempt.Count : "no";
        }
    }
}
#endif
