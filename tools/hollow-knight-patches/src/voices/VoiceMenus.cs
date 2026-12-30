using System;

namespace DualSouls.Voices
{
    /// <summary>Which menu surface requested a spoken item description.</summary>
    public enum VoiceMenuSource
    {
        Inventory,
        Charms,
        Journal,
        Shop,
        LowerInventory,
        LowerCharms,
        LowerJournal
    }

    public enum VoiceMenuActionKind
    {
        None,
        Play,
        Stop
    }

    public struct VoiceMenuAction
    {
        public VoiceMenuActionKind Kind;
        public string Recording;
        public VoiceEffect Effect;

        public static VoiceMenuAction None()
        {
            return new VoiceMenuAction { Kind = VoiceMenuActionKind.None };
        }

        public static VoiceMenuAction Stop()
        {
            return new VoiceMenuAction { Kind = VoiceMenuActionKind.Stop };
        }

        public static VoiceMenuAction Play(string recording, VoiceEffect effect)
        {
            return new VoiceMenuAction
            {
                Kind = VoiceMenuActionKind.Play,
                Recording = recording,
                Effect = effect
            };
        }
    }

    /// <summary>
    /// Engine-free state machine for spoken menu descriptions (V11, rows 35-40).
    ///
    /// Ports the rules of Hallownest Vocalized's UITextAudio and FSMEditUtils.PlayUIText
    /// (https://github.com/Hallownest-Vocalized/Hallownest-Vocalized, MIT) and extends them
    /// to Dual Souls' lower-screen Inventory, Charms and Journal pages:
    /// - 1.0 s wait after the game's shop or inventory opens, 0.3 s after subsequent selections.
    /// - Moving quickly through a list cancels the previous pending timer so only the rested item plays.
    /// - Dialogue (or any non-menu voice) always wins over a menu line and is never stopped by menus.
    /// - Both screens showing the same page speak once while that line is pending or playing.
    /// - Missing recordings stay silent and stop any previous menu line.
    /// </summary>
    public sealed class VoiceMenus
    {
        public const float OpenDelaySeconds = 1.0f;
        public const float SelectDelaySeconds = 0.3f;
        public const float JournalExtraDelaySeconds = 0.3f;

        bool _shopOpen;
        float _shopOpenUntil;
        bool _inventoryOpen;
        float _inventoryOpenUntil;
        bool _dialogueActive;
        string _playingRecording;

        bool _pending;
        string _pendingRecording;
        VoiceEffect _pendingEffect;
        bool _pendingIsShop;
        float _pendingFireAt;

        bool _journalNotesUnlocked;
        bool _journalLookupPending;
        float _journalLookupAt;

        public bool IsShopOpen { get { return _shopOpen; } }
        public bool IsInventoryOpen { get { return _inventoryOpen; } }
        public bool IsDialogueActive { get { return _dialogueActive; } }
        public bool HasPending { get { return _pending; } }
        public bool HasPendingJournalLookup { get { return _journalLookupPending; } }
        public bool JournalNotesUnlocked { get { return _journalNotesUnlocked; } }

        public static string BuildRecordingName(string convoKey)
        {
            if (string.IsNullOrEmpty(convoKey)) return null;
            string trimmed = convoKey.Trim();
            if (trimmed.Length == 0) return null;
            return trimmed + "_0";
        }

        /// <summary>
        /// Resolves the CHARM_DESC_* localization key for a charm's current state,
        /// matching the game's Charms/Update Text FSM and recordings file.
        /// </summary>
        public static string CharmDescriptionKey(
            int charmNum, bool broken, bool unbreakable, int royalCharmState, int grimmChildLevel)
        {
            if (charmNum <= 0) return null;
            switch (charmNum)
            {
                case 23:
                case 24:
                case 25:
                    if (broken) return "CHARM_DESC_" + charmNum + "_BROKEN";
                    if (unbreakable) return "CHARM_DESC_" + charmNum + "_G";
                    return "CHARM_DESC_" + charmNum;
                case 36:
                    if (royalCharmState == 1 || royalCharmState == 2) return "CHARM_DESC_36_A";
                    if (royalCharmState == 3) return "CHARM_DESC_36_B";
                    if (royalCharmState >= 4) return "CHARM_DESC_36_C";
                    return "CHARM_DESC_36";
                case 40:
                    if (grimmChildLevel == 5) return "CHARM_DESC_40_N";
                    if (grimmChildLevel == 4) return "CHARM_DESC_40_F";
                    return "CHARM_DESC_40";
                default:
                    return "CHARM_DESC_" + charmNum;
            }
        }

