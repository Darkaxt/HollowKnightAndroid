#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Collections.Generic;
using DualSouls.Mods;
using UnityEngine.EventSystems;

namespace DualSouls.Mods.HollowKnight
{
    /// <summary>The Bench Teleport picker route of the Hollow Knight native Mods menu.</summary>
    public sealed partial class HollowKnightNativeModsMenu
    {
        readonly List<string> _benchRows = new List<string>();
        long _benchOperationToken;
        int _benchGeneration;
        int _benchSelected;
        int _benchWindowStart;
        bool _benchOpen;

        internal static int BenchBindingGeneration
        {
            get {
                HollowKnightNativeModsMenu current = _current;
                if (current == null || !current._nativeOpen ||
                    current._openRoute != NativeMenuRoute.Mods || current._transitioning ||
                    !current.OpenTransitionStillAvailable(current._binding, current._generation))
                    throw new InvalidOperationException("The native Hollow Knight Mods menu is not ready for Bench Teleport.");
                return current._generation;
            }
        }

        internal static void OpenBenchTeleportRoute(long token, int generation)
        {
            HollowKnightNativeModsMenu current = _current;
            if (token <= 0 || current == null || BenchBindingGeneration != generation || current._benchOpen)
                throw new InvalidOperationException("The Hollow Knight Bench Teleport binding is unavailable.");
            current._benchOperationToken = token;
            current._benchGeneration = generation;
            current.OpenBenchRoute();
        }

        internal static bool BenchRouteIsCurrent(long token, int generation)
        {
            HollowKnightNativeModsMenu current = _current;
            return token > 0 && current != null && current._benchOpen &&
                current._benchOperationToken == token && current._benchGeneration == generation &&
                current._nativeOpen && current._openRoute == NativeMenuRoute.Mods &&
                !current._transitioning && current.OpenTransitionStillAvailable(current._binding, generation);
        }

        internal static void RetireBenchTeleportRoute(long token, int generation)
        {
            HollowKnightNativeModsMenu current = _current;
            if (current == null || token <= 0 || current._benchOperationToken != token ||
                current._benchGeneration != generation) return;
            current.RetireBenchRoute();
            if (current.BindingIsAlive() && current._nativeOpen) {
                current.Paint();
                current.SelectCurrentRowButton();
            }
        }

        void OpenBenchRoute()
        {
            _benchRows.Clear();
            _benchRows.AddRange(global::HkStageHooks.RecordedBenchScenes());
            _benchSelected = _benchWindowStart = 0;
            _benchOpen = true;
            PaintBench();
            if (_benchRows.Count > 0) FocusBenchRow();
            else {
                global::HkStageHooks.CancelBenchChoice(_benchOperationToken, _benchGeneration,
                    "No recorded benches are available.");
                _buttons[TweakMenuPresenterLayout.BackButtonIndex].Selectable.Select();
            }
        }

        void SubmitBench(HollowKnightNativeModsButton button)
        {
            ButtonRole role = (ButtonRole)button.Role;
            if (role == ButtonRole.Back) { CloseBenchRoute(); return; }
            if (role != ButtonRole.Row || button.DataIndex != _benchSelected ||
                _benchSelected < 0 || _benchSelected >= _benchRows.Count) return;
            long token = _benchOperationToken;
            int generation = _benchGeneration;
            try {
                bool succeeded = global::HkStageHooks.BenchWarp(
                    _benchRows[_benchSelected], token, generation);
                if (_benchOperationToken != token || _benchGeneration != generation) return;
                RetireBenchRoute();
                if (succeeded) BeginClose(_binding, showOptions: false);
                else { Paint(); SelectCurrentRowButton(); }
            }
            catch {
                if (_benchOperationToken != token || _benchGeneration != generation) return;
                RetireBenchRoute();
                Paint();
                SelectCurrentRowButton();
            }
        }

