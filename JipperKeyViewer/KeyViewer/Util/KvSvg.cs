using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Xml;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Util
{
    internal static class KvSvg
    {
        // The optional Unity 6 module isn't part of older players or the build references.
        // Resolve it only when a FreeMake image actually points at an SVG.
        private static class VectorApi
        {
            private static readonly Type parser = Type.GetType("Unity.VectorGraphics.SVGParser, UnityEngine.VectorGraphicsModule", true);
            private static readonly Type utils = parser.Assembly.GetType("Unity.VectorGraphics.VectorUtils", true);
            private static readonly MethodInfo import = parser.GetMethod("ImportSVG", new[]
                { typeof(TextReader), typeof(float), typeof(float), typeof(int), typeof(int), typeof(bool) });
            private static readonly PropertyInfo scene = import.ReturnType.GetProperty("Scene");
            private static readonly PropertyInfo opacity = import.ReturnType.GetProperty("NodeOpacity");
            private static readonly MethodInfo tessellate = utils.GetMethod("TessellateScene");
            private static readonly MethodInfo fillMesh = utils.GetMethod("FillMesh");
            private static readonly object options = CreateOptions();

            private static object CreateOptions()
            {
                Type type = utils.GetNestedType("TessellationOptions");
                object value = Activator.CreateInstance(type);
                type.GetProperty("StepDistance").SetValue(value, float.MaxValue);
                type.GetProperty("MaxCordDeviation").SetValue(value, 0.15f);
                type.GetProperty("MaxTanAngleDeviation").SetValue(value, 0.2f);
                type.GetProperty("SamplingStepSize").SetValue(value, 0.01f);
                return value;
            }

            internal static void Build(Mesh mesh, string source, int width, int height)
            {
                using var reader = new StringReader(source);
                object document = import.Invoke(null, new object[] { reader, 96f, 1f, width, height, true });
                object geometry = tessellate.Invoke(null, new[] { scene.GetValue(document), options, opacity.GetValue(document) });
                fillMesh.Invoke(null, new[] { mesh, geometry, 1f, false });
            }
        }

        private static int Dimension(string text, float fallback)
        {
            float n = string.IsNullOrEmpty(text) || text.EndsWith("%", StringComparison.Ordinal)
                ? fallback : KvSvgAnimation.Number(text.TrimEnd('p', 'x'));
            if (n <= 0) throw new InvalidDataException("Invalid SVG dimensions");
            return Mathf.Clamp(Mathf.RoundToInt(n), 1, 4096);
        }

        internal static KvImageClip Decode(Stream stream, long available)
        {
            var xml = new XmlDocument { XmlResolver = null };
            var settings = new XmlReaderSettings
            {
                XmlResolver = null, DtdProcessing = DtdProcessing.Prohibit, MaxCharactersInDocument = 524288,
                IgnoreProcessingInstructions = true, IgnoreComments = true
            };
            using (var reader = XmlReader.Create(stream, settings))
            {
                int elements = 0;
                while (reader.Read())
                    if (reader.Depth > 32 || (reader.NodeType == XmlNodeType.Element && ++elements > 1024))
                        throw new InvalidDataException("SVG is too complex");
            }
            stream.Position = 0;
            using (var reader = XmlReader.Create(stream, settings)) xml.Load(reader);
            XmlElement root = xml.DocumentElement;
            if (root?.LocalName != "svg") throw new InvalidDataException("Expected an SVG document");
            var tracks = new List<KvSvgAnimation>();
            var tags = new List<XmlElement>();
            int duration = 0;
            foreach (XmlElement tag in xml.GetElementsByTagName("*"))
            {
                if (tag.LocalName is "image" or "use" or "script" or "foreignObject" or "pattern" or "filter" or "mask" or "clipPath"
                    or "linearGradient" or "radialGradient" or "animateMotion")
                    throw new InvalidDataException("Unsupported SVG element: " + tag.LocalName);
                foreach (XmlAttribute attr in tag.Attributes)
                    if (attr.LocalName == "href") throw new InvalidDataException("Unsupported SVG reference");
                if (tag.LocalName is "animate" or "animateTransform")
                {
                    if (tracks.Count >= 32) throw new InvalidDataException("Too many SVG animation tracks");
                    var track = new KvSvgAnimation(tag);
                    duration = Math.Max(duration, track.End);
                    tracks.Add(track);
                    tags.Add(tag);
                }
            }
            foreach (XmlElement tag in tags) tag.ParentNode.RemoveChild(tag);
            var timeline = tracks.OrderBy(track => track.Start).ToArray();
            string[] box = root.GetAttribute("viewBox").Split(new[] { ' ', ',', (char)9, (char)13, (char)10 }, StringSplitOptions.RemoveEmptyEntries);
            int w = Dimension(root.GetAttribute("width"), box.Length == 4 ? KvSvgAnimation.Number(box[2]) : 128f);
            int h = Dimension(root.GetAttribute("height"), box.Length == 4 ? KvSvgAnimation.Number(box[3]) : 128f);
            root.SetAttribute("width", w.ToString(CultureInfo.InvariantCulture));
            root.SetAttribute("height", h.ToString(CultureInfo.InvariantCulture));
            int count = duration == 0 ? 1 : Math.Min(duration, Mathf.Clamp(Mathf.CeilToInt(duration * .03f), 2, 120));
            // Fit a full cycle in the per-clip budget, reducing resolution for long animations.
            int maxSide = Math.Min(512, (int)Math.Sqrt(KvImageClip.MaxBytes / (4 * count)));
            float scale = Mathf.Clamp(Math.Max(w, h), 128, maxSide) / (float)Math.Max(w, h);
            int width = Math.Max(1, Mathf.RoundToInt(w * scale));
            int height = Math.Max(1, Mathf.RoundToInt(h * scale));
            if (duration == 0) duration = 100;
            var ends = new int[count];
            var clip = new KvImageClip(ends, width, height, available);
            var mesh = new Mesh();
            Material material = null;
            RenderTexture surface = null;
            RenderTexture previous = RenderTexture.active;
            try
            {
                material = new Material(Shader.Find("Sprites/Default")) { mainTexture = Texture2D.whiteTexture };
                surface = RenderTexture.GetTemporary(width, height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
                for (int i = 0; i < count; i++)
                {
                    ends[i] = (int)((i + 1L) * duration / count);
                    KvSvgAnimation.ApplyFrame(timeline, i == 0 ? 0 : ends[i - 1]);
                    VectorApi.Build(mesh, root.OuterXml, w, h);
                    RenderTexture.active = surface;
                    GL.Clear(true, true, Color.clear);
                    GL.PushMatrix();
                    try
                    {
                        GL.LoadPixelMatrix(0, w, h, 0);
                        if (mesh.vertexCount > 0 && material.SetPass(0)) Graphics.DrawMeshNow(mesh, Matrix4x4.identity);
                    }
                    finally { GL.PopMatrix(); }
                    var texture = new Texture2D(width, height, TextureFormat.RGBA32, false);
                    clip.Frames[i] = texture;
                    texture.wrapMode = TextureWrapMode.Clamp;
                    texture.ReadPixels(new Rect(0, 0, width, height), 0, 0, false);
                    // Sprites/Default produces premultiplied RGB. RawImage expects straight alpha.
                    Color32[] pixels = texture.GetPixels32();
                    for (int j = 0; j < pixels.Length; j++)
                    {
                        Color32 c = pixels[j];
                        if (c.a == 0 || c.a == 255) continue;
                        pixels[j] = new Color32((byte)Math.Min(255, c.r * 255 / c.a),
                            (byte)Math.Min(255, c.g * 255 / c.a), (byte)Math.Min(255, c.b * 255 / c.a), c.a);
                    }
                    texture.SetPixels32(pixels);
                    texture.Apply(false, true);
                }
                return clip;
            }
            catch
            {
                clip.Release();
                throw;
            }
            finally
            {
                RenderTexture.active = previous;
                if (surface != null) RenderTexture.ReleaseTemporary(surface);
                UnityEngine.Object.Destroy(mesh);
                if (material != null) UnityEngine.Object.Destroy(material);
            }
        }
    }
}
