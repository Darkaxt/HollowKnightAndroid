using System;
using DualSouls.Mods.HollowKnight;
using UnityEngine;

// Repairs of the game's own main screen: the ground after a dream gate, the empty counters and the
// spells of its inventory. HollowKnightMainScreen runs them while a save is played,
// with or without a lower screen, and reports what goes wrong. Values come from hkds_layout.json (HKLayout).
static class HkMainScreenFixes
{
    static HKLayout Layout { get { return HollowKnightMainScreen.Layout; } }
    static void Dbg(string m) { if (Layout.debug == 1) Debug.Log(m); }

    static bool tilemapCheckPending;   // armed by any scene transition; one post-arrival check per transition (edge-based, NOT
    static int tilemapFixDelay;        // scene-name-based: a dreamgate reloads the SAME scene, so names never change)

    // Dreamgate teleports reload the CURRENT scene: for a moment two copies of it are loaded, and when the old copy
    // unloads, tk2dTileMap.OnDestroy's mesh cleanup (SpriteChunk.DestroyGameData -> DestroyMesh) takes the surviving
    // scene's chunk RENDER meshes with it - zero-vertex "Scenemap" chunks, so the flat ground fill vanishes and the
    // backdrop shows through below the floor. Collider meshes are separate objects and survive (floor stays solid).
    // Proven by renderer-dump diff 2026-08-17: clean Chunk 0 1/0 2 bounds y 0..32 -> bugged y 0..0 / missing.
    // No game code calls Build() at runtime and the DLL can't be patched, so: detect empty chunks after every
    // transition settles and rebuild in place via the public tk2dTileMap.Build(ForceBuild) (regenerates render +
    // collider data from the tilemap's serialized `data` + `spriteCollection`; heals identically to a room change).
    internal static void FixWipedTilemap()
    {
        var g = GameManager.instance; if (g == null) return;
        bool settled = false;
        try { settled = !g.IsInSceneTransition && g.gameState == GlobalEnums.GameState.PLAYING; } catch { }
        if (!settled) { tilemapCheckPending = true; tilemapFixDelay = 20; return; }
        if (!tilemapCheckPending) return;
        if (tilemapFixDelay-- > 0) return;                     // ~1/3 s after PLAYING so the load fully settles
        tilemapCheckPending = false;
        tk2dTileMap tm = null; try { tm = g.tilemap; } catch { }
        if (tm == null || tm.renderData == null) return;
        var mfs = tm.renderData.GetComponentsInChildren<MeshFilter>(false);
        int alive = 0; bool wiped = false;
        for (int i = 0; i < mfs.Length; i++)
        {
            var m = mfs[i] != null ? mfs[i].sharedMesh : null;
            if (m == null) continue;                           // destroyed mesh reads fake-null
            alive++;
            if (m.vertexCount == 0) { wiped = true; break; }   // alive but cleared
        }
        if (!wiped && mfs.Length > 0 && alive == 0) wiped = true;   // filters exist, every mesh destroyed
        if (!wiped) return;
        try { tm.Build(tk2dTileMap.BuildFlags.ForceBuild); }
        catch (Exception be) { Debug.Log("HKDS tilemap rebuild err " + be.Message); return; }
        // verify: did the rebuild actually restore vertices? (Build no-ops if data/spriteCollection are gone)
        int verts = 0;
        var mfs2 = tm.renderData != null ? tm.renderData.GetComponentsInChildren<MeshFilter>(false) : null;
        if (mfs2 != null) for (int i = 0; i < mfs2.Length; i++) { var m = mfs2[i] != null ? mfs2[i].sharedMesh : null; if (m != null) verts += m.vertexCount; }
        Debug.Log("HKDS tilemap chunks were wiped (dreamgate reload) -> ForceBuild, verts now " + verts);
    }

    // ==== Main-screen Focus-cluster lift ==================================================================
    // HK positions Spell Fireball/Focus/Quake/Scream each pane-open via their own "Check Active" PlayMakerFSM,
    // which writes Y from the FSM float vars "Up Y"/"Down Y" (hasNailArt branch). A transform nudge would be
    // overwritten every open - so lift the VARS once (base + Layout.compFocusDY): HK itself then places the whole
    // cluster lifted on every open, so the bottom spell no longer clips the nail arts below it.
    static readonly string[] FOCUS_SPELL_GOS = { "Spell Fireball", "Spell Focus", "Spell Quake", "Spell Scream" };
    static UnityEngine.Object mainFocusSrc;   // inventoryFSM identity the lift was applied to (re-apply if HK rebuilds it)
    static float[] mainFocusBase;             // captured original Up Y/Down Y per spell (4 x 2) - null until applied
    static float mainFocusApplied;            // the compFocusDY currently baked into the vars (hot-reload re-applies)

    // The Focus-cluster lift, god-aware: with the God Tuner owned, HK's SetPosIfPlayerdataBool shuffle slides the
    // soul gauge into the column directly ABOVE the spells, so the full compFocusDY lift clipped it - Godhome saves
    // use the smaller compFocusDYGod instead.
    static float EffectiveFocusDY()
    {
        try { var pd = PlayerData.instance; if (pd != null && pd.hasGodfinder) return Layout.compFocusDYGod; } catch { }
        return Layout.compFocusDY;
    }