        void MoveBench(HollowKnightNativeModsButton button, MoveDirection direction)
        {
            if (direction != MoveDirection.Up && direction != MoveDirection.Down) return;
            ButtonRole role = (ButtonRole)button.Role;
            if (_benchRows.Count == 0) {
                _buttons[TweakMenuPresenterLayout.BackButtonIndex].Selectable.Select();
                return;
            }
            if (role == ButtonRole.Back) {
                if (direction == MoveDirection.Up) FocusBenchRow();
                return;
            }
            if (role != ButtonRole.Row) return;
            Select(button);
            int next = _benchSelected + (direction == MoveDirection.Down ? 1 : -1);
            if (next >= _benchRows.Count) {
                _buttons[TweakMenuPresenterLayout.BackButtonIndex].Selectable.Select();
                return;
            }
            if (next < 0) return;
            _benchSelected = next;
            if (_benchSelected < _benchWindowStart) _benchWindowStart = _benchSelected;
            else if (_benchSelected >= _benchWindowStart + VisibleRows)
                _benchWindowStart = _benchSelected - VisibleRows + 1;
            PaintBench();
            FocusBenchRow();
        }

        void FocusBenchRow()
        {
            int index = TweakMenuPresenterLayout.ButtonIndex(
                TweakMenuFocusTarget.Row(_benchSelected), _benchWindowStart, _benchRows.Count);
            if (index >= TweakMenuPresenterLayout.FirstRowButtonIndex &&
                index < TweakMenuPresenterLayout.ResetButtonIndex &&
                _buttons[index].Selectable.gameObject.activeInHierarchy)
                _buttons[index].Selectable.Select();
        }

        void CancelBenchRoute(string reason)
        {
            long token = _benchOperationToken;
            int generation = _benchGeneration;
            RetireBenchRoute();
            global::HkStageHooks.CancelBenchChoice(token, generation, reason);
        }

        void RetireBenchRoute()
        {
            _benchOperationToken = 0;
            _benchGeneration = 0;
            _benchOpen = false;
            _benchRows.Clear();
            _benchSelected = _benchWindowStart = 0;
        }

        void CloseBenchRoute()
        {
            CancelBenchRoute("Bench Teleport was canceled.");
            Paint();
            SelectCurrentRowButton();
        }

        void PaintBench()
        {
            if (_labels.Count != TweakMenuPresenterLayout.ButtonCount ||
                _valueLabels.Count != TweakMenuPresenterLayout.ButtonCount ||
                _title == null || _description == null) return;
            _buttonRoots[TweakMenuPresenterLayout.GroupButtonIndex].SetActive(false);
            _buttonRoots[TweakMenuPresenterLayout.ResetButtonIndex].SetActive(false);
            if (_voicesButtonRoot != null) _voicesButtonRoot.SetActive(false);
            _buttonRoots[TweakMenuPresenterLayout.BackButtonIndex].SetActive(true);
            for (int slot = 0; slot < VisibleRows; slot++) {
                int index = TweakMenuPresenterLayout.FirstRowButtonIndex + slot;
                int dataIndex = TweakMenuPresenterLayout.DataIndexForRowButton(index,
                    _benchWindowStart, _benchRows.Count);
                bool shown = dataIndex >= 0;
                if (_buttonRoots[index].activeSelf != shown) _buttonRoots[index].SetActive(shown);
                _buttons[index].DataIndex = shown ? dataIndex : -1;
                if (!shown) continue;
                _labels[index].Text = Friendly(_benchRows[dataIndex]);
                _valueLabels[index].Text = dataIndex == _benchSelected ? ">" : "";
            }
            _labels[TweakMenuPresenterLayout.BackButtonIndex].Text = "BACK";
            _title.Text = "BENCH TELEPORT";
            _description.Text = _benchRows.Count == 0
                ? "NO RECORDED BENCHES ARE AVAILABLE."
                : "TRAVEL TO " + Friendly(_benchRows[_benchSelected]) + ".";
        }
    }
}
#endif
