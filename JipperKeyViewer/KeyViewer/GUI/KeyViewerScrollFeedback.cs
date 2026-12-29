using UnityEngine;

namespace JipperKeyViewer.KeyViewer
{
    internal static partial class KeyViewerUiTheme
    {
        private static Texture2D scrollEdgeTexture;

        internal static Rect ScrollEdgeRect(Rect viewport, float height, bool bottom)
        {
            float size = Mathf.Clamp(height, 0f, Mathf.Max(0f, viewport.height * 0.5f));
            return new Rect(viewport.x, bottom ? viewport.yMax - size : viewport.y,
                Mathf.Max(0f, viewport.width), size);
        }

        internal static void ScrollEdgeFade(Rect viewport, float height, bool top, bool bottom)
        {
            if (Event.current.type != EventType.Repaint || (!top && !bottom)
                || viewport.width <= 0f || viewport.height <= 0f || height <= 0f) return;
            if (scrollEdgeTexture == null)
            {
                const int samples = 64;
                var pixels = new Color[samples];
                for (int i = 0; i < samples; i++)
                    pixels[i] = new Color(0f, 0f, 0f, 0.12f * Mathf.SmoothStep(0f, 1f, i / (samples - 1f)));
                scrollEdgeTexture = new Texture2D(1, samples, TextureFormat.RGBA32, false)
                {
                    name = "JKV scroll edge fade",
                    hideFlags = HideFlags.HideAndDontSave,
                    wrapMode = TextureWrapMode.Clamp,
                    filterMode = FilterMode.Bilinear
                };
                scrollEdgeTexture.SetPixels(pixels);
                scrollEdgeTexture.Apply(false, true);
            }
            if (top) GUI.DrawTexture(ScrollEdgeRect(viewport, height, false), scrollEdgeTexture);
            if (bottom) GUI.DrawTextureWithTexCoords(ScrollEdgeRect(viewport, height, true), scrollEdgeTexture,
                new Rect(0f, 1f, 1f, -1f));
        }
    }
}