        public static string JournalDescriptionKey(string convoName, bool notesUnlocked)
        {
            if (string.IsNullOrEmpty(convoName)) return null;
            return (notesUnlocked ? "NOTE_" : "DESC_") + convoName;
        }

        /// <summary>
        /// Resolves the INV_DESC_* suffix for the Delicate Flower. The game's own page takes
        /// the _QG texts by PlayerData.extraFlowerAppear; xunFlowerGiven changes nothing there.
        /// </summary>
        public static string FlowerDescriptionSuffix(bool broken, bool extraFlower)
        {
            if (broken) return extraFlower ? "FLOWER_BROKEN_QG" : "FLOWER_BROKEN";
            return extraFlower ? "FLOWER_QG" : "FLOWER";
        }

        public static string FlowerDescriptionKey(bool broken, bool extraFlower)
        {
            return "INV_DESC_" + FlowerDescriptionSuffix(broken, extraFlower);
        }

        public void SetJournalNotesUnlocked(bool unlocked)
        {
            _journalNotesUnlocked = unlocked;
        }

        /// <summary>
        /// Starts the 0.3 s deferred lookup for a native Journal selection (row 37).
        /// Cancels any pending menu item so an older selection cannot fire while waiting.
        /// </summary>
        public VoiceMenuAction BeginJournalLookup(float now, bool inventoryEnabled, string currentLine)
        {
            CancelJournalLookup();
            if (!inventoryEnabled)
                return VoiceMenuAction.None();

            bool ourLine = IsOurLine(currentLine);
            if (!ourLine) _playingRecording = null;
            bool foreignLine = !string.IsNullOrEmpty(currentLine) && !ourLine;
            if (_dialogueActive || foreignLine)
                return VoiceMenuAction.None();

            CancelPending();
            _journalLookupPending = true;
            _journalLookupAt = now + JournalExtraDelaySeconds;
            return StopIfOurLine(currentLine);
        }

        public bool IsJournalLookupDue(float now)
        {
            return _journalLookupPending && now >= _journalLookupAt;
        }

        /// <summary>
        /// Submits the deferred Journal entry only if it is still the active selection.
        /// </summary>
        public VoiceMenuAction CompleteJournalLookup(
            string convoKey, VoiceEffect sceneEffect, float now,
            bool shopEnabled, bool inventoryEnabled, Func<string, bool> hasRecording, string currentLine)
        {
            if (!_journalLookupPending)
                return VoiceMenuAction.None();
            _journalLookupPending = false;
            return Request(VoiceMenuSource.Journal, convoKey, sceneEffect, now,
                shopEnabled, inventoryEnabled, hasRecording, currentLine);
        }

        public void OnShopOpened(float now = 0f)
        {
            _shopOpen = true;
            _shopOpenUntil = now + OpenDelaySeconds;
        }

        public VoiceMenuAction OnShopClosed(string currentLine)
        {
            _shopOpen = false;
            _shopOpenUntil = 0f;
            CancelPending();
            CancelJournalLookup();
            return StopIfOurLine(currentLine);
        }

        public void OnInventoryOpened(float now = 0f)
        {
            _inventoryOpen = true;
            _inventoryOpenUntil = now + OpenDelaySeconds;
        }

        public VoiceMenuAction OnInventoryClosed(string currentLine)
        {
            _inventoryOpen = false;
            _inventoryOpenUntil = 0f;
            CancelPending();
            CancelJournalLookup();
            return StopIfOurLine(currentLine);
        }

        public VoiceMenuAction OnLowerPageHidden(string currentLine)
        {
            CancelPending();
            CancelJournalLookup();
            // Do not interrupt a voice owned by the game's own open shop or inventory.
            if (_shopOpen || _inventoryOpen) return VoiceMenuAction.None();
            return StopIfOurLine(currentLine);
        }

        public void OnDialogueStarted()
        {
            _dialogueActive = true;
            CancelPending();
            CancelJournalLookup();
            _playingRecording = null;
        }

        public void OnDialogueHidden()
        {
            _dialogueActive = false;
        }

