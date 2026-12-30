using System;
using System.Collections;
using System.Collections.Generic;
using DualSouls.Mods.HollowKnight;
using UnityEngine;

// Dual-screen for the AYN Thor (native GPU blit, GLES3). Three private/empty Unity layers are
// taken over and rendered by dedicated cameras into one RenderTexture, which libhkgpu blits onto a
// second EGL window surface on the bottom panel:
//   hudLayer(6) -> persistent HUD (Hud Canvas) + menu logo, drawn by hudCam2 (bottom, 75% top-left)
//   tutLayer(7) -> tutorials / focus / attribution / focus-heal particles, drawn by promptCam (100%)
//   ATTR_LAYER(3) -> the opening attribution + the bottom-screen COMPANION, drawn by attrCam
// The three private layers are stripped from every on-screen camera EVERY frame so nothing leaks to
// the main display (also keeps the menu logo off the main screen during the intro). Live-tunable
// values come from hkds_layout.json in persistentDataPath (hot-reloads; see HKLayout.cs).
//
// The class is a `partial` split by concern (all parts share one instance's private fields; ownership is by
// placement — a field lives in the file that owns its lifecycle):
//   HKDualScreen.cs                  [M]  MAIN GAME: MonoBehaviour lifecycle, Boot, the per-frame Tick() ORCHESTRATOR,
//                                         L3+R3 combo, HK HUD re-layer, tutorial/heal/lore routing to the
//                                         bottom, backdrop capture, bottom title logo, attribution.
//                                         The main screen's own functions are in HollowKnightMainScreen.
//   HKDualScreen.Bottom.Layering.cs  [B1] BOTTOM SCREEN: the bottom cameras, private layers, dual-screen toggle,
//                                         pause gate, popup/fade observation.
//   HKDualScreen.Shell.cs            [B2] the shared DsShell lower screen (pages in src/lower): build, touch,
//                                         idle/pause/visibility, header band for the live HUD, title-card logo.
//   HKDualScreen.Bottom.Hud.cs       [B3] hudCam2 mirror of HK's masks/soul/geo + tutorial/dialogue framing.
//   HKDualScreen.Bottom.NativeHud.cs [B3] the live HUD's fit into the shell's header band.
//   HKDualScreen.Util.cs             [U]  shared helpers (find/bounds/layer/TMP/localization/texture bake).
public partial class HKDualScreen : MonoBehaviour
{


    static HKLayout cfg { get { return HollowKnightMainScreen.Layout; } }   // read there, also while this screen does not run

    bool wired;

    int scanTick;

    Transform creditT;                                          // opening attribution ("Credits")

    bool bgShow;

    Transform dreamLoreCameraT;                                  // cached tk2dCamera for focus-tablet lore
    Transform dreamLoreT;                                       // cached tk2dCamera/Audio/Dream Dialogue (focus-tablet lore)

    Transform dlgBoxT; PlayMakerFSM dlgBoxFsm; bool loreDialogueOpen;   // B4/B5: DialogueManager/DialogueBox ("Box Open" FSM) -> route to bottom + hide companion while reading a lore tablet
    Transform dlgDreamT; PlayMakerFSM dlgDreamFsm; MeshRenderer dlgDreamMr;   // #246: DialogueManager "Box Open Dream" / "Box Dream" -> hide companion while a dream thought shows
    Transform dlgYnT; PlayMakerFSM dlgYnFsm;                                  // #248: DialogueManager "Box Open YN" -> hide companion while a yes/no prompt shows
    Transform dlgNameT; int dlgNameOrigLayer = -1; Vector3 dlgNameOrigLocal; bool dlgNameRouted; float dlgNameHoldT = -1f; float dlgBoxDownT = -1f;   // fix#4(157-fb): the SPEAKER NAME plate follows the box to the bottom
    bool creditNow;                                     // fix#3(157-fb): attribution overlays the live companion

    readonly List<Transform> tutRoots = new List<Transform>();          // tutorial/focus-prompt subtrees moved to the bottom (tutLayer) -> hide companion while any is actually drawing

    readonly Dictionary<Transform, Vector3> healBase = new Dictionary<Transform, Vector3>();  // heal-fx clone -> base pos

    readonly List<Transform> healDead = new List<Transform>(); // scratch for pruning destroyed clones

    readonly DsCompanion companion = new DsCompanion();   // L3+R3, over the config and across its hot-reloads


    readonly WaitForEndOfFrame _eof = new WaitForEndOfFrame();   // cached yield object (per-frame `new` is a GC alloc)

    // GameCameras.instance / GameManager.instance log an error every time their
    // singleton has not been created yet. The launcher/title startup path can
    // legitimately run HKDualScreen before those scene owners exist, so cache
    // them through Unity's silent scene lookup and do no HUD work until both
    // are ready. Unity's destroyed-object null semantics automatically re-arm
    // discovery if either owner is ever replaced.
    GameCameras resolvedGameCameras;
    GameManager resolvedGameManager;

