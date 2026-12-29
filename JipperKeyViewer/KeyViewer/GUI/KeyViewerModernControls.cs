using UnityEngine;

namespace JipperKeyViewer.KeyViewer
{
    internal static partial class KeyViewerUiTheme
    {
        internal static GUIStyle Row, RowTitle, Description, Caption, PrimaryButton, DangerButton, TabOn, TabOff;
        private static readonly Texture2D[] menuIcons = new Texture2D[6];
        private static readonly Texture2D[] chevrons = new Texture2D[13];
        internal static GUIStyle SmallTitle, EditorFieldLabel, LayerLabel, LayerLabelSelected, DisclosureTitle, Dropdown;
        internal static GUIStyle QuietTitle, ProfileListItem;
        private static Texture2D bodyTexture, canvasBodyTexture, primaryTexture, primaryHoverTexture, primaryPressedTexture;
        private static Texture2D dangerTexture, dangerHoverTexture, hoverRowTexture;
        private static Texture2D profileSelectedTexture, quietHoverTexture;

        private static GUIStyle LabelStyle(int size, Color color, bool bold = false, bool wrap = false)
        {
            var style = new GUIStyle(GUI.skin.label)
            {
                fontSize = size,
                fontStyle = bold ? FontStyle.Bold : FontStyle.Normal,
                alignment = TextAnchor.MiddleLeft,
                clipping = TextClipping.Clip,
                wordWrap = wrap,
                padding = new RectOffset(0, 0, 0, 0),
                margin = new RectOffset(0, 0, 0, 0)
            };
            style.normal.textColor = color;
            style.hover.textColor = Text;
            return style;
        }