        public void OnSceneChanged()
        {
            _shopOpen = false;
            _shopOpenUntil = 0f;
            _inventoryOpen = false;
            _inventoryOpenUntil = 0f;
            _dialogueActive = false;
            _playingRecording = null;
            _journalNotesUnlocked = false;
            CancelPending();
            CancelJournalLookup();
        }

        /// <summary>
        /// Queues a menu item's description after the appropriate delay.
        /// Returns Stop if a previous menu voice owned by us should be cut immediately.
        /// </summary>
        public VoiceMenuAction Request(
            VoiceMenuSource source, string convoKey, VoiceEffect sceneEffect, float now,
            bool shopEnabled, bool inventoryEnabled, Func<string, bool> hasRecording, string currentLine)
        {
            // Any new selection invalidates a pending deferred Journal lookup.
            CancelJournalLookup();

            bool isShop = source == VoiceMenuSource.Shop;
            if (isShop ? !shopEnabled : !inventoryEnabled)
                return VoiceMenuAction.None();

            bool ourLine = IsOurLine(currentLine);
            if (!ourLine) _playingRecording = null;
            bool foreignLine = !string.IsNullOrEmpty(currentLine) && !ourLine;

            // Dialogue and other non-menu voices always win over menu lines.
            if (_dialogueActive || foreignLine)
                return VoiceMenuAction.None();

            string recording = BuildRecordingName(convoKey);
            if (recording != null && IsAlreadyPendingOrPlaying(recording, ourLine))
                return VoiceMenuAction.None();

            CancelPending();

            if (recording == null || (hasRecording != null && !hasRecording(recording)))
                return StopIfOurLine(currentLine);

            float fireAt = ComputeFireAt(source, now);
            VoiceEffect effect = isShop ? sceneEffect : VoiceEffect.Cliffs;

            _pending = true;
            _pendingRecording = recording;
            _pendingEffect = effect;
            _pendingIsShop = isShop;
            _pendingFireAt = fireAt;

            return StopIfOurLine(currentLine);
        }

        /// <summary>Fires a pending menu line once its rest delay has elapsed.</summary>
        public VoiceMenuAction Tick(float now, bool shopEnabled, bool inventoryEnabled, string currentLine)
        {
            if (!_pending || now < _pendingFireAt)
                return VoiceMenuAction.None();

            string recording = _pendingRecording;
            VoiceEffect effect = _pendingEffect;
            bool isShop = _pendingIsShop;
            CancelPending();

            bool ourLine = IsOurLine(currentLine);
            if (!ourLine) _playingRecording = null;
            bool foreignLine = !string.IsNullOrEmpty(currentLine) && !ourLine;

            if (isShop ? !shopEnabled : !inventoryEnabled)
                return VoiceMenuAction.None();
            if (_dialogueActive || foreignLine)
                return VoiceMenuAction.None();

            _playingRecording = recording;
            return VoiceMenuAction.Play(recording, effect);
        }

        float ComputeFireAt(VoiceMenuSource source, float now)
        {
            float fireAt = now + SelectDelaySeconds;
            if (source == VoiceMenuSource.Shop && _shopOpen && fireAt < _shopOpenUntil)
                fireAt = _shopOpenUntil;
            else if ((source == VoiceMenuSource.Inventory || source == VoiceMenuSource.Charms ||
                      source == VoiceMenuSource.Journal) &&
                     _inventoryOpen && fireAt < _inventoryOpenUntil)
                fireAt = _inventoryOpenUntil;
            return fireAt;
        }

        bool IsOurLine(string currentLine)
        {
            return _playingRecording != null && !string.IsNullOrEmpty(currentLine) &&
                string.Equals(_playingRecording, currentLine, StringComparison.OrdinalIgnoreCase);
        }

        bool IsAlreadyPendingOrPlaying(string recording, bool ourLine)
        {
            if (_pending && string.Equals(_pendingRecording, recording, StringComparison.OrdinalIgnoreCase))
                return true;
            if (ourLine && string.Equals(_playingRecording, recording, StringComparison.OrdinalIgnoreCase))
                return true;
            return false;
        }

        VoiceMenuAction StopIfOurLine(string currentLine)
        {
            bool ours = IsOurLine(currentLine);
            _playingRecording = null;
            return ours ? VoiceMenuAction.Stop() : VoiceMenuAction.None();
        }

        void CancelPending()
        {
            _pending = false;
            _pendingRecording = null;
        }

        void CancelJournalLookup()
        {
            _journalLookupPending = false;
            _journalLookupAt = -1f;
        }
    }
}
