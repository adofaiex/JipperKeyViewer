using System.Reflection;
using JipperKeyViewer.KeyViewer;
using UnityEngine;

internal static partial class Program
{
    private static void EditorMouseGestureRegressions()
    {
        Type viewer = typeof(KeyViewer);
        MethodInfo pointerEvent = Method(viewer, "EditorPointerEvent");
        var resolvePointerEvent = pointerEvent.CreateDelegate<Func<EventType, EventType, int, int, bool, EventType>>();

        Check(resolvePointerEvent(EventType.MouseDrag, EventType.MouseDrag, 1, 1, true) == EventType.MouseDrag,
            "captured right-button pan accepts its own drag");
        Check(resolvePointerEvent(EventType.MouseUp, EventType.MouseUp, 0, 1, true) == EventType.Ignore,
            "left release cannot terminate right-button pan");
        Check(resolvePointerEvent(EventType.Ignore, EventType.MouseUp, -1, 0, false) == EventType.MouseUp,
            "captured Ignore/MouseUp with an unknown button ends the released left gesture");
        Check(resolvePointerEvent(EventType.Ignore, EventType.MouseDrag, -1, 0, true) == EventType.MouseDrag,
            "captured Ignore/MouseDrag with an unknown button keeps the held left gesture moving");
        Check(resolvePointerEvent(EventType.Ignore, EventType.MouseUp, -1, 1, true) == EventType.Ignore,
            "captured Ignore release caused by another button keeps the owner gesture");
        Check(resolvePointerEvent(EventType.Ignore, EventType.MouseDrag, -1, 0, false) == EventType.Ignore,
            "captured gesture ignores unrelated mouse buttons");

        MethodInfo dragDelta = Method(viewer, "EditorDragDelta");
        var resolveDragDelta = dragDelta.CreateDelegate<Func<Vector2, Vector2, float, Vector2>>();
        Check(resolveDragDelta(new Vector2(100f, 200f), new Vector2(104f, 203f), 0.5f)
                == new Vector2(8f, 6f),
            "node movement includes pointer travel accumulated before the drag threshold");
        Check(resolveDragDelta(new Vector2(0f, 0f), new Vector2(5f, 0f), 0f)
                == new Vector2(100f, 0f),
            "node movement delta remains finite at the minimum supported zoom");

        MethodInfo handleSizeMethod = Method(viewer, "EditorResizeHandleSize");
        var handleSize = handleSizeMethod.CreateDelegate<Func<Vector2, float>>();
        float smallHandle = handleSize(new Vector2(15.36f, 15.36f));
        float largeHandle = handleSize(new Vector2(44f, 44f));
        MethodInfo handleHitMethod = Method(viewer, "EditorResizeHandleHit");
        var handleHit = handleHitMethod.CreateDelegate<Func<Vector2, Vector2, float, bool>>();
        Vector2 smallCenter = new Vector2(7.68f, 7.68f);
        Vector2[] smallHandleCenters =
        {
            new Vector2(0f, 0f), new Vector2(7.68f, 0f), new Vector2(15.36f, 0f),
            new Vector2(0f, 7.68f), new Vector2(15.36f, 7.68f),
            new Vector2(0f, 15.36f), new Vector2(7.68f, 15.36f), new Vector2(15.36f, 15.36f),
        };
        Check(Mathf.Approximately(smallHandle, 15.36f * 0.3f)
                && smallHandleCenters.All(center => !handleHit(smallCenter, center, smallHandle)),
            "a 15.36px selection leaves its center available for node dragging");
        Check(handleHit(new Vector2(15.36f, 15.36f), new Vector2(15.36f, 15.36f), smallHandle),
            "a small selection still has a hittable corner resize handle");
        Check(largeHandle == 7f
                && handleHit(new Vector2(0f, 0f), new Vector2(7f, 7f), largeHandle)
                && !handleHit(new Vector2(0f, 0f), new Vector2(7.01f, 7f), largeHandle),
            "larger selections retain the existing seven-pixel handle hit radius");

        MethodInfo gripMethod = Method(viewer, "EditorWindowResizeGrip");
        var grip = gripMethod.CreateDelegate<Func<Vector2, Rect>>();
        Rect localGrip = grip(new Vector2(800f, 600f));
        Check(localGrip.x == 780f && localGrip.y == 580f && localGrip.Contains(new Vector2(790f, 590f)),
            "window resize grip is expressed in callback-local coordinates");

        MethodInfo resizeMethod = Method(viewer, "EditorWindowResizeSize");
        var resize = resizeMethod.CreateDelegate<Func<Vector2, Vector2, Vector2, Vector2>>();
        Check(resize(new Vector2(800f, 600f), new Vector2(40f, 25f), new Vector2(1200f, 900f))
                == new Vector2(840f, 625f),
            "window resizing applies pointer displacement to the press-time size");
        Check(resize(new Vector2(800f, 600f), new Vector2(-1000f, -1000f), new Vector2(1200f, 900f))
                == new Vector2(720f, 520f),
            "window resizing respects its minimum dimensions");

        MethodInfo endsGestureMethod = viewer.GetMethod("EditorKeyEndsPointerGesture", Hidden,
            binder: null, types: new[] { typeof(KeyCode) }, modifiers: null)!;
        var endsGesture = endsGestureMethod.CreateDelegate<Func<KeyCode, bool>>();
        Check(!endsGesture(KeyCode.LeftShift),
            "modifier keys keep an active canvas gesture alive");
        Check(endsGesture(KeyCode.A),
            "selection shortcuts finish an active gesture before changing its selection");

        // The pure history guard pins the existing one-snapshot-per-gesture behavior after pointer
        // capture ends a move through MouseUp, focus loss, or pause.
        var historyGate = Method(viewer, "HistoryPushSuppressedForGesture")
            .CreateDelegate<Func<bool, bool, bool>>();
        Check(historyGate(true, false) && historyGate(false, true) && !historyGate(false, false),
            "drag and resize gestures retain the existing history push guard");
    }
}