        private static void ConfigureModernStyles()
        {
            if (bodyTexture == null) bodyTexture = BodyShadow.CreateTexture("JKV UI content surface", new Color32(17, 20, 25, 112));
            if (canvasBodyTexture == null) canvasBodyTexture = CanvasShadow.CreateTexture("JKV UI canvas well", new Color32(9, 10, 12, 156));
            if (primaryTexture == null) primaryTexture = CreateRoundedTexture(32, 32, 9f, PrimaryAction);
            if (dangerTexture == null) dangerTexture = CreateRoundedTexture(32, 32, 9f, new Color32(73, 34, 40, 255));
            if (dangerHoverTexture == null) dangerHoverTexture = CreateRoundedTexture(32, 32, 9f, Danger);
            if (hoverRowTexture == null) hoverRowTexture = SectionShadow.CreateTexture("JKV UI hovered section", new Color32(35, 39, 47, 255));
            if (profileSelectedTexture == null)
                profileSelectedTexture = SectionShadow.CreateTexture("JKV UI selected profile", Selection);
            if (quietHoverTexture == null) quietHoverTexture = CreateRoundedTexture(32, 32, 8f, new Color32(255, 255, 255, 12));
            contentCardStyle = new GUIStyle();
            BodyShadow.ApplyTo(contentCardStyle, bodyTexture);
            canvasCardStyle = new GUIStyle();
            CanvasShadow.ApplyTo(canvasCardStyle, canvasBodyTexture);
            Row = new GUIStyle
            {
                padding = new RectOffset(14, 14, 8, 8),
                margin = new RectOffset(4, 4, 3, 3)
            };
            SectionShadow.ApplyTo(Row, editorPanelTexture, hoverRowTexture);
            RowTitle = LabelStyle(17, Text, true, true);
            DisclosureTitle = new GUIStyle(RowTitle) { padding = new RectOffset(28, 0, 0, 0) };
            QuietTitle = new GUIStyle(DisclosureTitle) { border = new RectOffset(8, 8, 8, 8) };
            QuietTitle.hover.background = quietHoverTexture;
            ProfileListItem = new GUIStyle(GUI.skin.button)
            {
                alignment = TextAnchor.MiddleLeft,
                padding = new RectOffset(12, 10, 5, 5),
                margin = new RectOffset(4, 4, 3, 3)
            };
            SectionShadow.ApplyTo(ProfileListItem, profileSelectedTexture);
            ProfileListItem.normal.background = null;
            ProfileListItem.hover.background = quietHoverTexture;
            ProfileListItem.active.background = quietHoverTexture;
            ProfileListItem.focused.background = quietHoverTexture;
            ProfileListItem.onNormal.background = ProfileListItem.onHover.background = profileSelectedTexture;
            ProfileListItem.onActive.background = ProfileListItem.onFocused.background = profileSelectedTexture;
            ProfileListItem.normal.textColor = ProfileListItem.hover.textColor = Text;
            ProfileListItem.onNormal.textColor = ProfileListItem.onHover.textColor = SelectionText;
            ProfileListItem.onActive.textColor = ProfileListItem.onFocused.textColor = SelectionText;
            Dropdown = new GUIStyle(GUI.skin.button)
            {
                fontSize = 13, alignment = TextAnchor.MiddleLeft, padding = new RectOffset(26, 4, 5, 5)
            };
            Description = LabelStyle(14, Muted, false, true);
            Caption = LabelStyle(14, Muted);
            SmallTitle = LabelStyle(28, Text, true);
            EditorFieldLabel = LabelStyle(15, Text, false, true);
            EditorFieldLabel.padding = new RectOffset(0, 4, 6, 6);
            navStyle = new GUIStyle { border = new RectOffset(12, 12, 12, 12) };
            navStyle.normal.background = navHoverTexture;
            navTextStyle = LabelStyle(18, Muted, false, true);
            navSelectedTextStyle = LabelStyle(18, Text, true, true);
            subNavStyle = LabelStyle(15, Muted, false, true);
            subNavSelectedStyle = LabelStyle(15, Text, true, true);
            LayerLabel = new GUIStyle(subNavStyle) { padding = new RectOffset(16, 6, 4, 4) };
            LayerLabelSelected = new GUIStyle(subNavSelectedStyle) { padding = new RectOffset(16, 6, 4, 4) };
            TabOn = LabelStyle(16, Text, true);
            TabOff = LabelStyle(16, Muted);
            TabOn.alignment = TabOff.alignment = TextAnchor.MiddleCenter;
            PrimaryButton = new GUIStyle(GUI.skin.button) { fontStyle = FontStyle.Bold, fontSize = 15 };
            PrimaryButton.normal.background = primaryTexture;
            if (primaryHoverTexture == null) primaryHoverTexture = CreateRoundedTexture(32, 32, 9f, PrimaryActionHover);
            if (primaryPressedTexture == null) primaryPressedTexture = CreateRoundedTexture(32, 32, 9f, PrimaryActionPressed);
            PrimaryButton.hover.background = primaryHoverTexture;
            PrimaryButton.active.background = primaryPressedTexture;
            PrimaryButton.focused.background = primaryTexture;
            PrimaryButton.normal.textColor = PrimaryButton.hover.textColor = PrimaryButton.active.textColor
                = PrimaryButton.focused.textColor = Text;
            DangerButton = new GUIStyle(GUI.skin.button) { fontSize = 14 };
            DangerButton.normal.textColor = new Color32(255, 183, 185, 255);
            DangerButton.normal.background = dangerTexture;
            DangerButton.hover.background = DangerButton.active.background = dangerHoverTexture;
        }

        internal static void ResetInteractions()
        {
            feedback.Clear();
            previousFeedback.Clear();
            feedbackFrame = -1;
            foldouts.Clear();
            previousFoldouts.Clear();
            foldoutFrame = -1;
            pressedButton = clickedButton = 0;
            hoveredTip = visibleTip = null;
            tipOpacity = 0f;
            segmentSelectionProgress.Clear();
            if (sliderDragStart.Count > 0)
            {
                if (sliderDragStart.ContainsKey(GUIUtility.hotControl)) GUIUtility.hotControl = 0;
                sliderDragStart.Clear();
            }
        }

        internal static bool Switch(bool value, string label) => SwitchWithTip(value, label, null);

