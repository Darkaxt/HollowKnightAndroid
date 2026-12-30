#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using HutongGames.PlayMaker;
using UnityEngine;

namespace DualSouls.Voices
{
    using SceneManager = UnityEngine.SceneManagement.SceneManager;

    /// <summary>
    /// Thin Unity host for V11 (rows 35-40): patches the game's menu FSMs directly
    /// (persistent Inventory via GameManager.inventoryFSM, Shop via ShopMenuStock)
    /// once initialized, and receives touch selection events from Dual Souls'
    /// lower-screen Inventory, Charms and Journal pages.
    ///
    /// Ports Hallownest Vocalized's UITextAudio (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT).
    /// </summary>
    public sealed class VoiceMenusHost : MonoBehaviour
    {
        sealed class DelegateAction : FsmStateAction
        {
            readonly Action _run;
            public DelegateAction(Action run) { _run = run; }
            public override void OnEnter()
            {
                try { if (_run != null) _run(); }
                catch (Exception e) { Debug.LogError("[HK voices] menu action: " + e); }
                Finish();
            }
        }

        const float LateShopRetrySeconds = 1.0f;

        static VoiceMenusHost _current;

        readonly VoiceMenus _menus = new VoiceMenus();
        readonly HashSet<int> _patchedFsms = new HashSet<int>();
        readonly HashSet<int> _seenShopStocks = new HashSet<int>();
        readonly List<PlayMakerFSM> _pendingInventoryPanes = new List<PlayMakerFSM>();
        readonly List<PlayMakerFSM> _pendingShopFsms = new List<PlayMakerFSM>();
        readonly List<string> _skipped = new List<string>();

        bool _invControlPatched;
        bool _invPanesCollected;

        int _lastDialoguePages;
        float _lateShopCheckAt = -1f;
        int _patchedCount;

        // Native Journal FSM whose deferred 0.3 s lookup is tracked by _menus.
        PlayMakerFSM _journalFsm;

        public static bool MenuOpen
        {
            get { return _current != null && (_current._menus.IsShopOpen || _current._menus.IsInventoryOpen); }
        }

        public static void EnsureAttached(GameObject host)
        {
            if (host == null || _current != null) return;
            _current = host.GetComponent<VoiceMenusHost>();
            if (_current == null) _current = host.AddComponent<VoiceMenusHost>();
        }

        public static void Detach()
        {
            if (_current == null) return;
            Destroy(_current);
            _current = null;
        }

        public static void OnSceneLoaded(string sceneName)
        {
            if (_current == null) return;
            _current.ResetForScene();
        }

        public static void OnDialogueHidden()
        {
            if (_current != null) _current._menus.OnDialogueHidden();
        }

        public static void OnLowerItemSelected(VoiceMenuSource source, string convoKey)
        {
            if (_current == null || !HollowKnightVoices.Active) return;
            _current.RequestMenu(source, convoKey);
        }

        public static void OnLowerPageHidden()
        {
            if (_current == null || !HollowKnightVoices.Active) return;
            _current.Execute(_current._menus.OnLowerPageHidden(HollowKnightVoices.CurrentLine));
        }

        public static string ReportSummary
        {
            get
            {
                if (_current == null) return "off";
                string skipped = _current._skipped.Count > 0 ? string.Join(",", _current._skipped.ToArray()) : "none";
                return "patched=" + _current._patchedCount + ",skipped=" + skipped;
            }
        }

        void Awake()
        {
            _lastDialoguePages = HollowKnightVoiceHooks.Pages;
            ResetForScene();
        }

        void OnDestroy()
        {
            if (ReferenceEquals(_current, this)) _current = null;
        }

        void ResetForScene()
        {
            _menus.OnSceneChanged();
            _journalFsm = null;
            _seenShopStocks.Clear();
            _pendingShopFsms.Clear();
            TryPatchInventory();
            bool shopFound = CollectShopCandidates();
            TryPatchPendingShopFsms(false);
            _lateShopCheckAt = shopFound ? -1f : Time.unscaledTime + LateShopRetrySeconds;
        }

