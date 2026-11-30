using System.Reflection;
using JipperKeyViewer.KeyViewer.Rendering;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private static void KeyShapeUvRegressions()
    {
        Assembly core = typeof(KeyShapeLayer).Assembly;
        MethodInfo quad = typeof(KeyShapeLayer).GetMethods(Hidden)
            .Single(m => m.Name == "AddQuad" && m.GetParameters().Length == 16);
        var expectedUvs = new[]
        {
            new Vector4(0.125f, 0.25f, 0f, 0f),
            new Vector4(0.75f, 0.25f, 0f, 0f),
            new Vector4(0.75f, 0.875f, 0f, 0f),
            new Vector4(0.125f, 0.875f, 0f, 0f),
        };
        foreach (string sinkName in new[] { "MeshArraySink", "VertexHelperSink" })
        foreach (bool gradient in new[] { false, true })
        {
            using var vh = new VertexHelper();
            Type sinkType = core.GetType("JipperKeyViewer.KeyViewer.Rendering." + sinkName, true)!;
            // A null Mesh keeps array emission entirely managed; Finish is not called.
            object sink = Activator.CreateInstance(sinkType,
                new object?[] { sinkName == "MeshArraySink" ? null : vh })!;
            quad.Invoke(null, new object[]
            {
                sink, 10f, 90f, -20f, 40f, 0.125f, 0.75f, 0.25f, 0.875f,
                Color.red, Color.blue, gradient, -20f, 40f, Vector2.zero, Vector3.zero,
            });

            var uvs = new Vector4[4];
            var colors = new Color32[4];
            int count;
            if (sinkName == "MeshArraySink")
            {
                count = (int)sinkType.GetProperty("VertexCount")!.GetValue(sink)!;
                Array.Copy((Vector4[])sinkType.GetField("uv0s", Hidden)!.GetValue(sink)!, uvs, 4);
                Array.Copy((Color32[])sinkType.GetField("colors", Hidden)!.GetValue(sink)!, colors, 4);
            }
            else
            {
                count = vh.currentVertCount;
                var vertex = new UIVertex();
                for (int i = 0; i < 4; i++)
                {
                    vh.PopulateUIVertex(ref vertex, i);
                    uvs[i] = vertex.uv0;
                    colors[i] = vertex.color;
                }
            }
            string context = $"{sinkName}, gradient={gradient}";
            Check(count == 4 && uvs.SequenceEqual(expectedUvs),
                $"key-shape quad maps all four texture corners independently ({context})");
            Color32 lower = gradient ? Color.blue : Color.red;
            Color32 upper = Color.red;
            Check(colors[0].Equals(lower) && colors[1].Equals(lower)
                && colors[2].Equals(upper) && colors[3].Equals(upper),
                $"key-shape UV mapping preserves solid and vertical-gradient colors ({context})");
        }
    }
}