        internal static bool SwitchWithTip(bool value, string label, string tip)
        {
            GUILayout.BeginHorizontal(Row);
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            KeyViewerUiTheme.Label(label, RowTitle, GUILayout.MinHeight(32f), GUILayout.ExpandWidth(true));
            if (!string.IsNullOrEmpty(tip)) KeyViewerUiTheme.Label(tip, Description);
            GUILayout.EndVertical();
            GUILayout.Space(12f);
            GUILayout.Space(56f);
            GUILayout.EndHorizontal();
            Rect hit = GUILayoutUtility.GetLastRect();
            return SwitchAt(hit, value);
        }

        internal static bool SwitchAt(Rect hit, bool value, float rightInset = 18f)
        {
            int id = GUIUtility.GetControlID(FocusType.Passive, hit);
            if (GUI.Button(hit, GUIContent.none, GUIStyle.none)) value = !value;
            if (Event.current.type == EventType.Repaint)
            {
                var track = new Rect(hit.xMax - rightInset - 40f, hit.center.y - 9f, 40f, 18f);
                Motion motion = Sample(id, GUI.enabled && hit.Contains(Event.current.mousePosition), selected: value, item: SwitchItem);
                DrawSwitchTrack(track, motion);
            }
            return value;
        }

        private static void DrawSwitchTrack(Rect track, Motion motion)
        {
            float t = motion.On;
            Color face = Color.Lerp(new Color32(58, 64, 76, 255), Accent, t);
            DrawTintedTexture(track, switchTrackShape, Color.Lerp(face, Color.white, 0.12f * motion.Hot));
            float size = 12f + 1.5f * motion.Hot;
            float x = Mathf.Lerp(track.x + 9f, track.xMax - 9f, t);
            var thumb = new Rect(x - size * 0.5f, track.center.y - size * 0.5f, size, size);
            DrawTintedTexture(thumb, switchThumbShape, Color.Lerp(Muted, Window, t));
        }

