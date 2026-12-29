using UnityEngine;

namespace JipperKeyViewer.KeyViewer
{
    internal static partial class KeyViewerUiTheme
    {
        internal static void SectionRule(float before = 5f, float after = 5f)
        {
            GUILayout.Space(before);
            Rect line = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                GUI.DrawTexture(line, Texture2D.whiteTexture, ScaleMode.StretchToFill, true, 0f,
                    GUI.color * new Color(1f, 1f, 1f, 0.09f), 0f, 0f);
            GUILayout.Space(after);
        }

        internal static bool QuietDisclosure(string label, bool value, params GUILayoutOption[] options)
        {
            var content = new GUIContent(label);
            Rect area = GUILayoutUtility.GetRect(content, QuietTitle, options);
            return ButtonAt(area, content, QuietTitle, value, disclosure: true);
        }

        internal static bool ProfileChoice(string label, bool selected, params GUILayoutOption[] options)
        {
            var content = new GUIContent(label);
            Rect area = GUILayoutUtility.GetRect(content, ProfileListItem, options);
            return ButtonAt(area, content, ProfileListItem, selected);
        }

        internal static bool ViewButton(Rect area, string tooltip, bool focus)
        {
            bool clicked = ButtonAt(area, new GUIContent(string.Empty, tooltip));
            if (Event.current.type != EventType.Repaint) return clicked;
            Color tint = GUI.enabled ? Text : Muted * new Color(1f, 1f, 1f, 0.4f);
            var icon = new Rect(area.center.x - 6f, area.center.y - 6f, 12f, 12f);
            for (int x = 0; x < 2; x++)
            for (int y = 0; y < 2; y++)
            {
                float px = x == 0 ? icon.x : icon.xMax - 1.5f;
                float py = y == 0 ? icon.y : icon.yMax - 1.5f;
                DrawTintedTexture(new Rect(px, y == 0 ? py : py - 3.5f, 1.5f, 5f), Texture2D.whiteTexture, tint);
                DrawTintedTexture(new Rect(x == 0 ? px : px - 3.5f, py, 5f, 1.5f), Texture2D.whiteTexture, tint);
            }
            if (focus)
            {
                DrawTintedTexture(new Rect(icon.center.x - 3f, icon.center.y - 0.75f, 6f, 1.5f), Texture2D.whiteTexture, tint);
                DrawTintedTexture(new Rect(icon.center.x - 0.75f, icon.center.y - 3f, 1.5f, 6f), Texture2D.whiteTexture, tint);
            }
            return clicked;
        }
    }
}
