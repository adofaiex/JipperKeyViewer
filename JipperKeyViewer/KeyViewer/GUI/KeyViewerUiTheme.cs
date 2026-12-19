using System.Collections.Generic;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer
{
    /// <summary>Scoped skin and colours for the settings panel and FreeMake window.
    /// The clone preserves the loader's font metrics while applying a consistent graphite control palette.</summary>
    internal static class KeyViewerUiTheme
    {
        internal static readonly Color Canvas = new Color(0.063f, 0.066f, 0.078f, 1f);
        internal static readonly Color Window = new Color(0.055f, 0.058f, 0.069f, 0.985f);
        internal static readonly Color Panel = new Color(0.086f, 0.090f, 0.105f, 1f);
        internal static readonly Color Control = new Color(0.129f, 0.141f, 0.161f, 1f);
        internal static readonly Color Text = new Color(0.949f, 0.961f, 0.980f, 1f);
        internal static readonly Color Muted = new Color(0.639f, 0.659f, 0.722f, 1f);
        internal static readonly Color Accent = new Color(0.929f, 0.949f, 0.980f, 1f);
        internal static readonly Color Selection = new Color(0.200f, 0.212f, 0.251f, 1f);
        internal static readonly Color Danger = new Color(0.710f, 0.239f, 0.267f, 1f);
        private static readonly Color Highlight = Accent;
        internal const float WindowRadius = 18f;

        private static GUISkin cachedSkin;
        private static GUISkin sourceSkin;
        private static GUISkin themedSkin;
        private static Font cachedFont;
        private static GUIStyle profileStyle;
        private static GUIStyle pageTitleStyle;
        private static GUIStyle settingsTitleStyle;
        private static GUIStyle navStyle;
        private static GUIStyle navSelectedStyle;
        private static GUIStyle navTextStyle;
        private static GUIStyle navSelectedTextStyle;
        private static GUIStyle navDisclosureStyle;
        private static GUIStyle subNavStyle;
        private static GUIStyle subNavSelectedStyle;
        private static GUIStyle foldoutStyle;
        private static GUIStyle editorPanelStyle;
        private static GUIStyle editorCanvasStyle;
        private static GUIStyle editorToolbarStyle;
        private static GUIStyle editorToolbarButtonStyle;
        private static GUIStyle editorToolButtonStyle;
        private static GUIStyle editorSectionTitleStyle;
        private static GUIStyle editorMutedStyle;
        private static GUIStyle editorLayerStyle;
        private static GUIStyle editorLayerSelectedStyle;
        private static GUIStyle editorFooterStyle;
        private static GUIStyle navRailStyle;
        private static GUIStyle contentCardStyle;
        private static GUIStyle sliderStyle;
        private static GUIStyle sliderThumbStyle;
        private static GUIStyle toggleLayoutStyle;
        private static GUIStyle toggleLabelStyle;
        private static GUIStyle toggleHoverStyle;
        private static GUIStyle sliderLayoutStyle;
        private static GUIStyle segmentLabelStyle;
        private static GUIStyle segmentIdleStyle;
        private static GUIStyle segmentHoverStyle;
        private static GUIStyle segmentSelectedStyle;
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
        private static Texture2D editorPanelTexture;
        private static Texture2D editorCanvasTexture;
        private static Texture2D editorToolbarTexture;
        private static Texture2D editorSelectedTexture;
        private static Texture2D windowTexture;
        private static Texture2D windowShadowTexture;
        private static Texture2D contentCardTexture;
        private static Texture2D navIdleTexture;
        private static Texture2D navHoverTexture;
        private static Texture2D navSelectedTexture;
        private static Texture2D navRailTexture;
        private static Texture2D scrollbarTrackTexture;
        private static Texture2D scrollbarThumbTexture;
        private static Texture2D scrollbarThumbHoverTexture;
        private static Texture2D scrollbarThumbActiveTexture;
        private static GUIStyle windowShadowStyle;
        private static readonly Dictionary<int, float> switchProgress = new Dictionary<int, float>();
        private static readonly Dictionary<int, Vector2> sliderDragStart = new Dictionary<int, Vector2>();
        private static readonly Dictionary<int, float> sliderHoverProgress = new Dictionary<int, float>();
        private static readonly Dictionary<int, Vector2> segmentSelectionProgress = new Dictionary<int, Vector2>();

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

        internal static GUIStyle NavStyle
        {
            get { EnsureStyles(); return navStyle; }
        }

        internal static GUIStyle NavSelectedStyle
        {
            get { EnsureStyles(); return navSelectedStyle; }
        }

        internal static GUIStyle NavTextStyle { get { EnsureStyles(); return navTextStyle; } }
        internal static GUIStyle NavSelectedTextStyle { get { EnsureStyles(); return navSelectedTextStyle; } }
        internal static GUIStyle NavDisclosureStyle { get { EnsureStyles(); return navDisclosureStyle; } }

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
        internal static GUIStyle EditorToolbarStyle { get { EnsureStyles(); return editorToolbarStyle; } }
        internal static GUIStyle EditorToolbarButtonStyle { get { EnsureStyles(); return editorToolbarButtonStyle; } }
        internal static GUIStyle EditorToolButtonStyle { get { EnsureStyles(); return editorToolButtonStyle; } }
        internal static GUIStyle EditorSectionTitleStyle { get { EnsureStyles(); return editorSectionTitleStyle; } }
        internal static GUIStyle EditorMutedStyle { get { EnsureStyles(); return editorMutedStyle; } }
        internal static GUIStyle EditorLayerStyle { get { EnsureStyles(); return editorLayerStyle; } }
        internal static GUIStyle EditorLayerSelectedStyle { get { EnsureStyles(); return editorLayerSelectedStyle; } }
        internal static GUIStyle EditorFooterStyle { get { EnsureStyles(); return editorFooterStyle; } }
        internal static GUIStyle NavRailStyle { get { EnsureStyles(); return navRailStyle; } }
        internal static GUIStyle ContentCardStyle { get { EnsureStyles(); return contentCardStyle; } }
        internal static void DrawWindowShadow(Rect rect)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (windowShadowTexture == null)
            {
                windowShadowTexture = CreateShadowTexture(96, 96);
                windowShadowStyle = new GUIStyle
                {
                    border = new RectOffset(48, 48, 48, 48),
                    overflow = new RectOffset(4, 4, 5, 8),
                    margin = new RectOffset(0, 0, 0, 0)
                };
                windowShadowStyle.normal.background = windowShadowTexture;
            }
            windowShadowStyle.Draw(new Rect(rect.x - 26f, rect.y - 18f, rect.width + 52f, rect.height + 44f),
                false, false, false, false);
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

        internal static bool Switch(bool value, string label, params GUILayoutOption[] options)
        {
            EnsureStyles();
            Rect row = GUILayoutUtility.GetRect(new GUIContent(label ?? string.Empty), toggleLayoutStyle, options);
            int controlId = GUIUtility.GetControlID(FocusType.Passive, row);
            bool nextValue = GUI.Toggle(row, value, GUIContent.none, toggleLayoutStyle);
            Event current = Event.current;
            if (current == null || current.type != EventType.Repaint) return nextValue;

            float target = nextValue ? 1f : 0f;
            if (!switchProgress.TryGetValue(controlId, out float progress)) progress = target;
            progress = Mathf.MoveTowards(progress, target, Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f) / 0.12f);
            switchProgress[controlId] = progress;
            bool hovered = GUI.enabled && row.Contains(current.mousePosition);
            bool compact = row.width < 116f;
            float eased = Mathf.SmoothStep(0f, 1f, progress);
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
                    Texture background = nextValue ? segmentSelectedTexture
                        : hovered ? segmentHoverTexture : segmentIdleTexture;
                    GUI.DrawTexture(row, background, ScaleMode.StretchToFill, true, 0f, Color.white, 0f, 8);
                    toggleLabelStyle.fontSize = 10;
                    toggleLabelStyle.alignment = TextAnchor.MiddleCenter;
                    toggleLabelStyle.normal.textColor = nextValue || hovered ? Text : Muted;
                    GUI.Label(text, label ?? string.Empty, toggleLabelStyle);
                    float indicatorAlpha = Mathf.Max(nextValue ? eased : 0f, hovered ? 0.55f : 0f);
                    if (indicatorAlpha > 0.001f)
                        DrawTintedTexture(new Rect(row.x + 10f, row.yMax - 2f, Mathf.Max(0f, row.width - 20f), 2f),
                            Texture2D.whiteTexture, new Color(Accent.r, Accent.g, Accent.b, indicatorAlpha));
                }
                else
                {
                    if (hovered) toggleHoverStyle.Draw(row, false, true, false, false);
                    toggleLabelStyle.fontSize = 13;
                    toggleLabelStyle.alignment = TextAnchor.MiddleLeft;
                    toggleLabelStyle.normal.textColor = Text;
                    GUI.Label(text, label ?? string.Empty, toggleLabelStyle);

                    Color trackColor = Color.Lerp(new Color(0.20f, 0.21f, 0.25f, 1f), Accent, eased);
                    if (hovered) trackColor = Color.Lerp(trackColor, Color.white, 0.08f);
                    DrawTintedTexture(track, switchTrackShape, trackColor);
                    float thumbSize = trackHeight - 6f;
                    float thumbX = Mathf.Lerp(track.x + 3f, track.xMax - thumbSize - 3f, eased);
                    Rect thumb = new Rect(thumbX, track.center.y - thumbSize * 0.5f, thumbSize, thumbSize);
                    Color thumbColor = Color.Lerp(new Color(0.66f, 0.68f, 0.72f, 1f), Window, eased);
                    DrawTintedTexture(thumb, switchThumbShape, thumbColor);
                }
            }
            finally
            {
                GUI.color = previousColor;
            }
            return nextValue;
        }

        internal static float HorizontalSlider(float value, float min, float max, params GUILayoutOption[] options)
        {
            EnsureStyles();
            Rect area = GUILayoutUtility.GetRect(GUIContent.none, sliderLayoutStyle, options);
            if (Event.current == null || max <= min || area.width <= 0f) return value;

            const float thumbSize = 14f;
            float left = area.x + thumbSize * 0.5f;
            float right = area.xMax - thumbSize * 0.5f;
            float span = Mathf.Max(1f, right - left);
            float normalized = Mathf.Clamp01((value - min) / (max - min));
            int controlId = GUIUtility.GetControlID(FocusType.Keyboard, area);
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
                            if (current.keyCode == KeyCode.LeftArrow || current.keyCode == KeyCode.DownArrow) normalized -= 0.01f;
                            else if (current.keyCode == KeyCode.RightArrow || current.keyCode == KeyCode.UpArrow) normalized += 0.01f;
                            else if (current.keyCode == KeyCode.PageDown) normalized -= 0.1f;
                            else if (current.keyCode == KeyCode.PageUp) normalized += 0.1f;
                            else if (current.keyCode == KeyCode.Home) normalized = 0f;
                            else if (current.keyCode == KeyCode.End) normalized = 1f;
                            else break;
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
                if (!sliderHoverProgress.TryGetValue(controlId, out float hover)) hover = hovered ? 1f : 0f;
                hover = Mathf.MoveTowards(hover, hovered || dragging ? 1f : 0f,
                    Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f) / 0.12f);
                sliderHoverProgress[controlId] = hover;

                float center = left + span * normalized;
                float centerY = area.center.y;
                DrawSliderCapsule(new Rect(left, centerY - 2f, right - left, 4f),
                    new Color(1f, 1f, 1f, Mathf.Lerp(0.16f, 0.28f, hover)));
                DrawSliderCapsule(new Rect(left, centerY - 2f, center - left, 4f), Accent);
                float drawnThumb = Mathf.Lerp(thumbSize, 16f, hover);
                Rect thumb = new Rect(center - drawnThumb * 0.5f, centerY - drawnThumb * 0.5f, drawnThumb, drawnThumb);
                DrawTintedTexture(thumb, sliderCircleShape, Accent);
                float dotSize = dragging ? 4f : 5f;
                Rect dot = new Rect(center - dotSize * 0.5f, centerY - dotSize * 0.5f, dotSize, dotSize);
                DrawTintedTexture(dot, sliderCircleShape, new Color(0.16f, 0.17f, 0.20f, 1f));
            }
            return min + normalized * (max - min);
        }

        internal static int SelectionGrid(int selected, string[] labels, int columns, params GUILayoutOption[] options)
        {
            EnsureStyles();
            if (labels == null || labels.Length == 0) return -1;
            columns = Mathf.Clamp(columns, 1, labels.Length);
            int rows = Mathf.CeilToInt(labels.Length / (float)columns);
            const float rowHeight = 28f;
            const float rowGap = 4f;
            float totalHeight = rows * rowHeight + Mathf.Max(0, rows - 1) * rowGap;
            Rect area = GUILayoutUtility.GetRect(GUIContent.none, segmentLabelStyle,
                GUILayout.ExpandWidth(true), GUILayout.MinHeight(totalHeight));
            int controlId = GUIUtility.GetControlID(FocusType.Keyboard, area);
            int next = selected >= 0 && selected < labels.Length ? selected : -1;
            Event current = Event.current;
            if (GUI.enabled && current != null)
            {
                if (current.type == EventType.MouseDown && current.button == 0 && area.Contains(current.mousePosition))
                {
                    int column = Mathf.Clamp(Mathf.FloorToInt((current.mousePosition.x - area.x)
                        / Mathf.Max(1f, area.width / columns)), 0, columns - 1);
                    int row = Mathf.Clamp(Mathf.FloorToInt((current.mousePosition.y - area.y) / (rowHeight + rowGap)), 0, rows - 1);
                    int hit = row * columns + column;
                    if (hit < labels.Length)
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

            float cellWidth = (area.width - (columns - 1) * rowGap) / columns;
            float selectedX = 0f;
            float selectedWidth = 0f;
            for (int index = 0; index < labels.Length; index++)
            {
                int row = index / columns;
                int column = index % columns;
                Rect cell = new Rect(area.x + column * (cellWidth + rowGap),
                    area.y + row * (rowHeight + rowGap), cellWidth, rowHeight);
                bool isSelected = index == next;
                bool hovered = GUI.enabled && cell.Contains(current != null ? current.mousePosition : Vector2.zero);
                GUIStyle style = isSelected ? segmentSelectedStyle : hovered ? segmentHoverStyle : segmentIdleStyle;
                style.Draw(cell, new GUIContent(labels[index] ?? string.Empty), hovered, isSelected, isSelected,
                    GUIUtility.keyboardControl == controlId);
                if (isSelected)
                {
                    selectedX = cell.x + 10f;
                    selectedWidth = Mathf.Max(0f, cell.width - 20f);
                }
            }

            if (selectedWidth > 0f && current != null && current.type == EventType.Repaint)
            {
                if (!segmentSelectionProgress.TryGetValue(controlId, out Vector2 indicator))
                    indicator = new Vector2(selectedX, selectedWidth);
                float amount = 1f - Mathf.Exp(-18f * Mathf.Clamp(Time.unscaledDeltaTime, 0f, 0.05f));
                indicator.x = Mathf.Lerp(indicator.x, selectedX, amount);
                indicator.y = Mathf.Lerp(indicator.y, selectedWidth, amount);
                segmentSelectionProgress[controlId] = indicator;
                DrawTintedTexture(new Rect(indicator.x, area.yMax - 2f, indicator.y, 2f),
                    Texture2D.whiteTexture, Accent);
            }
            return next;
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
            float cap = Mathf.Min(rect.height, rect.width * 0.5f);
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

            sourceSkin = currentSkin;
            themedSkin = UnityEngine.Object.Instantiate(currentSkin);
            themedSkin.name = "JKV settings theme";
            themedSkin.hideFlags = HideFlags.HideAndDontSave;
            if (contentCardTexture == null) contentCardTexture = CreatePanel3DTexture(64, 18f);
            GUIStyle box = themedSkin.box;
            box.normal.background = contentCardTexture;
            box.hover.background = box.normal.background;
            box.active.background = box.normal.background;
            box.padding = new RectOffset(12, 12, 8, 8);
            box.border = new RectOffset(16, 16, 16, 16);

            GUIStyle window = themedSkin.window;
            window.normal.background = windowTexture ?? (windowTexture = CreateRoundedTexture(64, 64, WindowRadius, Window));
            window.focused.background = window.normal.background;
            window.normal.textColor = window.focused.textColor = Text;
            window.padding = new RectOffset(16, 16, 18, 16);
            window.border = new RectOffset(18, 18, 18, 18);

            GUIStyle button = themedSkin.button;
            button.normal.background = buttonTexture ?? (buttonTexture = CreateRoundedTexture(32, 32, 9f, Control));
            button.hover.background = buttonHoverTexture ?? (buttonHoverTexture = CreateRoundedTexture(32, 32, 9f,
                new Color(0.180f, 0.188f, 0.212f, 1f)));
            button.active.background = buttonActiveTexture ?? (buttonActiveTexture = CreateRoundedTexture(32, 32, 9f,
                new Color(0.150f, 0.160f, 0.184f, 1f)));
            buttonSelectedTexture ??= CreateSelectionTexture(Selection, Highlight);
            buttonSelectedHoverTexture ??= CreateSelectionTexture(new Color(0.23f, 0.24f, 0.28f, 1f), Highlight);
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
                new Color(0.075f, 0.086f, 0.108f, 1f)));
            field.hover.background = fieldHoverTexture ?? (fieldHoverTexture = CreateRoundedTexture(32, 32, 6f,
                new Color(0.095f, 0.112f, 0.140f, 1f)));
            field.focused.background = field.hover.background;
            field.normal.textColor = field.hover.textColor = field.focused.textColor = Text;
            field.padding = new RectOffset(9, 9, 5, 5);
            field.border = new RectOffset(7, 7, 7, 7);
            ConfigureScrollbars(themedSkin);

            themedSkin.label.normal.textColor = Text;
            themedSkin.label.richText = true;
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
                && editorPanelStyle != null && editorLayerSelectedStyle != null
                && navSelectedStyle != null && navTextStyle != null
                && navSelectedTextStyle != null && navDisclosureStyle != null
                && subNavSelectedStyle != null
                && contentCardStyle != null && toggleLayoutStyle != null
                && toggleLabelStyle != null && sliderLayoutStyle != null
                && segmentLabelStyle != null && segmentIdleStyle != null
                && segmentHoverStyle != null && segmentSelectedStyle != null)
                return;

            cachedSkin = GUI.skin;
            cachedFont = GUI.skin.font;

            if (editorPanelTexture == null)
                editorPanelTexture = CreateRoundedTexture(64, 64, 12f, Panel);
            if (editorCanvasTexture == null)
                editorCanvasTexture = CreateRoundedTexture(64, 64, 12f, Canvas);
            if (editorToolbarTexture == null)
                editorToolbarTexture = CreateRoundedTexture(64, 64, 12f, Window);
            if (editorSelectedTexture == null)
                editorSelectedTexture = CreateSelectionTexture(Selection, Highlight);
            if (navIdleTexture == null) navIdleTexture = CreateRoundedTexture(64, 64, 12f, new Color(1f, 1f, 1f, 0f));
            if (navHoverTexture == null) navHoverTexture = CreateRoundedTexture(64, 64, 12f, new Color(1f, 1f, 1f, 0.07f));
            if (navSelectedTexture == null)
                navSelectedTexture = CreateRoundedTexture(64, 64, 12f, new Color(1f, 1f, 1f, 0.08f));
            if (navRailTexture == null)
                navRailTexture = CreateRoundedTexture(64, 64, 16f, new Color(0.065f, 0.072f, 0.086f, 0.98f));
            if (segmentIdleTexture == null)
                segmentIdleTexture = CreateRoundedTexture(64, 32, 8f, new Color(0.13f, 0.14f, 0.16f, 0.92f));
            if (segmentHoverTexture == null)
                segmentHoverTexture = CreateRoundedTexture(64, 32, 8f, new Color(0.17f, 0.18f, 0.20f, 1f));
            if (segmentSelectedTexture == null)
                segmentSelectedTexture = CreateRoundedTexture(64, 32, 8f, new Color(0.20f, 0.21f, 0.24f, 1f));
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
                fontSize = 30,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip
            };
            settingsTitleStyle.normal.textColor = Text;

            navRailStyle = new GUIStyle
            {
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0),
                border = new RectOffset(16, 16, 16, 16)
            };
            navRailStyle.normal.background = navRailTexture;

            contentCardStyle = new GUIStyle
            {
                border = new RectOffset(18, 18, 18, 18),
                padding = new RectOffset(18, 18, 12, 14),
                overflow = new RectOffset(4, 4, 4, 5),
                margin = new RectOffset(0, 0, 0, 0)
            };
            contentCardStyle.normal.background = contentCardTexture;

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
                fontSize = 12,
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
            segmentHoverStyle = new GUIStyle(segmentIdleStyle);
            segmentHoverStyle.normal.background = segmentHoverTexture;
            segmentSelectedStyle = new GUIStyle(segmentIdleStyle);
            segmentSelectedStyle.normal.background = segmentSelectedTexture;
            segmentSelectedStyle.hover.background = segmentSelectedTexture;
            segmentSelectedStyle.active.background = segmentSelectedTexture;
            segmentSelectedStyle.onNormal.background = segmentSelectedTexture;
            segmentSelectedStyle.onHover.background = segmentSelectedTexture;
            segmentSelectedStyle.normal.textColor = segmentSelectedStyle.hover.textColor = Text;
            segmentSelectedStyle.focused.textColor = Text;
            toggleHoverStyle = new GUIStyle
            {
                border = new RectOffset(12, 12, 12, 12),
                margin = new RectOffset(0, 0, 0, 0)
            };
            toggleHoverStyle.normal.background = navHoverTexture;
            sliderLayoutStyle = new GUIStyle(GUI.skin.horizontalSlider)
            {
                fixedHeight = 24f,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(4, 4, 2, 2),
                stretchWidth = true
            };

            navStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 15,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(12, 8, 5, 5)
            };
            navStyle.normal.textColor = Muted;
            navStyle.normal.background = navIdleTexture;
            navStyle.hover.background = navHoverTexture;
            navStyle.active.background = navHoverTexture;
            navStyle.focused.background = navHoverTexture;
            navStyle.hover.textColor = Text;
            navStyle.active.textColor = Text;
            navStyle.focused.textColor = Text;
            navSelectedStyle = new GUIStyle(navStyle);
            navSelectedStyle.normal.background = navSelectedTexture;
            navSelectedStyle.hover.background = navSelectedTexture;
            navSelectedStyle.active.background = navSelectedTexture;
            navSelectedStyle.focused.background = navSelectedTexture;
            navSelectedStyle.normal.textColor = Text;
            navSelectedStyle.hover.textColor = Text;
            navSelectedStyle.active.textColor = Text;
            navSelectedStyle.focused.textColor = Text;

            navTextStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 15,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            navTextStyle.normal.textColor = Muted;
            navTextStyle.hover.textColor = Text;
            navSelectedTextStyle = new GUIStyle(navTextStyle);
            navSelectedTextStyle.normal.textColor = Text;
            navSelectedTextStyle.hover.textColor = Text;
            navDisclosureStyle = new GUIStyle(navTextStyle)
            {
                alignment = TextAnchor.MiddleCenter,
                fontSize = 13
            };
            navDisclosureStyle.normal.textColor = Muted;
            navDisclosureStyle.hover.textColor = Text;

            subNavStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 12,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(8, 6, 3, 3),
                margin = new RectOffset(1, 2, 1, 1)
            };
            subNavStyle.normal.background = navIdleTexture;
            subNavStyle.hover.background = navHoverTexture;
            subNavStyle.active.background = navHoverTexture;
            subNavStyle.focused.background = navHoverTexture;
            subNavStyle.normal.textColor = Muted;
            subNavStyle.hover.textColor = Text;
            subNavStyle.active.textColor = Text;
            subNavStyle.focused.textColor = Text;
            subNavSelectedStyle = new GUIStyle(subNavStyle);
            subNavSelectedStyle.normal.background = navHoverTexture;
            subNavSelectedStyle.hover.background = navHoverTexture;
            subNavSelectedStyle.active.background = navHoverTexture;
            subNavSelectedStyle.focused.background = navHoverTexture;
            subNavSelectedStyle.normal.textColor = Text;
            subNavSelectedStyle.hover.textColor = Text;
            subNavSelectedStyle.active.textColor = Accent;
            subNavSelectedStyle.focused.textColor = Text;

            foldoutStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(8, 8, 5, 5)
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

            editorToolbarStyle = new GUIStyle(editorPanelStyle)
            {
                padding = new RectOffset(9, 9, 7, 7),
                margin = new RectOffset(2, 2, 2, 7)
            };
            editorToolbarStyle.normal.background = editorToolbarTexture;

            editorToolbarButtonStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleCenter,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(8, 8, 4, 4),
                margin = new RectOffset(2, 2, 1, 1)
            };
            editorToolButtonStyle = new GUIStyle(editorToolbarButtonStyle)
            {
                fontSize = 11,
                wordWrap = true,
                padding = new RectOffset(4, 4, 4, 4)
            };

            editorSectionTitleStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 12,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false
            };
            editorSectionTitleStyle.normal.textColor = Text;

            editorMutedStyle = new GUIStyle(GUI.skin.label)
            {
                fontSize = 10,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = true
            };
            editorMutedStyle.normal.textColor = Muted;

            editorLayerStyle = new GUIStyle(GUI.skin.button)
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = false,
                padding = new RectOffset(9, 7, 5, 5),
                margin = new RectOffset(1, 1, 1, 1)
            };
            editorLayerStyle.normal.textColor = Muted;
            editorLayerStyle.hover.textColor = Text;
            editorLayerStyle.active.textColor = Text;
            editorLayerStyle.focused.textColor = Text;

            editorLayerSelectedStyle = new GUIStyle(editorLayerStyle);
            editorLayerSelectedStyle.normal.background = editorSelectedTexture;
            editorLayerSelectedStyle.hover.background = editorSelectedTexture;
            editorLayerSelectedStyle.active.background = editorSelectedTexture;
            editorLayerSelectedStyle.focused.background = editorSelectedTexture;
            editorLayerSelectedStyle.normal.textColor = Text;

            editorFooterStyle = new GUIStyle(GUI.skin.box)
            {
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(9, 9, 3, 3),
                margin = new RectOffset(2, 2, 5, 1)
            };
            editorFooterStyle.normal.background = editorPanelTexture;
            editorFooterStyle.hover.background = editorPanelTexture;
            editorFooterStyle.active.background = editorPanelTexture;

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

        private static Texture2D CreateRoundedTexture(int width, int height, float radius, Color color)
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
                pixels[y * width + x] = new Color(color.r, color.g, color.b, color.a * alpha);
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

        private static Texture2D CreateShadowTexture(int size, int centerAlpha)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "JKV UI window shadow",
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[size * size];
            float center = (size - 1f) * 0.5f;
            float reach = center - 8f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(Mathf.Abs(x + 0.5f - center) - reach * 0.70f, 0f) / (reach * 0.30f);
                float dy = Mathf.Max(Mathf.Abs(y + 0.5f - center) - reach * 0.70f, 0f) / (reach * 0.30f);
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                byte alpha = (byte)(Mathf.Clamp01(1f - distance) * centerAlpha);
                pixels[y * size + x] = new Color32(0, 0, 0, alpha);
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
        }

        private static Texture2D CreatePanel3DTexture(int size, float radius)
        {
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                name = "JKV UI raised settings card",
                filterMode = FilterMode.Bilinear,
                hideFlags = HideFlags.HideAndDontSave
            };
            var pixels = new Color32[size * size];
            float edge = 0.75f;
            for (int y = 0; y < size; y++)
            for (int x = 0; x < size; x++)
            {
                float dx = Mathf.Max(Mathf.Max(radius - x - 0.5f, 0f), x + 0.5f - (size - radius));
                float dy = Mathf.Max(Mathf.Max(radius - y - 0.5f, 0f), y + 0.5f - (size - radius));
                float distance = Mathf.Sqrt(dx * dx + dy * dy);
                float alpha = Mathf.Clamp01((radius + edge - distance) / edge);
                float t = (float)y / (size - 1);
                Color color = Color.Lerp(new Color(0.055f, 0.058f, 0.070f, 1f),
                    new Color(0.102f, 0.106f, 0.121f, 1f), Mathf.SmoothStep(0f, 1f, t));
                if (y == size - 2) color = new Color(1f, 1f, 1f, 0.06f);
                if (y == 0) color = new Color(0.012f, 0.014f, 0.018f, 1f);
                color.a *= alpha;
                pixels[y * size + x] = color;
            }
            texture.SetPixels32(pixels);
            texture.Apply(false, true);
            return texture;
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
