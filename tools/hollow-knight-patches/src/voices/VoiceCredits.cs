#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using GlobalEnums;
using UnityEngine;

namespace DualSouls.Voices
{
    using Scene = UnityEngine.SceneManagement.Scene;
    using LoadSceneMode = UnityEngine.SceneManagement.LoadSceneMode;
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// The credits of Hallownest Vocalized (V17, row 56), after RollCredits of its audio loader
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized-AudioLoader, MIT).
    ///
    /// The game goes to its own credits as always. There they wait, switched off, while ours are shown over
    /// them. So every way out is the game's: at the end its credits' own next step, which is also what saves
    /// that the game is completed, and when something fails its credits themselves.
    /// </summary>
    static class VoiceCredits
    {
        enum Phase { None, Loading, Shown, Left, Clearing }

        const string Music = "CREDITAUDIO";
        const float MusicDelay = 2.5f;
        const float LoadingLimit = 10f;
        // Long enough for the menu to fade and a slow load; after it the entry can be used again.
        const float AskedLimit = 20f;
        // One long frame, such as after loading, does not skip a card.
        const float LongestFrame = 0.1f;

        static readonly List<GameObject> Games = new List<GameObject>();
        static Phase _phase;
        static VoiceCreditsKind _kind;
        static bool _ending, _musicStarted;
        static float _askedAt = float.NegativeInfinity;
        static float _seconds;
        static CutsceneHelper _next;
        static AsyncOperation _load;
        static string _scene;
        static VoiceCreditsView _view;
        static string _problem;

        static bool Asked { get { return Time.unscaledTime - _askedAt < AskedLimit; } }

        internal static void OpenFromExtras()
        {
            UIManager ui = GameManager.UnsafeInstance != null ? GameManager.UnsafeInstance.ui : null;
            if (ui == null || Asked) return;
            _askedAt = Time.unscaledTime;
            ui.UIGoToMenuCredits();
        }

        /// <summary>The game has another scene; its objects have not started yet.</summary>
        internal static void SceneChanged(Scene scene)
        {
            // The game took its credits away with the scene before.
            if (_phase != Phase.None && _phase != Phase.Clearing) Clear();
            VoiceCreditsKind kind = VoiceExtraChoices.Credits(scene.name,
                _phase == Phase.None && HollowKnightVoiceExtras.CreditsScene.Installed, _ending, Asked);
            _askedAt = float.NegativeInfinity;
            if (VoiceExtraChoices.IsVoicedEnding(scene.name)) _ending = true;
            else if (scene.name == VoiceExtraChoices.EndCreditsScene || scene.name == VoiceExtraChoices.TitleScene) _ending = false;
            if (kind != VoiceCreditsKind.Game) Begin(kind, scene);
        }

        static void Begin(VoiceCreditsKind kind, Scene scene)
        {
            _next = null;
            Games.Clear();
            GameObject[] roots = scene.GetRootGameObjects();
            foreach (GameObject root in roots)
            {
                var next = root.GetComponentInChildren<CutsceneHelper>(true);
                if (next != null) _next = next;
            }
            if (_next == null)
            {
                _problem = "the game's credits have no next step";
                return;
            }
            _problem = null;
            _kind = kind;
            _seconds = 0f;
            _musicStarted = false;
            _load = null;
            _scene = null;
            _phase = Phase.Loading;
            foreach (GameObject root in roots)
            {
                if (!root.activeSelf) continue;
                Games.Add(root);
                root.SetActive(false);
            }
            HollowKnightVoiceExtras.CreditsScene.Acquire();
        }

        internal static void Tick()
        {
            if (_phase != Phase.Loading && _phase != Phase.Shown) return;
            try
            {
                // Otherwise any button would leave the game's credits, which are not there to be seen.
                InputHandler input = InputHandler.Instance;
                if (input != null && input.skipMode != SkipPromptMode.NOT_SKIPPABLE) input.SetSkipMode(SkipPromptMode.NOT_SKIPPABLE);
                if (_phase == Phase.Loading) Load();
                else Show();
            }
            catch (Exception e) { Fail(e.ToString()); }
        }

        static void Load()
        {
            _seconds += Mathf.Min(Time.unscaledDeltaTime, LongestFrame);
            if (_seconds > LoadingLimit)
            {
                Fail("loading takes too long");
                return;
            }
            VoiceExtraBundle file = HollowKnightVoiceExtras.CreditsScene;
            if (!file.Done) return;
            if (_load == null)
            {
                string[] scenes = file.Bundle != null ? file.Bundle.GetAllScenePaths() : new string[0];
                if (scenes.Length == 0)
                {
                    Fail("the file cannot be read");
                    return;
                }
                VoiceCreditsView.RememberFonts();
                _scene = scenes[0];
                _load = SceneManager.LoadSceneAsync(_scene, LoadSceneMode.Additive);
                if (_load == null) Fail("the scene does not load");
                return;
            }
            if (!_load.isDone) return;
            _view = VoiceCreditsView.Find(SceneManager.GetSceneByPath(_scene));
            if (_view == null)
            {
                Fail("the scene is not as expected");
                return;
            }
            _seconds = 0f;
            _phase = Phase.Shown;
        }

        static void Show()
        {
            float seconds = Mathf.Min(Time.unscaledDeltaTime, LongestFrame);
            _seconds += seconds;
            if (_kind == VoiceCreditsKind.AfterEnding && !_musicStarted && _seconds >= MusicDelay)
            {
                _musicStarted = true;
                HollowKnightVoices.Play(Music, VoiceEffect.None, 0f);
            }
            switch (_view.Step(seconds, _kind == VoiceCreditsKind.AfterEnding))
            {
                case VoiceCreditsWish.Leave: Leave(); break;
                case VoiceCreditsWish.GamesCredits: GiveBack(); break;
            }
        }

        // What the game does when its own credits end: from Extras to the menu, after an ending on to the
        // page of the completed game, which saves it, and from there to the menu.
        static void Leave()
        {
            StopMusic();
            _next.LoadNextScene();
            _phase = Phase.Left;
            _view.Hide();
        }

        static void GiveBack()
        {
            Clear();
            foreach (GameObject root in Games)
                if (root != null) root.SetActive(true);
            Games.Clear();
        }

        static void Fail(string problem)
        {
            _problem = problem;
            Debug.LogWarning("[HK voices] credits: " + problem);
            GiveBack();
        }

        static void StopMusic()
        {
            if (_musicStarted && HollowKnightVoices.CurrentLine == Music) HollowKnightVoices.Stop();
            _musicStarted = false;
        }

        // A scene that still loads can only be unloaded once it is there.
        static void Clear()
        {
            _phase = Phase.Clearing;
            StopMusic();
            if (_view != null) _view.Hide();
            _view = null;
            _next = null;
            if (_load != null && !_load.isDone) _load.completed += done => Unload();
            else Unload();
        }

        static void Unload()
        {
            AsyncOperation gone = null;
            try
            {
                Scene scene = _scene != null ? SceneManager.GetSceneByPath(_scene) : default(Scene);
                if (scene.IsValid() && scene.isLoaded)
                {
                    foreach (GameObject root in scene.GetRootGameObjects()) root.SetActive(false);
                    gone = SceneManager.UnloadSceneAsync(scene);
                }
            }
            // The game may be taking it away with its own.
            catch (Exception e) { _problem = e.Message; }
            if (gone != null) gone.completed += done => Cleared();
            else Cleared();
        }

        static void Cleared()
        {
            _load = null;
            _scene = null;
            _phase = Phase.None;
            HollowKnightVoiceExtras.CreditsScene.Release();
        }

        /// <summary>The voices are being switched off.</summary>
        internal static void Abort()
        {
            _ending = false;
            _askedAt = float.NegativeInfinity;
            if (_phase == Phase.Loading || _phase == Phase.Shown) GiveBack();
        }

        internal static string Command(string verb)
        {
            string scene = SceneManager.GetActiveScene().name;
            switch (verb)
            {
                case "": return Describe();
                case "extras":
                    if (scene != VoiceExtraChoices.TitleScene) return "error only on the title";
                    OpenFromExtras();
                    return "ok";
                case "ending":
                    // The end of it saves a completed game, as after a real ending.
                    if (scene == VoiceExtraChoices.TitleScene || GameManager.UnsafeInstance == null) return "error only in a (disposable) game";
                    _ending = true;
                    GameManager.UnsafeInstance.LoadScene(VoiceExtraChoices.EndCreditsScene);
                    return "ok";
                case "skip":
                case "main":
                case "own":
                    if (_phase != Phase.Shown) return "error the credits are not shown";
                    _view.Test(verb);
                    return Describe();
                default: return "error voice extras credits [extras|ending|skip|main|own]";
            }
        }

        internal static string Describe()
        {
            string text = "credits: " + _phase + " after ending=" + _ending;
            if (_phase == Phase.Shown) text += " " + _kind + " " + _view.Describe() + " music=" + (HollowKnightVoices.CurrentLine == Music);
            return _problem == null ? text : text + " problem=" + _problem;
        }
    }
}
#endif
