// The conversation box on the lower display, as in Hollow Knight: it leaves the main screen and stands there
// alone on black, in place of the health row, the tabs and the page, which are back after the last line (#217).

#if UNITY_ANDROID && !UNITY_EDITOR
using System;
using System.Reflection;
using DualSouls.DualScreen;
using UnityEngine;

public partial class DualScreenV2
{
    const BindingFlags BoxInstance = BindingFlags.Instance | BindingFlags.NonPublic;
    static readonly FieldInfo BoxCurrent = typeof(DialogueBox).GetField("_instance", BindingFlags.Static | BindingFlags.NonPublic);
    static readonly FieldInfo BoxOpen = typeof(DialogueBox).GetField("isBoxOpen", BoxInstance);
    static readonly FieldInfo BoxRunning = typeof(DialogueBox).GetField("isDialogueRunning", BoxInstance);
    static readonly FieldInfo BoxText = typeof(DialogueBox).GetField("textMesh", BoxInstance);

    // The text may get this much larger than on the main screen, as long as its lines still fit.
    const float DialogueZoom = 1.28f;
    const float DialogueMargin = 1.03f;
    // The camera stands this far before the box, whose parts reach a few units towards it. The pages of the
    // lower display are on the same layer, one unit behind the box, and must stay behind the far plane.
    const float DialogueDistance = 20f;
    const float DialogueBehind = 0.5f;

    Camera _dialogueCamera;
    DialogueBox _dialogueBox;      // the box that is on the lower display's layer now
    bool _dialogueFailed;

    /// <summary>The box covers the lower display: no touch reaches the page beneath it.</summary>
    bool DialogueShown => _dialogueBox != null;

    // After the game's own coroutines, which open and close the box, and before anything is drawn.
    void LateUpdate()
    {
        if (_dialogueFailed) return;
        try
        {
            if (!CanShowDialogue()) { ReleaseDialogue(); return; }
            var box = BoxCurrent.GetValue(null) as DialogueBox;
            if (box != _dialogueBox) ReleaseDialogue();
            if (box == null) return;
            // It closes for a moment when the speaker changes; the conversation goes on until it says so.
            bool open = (bool)BoxOpen.GetValue(box);
            if (!open && !(DialogueShown && (bool)BoxRunning.GetValue(box))) { ReleaseDialogue(); return; }
            if (!DialogueShown) TakeDialogue(box);
            FrameDialogue();
        }
        catch (Exception e)
        {
            _dialogueFailed = true;
            Debug.LogError("[DualScreen] the dialogue stays on the main screen: " + e);
            ReleaseDialogue();
        }
    }

    bool CanShowDialogue()
    {
        if (BoxCurrent == null || BoxOpen == null || BoxRunning == null || BoxText == null)
            throw new MissingFieldException("DialogueBox");
        return _releaseState != null && _releaseState.CanRoute && _host != null && _host.IsActive &&
               _screen != null && _screen.Ready && _shell != null && !NativeGamePaused();
    }

    void TakeDialogue(DialogueBox box)
    {
        if (_dialogueCamera == null) BuildDialogueCamera();
        if (_input != null) { _input.Cancel(); DispatchGestures(); }
        _dialogueBox = box;
        MoveDialogue(box, DsHudRouting.SourceLayer, DsPresentation.CONTENT_LAYER);
        _dialogueCamera.enabled = true;
    }

    /// <summary>Gives the box back to the main screen. Safe at any time.</summary>
    void ReleaseDialogue()
    {
        if (_dialogueCamera != null) _dialogueCamera.enabled = false;
        var box = _dialogueBox;
        _dialogueBox = null;
        if (box != null) MoveDialogue(box, DsPresentation.CONTENT_LAYER, DsHudRouting.SourceLayer);
    }

    void DisposeDialogue()
    {
        ReleaseDialogue();
        if (_dialogueCamera == null) return;
        DirectDisplayPresentation.RemovePrivateCamera(_dialogueCamera);
        Destroy(_dialogueCamera.gameObject);
        _dialogueCamera = null;
    }

    static void MoveDialogue(DialogueBox box, int from, int to)
    {
        foreach (Transform part in box.GetComponentsInChildren<Transform>(true))
            if (part.gameObject.layer == from) part.gameObject.layer = to;
    }

    void BuildDialogueCamera()
    {
        var owner = new GameObject("DialogueCamera");
        owner.transform.SetParent(transform, false);
        _dialogueCamera = owner.AddComponent<Camera>();
        _dialogueCamera.enabled = false;
        _dialogueCamera.targetDisplay = DsPresentation.DISPLAY;
        _dialogueCamera.clearFlags = CameraClearFlags.SolidColor;
        _dialogueCamera.backgroundColor = Color.black;
        _dialogueCamera.cullingMask = 1 << DsPresentation.CONTENT_LAYER;
        _dialogueCamera.orthographic = true;
        _dialogueCamera.nearClipPlane = 0.1f;
        _dialogueCamera.farClipPlane = DialogueDistance + DialogueBehind;
        _dialogueCamera.allowHDR = false;
        _dialogueCamera.allowMSAA = false;
        _dialogueCamera.useOcclusionCulling = false;
        _dialogueCamera.depth = -30f;     // over the pages (-50) and what floats on them (-40)
        DirectDisplayPresentation.AddPrivateCamera(_dialogueCamera);
    }

    // The game puts the box near the top of the main screen; here it stands in the middle, wherever it is.
    void FrameDialogue()
    {
        var text = ((Component)BoxText.GetValue(_dialogueBox)).GetComponent<RectTransform>();
        Vector3 centre = _dialogueBox.transform.position;
        float half = text.rect.width * 0.5f * Mathf.Abs(text.lossyScale.x) * DialogueMargin;
        var cameras = GameCameras.SilentInstance;
        float size = cameras != null && cameras.hudCamera != null ? cameras.hudCamera.orthographicSize : 8.71f;
        Vector2 panel = DsPresentation.LayoutSize;
        _dialogueCamera.orthographicSize = Mathf.Max(size / DialogueZoom, half * panel.y / panel.x);
        _dialogueCamera.transform.position = new Vector3(centre.x, centre.y, centre.z - DialogueDistance);
    }
}
#endif
