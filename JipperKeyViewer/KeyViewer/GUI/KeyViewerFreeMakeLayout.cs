using System;
using System.Collections.Generic;
using UnityEngine;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private enum EditorToolStrip { None, Presets, Arrange }
        private EditorToolStrip visibleTools;
        private float toolsProgress, inspectorProgress = 1f;
        private int inspectorNode, inspectorCount;
        private EditorToolStrip RequestedTools => fmPresetStripOpen ? EditorToolStrip.Presets
            : fmArrangeStripOpen ? EditorToolStrip.Arrange : EditorToolStrip.None;

        private void AdvanceEditorMotion(float dt)
        {
            inspectorProgress = KeyViewerUiTheme.AdvanceMotion(inspectorProgress, true, dt, 0.16f);
            // Retain the outgoing controls until they are fully clipped. Both IMGUI passes
            // then see the same set of controls, even if the user switches tools rapidly.
            if (visibleTools == EditorToolStrip.None) visibleTools = RequestedTools;
            bool opening = visibleTools != EditorToolStrip.None && visibleTools == RequestedTools;
            toolsProgress = KeyViewerUiTheme.AdvanceMotion(toolsProgress, opening, dt, opening ? 0.17f : 0.12f);
            if (toolsProgress == 0f) visibleTools = RequestedTools;
        }

        // Keep the larger canvas window independent of the user's settings window bounds.
        internal static Rect EditorBounds(Vector2 viewport, Rect previous)
        {
            bool initial = previous.width <= 0f || previous.height <= 0f
                || !IsFiniteFloat(previous.width) || !IsFiniteFloat(previous.height);
            Vector2 size = EditorWindowResizeSize(initial ? new Vector2(1360f, 760f) : previous.size,
                Vector2.zero, viewport - new Vector2(16f, 16f));
            Vector2 origin = initial || !IsFiniteFloat(previous.x) || !IsFiniteFloat(previous.y)
                ? (viewport - size) * 0.5f : previous.position;
            return new Rect(Mathf.Clamp(origin.x, 8f, viewport.x - size.x - 8f),
                Mathf.Clamp(origin.y, 8f, viewport.y - size.y - 8f), size.x, size.y);
        }

        private void DrawFreeMakeWindow(int id)
        {
            ApplyWorkspaceAppearance();
            Rect area = new Rect(Vector2.zero, editorRect.size);
            Rect bounds = WorkspaceBounds(area.size, floating);
            float margin = bounds.x;
            float top = bounds.y;
            float left = Mathf.Clamp(area.width * 0.19f, 178f, 280f);
            float right = Mathf.Clamp(area.width * 0.26f, 292f, 400f);
            float gap = area.width < 1000f ? 10f : 18f;
            float titleY = top;
            float bottom = bounds.yMax;
            float centerX = margin + left + gap;
            float inspectorX = area.width - margin - right;
            float centerWidth = inspectorX - centerX - gap;
            bool compact = area.width < 1030f;
            bool custom = IsCustomLayout;
            float actionY = floating ? 7f : top - 51f;
            float actionRight = floating ? area.width - 56f : bounds.xMax;
            CancelClearConfirmationOutsidePointer(Event.current,
                new Rect(actionRight - 278f, actionY, 278f, 34f));
            if (floating) HandleSettingsGesture(area, Mathf.Min(centerX, area.width - 344f));
            var title = new Rect(margin, top, left, 56f);
            if (DrawWorkspaceHeader(area, title, "FreeMake", Settings.CurrentProfile ?? string.Empty)) return;
            if (!custom)
            {
                float hintY = title.yMax + 8f;
                GUILayout.BeginArea(new Rect(margin, hintY, area.width - margin * 2f, bottom - hintY), KeyViewerUiTheme.Row);
                KeyViewerUiTheme.Label(I18n.Tr("fm_not_custom_hint"), KeyViewerUiTheme.Description);
                if (KeyViewerUiTheme.Button(I18n.Tr("fm_switch_custom"), KeyViewerUiTheme.PrimaryButton, GUILayout.Height(38f)))
                {
                    Settings.Data.KeyViewerStyle = KeyviewerStyle.Custom;
                    ChangeKeyViewer();
                    SaveSettingsFromGui();
                    editorNeedsCentre = true;
                }
                GUILayout.EndArea();
                KeyViewerUiTheme.DrawTooltip(Event.current.mousePosition, area.size);
                return;
            }

            DrawEditorTools(area, bounds, centerX);
            BeginTextInputPass();
            if (compact)
            {
                DrawEditorActions(new Rect(centerX, top + 3f, area.width - margin - centerX, 34f));
                titleY += 40f;
            }
            else DrawEditorActions(new Rect(centerX, floating ? 7f : top - 51f,
                area.width - margin - centerX - (floating ? 322f : 290f), 34f));

            titleY = DrawEditorToolStrip(titleY, title.yMax + 4f, bounds);
            float bodyTop = titleY + 48f;
            float heightLeft = bottom - bodyTop;
            KeyViewerUiTheme.ShadowLabel(new Rect(centerX, titleY, Mathf.Max(1f, centerWidth - 68f), 40f),
                I18n.Tr("fm_canvas"), centerWidth < 230f ? KeyViewerUiTheme.SmallTitle : KeyViewerUiTheme.PageTitleStyle);
            if (KeyViewerUiTheme.ViewButton(new Rect(centerX + centerWidth - 64f, titleY + 4f, 28f, 32f), I18n.Tr("fm_fit"), false))
            {
                FinishEditorCanvasPointer();
                editorNeedsCentre = true;
            }
            bool viewEnabled = GUI.enabled;
            GUI.enabled = viewEnabled && editorSelection.Count > 0;
            if (KeyViewerUiTheme.ViewButton(new Rect(centerX + centerWidth - 32f, titleY + 4f, 28f, 32f), I18n.Tr("fm_focus"), true))
                FocusEditorSelection();
            GUI.enabled = viewEnabled;
            KeyViewerUiTheme.ShadowLabel(new Rect(inspectorX, titleY, right - 144f, 40f),
                I18n.Tr("fm_inspector"), KeyViewerUiTheme.PageTitleStyle);
            Rect sections = new Rect(inspectorX + right - 140f, titleY + 4f, 136f, 32f);
            Rect inspector = new Rect(inspectorX, bodyTop, right, heightLeft);
            if (fmSectionMenuOpen && Event.current.rawType == EventType.MouseDown
                && !sections.Contains(Event.current.mousePosition) && !EditorSectionMenuRect(inspector).Contains(Event.current.mousePosition))
                fmSectionMenuOpen = false;
            if (editorSelection.Count > 0)
            {
                if (KeyViewerUiTheme.ButtonAt(sections, I18n.Tr("fm_sections"), selected: fmSectionMenuOpen))
                {
                    fmSectionMenuOpen = !fmSectionMenuOpen;
                    GUI.FocusControl(null);
                    GUIUtility.keyboardControl = 0;
                    CancelEditorNodeCapture();
                }
            }
            float sidebarTop = Mathf.Max(title.yMax + 8f, bodyTop);
            DrawEditorLayerSidebar(new Rect(margin, sidebarTop, left, bottom - sidebarTop));
            Rect canvas = new Rect(centerX, bodyTop, centerWidth, heightLeft);
            GUI.Box(canvas, GUIContent.none, KeyViewerUiTheme.CanvasCardStyle);
            HandleEditorCanvas(new Rect(canvas.x + 10f, canvas.y + 10f, canvas.width - 20f, canvas.height - 20f), Event.current);
            DrawEditorInspectorPane(inspector);
            DrawEditorWorkspaceFooter(WorkspaceFooter(bounds));
            KeyViewerUiTheme.DrawTooltip(Event.current.mousePosition, area.size);
            // Only sweep editor buffers. The underlying settings page is dormant until Back.
            EditorGcBuffers();
            // Melon polls the key in Update, outside the IMGUI focus scope.
            if (Event.current.type != EventType.Layout) fmEditingText = EditorHasFocusedTextField();
        }

        private float DrawEditorToolStrip(float baseline, float top, Rect bounds)
        {
            if (!string.IsNullOrEmpty(LastSaveError))
            {
                GUILayout.BeginArea(new Rect(bounds.x, top, bounds.width, 42f));
                DrawSaveFailureBanner();
                GUILayout.EndArea();
                top += 42f;
                baseline = top;
            }
            if (toolsProgress <= 0f) return baseline;
            float reveal = Mathf.SmoothStep(0f, 1f, toolsProgress);
            float height = visibleTools == EditorToolStrip.Arrange ? 82f : 50f;
            float bottom = Mathf.Lerp(baseline, top + height, reveal);
            Color color = GUI.color;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && visibleTools == RequestedTools && reveal > KeyViewerUiTheme.InputRevealThreshold;
            GUI.color *= new Color(1f, 1f, 1f, reveal);
            // Clip the strip at the moving edge, without squeezing the rows inside it.
            GUI.BeginGroup(new Rect(bounds.x, top, bounds.width, Mathf.Max(0f, bottom - top)));
            GUILayout.BeginArea(new Rect(0f, -8f * (1f - reveal), bounds.width, height));
            try { DrawEditorToolOptions(visibleTools); }
            finally
            {
                GUILayout.EndArea();
                GUI.EndGroup();
                GUI.color = color;
                GUI.enabled = enabled;
            }
            return bottom;
        }

        private void DrawEditorTools(Rect area, Rect bounds, float centerX)
        {
            float y = floating ? 7f : bounds.y - 51f;
            float end = floating ? area.width - 56f : bounds.xMax;
            if (DrawClearConfirmation(new Rect(end - 278f, y, 278f, 34f), 112f, ClearAction.Canvas)) return;
            if (!floating && area.width >= 1160f)
                KeyViewerUiTheme.Label(new Rect(centerX + 464f, y, end - centerX - 754f, 34f), Settings.CurrentProfile ?? string.Empty,
                    KeyViewerUiTheme.Caption);
            if (KeyViewerUiTheme.ButtonAt(new Rect(end - 278f, y, 76f, 34f), I18n.Tr("fm_presets"), selected: fmPresetStripOpen))
            {
                fmPresetStripOpen = !fmPresetStripOpen;
                fmArrangeStripOpen = false;
            }
            if (KeyViewerUiTheme.ButtonAt(new Rect(end - 198f, y, 78f, 34f), I18n.Tr("fm_arrange"), selected: fmArrangeStripOpen))
            {
                fmArrangeStripOpen = !fmArrangeStripOpen;
                fmPresetStripOpen = false;
            }
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && Settings.Data.CustomNodes.Count > 0;
            if (KeyViewerUiTheme.ButtonAt(new Rect(end - 112f, y, 112f, 34f), I18n.Tr("fm_wipe"), KeyViewerUiTheme.DangerButton))
                RequestClear(ClearAction.Canvas);
            GUI.enabled = enabled;
        }

        private void DrawEditorActions(Rect area)
        {
            bool enabled = GUI.enabled;
            float width = Mathf.Min(84f, (area.width - 30f) / 5f);
            Rect button = new Rect(area.x, area.y, width, area.height);
            GUI.enabled = enabled && editorHistory.CanUndo;
            if (KeyViewerUiTheme.ButtonAt(button, I18n.Tr("fm_undo"))) EditorUndo();
            button.x += width + 4f;
            GUI.enabled = enabled && editorHistory.CanRedo;
            if (KeyViewerUiTheme.ButtonAt(button, I18n.Tr("fm_redo"))) EditorRedo();
            button.x += width + 14f;
            GUI.enabled = enabled && editorSelection.Count > 0;
            if (KeyViewerUiTheme.ButtonAt(button, I18n.Tr("fm_copy"))) EditorCopySelection();
            button.x += width + 4f;
            GUI.enabled = enabled && editorClipboard.Count > 0;
            if (KeyViewerUiTheme.ButtonAt(button, I18n.Tr("fm_paste"))) EditorPaste();
            button.x += width + 8f;
            GUI.enabled = enabled && editorSelection.Count > 0;
            if (KeyViewerUiTheme.ButtonAt(button, I18n.Tr("fm_delete"), KeyViewerUiTheme.DangerButton)) EditorDeleteSelection();
            GUI.enabled = enabled;
        }

        private void DrawEditorLayerSidebar(Rect area)
        {
            if (Event.current.type == EventType.Repaint) fmLayerRevealRow = default;
            // The lower workspace uses BodyShadow (16px overflow); reserve the full amount
            // so its shadow has the same visible falloff as the canvas and Inspector cards.
            const float shadowBleed = 16f;
            var paintArea = new Rect(area.x - shadowBleed, area.y - shadowBleed,
                area.width + shadowBleed * 2f, area.height + shadowBleed * 2f);
            GUILayout.BeginArea(paintArea);
            // With a tool strip open in a short window, scroll the shelf together with the layers.
            bool scrollShelf = area.height < 248f;
            if (scrollShelf) fmLayerScroll = GUILayout.BeginScrollView(fmLayerScroll, false, false,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.BeginVertical(GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.Space(shadowBleed);
            GUILayout.BeginHorizontal(GUIStyle.none, GUILayout.ExpandWidth(true));
            GUILayout.Space(shadowBleed);
            GUILayout.BeginVertical(GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            float sectionGap = Mathf.Clamp(area.width * 0.045f, 6f, 10f);
            float cardPad = Mathf.Clamp(area.width * 0.055f, 8f, 12f);
            GUILayout.BeginVertical(KeyViewerUiTheme.EditorPanelStyle, GUILayout.ExpandWidth(true));
            GUILayout.Space(cardPad);
            KeyViewerUiTheme.Label(I18n.Tr("fm_add_node"), KeyViewerUiTheme.RowTitle, GUILayout.Height(32f));
            GUILayout.BeginHorizontal();
            DrawEditorAddNodeButton("fm_add_key", 0);
            DrawEditorAddNodeButton("fm_add_kps", 1);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawEditorAddNodeButton("fm_add_total", 2);
            DrawEditorAddNodeButton("fm_add_image", 3);
            GUILayout.EndHorizontal();
            DrawEditorAddNodeButton("fm_add_video", 3, focusVideoPath: true);
            GUILayout.Space(cardPad);
            GUILayout.EndVertical();
            GUILayout.Space(sectionGap);
            GUILayout.BeginVertical(KeyViewerUiTheme.ContentCardStyle, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.Space(4f);
            List<FmNode> nodes = Settings.Data.CustomNodes;
            int nodeCount = nodes?.Count ?? 0;
            GUILayout.BeginHorizontal();
            GUILayout.Space(8f);
            KeyViewerUiTheme.Label(I18n.Tr("fm_layers"), KeyViewerUiTheme.RowTitle, GUILayout.ExpandWidth(true), GUILayout.Height(30f));
            if (KeyViewerUiTheme.Button(I18n.Tr("fm_select_all"), KeyViewerUiTheme.EditorToolButtonStyle, GUILayout.Height(28f))) EditorSelectAll();
            if (KeyViewerUiTheme.Button(I18n.Tr("fm_clear_sel"), KeyViewerUiTheme.EditorToolButtonStyle, GUILayout.Height(28f)))
            {
                editorSelection.Clear();
                fmActiveNode = null;
            }
            GUILayout.Space(6f);
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);
            if (!scrollShelf) fmLayerScroll = GUILayout.BeginScrollView(fmLayerScroll, false, false,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (nodeCount == 0)
                KeyViewerUiTheme.Label(I18n.Tr("fm_empty_layers"), KeyViewerUiTheme.Description);
            else
                for (int i = 0; i < nodeCount; i++) DrawEditorLayerRow(nodes[i]);
            KeyViewerUiTheme.SectionRule(8f, 4f);
            DrawEditorGroupManager();
            if (!scrollShelf)
            {
                GUILayout.EndScrollView();
                RevealEditorLayer(GUILayoutUtility.GetLastRect());
            }
            GUILayout.EndVertical();
            if (scrollShelf)
            {
                // The viewport owns the new shadow gutter, so reveal against its full height.
                Rect viewport = new Rect(0f, 0f, area.width + shadowBleed * 2f, area.height + shadowBleed * 2f);
                GUILayout.EndVertical();
                GUILayout.Space(shadowBleed);
                GUILayout.EndHorizontal();
                GUILayout.Space(shadowBleed);
                GUILayout.EndVertical();
                GUILayout.EndScrollView();
                RevealEditorLayer(viewport);
            }
            else
            {
                GUILayout.EndVertical();
                GUILayout.Space(shadowBleed);
                GUILayout.EndHorizontal();
                GUILayout.Space(shadowBleed);
                GUILayout.EndVertical();
            }
            GUILayout.EndArea();
        }

        private int fmRevealLayerId = -1;
        private Rect fmLayerRevealRow;
        private int fmDoubleClickLayerId = -1;

        private void RevealEditorLayer(Rect viewport)
        {
            if (Event.current.type != EventType.Repaint || fmLayerRevealRow.height <= 0f) return;
            // Row coordinates are already relative to the scroll content, including the
            // component shelf when the short layout scrolls both areas together.
            float top = fmLayerRevealRow.yMin;
            float bottom = fmLayerRevealRow.yMax - viewport.height;
            fmLayerScroll.y = Mathf.Clamp(fmLayerScroll.y, Mathf.Min(top, bottom), top);
            fmRevealLayerId = -1;
        }

        private void DrawEditorAddNodeButton(string labelKey, int type, bool focusVideoPath = false)
        {
            string label = I18n.Tr(labelKey);
            if (KeyViewerUiTheme.Button(new GUIContent("+  " + label, label), KeyViewerUiTheme.EditorToolButtonStyle,
                GUILayout.Height(34f), GUILayout.ExpandWidth(true))) EditorAddNode(type, focusVideoPath);
        }

        private void DrawEditorLayerRow(FmNode node)
        {
            if (node == null) return;
            string type = node.NodeType == 0 ? I18n.Tr("fm_add_key")
                : node.NodeType == 1 ? I18n.Tr("fm_add_kps")
                : node.NodeType == 2 ? I18n.Tr("fm_add_total")
                : !string.IsNullOrWhiteSpace(node.VideoPath) ? I18n.Tr("fm_add_video")
                : I18n.Tr("fm_add_image");
            string detail = string.IsNullOrWhiteSpace(node.KeyBind) ? "#" + node.Id : node.KeyBind;
            bool selected = editorSelection.Contains(node);
            var style = selected ? KeyViewerUiTheme.LayerLabelSelected : KeyViewerUiTheme.LayerLabel;
            string display = detail.Replace("+", "+ ").Replace("|", "| ");
            var content = new GUIContent(type + "   " + display);
            // Let IMGUI measure wrapped chords after it reserves the vertical scrollbar.
            Rect row = GUILayoutUtility.GetRect(content, style, GUILayout.MinWidth(1f),
                GUILayout.MinHeight(36f), GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
            {
                string tip = type + " " + detail + "\n" + I18n.Tr("fm_layer_tip");
                float amount = KeyViewerUiTheme.DrawLayerFeedback(node.Id, row, selected, tip);
                if (amount > 0f) KeyViewerUiTheme.DrawSelectionAccent(new Rect(row.x + 2f, row.center.y - 8f * amount, 2f, 16f * amount));
                if (fmRevealLayerId == node.Id) fmLayerRevealRow = row;
            }
            KeyViewerUiTheme.Label(row, content, style);
            // MouseUp may carry a different clickCount. Only arm the row that took the press.
            var e = Event.current;
            bool pressed = e.type == EventType.MouseDown && e.button == 0;
            bool doubleClick = pressed && e.clickCount == 2 && !e.control;
            bool clicked = GUI.Button(row, GUIContent.none, GUIStyle.none);
            if (pressed && e.type == EventType.Used) fmDoubleClickLayerId = doubleClick ? node.Id : -1;
            if (clicked)
            {
                bool focus = fmDoubleClickLayerId == node.Id && !e.control;
                fmDoubleClickLayerId = -1;
                EditorApplyCanvasSelection(node, focus, e.control);
                if (focus) FocusEditorSelection();
            }
        }

        private float fmInspectorContentWidth;
        private bool fmSectionMenuOpen;
        private string fmRequestedSection;
        private readonly List<(string Key, float Top)> fmInspectorSections = new();
        private string fmJumpedSection;
        private float fmInspectorEnd;

        private Rect EditorSectionMenuRect(Rect area)
        {
            int rows = (fmInspectorSections.Count + 1) / 2;
            return new Rect(area.x, area.y, area.width, Mathf.Min(area.height, 12f + rows * 32f));
        }

        private int CurrentEditorSection(float viewportHeight)
        {
            // A short last card stops at the scroll limit. Keep the requested section
            // highlighted even if its heading cannot reach the top of the viewport.
            float limit = Mathf.Max(0f, fmInspectorEnd - viewportHeight);
            int current = 0;
            for (int i = 0; i < fmInspectorSections.Count; i++)
            {
                var section = fmInspectorSections[i];
                if (section.Key == fmJumpedSection && Mathf.Abs(fmPropsScroll.y - Mathf.Min(limit, section.Top)) <= 1f)
                    return i;
                if (fmPropsScroll.y >= section.Top - 4f) current = i;
            }
            return current;
        }

        private float DrawEditorSectionMenu(Rect area)
        {
            if (!fmSectionMenuOpen || editorSelection.Count == 0 || fmInspectorSections.Count == 0) return 0f;
            Rect menu = EditorSectionMenuRect(area);
            GUI.Box(menu, GUIContent.none, KeyViewerUiTheme.EditorPanelStyle);
            float rowHeight = (menu.height - 12f) / ((fmInspectorSections.Count + 1) / 2);
            float width = (area.width - 28f) * 0.5f;
            int selected = CurrentEditorSection(area.height - 16f);
            for (int i = 0; i < fmInspectorSections.Count; i++)
            {
                Rect button = new Rect(menu.x + 10f + (i % 2) * (width + 8f), menu.y + 8f + (i / 2) * rowHeight, width, rowHeight - 4f);
                string key = fmInspectorSections[i].Key;
                string label = key == "fm_selected_count" ? string.Format(I18n.Tr(key), editorSelection.Count)
                    : I18n.Tr(key == "fm_image_states" ? "fm_section_images" : key);
                if (!KeyViewerUiTheme.ButtonAt(button, label, selected: selected == i)) continue;
                fmRequestedSection = key;
                fmSectionMenuOpen = false;
                break;
            }
            return menu.height;
        }

        private void DrawEditorInspectorPane(Rect area)
        {
            GUI.Box(area, GUIContent.none, KeyViewerUiTheme.ContentCardStyle);
            if (Event.current.type == EventType.Layout)
            {
                int active = editorSelection.Count == 0 ? 0 : (fmActiveNode ?? editorSelection[0]).Id;
                if (inspectorNode != active || inspectorCount != editorSelection.Count)
                {
                    fmSectionMenuOpen = false;
                    fmRequestedSection = fmJumpedSection = null;
                    if (inspectorNode != active) fmRevealLayerId = active;
                    inspectorNode = active;
                    inspectorCount = editorSelection.Count;
                    inspectorProgress = 0f;
                }
                if (fmRequestedSection != null)
                {
                    foreach (var section in fmInspectorSections)
                        if (section.Key == fmRequestedSection)
                        {
                            fmPropsScroll.y = section.Top;
                            fmJumpedSection = section.Key;
                            break;
                        }
                    fmRequestedSection = null;
                }
            }
            float sectionMenuHeight = DrawEditorSectionMenu(area);
            float reveal = Mathf.SmoothStep(0f, 1f, inspectorProgress);
            Color color = GUI.color;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && reveal > KeyViewerUiTheme.InputRevealThreshold;
            GUI.color *= new Color(1f, 1f, 1f, reveal);
            // Reserve the scroll rail, inner shadow gutter and card padding for the entire IMGUI pass.
            fmInspectorContentWidth = area.width - 16f - 16f - 16f - KeyViewerUiTheme.Row.margin.horizontal
                - KeyViewerUiTheme.Row.padding.horizontal;
            // Mask the covered controls without resizing the scroll view or moving its contents.
            GUI.BeginClip(new Rect(area.x, area.y + sectionMenuHeight, area.width, area.height - sectionMenuHeight));
            GUILayout.BeginArea(new Rect(8f, 8f + (1f - reveal) * 9f - sectionMenuHeight, area.width - 16f, area.height - 16f));
            colorPickerFieldSeq = sliderFieldSeq = 0;
            fmPropsScroll = GUILayout.BeginScrollView(fmPropsScroll, false, false,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint) fmInspectorSections.Clear();
            // Rows use an 8px SectionShadow. Keep its full falloff inside the scroll clip,
            // including the first and last cards and the sides beside the scrollbar.
            GUILayout.BeginHorizontal(GUIStyle.none, GUILayout.ExpandWidth(true));
            GUILayout.Space(8f);
            GUILayout.BeginVertical(GUIStyle.none, GUILayout.ExpandWidth(true));
            GUILayout.Space(8f);
            DrawEditorProperties();
            GUILayout.Space(8f);
            GUILayout.EndVertical();
            GUILayout.Space(8f);
            GUILayout.EndHorizontal();
            if (Event.current.type == EventType.Repaint)
                fmInspectorEnd = GUILayoutUtility.GetLastRect().yMax + KeyViewerUiTheme.Row.margin.bottom;
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.EndClip();
            GUI.enabled = enabled;
            GUI.color = color;
        }

        private void DrawEditorWorkspaceFooter(Rect footer)
        {
            int nodeCount = Settings.Data.CustomNodes?.Count ?? 0;
            string status = string.Format(I18n.Tr("fm_status"), nodeCount, editorSelection.Count);
            float sideWidth = Mathf.Max(1f, (footer.width - 148f) * 0.5f - 8f);
            KeyViewerUiTheme.Label(new Rect(footer.x, footer.y, sideWidth, footer.height), status, KeyViewerUiTheme.Caption);
            string screen = string.Format(I18n.Tr("fm_screen_bounds"), CanvasWidth.ToString("F0"));
            float start = footer.center.x - 74f;
            float y = footer.center.y - 14f;
            const float zoomFactor = 1.2f;
            if (KeyViewerUiTheme.ButtonAt(new Rect(start, y, 32f, 28f), new GUIContent("−", I18n.Tr("fm_zoom_out"))))
                EditorZoomAt(fmLastCanvasRect, fmLastCanvasRect.center, fmZoom / zoomFactor - fmZoom);
            if (KeyViewerUiTheme.ButtonAt(new Rect(start + 36f, y, 76f, 28f),
                new GUIContent(Mathf.RoundToInt(fmZoom * 100f) + "%", screen + "\n" + I18n.Tr("fm_zoom_actual"))))
                EditorZoomAt(fmLastCanvasRect, fmLastCanvasRect.center, 1f - fmZoom);
            if (KeyViewerUiTheme.ButtonAt(new Rect(start + 116f, y, 32f, 28f), new GUIContent("+", I18n.Tr("fm_zoom_in"))))
                EditorZoomAt(fmLastCanvasRect, fmLastCanvasRect.center, fmZoom * zoomFactor - fmZoom);
            KeyViewerUiTheme.Label(new Rect(footer.xMax - Mathf.Min(174f, sideWidth), footer.y, Mathf.Min(160f, sideWidth), footer.height),
                "Ctrl+Z   Ctrl+Y   ·   Del", KeyViewerUiTheme.Caption);
        }
    }
}