    internal static void ApplyMainFocusLift()
    {
        var gm = GameManager.instance; var invFsm = gm != null ? gm.inventoryFSM : null;
        if (invFsm == null) return;
        if (!ReferenceEquals(mainFocusSrc, (UnityEngine.Object)invFsm)) { mainFocusSrc = invFsm; mainFocusBase = null; mainFocusApplied = 0f; }
        float wantDY = EffectiveFocusDY();
        if (mainFocusBase != null && mainFocusApplied == wantDY) return;   // steady state: cheap compares per frame (re-applies when cfg OR hasGodfinder changes)
        var inv = HKDualScreen.FindDeep(invFsm.transform, "Inv"); if (inv == null) return;
        var items = HKDualScreen.FindDeep(inv, "Inv_Items"); if (items == null) return;
        // collect ALL FOUR pairs first (all-or-nothing - no partial lifts if a var name ever differs)
        var ups = new HutongGames.PlayMaker.FsmFloat[4]; var dns = new HutongGames.PlayMaker.FsmFloat[4];
        for (int i = 0; i < 4; i++)
        {
            var t = HKDualScreen.FindDeep(items, FOCUS_SPELL_GOS[i]); if (t == null) return;
            foreach (var fsm in t.GetComponents<PlayMakerFSM>())
            {
                if (fsm == null || fsm.FsmName != "Check Active") continue;
                ups[i] = fsm.FsmVariables.FindFsmFloat("Up Y"); dns[i] = fsm.FsmVariables.FindFsmFloat("Down Y");
                break;
            }
            if (ups[i] == null || dns[i] == null) return;   // vars not found -> leave vanilla
        }
        bool fresh = mainFocusBase == null;
        if (fresh) { mainFocusBase = new float[8]; for (int i = 0; i < 4; i++) { mainFocusBase[i * 2] = ups[i].Value; mainFocusBase[i * 2 + 1] = dns[i].Value; } }
        for (int i = 0; i < 4; i++) { ups[i].Value = mainFocusBase[i * 2] + wantDY; dns[i].Value = mainFocusBase[i * 2 + 1] + wantDY; }
        mainFocusApplied = wantDY;
        Dbg($"HKDS mainFocusLift applied dy={wantDY:F2} (Check Active Up/Down Y vars, 4 spells)");
    }

    // ==== Main-screen mask-shard / vessel-fragment detail =================================================
    // Vanilla pushes INV_NAME/DESC_HEARTPIECE_NONE (and SOULORBS_NONE) when 0 shards/fragments are held - and
    // those strings are EMPTY in every language sheet (verified EN/ES), so the cursor shows no name/desc. The
    // bottom companion uses the *_0 keys ("Mask Shards / collect four..."), so make the main screen match: when
    // the UI Inventory FSM's convo vars hold a *_NONE key, rewrite them to *_0 - and if that counter is the
    // CURRENTLY displayed item (the pane even OPENS on Heart Pieces), re-push through the Update Text FSM
    // ("Convo Name"/"Convo Desc" + the UPDATE TEXT event: Idle -> State 1 -> Change Text redraws the TMPs).
    static PlayMakerFSM uiInvMain, updTextMain;
    static UnityEngine.Object uiInvMainSrc;
    internal static void FixEmptyCounterDetail()
    {
        var gm = GameManager.instance; var root = gm != null ? gm.inventoryFSM : null;
        if (root == null) return;
        if (!ReferenceEquals(uiInvMainSrc, (UnityEngine.Object)root) || uiInvMain == null)
        {
            uiInvMainSrc = root; uiInvMain = updTextMain = null;
            var inv = HKDualScreen.FindDeep(root.transform, "Inv"); if (inv == null) return;
            foreach (var f in inv.GetComponents<PlayMakerFSM>())
            {
                if (f == null) continue;
                if (f.FsmName == "UI Inventory") uiInvMain = f;
                else if (f.FsmName == "Update Text") updTextMain = f;
            }
        }
        if (uiInvMain == null) return;
        bool hpFixed = SwapNoneConvo("H Piece Title Convo", "INV_NAME_HEARTPIECE_NONE", "INV_NAME_HEARTPIECE_0")
                     | SwapNoneConvo("H Piece Desc Convo",  "INV_DESC_HEARTPIECE_NONE", "INV_DESC_HEARTPIECE_0");
        bool soFixed = SwapNoneConvo("Vessel Title Convo",  "INV_NAME_SOULORBS_NONE",   "INV_NAME_SOULORBS_0")
                     | SwapNoneConvo("Vessel Desc Convo",   "INV_DESC_SOULORBS_NONE",   "INV_DESC_SOULORBS_0");
        if (!hpFixed && !soFixed) return;   // vars already informative (or some shards held) - nothing displayed empty
        // If the fixed counter is what the cursor is showing RIGHT NOW (initial state IS Heart Pieces), redraw it.
        string st = uiInvMain.ActiveStateName;
        if (updTextMain != null && ((hpFixed && st == "Heart Pieces") || (soFixed && st == "Soul Orb")))
        {
            var cn = updTextMain.FsmVariables.FindFsmString("Convo Name"); var cd = updTextMain.FsmVariables.FindFsmString("Convo Desc");
            if (cn != null) cn.Value = hpFixed && st == "Heart Pieces" ? "INV_NAME_HEARTPIECE_0" : "INV_NAME_SOULORBS_0";
            if (cd != null) cd.Value = hpFixed && st == "Heart Pieces" ? "INV_DESC_HEARTPIECE_0" : "INV_DESC_SOULORBS_0";
            updTextMain.SendEvent("UPDATE TEXT");
        }
        Dbg($"HKDS counterDetail swapped NONE->0 (hp={hpFixed} vessel={soFixed} at '{st}')");
    }

    // Replace an exact *_NONE convo key with its *_0 twin on the UI Inventory FSM; true if it rewrote.
    static bool SwapNoneConvo(string varName, string noneKey, string zeroKey)
    {
        var v = uiInvMain.FsmVariables.FindFsmString(varName);
        if (v == null || v.Value != noneKey) return false;
        v.Value = zeroKey; return true;
    }
}
