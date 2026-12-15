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
    private static UIVertex[] MasterReviewVertices(VertexHelper mesh)
    {
        var vertices = new UIVertex[mesh.currentVertCount];
        for (int i = 0; i < vertices.Length; i++) mesh.PopulateUIVertex(ref vertices[i], i);
        return vertices;
    }

    private static void MasterReviewRainMesh()
    {
        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        MethodInfo core = Method(typeof(RainLayer), "DrawDropCore");
        object all = Enum.Parse(core.GetParameters()[3].ParameterType, "All");
        Type fadeType = typeof(RainLayer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.KvRainEntryFade", true)!;
        object fade = Activator.CreateInstance(fadeType, nonPublic: true)!;
        MethodInfo append = Method(fadeType, "AppendTriangles");
        using var source = new VertexHelper();
        using var target = new VertexHelper();
        try
        {
            for (int direction = 0; direction < 4; direction++)
            {
                bool horizontal = direction >= 2, reversed = direction == 1 || direction == 2;
                var drop = new RawRain(0) { direction = direction, dNear = 0, dFar = 100, trackHeight = 100,
                    entryFadePx = 100, fadePx = 100, rect = horizontal ? new Rect(0, 0, 100, 8) : new Rect(0, 0, 8, 100) };
                source.Clear(); target.Clear();
                core.Invoke(layer, new object[] { source, drop, true, all });
                var vertices = MasterReviewVertices(source);
                var indices = (List<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(source)!;
                var stream = indices.Select(i => vertices[i]).ToList();
                Check((bool)append.Invoke(fade, new object[] { target, stream, drop })!,
                    $"overlapping fades fit at direction {direction}");
                float Axis(UIVertex v) => horizontal ? v.position.x : v.position.y;
                float Distance(UIVertex v) => reversed ? 100 - Axis(v) : Axis(v);
                var overlap = MasterReviewVertices(target);
                Check(overlap.Any(v => Math.Abs(Distance(v) - 50) < .001f && Math.Abs(v.color.a - 64) <= 1)
                    && overlap.Where(v => Distance(v) < .001f || Distance(v) > 99.999f).All(v => v.color.a == 0),
                    $"both 100px ramps remain visible at their 25%-alpha midpoint, direction={direction}");

                foreach (bool entry in new[] { false, true })
                foreach (bool dotted in new[] { false, true })
                {
                    drop.dotted = dotted; drop.dotLength = 100; drop.gapLength = 10;
                    drop.entryFadePx = entry ? 100 : 0; drop.fadePx = entry ? 0 : 100;
                    drop.mainColor = new Color(1, 1, 1, entry ? 1 : 0);
                    drop.ColorTop = new Color(1, 1, 1, entry ? 0 : 1);
                    source.Clear(); target.Clear();
                    core.Invoke(layer, new object[] { source, drop, true, all });
                    var body = MasterReviewVertices(source);
                    if (entry)
                    {
                        var input = indices.Select(i => body[i]).ToList();
                        append.Invoke(fade, new object[] { target, input, drop });
                        body = MasterReviewVertices(target);
                    }
                    Check(body.Any(v => Math.Abs(Distance(v) - 50) < .001f && Math.Abs(v.color.a - 64) <= 1),
                        $"opposing tint and spatial mask remain visible, entry={entry} dotted={dotted} direction={direction}");
                }
                drop.dotted = false;
                drop.entryFadePx = drop.fadePx = 0;
                drop.mainColor = new Color(1, 1, 1, .5f); drop.ColorTop = new Color(1, 1, 1, 0);
                source.Clear();
                core.Invoke(layer, new object[] { source, drop, true, all });
                Check(MasterReviewVertices(source).All(v => v.color.a == (Distance(v) == 0 ? 128 : 0)),
                    $"solid body retains independent near/far alpha, direction={direction}");

                drop.ColorTop = drop.mainColor;
                drop.rect = horizontal ? new Rect(0, 0, 200, 8) : new Rect(0, 0, 8, 200);
                drop.trackHeight = drop.dFar = 200; drop.fadePx = 40;
                source.Clear();
                Method(typeof(RainLayer), "DrawSpriteDrop").Invoke(layer, new object[] { source, drop, drop.rect });
                var sprite = MasterReviewVertices(source);
                float SpriteD(UIVertex v) => reversed ? 200 - Axis(v) : Axis(v);
                Check(sprite.Length >= 6 && sprite.Any(v => Math.Abs(SpriteD(v) - 160) < .001f && v.color.a == 128)
                    && sprite.All(v => SpriteD(v) >= 199.999f ? v.color.a == 0 : v.color.a == 128),
                    $"sprite keeps its alpha through the first 160 pixels and fades only the last 40, direction={direction}");
                Check(sprite.All(v => Math.Abs((horizontal ? v.uv0.x : v.uv0.y) - Axis(v) / 200f) < 1e-4f),
                    $"sprite UV stays continuous through the fade boundary, direction={direction}");
            }
            var crowded = new RawRain(0) { direction = 2, rect = new Rect(0, 0, 200, 80),
                dNear = 0, dFar = 200, trackHeight = 200, fadePx = 200, entryFadePx = 200,
                dotted = true, dotLength = 1, gapLength = 1, outlineEnabled = true, outlineWidth = 2,
                shadowEnabled = true, glowEnabled = true, glowRange = 20, outlineCornerRadius = 16,
                mainColor = new Color(1, 0, 0, 1), ColorTop = new Color(0, 0, 1, .2f) };
            source.Clear();
            core.Invoke(layer, new object[] { source, crowded, true, all });
            var denseVertices = MasterReviewVertices(source);
            var denseIndices = (List<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(source)!;
            var denseStream = denseIndices.Select(i => denseVertices[i]).ToList();
            var clip = append.CreateDelegate<Func<VertexHelper, List<UIVertex>, RawRain, bool>>(fade);
            var denseData = new ProfileData { EnableRainDotted = true, EnableRainGlow = true,
                EnableRainGradient = true, RainEntryFadePx = 200, RainFadePx = 200 };
            var system = new RainSystem(new KeyViewerSettings { Data = denseData });
            Method(typeof(RainSystem), "SyncCachedSpeeds").Invoke(system, null);
            int budget = (int)Method(typeof(RainSystem), "CurrentLayerVertexCost").Invoke(system, new object[] { crowded })!;
            target.Clear();
            bool fits = true;
            for (int i = 0; i < 60000 / budget; i++) fits &= clip(target, denseStream, crowded);
            Check(fits && target.currentVertCount > 0 && target.currentVertCount <= 60000,
                "all admitted 24-dot trails fit with directional borders, glow, shadow, tint and both fades");

            var drawDots = Method(typeof(RainLayer), "DrawDottedRainRect").CreateDelegate<
                Action<VertexHelper, RawRain, Rect, Color, Color, bool, bool, bool>>();
            for (int i = 0; i < 32; i++)
            {
                source.Clear(); target.Clear();
                drawDots(source, crowded, crowded.rect, crowded.mainColor, crowded.ColorTop, true, true, true);
                clip(target, denseStream, crowded);
            }
            long allocated = GC.GetAllocatedBytesForCurrentThread();
            for (int i = 0; i < 64; i++)
            {
                source.Clear(); target.Clear();
                drawDots(source, crowded, crowded.rect, crowded.mainColor, crowded.ColorTop, true, true, true);
                clip(target, denseStream, crowded);
            }
            Check(GC.GetAllocatedBytesForCurrentThread() == allocated,
                "steady-state directional segmentation and overlapping fade clipping allocate zero managed bytes");
        }
        finally { Method(fadeType, "Dispose").Invoke(fade, null); }
    }

    private static void MasterReviewRainSpritesAndDots()
    {
        var data = new ProfileData { UseRainSpriteList = true, RainSprites = new List<RainSpriteConfig>
        {
            new() { Path = "", Count = 5 }, new() { Path = "A.png", Count = 2, CornerRadius = 3 },
            new() { Path = "B.png", Count = 1, CornerRadius = 10 },
        } };
        var choose = Method(typeof(RainSystem), "NextRainSprite")
            .CreateDelegate<Func<Key, List<RainSpriteConfig>, RainSpriteConfig?>>();
        var key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
        key.rainList = new List<RawRain>();
        string Pick() => choose(key, data.RainSprites)!.Path;
        string first = Pick();
        key.rainList.Add(new RawRain(0) { isGhost = true });
        string second = Pick();
        key.rainList.Clear();
        Check(first == "A.png" && second == "A.png" && Pick() == "B.png" && Pick() == "A.png",
            "image repeats advance on ordinary emissions, independent of surviving drops and ghosts");
        var other = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
        Check(choose(other, data.RainSprites)!.Path == "A.png", "another key starts its own image sequence");
        bool Calls(MethodInfo caller, string name) => EditorReviewInstructions(caller).Any(i => i.member?.Name == name);
        Check(Calls(Method(typeof(RainSystem), "ApplyRainSpriteList"), "NextRainSprite")
            && Calls(Method(typeof(RainSystem), "ApplyRainSpriteList"), "CornerRadius")
            && Calls(Method(typeof(RainLayer), "DrawRainGlow"), "spriteGlowCornerRadius"),
            "selected image actually supplies its glow radius to the production emitter");

        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        var core = Method(typeof(RainLayer), "DrawDropCore");
        object effects = Enum.Parse(core.GetParameters()[3].ParameterType, "Effects");
        object body = Enum.Parse(core.GetParameters()[3].ParameterType, "Body");
        using var mesh = new VertexHelper();
        for (int direction = 0; direction < 4; direction++)
        {
            bool horizontal = direction >= 2, reversed = direction == 1 || direction == 2;
            var rain = new RawRain(0) { direction = direction, dotted = true, dotLength = 10, gapLength = 10,
                rect = horizontal ? new Rect(0, 0, 15, 5) : new Rect(0, 0, 5, 15),
                dNear = 0, dFar = 15, trackHeight = 100, outlineEnabled = true, outlineWidth = 1 };
            mesh.Clear();
            core.Invoke(layer, new object[] { mesh, rain, true, body });
            var points = MasterReviewVertices(mesh);
            float D(UIVertex v) { float axis = horizontal ? v.position.x : v.position.y; return reversed ? 15 - axis : axis; }
            Check(points.Length == 4 && points.Min(D) == 0 && points.Max(D) == 10,
                $"first growing dot starts at the key edge, direction={direction}");
            foreach (int sides in new[] { 0, 1, 2 })
            {
                rain.outlineSides = sides;
                mesh.Clear();
                core.Invoke(layer, new object[] { mesh, rain, false, effects });
                var outline = MasterReviewVertices(mesh);
                var indices = (List<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(mesh)!;
                var bounds = Rect.MinMaxRect(points.Min(v => v.position.x), points.Min(v => v.position.y),
                    points.Max(v => v.position.x), points.Max(v => v.position.y));
                bool selectedFacesOnly = indices.Chunk(3).All(triangle =>
                {
                    var vertices = triangle.Select(i => outline[i].position).ToArray();
                    bool vertical = vertices.All(v => v.x <= bounds.xMin) || vertices.All(v => v.x >= bounds.xMax);
                    bool caps = vertices.All(v => v.y <= bounds.yMin) || vertices.All(v => v.y >= bounds.yMax);
                    return sides == 1 ? vertical : sides == 2 ? caps : vertical || caps;
                });
                float area = ReviewTriangleArea(outline.Select(v => v.position).ToArray(), indices.ToArray());
                float expected = sides == 1 ? 2 * (bounds.height + 2) : sides == 2 ? 2 * (bounds.width + 2)
                    : 2 * (bounds.height + bounds.width) + 4;
                Check(selectedFacesOnly && area == expected,
                    $"dotted outline covers the selected faces exactly once, direction={direction}, sides={sides}");
            }
        }
    }
}
