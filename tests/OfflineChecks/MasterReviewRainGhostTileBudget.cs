using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private static void MasterReviewGhostTileBudget()
    {
        var data = new ProfileData { RainEntryFadePx = 40, EnablePressAnimationOnRain = false };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        Method(typeof(RainSystem), "SyncCachedSpeeds").Invoke(system, null);
        var layer = (GhostRainLayer)RuntimeHelpers.GetUninitializedObject(typeof(GhostRainLayer));
        typeof(RainSystem).GetField("GhostLayer", Hidden)!.SetValue(system, layer);
        FieldInfo tiles = typeof(GhostRainLayer).GetField("tileBudget", Hidden)!;
        MethodInfo max = Method(tiles.FieldType, "MaxSourceVertices");
        object SetTiles(Vector4 border, float w, float h)
        {
            object layout = Activator.CreateInstance(tiles.FieldType, new object[] { border, w, h, false })!;
            tiles.SetValue(layer, layout);
            return layout;
        }
        int Bound(object layout, float w, float h) => (int)max.Invoke(layout, new object[] { w, h })!;

        using var mesh = new VertexHelper();
        MethodInfo bordered = Method(typeof(GhostRainLayer), "DrawTiledWithBorder");
        int DrawBorder(Rect rect, Vector4 b, float w, float h)
        {
            mesh.Clear();
            bordered.Invoke(null, new object[] { mesh, rect, Color.white, b.x, b.z, b.y, b.w, w, h,
                0f, .11f, .89f, 1f, 0f, .11f, .89f, 1f });
            return mesh.currentVertCount;
        }
        var drop = new RawRain(0) { isGhost = true, growing = true, NodeWidth = 2000, NodeHeight = 2000,
            startY = -2000, scaleF = 1, dotted = true, dotLength = 100, gapLength = 1 };
        Vector4 eleven = Vector4.one * 11;
        object shipped = SetTiles(eleven, 78, 78);
        var cost = Method(typeof(RainSystem), "GhostEntryVertexCost").CreateDelegate<Func<RawRain, FmNode?, int>>(system);
        var canAdmit = Method(typeof(RainSystem), "CanAdmitGhostEntryDrop").CreateDelegate<Func<RawRain, FmNode?, RawRain?, bool>>(system);
        bool admit(RawRain drop, FmNode? node) => canAdmit(drop, node, null);
        Type patternType = typeof(RainLayer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.RainDotPattern", true)!;
        MethodInfo segment = Method(patternType, "Segment");
        int DottedSource(float length, float tileW, float tileH)
        {
            bool horizontal = drop.direction >= 2, reversed = drop.direction is 1 or 2;
            Rect rect = horizontal ? new Rect(-123, 17, length, drop.NodeWidth) : new Rect(-123, 17, drop.NodeWidth, length);
            object pattern = Activator.CreateInstance(patternType, Hidden, null, new object[] { drop, length }, null)!;
            int count = (int)patternType.GetField("Count", Hidden)!.GetValue(pattern)!;
            int total = 0;
            for (int i = 0; i < count; i++)
            {
                var args = new object[] { rect, i, horizontal, reversed, 0f, 0f };
                total += DrawBorder((Rect)segment.Invoke(pattern, args)!, eleven, tileW, tileH);
            }
            return total;
        }

        int source = DottedSource(4000, 78, 78);
        int budget = cost(drop, null);
        Check(source == 10752 && budget == 53760 && admit(drop, null),
            $"first 2000px dotted ghost fits: 24 full nine-slices × (26+2) × (2+2) × 4 vertices; source={source}, reserved={budget}");
        var live = (List<RawRain>)typeof(RainSystem).GetField("ghostBudgetDrops", Hidden)!.GetValue(system)!;
        live.Add(drop);
        Check(!admit(drop, null), "the first complete reservation leaves insufficient room for a second equal reservation");
        live.Clear();
        foreach (int dir in new[] { 0, 1, 2, 3 })
        {
            drop.direction = dir;
            int peak = cost(drop, null);
            float[] phases = { .25f, 22, 100, 2423, 3000, 4000, 3298, 1517, 101, 2 };
            Check(peak == 53760 && phases.All(h => DottedSource(h, 78, 78) * 5 <= peak),
                $"growth, plateau and shrink stay inside the first reservation, direction={dir}");
        }
        foreach (var (w, h, emitted, reserved) in new (float, float, int, int)[] {
            (.25f, .125f, 16, 16), (10, 50, 24, 24), (50, 10, 24, 24),
            (22, 100, 24, 24), (MathF.BitIncrement(22), 100, 36, 36),
            (MathF.BitDecrement(100), 100, 36, 36), (100, 100, 36, 36), (MathF.BitIncrement(100), 100, 48, 48),
            (50, 2518, 408, 408), (50, MathF.BitIncrement(2518), 4, 408), (2518, 50, 408, 408) })
        {
            Check(DrawBorder(new Rect(17, -19, w, h), eleven, 78, 78) == emitted && Bound(shipped, w, h) == reserved,
                $"border squeeze, exact tile edges and 32→stretch retain the lifetime peak: {w:R} × {h:R}");
        }
        // Legal 96-PPU asymmetric sprite. Subtracting the left inset first yields 11
        // columns; the emitted inner band's actual (right - left) extent needs 12.
        float scale = 100f / 96f;
        Vector4 asymmetric = new Vector4(2 * scale, 0, 9 * scale, 0);
        float tile = 89 * scale;
        object asymmetricLayout = SetTiles(asymmetric, tile, 100);
        Check(DrawBorder(new Rect(0, 0, 1031.25f, 50), asymmetric, tile, 100) == 168
            && Bound(asymmetricLayout, 1031.25f, 50) == 168, "fractional insets use the actual float tile endpoints");

        SetTiles(eleven, 78, 78);
        drop.direction = 0;
        drop.gapLength = .1f;
        drop.startY = 0;
        drop.NodeHeight = 300;
        Check(DottedSource(300, 78, 78) == 1008 && cost(drop, null) == 5040,
            "a 100px dot at a fractional offset stays one center tile long");
        drop.gapLength = 1;
        drop.NodeHeight = 101.25f;
        Check(DottedSource(101.25f, 78, 78) == 560 && cost(drop, null) == 2800,
            "a partially grown last dot reserves its two squeezed border rows without an imaginary center row");
        drop.dotted = false;
        drop.NodeHeight = 2000;
        drop.startY = 1900;
        drop.UpdateLocation(true, 1f, 2000, MathF.BitIncrement(100f));
        Check(drop.sizeDelta!.Value.y == 100 && cost(drop, null) == 28 * 3 * 4 * 5,
            "rounding the head's absolute position cannot grow the visible body past the reserved track end");

        drop.dotted = true; drop.gapLength = 1; drop.startY = -2000;
        SetTiles(eleven, 65, 5);
        int oversize = DottedSource(4000, 65, 5);
        Check(oversize == 98208 && !admit(drop, null), "a ghost whose uncut source alone exceeds 60000 is still refused");

        object atlas = SetTiles(Vector4.zero, 1, 1);
        MethodInfo drawAtlas = Method(typeof(GhostRainLayer), "AddTiled");
        foreach (var (w, h, projected, emitted) in new (float, float, int, int)[] {
            (.009f, 1, 0, 0), (.02f, .02f, 4, 4), (1.02f, .5f, 8, 8),
            (255.5f, 1, 1024, 1024), (300, 1, 1024, 1024), (1, 300, 1024, 1024),
            (300, 300, 256 * 256 * 4, 60000) })
        {
            mesh.Clear();
            drawAtlas.Invoke(null, new object[] { mesh, new Rect(0, 0, w, h), new Rect(20, 10, 1, 1),
                100f, 100f, 1f, 1f, Color.white });
            Check(mesh.currentVertCount == emitted && Bound(atlas, w, h) == projected,
                $"packed atlas applies its 256-tile axis limit and final 60000 mesh stop: {w:R} × {h:R}");
        }

        atlas = SetTiles(Vector4.zero, .3f, 1);
        foreach (float x in new[] { 0f, -10000f, 10000f })
        {
            mesh.Clear();
            var rect = new Rect(x, 12, 59.94f, .5f);
            drawAtlas.Invoke(null, new object[] { mesh, rect, new Rect(0, 0, 30, 40), 100f, 100f, .3f, 1f, Color.white });
            Check(mesh.currentVertCount == 800 && Bound(atlas, rect.width, rect.height) == 800,
                $"fractional atlas tiles keep the same count at offset {x}");
            var v = MasterReviewVertices(mesh);
            Check(Enumerable.Range(1, 199).All(i => v[i * 4].position.x == v[i * 4 - 2].position.x)
                && v[798].position.x == rect.xMax && Math.Abs(v[798].uv0.x - .24f) < .00001f,
                "adjacent atlas tiles meet exactly and the last 0.24px tile reaches the edge with clipped UVs");
        }

        var emitAtlas = drawAtlas.CreateDelegate<Action<VertexHelper, Rect, Rect, float, float, float, float, Color>>();
        var body = new Rect(-7.3f, 19.8f, 50, 20);
        var uv = new Rect(0, 0, 3, 5);
        for (int i = 0; i < 32; i++)
        {
            mesh.Clear();
            emitAtlas(mesh, body, uv, 100, 100, .3f, 5, Color.white);
            cost(drop, null);
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 128; i++)
        {
            mesh.Clear();
            emitAtlas(mesh, body, uv, 100, 100, .3f, 5, Color.white);
            cost(drop, null);
        }
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated,
            "reused packed-atlas emission and dotted ghost cost calculation allocate no managed bytes");
    }
}