        internal static void DrawPreview(Rect area, Color fill)
        {
            if (Event.current.type != EventType.Repaint) return;
            const float radius = 6f;
            GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                GUI.color * fill, 0f, radius);
            // Keep the outline visible even when the chosen colour is fully transparent.
            GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                GUI.color * new Color(1f, 1f, 1f, 0.18f), 1f, radius);
        }

        internal static void DrawGlass(Rect area, RenderTexture backdrop)
        {
            if (backdrop != null)
                GUI.DrawTexture(area, backdrop, ScaleMode.StretchToFill, true, 0f, GUI.color, 0f, WindowRadius);
            GUI.DrawTexture(area, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                GUI.color * new Color(0.06f, 0.065f, 0.08f, backdrop != null ? 0.77f : 0.97f), 0f, WindowRadius);
        }

        internal static void DrawResizeGrip(Rect hit, bool active)
        {
            if (Event.current.type != EventType.Repaint) return;
            bool highlight = active || hit.Contains(Event.current.mousePosition);
            float hot = Sample(ResizeGrip, highlight).Hot;
            Color color = GUI.color * Color.Lerp(Muted, Accent, hot);
            const float dot = 2.5f, step = 5f;
            // Keep the marks inside the rounded corner and the narrower FreeMake hit area.
            float inset = Mathf.Min(WindowRadius * 0.5f + dot, Mathf.Min(hit.width, hit.height) - 2f * step);
            for (int row = 0; row < 3; row++)
            for (int column = 0; column < 3 - row; column++)
            {
                var mark = new Rect(hit.xMax - inset - column * step, hit.yMax - inset - row * step, dot, dot);
                GUI.DrawTexture(mark, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f, color, 0f, dot * 0.5f);
            }
        }

        internal static void DrawAccent(Rect rect) => DrawTintedTexture(rect, Texture2D.whiteTexture, Accent);

        internal static void DrawSelectionAccent(Rect rect)
            => DrawTintedTexture(rect, Texture2D.whiteTexture, SelectionAccent);

        internal static void DrawChevron(Vector2 center, float progress)
        {
            if (Event.current.type != EventType.Repaint) return;
            // Rotate the strokes in icon coordinates. IMGUI pivot transforms also pick up the
            // window scale and its scroll offset, which can displace the arrow into another row.
            int frame = Mathf.RoundToInt(Mathf.Clamp01(progress) * (chevrons.Length - 1));
            if (chevrons[frame] == null)
                chevrons[frame] = MakeIcon(-1, frame * Mathf.PI * 0.5f / (chevrons.Length - 1));
            DrawTintedTexture(new Rect(center.x - 7f, center.y - 7f, 14f, 14f), chevrons[frame], Muted);
        }

        internal static void DrawMenuIcon(int category, Rect rect, bool active)
        {
            if (Event.current.type != EventType.Repaint) return;
            if (menuIcons[category] == null) menuIcons[category] = MakeIcon(category);
            DrawTintedTexture(rect, menuIcons[category], active ? Text : Muted);
        }

        // Rasterize at 3x to retain rounded strokes under the window scale.
        private static Texture2D MakeIcon(int category, float angle = 0f)
        {
            const int size = 72;
            var pixels = new Color32[size * size];
            void Line(float a, float b, float c, float d, float stroke = 1f)
                => DrawTextureLine(pixels, size, size, a * 3f, size - b * 3f, c * 3f, size - d * 3f, stroke * 3f, Color.white);
            void Box(float x, float y, float w, float h)
            {
                Line(x, y, x + w, y);
                Line(x + w, y, x + w, y + h);
                Line(x + w, y + h, x, y + h);
                Line(x, y + h, x, y);
            }
            void Circle(float x, float y, float radius)
            {
                for (int i = 0; i < 32; i++)
                {
                    float a = i * Mathf.PI / 16f, b = (i + 1) * Mathf.PI / 16f;
                    Line(x + radius * Mathf.Cos(a), y + radius * Mathf.Sin(a),
                        x + radius * Mathf.Cos(b), y + radius * Mathf.Sin(b));
                }
            }
            switch (category)
            {
                case -1:
                    float cos = Mathf.Cos(angle), sin = Mathf.Sin(angle);
                    float tipX = 12f + 3.5f * cos, tipY = 12f + 3.5f * sin;
                    float backX = 12f - 3.5f * cos, backY = 12f - 3.5f * sin;
                    Line(backX + 7f * sin, backY - 7f * cos, tipX, tipY, 2f);
                    Line(tipX, tipY, backX - 7f * sin, backY + 7f * cos, 2f);
                    break;
                case 0:
                    for (int i = 0; i < 3; i++)
                    {
                        float x = i == 1 ? 16 : 8, y = 5 + 7 * i;
                        Line(3, y, x - 2, y); Circle(x, y, 2); Line(x + 2, y, 21, y);
                    }
                    break;
                case 1:
                    Box(3, 3, 18, 18); Line(3, 9, 21, 9); Line(10, 9, 10, 21);
                    break;
                case 2:
                    Box(2, 4, 20, 13); Line(12, 17, 12, 21); Line(8, 21, 16, 21);
                    break;
                case 3:
                    Line(6, 4, 6, 13, 1.6f); Line(12, 9, 12, 20, 1.6f); Line(18, 3, 18, 9, 1.6f);
                    Line(6, 18, 6, 19); Line(18, 14, 18, 16);
                    break;
                case 4:
                    Box(2, 5, 20, 14);
                    for (int x = 6; x <= 18; x += 4) { Line(x, 9, x + 0.2f, 9); Line(x, 12, x + 0.2f, 12); }
                    Line(8, 15.5f, 16, 15.5f);
                    break;
                case 5:
                    Circle(12, 12, 10); Circle(8, 10, 1); Circle(14, 7, 1); Circle(17, 13, 1); Circle(10, 16, 1);
                    break;
            }
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, true)
                { name = "JKV menu icon", hideFlags = HideFlags.HideAndDontSave, filterMode = FilterMode.Trilinear };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            return texture;
        }
    }
}
