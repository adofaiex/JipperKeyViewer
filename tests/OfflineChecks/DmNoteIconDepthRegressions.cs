using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Rendering;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    // Keep CanvasRenderer out of the managed test, but run the real slot setters,
    // slot-to-run routing and mesh writer. Actual sprite binding needs a live Unity Graphic.
    private sealed class DepthProbeLayer : KeyShapeLayer
    {
        public int GeometryChanges;
        public override void SetVerticesDirty() => GeometryChanges++;
    }

    private static void DmNoteIconDepthRegressions()
    {
        Type type = typeof(KeyShapeLayer);
        DepthProbeLayer Layer() => (DepthProbeLayer)RuntimeHelpers.GetUninitializedObject(typeof(DepthProbeLayer));
        var bodies = new[] { Layer(), Layer(), Layer() };
        var borders = new[] { Layer(), Layer(), Layer() };
        var owner = bodies[0];
        owner.AttachOutlineLayer(borders[0]);
        owner.Init(8);
        // The middle stat has a tail slot, the first normal key starts at slot zero, and
        // slot 2 is an invisible image. Draw order cannot be inferred from numeric slot ranges.
        int[] slots = { 0, 6, 2, 3, 7 };
        var keys = slots.Select(slot =>
        {
            var key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
            key.shapeSlot = slot;
            owner.SetRect(slot, 0, 0, 80, 80);
            owner.SetColors(slot, new Color32((byte)(10 + slot), 0, 0, 128),
                new Color32((byte)(30 + slot), 0, 0, 255));
            owner.SetVisible(slot, slot != 2);
            return key;
        }).ToArray();

        MethodInfo populate = type.GetMethod("OnPopulateMesh", Hidden, null, new[] { typeof(VertexHelper) }, null)!;
        UIVertex[] Vertices(DepthProbeLayer layer)
        {
            using var mesh = new VertexHelper();
            populate.Invoke(layer, new object[] { mesh });
            var vertices = new UIVertex[mesh.currentVertCount];
            for (int i = 0; i < vertices.Length; i++) mesh.PopulateUIVertex(ref vertices[i], i);
            return vertices;
        }
        byte[] Stops(DepthProbeLayer layer) => Vertices(layer).Chunk(4).Select(q => q[0].color.r).ToArray();
        Check(Stops(owner).SequenceEqual(new byte[] { 10, 13, 16, 17 }),
            "without glyph interleaving the original background mesh still owns every visible numeric slot");

        MethodInfo range = Method(type, "SetDrawSlots");
        MethodInfo next = Method(type, "AttachNextRun");
        range.Invoke(owner, new object[] { keys, 0, 1 });
        next.Invoke(owner, new object[] { bodies[1], borders[1] });
        range.Invoke(bodies[1], new object[] { keys, 1, 4 });
        next.Invoke(bodies[1], new object[] { bodies[2], borders[2] });
        range.Invoke(bodies[2], new object[] { keys, 4, 5 });
        Check(Stops(owner).SequenceEqual(new byte[] { 10 })
            && Stops(bodies[1]).SequenceEqual(new byte[] { 16, 13 })
            && Stops(bodies[2]).SequenceEqual(new byte[] { 17 }),
            "background runs submit each real slot once in key depth order, including both stat slots");
        Check(Stops(borders[0]).SequenceEqual(new byte[] { 30 })
            && Stops(borders[1]).SequenceEqual(new byte[] { 36, 33 })
            && Stops(borders[2]).SequenceEqual(new byte[] { 37 }),
            "each glyph boundary separates both faces and outlines; invisible image slots contribute nothing");
        Check(bodies.SelectMany(Vertices).All(v => v.color.a == 128),
            "translucent key faces retain their original alpha in every pass");

        foreach (var graphic in bodies.Concat(borders)) graphic.GeometryChanges = 0;
        owner.SetScale(6, .5f);
        owner.SetRect(6, 4, 6, 80, 80);
        owner.SetColors(6, Color.blue, Color.yellow);
        var moved = Vertices(bodies[1]);
        Check(bodies.Select(l => l.GeometryChanges).SequenceEqual(new[] { 0, 3, 0 })
            && moved[0].position == new Vector3(24, 26, 0) && moved[2].position == new Vector3(64, 66, 0)
            && moved[0].color.Equals((Color32)Color.blue) && Vertices(borders[1])[0].color.Equals((Color32)Color.yellow),
            "press, drag and recolor target only the stat's run; both meshes use the new state");
        owner.SetVisible(6, false);
        Check(Stops(bodies[1]).SequenceEqual(new byte[] { 13 }) && Stops(borders[1]).SequenceEqual(new byte[] { 33 }),
            "hiding a stat removes its shape and outline from the same foreground run");

        owner.Init(2);
        foreach (var body in bodies) body.GeometryChanges = 0;
        owner.SetRect(1, 0, 0, 10, 10);
        owner.SetVisible(1, true);
        Check(Vertices(owner).Length == 4 && bodies.Select(l => l.GeometryChanges).SequenceEqual(new[] { 2, 0, 0 }),
            "a fresh layout uses its full slot table again and no longer routes edits to retired runs");
    }
}
