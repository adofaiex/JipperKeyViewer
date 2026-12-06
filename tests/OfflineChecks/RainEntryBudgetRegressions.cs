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
            CustomNodes = new List<FmNode> { new FmNode() },
        };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        MethodInfo sync = Method(typeof(RainSystem), "SyncCachedSpeeds");
        int Budget()
        {
            sync.Invoke(system, null);
            return (int)typeof(RainSystem).GetField("worstRainVertsPerDrop", Hidden)!.GetValue(system)!;
        }
        Check(Budget() == 48, "disabled entrance fade preserves the ordinary 48-vertex rain budget");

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
                int limit = (int)Method(typeof(RainSystem), "MaxTotalLiveDropsForVerts").Invoke(null, new object[] { enabledBudget })!;
                result.Clear();
                bool fits = true;
                for (int i = 0; i < limit; i++)
                    if (!(bool)append.Invoke(helper, new object[] { result, triangles, rain })!) { fits = false; break; }
                Check(fits && result.currentVertCount <= 60000,
                    $"all drops admitted by entrance budget fit the production mesh, direction={direction}");
            }
            data.RainEntryFadePx = 0;
            Check(Budget() == 48, "turning the global entrance fade off restores the old budget immediately");
            var node = data.CustomNodes[0];
            node.UseCustomRainEntryFade = true;
            node.TrailEntryFadePx = 40;
            Method(typeof(RainSystem), "InvalidateGeometryBudget").Invoke(system, null);
            Check(Budget() == enabledBudget,
                "same-size FreeMake entrance override edits invalidate the cached live budget");
            node.TrailEntryFadePx = 0;
            Method(typeof(RainSystem), "InvalidateGeometryBudget").Invoke(system, null);
            Check(Budget() == 48, "explicit node zero restores the old geometry budget without clearing drops");
            node.TrailEntryFadePx = 40;
            Method(typeof(RainSystem), "InvalidateGeometryBudget").Invoke(system, null);
            Check(Budget() == enabledBudget, "positive node override enables the entrance budget again");
            data.CustomNodes = new List<FmNode> { new FmNode() };
            system.ClearActiveDrops(null!);
            Check(Budget() == 48, "document rebuild invalidates entrance budget even with the same node count and no drops");
            bool Calls(MethodInfo method, string name) => EditorReviewInstructions(method)
                .Any(i => i.member is MethodBase call && call.Name == name);
            Check(Calls(Method(typeof(JipperKeyViewer.KeyViewer.KeyViewer), "EditorRainEntryPropertyChanged"), "InvalidateGeometryBudget"),
                "the real FreeMake live-edit handler invalidates the geometry estimate");
            var spawnCalls = EditorReviewInstructions(Method(typeof(RainSystem), "CreateRainDropForKey"))
                .Where(i => i.member is MethodBase).Select(i => ((MethodBase)i.member!).Name).ToList();
            Check(spawnCalls.IndexOf("SyncCachedSpeeds") >= 0
                && spawnCalls.IndexOf("SyncCachedSpeeds") < spawnCalls.IndexOf("MaxTotalLiveDropsForVerts")
                && spawnCalls.IndexOf("MaxTotalLiveDropsForVerts") < spawnCalls.IndexOf("GetRawRain"),
                "first spawn and live edits refresh the budget before admission or acquiring a pooled drop (IL only)");
        }
        finally { Method(type, "Dispose").Invoke(helper, null); }
    }
}
