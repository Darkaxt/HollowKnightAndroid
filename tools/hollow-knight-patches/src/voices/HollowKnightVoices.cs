#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

namespace DualSouls.Voices
{
    // The game has a SceneManager of its own.
    using Scene = UnityEngine.SceneManagement.Scene;
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// Plays the voice recordings the launcher downloaded, or the player's own.
    ///
    /// Does the work of Hallownest Vocalized's AudioPlayer, AudioAPI and MixerLoader
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT) without a
    /// mixer: one source with Unity's reverb and low pass beside it. The recordings
    /// are bundles in the "voices" folder, already converted by the launcher; a line
    /// is read from storage when it is needed and dropped when it ends.
    /// </summary>
    public sealed partial class HollowKnightVoices : MonoBehaviour
    {
        const string ObjectName = "__HollowKnightVoices__";
        const string Folder = "voices";
        const string MainFile = "recordings.bundle";
        const string EnabledKey = "voices";
        const float BlendSeconds = 0.1f;
        const float VolumeSteps = 10f;

        struct Recording { public AssetBundle Bundle; public string Asset; }

        const string UnavailableText = "voices unavailable: this game version does not fit";

        static HollowKnightVoices _current;
        static bool _hookFailed;

        readonly Dictionary<string, Recording> _recordings =
            new Dictionary<string, Recording>(StringComparer.OrdinalIgnoreCase);
        readonly List<AssetBundle> _bundles = new List<AssetBundle>();
        readonly HollowKnightVoiceRuntime _runtime = new HollowKnightVoiceRuntime();
        readonly VoiceScenes _scenes = new VoiceScenes();
        readonly VoiceLoading _loading = new VoiceLoading();
        readonly VoiceClock _clock = new VoiceClock();

        VoiceScenePatcher _scenePatcher;
        VoiceSettings _settings;
        AudioSource _source;
        AudioReverbFilter _reverb;
        AudioLowPassFilter _lowPass;
        GameManager _game;
        AudioClip _clip;
        string _wanted;
        string _lastConversation;
        int _lastLogicalPage = -1;
        bool _paleCourtSheoPending;
        int _opening; // the opening whose poem the line is, or 0
        bool _started, _held, _appPaused;
        VoiceEffect _effect = VoiceEffect.None;
        VoiceReverb _from, _now, _to;
        float _blend = 1f;
        string _status = "loading";
        float _loadSeconds, _startSeconds;

        bool _measuring;
        float _voicePeak, _outputPeak;
        float[] _samples;

        /// <summary>The voices are on and running. Every hook asks this first.</summary>
        public static bool Active { get { return _current != null; } }

        internal static string CurrentLine { get { return _current != null ? _current._wanted : null; } }

        /// <summary>Switched on, but this port has no dialogue hooks: only the Voices page is there, to say so.</summary>
        public static bool Unavailable { get; private set; }

        static readonly VoiceSettings Defaults = new VoiceSettings(null);

        /// <summary>For reading; never null. Without voices these are the defaults, and nothing acts on them.</summary>
        public static VoiceSettings Settings
        {
            get { return _current != null && _current._settings != null ? _current._settings : Defaults; }
        }

        public static int CurrentVolume { get { return Settings.Volume; } }

        /// <summary>Applies at once and is kept.</summary>
        public static void ChangeOption(VoiceOption option, int step)
        {
            if (_current != null && VoiceOptions.Change(option, Settings, DampenAllowed, step)) Settings.Save();
        }

        /// <summary>Row 47: the game's volumes leave room to lower the sound under a voice.</summary>
        public static bool DampenAllowed
        {
            get
            {
                GameManager game = GameManager.UnsafeInstance;
                GameSettings volumes = game != null ? game.gameSettings : null;
                return volumes != null && VoiceDampen.Allowed(
                    volumes.masterVolume, volumes.soundVolume, volumes.musicVolume, Settings.Volume);
            }
        }

        public static bool PageOpened
        {
            get { return _current != null && _current._settings != null && _current._settings.PageOpened; }
        }

        public static void SetVolume(int volume)
        {
            if (_current == null) return;
            int clamped = VoiceSettings.ClampVolume(volume);
            if (_current._settings != null)
            {
                _current._settings.Volume = clamped;
                _current._settings.Save();
            }
            if (_current._source != null) _current._source.volume = _current.Volume();
        }

        public static void MarkPageOpened()
        {
            if (_current == null || _current._settings == null || _current._settings.PageOpened) return;
            _current._settings.PageOpened = true;
            _current._settings.Save();
        }

        public static void EnsureStarted()
        {
            if (_current != null || Unavailable || !PortSettings.GetBool(EnabledKey)) return;
            if (HollowKnightVoiceHooks.Woven)
            {
                StartNow();
                return;
            }
            Unavailable = true;
            Debug.LogWarning("[HK voices] " + UnavailableText);
            var page = new GameObject(ObjectName);
            DontDestroyOnLoad(page);
            VoicePage.EnsureAttached(page);
        }

        static void StartNow()
        {
            var go = new GameObject(ObjectName);
            DontDestroyOnLoad(go);
            go.AddComponent<HollowKnightVoices>();
        }

        public static bool Has(string name)
        {
            return _current != null && name != null && _current._recordings.ContainsKey(name);
        }

        /// <summary>
        /// Plays a recording from [trim] seconds on, replacing the one that plays.
        /// False, and nothing changes, when there is no such recording.
        /// </summary>
        public static bool Play(string name, VoiceEffect effect, float trim)
        {
            Recording recording;
            if (_current == null || name == null || !_current._recordings.TryGetValue(name, out recording)) return false;
            _current.Begin(name, recording, effect, trim);
            return true;
        }

        public static void Stop()
        {
            if (_current != null) _current.End();
        }

        // ── Hooks ──────────────────────────────────────────────────────────

        internal static void PageShown(MonoBehaviour box, string conversation, int shown)
        {
            if (_current == null || box == null || string.IsNullOrEmpty(conversation)) return;
            try
            {
                HollowKnightVoices v = _current;
                v._runtime.EnsureDialogueFsm(box);
                if (shown == 1 || !string.Equals(conversation, v._lastConversation, StringComparison.Ordinal))
                {
                    v._lastLogicalPage = -1;
                    v._lastConversation = conversation;
                }

                string rawText;
                int firstCharIdx;
                HollowKnightVoiceRuntime.TryReadPageText(box, shown, out rawText, out firstCharIdx);
                string scene = SceneManager.GetActiveScene().name;
                bool hasDreamNail = HollowKnightVoiceRuntime.HasDreamNail();
                bool isEnglish = HollowKnightVoiceRuntime.IsEnglish();
                bool usePaleCourtSheo = v._paleCourtSheoPending && conversation == VoiceDialogue.SheoDreamKey;
                int englishPages = isEnglish ? 0 : VoiceDialogue.CountRecordingPages(
                    conversation, scene, hasDreamNail, usePaleCourtSheo, Has);

                bool isOverflow;
                int page = VoiceDialogue.ResolveRecordingPage(
                    shown, rawText, firstCharIdx, englishPages, v._lastLogicalPage, out isOverflow, isEnglish);
                if (isOverflow)
                {
                    v._reading.PageContinued(ShareShown(box, shown, rawText, firstCharIdx), ContinueHeld());
                    return;
                }
                if (page < 0)
                {
                    Stop();
                    v.ReadPage(null, 1f);
                    if (shown == 1) v._runtime.Mute.ResolveFirstPage(false, Time.unscaledTime);
                    return;
                }
                v._lastLogicalPage = page;

                if (usePaleCourtSheo) v._paleCourtSheoPending = false;
                string effectiveConversation = v._scenes.ResolveConversationKey(conversation, scene);
                string recording = VoiceDialogue.BuildRecordingName(
                    effectiveConversation, page, scene, hasDreamNail,
                    usePaleCourtSheo, count => UnityEngine.Random.Range(0, count));
                if (recording == null)
                {
                    v.ReadPage(null, 1f);
                    return;
                }

                VoiceEffect effect = VoiceRooms.ForConversation(conversation,
                    InDreamBox(box) ? VoiceEffect.Dream : VoiceRooms.ForScene(scene));
                // A page without a recording is silent, never the end of the page before it.
                bool played = VoiceDreamNail.AllowsPage(InDreamBox(box)) && Play(recording, effect, VoiceRooms.TrimForPage(page));
                if (!played) Stop();
                v.ReadPage(played ? recording : null, ShareShown(box, shown, rawText, firstCharIdx));
                if (shown == 1)
                {
                    v._runtime.Mute.ResolveFirstPage(played, Time.unscaledTime);
                    if (played) v._runtime.ScanActiveMutedSources();
                }
                if (played) v._runtime.MuteTrackedSources();
            }
            catch (Exception e) { HookFailed(e); }
        }

        internal static void PageHidden(MonoBehaviour box)
        {
            if (_current == null) return;
            try
            {
                // The box hides its text when it starts. That is early enough for its first page, which
                // may end before we hear of it.
                _current._runtime.EnsureDialogueFsm(box, false);
                bool closed = _current._runtime.ShouldStopOnHide(box);
                _current._reading.BoxHidden(closed);
                if (!closed) return;
                VoiceMenusHost.OnDialogueHidden();
                _current._lastLogicalPage = -1;
                _current._runtime.Mute.ClearHeldBack();
                _current._runtime.UnmuteTrackedSources();
                // A dialogue box also hides its text when it starts; the poem and the precepts are not its page.
                if (_current._opening == 0 && !VoicePrecepts.Playing) Stop();
            }
            catch (Exception e) { HookFailed(e); }
        }

        internal static string LanguageGot(string value, string key, string sheetTitle)
        {
            if (_current == null) return value;
            try
            {
                _current._scenes.OnLanguageGet(key, sheetTitle);
                string autoRecording;
                VoiceEffect autoEffect;
                if (VoiceScenes.TryResolveAutomaticLine(key, out autoRecording, out autoEffect))
                    Play(autoRecording, autoEffect, 0f);
                if (key == VoiceDialogue.JinnOfferKey && sheetTitle != "Prompts")
                {
                    string scene = SceneManager.GetActiveScene().name;
                    Play(VoiceDialogue.JinnOfferRecording, VoiceRooms.ForScene(scene), VoiceDialogue.JinnOfferTrim);
                }
                else if (key == VoiceDialogue.SheoDreamKey && sheetTitle == "Zote" &&
                    Has(VoiceDialogue.SheoDreamPaleCourtRecording))
                {
                    _current._paleCourtSheoPending = true;
                }
                return VoiceStory.Text(key) ?? VoiceDialogue.PatchText(key, value, HollowKnightVoiceRuntime.IsEnglish());
            }
            catch (Exception e) { HookFailed(e); return value; }
        }

        internal static bool HoldAudioAction(object action)
        {
            if (_current == null || action == null) return false;
            try
            {
                var oneShot = action as HutongGames.PlayMaker.Actions.AudioPlayerOneShot;
                if (oneShot != null) return _current._runtime.HandleOneShot(oneShot, c => _current.StartCoroutine(c));
                var single = action as HutongGames.PlayMaker.Actions.AudioPlayerOneShotSingle;
                if (single != null) return _current._runtime.HandleOneShotSingle(single, c => _current.StartCoroutine(c));
                var simple = action as HutongGames.PlayMaker.Actions.AudioPlaySimple;
                if (simple != null) return _current._runtime.HandlePlaySimple(simple);
            }
            catch (Exception e) { HookFailed(e); }
            return false;
        }

        static bool InDreamBox(MonoBehaviour box)
        {
            Transform manager = box.transform.parent;
            Transform dream = manager != null ? manager.Find("Box Dream") : null;
            var shown = dream != null ? dream.GetComponent<MeshRenderer>() : null;
            return shown != null && shown.enabled;
        }

        // A voice must never break the dialogue it belongs to.
        static void HookFailed(Exception e)
        {
            if (_hookFailed) return;
            _hookFailed = true;
            Debug.LogError("[HK voices] " + e);
        }

        // ── Life ───────────────────────────────────────────────────────────

        void Awake()
        {
            if (_current != null) { Destroy(gameObject); return; }
            _current = this;
            _settings = new VoiceSettings(Path.Combine(Path.Combine(Application.persistentDataPath, Folder), VoiceSettings.FileName));
            _scenePatcher = new VoiceScenePatcher(_scenes, _runtime);
            VoicePage.EnsureAttached(gameObject);
            VoiceDreamNail.Attach(gameObject);
            VoiceMenusHost.EnsureAttached(gameObject);
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.spatialBlend = 0f;
            _lowPass = gameObject.AddComponent<AudioLowPassFilter>();
            _reverb = gameObject.AddComponent<AudioReverbFilter>();
            if (_reverb != null) _reverb.reverbPreset = AudioReverbPreset.User;
            _now = _to = VoiceRooms.Reverb(VoiceEffect.None);
            ShowEffect();
            SceneManager.activeSceneChanged += SceneChanged;
            StartCoroutine(LoadRecordings());
        }

        void OnDestroy()
        {
            if (!ReferenceEquals(_current, this)) return;
            VoicePage.Detach();
            VoiceMenusHost.Detach();
            SceneManager.activeSceneChanged -= SceneChanged;
            End();
            _runtime.Undo();
            GiveSoundBack();
            foreach (AssetBundle bundle in _bundles)
                if (bundle != null) bundle.Unload(true);
            _bundles.Clear();
            _current = null;
            HollowKnightVoiceExtras.VoicesWentOff();
        }

        void SceneChanged(Scene from, Scene to)
        {
            _lastLogicalPage = -1;
            _lastConversation = null;
            _scenes.ResetScene();
            _runtime.ResetScene();
            _reading.BoxHidden(true);
            if (_scenePatcher != null) _scenePatcher.OnSceneLoaded(to.name);
            VoiceMenusHost.OnSceneLoaded(to.name);
            VoiceSaveDataHost.EnsureLoadedForCurrentSlot();
            VoiceDreamNail.SceneChanged();
            VoiceDreamNailHooks.Guard(() => VoiceLurkerNpc.SceneChanged(to));
            if (!VoicePrecepts.Playing || !VoicePreceptList.GoesOnIn(to.name)) End();
        }

        internal static void OpeningSequenceBegan()
        {
            if (_current == null) return;
            try
            {
                HollowKnightVoices v = _current;
                string scene = SceneManager.GetActiveScene().name;
                int opening = v._scenes.OnOpeningBegin(scene);
                if (opening == 0) return;
                // Right after this call the game queues scenes it holds back, and Unity finishes loads in
                // order. The poem has to be asked for now; one asked for later comes after the opening.
                Recording poem;
                if (!v._recordings.TryGetValue(VoiceScenes.OpeningPoemRecording, out poem))
                {
                    v._scenes.CancelOpening(opening);
                    return;
                }
                v.Begin(VoiceScenes.OpeningPoemRecording, poem, VoiceRooms.ForScene(scene), 0f, opening);
                v.StartCoroutine(v.WaitForPoemMoment(opening));
            }
            catch (Exception e) { HookFailed(e); }
        }

        IEnumerator WaitForPoemMoment(int opening)
        {
            yield return new WaitForSeconds(VoiceScenes.OpeningPoemDelaySeconds);
            string scene = SceneManager.GetActiveScene().name;
            if (!_scenes.OnOpeningDelayElapsed(opening, scene, _clock.Now)) _scenes.CancelOpening(opening);
        }

        internal static bool OpeningSequenceSkipping()
        {
            if (_current == null) return false;
            try { return _current._scenes.OnOpeningSkip(Settings.ScrollLock, Stop); }
            catch (Exception e) { HookFailed(e); return false; }
        }

        // The opening asks for its skip mode every frame between Update and here, and the input reads it
        // in the next Update. So it counts only while we take it back, and comes back by itself.
        void LateUpdate()
        {
            InputHandler input = InputHandler.Instance;
            bool offered = input != null && input.skipMode == GlobalEnums.SkipPromptMode.SKIP_PROMPT;
            if (!_scenes.HidesSkipPrompt(Settings.ScrollLock, offered)) return;
            input.SetSkipMode(GlobalEnums.SkipPromptMode.NOT_SKIPPABLE);
            // One that was on the screen when Scroll Lock was switched on.
            GameManager game = GameManager.UnsafeInstance;
            if (game != null && game.ui != null) game.ui.HideCutscenePrompt();
        }

        internal static bool HoldChainSequence()
        {
            if (_current == null) return false;
            try
            {
                bool poemHeard = IsHeard && _current._opening != 0;
                return _current._scenes.ShouldHoldChainSequence(poemHeard, _current._clock.Now);
            }
            catch (Exception e) { HookFailed(e); return false; }
        }

        void OnApplicationPause(bool paused)
        {
            _appPaused = paused;
            _clock.Interrupted();
            if (!paused && _settings != null && _settings.ReloadIfChanged() && _source != null)
                _source.volume = Volume();
        }

        void OnApplicationFocus(bool hasFocus)
        {
            if (hasFocus && _settings != null && _settings.ReloadIfChanged() && _source != null)
                _source.volume = Volume();
        }

        IEnumerator LoadRecordings()
        {
            float began = Time.realtimeSinceStartup;
            string folder = Path.Combine(Application.persistentDataPath, Folder);
            string[] files = Directory.Exists(folder) ? Directory.GetFiles(folder, "*.bundle") : new string[0];
            // The main file first: what comes later replaces the same line.
            Array.Sort(files, (a, b) =>
            {
                bool mainA = Path.GetFileName(a) == MainFile, mainB = Path.GetFileName(b) == MainFile;
                return mainA != mainB ? (mainA ? -1 : 1) : string.CompareOrdinal(a, b);
            });
            _loading.Begin(files.Length, began);
            for (int i = 0; i < files.Length; i++)
            {
                string file = files[i];
                AssetBundleCreateRequest request = AssetBundle.LoadFromFileAsync(file);
                while (!request.isDone)
                {
                    _loading.Report(i, request.progress);
                    VoiceLoadingNote.ShowIfNeeded(gameObject, _loading);
                    yield return null;
                }
                AssetBundle bundle = request.assetBundle;
                if (bundle == null)
                {
                    Debug.LogError("[HK voices] cannot read " + Path.GetFileName(file));
                    continue;
                }
                _bundles.Add(bundle);
                // A few lines are in one file twice. The first counts, always the same one.
                string[] assets = bundle.GetAllAssetNames();
                Array.Sort(assets, StringComparer.Ordinal);
                Array.Reverse(assets);
                foreach (string asset in assets)
                {
                    if (!asset.EndsWith(".wav", StringComparison.OrdinalIgnoreCase) &&
                        !asset.EndsWith(".mp3", StringComparison.OrdinalIgnoreCase)) continue;
                    _recordings[Path.GetFileNameWithoutExtension(asset)] =
                        new Recording { Bundle = bundle, Asset = asset };
                }
            }
            _loadSeconds = Time.realtimeSinceStartup - began;
            _loading.End(_recordings.Count > 0, Time.realtimeSinceStartup);
            VoiceLoadingNote.ShowIfNeeded(gameObject, _loading);
            _status = _recordings.Count > 0 ? "ready" : files.Length > 0 ? "no usable recordings" : "no recordings installed";
            Debug.Log("[HK voices] " + _status + ": " + _recordings.Count + " lines in " + _loadSeconds.ToString("0.00") + " s");
        }

        // ── One line ───────────────────────────────────────────────────────

        void Begin(string name, Recording recording, VoiceEffect effect, float trim, int opening = 0)
        {
            End();
            _wanted = name;
            _opening = opening;
            _voicePeak = _outputPeak = 0f;
            SetEffect(effect);
            StartCoroutine(ReadAndPlay(_order.Begin(), recording, trim, opening));
        }

        IEnumerator ReadAndPlay(int line, Recording recording, float trim, int opening)
        {
            float began = Time.realtimeSinceStartup;
            AssetBundleRequest load = recording.Bundle.LoadAssetAsync<AudioClip>(recording.Asset);
            yield return load;
            var clip = load.asset as AudioClip;
            if (clip != null && _order.IsCurrent(line))
            {
                if (clip.loadState == AudioDataLoadState.Unloaded) clip.LoadAudioData();
                while (clip.loadState == AudioDataLoadState.Loading && _order.IsCurrent(line)) yield return null;
            }
            if (opening != 0)
            {
                while (_order.IsCurrent(line) && _scenes.OpeningPending) yield return null;
                // The opening went on without the poem: too late to say it.
                if (_order.IsCurrent(line) && !_scenes.OpeningPlaying) End();
            }
            if (!_order.IsCurrent(line))
            {
                // Replaced while it was read. The same line may have been asked for again.
                if (clip != null && clip != _clip && !IsWanted(recording)) Resources.UnloadAsset(clip);
                yield break;
            }
            if (clip == null || clip.loadState != AudioDataLoadState.Loaded)
            {
                Debug.LogError("[HK voices] cannot read the recording " + _wanted);
                if (clip != null) Resources.UnloadAsset(clip);
                LineOver();
                yield break;
            }
            _clip = clip;
            _source.clip = clip;
            _source.volume = Volume();
            // A line shorter than its trim still has to be heard.
            float from = trim < clip.length ? trim : 0f;
            _source.time = from;
            _source.Play();
            _started = true;
            VoiceAchievements.LineHeard(_wanted);
            _held = false;
            LineBegan(clip.length - from);
            _startSeconds = Time.realtimeSinceStartup - began;
        }

        bool IsWanted(Recording recording)
        {
            Recording current;
            return _wanted != null && _recordings.TryGetValue(_wanted, out current) &&
                current.Bundle == recording.Bundle && current.Asset == recording.Asset;
        }

        void End()
        {
            _order.End();
            LineStopped(false);
            _wanted = null;
            if (_opening != 0) _scenes.CancelOpening(_opening);
            _opening = 0;
            _started = _held = false;
            if (_source != null)
            {
                _source.Stop();
                _source.clip = null;
            }
            if (_clip != null) Resources.UnloadAsset(_clip);
            _clip = null;
        }

        void Update()
        {
            if (_scenePatcher != null && _scenePatcher.HasPending) _scenePatcher.Poll();
            _runtime.Mute.DropExpired(Time.unscaledTime);
            Blend();
            // The precepts are started from the pause menu, and are to be heard there.
            bool hold = _appPaused || AudioListener.pause || (GamePaused() && !VoicePrecepts.Playing);
            _lineElapsed += _clock.Advance(Time.unscaledDeltaTime, hold);
            _reading.Hold(ContinueHeld());
            DampenGame();
            if (!_started) return;
            if (hold != _held)
            {
                _held = hold;
                if (hold) _source.Pause(); else _source.UnPause();
            }
            if (_held) return;
            _source.volume = Volume();
            if (!_source.isPlaying) { LineOver(); return; }
            if (_measuring) Measure();
        }

        bool GamePaused()
        {
            // Asked every frame, also before there is one: "instance" logs an error then.
            if (_game == null) _game = GameManager.UnsafeInstance;
            return _game != null && _game.IsGamePaused();
        }

        // The source is outside the game's mixer, so the master and voice volumes are applied here.
        float Volume()
        {
            if (_game == null) _game = GameManager.instance;
            float master = _game != null && _game.gameSettings != null ? _game.gameSettings.masterVolume : VolumeSteps;
            int voice = _settings != null ? _settings.Volume : VoiceSettings.DefaultVolume;
            // While the game is lowered the source does not follow the listener by itself.
            return VoiceSettings.EffectiveVolume(voice, master) * (_lowered ? _listenerVolume : 1f);
        }

        // ── Room sound ─────────────────────────────────────────────────────

        void SetEffect(VoiceEffect effect)
        {
            if (effect == _effect) return;
            // From silence there is nothing to blend from: only the levels fade in.
            VoiceReverb target = VoiceRooms.Reverb(effect);
            _from = _now;
            if (_effect == VoiceEffect.None)
            {
                float reflections = _now.Reflections, reverb = _now.Reverb;
                _from = target;
                _from.Reflections = reflections;
                _from.Reverb = reverb;
            }
            else if (effect == VoiceEffect.None)
            {
                float reflections = target.Reflections, reverb = target.Reverb;
                target = _now;
                target.Reflections = reflections;
                target.Reverb = reverb;
                target.Cutoff = VoiceRooms.OpenCutoff;
            }
            _effect = effect;
            _to = target;
            _blend = 0f;
        }

        void Blend()
        {
            if (_blend >= 1f) return;
            _blend = Mathf.Min(1f, _blend + Time.unscaledDeltaTime / BlendSeconds);
            _now = new VoiceReverb(
                Mathf.Lerp(_from.Reflections, _to.Reflections, _blend),
                Mathf.Lerp(_from.ReflectionsDelay, _to.ReflectionsDelay, _blend),
                Mathf.Lerp(_from.Reverb, _to.Reverb, _blend),
                Mathf.Lerp(_from.ReverbDelay, _to.ReverbDelay, _blend),
                Mathf.Lerp(_from.DecayTime, _to.DecayTime, _blend),
                Mathf.Lerp(_from.DecayHfRatio, _to.DecayHfRatio, _blend),
                Mathf.Lerp(_from.RoomHf, _to.RoomHf, _blend),
                Mathf.Lerp(_from.Diffusion, _to.Diffusion, _blend),
                Mathf.Lerp(_from.Density, _to.Density, _blend),
                Mathf.Lerp(_from.Cutoff, _to.Cutoff, _blend));
            ShowEffect();
        }

        void ShowEffect()
        {
            bool dry = _effect == VoiceEffect.None && _blend >= 1f;
            if (_lowPass != null)
            {
                _lowPass.enabled = _now.Cutoff < VoiceRooms.OpenCutoff;
                _lowPass.cutoffFrequency = _now.Cutoff;
            }
            if (_reverb == null) return;
            _reverb.enabled = !dry;
            if (dry) return;
            _reverb.dryLevel = 0f;
            _reverb.room = -1000f;
            _reverb.roomHF = _now.RoomHf;
            _reverb.roomLF = 0f;
            _reverb.decayTime = _now.DecayTime;
            _reverb.decayHFRatio = _now.DecayHfRatio;
            _reverb.reflectionsLevel = _now.Reflections;
            _reverb.reflectionsDelay = _now.ReflectionsDelay;
            _reverb.reverbLevel = _now.Reverb;
            _reverb.reverbDelay = _now.ReverbDelay;
            _reverb.hfReference = 5000f;
            _reverb.lfReference = 250f;
            _reverb.diffusion = _now.Diffusion;
            _reverb.density = _now.Density;
        }

        // ── Testing ────────────────────────────────────────────────────────

        void Measure()
        {
            if (_samples == null) _samples = new float[512];
            _source.GetOutputData(_samples, 0);
            _voicePeak = Mathf.Max(_voicePeak, Peak(_samples));
            AudioListener.GetOutputData(_samples, 0);
            _outputPeak = Mathf.Max(_outputPeak, Peak(_samples));
        }

        static float Peak(float[] samples)
        {
            float peak = 0f;
            foreach (float sample in samples) peak = Mathf.Max(peak, Mathf.Abs(sample));
            return peak;
        }

        /// <summary>Everything it answers to is in HKDualScreen.CommandHelp.</summary>
        public static string Command(string line)
        {
            string rest = line.Trim().Substring("voice".Length).Trim();
            int space = rest.IndexOf(' ');
            string verb = (space < 0 ? rest : rest.Substring(0, space)).ToLowerInvariant();
            string argument = space < 0 ? "" : rest.Substring(space + 1).Trim();
            if (verb == "on")
            {
                if (!HollowKnightVoiceHooks.Woven) return "error " + UnavailableText;
                if (_current == null) StartNow();
                return Describe();
            }
            if (verb == "" || verb == "state") return Describe();
            if (verb == "extras") return HollowKnightVoiceExtras.Command(argument.ToLowerInvariant());
            if (verb == "page" && Unavailable) return VoicePage.Command(argument);
            if (!HollowKnightVoiceHooks.Woven) return "error " + UnavailableText;
            if (_current == null) return "error voices are off";
            switch (verb)
            {
                case "off":
                    Destroy(_current.gameObject);
                    return "ok";
                case "stop":
                    Stop();
                    return "ok";
                case "page":
                    return VoicePage.Command(argument);
                case "scene":
                    return SceneCommand(argument);
                case "volume":
                {
                    if (string.IsNullOrEmpty(argument))
                        return "volume=" + CurrentVolume;
                    int parsed;
                    if (!VoiceSettings.TryParseVolume(argument, out parsed))
                        return "error volume [0-10]";
                    SetVolume(parsed);
                    return "ok volume=" + parsed;
                }
                case "list":
                {
                    var found = new StringBuilder();
                    int count = 0;
                    foreach (string name in _current._recordings.Keys)
                        if (name.IndexOf(argument, StringComparison.OrdinalIgnoreCase) >= 0 && ++count <= 40)
                            found.Append('\n').Append(name);
                    return count + " lines" + found;
                }
                case "play":
                {
                    string[] parts = argument.Split('|');
                    VoiceEffect effect = VoiceEffect.None;
                    float trim = 0f;
                    if (parts.Length > 1 && !Enum.TryParse(parts[1].Trim(), true, out effect)) return "error effect " + parts[1];
                    if (parts.Length > 2 && !float.TryParse(parts[2], System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out trim)) return "error trim " + parts[2];
                    _current._measuring = true;
                    return Play(parts[0].Trim(), effect, Mathf.Max(0f, trim)) ? "ok" : "error no recording " + parts[0];
                }
                default:
                    return "error voice [on|off|state|stop|volume [0-10]|page [open|close|state]|scene [10|12|12 alt|13|14|15|16|abyss|" + StoryHelp +
                        "|status]|list <text>|play <name>[|effect[|trim]]|extras [style|title|credits|achievements]]";
            }
        }

        static string SceneCommand(string argument)
        {
            string arg = (argument ?? "").Trim().ToLowerInvariant();
            if (arg == "" || arg == "status")
            {
                string active = _current._scenePatcher != null ? _current._scenePatcher.ActiveSummary : "none";
                string skipped = _current._scenePatcher != null ? _current._scenePatcher.SkippedSummary : "none";
                return "scene active=" + active + " skipped=" + skipped + " woven=" + HollowKnightVoiceHooks.ScenesWoven +
                    StoryStatus();
            }
            string story = StoryCommand(arg);
            if (story != null) return story;
            string recording;
            VoiceEffect effect = VoiceEffect.None;
            switch (arg)
            {
                case "10":
                case "poem":
                    recording = VoiceScenes.OpeningPoemRecording;
                    effect = VoiceRooms.ForScene(VoiceScenes.OpeningSceneName);
                    break;
                case "12":
                case "elderbug":
                    recording = VoiceScenes.ElderbugIntroKey + "_0";
                    effect = VoiceEffect.Cliffs;
                    break;
                case "12 alt":
                case "elderbug alt":
                    recording = VoiceScenes.ElderbugIntroAltKey + "_0";
                    effect = VoiceEffect.Cliffs;
                    break;
                case "13":
                case "kingsoul":
                    recording = VoiceScenes.KingsoulUniqueKey + "_0";
                    break;
                case "14":
                case "dreamers":
                    recording = VoiceScenes.DreamerPlaqueFirst;
                    effect = VoiceEffect.Arena;
                    break;
                case "15":
                case "fountain":
                    recording = VoiceScenes.FountainPlaqueRecording;
                    effect = VoiceEffect.Cliffs;
                    break;
                case "16":
                case "grimm":
                    recording = "GRIMM_REMINDER_1_0";
                    effect = VoiceEffect.Dream;
                    break;
                case "16 abyss":
                case "abyss":
                    recording = "KING_ABYSS_01_0";
                    effect = VoiceEffect.Cave;
                    break;
                default:
                    return "error voice scene [10|12|12 alt|13|14|15|16|abyss|" + StoryHelp + "|status]";
            }
            return Play(recording, effect, 0f) ? "ok " + recording : "error no recording " + recording;
        }

        public static string Describe()
        {
            HollowKnightVoices v = _current;
            string hooks = " hooks=" + HollowKnightVoiceHooks.Describe() + " pages=" + HollowKnightVoiceHooks.Pages;
            if (!HollowKnightVoiceHooks.Woven) return UnavailableText + hooks;
            if (v == null) return "voices: off" + hooks;
            int settingVol = v._settings != null ? v._settings.Volume : VoiceSettings.DefaultVolume;
            var text = new StringBuilder("voices: ").Append(v._status).Append(" lines=").Append(v._recordings.Count)
                .Append(" load=").Append(v._loadSeconds.ToString("0.00")).Append('s').Append(hooks)
                .Append(" line=").Append(v._wanted ?? "-").Append(" effect=").Append(v._effect)
                .Append(" held=").Append(v._held).Append(" volume=").Append(settingVol)
                .Append('(').Append(v._source.volume.ToString("0.00")).Append(')')
                .Append(" heldBack=").Append(v._runtime.Mute.HeldBackCount)
                .Append(" skippedFsm=").Append(v._runtime.SkippedFsmSummary)
                .Append(" sceneSkipped=").Append(v._scenePatcher != null ? v._scenePatcher.SkippedSummary : "none")
                .Append(" heard=").Append(v.LineHeard).Append(" locked=").Append(PageLocked)
                .Append(" dampened=").Append(v.DescribeDampen())
                .Append(" dream=").Append(VoiceDreamNail.Report)
                .Append(" menus=").Append(VoiceMenusHost.ReportSummary)
                .Append(" start=").Append((v._startSeconds * 1000f).ToString("0")).Append("ms")
                .Append(" peak=").Append(v._voicePeak.ToString("0.000")).Append(" output=").Append(v._outputPeak.ToString("0.000"));
            if (v._clip != null)
                text.Append(" at=").Append(v._source.time.ToString("0.00")).Append('/').Append(v._clip.length.ToString("0.00"))
                    .Append(' ').Append(v._clip.frequency).Append("Hz/").Append(v._clip.channels);
            if (v._reverb == null || v._lowPass == null) text.Append(" NO ROOM SOUND");
            return text.ToString();
        }
    }

    /// <summary>
    /// What the weaver calls from the game. These hooks are optional: when they do
    /// not fit a build of the game, it is ported without them.
    /// </summary>
    public static class HollowKnightVoiceHooks
    {
        const string GateType = "DualSoulsHollowKnightVoiceGate";
        const string LangGateType = "DualSoulsHollowKnightVoiceLangGate";
        const string AudioGateType = "DualSoulsHollowKnightVoiceAudioGate";
        const string SceneGateType = "DualSoulsHollowKnightVoiceSceneGate";

        internal static int Pages;

        static bool? _woven;
        static bool? _langWoven;
        static bool? _audioWoven;
        static bool? _scenesWoven;

        public static bool Woven
        {
            get
            {
                if (_woven == null) _woven = typeof(HeroController).Assembly.GetType(GateType, false) != null;
                return _woven.Value;
            }
        }

        public static bool LanguageWoven
        {
            get
            {
                if (_langWoven == null)
                    _langWoven = typeof(TeamCherry.Localization.Language).Assembly.GetType(LangGateType, false) != null ||
                        typeof(HeroController).Assembly.GetType(LangGateType, false) != null;
                return _langWoven.Value;
            }
        }

        public static bool AudioWoven
        {
            get
            {
                if (_audioWoven == null) _audioWoven = typeof(HeroController).Assembly.GetType(AudioGateType, false) != null;
                return _audioWoven.Value;
            }
        }

        public static bool ScenesWoven
        {
            get
            {
                if (_scenesWoven == null) _scenesWoven = typeof(HeroController).Assembly.GetType(SceneGateType, false) != null;
                return _scenesWoven.Value;
            }
        }

        internal static string Describe()
        {
            if (Woven && LanguageWoven && AudioWoven && ScenesWoven) return "yes";
            if (!Woven && !LanguageWoven && !AudioWoven && !ScenesWoven) return "no";
            var missing = new List<string>();
            if (!Woven) missing.Add("dialogue");
            if (!LanguageWoven) missing.Add("language");
            if (!AudioWoven) missing.Add("audio");
            if (!ScenesWoven) missing.Add("scenes");
            return "partial(missing:" + string.Join(",", missing.ToArray()) + ")";
        }

        // The weaver passes what it found in the dialogue box: a build that names it differently has no hook.
        public static void AfterShowPage(MonoBehaviour box, string conversation, int shown, int page)
        {
            // Asked for a page that does not exist, the box only ends the conversation.
            if (!HollowKnightVoices.Active || shown != page) return;
            Pages++;
            HollowKnightVoices.PageShown(box, conversation, shown);
        }

        // Kept for already-ported games woven before BeforeHideText took the box.
        public static void BeforeHideText()
        {
            if (HollowKnightVoices.Active) HollowKnightVoices.PageHidden(null);
        }

        public static void BeforeHideText(MonoBehaviour box)
        {
            if (HollowKnightVoices.Active) HollowKnightVoices.PageHidden(box);
        }

        public static string AfterLanguageGet(string value, string key, string sheetTitle)
        {
            return HollowKnightVoices.Active ? HollowKnightVoices.LanguageGot(value, key, sheetTitle) : value;
        }

        public static bool BeforeAudioAction(object action)
        {
            return HollowKnightVoices.Active && HollowKnightVoices.HoldAudioAction(action);
        }

        public static void AfterAnimatorSequenceBegin()
        {
            if (HollowKnightVoices.Active) HollowKnightVoices.OpeningSequenceBegan();
        }

        public static bool BeforeAnimatorSequenceSkip()
        {
            return HollowKnightVoices.Active && HollowKnightVoices.OpeningSequenceSkipping();
        }

        public static bool BeforeChainSequenceUpdate()
        {
            return HollowKnightVoices.Active && HollowKnightVoices.HoldChainSequence();
        }
    }
}
#endif
