using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private static void ReviewRenderingRegressions()
    {
        ReviewRainUvAndEase();
        ReviewShapeRings();
        ReviewGlowAndSides();
        ReviewStartupAndTextWiring();
    }

    private static void ReviewRainUvAndEase()
    {
        using var vh = new VertexHelper();
        Method(typeof(RainLayer), "AddQuad").Invoke(null, new object[]
        {
            vh, 10f, 90f, -20f, 40f, .125f, .75f, .25f, .875f, Color.red, Color.blue
        });
        var expected = new[] { new Vector2(.125f,.25f), new Vector2(.75f,.25f),
            new Vector2(.75f,.875f), new Vector2(.125f,.875f) };
        for (int i = 0; i < 4; i++)
        {
            UIVertex v = default;
            vh.PopulateUIVertex(ref v, i);
            Check(v.uv0.x == expected[i].x && v.uv0.y == expected[i].y,
                "ghost rain quad preserves distinct corner UV " + i);
        }
        var sample = Method(typeof(RainSystem), "SampleRainPressWeight")
            .CreateDelegate<Func<float, float, bool, string, float, float>>();
        foreach (bool pressed in new[] { false, true })
        {
            foreach (float duration in new[] { 0f, -1f, float.NaN, float.PositiveInfinity })
                Check(sample(10f, duration, pressed, "linear", 10f) == (pressed ? 1f : 0f),
                    $"rain weight snaps to target for duration={duration}, pressed={pressed}");
            Check(sample(-1f, 100f, pressed, "linear", 10f) == (pressed ? 1f : 0f),
                "rain weight without an edge starts at its target: " + pressed);
            foreach (float t in new[] { 0f, .25f, .5f, 1f, 2f })
            {
                float expectedWeight = pressed ? Math.Min(t, 1f) : 1f - Math.Min(t, 1f);
                Check(Math.Abs(sample(10f, 1000f, pressed, "linear", 10f + t) - expectedWeight) < 1e-5f,
                    $"rain pressed weight follows edge, pressed={pressed} progress={t}");
            }
        }
    }

    private static void ReviewShapeRings()
    {
        Type layerType = typeof(KeyShapeLayer);
        object layer = RuntimeHelpers.GetUninitializedObject(layerType);
        layerType.GetField("isOutline", Hidden)!.SetValue(layer, true);
        FieldInfo contextField = layerType.GetField("sBorderSideContext", Hidden)!;
        Type contextType = contextField.FieldType;
        Type colorsType = layerType.GetNestedType("BorderSideColors", BindingFlags.NonPublic)!;
        string[] names = { "Top", "Right", "Bottom", "Left", "TopLeft", "TopRight", "BottomRight", "BottomLeft" };
        Color[] colors = Enumerable.Range(1, 8).Select(i => new Color(i / 10f, .2f, .3f, .5f)).ToArray();
        object palette = Activator.CreateInstance(colorsType)!;
        for (int i = 0; i < names.Length; i++) colorsType.GetField(names[i])!.SetValue(palette, colors[i]);
        object Context(Rect rect, float border, float radius)
        {
            object c = Activator.CreateInstance(contextType)!;
            contextType.GetField("Active")!.SetValue(c, true);
            contextType.GetField("Rect")!.SetValue(c, rect);
            contextType.GetField("Border")!.SetValue(c, border);
            contextType.GetField("Radius")!.SetValue(c, radius);
            contextType.GetField("Colors")!.SetValue(c, palette);
            return c;
        }
        object? previousContext = contextField.GetValue(null);
        try
        {
            foreach (string sinkName in new[] { "MeshArraySink", "VertexHelperSink" })
            {
                using var vh = new VertexHelper();
                Type sinkType = layerType.Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering." + sinkName, true)!;
                object sink = Activator.CreateInstance(sinkType, new object?[] { sinkName == "MeshArraySink" ? null : vh })!;
                void Clear() => sinkType.GetMethod("Clear")!.Invoke(sink, null);
                (Vector3[] positions, Color32[] colors, int[] indices) Data()
                {
                    if (sinkName == "MeshArraySink")
                    {
                        int n = (int)sinkType.GetProperty("VertexCount")!.GetValue(sink)!;
                        int ni = (int)sinkType.GetField("indexCount", Hidden)!.GetValue(sink)!;
                        return (((Vector3[])sinkType.GetField("positions", Hidden)!.GetValue(sink)!)[..n],
                            ((Color32[])sinkType.GetField("colors", Hidden)!.GetValue(sink)!)[..n],
                            ((int[])sinkType.GetField("indices", Hidden)!.GetValue(sink)!)[..ni]);
                    }
                    var ps = new Vector3[vh.currentVertCount];
                    var cs = new Color32[ps.Length];
                    for (int i = 0; i < ps.Length; i++)
                    { UIVertex v = default; vh.PopulateUIVertex(ref v, i); ps[i] = v.position; cs[i] = v.color; }
                    return (ps, cs, ((IEnumerable<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(vh)!).ToArray());
                }
                var rect = new Rect(0, 0, 100, 50);
                contextField.SetValue(null, Context(rect, 8f, 0f));
                Method(layerType, "DrawSquareRing").Invoke(layer,
                    new object[] { sink, rect, Color.white, Color.white, false, 8f, Vector3.zero });
                var square = Data();
                Check(Math.Abs(ReviewTriangleArea(square.positions, square.indices) - (5000f - 84f * 34f)) < .01f,
                    "square border has no overlapping corner area: " + sinkName);
                Check(colors.All(c => square.colors.Any(v => v.r == ((Color32)c).r)) && square.colors.All(c => c.a == 128),
                    "all eight independent translucent side/corner colors are emitted: " + sinkName);
                Clear();
                contextField.SetValue(null, Activator.CreateInstance(contextType));
                Method(layerType, "DrawSquareRing").Invoke(layer,
                    new object[] { sink, rect, Color.red, Color.blue, true, 25f, Vector3.zero });
                var full = Data();
                Check(Math.Abs(ReviewTriangleArea(full.positions, full.indices) - 5000f) < .01f
                    && full.colors.Any(c => c.r == 255) && full.colors.Any(c => c.b == 255),
                    "fully inset square keeps full area and vertical gradient: " + sinkName);
                foreach (Rect r in new[] { rect, new Rect(10, -40, 50, 100), new Rect(0, 0, 50, 50) })
                foreach (float b in new[] { 24f, 25f, 50f })
                {
                    Clear();
                    contextField.SetValue(null, Context(r, Math.Min(b, 25f), 12f));
                    Method(layerType, "DrawRounded").Invoke(layer,
                        new object[] { sink, r, Color.white, Color.white, false, 12f, b, Vector3.zero });
                    var ring = Data();
                    float area = ReviewTriangleArea(ring.positions, ring.indices);
                    // A 12px quarter-circle polygon has at least the area of a single chord per corner.
                    float minimumOuterArea = r.width * r.height - 2f * 12f * 12f;
                    float inset = Math.Min(b, Math.Min(r.width, r.height) / 2f);
                    float maxHole = (r.width - 2f * inset) * (r.height - 2f * inset);
                    Check(area >= minimumOuterArea - maxHole - .1f && area <= r.width * r.height + .1f
                        && ring.positions.All(p => float.IsFinite(p.x) && float.IsFinite(p.y)
                            && p.x >= r.xMin - .001f && p.x <= r.xMax + .001f
                            && p.y >= r.yMin - .001f && p.y <= r.yMax + .001f),
                        $"thick rounded border keeps outer contour and area: {sinkName} {r.width}x{r.height} border={b}");
                    Check(ring.colors.Select(c => c.r).Distinct().Count() >= 4,
                        "thick rounded border retains segmented colors: " + sinkName + " border=" + b);
                }
            }
        }
        finally { contextField.SetValue(null, previousContext); }
    }

    private static float ReviewTriangleArea(Vector3[] positions, int[] indices)
    {
        float area = 0f;
        for (int i = 0; i < indices.Length; i += 3)
        {
            Vector3 a = positions[indices[i]], b = positions[indices[i + 1]], c = positions[indices[i + 2]];
            area += Math.Abs((b.x - a.x) * (c.y - a.y) - (b.y - a.y) * (c.x - a.x)) * .5f;
        }
        return area;
    }

    private static void ReviewGlowAndSides()
    {
        using var vh = new VertexHelper();
        foreach (bool horizontal in new[] { false, true })
        foreach (bool reversed in new[] { false, true })
        foreach (float radius in new[] { 0f, 12f })
        {
            vh.Clear();
            Method(typeof(RainLayer), "DrawRoundedRainGlowRing").Invoke(null, new object[]
            { vh, new Rect(10, 20, 80, 200), radius, 16f, Color.white, 0f, 200f, 1000f, 0f, 200f, true, horizontal, reversed });
            var vertices = new UIVertex[vh.currentVertCount];
            for (int i = 0; i < vertices.Length; i++) vh.PopulateUIVertex(ref vertices[i], i);
            var indices = ((IEnumerable<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(vh)!).ToArray();
            Check(vertices.Length > 0 && vertices.Length <= 208
                && ReviewTriangleArea(vertices.Select(v => v.position).ToArray(), indices) > 8000f,
                $"glow has actual range-wide area, radius={radius} horizontal={horizontal} reversed={reversed}");
            Check(vertices.Min(v => v.position.x) == -6f && vertices.Max(v => v.position.x) == 106f
                && vertices.Min(v => v.position.y) == 4f && vertices.Max(v => v.position.y) == 236f
                && vertices.Any(v => v.color.a == 255) && vertices.Any(v => v.color.a == 0),
                "glow extends exactly pad from body, fades opaque edge to transparent exterior");
        }
        foreach (bool rounded in new[] { false, true })
        foreach (int sides in new[] { 1, 2 })
        {
            vh.Clear();
            if (rounded)
                Method(typeof(RainLayer), "DrawRoundedRainOutline").Invoke(null, new object[]
                { vh, new Rect(0,0,80,200), 2f, 12f, sides, Color.white, 0f,200f,1000f,0f,200f,true,false,false });
            else
                Method(typeof(RainLayer), "DrawRainOutlineBySide").Invoke(null, new object[]
                { vh, new Rect(0,0,80,200), 2f, sides, Color.white, 0f,200f,1000f,0f,200f,true,false,false });
            bool directionCorrect = vh.currentVertCount >= 8;
            for (int i = 0; i < 8; i++)
            {
                UIVertex v = default; vh.PopulateUIVertex(ref v, i);
                directionCorrect &= sides == 1 ? v.position.x <= 0 || v.position.x >= 80
                    : v.position.y <= 0 || v.position.y >= 200;
            }
            Check(directionCorrect, $"rain sides={sides} follows GUI axis, rounded={rounded}");
        }
    }

    private static void ReviewStartupAndTextWiring()
    {
        Type viewer = typeof(KeyViewer);
        object component = RuntimeHelpers.GetUninitializedObject(viewer);
        var initialized = viewer.GetProperty("ComponentInitialized", Hidden)!;
        var startup = viewer.GetProperty("StartupSucceeded", Hidden)!;
        FieldInfo settings = viewer.GetField("Settings", BindingFlags.Public | BindingFlags.Static)!;
        object? original = settings.GetValue(null);
        try
        {
            var s = new KeyViewerSettings();
            s.Data.Enabled = false;
            settings.SetValue(null, s);
            Check(!(bool)startup.GetValue(component)!, "startup rejects a host whose Awake did not complete");
            initialized.SetValue(component, true);
            Check((bool)startup.GetValue(component)! && (bool)Method(viewer, "EnableKeyViewer").Invoke(component, null)!,
                "intentionally hidden display counts as initialized without creating Unity objects");
            s.Data.Enabled = true;
            Check(!(bool)startup.GetValue(component)!, "missing child overlay cannot latch startup success");
        }
        finally { settings.SetValue(null, original); }
        var init = EditorReviewInstructions(Method(typeof(JipperKeyViewer.Main), "EnableKeyViewer"));
        Check(init.Any(i => i.member?.Name == "AddComponent")
            && init.Any(i => i.member?.Name == "get_ComponentInitialized")
            && init.Any(i => i.member?.Name == "get_StartupSucceeded"),
            "compiled startup creates host, checks Awake completion and returns actual build result (IL only)");
        Check(EditorReviewInstructions(Method(viewer, "OnDestroy")).Any(i => i.member?.Name == "ReleaseSourceFonts"),
            "component destruction is wired to release owned source fonts (IL only)");
        var d = new ProfileData { EnableForegroundBlur = false };
        var n = new FmNode { UseCustomTextStyle = false, UseForegroundBlur = true, ForegroundBlurRadius = 4f };
        Check(KvTextStyle.Resolve(d, n, KvTextKind.KeyLabel).Blur && KvTextStyle.Resolve(d, n, KvTextKind.Count).Blur,
            "foreground blur resolves independently of node outline/shadow overrides");
        Check(EditorReviewInstructions(Method(viewer, "ApplyCustomTextStyles")).Any(i => i.member?.Name == "UseForegroundBlur"),
            "creation path admits standalone node foreground blur (IL only)");
        MethodInfo updateText = viewer.GetMethods(Hidden).Single(m => m.Name.StartsWith("<UpdateAllFonts>g__UpdateText|", StringComparison.Ordinal));
        var instructions = EditorReviewInstructions(updateText);
        int resolve = instructions.FindIndex(i => i.member is MethodBase m && m.DeclaringType == typeof(KvTextStyle) && m.Name == "Resolve");
        Check(resolve >= 0 && !instructions.Take(resolve).Any(i => i.member?.Name == "UseCustomTextStyle")
            && instructions.Skip(resolve).Any(i => i.member?.Name == "UseCustomTextStyle"),
            "font refresh passes node to material resolver but keeps font-style inheritance gate (IL only)");
    }
}
