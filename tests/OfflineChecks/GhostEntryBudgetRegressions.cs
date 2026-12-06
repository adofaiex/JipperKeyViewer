using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private static void GhostEntryBudgetRegressions()
    {
        Type ghostType = typeof(RainLayer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.GhostRainLayer", true)!;
        Type fadeType = ghostType.Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.KvRainEntryFade", true)!;
        var data = new ProfileData { RainEntryFadePx = 40, EnablePressAnimationOnRain = false };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        Method(typeof(RainSystem), "SyncCachedSpeeds").Invoke(system, null);
        using var source = new VertexHelper();
        using var result = new VertexHelper();
        object helper = Activator.CreateInstance(fadeType, nonPublic: true)!;
        MethodInfo append = Method(fadeType, "AppendTriangles");
        try
        {
            Method(ghostType, "DrawTiledWithBorder").Invoke(null, new object[]
            {
                source, new Rect(0, 0, 50, 1000), Color.white,
                1f, 1f, 1f, 1f, 10f, 40f, 0f, .1f, .9f, 1f, 0f, .1f, .9f, 1f
            });
            Check(source.currentVertCount == 756, "legal 5x25 ghost tiling emits 756 source vertices");
            var triangles = new List<UIVertex>();
            foreach (int index in (List<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(source)!)
            {
                UIVertex vertex = default;
                source.PopulateUIVertex(ref vertex, index);
                triangles.Add(vertex);
            }
            var rain = new RawRain(0) { isGhost = true, NodeWidth = 50, NodeHeight = 1000,
                rect = new Rect(0, 0, 50, 1000), dNear = 0, dFar = 1000, entryFadePx = 40, scaleF = 1 };
            append.Invoke(helper, new object[] { result, triangles, rain });
            Check(result.currentVertCount == 1190, "production entrance clipper emits 1190 vertices for the tiled ghost");

            MethodInfo admit = Method(typeof(RainSystem), "CanAdmitGhostEntryDrop");
            MethodInfo cost = Method(typeof(RainSystem), "GhostEntryVertexCost");
            object ghost = RuntimeHelpers.GetUninitializedObject(ghostType);
            Type specType = ghostType.GetNestedType("TileBudget", BindingFlags.NonPublic)!;
            object Spec(Vector4 border, float w, float h, bool single = false)
                => Activator.CreateInstance(specType, new object[] { border, w, h, single })!;
            int Bound(object spec, float w, float h) => (int)Method(specType, "MaxSourceVertices").Invoke(spec, new object[] { w, h })!;
            object tiled = Spec(Vector4.one, 10, 40);
            ghostType.GetField("tileBudget", Hidden)!.SetValue(ghost, tiled);
            typeof(RainSystem).GetField("GhostLayer", Hidden)!.SetValue(system, ghost);
            var live = (List<RawRain>)typeof(RainSystem).GetField("ghostBudgetDrops", Hidden)!.GetValue(system)!;
            bool Admit(RawRain drop, FmNode? node = null) => (bool)admit.Invoke(system, new object[] { drop, node! })!;
            int Cost(RawRain drop, FmNode? node = null) => (int)cost.Invoke(system, new object[] { drop, node! })!;
            result.Clear();
            int admitted = 0;
            bool fits = true;
            for (int i = 0; i < 60; i++)
            {
                if (!Admit(rain)) break;
                admitted++;
                live.Add(new RawRain(0) { isGhost = true, NodeWidth = 50, NodeHeight = 1000, scaleF = 1 });
                if (!(bool)append.Invoke(helper, new object[] { result, triangles, rain })!) { fits = false; break; }
            }
            Check(fits && admitted > 2 && admitted < 60 && result.currentVertCount <= 60000,
                $"weighted tiled-ghost admission fits full geometry without a universal two-drop cap; admitted={admitted}, fits={fits}");

            Check(!Admit(rain), "saturation rejects only the new tiled ghost");
            data.RainEntryFadePx = 0;
            Method(typeof(RainSystem), "SyncCachedSpeeds").Invoke(system, null);
            Check(Admit(rain), "entrance disabled retains the old ghost admission path");
            data.RainEntryFadePx = 40;
            Method(typeof(RainSystem), "SyncCachedSpeeds").Invoke(system, null);
            Check(!Admit(rain), "reenabling entrance rechecks existing live ghosts");
            var explicitZero = new FmNode { UseCustomRainEntryFade = true, TrailEntryFadePx = 0 };
            Check(Cost(rain, explicitZero) * 5 == Cost(rain), "explicit-zero ghost entry override keeps source cost without clipping multiplier");

            typeof(RainSystem).GetField("liveRainDropCount", Hidden)!.SetValue(system, live.Count);
            int count = live.Count;
            system.ReturnRawRain(live[0]);
            Check(live.Count == count - 1 && Admit(rain), "returning a live ghost frees its weighted admission cost");
            int before = (int)typeof(RainSystem).GetField("liveRainDropCount", Hidden)!.GetValue(system)!;
            Method(typeof(RainSystem), "DiscardUncountedRain").Invoke(system, new object[] { new RawRain(0) { isGhost = true } });
            Check(before == (int)typeof(RainSystem).GetField("liveRainDropCount", Hidden)!.GetValue(system)!
                && live.Count == count - 1, "rejected uncounted ghost cannot cause phantom death");
            var pool = (Stack<RawRain>)typeof(RainSystem).GetField("rawRainPool", Hidden)!.GetValue(system)!;
            while (pool.Count < 60) pool.Push(new RawRain(0));
            count = live.Count;
            system.ReturnRawRain(live[0]);
            Check(live.Count == count - 1 && pool.Count == 60, "full reuse pool still frees the ghost budget before early return");
            system.ClearActiveDrops(null!);
            Check(live.Count == 0, "teardown with unavailable keys clears ghost budget references");

            int normal = Cost(rain);
            data.EnablePressAnimationOnRain = data.EnablePressAnimation = true;
            data.PressAnimationScale = 2;
            int scaled = Cost(rain);
            Check(scaled > normal, "pressed rain scale reserves more tiled geometry");
            data.PressAnimationScale = 1;
            Check(Cost(rain) == scaled, "lowering a target cannot discard a still-running animation's reserved endpoint");
            data.EnablePressAnimationOnRain = false;
            typeof(RawRain).GetField("GhostBudgetScaleBound", Hidden)!.SetValue(rain, 0f);
            rain.startY = -1000;
            Check(Cost(rain) > normal, "negative ghost start reserves the full grown body, not only nominal track height");
            rain.startY = 0;
            rain.sizeDelta = new Vector2(50, 2000);
            Check(Cost(rain) > normal, "existing body length survives later track-height reductions in the estimate");
            rain.sizeDelta = null;
            rain.direction = 3;
            Check(Cost(rain) == Bound(tiled, 1000, 50) * 5, "directional rect axes are swapped in the ghost tile estimate");
            rain.direction = 0;
            Check(Bound(Spec(Vector4.zero, 10, 40, true), 4000, 4000) == 4,
                "standalone repeat texture remains one source quad");

            foreach (float height in new[] { 1f, 20f, 100f, 1000f, 1282f, 1500f })
            {
                source.Clear();
                Method(ghostType, "DrawTiledWithBorder").Invoke(null, new object[]
                {
                    source, new Rect(0, 0, 50, height), Color.white,
                    1f, 1f, 1f, 1f, 10f, 40f, 0f, .1f, .9f, 1f, 0f, .1f, .9f, 1f
                });
                Check(source.currentVertCount <= Bound(tiled, 50, height),
                    $"production bordered geometry stays bounded through growth, cap fallback and shrink: h={height}");
            }
            source.Clear();
            Method(ghostType, "AddTiled").Invoke(null, new object[] { source, new Rect(0, 0, 50, 1000),
                new Rect(1, 2, 10, 40), 100f, 100f, 10f, 40f, Color.white });
            Check(source.currentVertCount == 500 && source.currentVertCount <= Bound(Spec(Vector4.zero, 10, 40), 50, 1000),
                "production borderless atlas tiles use their independent 256-axis bound");

            var creation = EditorReviewInstructions(Method(typeof(RainSystem), "CreateRainDropForKey"));
            int gate = creation.FindIndex(i => i.member?.Name == "CanAdmitGhostEntryDrop");
            int register = creation.FindIndex(i => i.member?.Name == "ghostBudgetDrops");
            Check(gate >= 0 && register > gate && creation.Any(i => i.member?.Name == "DiscardUncountedRain"),
                "real spawn checks the weighted gate before registration and uses uncounted rejection (IL only)");
            Check(EditorReviewInstructions(ghostType.GetProperty("Sprite")!.SetMethod!)
                .Any(i => i.member?.Name == "tileBudget"), "real ghost sprite assignment refreshes its tile descriptor (IL only)");
        }
        finally { Method(fadeType, "Dispose").Invoke(helper, null); }
    }
}
