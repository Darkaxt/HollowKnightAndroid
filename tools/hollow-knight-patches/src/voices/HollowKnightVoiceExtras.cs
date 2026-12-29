#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;
using UnityEngine.Video;

namespace DualSouls.Voices
{
    using LoadSceneMode = UnityEngine.SceneManagement.LoadSceneMode;
    using Scene = UnityEngine.SceneManagement.Scene;
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// The menu video and the credits of Hallownest Vocalized, from the bundles
    /// the launcher put in "voices/extras". So far only the test command shows them.
    /// </summary>
    static class HollowKnightVoiceExtras
    {
        const string Folder = "voices/extras";

        static readonly List<AssetBundle> Bundles = new List<AssetBundle>();
        static VideoPlayer _video;
        static string _scene, _error;
        static AsyncOperation _loading;
        static bool _closing;

        /// <summary>voice extras [load | video | scene | close]</summary>
        public static string Command(string verb)
        {
            switch (verb)
            {
                case "": return Describe();
                case "load":
                    Close();
                    if (_closing) return "error still closing, load again";
                    Load();
                    return Describe();
                case "video": return ShowVideo();
                case "scene": return ShowScene();
                case "close": Close(); return "ok";
                default: return "error voice extras [load|video|scene|close]";
            }
        }

        static void Load()
        {
            string folder = Path.Combine(Application.persistentDataPath, Folder);
            if (!Directory.Exists(folder)) return;
            foreach (string file in Directory.GetFiles(folder, "*.bundle"))
            {
                AssetBundle bundle = AssetBundle.LoadFromFile(file);
                if (bundle != null) Bundles.Add(bundle);
                else _error = "cannot read " + Path.GetFileName(file);
            }
        }

        static string ShowVideo()
        {
            Camera camera = GameCameras.instance != null ? GameCameras.instance.mainCamera : Camera.main;
            if (camera == null) return "error no camera";
            foreach (AssetBundle bundle in Bundles)
            {
                if (bundle.isStreamedSceneAssetBundle) continue;
                VideoClip[] clips = bundle.LoadAllAssets<VideoClip>();
                if (clips.Length == 0) continue;
                HideVideo();
                _error = null;
                var go = new GameObject("__HollowKnightVoiceVideo__");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _video = go.AddComponent<VideoPlayer>();
                _video.playOnAwake = false;
                _video.errorReceived += (player, message) => _error = message;
                _video.renderMode = VideoRenderMode.CameraNearPlane;
                _video.targetCamera = camera;
                _video.isLooping = true;
                _video.audioOutputMode = VideoAudioOutputMode.Direct;
                _video.clip = clips[0];
                _video.Play();
                return "ok " + clips[0].name;
            }
            return "error no video";
        }

        static string ShowScene()
        {
            if (_scene != null) return "error the scene is open";
            foreach (AssetBundle bundle in Bundles)
            {
                if (!bundle.isStreamedSceneAssetBundle) continue;
                _scene = Path.GetFileNameWithoutExtension(bundle.GetAllScenePaths()[0]);
                _loading = SceneManager.LoadSceneAsync(_scene, LoadSceneMode.Additive);
                if (_loading == null) { _scene = null; return "error the scene does not load"; }
                _loading.completed += done => { _loading = null; if (_closing) CloseScene(); };
                return "ok " + _scene;
            }
            return "error no scene";
        }

        static void HideVideo()
        {
            if (_video != null) UnityEngine.Object.Destroy(_video.gameObject);
            _video = null;
        }

        // A scene that is still loading is closed once it is there: until then nothing can unload it.
        static void Close()
        {
            HideVideo();
            if (_closing) return;
            _closing = true;
            if (_loading == null) CloseScene();
        }

        static void CloseScene()
        {
            AsyncOperation unloading = _scene != null && SceneManager.GetSceneByName(_scene).isLoaded
                ? SceneManager.UnloadSceneAsync(_scene) : null;
            if (unloading != null) unloading.completed += done => Closed();
            else Closed();
        }

        static void Closed()
        {
            _scene = _error = null;
            _closing = false;
            foreach (AssetBundle bundle in Bundles) bundle.Unload(false);
            Bundles.Clear();
        }

        static string Describe()
        {
            var text = new StringBuilder("extras: bundles=").Append(Bundles.Count);
            foreach (AssetBundle bundle in Bundles)
                foreach (string asset in bundle.isStreamedSceneAssetBundle ? bundle.GetAllScenePaths() : bundle.GetAllAssetNames())
                    text.Append("\n  ").Append(asset);
            if (_video != null)
                text.Append("\nvideo prepared=").Append(_video.isPrepared).Append(" playing=").Append(_video.isPlaying)
                    .Append(" frame=").Append(_video.frame).Append('/').Append(_video.frameCount)
                    .Append(' ').Append(_video.width).Append('x').Append(_video.height)
                    .Append(" sound tracks=").Append(_video.audioTrackCount);
            if (_scene != null) DescribeScene(text);
            if (_error != null) text.Append("\nproblem: ").Append(_error);
            return text.ToString();
        }

        static void DescribeScene(StringBuilder text)
        {
            Scene scene = SceneManager.GetSceneByName(_scene);
            text.Append("\nscene ").Append(_scene).Append(" loaded=").Append(scene.isLoaded);
            if (!scene.isLoaded) return;
            int objects = 0, missing = 0, texts = 0;
            foreach (GameObject root in scene.GetRootGameObjects())
            {
                objects += root.GetComponentsInChildren<Transform>(true).Length;
                texts += root.GetComponentsInChildren<UnityEngine.UI.Text>(true).Length;
                foreach (MonoBehaviour behaviour in root.GetComponentsInChildren<MonoBehaviour>(true))
                    if (behaviour == null) missing++;
            }
            text.Append(" objects=").Append(objects).Append(" texts=").Append(texts).Append(" missing scripts=").Append(missing);
        }
    }
}
#endif
