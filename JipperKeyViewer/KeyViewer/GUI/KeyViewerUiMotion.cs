using System.Collections.Generic;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer
{
    internal static partial class KeyViewerUiTheme
    {
        internal const float InputRevealThreshold = 0.82f;

        // Only visual feedback is interpolated. IMGUI always sees the full hit rect and
        // owns capture, focus and click cancellation, including while a button is pressed.
        private struct Motion
        {
            internal float Hover, Press, Selection;

            internal float Hot => Mathf.SmoothStep(0f, 1f, Hover);
            internal float Down => Mathf.SmoothStep(0f, 1f, Press);
            internal float On => Mathf.SmoothStep(0f, 1f, Selection);
        }

        // Use stable identities for list rows across reflow.
        private const int Navigation = -1, HorizontalTabs = -2, LayerList = -3, ResizeGrip = -4;
        private const int SwitchItem = -2, SliderItem = -3, DisclosureItem = -4;
        private static Dictionary<(int control, int item), Motion> feedback = new();
        private static Dictionary<(int control, int item), Motion> previousFeedback = new();
        private static int feedbackFrame = -1;
        private static int pressedButton, clickedButton;
        private static string hoveredTip, visibleTip;
        private static float tipTime, tipOpacity;
        private static Vector2 tipAnchor;

        private struct FoldoutState
        {
            internal int Frame;
            internal float Progress, Height;
        }

        private static Dictionary<(string name, int index), FoldoutState> foldouts = new();
        private static Dictionary<(string name, int index), FoldoutState> previousFoldouts = new();
        private static int foldoutFrame = -1;

        // The first repaint measures the contents at their natural width. During a transition,
        // clip that layout to an animated height. At rest the parent owns all wheel input.
        internal readonly struct FoldoutBody : System.IDisposable
        {
            private readonly (string name, int index) key;
            private readonly bool clipping, enabled;
            private readonly Color color;
            internal readonly bool Visible;

            internal FoldoutBody(string name, bool open, int index = 0)
            {
                key = (name, index);
                color = GUI.color;
                enabled = GUI.enabled;
                int frame = Time.frameCount;
                if (foldoutFrame != frame && Event.current.type == EventType.Layout)
                {
                    (previousFoldouts, foldouts) = (foldouts, previousFoldouts);
                    foldouts.Clear();
                    foldoutFrame = frame;
                }
                // A layout fixes the group count and height for the rest of that frame.
                if (!foldouts.TryGetValue(key, out FoldoutState state))
                {
                    if (previousFoldouts.TryGetValue(key, out state) && state.Frame == frame - 1)
                        state.Progress = AdvanceMotion(state.Progress, open, Time.unscaledDeltaTime, 0.15f);
                    else
                        state = new FoldoutState { Progress = open ? 1f : 0f };
                    state.Frame = frame;
                    foldouts[key] = state;
                }
                Visible = state.Progress > 0f;
                clipping = Visible && state.Progress < 1f;
                if (!Visible) return;
                if (clipping)
                {
                    float reveal = Mathf.SmoothStep(0f, 1f, state.Progress);
                    GUI.enabled = enabled && open && reveal > InputRevealThreshold;
                    GUI.color *= new Color(1f, 1f, 1f, reveal);
                    float height = Mathf.Max(1f, state.Height * reveal);
                    GUILayout.BeginScrollView(Vector2.zero, false, false, GUIStyle.none, GUIStyle.none,
                        GUILayout.Height(height), GUILayout.ExpandWidth(true));
                }
                GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            }

            public void Dispose()
            {
                if (!Visible) return;
                GUILayout.EndVertical();
                if (Event.current.type == EventType.Repaint && foldouts.TryGetValue(key, out FoldoutState state))
                {
                    state.Height = GUILayoutUtility.GetLastRect().height;
                    foldouts[key] = state;
                }
                if (!clipping) return;
                GUILayout.EndScrollView();
                GUI.color = color;
                GUI.enabled = enabled;
            }
        }

        internal static float AdvanceMotion(float value, bool active, float elapsed, float duration)
            => Mathf.MoveTowards(value, active ? 1f : 0f, Mathf.Clamp(elapsed, 0f, 0.05f) / duration);

        // Sampling on Repaint keeps Layout and input events from accelerating the animation.
        // Lists and segmented controls share a control ID and use a stable item index.
        private static Motion Sample(int id, bool hovered, bool pressed = false, bool selected = false, int item = -1)
        {
            var key = (id, item);
            BeginFeedbackFrame(Time.frameCount);
            if (feedback.TryGetValue(key, out Motion motion)) return motion;
            if (!previousFeedback.TryGetValue(key, out motion))
                motion.Selection = selected && id != LayerList ? 1f : 0f;
            float dt = Time.unscaledDeltaTime;
            motion.Hover = AdvanceMotion(motion.Hover, hovered, dt, 0.12f);
            motion.Press = AdvanceMotion(motion.Press, pressed, dt, pressed ? 0.065f : 0.14f);
            motion.Selection = AdvanceMotion(motion.Selection, selected, dt, 0.15f);
            if (id != 0 && id == clickedButton)
            {
                motion.Press = Mathf.Max(motion.Press, 0.72f);
                clickedButton = 0;
            }
            feedback[key] = motion;
            return motion;
        }

        private static void BeginFeedbackFrame(int frame)
        {
            // Recycle two frames so deleted nodes and transient rows do not accumulate.
            if (feedbackFrame == frame) return;
            (previousFeedback, feedback) = (feedback, previousFeedback);
            feedback.Clear();
            feedbackFrame = frame;
        }

        internal static bool Button(string label, params GUILayoutOption[] options)
            => Button(label, GUI.skin.button, options);

        internal static bool Button(string label, GUIStyle style, params GUILayoutOption[] options)
            => Button(ButtonLabel(label), style, options);

        // String-only buttons consume their label synchronously. Reuse the content for the
        // large collection of inspector and keyboard rows on every IMGUI pass.
        private static GUIContent buttonLabel;
        private static GUIContent ButtonLabel(string label)
        {
            buttonLabel ??= new GUIContent();
            buttonLabel.text = label;
            return buttonLabel;
        }

        internal static bool Button(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
            => ButtonAt(GUILayoutUtility.GetRect(content, style, options), content, style);

        internal static bool ButtonAt(Rect area, string label, GUIStyle style = null, bool selected = false)
            => ButtonAt(area, ButtonLabel(label), style, selected);

        internal static bool ButtonAt(Rect area, GUIContent content, GUIStyle style = null,
            bool selected = false, bool disclosure = false)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive, area);
            Event current = Event.current;
            bool down = current.type == EventType.MouseDown && current.button == 0;
            bool clicked = GUI.Button(area, GUIContent.none, GUIStyle.none);
            if (down && current.type == EventType.Used) pressedButton = id;
            if (clicked) clickedButton = id;
            if (current.type != EventType.Repaint) return clicked;

            bool hover = GUI.enabled && area.Contains(current.mousePosition);
            bool pressed = hover && pressedButton == id && GUIUtility.hotControl != 0;
            Motion motion = Sample(id, hover, pressed, selected, disclosure ? DisclosureItem : -1);
            if (hover && !string.IsNullOrEmpty(content.tooltip)) hoveredTip = content.tooltip;
            float inset = 1.5f * motion.Down;
            Rect face = Rect.MinMaxRect(area.x + inset, area.y + inset, area.xMax - inset, area.yMax - inset);
            style ??= GUI.skin.button;
            float on = disclosure ? 0f : motion.On;
            if (on < 1f) DrawButtonFace(face, content, style, motion.Hot, false, motion.Down > 0f, 1f);
            if (on > 0f) DrawButtonFace(face, content, style, motion.Hot, true, motion.Down > 0f, on);
            if (disclosure)
            {
                if (style != QuietTitle) DrawHighlight(face, motion.On * 0.75f + motion.Down * 0.25f);
                DrawChevron(new Vector2(face.x + 14f, face.center.y), motion.On);
            }
            return clicked;
        }

        private static void DrawButtonFace(Rect area, GUIContent content, GUIStyle style, float hover, bool on,
            bool active, float opacity)
        {
            Color before = GUI.color;
            GUI.color = before * new Color(1f, 1f, 1f, opacity);
            if (active)
                DrawStyledContent(area, content, style, active: true, on: on);
            else if (hover < 1f)
                DrawStyledContent(area, content, style, on: on);
            if (!active && hover > 0f)
            {
                GUI.color = before * new Color(1f, 1f, 1f, opacity * hover);
                DrawStyledContent(area, content, style, hover: true, on: on);
            }
            GUI.color = before;
        }

        internal static bool Disclosure(string label, bool open, GUIStyle style, params GUILayoutOption[] options)
        {
            var content = ButtonLabel(label);
            Rect rect = GUILayoutUtility.GetRect(content, style, options);
            return ButtonAt(rect, content, style, open, disclosure: true);
        }

        private static void DrawHighlight(Rect area, float opacity)
        {
            if (opacity <= 0f) return;
            Color before = GUI.color;
            GUI.color *= new Color(1f, 1f, 1f, opacity);
            navStyle.Draw(area, false, false, false, false);
            GUI.color = before;
        }

        private static float DrawRowFeedback(int id, int item, Rect row, bool hover, bool selected)
        {
            if (Event.current.type != EventType.Repaint) return 0f;
            Motion motion = Sample(id, GUI.enabled && hover, selected: selected, item: item);
            if (motion.On > 0f)
            {
                var face = new Rect(row.x, row.y + 1f, row.width, Mathf.Max(0f, row.height - 2f));
                GUI.DrawTexture(face, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                    GUI.color * new Color(Selection.r, Selection.g, Selection.b, motion.On * 0.72f), 0f, 8f);
            }
            DrawHighlight(row, motion.Hot);
            return motion.On;
        }

        internal static void DrawNavFeedback(int tab, int sub, Rect row, bool hover, bool selected)
            => DrawRowFeedback(Navigation, (tab << 16) | (sub + 1), row, hover, selected);

        internal static void DrawTabFeedback(int index, Rect row, bool selected)
            => DrawRowFeedback(HorizontalTabs, index, row, row.Contains(Event.current.mousePosition), selected);

        internal static float DrawLayerFeedback(int node, Rect row, bool selected, string tip)
        {
            bool hover = row.Contains(Event.current.mousePosition);
            if (hover) hoveredTip = tip;
            return DrawRowFeedback(LayerList, node, row, hover, selected);
        }

        internal static float LayerSelection(int node, bool selected)
            => feedback.TryGetValue((LayerList, node), out Motion motion) ? motion.On : selected ? 1f : 0f;

        internal static void DrawTooltip(Vector2 pointer, Vector2 viewport)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (GUIUtility.hotControl == 0) pressedButton = 0;
            clickedButton = 0;
            string tip = GUIUtility.hotControl == 0 && GUI.enabled ? hoveredTip : null;
            hoveredTip = null;
            if (tip != null && tip != visibleTip)
            {
                visibleTip = tip;
                tipTime = Time.unscaledTime;
                tipOpacity = 0f;
            }
            bool show = tip != null && Time.unscaledTime - tipTime >= 0.32f;
            tipOpacity = AdvanceMotion(tipOpacity, show, Time.unscaledDeltaTime, 0.12f);
            if (tip == null && tipOpacity == 0f) visibleTip = null;
            if (tipOpacity <= 0f) return;
            if (show) tipAnchor = pointer;
            float opacity = Mathf.SmoothStep(0f, 1f, tipOpacity);
            var content = new GUIContent(visibleTip);
            float width = Mathf.Min(320f, Mathf.Ceil(Description.CalcSize(content).x) + 34f);
            float height = Mathf.Ceil(Description.CalcHeight(content, width - 28f)) + 24f;
            float x = Mathf.Clamp(tipAnchor.x + 16f, 8f, viewport.x - width - 8f);
            float y = tipAnchor.y + 24f + 5f * (1f - opacity);
            if (y + height > viewport.y - 8f) y = tipAnchor.y - height - 12f;
            Color before = GUI.color;
            GUI.color *= new Color(1f, 1f, 1f, opacity);
            Row.Draw(new Rect(x, y, width, height), false, false, false, false);
            DrawStyledContent(new Rect(x + 14f, y + 10f, width - 28f, height - 20f), content, Description);
            GUI.color = before;
        }
    }
}