        void Update()
        {
            if (!HollowKnightVoices.Active) return;

            if (HollowKnightVoiceHooks.Pages != _lastDialoguePages)
            {
                _lastDialoguePages = HollowKnightVoiceHooks.Pages;
                _journalFsm = null;
                _menus.OnDialogueStarted();
            }

            float now = Time.unscaledTime;

            if (!_invControlPatched)
                TryPatchInventory();

            if (_menus.IsInventoryOpen && _pendingInventoryPanes.Count > 0)
                TryPatchPendingInventoryPanes(true);

            if (_menus.IsShopOpen && _pendingShopFsms.Count > 0)
                TryPatchPendingShopFsms(true);

            if (_lateShopCheckAt >= 0f && now >= _lateShopCheckAt)
            {
                _lateShopCheckAt = -1f;
                CollectShopCandidates();
                TryPatchPendingShopFsms(_menus.IsShopOpen);
            }

            if (_menus.IsJournalLookupDue(now))
            {
                PlayMakerFSM fsm = _journalFsm;
                _journalFsm = null;
                if (fsm != null)
                {
                    string varName = _menus.JournalNotesUnlocked ? "Item Notes Convo" : "Item Desc Convo";
                    string scene = SceneManager.GetActiveScene().name;
                    VoiceEffect sceneEffect = VoiceRooms.ForScene(scene);
                    Execute(_menus.CompleteJournalLookup(
                        ReadFsmString(fsm, varName), sceneEffect, now,
                        ShopEnabled(), InventoryEnabled(), HollowKnightVoices.Has, HollowKnightVoices.CurrentLine));
                }
            }

            Execute(_menus.Tick(now, ShopEnabled(), InventoryEnabled(), HollowKnightVoices.CurrentLine));
        }

        void RequestMenu(VoiceMenuSource source, string convoKey)
        {
            string scene = SceneManager.GetActiveScene().name;
            VoiceEffect sceneEffect = VoiceRooms.ForScene(scene);
            VoiceMenuAction action = _menus.Request(
                source, convoKey, sceneEffect, Time.unscaledTime,
                ShopEnabled(), InventoryEnabled(), HollowKnightVoices.Has, HollowKnightVoices.CurrentLine);
            Execute(action);
        }

        void Execute(VoiceMenuAction action)
        {
            if (action.Kind == VoiceMenuActionKind.Play)
                HollowKnightVoices.Play(action.Recording, action.Effect, 0f);
            else if (action.Kind == VoiceMenuActionKind.Stop)
                HollowKnightVoices.Stop();
        }

        static bool ShopEnabled()
        {
            VoiceSettings s = HollowKnightVoices.Settings;
            return s == null || s.Shop;
        }

        static bool InventoryEnabled()
        {
            VoiceSettings s = HollowKnightVoices.Settings;
            return s == null || s.Inventory;
        }

        // Fsm.Init calls InitData -> FsmState.LoadActions, which overwrites state.Actions.
        // Only patch an FSM once Fsm.Initialized is true.
        static bool IsInitialized(PlayMakerFSM fsm)
        {
            return fsm != null && fsm.Fsm != null && fsm.Fsm.Initialized;
        }

        void TryPatchInventory()
        {
            GameManager gm = GameManager.instance;
            PlayMakerFSM inv = gm != null ? gm.inventoryFSM : null;
            if (!IsInitialized(inv)) return;

            int id = inv.GetInstanceID();
            if (!_patchedFsms.Contains(id))
            {
                PatchOpenClose(inv, id, "Open", "Close",
                    () =>
                    {
                        _menus.OnInventoryOpened(Time.unscaledTime);
                        TryPatchPendingInventoryPanes(true);
                    },
                    () =>
                    {
                        _journalFsm = null;
                        Execute(_menus.OnInventoryClosed(HollowKnightVoices.CurrentLine));
                    });
                _invControlPatched = true;
            }

            if (!_invPanesCollected)
            {
                _invPanesCollected = true;
                PlayMakerFSM[] fsms = inv.GetComponentsInChildren<PlayMakerFSM>(true);
                if (fsms != null)
                {
                    for (int i = 0; i < fsms.Length; i++)
                    {
                        PlayMakerFSM fsm = fsms[i];
                        if (fsm == null || _patchedFsms.Contains(fsm.GetInstanceID())) continue;
                        string obj = fsm.gameObject.name;
                        string name = fsm.FsmName;
                        if ((obj == "Inv" && name == "Update Text") ||
                            (obj == "Charms" && name == "Update Text") ||
                            (obj == "Enemy List" && name == "Item List Control"))
                        {
                            _pendingInventoryPanes.Add(fsm);
                        }
                    }
                }
            }
            TryPatchPendingInventoryPanes(false);
        }

