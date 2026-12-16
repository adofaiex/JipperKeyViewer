using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private static void RainEntryBudgetRegressions()
    {
        var data = new ProfileData
        {
            EnableRainDotted = false, EnableRainGlow = false, EnableRainRoundedOutline = false,
            EnableRainGradient = true, RainFadePx = 40,
            CustomNodes = new List<FmNode> { new FmNode() },
        };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        MethodInfo sync = Method(typeof(RainSystem), "SyncCachedSpeeds");
        var priced = new RawRain(0) { outlineEnabled = true, outlineWidth = 2, shadowEnabled = true };
        var live = (HashSet<RawRain>)typeof(RainSystem).GetField("liveDrops", Hidden)!.GetValue(system)!;
        var nodeField = typeof(RawRain).GetField("BudgetNode", Hidden)!;
        nodeField.SetValue(priced, data.CustomNodes[0]);
        live.Add(priced);
        int Budget()
        {
            sync.Invoke(system, null);
            return (int)(long)typeof(RainSystem).GetField("liveLayerVertices", Hidden)!.GetValue(system)!;
        }
        Check(Budget() == 32, "the admitted square body, outline and shadow reserve 32 vertices with exit-only fade");

        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        MethodInfo core = Method(typeof(RainLayer), "DrawDropCore");
        object all = Enum.ToObject(core.GetParameters()[3].ParameterType, 0);
        Type type = typeof(RainLayer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.KvRainEntryFade", true)!;
        object helper = Activator.CreateInstance(type, nonPublic: true)!;
        MethodInfo append = Method(type, "AppendTriangles");
        using var source = new VertexHelper();
        using var result = new VertexHelper();
        List<UIVertex> Stream()
        {
            var vertices = new List<UIVertex>();
            var indices = (List<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(source)!;
            foreach (int index in indices)
            {
                UIVertex vertex = default;
                source.PopulateUIVertex(ref vertex, index);
                vertices.Add(vertex);
            }
            return vertices;
        }
        try
        {
            data.RainEntryFadePx = 40;
            int enabledBudget = Budget();
            for (int direction = 0; direction < 4; direction++)
            {
                var rain = new RawRain(0)
                {
                    direction = direction,
                    rect = direction >= 2 ? new Rect(100, 70, 200, 20) : new Rect(100, 70, 20, 200),
                    dNear = 0, dFar = 200, trackHeight = 200, fadePx = 40, entryFadePx = 40,
                    mainColor = Color.white, ColorTop = Color.white, alpha = 1, scaleF = 1,
                    outlineEnabled = true, outlineWidth = 2, outlineColor = Color.white,
                    shadowEnabled = true, shadowColor = Color.white,
                };
                source.Clear(); result.Clear();
                core.Invoke(layer, new object[] { source, rain, true, all });
                var triangles = Stream();
                Check((bool)append.Invoke(helper, new object[] { result, triangles, rain })!
                    && result.currentVertCount <= enabledBudget,
                    $"live entrance budget covers full body/shadow/outline/exit geometry, direction={direction}; actual={result.currentVertCount}, budget={enabledBudget}");
                int limit = 60000 / enabledBudget;
                result.Clear();
                bool fits = true;
                for (int i = 0; i < limit; i++)
                    if (!(bool)append.Invoke(helper, new object[] { result, triangles, rain })!) { fits = false; break; }
                Check(fits && result.currentVertCount <= 60000,
                    $"all drops admitted by entrance budget fit the production mesh, direction={direction}");
            }
            data.RainEntryFadePx = 0;
            Check(Budget() == 32, "turning the global entrance fade off restores the old budget immediately");
            var node = data.CustomNodes[0];
            node.UseCustomRainEntryFade = true;
            node.TrailEntryFadePx = 40;
            Method(typeof(RainSystem), "InvalidateGeometryBudget").Invoke(system, null);
            Check(Budget() == enabledBudget,
                "same-size FreeMake entrance override edits invalidate the cached live budget");
            node.TrailEntryFadePx = 0;
            Method(typeof(RainSystem), "InvalidateGeometryBudget").Invoke(system, null);
            Check(Budget() == 32, "explicit node zero restores the old geometry budget without clearing drops");
            node.TrailEntryFadePx = 40;
            Method(typeof(RainSystem), "InvalidateGeometryBudget").Invoke(system, null);
            Check(Budget() == enabledBudget, "positive node override enables the entrance budget again");
            data.CustomNodes = new List<FmNode> { new FmNode() };
            system.ClearActiveDrops(null!);
            Check(Budget() == 0 && live.Count == 0, "document rebuild releases the entire entrance budget even with no key array");
            bool Calls(MethodInfo method, string name) => EditorReviewInstructions(method)
                .Any(i => i.member is MethodBase call && call.Name == name);
            Check(Calls(Method(typeof(JipperKeyViewer.KeyViewer.KeyViewer), "EditorRainEntryPropertyChanged"), "InvalidateGeometryBudget"),
                "the real FreeMake live-edit handler invalidates the geometry estimate");
            var spawnCalls = EditorReviewInstructions(Method(typeof(RainSystem), "CreateRainDropForKey"))
                .Where(i => i.member is MethodBase).Select(i => ((MethodBase)i.member!).Name).ToList();
            Check(spawnCalls.IndexOf("SyncCachedSpeeds") >= 0 && spawnCalls.IndexOf("SyncCachedSpeeds") < spawnCalls.IndexOf("GetRawRain")
                && spawnCalls.IndexOf("ApplyNodeRainOverrides") < spawnCalls.IndexOf("CurrentLayerVertexCost")
                && spawnCalls.IndexOf("CurrentLayerVertexCost") < spawnCalls.IndexOf("ReturnRawRain"),
                "first spawn refreshes live prices, resolves the candidate's geometry, then prices it before eviction (IL only)");
        }
        finally { Method(type, "Dispose").Invoke(helper, null); }
    }
}
