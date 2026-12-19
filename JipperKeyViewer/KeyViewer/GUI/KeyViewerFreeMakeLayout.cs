using System;
using System.Collections.Generic;
using UnityEngine;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private void DrawEditorLayerSidebar()
        {
            float width = Mathf.Clamp(editorRect.width * 0.23f, 190f, 276f);
            GUILayout.BeginVertical(KeyViewerUiTheme.EditorPanelStyle, GUILayout.Width(width),
                GUILayout.ExpandHeight(true));

            DrawEditorPanelHeading("fm_add_node");
            GUILayout.BeginHorizontal();
            DrawEditorAddNodeButton("fm_add_key", 0);
            DrawEditorAddNodeButton("fm_add_kps", 1);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            DrawEditorAddNodeButton("fm_add_total", 2);
            DrawEditorAddNodeButton("fm_add_image", 3);
            GUILayout.EndHorizontal();
            DrawEditorAddNodeButton("fm_add_video", 3, focusVideoPath: true);

            GUILayout.Space(10f);
            List<FmNode> nodes = Settings.Data.CustomNodes;
            int nodeCount = nodes == null ? 0 : nodes.Count;
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("fm_layers"), KeyViewerUiTheme.EditorSectionTitleStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label(nodeCount.ToString(), KeyViewerUiTheme.EditorMutedStyle, GUILayout.Width(32f));
            GUILayout.EndHorizontal();
            GUILayout.Label(string.Format(I18n.Tr("fm_selected_count"), editorSelection.Count),
                KeyViewerUiTheme.EditorMutedStyle, GUILayout.Height(20f));

            fmLayerScroll = GUILayout.BeginScrollView(fmLayerScroll, false, false,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (nodeCount == 0)
            {
                GUILayout.Space(8f);
                GUILayout.Label(I18n.Tr("fm_empty_layers"), KeyViewerUiTheme.EditorMutedStyle);
            }
            else
            {
                for (int i = 0; i < nodes.Count; i++)
                    DrawEditorLayerRow(nodes[i]);
            }

            GUILayout.Space(9f);
            DrawEditorGroupManager();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawEditorAddNodeButton(string labelKey, int type, bool focusVideoPath = false)
        {
            string label = I18n.Tr(labelKey);
            if (GUILayout.Button(new GUIContent("+  " + label, label),
                KeyViewerUiTheme.EditorToolButtonStyle, GUILayout.Height(32f), GUILayout.ExpandWidth(true)))
                EditorAddNode(type, focusVideoPath);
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
            GUIStyle style = selected ? KeyViewerUiTheme.EditorLayerSelectedStyle : KeyViewerUiTheme.EditorLayerStyle;
            if (GUILayout.Button(new GUIContent(type + "   " + detail, type + " · " + detail),
                style, GUILayout.Height(29f), GUILayout.ExpandWidth(true)))
                EditorApplyCanvasSelection(node, false, Event.current != null && Event.current.control);
        }

        private void DrawEditorInspectorPane()
        {
            float width = Mathf.Clamp(editorRect.width * 0.28f, 255f, 330f);
            GUILayout.BeginVertical(KeyViewerUiTheme.EditorPanelStyle, GUILayout.Width(width),
                GUILayout.ExpandHeight(true));
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("fm_inspector"), KeyViewerUiTheme.EditorSectionTitleStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label(editorSelection.Count.ToString(), KeyViewerUiTheme.EditorMutedStyle, GUILayout.Width(32f));
            GUILayout.EndHorizontal();
            GUILayout.Space(6f);

            // Stable control names keep focused fields alive as the canvas selection changes.
            colorPickerFieldSeq = 0;
            sliderFieldSeq = 0;
            fmPropsScroll = GUILayout.BeginScrollView(fmPropsScroll, false, false,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawEditorProperties();
            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawEditorPanelHeading(string key)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr(key), KeyViewerUiTheme.EditorSectionTitleStyle);
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(5f);
        }

        private void DrawEditorWorkspaceFooter()
        {
            int nodeCount = Settings.Data.CustomNodes == null ? 0 : Settings.Data.CustomNodes.Count;
            GUILayout.BeginHorizontal(KeyViewerUiTheme.EditorFooterStyle, GUILayout.Height(25f));
            GUILayout.Label(string.Format(I18n.Tr("fm_status"), nodeCount, editorSelection.Count),
                KeyViewerUiTheme.EditorMutedStyle);
            GUILayout.FlexibleSpace();
            GUILayout.Label("Ctrl+Z   Ctrl+Y   ·   Del", KeyViewerUiTheme.EditorMutedStyle);
            GUILayout.EndHorizontal();
        }
    }
}