        void TryPatchPendingInventoryPanes(bool menuOpen)
        {
            for (int i = _pendingInventoryPanes.Count - 1; i >= 0; i--)
            {
                PlayMakerFSM fsm = _pendingInventoryPanes[i];
                if (fsm == null) { _pendingInventoryPanes.RemoveAt(i); continue; }
                int id = fsm.GetInstanceID();
                if (_patchedFsms.Contains(id)) { _pendingInventoryPanes.RemoveAt(i); continue; }
                if (!IsInitialized(fsm)) continue;

                string obj = fsm.gameObject.name;
                string name = fsm.FsmName;
                if (obj == "Inv" && name == "Update Text")
                {
                    PatchSingleState(fsm, id, "Change Text", () => RequestMenu(VoiceMenuSource.Inventory, ReadFsmString(fsm, "Convo Desc")));
                    if (menuOpen && fsm.gameObject.activeInHierarchy)
                    {
                        string lateKey = ReadFsmString(fsm, "Convo Desc");
                        if (!string.IsNullOrEmpty(lateKey)) RequestMenu(VoiceMenuSource.Inventory, lateKey);
                    }
                }
                else if (obj == "Charms" && name == "Update Text")
                {
                    PatchSingleState(fsm, id, "Change Text", () => RequestMenu(VoiceMenuSource.Charms, ReadFsmString(fsm, "Convo Desc")));
                    if (menuOpen && fsm.gameObject.activeInHierarchy)
                    {
                        string lateKey = ReadFsmString(fsm, "Convo Desc");
                        if (!string.IsNullOrEmpty(lateKey)) RequestMenu(VoiceMenuSource.Charms, lateKey);
                    }
                }
                else if (obj == "Enemy List" && name == "Item List Control")
                {
                    PatchJournal(fsm, id);
                    if (menuOpen && fsm.gameObject.activeInHierarchy)
                    {
                        string varName = _menus.JournalNotesUnlocked ? "Item Notes Convo" : "Item Desc Convo";
                        string lateKey = ReadFsmString(fsm, varName);
                        if (!string.IsNullOrEmpty(lateKey)) RequestMenu(VoiceMenuSource.Journal, lateKey);
                    }
                }
                _pendingInventoryPanes.RemoveAt(i);
            }
        }

        bool CollectShopCandidates()
        {
            ShopMenuStock[] stocks = Resources.FindObjectsOfTypeAll<ShopMenuStock>();
            if (stocks == null || stocks.Length == 0) return false;
            bool foundAny = false;
            for (int s = 0; s < stocks.Length; s++)
            {
                ShopMenuStock stock = stocks[s];
                if (stock == null || stock.gameObject == null) continue;
                var scene = stock.gameObject.scene;
                if (!scene.IsValid() || !scene.isLoaded) continue;
                foundAny = true;
                int stockId = stock.GetInstanceID();
                if (!_seenShopStocks.Add(stockId)) continue;

                PlayMakerFSM[] fsms = stock.GetComponentsInChildren<PlayMakerFSM>(true);
                if (fsms == null) continue;
                for (int i = 0; i < fsms.Length; i++)
                {
                    PlayMakerFSM fsm = fsms[i];
                    if (fsm == null || _patchedFsms.Contains(fsm.GetInstanceID())) continue;
                    string obj = fsm.gameObject.name;
                    string name = fsm.FsmName;
                    if ((obj == "Shop Menu" && name == "shop_control") ||
                        (obj == "Item List" && name == "Item List Control"))
                    {
                        _pendingShopFsms.Add(fsm);
                    }
                }
            }
            return foundAny;
        }

        void TryPatchPendingShopFsms(bool shopOpen)
        {
            for (int i = _pendingShopFsms.Count - 1; i >= 0; i--)
            {
                PlayMakerFSM fsm = _pendingShopFsms[i];
                if (fsm == null) { _pendingShopFsms.RemoveAt(i); continue; }
                int id = fsm.GetInstanceID();
                if (_patchedFsms.Contains(id)) { _pendingShopFsms.RemoveAt(i); continue; }
                if (!IsInitialized(fsm)) continue;

                string obj = fsm.gameObject.name;
                string name = fsm.FsmName;
                if (obj == "Shop Menu" && name == "shop_control")
                {
                    PatchOpenClose(fsm, id, "Open Window", "Down",
                        () =>
                        {
                            _menus.OnShopOpened(Time.unscaledTime);
                            TryPatchPendingShopFsms(true);
                        },
                        () => Execute(_menus.OnShopClosed(HollowKnightVoices.CurrentLine)));
                }
                else if (obj == "Item List" && name == "Item List Control")
                {
                    PatchShopList(fsm, id);
                    if (shopOpen && fsm.gameObject.activeInHierarchy)
                    {
                        string lateKey = ReadFsmString(fsm, "Item Desc Convo");
                        if (!string.IsNullOrEmpty(lateKey)) RequestMenu(VoiceMenuSource.Shop, lateKey);
                    }
                }
                _pendingShopFsms.RemoveAt(i);
            }
        }

