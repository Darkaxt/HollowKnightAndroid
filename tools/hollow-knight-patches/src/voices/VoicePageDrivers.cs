#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace DualSouls.Voices
{
    /// <summary>What the pad and touch do on the page's own buttons: the entry in the Audio menu, the volume bar, Back.</summary>
    sealed class VoicePageEntryDriver : MonoBehaviour,
        ISubmitHandler, IPointerClickHandler, ICancelHandler
    {
        internal VoicePage Owner;
        internal MenuButton Selectable;
        internal Action OnOpen;
        internal GameObject CancelTarget;
        internal int Generation;

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(Generation) || OnOpen == null) return;
            OnOpen();
        }

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            ((ISubmitHandler)this).OnSubmit(eventData);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(Generation) || CancelTarget == null) return;
            Selectable.ForceDeselect();
            ExecuteEvents.Execute(CancelTarget, eventData, ExecuteEvents.cancelHandler);
        }
    }

    sealed class VoicePageRowDriver : MonoBehaviour,
        ISelectHandler, IDeselectHandler, ICancelHandler
    {
        static readonly int ShowId = Animator.StringToHash("show");
        static readonly int HideId = Animator.StringToHash("hide");

        internal VoicePage Owner;
        internal Selectable Selectable;
        internal Animator LeftCursor;
        internal Animator RightCursor;
        internal int Generation;

        void ISelectHandler.OnSelect(BaseEventData eventData)
        {
            TriggerCursor(LeftCursor, show: true);
            TriggerCursor(RightCursor, show: true);
            if (Owner != null) Owner.ShowVolumeHelp();
        }

        void IDeselectHandler.OnDeselect(BaseEventData eventData)
        {
            TriggerCursor(LeftCursor, show: false);
            TriggerCursor(RightCursor, show: false);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Owner == null || !Owner.DriverIsCurrent(Generation)) return;
            TriggerCursor(LeftCursor, show: false);
            TriggerCursor(RightCursor, show: false);
            MenuSelectable ms = Selectable as MenuSelectable;
            if (ms != null) ms.ForceDeselect();
            else if (EventSystem.current != null) EventSystem.current.SetSelectedGameObject(null);
            Owner.Close();
            eventData.Use();
        }

        internal static void TriggerCursor(Animator cursor, bool show)
        {
            if (cursor == null) return;
            cursor.ResetTrigger(show ? HideId : ShowId);
            cursor.SetTrigger(show ? ShowId : HideId);
        }
    }

    sealed class VoicePageBackDriver : MonoBehaviour,
        ISelectHandler, ISubmitHandler, IPointerClickHandler, ICancelHandler
    {
        internal VoicePage Owner;
        internal MenuButton Selectable;
        internal int Generation;

        void ISelectHandler.OnSelect(BaseEventData eventData)
        {
            if (Owner != null) Owner.ShowHelp(null);
        }

        void ISubmitHandler.OnSubmit(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(Generation)) return;
            Selectable.ForceDeselect();
            Owner.Close();
        }

        void IPointerClickHandler.OnPointerClick(PointerEventData eventData)
        {
            ((ISubmitHandler)this).OnSubmit(eventData);
        }

        void ICancelHandler.OnCancel(BaseEventData eventData)
        {
            if (Selectable == null || !Selectable.interactable || Owner == null ||
                !Owner.DriverIsCurrent(Generation)) return;
            Selectable.ForceDeselect();
            Owner.Close();
            eventData.Use();
        }
    }
}
#endif
