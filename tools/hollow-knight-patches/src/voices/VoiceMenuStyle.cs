#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.Audio;
using UnityEngine.UI;
using UnityEngine.Video;

namespace DualSouls.Voices
{
    /// <summary>
    /// "Reclaim Hallownest", the menu style with the video, in the game's own list of styles (V17, row 53).
    ///
    /// After MenuTheme of Hallownest Vocalized's audio loader
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized-AudioLoader, MIT). The game's setting
    /// keeps the last style of its own, so without the voices it finds one that is there.
    /// </summary>
    static class VoiceMenuStyle
    {
        internal const string DisplayName = "Reclaim Hallownest";

        static readonly FieldInfo Places =
            typeof(MenuStyleSetting).GetField("indexList", BindingFlags.Instance | BindingFlags.NonPublic);

        static MenuStyles _styles;
        static MenuStyles.MenuStyle _ours;
        static int _index, _gameStyle;
        static bool _loading;
        static string _unlocking = "";
        internal static string Problem;

        static bool Offered { get { return _styles != null && _ours != null && _ours.enabled; } }

        internal static void Loading()
        {
            _loading = true;
            // The game deletes this key once it has read it.
            _unlocking = Platform.Current.LocalSharedData.GetString("unlockedMenuStyle", "");
        }

        internal static void Loaded(MenuStyles styles)
        {
            _loading = false;
            if (!ReferenceEquals(_styles, styles))
            {
                _styles = null;
                _ours = null;
                if (styles.styles == null || !HollowKnightVoiceExtras.Video.Installed) return;
                Add(styles);
            }
            if (!Offered) return;

            if (styles.CurrentStyle != _index) _gameStyle = styles.CurrentStyle;
            bool unlocked = _unlocking.Length > 0 && styles.CurrentStyle != _index &&
                styles.styles[styles.CurrentStyle].unlockKey == _unlocking;
            _unlocking = "";
            if (VoiceExtraChoices.SelectsOurStyle(HollowKnightVoices.Settings.MenuStyle, unlocked))
            {
                // The game's style never shows: its switch waits a frame, and this one replaces it.
                styles.SetStyle(_index, false, false);
                Choose(VoiceExtraChoices.StyleOurs);
            }
            else if (unlocked) Choose(VoiceExtraChoices.StyleGame);
            RefreshOption();
        }

        /// <summary>Back in the choice of a title that already has it; it stands there only once.</summary>
        internal static void OfferAgain()
        {
            if (_styles == null || _ours == null) return;
            _ours.enabled = true;
            Problem = null;
        }

        /// <summary>
        /// The menu's line only ever adds to its list of places, so after a change it would choose other
        /// styles than it names. When it is on the screen it reads the styles again here, else when it opens.
        /// </summary>
        static void RefreshOption()
        {
            foreach (MenuStyleSetting option in Resources.FindObjectsOfTypeAll<MenuStyleSetting>())
            {
                var places = Places != null ? Places.GetValue(option) as List<int> : null;
                if (places == null) continue;
                places.Clear();
                if (!option.isActiveAndEnabled) continue;
                option.enabled = false;
                option.enabled = true;
            }
        }

        static void Choose(string style)
        {
            VoiceSettings settings = HollowKnightVoices.Settings;
            if (settings.MenuStyle == style) return;
            settings.MenuStyle = style;
            settings.Save();
        }

        internal static bool GameMaySave(MenuStyles styles, int index)
        {
            if (!ReferenceEquals(_styles, styles) || _ours == null) return true;
            if (index == _index)
            {
                if (!_loading && HollowKnightVoices.Active) Choose(VoiceExtraChoices.StyleOurs);
                return false;
            }
            _gameStyle = index;
            if (!_loading && HollowKnightVoices.Active) Choose(VoiceExtraChoices.StyleGame);
            return true;
        }

        static void Add(MenuStyles styles)
        {
            Problem = null;
            var shown = new GameObject("HallownestVocalizedStyle");
            shown.SetActive(false);
            shown.transform.SetParent(styles.transform, false);
            shown.transform.localPosition = new Vector3(0f, -1.2f, 0f);
            shown.AddComponent<VoiceMenuStyleScene>().Build();

            AudioMixer music = FindMusic();
            _ours = new MenuStyles.MenuStyle
            {
                enabled = true,
                displayName = DisplayName,
                styleObject = shown,
                cameraColorCorrection = new MenuStyles.MenuStyle.CameraCurves(),
                musicSnapshot = music != null ? music.FindSnapshot("Silent") : null,
                titleIndex = -1,
                unlockKey = "",
                achievementKeys = new string[0],
            };
            _index = styles.styles.Length;
            var all = new MenuStyles.MenuStyle[_index + 1];
            styles.styles.CopyTo(all, 0);
            all[_index] = _ours;
            styles.styles = all;
            _styles = styles;
            _gameStyle = styles.CurrentStyle;
        }

        internal static AudioMixer FindMusic()
        {
            foreach (AudioMixer mixer in Resources.FindObjectsOfTypeAll<AudioMixer>())
                if (mixer.name == "Music") return mixer;
            return null;
        }

        /// <summary>The video cannot be shown: the game's style again, and the player's choice stays as it is.</summary>
        internal static void Failed(string problem)
        {
            Problem = problem;
            Debug.LogWarning("[HK voices] menu style: " + problem);
            Remove();
        }

        /// <summary>
        /// Takes the style out of the choice. Its place in the list stays until the title goes: the game is
        /// about to fade out what stands there.
        /// </summary>
        internal static void Remove()
        {
            if (_styles == null || _ours == null) return;
            _ours.enabled = false;
            if (_styles.CurrentStyle == _index) _styles.SetStyle(_gameStyle, false, false);
            RefreshOption();
        }

        internal static string Command(string verb)
        {
            switch (verb)
            {
                case "": return Describe();
                case "forget":
                    Choose("");
                    return Describe();
                case "ours":
                case "game":
                    if (!Offered) return "error the style is not in the menu";
                    _styles.SetStyle(verb == "ours" ? _index : _gameStyle, true);
                    return Describe();
                default: return "error voice extras style [ours|game|forget]";
            }
        }

        internal static string Describe()
        {
            string text = "style: choice=" + HollowKnightVoices.Settings.MenuStyle + " offered=" + Offered;
            if (_styles != null && _ours != null)
            {
                text += " shown=" + (_styles.CurrentStyle == _index ? "ours" : _styles.CurrentStyle.ToString());
                if (_ours.styleObject != null) text += " " + _ours.styleObject.GetComponent<VoiceMenuStyleScene>().Describe();
            }
            return Problem == null ? text : text + " problem=" + Problem;
        }
    }

    /// <summary>The video behind the title and its music. The bundle is in memory only while they show.</summary>
    sealed class VoiceMenuStyleScene : MonoBehaviour
    {
        const float Volume = 0.72f;

        VideoPlayer _video;
        AudioSource _videoSound, _music;
        AssetBundleRequest _clip, _song;
        GameObject _blur;
        bool _holds, _running;

        // The game reads the volumes of the sources before it fades them, so they are here from the start.
        internal void Build()
        {
            _videoSound = AddSource(true);
            _videoSound.outputAudioMixerGroup = FindGroup("Atmos");
            _music = AddSource(false);
            AudioMixer mixer = VoiceMenuStyle.FindMusic();
            if (mixer != null) _music.outputAudioMixerGroup = mixer.outputAudioMixerGroup;

            _video = gameObject.AddComponent<VideoPlayer>();
            _video.playOnAwake = false;
            _video.isLooping = true;
            _video.source = VideoSource.VideoClip;
            _video.renderMode = VideoRenderMode.CameraFarPlane;
            _video.targetCameraAlpha = 0.7f;
            _video.audioOutputMode = VideoAudioOutputMode.AudioSource;
            _video.errorReceived += (player, message) => Fail(message);
        }

        AudioSource AddSource(bool loop)
        {
            var source = gameObject.AddComponent<AudioSource>();
            source.playOnAwake = false;
            source.loop = loop;
            source.volume = Volume;
            source.spatialBlend = 0f;
            source.dopplerLevel = 0f;
            return source;
        }

        static AudioMixerGroup FindGroup(string name)
        {
            foreach (AudioMixerGroup group in Resources.FindObjectsOfTypeAll<AudioMixerGroup>())
                if (group.name == name) return group;
            return null;
        }

        void OnEnable()
        {
            _blur = GameObject.Find("BlurPlane (1)");
            if (_blur != null) _blur.SetActive(false);
            _holds = true;
            HollowKnightVoiceExtras.Video.Acquire();
        }

        void OnDisable()
        {
            if (_blur != null) _blur.SetActive(true);
            _blur = null;
            _running = false;
            _clip = _song = null;
            if (_video != null)
            {
                _video.Stop();
                _video.clip = null;
            }
            if (_music != null)
            {
                _music.Stop();
                _music.clip = null;
            }
            if (!_holds) return;
            _holds = false;
            HollowKnightVoiceExtras.Video.Release();
        }

        void Update()
        {
            if (_running || !_holds || !HollowKnightVoiceExtras.Video.Done) return;
            try { Begin(); }
            catch (Exception e) { Fail(e.Message); }
        }

        void Begin()
        {
            AssetBundle bundle = HollowKnightVoiceExtras.Video.Bundle;
            if (bundle == null)
            {
                Fail("the file cannot be read");
                return;
            }
            if (_clip == null)
            {
                _clip = bundle.LoadAssetAsync<VideoClip>("Sequence_03");
                _song = bundle.LoadAssetAsync<AudioClip>("HV_Title_Card_music_compressed");
            }
            if (!_clip.isDone || !_song.isDone) return;
            var clip = _clip.asset as VideoClip;
            Camera camera = GameCameras.instance != null ? GameCameras.instance.mainCamera : null;
            if (clip == null || camera == null)
            {
                Fail(clip == null ? "no video in the file" : "no camera");
                return;
            }
            _running = true;
            _video.targetCamera = camera;
            _video.clip = clip;
            _video.SetTargetAudioSource(0, _videoSound);
            _music.clip = _song.asset as AudioClip;
            _video.Play();
            if (_music.clip != null) _music.Play();
        }

        void Fail(string problem)
        {
            if (!_holds) return;
            // Not again while the game takes a frame to switch.
            _running = true;
            VoiceMenuStyle.Failed(problem);
        }

        internal string Describe()
        {
            return "playing=" + (_video != null && _video.isPlaying) + " frame=" + (_video != null ? _video.frame : -1L) +
                " music=" + (_music != null && _music.isPlaying);
        }
    }
}
#endif
