#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.IO;
using UnityEngine;

namespace DualSouls.Voices
{
    /// <summary>
    /// Connects VoiceSaveData to Hollow Knight's save slots, SaveMarks hooks, and save states.
    /// </summary>
    public static class VoiceSaveDataHost
    {
        const string VoicesFolder = "voices";
        const string SavesFolder = "saves";

        static VoiceSaveData _store;
        static string _saveRoot;

        public static VoiceSaveData Store
        {
            get
            {
                if (_store == null)
                {
                    _saveRoot = Application.persistentDataPath;
                    string folder = Path.Combine(Path.Combine(_saveRoot, VoicesFolder), SavesFolder);
                    _store = new VoiceSaveData(folder);
                    _store.Problem = msg => Debug.LogWarning("[HK voices] " + msg);
                }
                return _store;
            }
        }

        public static void EnsureLoadedForCurrentSlot()
        {
            GameManager game = GameManager.UnsafeInstance;
            if (game == null || game.IsMenuScene() || game.profileID < 1) return;
            EnsureLoadedForSlot(game.profileID);
        }

        public static void EnsureLoadedForSlot(int slot)
        {
            if (slot < 1) return;
            VoiceSaveData store = Store;
            if (store.ActiveSlot == slot) return;
            string hash = VoiceSaveData.HashFile(SaveFilePath(slot));
            store.LoadForSlot(slot, hash);
        }

        public static void OnBeforeSaveWritten(int slot, string newHash, string previousHash)
        {
            if (slot < 1) return;
            VoiceSaveData store = Store;
            if (HollowKnightVoices.Active && store.ActiveSlot != slot)
                store.LoadForSlot(slot, previousHash);
            store.OnBeforeSaveWritten(slot, newHash, previousHash, HollowKnightVoices.Active);
        }

        public static void OnSlotCleared(int slot)
        {
            if (slot < 1) return;
            Store.ClearSlot(slot);
        }

        public static void OnSaveStateSaved(int profileSlot, int stateSlot)
        {
            if (profileSlot < 1) return;
            Store.SaveState(profileSlot, stateSlot, HollowKnightVoices.Active);
        }

        public static void OnSaveStateLoaded(int profileSlot, int stateSlot)
        {
            if (profileSlot < 1) return;
            string hash = VoiceSaveData.HashFile(SaveFilePath(profileSlot));
            Store.LoadState(profileSlot, stateSlot, hash);
        }

        /// <summary>Also with the voices off, or their file would outlive the state it belongs to.</summary>
        public static void OnSaveStateDeleted(int profileSlot, int stateSlot)
        {
            if (profileSlot < 1) return;
            Store.DeleteState(profileSlot, stateSlot);
        }

        static string SaveFilePath(int slot)
        {
            string root = _saveRoot ?? Application.persistentDataPath;
            return Path.Combine(root, "user" + slot + ".dat");
        }
    }
}
#endif