    bool TryResolveSceneManagers(out GameCameras cameras, out GameManager manager)
    {
        if (resolvedGameCameras == null)
            resolvedGameCameras = UnityEngine.Object.FindFirstObjectByType<GameCameras>();
        if (resolvedGameManager == null)
            resolvedGameManager = UnityEngine.Object.FindFirstObjectByType<GameManager>();
        cameras = resolvedGameCameras;
        manager = resolvedGameManager;
        return cameras != null && manager != null;
    }

    // ---- narrative overlays: move onto the bottom-screen layers by name ------------------------
    // tutorials/focus popups AND the opening attribution ("Credits") (UI layer) -> tutLayer, drawn by
    // promptCam (full-frame bottom; FrameHudCams zooms it by creditScale while the credit draws — the old
    // ATTR_LAYER/attrCam home is owned by the companion whenever it is on, which is the shipped default,
    // so credits parked there never rendered). World signposts (layer 0) + focus-tablet lore untouched.
    public sealed class TutorialInventoryWatch : MonoBehaviour
    {
        internal HKDualScreen Owner;
        void OnTransformChildrenChanged() { if (Owner != null) Owner.tutorialInventoryDirty = true; }
        void OnTransformParentChanged() { if (Owner != null) Owner.tutorialInventoryDirty = true; }
        void OnDestroy() { if (Owner != null) Owner.tutorialInventoryDirty = true; Owner = null; }
    }
    struct TutorialScene { public int Handle, Roots; public bool Loaded; }
    readonly List<TutorialScene> tutorialScenes = new List<TutorialScene>();
    readonly List<GameObject> tutorialSceneRoots = new List<GameObject>();
    readonly List<Transform> tutorialScanRoots = new List<Transform>();
    readonly List<TutorialInventoryWatch> tutorialWatches = new List<TutorialInventoryWatch>();
    Transform tutorialPersistentRoot;
    bool tutorialInventoryReady, tutorialInventoryDirty;
    int tutorialInventoryLayer, tutorialRecoveryFrame;

    void ScanTutorials(int layer)
    {
        int n = UnityEngine.SceneManagement.SceneManager.sceneCount;
        var cameras = resolvedGameCameras;
        Transform persistentRoot = cameras != null ? cameras.transform.root : null;
        bool discover = !tutorialInventoryReady || tutorialInventoryDirty || tutorialInventoryLayer != layer ||
            tutorialScenes.Count != n || tutorialPersistentRoot != persistentRoot || Time.frameCount >= tutorialRecoveryFrame;
        for (int i = 0; !discover && i < n; i++)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            var old = tutorialScenes[i];
            discover = scene.handle != old.Handle || scene.isLoaded != old.Loaded || scene.rootCount != old.Roots;
        }
        for (int i = 0; !discover && i < tutorialScanRoots.Count; i++) discover = tutorialScanRoots[i] == null;
        for (int i = tutRoots.Count - 1; i >= 0; i--)
        {
            var root = tutRoots[i];
            if (root == null) { tutRoots.RemoveAt(i); discover = true; }
            else if (root.gameObject.layer != layer) RouteToLayer(root, layer);
        }
        if (creditT != null && creditT.gameObject.layer != layer) RouteToLayer(creditT, layer);
        if (!discover) return;

