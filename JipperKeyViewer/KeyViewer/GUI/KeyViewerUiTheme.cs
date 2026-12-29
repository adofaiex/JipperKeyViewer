using System.Collections.Generic;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer
{
    /// <summary>Scoped skin and colours for the settings panel and FreeMake window.
    /// The clone preserves the loader's font metrics while applying a consistent graphite control palette.</summary>
    internal static partial class KeyViewerUiTheme
    {
        internal static readonly Color Canvas = new Color(0.063f, 0.066f, 0.078f, 1f);
        internal static readonly Color Window = new Color(0.055f, 0.058f, 0.069f, 0.985f);
        internal static readonly Color Panel = new Color(0.118f, 0.129f, 0.153f, 1f);
        internal static readonly Color Control = new Color32(44, 49, 59, 255);
        internal static readonly Color Text = new Color(0.949f, 0.961f, 0.980f, 1f);
        internal static readonly Color Muted = new Color32(176, 185, 202, 255);
        internal static readonly Color Accent = new Color32(155, 212, 255, 255);
        internal static readonly Color Selection = new Color32(51, 57, 66, 255);
        internal static readonly Color SelectionHover = new Color32(61, 68, 77, 255);
        internal static readonly Color SelectionAccent = new Color32(140, 165, 184, 255);
        internal static readonly Color SelectionText = new Color32(204, 215, 225, 255);
        internal static readonly Color PrimaryAction = new Color32(82, 101, 116, 255);
        internal static readonly Color PrimaryActionHover = new Color32(92, 110, 124, 255);
        internal static readonly Color PrimaryActionPressed = new Color32(70, 85, 98, 255);
        internal static readonly Color Danger = new Color(0.710f, 0.239f, 0.267f, 1f);
        private static readonly Color Highlight = SelectionAccent;
        internal const int WindowRadius = 18;
        private static readonly PanelShadow FloatingShadow = new PanelShadow(WindowRadius, 34, 9, 0.54f);
        private static readonly PanelShadow BodyShadow = new PanelShadow(WindowRadius, 12, 3, 0.28f);
        private static readonly PanelShadow CanvasShadow = new PanelShadow(WindowRadius, 17, 5, 0.54f);
        private static readonly PanelShadow SectionShadow = new PanelShadow(12, 7, 3, 0.34f);

        private static GUISkin cachedSkin;
        private static GUISkin sourceSkin;
        private static GUISkin themedSkin;
        private static readonly Dictionary<GUIStyle, GUIStyle> headingShadows = new Dictionary<GUIStyle, GUIStyle>();
        private static readonly Dictionary<GUIStyle, GUIStyle> textOnlyStyles = new Dictionary<GUIStyle, GUIStyle>();
        private static readonly GUIContent shadowContent = new GUIContent();
        private static readonly GUIContent scratchLabelContent = new GUIContent();
        private static Font cachedFont;
        private static GUIStyle profileStyle;
        private static GUIStyle pageTitleStyle;
        private static GUIStyle settingsTitleStyle;
        private static GUIStyle navStyle;
        private static GUIStyle navTextStyle;
        private static GUIStyle navSelectedTextStyle;
        private static GUIStyle subNavStyle;
        private static GUIStyle subNavSelectedStyle;
        private static GUIStyle foldoutStyle;
        private static GUIStyle editorPanelStyle;
        private static GUIStyle editorCanvasStyle;
        private static GUIStyle editorToolButtonStyle;
        private static GUIStyle contentCardStyle;
        private static GUIStyle canvasCardStyle;
        private static GUIStyle sliderStyle;
        private static GUIStyle sliderThumbStyle;
        private static GUIStyle toggleLayoutStyle;
        private static GUIStyle toggleLabelStyle;
        private static GUIStyle sliderLayoutStyle;
        private static GUIStyle segmentLabelStyle;
        private static GUIStyle segmentIdleStyle;
        private static Texture2D segmentIdleTexture;
        private static Texture2D segmentHoverTexture;
        private static Texture2D segmentSelectedTexture;
        private static Texture2D switchTrackShape;
        private static Texture2D switchThumbShape;
        private static Texture2D sliderCircleShape;
        private static Texture2D sliderTrack;
        private static Texture2D sliderThumb;
        private static Texture2D sliderThumbHover;
        private static Texture2D sliderThumbActive;
        private static Texture2D buttonTexture;
        private static Texture2D buttonHoverTexture;
        private static Texture2D buttonActiveTexture;
        private static Texture2D buttonSelectedTexture;
        private static Texture2D buttonSelectedHoverTexture;
        private static Texture2D toggleOffTexture;
        private static Texture2D toggleOffHoverTexture;
        private static Texture2D toggleOnTexture;
        private static Texture2D toggleOnHoverTexture;
        private static Texture2D fieldTexture;
        private static Texture2D fieldHoverTexture;
        private static Texture2D fieldFocusedTexture;
        private static Texture2D editorPanelTexture;
        private static Texture2D editorCanvasTexture;
        private static Texture2D windowShadowTexture;
        private static Texture2D contentCardTexture;
        private static Texture2D navHoverTexture;
        private static Texture2D scrollbarTrackTexture;
        private static Texture2D scrollbarThumbTexture;
        private static Texture2D scrollbarThumbHoverTexture;
        private static Texture2D scrollbarThumbActiveTexture;
        private static GUIStyle windowShadowStyle;
        private static readonly Dictionary<int, Vector2> sliderDragStart = new Dictionary<int, Vector2>();
        private static readonly Dictionary<int, Rect> segmentSelectionProgress = new Dictionary<int, Rect>();

        internal static GUIStyle ProfileStyle
        {
            get
            {
                EnsureStyles();
                return profileStyle;
            }
        }

        internal static GUIStyle PageTitleStyle
        {
            get { EnsureStyles(); return pageTitleStyle; }
        }

        internal static GUIStyle SettingsTitleStyle
        {
            get { EnsureStyles(); return settingsTitleStyle; }
        }

        internal static void ShadowLabel(Rect rect, string text, GUIStyle style)
        {
            if (string.IsNullOrEmpty(text)) return;
            GUIContent content = ScratchLabelContent(text);
            DrawStyledContent(rect, content, style);
        }

        internal static void DrawTextShadow(Rect rect, GUIContent content, GUIStyle style,
            bool hover = false, bool active = false, bool on = false)
        {
            if (Event.current.type != EventType.Repaint || content == null || string.IsNullOrEmpty(content.text)) return;
            style ??= GUI.skin.label;
            if (!headingShadows.TryGetValue(style, out GUIStyle shadow))
            {
                shadow = new GUIStyle(style);
                Color shade = new Color(0f, 0f, 0f, 0.32f);
                shadow.normal.background = shadow.hover.background = shadow.active.background = shadow.focused.background = null;
                shadow.onNormal.background = shadow.onHover.background = shadow.onActive.background = shadow.onFocused.background = null;
                shadow.normal.textColor = shadow.hover.textColor = shadow.active.textColor = shadow.focused.textColor = shade;
                shadow.onNormal.textColor = shadow.onHover.textColor = shadow.onActive.textColor = shadow.onFocused.textColor = shade;
                headingShadows.Add(style, shadow);
            }
            shadow.fontSize = style.fontSize;
            shadow.fontStyle = style.fontStyle;
            Rect offset = new Rect(rect.x + 1f, rect.y + 1f, rect.width, rect.height);
            shadowContent.text = content.text;
            shadowContent.image = null;
            shadowContent.tooltip = null;
            shadow.Draw(offset, shadowContent, hover, active, on, false);
        }

        internal static void DrawStyledContent(Rect rect, GUIContent content, GUIStyle style,
            bool hover = false, bool active = false, bool on = false, bool focused = false)
        {
            if (Event.current.type != EventType.Repaint || content == null) return;
            style ??= GUI.skin.label;
            style.Draw(rect, GUIContent.none, hover, active, on, focused);
            DrawTextShadow(rect, content, style, hover, active, on);
            TextOnlyStyle(style).Draw(rect, content, hover, active, on, focused);
        }

        private static GUIStyle TextOnlyStyle(GUIStyle style)
        {
            if (!textOnlyStyles.TryGetValue(style, out GUIStyle textOnly))
            {
                textOnly = new GUIStyle(style);
                textOnly.normal.background = textOnly.hover.background = textOnly.active.background = textOnly.focused.background = null;
                textOnly.onNormal.background = textOnly.onHover.background = textOnly.onActive.background = textOnly.onFocused.background = null;
                textOnlyStyles.Add(style, textOnly);
            }
            textOnly.fontSize = style.fontSize;
            textOnly.fontStyle = style.fontStyle;
            textOnly.normal.textColor = style.normal.textColor;
            textOnly.hover.textColor = style.hover.textColor;
            textOnly.active.textColor = style.active.textColor;
            textOnly.focused.textColor = style.focused.textColor;
            textOnly.onNormal.textColor = style.onNormal.textColor;
            textOnly.onHover.textColor = style.onHover.textColor;
            textOnly.onActive.textColor = style.onActive.textColor;
            textOnly.onFocused.textColor = style.onFocused.textColor;
            return textOnly;
        }

        internal static void Label(string text, params GUILayoutOption[] options)
            => LabelLayout(text, GUI.skin.label, options);

        internal static void Label(string text, GUIStyle style, params GUILayoutOption[] options)
            => LabelLayout(text, style, options);

        private static void LabelLayout(string text, GUIStyle style, GUILayoutOption[] options)
        {
            text ??= string.Empty;
            style ??= GUI.skin.label;
            GUIContent content = ScratchLabelContent(text);
            Rect rect = GUILayoutUtility.GetRect(content, style, options);
            DrawStyledContent(rect, content, style);
            GUI.Label(rect, text, TextOnlyStyle(style));
        }

        internal static void Label(GUIContent content, params GUILayoutOption[] options)
            => Label(content, GUI.skin.label, options);

        internal static void Label(GUIContent content, GUIStyle style, params GUILayoutOption[] options)
        {
            content ??= GUIContent.none;
            style ??= GUI.skin.label;
            Rect rect = GUILayoutUtility.GetRect(content, style, options);
            DrawStyledContent(rect, content, style);
            GUI.Label(rect, content, TextOnlyStyle(style));
        }

        internal static void Label(Rect rect, string text, GUIStyle style = null)
        {
            text ??= string.Empty;
            style ??= GUI.skin.label;
            DrawStyledContent(rect, ScratchLabelContent(text), style);
            GUI.Label(rect, text, TextOnlyStyle(style));
        }

        private static GUIContent ScratchLabelContent(string text)
        {
            scratchLabelContent.text = text ?? string.Empty;
            scratchLabelContent.image = null;
            scratchLabelContent.tooltip = null;
            return scratchLabelContent;
        }

        internal static void Label(Rect rect, GUIContent content, GUIStyle style = null)
        {
            content ??= GUIContent.none;
            style ??= GUI.skin.label;
            DrawStyledContent(rect, content, style);
            GUI.Label(rect, content, TextOnlyStyle(style));
        }

        internal static GUIStyle NavTextStyle { get { EnsureStyles(); return navTextStyle; } }
        internal static GUIStyle NavSelectedTextStyle { get { EnsureStyles(); return navSelectedTextStyle; } }

        internal static GUIStyle SubNavStyle
        {
            get { EnsureStyles(); return subNavStyle; }
        }

        internal static GUIStyle SubNavSelectedStyle
        {
            get { EnsureStyles(); return subNavSelectedStyle; }
        }

        internal static GUIStyle FoldoutStyle
        {
            get
            {
                EnsureStyles();
                return foldoutStyle;
            }
        }

        internal static GUIStyle EditorPanelStyle { get { EnsureStyles(); return editorPanelStyle; } }
        internal static GUIStyle EditorCanvasStyle { get { EnsureStyles(); return editorCanvasStyle; } }
        internal static GUIStyle EditorToolButtonStyle { get { EnsureStyles(); return editorToolButtonStyle; } }
        internal static GUIStyle ContentCardStyle { get { EnsureStyles(); return contentCardStyle; } }
        internal static GUIStyle CanvasCardStyle { get { EnsureStyles(); return canvasCardStyle; } }

        internal static void DrawWindowShadow(Rect rect)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (windowShadowTexture == null)
            {
                windowShadowTexture = FloatingShadow.CreateTexture("JKV UI window shadow", null);
                windowShadowStyle = new GUIStyle { border = FloatingShadow.SliceBorder() };
                windowShadowStyle.normal.background = windowShadowTexture;
            }
            int pad = FloatingShadow.Padding;
            var shadow = new Rect(rect.x - pad, rect.y - pad, rect.width + pad * 2, rect.height + pad * 2);
            windowShadowStyle.Draw(shadow, false, false, false, false);
        }

        internal static GUIStyle SliderStyle
        {
            get
            {
                EnsureStyles();
                return sliderStyle;
            }
        }

        internal static GUIStyle SliderThumbStyle
        {
            get
            {
                EnsureStyles();
                return sliderThumbStyle;
            }
        }

        internal static Scope Apply()
        {
            GUISkin previousSkin = GUI.skin;
            Color previousContent = GUI.contentColor;
            Color previousBackground = GUI.backgroundColor;
            EnsureThemedSkin(previousSkin);
            GUI.skin = themedSkin;
            EnsureStyles();
            GUI.contentColor = Text;
            GUI.backgroundColor = Color.white;
            return new Scope(previousSkin, previousContent, previousBackground);
        }

        internal static bool CompactSwitch(bool value, string label, params GUILayoutOption[] options)
        {
            EnsureStyles();
            var content = ButtonLabel(label ?? string.Empty);
            Rect row = GUILayoutUtility.GetRect(content, toggleLayoutStyle, options);
            int controlId = GUIUtility.GetControlID(FocusType.Passive, row);
            bool nextValue = GUI.Toggle(row, value, GUIContent.none, toggleLayoutStyle);
            Event current = Event.current;
            if (current == null || current.type != EventType.Repaint) return nextValue;

            bool hovered = GUI.enabled && row.Contains(current.mousePosition);
            Motion motion = Sample(controlId, hovered, selected: nextValue, item: SwitchItem);
            toggleLabelStyle.fontSize = 13;
            bool compact = row.width < 116f || toggleLabelStyle.CalcSize(content).x > row.width - 76f;
            const float trackWidth = 40f;
            const float trackHeight = 18f;
            Rect track = new Rect(row.xMax - trackWidth - 12f, row.center.y - trackHeight * 0.5f, trackWidth, trackHeight);
            Rect text = compact ? row
                : new Rect(row.x + 14f, row.y, Mathf.Max(0f, track.x - row.x - 24f), row.height);

            Color previousColor = GUI.color;
            try
            {
                if (!GUI.enabled) GUI.color = previousColor * new Color(0.62f, 0.62f, 0.66f, 1f);
                if (compact)
                {
                    DrawSegmentFace(row, GUIContent.none, motion);
                    toggleLabelStyle.fontSize = 10;
                    toggleLabelStyle.alignment = TextAnchor.MiddleCenter;
                    toggleLabelStyle.normal.textColor = Color.Lerp(Muted, Text, Mathf.Max(motion.On, motion.Hot));
                    Label(text, label ?? string.Empty, toggleLabelStyle);
                    float indicatorAlpha = Mathf.Max(motion.On, motion.Hot * 0.55f);
                    if (indicatorAlpha > 0.001f)
                        DrawTintedTexture(new Rect(row.x + 10f, row.yMax - 2f, Mathf.Max(0f, row.width - 20f), 2f),
                            Texture2D.whiteTexture, new Color(SelectionAccent.r, SelectionAccent.g, SelectionAccent.b, indicatorAlpha));
                }
                else
                {
                    DrawHighlight(row, motion.Hot);
                    toggleLabelStyle.alignment = TextAnchor.MiddleLeft;
                    toggleLabelStyle.normal.textColor = Text;
                    Label(text, label ?? string.Empty, toggleLabelStyle);

                    DrawSwitchTrack(track, motion);
                }
            }
            finally
            {
                GUI.color = previousColor;
            }
            return nextValue;
        }

        internal static float HorizontalSlider(float value, float min, float max, params GUILayoutOption[] options)
            => HorizontalSlider(value, min, max, 0.01f, options);

        internal static float HorizontalSlider(float value, float min, float max, float arrowFraction, params GUILayoutOption[] options)
        {
            EnsureStyles();
            Rect area = GUILayoutUtility.GetRect(GUIContent.none, sliderLayoutStyle, options);
            int controlId = GUIUtility.GetControlID(FocusType.Keyboard, area);
            if (Event.current == null || max <= min || area.width <= 0f) return value;

            const float thumbSize = 14f;
            float left = area.x + thumbSize * 0.5f;
            float right = area.xMax - thumbSize * 0.5f;
            float span = Mathf.Max(1f, right - left);
            float normalized = Mathf.Clamp01((value - min) / (max - min));
            bool changed = false;
            Event current = Event.current;
            if (GUI.enabled)
            {
                switch (current.GetTypeForControl(controlId))
                {
                    case EventType.MouseDown:
                        if (current.button == 0 && area.Contains(current.mousePosition))
                        {
                            GUIUtility.hotControl = controlId;
                            GUIUtility.keyboardControl = controlId;
                            changed = true;
                            normalized = Mathf.Clamp01((current.mousePosition.x - left) / span);
                            float scaleX = GUI.matrix.m00 > 0.001f ? GUI.matrix.m00 : 1f;
                            sliderDragStart[controlId] = new Vector2(Input.mousePosition.x / scaleX, normalized);
                            current.Use();
                        }
                        break;
                    case EventType.MouseDrag:
                        if (GUIUtility.hotControl == controlId && sliderDragStart.TryGetValue(controlId, out Vector2 start))
                        {
                            float scaleX = GUI.matrix.m00 > 0.001f ? GUI.matrix.m00 : 1f;
                            changed = true;
                            normalized = Mathf.Clamp01(start.y + (Input.mousePosition.x / scaleX - start.x) / span);
                            current.Use();
                        }
                        break;
                    case EventType.MouseUp:
                        if (GUIUtility.hotControl == controlId) ReleaseSlider(controlId, current);
                        break;
                    case EventType.Ignore:
                        if (current.rawType == EventType.MouseUp && GUIUtility.hotControl == controlId)
                            ReleaseSlider(controlId, current);
                        break;
                    case EventType.KeyDown:
                        if (GUIUtility.keyboardControl == controlId)
                        {
                            if (current.keyCode == KeyCode.LeftArrow || current.keyCode == KeyCode.DownArrow) normalized -= arrowFraction;
                            else if (current.keyCode == KeyCode.RightArrow || current.keyCode == KeyCode.UpArrow) normalized += arrowFraction;
                            else if (current.keyCode == KeyCode.PageDown) normalized -= 0.1f;
                            else if (current.keyCode == KeyCode.PageUp) normalized += 0.1f;
                            else if (current.keyCode == KeyCode.Home) normalized = 0f;
                            else if (current.keyCode == KeyCode.End) normalized = 1f;
                            else break;
                            changed = true;
                            normalized = Mathf.Clamp01(normalized);
                            current.Use();
                        }
                        break;
                }
            }

            if (current.type == EventType.Repaint)
            {
                bool hovered = GUI.enabled && area.Contains(current.mousePosition);
                bool dragging = GUIUtility.hotControl == controlId;
                Motion motion = Sample(controlId, hovered || dragging, dragging, item: SliderItem);
                float hover = motion.Hot;

                float center = left + span * normalized;
                float centerY = area.center.y;
                DrawSliderCapsule(new Rect(left, centerY - 2f, right - left, 4f),
                    new Color(1f, 1f, 1f, Mathf.Lerp(0.16f, 0.28f, hover)));
                DrawSliderCapsule(new Rect(left, centerY - 2f, center - left, 4f), Accent);
                if (hover > 0f)
                {
                    float radius = Mathf.Lerp(thumbSize * 0.5f, 11f, hover);
                    DrawTintedTexture(new Rect(center - radius, centerY - radius, radius * 2f, radius * 2f),
                        sliderCircleShape, new Color(Accent.r, Accent.g, Accent.b, 0.2f * hover));
                }
                float drawnThumb = Mathf.Lerp(thumbSize, 16f, hover);
                Rect thumb = new Rect(center - drawnThumb * 0.5f, centerY - drawnThumb * 0.5f, drawnThumb, drawnThumb);
                DrawTintedTexture(thumb, sliderCircleShape, Accent);
                float dotSize = Mathf.Lerp(Mathf.Lerp(6f, 8f, hover), 4.5f, motion.Down);
                Rect dot = new Rect(center - dotSize * 0.5f, centerY - dotSize * 0.5f, dotSize, dotSize);
                DrawTintedTexture(dot, sliderCircleShape, new Color(0.16f, 0.17f, 0.20f, 1f));
            }
            return changed ? min + normalized * (max - min) : value;
        }

        internal static int SelectionGrid(int selected, string[] labels, int columns)
        {
            EnsureStyles();
            if (labels == null || labels.Length == 0) return -1;
            columns = Mathf.Clamp(columns, 1, labels.Length);
            int rows = Mathf.CeilToInt(labels.Length / (float)columns);
            float totalHeight = rows * SegmentHeight + (rows - 1) * SegmentGap;
            Rect area = GUILayoutUtility.GetRect(GUIContent.none, segmentLabelStyle,
                GUILayout.ExpandWidth(true), GUILayout.Height(totalHeight));
            int controlId = GUIUtility.GetControlID(FocusType.Keyboard, area);
            int next = selected >= 0 && selected < labels.Length ? selected : -1;
            Event current = Event.current;
            if (GUI.enabled && current != null)
            {
                if (current.type == EventType.MouseDown && current.button == 0 && area.Contains(current.mousePosition))
                {
                    int hit = HitSegment(area, columns, labels.Length, current.mousePosition);
                    if (hit >= 0)
                    {
                        next = hit;
                        GUIUtility.keyboardControl = controlId;
                        current.Use();
                    }
                }
                else if (current.type == EventType.KeyDown && GUIUtility.keyboardControl == controlId)
                {
                    int origin = next >= 0 ? next : 0;
                    if (current.keyCode == KeyCode.LeftArrow) next = Mathf.Max(0, origin - 1);
                    else if (current.keyCode == KeyCode.RightArrow) next = Mathf.Min(labels.Length - 1, origin + 1);
                    else if (current.keyCode == KeyCode.UpArrow) next = Mathf.Max(0, origin - columns);
                    else if (current.keyCode == KeyCode.DownArrow) next = Mathf.Min(labels.Length - 1, origin + columns);
                    else if (current.keyCode == KeyCode.Home) next = 0;
                    else if (current.keyCode == KeyCode.End) next = labels.Length - 1;
                    else return next;
                    current.Use();
                }
            }

            if (current == null || current.type != EventType.Repaint) return next;
            for (int index = 0; index < labels.Length; index++)
            {
                Rect cell = SegmentCell(area, columns, index);
                bool active = index == next;
                bool hover = GUI.enabled && cell.Contains(current.mousePosition);
                Motion motion = Sample(controlId, hover, selected: active, item: index);
                DrawSegmentFace(cell, ButtonLabel(labels[index] ?? string.Empty), motion);
            }
            if (next >= 0)
            {
                Rect target = SegmentMarker(SegmentCell(area, columns, next));
                target.position -= area.position;
                segmentSelectionProgress.TryGetValue(controlId, out Rect previous);
                Rect marker = AnimateMarker(previous, target);
                segmentSelectionProgress[controlId] = marker;
                marker.position += area.position;
                DrawSelectionAccent(marker);
            }
            return next;
        }

        private static void DrawSegmentFace(Rect cell, GUIContent content, Motion motion)
        {
            if (motion.On < 1f) DrawButtonFace(cell, content, segmentIdleStyle, motion.Hot, false, motion.Down > 0f, 1f);
            if (motion.On > 0f) DrawButtonFace(cell, content, segmentIdleStyle, motion.Hot, true, motion.Down > 0f, motion.On);
        }

        private const float SegmentHeight = 28f, SegmentGap = 4f;

        internal static Rect SegmentCell(Rect area, int columns, int index)
        {
            float width = Mathf.Max(0f, (area.width - (columns - 1) * SegmentGap) / columns);
            return new Rect(area.x + (index % columns) * (width + SegmentGap),
                area.y + (index / columns) * (SegmentHeight + SegmentGap), width, SegmentHeight);
        }

        internal static int HitSegment(Rect area, int columns, int count, Vector2 point)
        {
            for (int i = 0; i < count; i++)
                if (SegmentCell(area, columns, i).Contains(point)) return i;
            return -1;
        }

        internal static Rect SegmentMarker(Rect cell)
            => new Rect(cell.x + 10f, cell.yMax - 2f, Mathf.Max(0f, cell.width - 20f), 2f);

        internal static Rect AnimateMarker(Rect previous, Rect target)
        {
            if (previous.width <= 0f) return target;
            float amount = 1f - Mathf.Exp(-18f * Mathf.Min(Time.unscaledDeltaTime, 0.05f));
            return new Rect(Vector2.Lerp(previous.position, target.position, amount),
                Vector2.Lerp(previous.size, target.size, amount));
        }

        private static void ReleaseSlider(int controlId, Event current)
        {
            GUIUtility.hotControl = 0;
            sliderDragStart.Remove(controlId);
            current.Use();
        }

        private static void DrawSliderCapsule(Rect rect, Color color)
        {
            if (rect.width <= 0f || rect.height <= 0f) return;
            float cap = Mathf.Min(rect.height, rect.width) * 0.5f;
            float diameter = cap * 2f;
            Rect center = new Rect(rect.x + cap, rect.y, Mathf.Max(0f, rect.width - diameter), rect.height);
            DrawTintedTexture(center, Texture2D.whiteTexture, color);
            DrawTintedTexture(new Rect(rect.x, rect.center.y - cap, diameter, diameter), sliderCircleShape, color);
            DrawTintedTexture(new Rect(rect.xMax - diameter, rect.center.y - cap, diameter, diameter), sliderCircleShape, color);
        }

        private static void DrawTintedTexture(Rect rect, Texture texture, Color tint)
        {
            Color previous = GUI.color;
            GUI.color = previous * tint;
            GUI.DrawTexture(rect, texture, ScaleMode.StretchToFill, true);
            GUI.color = previous;
        }

        private static void EnsureThemedSkin(GUISkin currentSkin)
        {
            if (ReferenceEquals(sourceSkin, currentSkin) && themedSkin != null) return;

            if (themedSkin != null) UnityEngine.Object.Destroy(themedSkin);
            sourceSkin = currentSkin;
            themedSkin = UnityEngine.Object.Instantiate(currentSkin);
            themedSkin.name = "JKV settings theme";
            themedSkin.hideFlags = HideFlags.HideAndDontSave;
            if (contentCardTexture == null)
                contentCardTexture = SectionShadow.CreateTexture("JKV UI raised settings card", Panel, gradient: true);
            GUIStyle box = themedSkin.box;
            SectionShadow.ApplyTo(box, contentCardTexture);
            box.padding = new RectOffset(12, 12, 8, 8);

            GUIStyle button = themedSkin.button;
            button.normal.background = buttonTexture ?? (buttonTexture = CreateRoundedTexture(32, 32, 9f, Control));
            button.hover.background = buttonHoverTexture ?? (buttonHoverTexture = CreateRoundedTexture(32, 32, 9f,
                new Color32(60, 69, 83, 255)));
            button.active.background = buttonActiveTexture ?? (buttonActiveTexture = CreateRoundedTexture(32, 32, 9f,
                new Color32(50, 60, 74, 255)));
            buttonSelectedTexture ??= CreateSelectionTexture(Selection, Highlight);
            buttonSelectedHoverTexture ??= CreateSelectionTexture(SelectionHover, Highlight);
            button.focused.background = button.hover.background;
            button.normal.textColor = button.hover.textColor = button.active.textColor = Text;
            button.focused.textColor = Text;
            button.padding = new RectOffset(10, 10, 5, 5);
            button.border = new RectOffset(9, 9, 9, 9);
            button.onNormal.background = buttonSelectedTexture;
            button.onHover.background = buttonSelectedHoverTexture;
            button.onActive.background = button.active.background;
            button.onFocused.background = buttonSelectedHoverTexture;
            button.onNormal.textColor = button.onHover.textColor = Highlight;
            button.onActive.textColor = button.onFocused.textColor = Text;

            GUIStyle field = themedSkin.textField;
            field.normal.background = fieldTexture ?? (fieldTexture = CreateRoundedTexture(32, 32, 6f,
                new Color32(34, 37, 45, 255)));
            field.hover.background = fieldHoverTexture ?? (fieldHoverTexture = CreateRoundedTexture(32, 32, 6f,
                new Color32(48, 51, 63, 255)));
            field.focused.background = fieldFocusedTexture ?? (fieldFocusedTexture = CreateRoundedTexture(32, 32, 6f,
                new Color32(36, 51, 68, 255), Accent));
            field.active.background = field.focused.background;
            field.normal.textColor = field.hover.textColor = field.active.textColor = field.focused.textColor = Text;
            field.padding = new RectOffset(9, 9, 5, 5);
            field.border = new RectOffset(7, 7, 7, 7);
            ConfigureScrollbars(themedSkin);

            themedSkin.label.normal.textColor = Text;
            themedSkin.label.richText = true;
            themedSkin.label.wordWrap = true;
            GUIStyle toggle = themedSkin.toggle;
            toggle.fontSize = 12;
            toggle.alignment = TextAnchor.MiddleLeft;
            toggle.clipping = TextClipping.Clip;
            toggle.wordWrap = false;
            toggle.fixedHeight = 28f;
            toggleOffTexture ??= CreateToggleTexture(false, false);
            toggleOffHoverTexture ??= CreateToggleTexture(false, true);
            toggleOnTexture ??= CreateToggleTexture(true, false);
            toggleOnHoverTexture ??= CreateToggleTexture(true, true);
            toggle.padding = new RectOffset(36, 10, 4, 4);
            toggle.border = new RectOffset(34, 12, 10, 10);
            toggle.normal.background = toggleOffTexture;
            toggle.hover.background = toggleOffHoverTexture;
            toggle.active.background = buttonActiveTexture;
            toggle.focused.background = toggleOffHoverTexture;
            toggle.onNormal.background = toggleOnTexture;
            toggle.onHover.background = toggleOnHoverTexture;
            toggle.onActive.background = toggleOnTexture;
            toggle.onFocused.background = toggleOnHoverTexture;
            toggle.normal.textColor = toggle.hover.textColor = toggle.active.textColor = Text;
            toggle.focused.textColor = Text;
            toggle.onNormal.textColor = toggle.onHover.textColor = Highlight;
            toggle.onActive.textColor = toggle.onFocused.textColor = Text;
        }

        private static void ConfigureScrollbars(GUISkin skin)
        {
            if (scrollbarTrackTexture == null)
                scrollbarTrackTexture = CreateRoundedTexture(16, 16, 3f, new Color(0.045f, 0.048f, 0.058f, 0.45f));
            if (scrollbarThumbTexture == null)
                scrollbarThumbTexture = CreateRoundedTexture(16, 16, 3f, new Color(0.48f, 0.50f, 0.56f, 0.95f));
            if (scrollbarThumbHoverTexture == null)
                scrollbarThumbHoverTexture = CreateRoundedTexture(16, 16, 3f, new Color32(154, 166, 181, 240));
            if (scrollbarThumbActiveTexture == null)
                scrollbarThumbActiveTexture = CreateRoundedTexture(16, 16, 3f, Accent);

            GUIStyle verticalTrack = new GUIStyle(skin.verticalScrollbar)
            {
                fixedWidth = 6f,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(10, 0, 0, 0),
                border = new RectOffset(4, 4, 4, 4)
            };
            verticalTrack.normal.background = scrollbarTrackTexture;
            verticalTrack.hover.background = scrollbarTrackTexture;
            verticalTrack.active.background = scrollbarTrackTexture;

            GUIStyle verticalThumb = new GUIStyle(skin.verticalScrollbarThumb)
            {
                fixedWidth = 4f,
                margin = new RectOffset(1, 1, 0, 0),
                border = new RectOffset(3, 3, 3, 3)
            };
            verticalThumb.normal.background = scrollbarThumbTexture;
            verticalThumb.hover.background = scrollbarThumbHoverTexture;
            verticalThumb.active.background = scrollbarThumbActiveTexture;
            verticalThumb.focused.background = scrollbarThumbHoverTexture;

            GUIStyle horizontalTrack = new GUIStyle(skin.horizontalScrollbar)
            {
                fixedHeight = 6f,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 10, 0),
                border = new RectOffset(4, 4, 4, 4)
            };
            horizontalTrack.normal.background = horizontalTrack.hover.background = horizontalTrack.active.background
                = scrollbarTrackTexture;

            GUIStyle horizontalThumb = new GUIStyle(skin.horizontalScrollbarThumb)
            {
                fixedHeight = 4f,
                margin = new RectOffset(0, 0, 1, 1),
                border = new RectOffset(3, 3, 3, 3)
            };
            horizontalThumb.normal.background = scrollbarThumbTexture;
            horizontalThumb.hover.background = scrollbarThumbHoverTexture;
            horizontalThumb.active.background = scrollbarThumbActiveTexture;
            horizontalThumb.focused.background = scrollbarThumbHoverTexture;

            GUIStyle emptyButton = new GUIStyle(GUIStyle.none)
            {
                fixedWidth = 0f,
                fixedHeight = 0f
            };
            skin.verticalScrollbar = verticalTrack;
            skin.verticalScrollbarThumb = verticalThumb;
            skin.verticalScrollbarUpButton = emptyButton;
            skin.verticalScrollbarDownButton = emptyButton;
            skin.horizontalScrollbar = horizontalTrack;
            skin.horizontalScrollbarThumb = horizontalThumb;
            skin.horizontalScrollbarLeftButton = emptyButton;
            skin.horizontalScrollbarRightButton = emptyButton;
        }

        private static void EnsureStyles()
        {
            if (ReferenceEquals(cachedSkin, GUI.skin) && cachedFont == GUI.skin.font
                && profileStyle != null
                && editorPanelStyle != null && editorToolButtonStyle != null
                && navTextStyle != null
                && navSelectedTextStyle != null
                && subNavSelectedStyle != null
                && contentCardStyle != null && toggleLayoutStyle != null
                && toggleLabelStyle != null && sliderLayoutStyle != null
                && segmentLabelStyle != null && segmentIdleStyle != null)
                return;

            cachedSkin = GUI.skin;
            cachedFont = GUI.skin.font;
            headingShadows.Clear();
            textOnlyStyles.Clear();

            if (editorPanelTexture == null)
                editorPanelTexture = SectionShadow.CreateTexture("JKV UI section", Panel);
            if (editorCanvasTexture == null)
                editorCanvasTexture = SectionShadow.CreateTexture("JKV UI layer group", Canvas);
            if (navHoverTexture == null) navHoverTexture = CreateRoundedTexture(64, 64, 12f, new Color(1f, 1f, 1f, 0.07f));
            if (segmentIdleTexture == null)
                segmentIdleTexture = CreateRoundedTexture(64, 32, 8f, new Color(0.13f, 0.14f, 0.16f, 0.92f));
            if (segmentHoverTexture == null)
                segmentHoverTexture = CreateRoundedTexture(64, 32, 8f, new Color(0.17f, 0.18f, 0.20f, 1f));
            if (segmentSelectedTexture == null)
                segmentSelectedTexture = CreateRoundedTexture(64, 32, 8f, Selection);
            if (switchTrackShape == null) switchTrackShape = CreateRoundedTexture(48, 24, 12f, Color.white);
            if (switchThumbShape == null) switchThumbShape = CreateRoundedTexture(16, 16, 8f, Color.white);
            if (sliderCircleShape == null) sliderCircleShape = CreateRoundedTexture(32, 32, 16f, Color.white);

            profileStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleRight,
                clipping = TextClipping.Clip,
                wordWrap = false
            };
            profileStyle.normal.textColor = Muted;

            pageTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 20,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false
            };
            pageTitleStyle.normal.textColor = Text;

            settingsTitleStyle = new GUIStyle(pageTitleStyle)
            {
                fontSize = 38,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip
            };
            settingsTitleStyle.normal.textColor = Text;

            ConfigureModernStyles();

            toggleLayoutStyle = new GUIStyle(GUI.skin.toggle)
            {
                fixedHeight = 28f,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 2),
                border = new RectOffset(0, 0, 0, 0),
                stretchWidth = true
            };
            toggleLayoutStyle.normal.background = null;
            toggleLayoutStyle.hover.background = null;
            toggleLayoutStyle.active.background = null;
            toggleLayoutStyle.focused.background = null;
            toggleLayoutStyle.onNormal.background = null;
            toggleLayoutStyle.onHover.background = null;
            toggleLayoutStyle.onActive.background = null;
            toggleLayoutStyle.onFocused.background = null;
            toggleLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 13,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            toggleLabelStyle.normal.textColor = Text;
            segmentLabelStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 14,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(4, 4, 2, 2),
                margin = new RectOffset(1, 1, 1, 1)
            };
            segmentLabelStyle.normal.textColor = Muted;
            segmentLabelStyle.hover.textColor = Text;
            segmentLabelStyle.focused.textColor = Text;
            segmentIdleStyle = new GUIStyle(segmentLabelStyle)
            {
                border = new RectOffset(10, 10, 10, 10),
                padding = new RectOffset(8, 8, 4, 4)
            };
            segmentIdleStyle.normal.background = segmentIdleTexture;
            segmentIdleStyle.hover.background = segmentHoverTexture;
            segmentIdleStyle.active.background = segmentHoverTexture;
            segmentIdleStyle.onNormal.background = segmentSelectedTexture;
            segmentIdleStyle.onNormal.textColor = Text;
            sliderLayoutStyle = new GUIStyle(GUI.skin.horizontalSlider)
            {
                fixedHeight = 24f,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(4, 4, 2, 2),
                stretchWidth = true
            };

            foldoutStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 15,
                fixedHeight = 36f,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(30, 8, 5, 5)
            };
            foldoutStyle.normal.textColor = Text;
            foldoutStyle.hover.textColor = Accent;
            foldoutStyle.active.textColor = Text;
            foldoutStyle.focused.textColor = Accent;

            editorPanelStyle = new GUIStyle(GUI.skin.box)
            {
                padding = new RectOffset(10, 10, 9, 9),
                margin = new RectOffset(2, 2, 2, 2)
            };
            editorPanelStyle.normal.background = editorPanelTexture;
            editorPanelStyle.hover.background = editorPanelTexture;
            editorPanelStyle.active.background = editorPanelTexture;

            editorCanvasStyle = new GUIStyle(editorPanelStyle)
            {
                padding = new RectOffset(10, 10, 8, 8),
                margin = new RectOffset(0, 0, 2, 2)
            };
            editorCanvasStyle.normal.background = editorCanvasTexture;
            editorCanvasStyle.hover.background = editorCanvasTexture;
            editorCanvasStyle.active.background = editorCanvasTexture;
            SectionShadow.ApplyTo(editorPanelStyle, editorPanelTexture);
            SectionShadow.ApplyTo(editorCanvasStyle, editorCanvasTexture);

            editorToolButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = Caption.fontSize,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(4, 4, 4, 4),
                margin = new RectOffset(2, 2, 2, 2)
            };

            if (sliderTrack == null) sliderTrack = CreateRoundedTexture(16, 8, 3.5f, new Color(0.220f, 0.255f, 0.310f, 1f));
            if (sliderThumb == null) sliderThumb = CreateRoundedTexture(16, 16, 7.5f, Accent);
            if (sliderThumbHover == null) sliderThumbHover = CreateRoundedTexture(16, 16, 7.5f, new Color(0.49f, 0.78f, 0.96f, 1f));
            if (sliderThumbActive == null) sliderThumbActive = CreateRoundedTexture(16, 16, 7.5f, new Color(0.20f, 0.55f, 0.78f, 1f));
            sliderStyle = new GUIStyle(GUI.skin.horizontalSlider)
            {
                fixedHeight = 20f,
                margin = new RectOffset(6, 6, 3, 3),
                border = new RectOffset(5, 5, 3, 3)
            };
            sliderStyle.normal.background = sliderTrack;
            sliderStyle.hover.background = sliderTrack;
            sliderStyle.active.background = sliderTrack;
            sliderThumbStyle = new GUIStyle(GUI.skin.horizontalSliderThumb)
            {
                fixedWidth = 16f,
                fixedHeight = 16f,
                margin = new RectOffset(0, 0, 2, 2),
                border = new RectOffset(7, 7, 7, 7)
            };
            sliderThumbStyle.normal.background = sliderThumb;
            sliderThumbStyle.hover.background = sliderThumbHover;
            sliderThumbStyle.active.background = sliderThumbActive;
            sliderThumbStyle.focused.background = sliderThumbHover;
        }

        private static Texture2D CreateRoundedTexture(int width, int height, float radius, Color color, Color? outline = null)
        {
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "JKV UI rounded control",
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[width * height];
            float edge = 0.75f;
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = Mathf.Max(Mathf.Max(radius - x - 0.5f, 0f), x + 0.5f - (width - radius));
                float dy = Mathf.Max(Mathf.Max(radius - y - 0.5f, 0f), y + 0.5f - (height - radius));
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = distance <= radius ? 1f : Mathf.Clamp01((radius + edge - distance) / edge);
                Color pixel = color;
                if (outline.HasValue)
                {
                    const float outlineWidth = 1.5f;
                    float coverage = Mathf.Clamp01(distance - (radius - outlineWidth) + 0.5f);
                    pixel = Color.Lerp(color, outline.Value, coverage);
                }
                pixel.a *= alpha;
                pixels[y * width + x] = pixel;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static Texture2D CreateSelectionTexture(Color fill, Color accent)
        {
            const int width = 64;
            const int height = 32;
            const float radius = 9f;
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = "JKV UI selected control",
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = Mathf.Max(Mathf.Max(radius - x - 0.5f, 0f), x + 0.5f - (width - radius));
                float dy = Mathf.Max(Mathf.Max(radius - y - 0.5f, 0f), y + 0.5f - (height - radius));
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01((radius + 0.75f - distance) / 0.75f);
                float lift = 0.92f + 0.08f * y / (height - 1f);
                Color color = new Color(fill.r * lift, fill.g * lift, fill.b * lift, fill.a * alpha);
                if (x >= 5 && x < 8 && y >= 8 && y < 24) color = new Color(accent.r, accent.g, accent.b, alpha);
                pixels[y * width + x] = color;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static Texture2D CreateToggleTexture(bool enabled, bool hovered)
        {
            const int width = 128;
            const int height = 32;
            const float radius = 9f;
            Color fill = enabled
                ? (hovered ? new Color(0.14f, 0.23f, 0.29f, 1f) : new Color(0.11f, 0.18f, 0.23f, 1f))
                : (hovered ? new Color(0.16f, 0.17f, 0.20f, 1f) : new Color(0.11f, 0.12f, 0.145f, 1f));
            Color border = enabled ? Highlight : new Color(0.34f, 0.38f, 0.45f, 1f);
            var texture = new Texture2D(width, height, TextureFormat.RGBA32, false)
            {
                name = enabled ? "JKV UI toggle on" : "JKV UI toggle off",
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            for (int x = 0; x < width; x++)
            {
                float dx = Mathf.Max(Mathf.Max(radius - x - 0.5f, 0f), x + 0.5f - (width - radius));
                float dy = Mathf.Max(Mathf.Max(radius - y - 0.5f, 0f), y + 0.5f - (height - radius));
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01((radius + 0.75f - distance) / 0.75f);
                float lift = 0.94f + 0.06f * y / (height - 1f);
                Color color = new Color(fill.r * lift, fill.g * lift, fill.b * lift, fill.a * alpha);
                if (y == 30) color = new Color(1f, 1f, 1f, 0.045f * alpha);
                pixels[y * width + x] = color;
            }

            const int iconLeft = 11;
            const int iconBottom = 7;
            const int iconSize = 18;
            for (int y = iconBottom; y < iconBottom + iconSize; y++)
            for (int x = iconLeft; x < iconLeft + iconSize; x++)
            {
                bool outer = InsideRoundedRect(x + 0.5f, y + 0.5f, iconLeft, iconBottom, iconSize, iconSize, 4f);
                if (!outer) continue;
                bool inner = InsideRoundedRect(x + 0.5f, y + 0.5f, iconLeft + 1.25f, iconBottom + 1.25f,
                    iconSize - 2.5f, iconSize - 2.5f, 3f);
                pixels[y * width + x] = inner
                    ? (enabled ? new Color(0.13f, 0.34f, 0.45f, 1f) : new Color(0.075f, 0.085f, 0.105f, 1f))
                    : border;
            }

            if (enabled)
            {
                DrawTextureLine(pixels, width, height, 15.5f, 16.5f, 19f, 12.5f, 1.35f, Color.white);
                DrawTextureLine(pixels, width, height, 18.5f, 12.5f, 25f, 20f, 1.35f, Color.white);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static bool InsideRoundedRect(float x, float y, float left, float bottom, float width, float height, float radius)
        {
            float dx = Mathf.Max(Mathf.Abs(x - (left + width * 0.5f)) - (width * 0.5f - radius), 0f);
            float dy = Mathf.Max(Mathf.Abs(y - (bottom + height * 0.5f)) - (height * 0.5f - radius), 0f);
            return dx * dx + dy * dy <= radius * radius;
        }

        private static void DrawTextureLine(Color32[] pixels, int width, int height, float x0, float y0,
            float x1, float y1, float thickness, Color color)
        {
            float minX = Mathf.Min(x0, x1) - thickness;
            float maxX = Mathf.Max(x0, x1) + thickness;
            float minY = Mathf.Min(y0, y1) - thickness;
            float maxY = Mathf.Max(y0, y1) + thickness;
            float dx = x1 - x0;
            float dy = y1 - y0;
            float lengthSquared = dx * dx + dy * dy;
            float radiusSquared = thickness * thickness;
            for (int y = Mathf.Max(0, Mathf.FloorToInt(minY)); y <= Mathf.Min(height - 1, Mathf.CeilToInt(maxY)); y++)
            for (int x = Mathf.Max(0, Mathf.FloorToInt(minX)); x <= Mathf.Min(width - 1, Mathf.CeilToInt(maxX)); x++)
            {
                float px = x + 0.5f - x0;
                float py = y + 0.5f - y0;
                float t = Mathf.Clamp01((px * dx + py * dy) / lengthSquared);
                float nearestX = x0 + t * dx;
                float nearestY = y0 + t * dy;
                float distanceX = x + 0.5f - nearestX;
                float distanceY = y + 0.5f - nearestY;
                if (distanceX * distanceX + distanceY * distanceY <= radiusSquared)
                    pixels[y * width + x] = color;
            }
        }

        // Bake the shadow into the nine-slice margin. Only the painted area expands, so
        // scroll limits, control hit boxes and the glass cutout use the original rectangles.
        private readonly struct PanelShadow
        {
            private readonly int radius, blur, offsetY;
            private readonly float opacity;
            internal int Padding => blur + offsetY + 1;

            internal PanelShadow(int radius, int blur, int offsetY, float opacity)
            {
                this.radius = radius;
                this.blur = blur;
                this.offsetY = offsetY;
                this.opacity = opacity;
            }

            internal RectOffset SliceBorder()
            {
                int edge = Padding + radius + 1;
                // The shadow's top corners end lower than the panel's. Keep both arcs out of the stretched strip.
                return new RectOffset(edge, edge, edge + offsetY, edge);
            }

            internal void ApplyTo(GUIStyle style, Texture2D normal, Texture2D hover = null)
            {
                style.border = SliceBorder();
                style.overflow = new RectOffset(Padding, Padding, Padding, Padding);
                style.normal.background = style.active.background = style.focused.background = normal;
                style.hover.background = hover != null ? hover : normal;
            }

            private float Distance(float x, float y, float core)
            {
                float dx = Mathf.Max(Mathf.Abs(x) - core, 0f);
                float dy = Mathf.Max(Mathf.Abs(y) - core, 0f);
                return Mathf.Sqrt(dx * dx + dy * dy) - radius;
            }

            internal Color Sample(float x, float y, Color? fill, bool gradient)
            {
                float core = offsetY + 4f;
                // Texture rows run bottom to top. Positive offsetY casts the shadow downward.
                float distance = Distance(x, y + offsetY, core);
                float fade = Mathf.Clamp01((blur - distance) / (blur + offsetY));
                float shadow = opacity * fade * fade;
                if (!fill.HasValue) return new Color(0f, 0f, 0f, shadow);

                float edge = Distance(x, y, core);
                float coverage = Mathf.Clamp01(0.5f - edge);
                if (coverage == 0f) return new Color(0f, 0f, 0f, shadow);
                Color face = fill.Value;
                float height = Mathf.Clamp01(0.5f + y / (2f * (core + radius)));
                if (gradient)
                    face = Color.Lerp(new Color(0.055f, 0.058f, 0.070f, 1f),
                        new Color(0.102f, 0.106f, 0.121f, 1f), Mathf.SmoothStep(0f, 1f, height));
                float rim = Mathf.Clamp01(edge + 1.5f);
                face = Color.Lerp(face, new Color(1f, 1f, 1f, face.a), 0.08f * rim * height);
                // An exterior shadow must not tint the translucent face. Mix only at the antialiased edge.
                float faceAlpha = face.a * coverage;
                float alpha = faceAlpha + shadow * (1f - coverage);
                float weight = alpha > 0f ? faceAlpha / alpha : 0f;
                return new Color(face.r * weight, face.g * weight, face.b * weight, alpha);
            }

            internal Texture2D CreateTexture(string name, Color? fill, bool gradient = false)
            {
                int half = Padding + radius + offsetY + 4;
                int size = half * 2;
                var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
                {
                    name = name,
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp,
                    hideFlags = HideFlags.HideAndDontSave
                };
                var pixels = new Color32[size * size];
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                    pixels[y * size + x] = Sample(x + 0.5f - half, y + 0.5f - half, fill, gradient);
                texture.SetPixels32(pixels);
                texture.Apply(false, true);
                return texture;
            }
        }

        internal struct Scope
        {
            private readonly GUISkin previousSkin;
            private readonly Color previousContent;
            private readonly Color previousBackground;

            internal Scope(GUISkin skin, Color content, Color background)
            {
                previousSkin = skin;
                previousContent = content;
                previousBackground = background;
            }

            internal void Dispose()
            {
                GUI.skin = previousSkin;
                GUI.contentColor = previousContent;
                GUI.backgroundColor = previousBackground;
            }
        }
    }
}
