using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private static void RainEntryFadeRegressions()
    {
        Type type = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.KvRainEntryFade", true)!;
        var alpha = Method(type, "EntryAlpha").CreateDelegate<Func<float, float, float>>();
        Check(alpha(0, 40) == 0 && alpha(20, 40) == .5f && alpha(40, 40) == 1 && alpha(200, 40) == 1,
            "entrance fade is spatial: transparent origin, half opacity midway, opaque beyond ramp");
        Check(alpha(-10, 40) == 0 && alpha(0, 0) == 1 && alpha(0, float.NaN) == 1
            && alpha(float.NaN, 40) == 0, "entrance fade disabled and malformed values remain finite");

        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        MethodInfo draw = Method(typeof(RainLayer), "DrawDrop");
        MethodInfo core = Method(typeof(RainLayer), "DrawDropCore");
        Type part = draw.GetParameters()[3].ParameterType;
        object all = Enum.ToObject(part, 0);
        object helper = Activator.CreateInstance(type, nonPublic: true)!;
        MethodInfo append = Method(type, "AppendTriangles");
        List<UIVertex> ReadStream(VertexHelper source)
        {
            var stream = new List<UIVertex>();
            var indices = (List<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(source)!;
            foreach (int index in indices)
            {
                UIVertex vertex = default;
                source.PopulateUIVertex(ref vertex, index);
                stream.Add(vertex);
            }
            return stream;
        }
        using var baseline = new VertexHelper();
        using var result = new VertexHelper();
        for (int direction = 0; direction < 4; direction++)
        {
            bool horizontal = direction >= 2;
            bool reversed = direction == 1 || direction == 2;
            var rain = new RawRain(0)
            {
                direction = direction, rect = horizontal ? new Rect(100, 70, 200, 20) : new Rect(100, 70, 20, 200),
                dNear = 0, dFar = 200, trackHeight = 200, fadePx = 40, entryFadePx = 40,
                mainColor = Color.white, ColorTop = Color.white, alpha = 1, scaleF = 1,
            };
            result.Clear();
            baseline.Clear();
            core.Invoke(layer, new object[] { baseline, rain, true, all });
            Check((bool)append.Invoke(helper, new object[] { result, ReadStream(baseline), rain })!,
                $"production rain mesh passes managed entrance clipping, direction={direction}");
            var stream = ReadStream(result);
            float Distance(UIVertex v)
            {
                float coordinate = horizontal ? v.position.x - rain.rect.xMin : v.position.y - rain.rect.yMin;
                return reversed ? 200 - coordinate : coordinate;
            }
            Check(stream.Count > 0 && stream.All(v => float.IsFinite(v.position.x) && float.IsFinite(v.position.y)),
                $"entrance fade emits finite geometry, direction={direction}");
            Check(stream.Where(v => Math.Abs(Distance(v)) < .001f).All(v => v.color.a == 0)
                && stream.Any(v => Math.Abs(Distance(v) - 40) < .001f && v.color.a == 255)
                && stream.Any(v => Math.Abs(Distance(v) - 160) < .001f && v.color.a == 255)
                && stream.Where(v => Math.Abs(Distance(v) - 200) < .001f).All(v => v.color.a == 0),
                $"entrance and exit fades stay independent with an opaque middle, direction={direction}");
            Check(stream.Chunk(3).All(triangle =>
                !(triangle.Min(Distance) < 39.99f && triangle.Max(Distance) > 40.01f)),
                $"long trails split exactly at entrance ramp boundary, direction={direction}");

            rain.entryFadePx = 0;
            baseline.Clear(); result.Clear();
            core.Invoke(layer, new object[] { baseline, rain, true, all });
            draw.Invoke(layer, new object[] { result, rain, true, all });
            var before = ReadStream(baseline); var after = ReadStream(result);
            Check(before.Count == after.Count && before.Zip(after).All(pair =>
                pair.First.position == pair.Second.position && pair.First.color.Equals(pair.Second.color)
                && pair.First.uv0 == pair.Second.uv0), $"disabled entrance fade preserves exact legacy mesh, direction={direction}");
        }
        // Synthetic textured geometry extends behind the entrance like padded glow/ghost tiles.
        var padded = new RawRain(0) { rect = new Rect(0, 0, 20, 200), dNear = 0, dFar = 200, entryFadePx = 40 };
        UIVertex V(float x, float y)
        {
            var v = UIVertex.simpleVert;
            float t = (y + 20) / 240;
            v.position = new Vector3(x, y, 0);
            v.color = new Color32(80, 120, 160, 200);
            v.uv0 = new Vector4(x / 20, t, 2 * t, 3 * t);
            v.uv1 = new Vector4(t, 4 * t, 0, 0);
            v.uv2 = new Vector4(5 * t, t, 0, 0);
            v.uv3 = new Vector4(t, 6 * t, 0, 0);
            return v;
        }
        var textured = new List<UIVertex> { V(0, -20), V(20, -20), V(20, 220), V(20, 220), V(0, 220), V(0, -20) };
        result.Clear();
        Check((bool)append.Invoke(helper, new object[] { result, textured, padded })!,
            "padded textured and ghost geometry accepts the shared entrance mask");
        var clipped = ReadStream(result);
        Check(clipped.Count > 0 && clipped.All(v => v.position.y >= -.001f)
            && clipped.Any(v => Math.Abs(v.position.y) < .001f && v.color.a == 0),
            "entrance mask clips effects behind the track origin instead of leaking glow or tiles");
        Check(clipped.All(v =>
        {
            float t = (v.position.y + 20) / 240;
            return Math.Abs(v.uv0.y - t) < .0001f && Math.Abs(v.uv0.z - 2 * t) < .0001f
                && Math.Abs(v.uv0.w - 3 * t) < .0001f && Math.Abs(v.uv1.y - 4 * t) < .0001f
                && Math.Abs(v.uv2.x - 5 * t) < .0001f && Math.Abs(v.uv3.y - 6 * t) < .0001f
                && v.color.r == 80 && v.color.g == 120 && v.color.b == 160
                && v.normal == UIVertex.simpleVert.normal && v.tangent == UIVertex.simpleVert.tangent;
        }), "entrance clipping interpolates all UV channels and preserves tint, normals and tangents");
        Check(clipped.Where(v => v.position.y >= 40).All(v => v.color.a == 200),
            "entry mask leaves the original opacity untouched beyond its band");
        result.Clear();
        for (int i = 0; i < 59999; i++) result.AddVert(UIVertex.simpleVert);
        Check(!(bool)append.Invoke(helper, new object[] { result, textured, padded })!
            && result.currentVertCount == 59999, "entrance tessellation refuses a polygon before exceeding the 60000 vertex budget");
        Method(type, "Dispose").Invoke(helper, null);

        bool Calls(MethodInfo m, string name) => EditorReviewInstructions(m).Any(i => i.member is MethodBase call && call.Name == name);
        Check(Calls(draw, "Append") && Calls(draw, "DrawDropCore") && Calls(Method(type, "Append"), "AppendTriangles"),
            "actual rain wrapper connects old emission to the tested entrance clipper");
        Type ghost = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.GhostRainLayer", true)!;
        Check(Calls(ghost.GetMethod("OnPopulateMesh", Hidden, null, new[] { typeof(VertexHelper) }, null)!, "Append"),
            "ghost tile emission connects to the same entrance clipper");
        Check(Calls(Method(typeof(RainSystem), "UpdateSingleRainDrop"), "UpdateRectAndTrail")
            && Calls(Method(typeof(RainSystem), "UpdateRectAndTrail"), "ResolveRainEntryFade"),
            "live drops resolve entry settings every update, not just when they spawn");
        MethodInfo notifier = Method(typeof(KeyViewer), "EditorRainEntryPropertyChanged");
        Check(Calls(notifier, "PushEditorHistoryNudge") && Calls(notifier, "SaveSettingsFromGui")
            && !Calls(notifier, "ClearActiveDrops") && !Calls(notifier, "ResetKeyViewer"),
            "entry edits record history and save without clearing in-flight rain or rebuilding the overlay");

        ProfileData old = JsonConvert.DeserializeObject<ProfileData>("{\"Count\":[0]}")!;
        FmNode oldNode = JsonConvert.DeserializeObject<FmNode>("{}")!;
        Check(old.RainEntryFadePx == 0 && !oldNode.UseCustomRainEntryFade && oldNode.TrailEntryFadePx == 0,
            "old profiles default to disabled entrance fade without migration");
        var node = new FmNode { UseCustomRainEntryFade = true, TrailEntryFadePx = 0 };
        var copy = JsonConvert.DeserializeObject<FmNode>(JsonConvert.SerializeObject(node))!;
        Check(copy.UseCustomRainEntryFade && copy.TrailEntryFadePx == 0,
            "node can explicitly disable inherited entrance fade and round-trip that choice");
        var resolve = Method(typeof(RainSystem), "ResolveRainEntryFade").CreateDelegate<Func<FmNode, ProfileData, float>>();
        var data = new ProfileData { RainEntryFadePx = 70 };
        Check(resolve(null!, data) == 70 && resolve(new FmNode { TrailEntryFadePx = 20 }, data) == 70
            && resolve(node, data) == 0, "global inheritance and explicit node zero remain independent of exit fade");
        node.TrailEntryFadePx = 500;
        Check(resolve(node, data) == 500, "node entrance fade preserves its editor maximum of 500 pixels");
        node.TrailEntryFadePx = float.NaN; data.RainEntryFadePx = float.PositiveInfinity;
        Check(resolve(node, data) == 0 && resolve(null!, data) == 0, "non-finite entry settings fall back to disabled before rendering");
    }
}