        tutorialInventoryReady = false;
        RetireTutorialWatches();
        tutorialScenes.Clear(); tutorialScanRoots.Clear();
        tutorialInventoryDirty = false;
        for (int i = 0; i < n; i++)
        {
            var scene = UnityEngine.SceneManagement.SceneManager.GetSceneAt(i);
            tutorialScenes.Add(new TutorialScene { Handle = scene.handle, Loaded = scene.isLoaded, Roots = scene.rootCount });
            if (!scene.isLoaded) continue;
            scene.GetRootGameObjects(tutorialSceneRoots);
            for (int r = 0; r < tutorialSceneRoots.Count; r++)
            {
                var root = tutorialSceneRoots[r].transform;
                tutorialScanRoots.Add(root); WatchTutorialNode(root); ScanNode(root, layer);
            }
        }
        // The hidden DontDestroyOnLoad scene is absent from SceneManager's list.
        if (persistentRoot != null && !tutorialScanRoots.Contains(persistentRoot))
        { tutorialScanRoots.Add(persistentRoot); WatchTutorialNode(persistentRoot); ScanNode(persistentRoot, layer); }
        tutorialSceneRoots.Clear();
        tutorialPersistentRoot = persistentRoot; tutorialInventoryLayer = layer;
        // Names/layers can change without a transform event. Keep recovery bounded,
        // without rebuilding known inventories on each thirty-frame admission poll.
        tutorialRecoveryFrame = Time.frameCount + 120;
        tutorialInventoryReady = true;
    }

    void RetireTutorialWatches()
    {
        foreach (var watch in tutorialWatches) if (watch != null && watch.Owner == this) watch.Owner = null;
        tutorialWatches.Clear();
    }

    void WatchTutorialNode(Transform root)
    {
        var watch = root.GetComponent<TutorialInventoryWatch>();
        if (watch == null) watch = root.gameObject.AddComponent<TutorialInventoryWatch>();
        if (watch.Owner == this) return;
        watch.Owner = this; tutorialWatches.Add(watch);
    }

    void ScanNode(Transform t, int layer)
    {
        if (t == null) return;
        var go = t.gameObject;
        string nm = go.name;   // PERF: match with NameHas (no ToLowerInvariant alloc per node — this recurses whole scenes)
        bool onUI = go.layer == UI_LAYER || go.layer == hudLayer || go.layer == layer || go.layer == ATTR_LAYER;
        // Watch native UI ancestry and scene roots, not every world object.
        if (onUI) WatchTutorialNode(t);
        bool isCredit = onUI && NameHas(nm, "credit");
        bool isTut = (go.layer == UI_LAYER || go.layer == hudLayer || go.layer == layer) &&
                     (NameHas(nm, "tutorial") || NameHas(nm, "focus_prompt")) &&
                     // #74: the map names King's Pass after its scene, Tutorial_01; that is no prompt.
                     t.GetComponentInParent<GameMap>(true) == null;
        if (isCredit || isTut)
        {
            RouteToLayer(t, layer);
            // target the actual credit TEXT (not "tutorial_credits_blank") for centering
            if (isCredit && !NameHas(nm, "blank")) creditT = t;
            if (isTut && !tutRoots.Contains(t)) tutRoots.Add(t);   // track -> hide companion while this tutorial actually draws on the bottom
            return;   // whole subtree moved; don't recurse further
        }
        for (int i = 0; i < t.childCount; i++) ScanNode(t.GetChild(i), layer);
    }

    // ---- focus-heal splash: route "HP Up Particles(Clone)" to the bottom -----------------------
    // The mask-fill splash is "HP Up Particles(Clone)" (ParticleSystems "Max Up 1/2"), instantiated
    // on layer 5 OUTSIDE the HUD each heal, so it gets stuck at the top-left of the main screen. Its
    // particles default to World simulation space (ignore the transform) and HK re-drives its
    // position every frame. Fix: switch the systems to Local space, then PIN base+offset every frame
    // (overriding HK) so cfg.healOffX/Y/Scale place it on the bottom, on the healed mask.
    int healFind;

    void RouteHealParticles()
    {
        if (cfg.routeHudFx != 1) return;
        // Pin tracked clones EVERY frame (HK re-drives their position) + prune destroyed ones. Cheap:
        // the dict holds ~1 entry, and is empty except during the ~1s heal effect.
        if (healBase.Count > 0)
        {
            healDead.Clear();
            foreach (var k in healBase.Keys) if (k == null) healDead.Add(k);
            for (int i = 0; i < healDead.Count; i++) healBase.Remove(healDead[i]);
            foreach (var kv in healBase)
            {
                var root = kv.Key;
                if (root == null) continue;
                root.position = kv.Value + new Vector3(cfg.healOffX, cfg.healOffY, 0f);
                if (root.gameObject.layer != tutLayer) RouteToLayer(root, tutLayer);
            }
        }
        // Catch a NEW clone only every 6th frame: GameObject.Find walks all active scene objects and
        // (on the common no-heal frame) returns null only after a full traversal — doing that every
        // frame is the lag. Every ~6 frames (~100ms) still catches the ~1s effect before it's visible.
        if ((healFind++ % 6) != 0) return;
        var found = GameObject.Find("HP Up Particles(Clone)");
        if (found == null || healBase.ContainsKey(found.transform)) return;
        var t = found.transform;
        // fix(171): HK spawns a NEW clone per heal and the previous one can still be alive, so
        // GameObject.Find (first match only) kept returning the already-tracked clone and every
        // heal after the first was never routed — it played on the MAIN screen [user]. Renaming a
        // tracked clone makes the next Find return the NEXT untracked one. Safe: no HK script
        // looks this object up by name (decomp-checked; it's referenced by the spawner directly).
        found.name = "HP Up Particles(HKDS)";
        var systems = t.GetComponentsInChildren<ParticleSystem>(true);
        for (int i = 0; i < systems.Length; i++)
        {
            var main = systems[i].main;
            if (main.simulationSpace != ParticleSystemSimulationSpace.Local)
            {
                main.simulationSpace = ParticleSystemSimulationSpace.Local;  // follow the transform
                systems[i].Clear(true); systems[i].Play(true);               // re-emit in local space
            }
        }
        healBase[t] = t.position;
        if (cfg.healScale != 1f) t.localScale *= cfg.healScale;
        RouteToLayer(t, tutLayer);
        Dbg($"HKDS heal-fx base=({t.position.x:F1},{t.position.y:F1})");
    }

    // ---- focus-tablet lore -> bottom -----------------------------------------------------------
    // The dream lore ("Higher beings…") is "Dream Dialogue" under tk2dCamera/Audio, on layer 5 (main).
    // Route it to the full-frame bottom camera (promptCam) so it reads on the bottom like tutorials.
    // Rendering-only move — the reader input (press to advance/close) is untouched.
    void RouteDreamLore()
    {
        if (cfg.routeHudFx != 1) return;
        if (dreamLoreCameraT == null)
        {
            var c = GameObject.Find("_GameCameras/CameraParent/tk2dCamera");
            if (c != null) dreamLoreCameraT = c.transform;
        }
        if (dreamLoreCameraT == null) return;
        if (dreamLoreT == null) dreamLoreT = dreamLoreCameraT.Find("Audio/Dream Dialogue");   // finds it even while inactive
        if (dreamLoreT != null && dreamLoreT.gameObject.layer != tutLayer)
            RouteToLayer(dreamLoreT, tutLayer);
    }

    // ---- stone lore tablets / NPC dialogue -> bottom + hide companion (B4/B5) -------------------
    // Stone lore tablets show their text through HK's shared DialogueManager/DialogueBox, whose "Box Open"
    // FSM enters state "Box Up" while a line is displayed. That path does NOT drop the Hud Canvas alpha, so
    // the HUD-alpha sync (compHudSync) never caught it -> the bottom companion stayed up over the lore, and
    // the lore never moved to the bottom. Here: find that box once, and while it is UP route it to the
    // bottom (promptCam) + set loreDialogueOpen so the companion hides. "Box Open Dream" (#246) and
    // "Box Open YN" (#248) share DialogueManager and also hide the lower page while up; shop and
    // inventory menus live outside DialogueManager and stay untouched.
    static bool IsBoxUp(PlayMakerFSM fsm)
    {
        if (fsm == null) return false;
        try { var st = fsm.ActiveStateName; return !string.IsNullOrEmpty(st) && st.StartsWith("Box Up", StringComparison.Ordinal); }
        catch { return false; }
    }

    void RouteLoreDialogue()
    {
        loreDialogueOpen = false;
        if (cfg.compHudSync != 1) return;
        if (dlgBoxFsm == null)
        {
            if ((Time.frameCount % 30) != 0) return;   // PERF: GameObject.Find walks the whole hierarchy — retry ~2x/s, not per frame (it stays null the entire main menu)
            var m = GameObject.Find("_GameCameras/HudCamera/DialogueManager");
            if (m != null)
            {
                foreach (var f in m.GetComponentsInChildren<PlayMakerFSM>(true))
                {
                    if (f == null) continue;
                    if (f.FsmName == "Box Open") { dlgBoxFsm = f; dlgBoxT = f.transform; }
                    else if (f.FsmName == "Box Open Dream") { dlgDreamFsm = f; dlgDreamT = f.transform; }
                    else if (f.FsmName == "Box Open YN") { dlgYnFsm = f; dlgYnT = f.transform; }
                }
                var dreamBox = m.transform.Find("Box Dream");
                if (dreamBox != null) dlgDreamMr = dreamBox.GetComponent<MeshRenderer>();
            }
        }
        if (dlgBoxFsm == null || dlgBoxT == null) return;
        bool up = IsBoxUp(dlgBoxFsm);
        bool dreamUp = IsBoxUp(dlgDreamFsm) || (dlgDreamMr != null && dlgDreamMr.enabled && dlgDreamMr.gameObject.activeInHierarchy);
        bool ynUp = IsBoxUp(dlgYnFsm);
        if (dreamUp)
        {
            if (dlgDreamT != null && dlgDreamT.gameObject.layer != tutLayer) RouteToLayer(dlgDreamT, tutLayer);
            if (dlgBoxT.gameObject.layer != tutLayer) RouteToLayer(dlgBoxT, tutLayer);
            loreDialogueOpen = true;
        }
        if (ynUp)
        {
            if (dlgYnT != null && dlgYnT.gameObject.layer != tutLayer) RouteToLayer(dlgYnT, tutLayer);
            if (dlgBoxT.gameObject.layer != tutLayer) RouteToLayer(dlgBoxT, tutLayer);
            loreDialogueOpen = true;
        }
        // Keep the cached speaker name ACROSS the segments of one conversation (HK closes and reopens the box
        // between lines), and only drop it once the box has stayed down long enough to be a real end.
        if (!up)
        {
            // fix(1.0.1e) [user: "the name is not rendered correctly"]: HIDING the label and FORGETTING the
            // name are two different things. Holding the label up for the 1.5 s grace left it on screen after
            // the box closed — by which point the bottom camera has already returned to companion framing, so
            // it drew across the top of the map at the wrong scale. Hide it the moment the box goes down; keep
            // the cached name a little longer so the next segment of the same conversation still has it.
            SetNameClone(false);
            if (dlgBoxDownT < 0f) dlgBoxDownT = Time.unscaledTime;
            if (Time.unscaledTime - dlgBoxDownT > 1.5f) dlgNameStr = "";
        }
        else dlgBoxDownT = -1f;
        if (up)
        {
            if (dlgBoxT.gameObject.layer != tutLayer) RouteToLayer(dlgBoxT, tutLayer);   // render on the bottom
            loreDialogueOpen = true;
            // fix#2(160-fb): the SPEAKER NAME is HK's "Title Small" card (Main/Sub/Super TMPs) under
            // HudCamera — NOT a DialogueManager child, which is why the earlier sibling search missed
            // it. Route the whole card to the bottom while the box is up; CenterDialogue parks it at
            // the bottom screen's bottom-left [user].
            if (dlgNameT == null && dlgBoxT.parent != null && dlgBoxT.parent.parent != null)
            {
                dlgNameT = FindDeep(dlgBoxT.parent.parent, "Title Small");
                // Only a newly discovered card invalidates its native bindings.
                if (dlgNameT != null) { dlgNameSrcTmps = null; dlgTitleFsm = null; dlgTitleFsmSearched = false; }
            }
            if (dlgNameT != null && !dlgNameRouted)
            {
                // fix(1.0.2) [user: "the dialog char name is not top left now slightly right"]: this used to
                // save and restore the WORLD position, but the card lives under HudCamera and HK places it in
                // LOCAL space (its FSM's SetPosition actions are all space=Self). A world position captured at
                // one moment is wrong as soon as the camera moves, so the card came back slightly off. Local.
                dlgNameOrigLayer = dlgNameT.gameObject.layer; dlgNameOrigLocal = dlgNameT.localPosition; dlgNameHoldT = -1f;
                dlgNameSeen = NameCardText(); dlgRouteT = Time.unscaledTime;   // what the card held BEFORE this conversation
                ZeroNameCard();   // never let the previous speaker's name flash through
                SetLayerRecursive(dlgNameT, tutLayer); dlgNameRouted = true;
                if (cfg.debug == 1) Dbg($"HKDS dlg name '{dlgNameT.name}' -> bottom");
            }
        }
        else if (dlgNameRouted && dlgNameT == null)
        {   // fix(1.0.1d): the card is destroyed on LEVEL LOADED. Unity's null-overload then made the restore
            // branch below unreachable and left dlgNameRouted stuck TRUE for the rest of the session.
            dlgNameRouted = false; dlgNameHoldT = -1f; dlgNameOrigLayer = -1;
        }
        else if (dlgNameRouted && dlgNameT != null)
        {   // box closed: hand the name plate back to the main screen exactly as it was.
            // fix(1.0.1c) [user: "the dialog char name after closing in bottom screen is blipping on off in
            // main screen"]: HK keeps FADING the card out for a few frames after the box goes down, so
            // restoring it the instant the box closed put those last visible frames back on the TOP screen
            // as a flash. Hold it on the bottom until it has actually faded to nothing (or 3 s have passed,
            // so a card that never clears its alpha can't strand the plate on our layer).
            if (dlgNameHoldT < 0f) dlgNameHoldT = Time.unscaledTime;
            if (NameCardAlpha() <= 0.02f || Time.unscaledTime - dlgNameHoldT > 3f)
            {
                SetLayerRecursive(dlgNameT, dlgNameOrigLayer >= 0 ? dlgNameOrigLayer : 5);
                dlgNameT.localPosition = dlgNameOrigLocal; dlgNameRouted = false; dlgNameHoldT = -1f;
            }
        }
        if (cfg.debug == 1 && up && (Time.frameCount % 45) == 0) Dbg("HKDS lore/dialogue BOX UP -> bottom + hide companion");
    }

    void SyncBgCapture(GameCameras gc)
    {
        // The canonical gameplay shell is opaque black. bgShow remains the
        // gameplay/title authority used by LogoTick, not a capture switch.
        if (clearCam != null) clearCam.clearFlags = CameraClearFlags.SolidColor;
    }

    static bool started;

    // Idempotent: the companion is created either at process start (data already good) or the
    // moment the hub hands over to the game. Both paths land here so neither can double-create it.
    public static HKDualScreen EnsureStarted()
    {
        if (started && activeInstance != null) return activeInstance;
        started = true;
        var go = new GameObject("HKDualScreen");
        DontDestroyOnLoad(go);
        activeInstance = go.AddComponent<HKDualScreen>();
        return activeInstance;
    }
    static HKDualScreen activeInstance;


    IEnumerator Start()
    {
        // The report and the test commands work without a second display, and with "Dual screen"
        // switched off, where no transport ever comes. As in Silksong.
        while (transport == null && !directDisplayShuttingDown)
        {
            try { TickTestTools(); }
            catch (Exception e) { TickError(e); }
            yield return null;
        }
        if (directDisplayShuttingDown) yield break;
        SetupBottomCameras();
        // One-shot GPU capability report (asset-pipeline planning: can this device use the PC's DXT/BC textures
        // directly, or must the OBB stay ASTC?). One log line at boot, debug-independent.
        try
        {
            Debug.Log("HKDS texcaps DXT1=" + SystemInfo.SupportsTextureFormat(TextureFormat.DXT1)
                    + " DXT5=" + SystemInfo.SupportsTextureFormat(TextureFormat.DXT5)
                    + " BC4=" + SystemInfo.SupportsTextureFormat(TextureFormat.BC4)
                    + " BC7=" + SystemInfo.SupportsTextureFormat(TextureFormat.BC7)
                    + " ASTC6x6=" + SystemInfo.SupportsTextureFormat(TextureFormat.ASTC_6x6)
                    + " gpu='" + SystemInfo.graphicsDeviceName + "' api=" + SystemInfo.graphicsDeviceType);
        }
        catch { }

        // ONE per-frame orchestrator. The body lives in Tick() so it can be try/caught: C# forbids `yield` inside a
        // try that has a catch, and before this a single uncaught exception (destroyed attrCam on scene reload, a
        // dead TMP in frameTabs, a clone destroyed mid-frame...) terminated the coroutine PERMANENTLY -> HUD mirror,
        // backdrop, companion AND the native blit all stopped for the rest of the session with no recovery.
        while (!directDisplayShuttingDown)
        {
            try
            {
                if (directDisplayRestorePending)
                    RetryPendingDirectDisplayRestore();
                else
                    Tick();
            }
            catch (Exception e) { TickError(e); }
            yield return _eof;   // PERF: cached; `new WaitForEndOfFrame()` every frame is a GC alloc
        }
    }

    // Rate-limited error reporter for Tick(): first occurrence of a distinct message immediately, then at most one
    // line per 5 s, so a permanently-broken frame doesn't flood logcat but is never silent either.
    string _lastTickErr; float _nextTickErrLog; int _tickErrN;

    void TickError(Exception e)
    {
        _tickErrN++;
        string msg = e.GetType().Name + ": " + e.Message;
        if (msg != _lastTickErr || Time.unscaledTime >= _nextTickErrLog)
        {
            _lastTickErr = msg; _nextTickErrLog = Time.unscaledTime + 5f;
            Debug.Log($"HKDS tick err #{_tickErrN} {msg}\n{e.StackTrace}");
        }
    }

    // The per-frame body (runs at end-of-frame from the Start() coroutine). This is the ORCHESTRATOR. ORDER MATTERS:
    //   dsOn before the camera enables; RouteLoreDialogue (sets loreDialogueOpen) before the popup gate;
    //   the HUD framing before ShellTick, which decides the lower screen's visibility from this frame's popups.
    // What the player gets on the MAIN screen does not belong here: this runs only with a second display.
    // HollowKnightMainScreen has it.
    void Tick()
    {
        TickTestTools();
        GameCameras gc;
        GameManager gm;
        if (!TryResolveSceneManagers(out gc, out gm)) { RestoreHudCameraState(); HideShell(); return; }
        ValidateHudCameraState(gc);
        PushInputSettings();      // M : config -> HKControllerService / HKInputDebug

        bool paused = HollowKnightMainScreen.Paused(gm);
        PollCompanionCombo();                             // M : L3+R3 runtime companion toggle
        bool dsOn = ApplyDualScreenToggle();              // B1: dual-screen master + camera enables (BEFORE companionOn)
        // Display loss, pause teardown, or a product toggle has already run
        // SetTransportActive(false), which restores the live HUD and every
        // routed overlay. Stop here so none of the bottom-screen hooks can
        // route those objects again while transport is inactive.
        if (!dsOn) { RestoreHudCameraState(); HideShell(); return; }
        bool companionOn = companion.On(cfg.companion == 1);

        bgShow = gc != null && gc.hudCanvas != null && gc.hudCanvas.transform.gameObject.activeInHierarchy && !paused && !HollowKnightMainScreen.InventoryUp;
        bool hudFadedInGameplay = HudFadedInGameplay(gc);   // B1: HK faded its HUD (lore tablet / cutscene) -> hide companion

        bool atMenu = false; try { atMenu = gm.gameState == GlobalEnums.GameState.MAIN_MENU; } catch { }
        StripPrivateLayers(gc, atMenu);     // B1: keep the 3 private layers off every on-screen camera
        if (atMenu) RestoreHudCameraState();
        // QUIT-TO-MENU is the session boundary: the next save starts fresh on the Map page
        // with its own data and any language chosen in the menu.
        if (atMenu && !wasAtMenu && shell != null) { DisposeShell(); Dbg("HKDS session reset: quit-to-menu -> shell rebuilt on next use"); }
        wasAtMenu = atMenu;

        ApplyLowerPauseGate(gc, paused); // B1: route HUD before tutorial hooks; paused gameplay roles stay hidden
        bool popupAny = false;
        if (!paused && !atMenu && gc != null && gc.hudCamera != null)
        {
            var src = gc.hudCamera;
            MainGameHooks(gc);        // M : tutorial/heal/lore routing (RouteLoreDialogue sets loreDialogueOpen)
            // Popup gate, computed ONCE per frame after the routing hooks: a dialogue box, a tutorial prompt or
            // the attribution card drawing on the bottom hides the shell AND (compPopupBlack) blanks the HUD,
            // so the popup reads on clean black.
            bool creditShowing = CreditShowing();
            creditNow = creditShowing;
            popupAny = loreDialogueOpen || creditShowing || BottomOverlayActive();
            popupBlack = cfg.compPopupBlack == 1 && popupAny;
            SyncBgCapture(gc);        // black shell; never construct or render a second scenery camera
            // The live HUD draws in the shell's header band; with the companion off it keeps that band alone.
            bool hudBlocked = popupBlack || (companionOn && !shellHudWanted) || !shellHudDestinationValid;
            FrameHudCams(src, hudBlocked, creditShowing);   // B3: hudCam2 (HUD in the header) + promptCam framing
            SyncBottomFade();          // B1: mirror the main screen's CameraFade (room/death/cutscene dims) onto the bottom
            if (creditShowing) CenterAttribution();   // M : keep the credit card on promptCam's view axis
            if (!wired) { Dbg($"HKDS wired (direct display) hud={hudLayer} tut={tutLayer}"); wired = true; }
        }
        else
        {
            if (hudCam2 != null) hudCam2.cullingMask = 0;   // menu/intro/pause: the shell's title card carries the logo
            popupBlack = false;
        }

        ShellTick(gm, paused, companionOn, hudFadedInGameplay, popupAny);
    }

    void TickTestTools()
    {
        DsQaReport.Tick();        // Q : frame pacing + error census for the QA report
        PollCommands();           // Q : QA command file (adb-reachable)
    }

    // [M] Push virtual-controller / glyph settings to the input bridge (it owns the on-screen touch overlay).
    void PushInputSettings()
    {
        // P4: HKControllerService owns TouchEnabled (auto by hasGamepad).
        HkStageHooks.PushInputSettings(cfg);
        // P3/P6: HKControllerService owns the glyph family via direct activeGamepadType writes (the old
        // reflection forcing — fixControls/controllerStyle/gamepadAlias — is deleted). forceType=AUTO detects
        // the pad's brand from its VID/PID (P6); NINTENDO/XBOX/PS4/PS5/NONE force a family for testing.
    }

    // [M] Gamepad toggle for the companion (Android 13 blocks editing the on-device config without
    // adb): hold L3+R3 to flip it on/off. This runtime override survives config hot-reloads and
    // doubles as an escape hatch if the companion render misbehaves.
    void PollCompanionCombo()
    {
        bool combo = Input.GetKey(HkStageHooks.JoyBtn(8)) && Input.GetKey(HkStageHooks.JoyBtn(9));
        if (companion.Poll(combo, cfg.companion == 1))
            Debug.Log($"HKDS companion {(companion.On(true) ? "ON" : "OFF")} (L3+R3)");
    }

    // [M] Move the whole top-left HUD anchor (Anchor TL, two levels above Hud Canvas) onto the
    // private lower-display HUD layer while direct display owns it. Product/transport teardown explicitly
    // requests restoration to the original upper UI layer.
    void RelayerHud(GameCameras gc, bool restoreToUpperDisplay, bool suppressForPause = false)
    {
        ValidateHudCameraState(gc);
        if (restoreToUpperDisplay) RestoreHudCameraState();
        if (gc.hudCanvas != null)
        {
            var hudRoot = gc.hudCanvas.transform;
            if (hudRoot.parent != null && hudRoot.parent.parent != null)
                hudRoot = hudRoot.parent.parent;   // Anchor TL (fallback: Hud Canvas)
            // A replaced live root belongs to native upper UI again, not the lower role it last used.
            if (hudRootApplied != null && hudRootApplied != hudRoot)
                SetLayerRecursive(hudRootApplied, UI_LAYER);
            // Pause keeps the live HUD on hudLayer; ApplyLowerPauseGate culls it from hudCam2.
            // Product/transport restoration returns this subtree to the original upper UI layer.
            // New resident children are handled by the bounded structural-edge cache,
            // not an unchanged-gameplay periodic hierarchy walk.
            int wantLayer = restoreToUpperDisplay ? UI_LAYER : hudLayer;
            if (wantLayer != hudLayerApplied || hudRoot != hudRootApplied)
            { SetLayerRecursive(hudRoot, wantLayer); hudLayerApplied = wantLayer; hudRootApplied = hudRoot; }
            PreserveNativeHudVignette(hudRoot);
        }
    }
    int hudLayerApplied = -1; Transform hudRootApplied;   // RelayerHud change-detect

    bool popupBlack;   // this frame: a popup draws on the bottom AND compPopupBlack wants the HUD/backdrop blanked behind it

    // [M] Per-frame routing of the game's own overlays, in this order: tutorial scan,
    // then heal-particle / dream-lore / lore-dialogue routing to the bottom (RouteLoreDialogue sets
    // loreDialogueOpen). The backdrop capture runs from Tick AFTER these, so its popup gate sees this frame's result.
    // The speaker-name card is not just re-layered, it is repositioned too, and our stand-in label lives on
    // the dialogue box — so it needs handing back explicitly, not just via the layer map.
    void RestoreNameCard()
    {
        try { RestoreNameCardOrThrow(); }
        catch (Exception e) { WarnOnce("name card restore", e); }
    }

    // Transport shutdown must know whether the original ownership was really
    // restored. Keep state intact on failure so DirectDisplay can retry.
    void RestoreNameCardOrThrow()
    {
        if (dlgNameRouted && dlgNameT != null)
        {
            SetLayerRecursive(dlgNameT, dlgNameOrigLayer >= 0 ? dlgNameOrigLayer : UI_LAYER);
            dlgNameT.localPosition = dlgNameOrigLocal;
        }
        SetNameClone(false); dlgNameStr = "";
        dlgNameRouted = false; dlgNameHoldT = -1f; dlgNameOrigLayer = -1; loreDialogueOpen = false;
    }

    void MainGameHooks(GameCameras gc)
    {
        if ((scanTick++ % 30) == 0) ScanTutorials(tutLayer);
        RouteHealParticles();
        RouteDreamLore();
        RouteLoreDialogue();   // B4/B5: stone-tablet / NPC dialogue box -> bottom + set loreDialogueOpen
    }

    // Opening attribution: recentre the (freely animating) "Credits" onto promptCam's view axis via its
    // combined renderer bounds (promptCam draws tutLayer, where ScanNode now parks it; FrameHudCams zooms
    // the camera by creditScale while it draws). Do NOT force localScale — HK fades it in from scale 0, so
    // forcing it locked it at 0 (degenerate/NaN). NaN-guard the bounds (some child renderers report NaN).
    void CenterAttribution()
    {
        if (creditT == null || !creditT.gameObject.activeInHierarchy) return;
        var rends = creditT.GetComponentsInChildren<Renderer>();
        bool have = false; Bounds b = new Bounds();
        for (int i = 0; i < rends.Length; i++)
        {
            var rb = rends[i].bounds;
            if (float.IsNaN(rb.center.x) || float.IsInfinity(rb.center.x)) continue;
            if (rb.size.sqrMagnitude < 1e-8f) continue;
            if (!have) { b = rb; have = true; } else b.Encapsulate(rb);
        }
        if (!have) return;   // no valid bounds this frame -> leave it where it is
        var cam = promptCam.transform;
        float along = Vector3.Dot(b.center - cam.position, cam.forward);
        Vector3 axisPoint = cam.position + cam.forward * along;
        Vector3 delta = axisPoint - b.center;
        if (float.IsNaN(delta.x) || float.IsInfinity(delta.x)) return;
        creditT.position += delta;
    }

    bool wasAtMenu;                    // edge detector for the quit-to-menu session reset (Tick)

    // ==== Debug: popup glyph repro + diagnostic (debug==1 only) ===========================================
    // The charm-tutorial / journal-update popups carry an animated tk2d BUTTON GLYPH ("Animation" child)
    // that reportedly renders empty on device. Bump compDbgMsgN in the config to spawn the journal popup on
    // demand (HK pre-spawns it; ShowJournalUpdateMsg is its real display path), and while any such popup is
    // active the renderer dump below shows exactly which part isn't drawing and why.
    int lastDbgMsgN;
    void DebugPopupTick()
    {
        if (cfg.compDbgMsgN != lastDbgMsgN)
        {
            lastDbgMsgN = cfg.compDbgMsgN;
            try { EnemyDeathEffects.ShowJournalUpdateMsg(cfg.compDbgMsgKind == 1); Debug.Log($"HKDS dbgmsg journal popup fired full={cfg.compDbgMsgKind == 1}"); }
            catch (Exception e) { Debug.Log($"HKDS dbgmsg err {e.Message}"); }
        }
        if ((Time.frameCount % 45) != 0) return;
        var go = GameObject.Find("Journal Update Msg(Clone)") ?? GameObject.Find("Journal Update Msg")
              ?? GameObject.Find("Charm Tutorial Msg(Clone)") ?? GameObject.Find("Charm Tutorial Msg");
        if (go != null) DumpPopupDiag(go);
    }

    void DumpPopupDiag(GameObject root)
    {
        try
        {
            var sb = new System.Text.StringBuilder($"HKDS popupdiag '{root.name}' L{root.layer} pos={root.transform.position}\n");
            foreach (var r in root.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                string extra = "";
                var mf2 = r.GetComponent<MeshFilter>();
                if (mf2 != null && mf2.sharedMesh != null) extra += $" verts={mf2.sharedMesh.vertexCount}";
                foreach (var mb in r.GetComponents<MonoBehaviour>())
                {
                    if (mb == null) continue; var tn = mb.GetType().Name;
                    try
                    {
                        if (tn == "tk2dSprite") extra += $" tk2dId={mb.GetType().GetProperty("spriteId")?.GetValue(mb, null)}";
                        else if (tn == "tk2dSpriteAnimator") extra += $" animPlaying={mb.GetType().GetProperty("Playing")?.GetValue(mb, null)}";
                        else if (tn.Contains("TextMeshPro")) { var tx = mb.GetType().GetProperty("text")?.GetValue(mb, null) as string; extra += $" tmp='{(tx != null && tx.Length > 28 ? tx.Substring(0, 28) : tx)}'"; }
                    }
                    catch { }
                }
                var m = r.sharedMaterial;
                sb.Append($"  {r.name} L{r.gameObject.layer} act={r.gameObject.activeInHierarchy} en={r.enabled} vis={r.isVisible}")
                  .Append($" b={r.bounds.size.x:F2}x{r.bounds.size.y:F2} mat={(m != null ? m.name : "-")} sh={(m != null && m.shader != null ? m.shader.name : "-")} tex={(m != null && m.mainTexture != null ? m.mainTexture.name : "-")}{extra}\n");
            }
            Debug.Log(sb.ToString());
        }
        catch (Exception e) { Debug.Log($"HKDS popupdiag err {e.Message}"); }
    }
}