        void PatchSingleState(PlayMakerFSM fsm, int id, string stateName, Action run)
        {
            FsmState state = FindState(fsm, stateName);
            if (state == null) { RecordSkipped(fsm, stateName); _patchedFsms.Add(id); return; }
            AppendAction(state, new DelegateAction(run));
            _patchedFsms.Add(id);
            _patchedCount++;
        }

        void PatchJournal(PlayMakerFSM fsm, int id)
        {
            FsmState kills = FindState(fsm, "Display Kills");
            FsmState notes = FindState(fsm, "Get Notes");
            FsmState details = FindState(fsm, "Get Details");
            if (kills == null || notes == null || details == null)
            {
                RecordSkipped(fsm, "Display Kills/Get Notes/Get Details");
                _patchedFsms.Add(id);
                return;
            }
            AppendAction(kills, new DelegateAction(() => _menus.SetJournalNotesUnlocked(false)));
            AppendAction(notes, new DelegateAction(() => _menus.SetJournalNotesUnlocked(true)));
            AppendAction(details, new DelegateAction(() =>
            {
                _journalFsm = fsm;
                Execute(_menus.BeginJournalLookup(Time.unscaledTime, InventoryEnabled(), HollowKnightVoices.CurrentLine));
            }));
            _patchedFsms.Add(id);
            _patchedCount++;
        }

        void PatchShopList(PlayMakerFSM fsm, int id)
        {
            FsmState init = FindState(fsm, "Get Details Init");
            FsmState details = FindState(fsm, "Get Details");
            if (init == null || details == null)
            {
                RecordSkipped(fsm, "Get Details Init/Get Details");
                _patchedFsms.Add(id);
                return;
            }
            AppendAction(init, new DelegateAction(() => RequestMenu(VoiceMenuSource.Shop, ReadFsmString(fsm, "Item Desc Convo"))));
            AppendAction(details, new DelegateAction(() => RequestMenu(VoiceMenuSource.Shop, ReadFsmString(fsm, "Item Desc Convo"))));
            _patchedFsms.Add(id);
            _patchedCount++;
        }

        void PatchOpenClose(PlayMakerFSM fsm, int id, string openState, string closeState, Action onOpen, Action onClose)
        {
            FsmState open = FindState(fsm, openState);
            FsmState close = FindState(fsm, closeState);
            if (open == null || close == null)
            {
                RecordSkipped(fsm, openState + "/" + closeState);
                _patchedFsms.Add(id);
                return;
            }
            AppendAction(open, new DelegateAction(onOpen));
            AppendAction(close, new DelegateAction(onClose));
            _patchedFsms.Add(id);
            _patchedCount++;
        }

        void RecordSkipped(PlayMakerFSM fsm, string missing)
        {
            string entry = fsm.gameObject.name + "/" + fsm.FsmName + ":missing-" + missing;
            if (!_skipped.Contains(entry)) _skipped.Add(entry);
        }

        static string ReadFsmString(PlayMakerFSM fsm, string variableName)
        {
            if (fsm == null || fsm.FsmVariables == null) return null;
            FsmString v = fsm.FsmVariables.GetFsmString(variableName);
            return v != null ? v.Value : null;
        }

        static FsmState FindState(PlayMakerFSM fsm, string name)
        {
            FsmState[] states = fsm.FsmStates;
            if (states == null) return null;
            for (int i = 0; i < states.Length; i++)
                if (states[i] != null && string.Equals(states[i].Name, name, StringComparison.Ordinal))
                    return states[i];
            return null;
        }

        static void AppendAction(FsmState state, FsmStateAction action)
        {
            action.Init(state);
            FsmStateAction[] old = state.Actions ?? new FsmStateAction[0];
            var next = new FsmStateAction[old.Length + 1];
            Array.Copy(old, 0, next, 0, old.Length);
            next[old.Length] = action;
            state.Actions = next;
        }
    }
}
#endif
