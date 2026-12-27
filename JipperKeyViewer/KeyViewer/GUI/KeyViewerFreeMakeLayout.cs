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
            if (floating) HandleSettingsGesture(area, Mathf.Min(centerX, area.width - 344f));
            var title = new Rect(margin, top, left, 56f);
            if (DrawWorkspaceHeader(area, title, "FreeMake", Settings.CurrentProfile ?? string.Empty)) return;
            if (!custom)
            {
                float hintY = title.yMax + 8f;
                GUILayout.BeginArea(new Rect(margin, hintY, area.width - margin * 2f, bottom - hintY), KeyViewerUiTheme.Row);
                GUILayout.Label(I18n.Tr("fm_not_custom_hint"), KeyViewerUiTheme.Description);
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
            GUI.Label(new Rect(centerX, titleY, centerWidth, 40f), I18n.Tr("fm_canvas"), KeyViewerUiTheme.PageTitleStyle);
            GUI.Label(new Rect(inspectorX, titleY, right, 40f), I18n.Tr("fm_inspector"), KeyViewerUiTheme.PageTitleStyle);
            if (editorSelection.Count > 0)
                GUI.Label(new Rect(inspectorX + 128f, titleY, right - 128f, 40f),
                    string.Format(I18n.Tr("fm_selected_count"), editorSelection.Count), KeyViewerUiTheme.ProfileStyle);
            float heightLeft = bottom - bodyTop;
            float sidebarTop = Mathf.Max(title.yMax + 8f, bodyTop);
            DrawEditorLayerSidebar(new Rect(margin, sidebarTop, left, bottom - sidebarTop));
            Rect canvas = new Rect(centerX, bodyTop, centerWidth, heightLeft);
            GUI.Box(canvas, GUIContent.none, KeyViewerUiTheme.ContentCardStyle);
            HandleEditorCanvas(new Rect(canvas.x + 10f, canvas.y + 10f, canvas.width - 20f, canvas.height - 20f), Event.current);
            DrawEditorInspectorPane(new Rect(inspectorX, bodyTop, right, heightLeft));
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
            if (!floating && area.width >= 1160f)
                GUI.Label(new Rect(centerX + 464f, y, end - centerX - 754f, 34f), Settings.CurrentProfile ?? string.Empty,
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
            if (KeyViewerUiTheme.ButtonAt(new Rect(end - 112f, y, 112f, 34f), I18n.Tr("fm_wipe"), KeyViewerUiTheme.DangerButton))
                EditorWipeCanvas();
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
            GUILayout.BeginArea(area);
            // With a tool strip open in a short window, scroll the shelf together with the layers.
            bool scrollShelf = area.height < 248f;
            if (scrollShelf) fmLayerScroll = GUILayout.BeginScrollView(fmLayerScroll, false, false,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.Label(I18n.Tr("fm_add_node"), KeyViewerUiTheme.RowTitle, GUILayout.Height(32f));
            GUILayout.BeginHorizontal();
            DrawEditorAddNodeButton("fm_add_key", 0);
            DrawEditorAddNodeButton("fm_add_kps", 1);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawEditorAddNodeButton("fm_add_total", 2);
            DrawEditorAddNodeButton("fm_add_image", 3);
            GUILayout.EndHorizontal();
            DrawEditorAddNodeButton("fm_add_video", 3, focusVideoPath: true);
            GUILayout.Space(14f);
            List<FmNode> nodes = Settings.Data.CustomNodes;
            int nodeCount = nodes?.Count ?? 0;
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("fm_layers"), KeyViewerUiTheme.RowTitle, GUILayout.ExpandWidth(true), GUILayout.Height(30f));
            if (KeyViewerUiTheme.Button(I18n.Tr("fm_select_all"), KeyViewerUiTheme.EditorToolButtonStyle, GUILayout.Height(28f))) EditorSelectAll();
            if (KeyViewerUiTheme.Button(I18n.Tr("fm_clear_sel"), KeyViewerUiTheme.EditorToolButtonStyle, GUILayout.Height(28f)))
            {
                editorSelection.Clear();
                fmActiveNode = null;
            }
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);
            if (!scrollShelf) fmLayerScroll = GUILayout.BeginScrollView(fmLayerScroll, false, false,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (nodeCount == 0)
                GUILayout.Label(I18n.Tr("fm_empty_layers"), KeyViewerUiTheme.Description);
            else
                for (int i = 0; i < nodeCount; i++) DrawEditorLayerRow(nodes[i]);
            GUILayout.Space(12f);
            DrawEditorGroupManager();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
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
                string tip = style.CalcSize(content).x > row.width ? detail : null;
                float amount = KeyViewerUiTheme.DrawLayerFeedback(node.Id, row, selected, tip);
                if (amount > 0f) KeyViewerUiTheme.DrawAccent(new Rect(row.x + 2f, row.center.y - 8f * amount, 2f, 16f * amount));
            }
            GUI.Label(row, content, style);
            if (GUI.Button(row, GUIContent.none, GUIStyle.none))
                EditorApplyCanvasSelection(node, false, Event.current.control);
        }

        private float fmInspectorContentWidth;

        private void DrawEditorInspectorPane(Rect area)
        {
            GUI.Box(area, GUIContent.none, KeyViewerUiTheme.ContentCardStyle);
            if (Event.current.type == EventType.Layout)
            {
                int active = editorSelection.Count == 0 ? 0 : (fmActiveNode ?? editorSelection[0]).Id;
                if (inspectorNode != active || inspectorCount != editorSelection.Count)
                {
                    inspectorNode = active;
                    inspectorCount = editorSelection.Count;
                    inspectorProgress = 0f;
                }
            }
            float reveal = Mathf.SmoothStep(0f, 1f, inspectorProgress);
            Color color = GUI.color;
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && reveal > KeyViewerUiTheme.InputRevealThreshold;
            GUI.color *= new Color(1f, 1f, 1f, reveal);
            // The scroll rail and card padding are reserved for the entire IMGUI pass.
            fmInspectorContentWidth = area.width - 16f - 16f - KeyViewerUiTheme.Row.margin.horizontal
                - KeyViewerUiTheme.Row.padding.horizontal;
            GUILayout.BeginArea(new Rect(area.x + 8f, area.y + 8f + (1f - reveal) * 9f, area.width - 16f, area.height - 16f));
            colorPickerFieldSeq = sliderFieldSeq = 0;
            fmPropsScroll = GUILayout.BeginScrollView(fmPropsScroll, false, false,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawEditorProperties();
            GUILayout.EndScrollView();
            GUILayout.EndArea();
            GUI.enabled = enabled;
            GUI.color = color;
        }

        private void DrawEditorWorkspaceFooter(Rect footer)
        {
            int nodeCount = Settings.Data.CustomNodes?.Count ?? 0;
            string status = string.Format(I18n.Tr("fm_status"), nodeCount, editorSelection.Count);
            GUI.Label(new Rect(footer.x, footer.y, footer.width * 0.4f, footer.height), status, KeyViewerUiTheme.Caption);
            string screen = string.Format(I18n.Tr("fm_screen_bounds"), CanvasWidth.ToString("F0"));
            GUI.Label(new Rect(footer.x + footer.width * 0.4f, footer.y, 240f, footer.height),
                screen + "   ·   " + Mathf.RoundToInt(fmZoom * 100f) + "%", KeyViewerUiTheme.Caption);
            GUI.Label(new Rect(footer.xMax - 174f, footer.y, 160f, footer.height), "Ctrl+Z   Ctrl+Y   ·   Del", KeyViewerUiTheme.Caption);
        }
    }
}
