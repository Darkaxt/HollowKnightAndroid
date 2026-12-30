#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DualSouls.Voices
{
    using Scene = UnityEngine.SceneManagement.Scene;
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// The files behind the menu extras of Hallownest Vocalized, which the launcher put in "voices/extras",
    /// and the part that runs with them while the voices are on: the title, its icon, the entry in the
    /// Extras menu and the credits (V17, rows 53 to 56). What is not there is as in the game.
    /// </summary>
    sealed class HollowKnightVoiceExtras : MonoBehaviour
    {
        const string Folder = "voices/extras";
        const long LargestPicture = 8 * 1024 * 1024;

        // The launcher names a bundle after the file it came from and what is in it.
        internal static readonly VoiceExtraBundle Video = new VoiceExtraBundle("video-");
        internal static readonly VoiceExtraBundle CreditsScene = new VoiceExtraBundle("credits-");

        static readonly Dictionary<string, Sprite> Pictures = new Dictionary<string, Sprite>();
        static HollowKnightVoiceExtras _current;
        static bool _quitting;
        bool _titleStood;

        internal static string FolderPath { get { return Path.Combine(Application.persistentDataPath, Folder); } }

        /// <summary>A picture of the extras as a sprite, PNG or JPEG under a .png name; null when it is not there or no picture.</summary>
        internal static Sprite Picture(string name, float pixelsPerUnit)
        {
            Sprite sprite;
            if (Pictures.TryGetValue(name, out sprite) && sprite != null) return sprite;
            Texture2D texture = null;
            try
            {
                var file = new FileInfo(Path.Combine(FolderPath, name + ".png"));
                if (!file.Exists || file.Length > LargestPicture) return null;
                texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
                texture.hideFlags = HideFlags.HideAndDontSave;
                if (!ImageConversion.LoadImage(texture, File.ReadAllBytes(file.FullName), true))
                {
                    Destroy(texture);
                    return null;
                }
                sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height),
                    new Vector2(0.5f, 0.5f), pixelsPerUnit, 0, SpriteMeshType.FullRect);
                sprite.name = name;
                sprite.hideFlags = HideFlags.HideAndDontSave;
                Pictures[name] = sprite;
                return sprite;
            }
            catch (Exception e)
            {
                if (texture != null) Destroy(texture);
                VoiceExtrasHooks.Failed(e);
                return null;
            }
        }

        internal static void ForgetPicture(string name)
        {
            Sprite sprite;
            if (!Pictures.TryGetValue(name, out sprite)) return;
            Pictures.Remove(name);
            if (sprite == null) return;
            Destroy(sprite.texture);
            Destroy(sprite);
        }

        void Awake()
        {
            _current = this;
            _titleStood = VoiceLiveSwitch.TitleStands(SceneManager.GetActiveScene().name);
            SceneManager.activeSceneChanged += SceneChanged;
        }

        void OnDestroy()
        {
            if (!ReferenceEquals(_current, this)) return;
            _current = null;
            SceneManager.activeSceneChanged -= SceneChanged;
            VoiceCredits.Abort();
            VoiceCreditsEntry.Remove();
            VoiceMenuStyle.Remove();
            VoiceTitle.Remove();
        }

        void OnApplicationQuit() { _quitting = true; }

        /// <summary>The hooks answer as the game does again; what they filled before is filled anew.</summary>
        internal static void VoicesWentOff()
        {
            if (_quitting) return;
            try { VoiceLiveSwitch.RefreshRows(); }
            catch (Exception e) { VoiceExtrasHooks.Failed(e); }
        }

        void SceneChanged(Scene from, Scene to)
        {
            try
            {
                if (to.name != VoiceExtraChoices.TitleScene) VoiceTitle.Left();
                VoiceCredits.SceneChanged(to);
            }
            catch (Exception e) { VoiceExtrasHooks.Failed(e); }
        }

        void Update()
        {
            try
            {
                VoiceAchievements.ShowAnnounced();
                if (SceneManager.GetActiveScene().name == VoiceExtraChoices.TitleScene)
                {
                    if (_titleStood)
                    {
                        _titleStood = false;
                        VoiceLiveSwitch.CameOn();
                    }
                    VoiceTitle.Tick();
                    VoiceCreditsEntry.Tick();
                }
            }
            catch (Exception e) { VoiceExtrasHooks.Failed(e); }
            VoiceCredits.Tick();
        }

        /// <summary>voice extras [style ... | title ... | credits ... | achievements ...]; the argument is in small letters.</summary>
        public static string Command(string argument)
        {
            string[] words = argument.Split(new[] { ' ' }, 3, StringSplitOptions.RemoveEmptyEntries);
            string verb = words.Length > 1 ? words[1] : "", rest = words.Length > 2 ? words[2] : "";
            string what = words.Length > 0 ? words[0] : "";
            if (what == "") return Describe();
            if (what == "achievements") return VoiceAchievements.Command(verb, rest);
            if (_current == null) return "error voices are off";
            switch (what)
            {
                case "style": return VoiceMenuStyle.Command(verb);
                case "title": return VoiceTitle.Command(verb);
                case "credits": return VoiceCredits.Command(verb);
                default: return "error voice extras [style [ours|game|forget]|title [normal|alt|roll]|" +
                    "credits [extras|ending|skip|main|own]|achievements [award <name>|hear <recording>|reset]]";
            }
        }

        static string Describe()
        {
            var text = new StringBuilder("extras: video=").Append(Video.Describe()).Append(" credits=").Append(CreditsScene.Describe());
            int pictures = Directory.Exists(FolderPath) ? Directory.GetFiles(FolderPath, "*.png").Length : 0;
            text.Append(" pictures=").Append(pictures);
            if (_current == null) return text.Append(" (voices are off)").ToString();
            return text.Append('\n').Append(VoiceMenuStyle.Describe()).Append('\n').Append(VoiceTitle.Describe())
                .Append('\n').Append(VoiceCreditsEntry.Describe()).Append('\n').Append(VoiceCredits.Describe()).ToString();
        }
    }

    /// <summary>One bundle of the extras. It is in memory only while somebody uses it.</summary>
    sealed class VoiceExtraBundle
    {
        readonly string _part;
        AssetBundleCreateRequest _request;
        AssetBundle _bundle;
        int _users;

        internal VoiceExtraBundle(string part) { _part = part; }

        internal bool Installed { get { return FindFile() != null; } }

        /// <summary>Read, successfully or not.</summary>
        internal bool Done { get { return _request == null; } }

        /// <summary>Null while it is read, and when it cannot be.</summary>
        internal AssetBundle Bundle { get { return _bundle; } }

        string FindFile()
        {
            string folder = HollowKnightVoiceExtras.FolderPath;
            if (!Directory.Exists(folder)) return null;
            foreach (string file in Directory.GetFiles(folder, "*.bundle"))
                if (Path.GetFileName(file).IndexOf(_part, StringComparison.Ordinal) >= 0) return file;
            return null;
        }

        internal void Acquire()
        {
            _users++;
            if (_bundle != null || _request != null) return;
            string file = FindFile();
            if (file == null) return;
            _request = AssetBundle.LoadFromFileAsync(file);
            if (_request != null) _request.completed += Loaded;
        }

        void Loaded(AsyncOperation done)
        {
            _bundle = _request != null ? _request.assetBundle : null;
            _request = null;
            if (_users == 0) Free();
        }

        internal void Release()
        {
            if (_users > 0 && --_users == 0) Free();
        }

        void Free()
        {
            if (_bundle != null) _bundle.Unload(true);
            _bundle = null;
        }

        internal string Describe()
        {
            return !Installed ? "missing" : _bundle != null ? "loaded" : _request != null ? "loading" : "installed";
        }
    }
}
#endif
