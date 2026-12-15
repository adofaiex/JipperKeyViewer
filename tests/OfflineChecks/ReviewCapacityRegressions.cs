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
    private static FmGradientPaint ReviewEightStops()
    {
        var paint = new FmGradientPaint { Angle = 90f, Positions = new float[8], Rgba = new float[32] };
        for (int i = 0; i < 8; i++)
        {
            bool even = (i & 1) == 0;
            paint.Positions[i] = i / 7f;
            paint.Rgba[i * 4] = even ? 1f : 0f;
            paint.Rgba[i * 4 + 2] = even ? 0f : 1f;
            paint.Rgba[i * 4 + 3] = even ? .01f : 1f;
        }
        return paint;
    }

    private static void ReviewSaturatedTotal()
    {
        var press = Method(typeof(KeyViewer), "RecordFixedPressCount").CreateDelegate<RecordFixedPress>();
        var edit = Method(typeof(KeyViewer), "SetFixedSlotCount").CreateDelegate<Action<ProfileData, int, int>>();
        var data = new ProfileData { KeyViewerStyle = KeyviewerStyle.Full108 };
        for (int i = 0; i < 100; i++) press(data, 0, out _);
        data.KeyViewerStyle = KeyviewerStyle.Key12;
        edit(data, 0, int.MaxValue);
        Check(data.TotalCount == int.MaxValue, "full keyboard 100 + manually maxed slot saturates the display");
        data.SyncListsToArrays();
        var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
        data = JsonConvert.DeserializeObject<ProfileData>(JsonConvert.SerializeObject(data, serializer), serializer)!;
        data.SyncArraysFromLists();
        edit(data, 0, 0);
        Check(data.TotalCount == 100, $"after save/reload and resetting the maxed slot the unslotted total is 100 (got {data.TotalCount})");
        edit(data, 1, int.MaxValue);
        data.KeyViewerStyle = KeyviewerStyle.Full108;
        for (int i = 0; i < 12; i++) press(data, 1, out _);
        data.KeyViewerStyle = KeyviewerStyle.Key12;
        press(data, 1, out _); // capped fixed slot must not be credited as a full-keyboard press
        press(data, 2, out _);
        edit(data, 1, 0);
        Check(data.TotalCount == 113 && data.Count[2] == 1, "presses while saturated preserve independent full-keyboard and ordinary contributions");
        data.TotalCount = int.MaxValue - 1;
        data.Count[2] = int.MaxValue - 114;
        press(data, 2, out _); // ordinary gameplay, not manual editing, also reaches the display cap
        edit(data, 2, 0);
        Check(data.TotalCount == 113, "reaching the display cap on a slotted press also remembers the old unslotted history");
        var old = new ProfileData { KeyViewerStyle = KeyviewerStyle.Key12, TotalCount = int.MaxValue };
        old.Count[0] = int.MaxValue - 100;
        edit(old, 0, 0);
        Check(old.TotalCount == 100, "an older capped profile without the new field recovers the part still derivable from its total and slots");
    }

    private static void ReviewCrowdedFaces()
    {
        const int slots = 108;
        var full = ReviewEightStops();
        foreach (var mesh in ReviewPaintedSlots(slots, _ => full))
            Check(mesh.Vertices <= 62000 && mesh.Indices % 3 == 0 && mesh.Seen.All(v => v),
                $"108 rounded keys keep every {mesh.Name} with eight stops: {mesh.Seen.Count(v => v)}/108, vertices={mesh.Vertices}");

        var narrow = ReviewEightStops();
        narrow.Positions = new[] { 0f, .18f, .20f, .24f, .28f, .32f, .36f, 1f };
        float[] alpha = { 0f, 0f, .01f, 1f, .01f, 1f, 0f, 0f };
        for (int i = 0; i < alpha.Length; i++) narrow.Rgba[4 * i + 3] = alpha[i];
        foreach (var mesh in ReviewPaintedSlots(1, _ => narrow))
            Check(mesh.Peaks[0].a == 255, $"uncrowded {mesh.Name} shows the authored opaque band between base vertices");
        var crowded = ReviewPaintedSlots(slots, _ => narrow);
        Check(crowded.All(mesh => mesh.Vertices <= 62000 && mesh.Peaks.All(c => c.a == 255)),
            "narrow paint survives on each crowded face and outline; fully transparent slots: "
            + string.Join(", ", crowded.Select(mesh => $"{mesh.Name}={mesh.Peaks.Count(c => c.a == 0)}/108")));

        var faded = new FmGradientPaint { Positions = narrow.Positions, Rgba = narrow.Rgba, Angle = 90, Opacity = .4f };
        var invisible = new FmGradientPaint { Positions = narrow.Positions, Rgba = narrow.Rgba, Angle = 90, Opacity = 0f };
        // A 45-degree projection does not reach the bounding box corner on this rounded key.
        // The middle of three coincident stops also has no interval on either side.
        var outside = new FmGradientPaint { Angle = 45, Positions = new[] { 0f, .005f, .01f, .25f, .25f, .25f, .7f, 1f }, Rgba = new float[32] };
        outside.Rgba[3] = outside.Rgba[7] = outside.Rgba[19] = 1f;
        foreach (var mesh in ReviewPaintedSlots(slots, i => i == slots - 1 ? outside : i == slots - 2 ? invisible : faded))
        {
            Check(mesh.Peaks.Take(slots - 2).All(c => c.a == 102 && c.b == 255 && c.r == 0),
                $"the fallback for {mesh.Name} retains the visible band's blue and 40% opacity");
            Check(mesh.Seen.All(v => v) && mesh.Peaks[slots - 2].a == 0 && mesh.Peaks[slots - 1].a == 0,
                $"fully transparent, zero-width or off-contour paint cannot invent ink on a {mesh.Name}");
        }
    }

    private static (string Name, int Vertices, int Indices, bool[] Seen, Color32[] Peaks)[] ReviewPaintedSlots(
        int slots, Func<int, FmGradientPaint> paintFor)
    {
        var background = (DepthProbeLayer)RuntimeHelpers.GetUninitializedObject(typeof(DepthProbeLayer));
        var outline = (DepthProbeLayer)RuntimeHelpers.GetUninitializedObject(typeof(DepthProbeLayer));
        background.AttachOutlineLayer(outline);
        background.Init(slots);
        var setPaint = Method(typeof(KeyShapeLayer), "SetGradientPaint").CreateDelegate<Action<int, bool, FmGradientPaint>>(background);
        for (int i = 0; i < slots; i++)
        {
            background.SetRect(i, 100 * i, 0, 80, 48);
            background.SetVisible(i, true);
            background.SetCornerRadius(i, 12);
            background.SetBorderThickness(i, 3f);
            var paint = paintFor(i);
            setPaint(i, false, paint);
            setPaint(i, true, paint);
        }
        return new[] { background, outline }.Select(graphic =>
        {
            using var vh = new VertexHelper();
            var populate = typeof(KeyShapeLayer).GetMethod("OnPopulateMesh", Hidden, null, new[] { typeof(VertexHelper) }, null)!;
            populate.Invoke(graphic, new object[] { vh });
            var vertices = MasterReviewVertices(vh);
            var indices = (List<int>)typeof(VertexHelper).GetField("m_Indices", Hidden)!.GetValue(vh)!;
            var seen = new bool[slots];
            var peaks = new Color32[slots];
            foreach (int i in indices)
            {
                var vertex = vertices[i];
                int slot = (int)(vertex.position.x / 100);
                seen[slot] = true;
                if (vertex.color.a > peaks[slot].a) peaks[slot] = vertex.color;
            }
            return (ReferenceEquals(graphic, background) ? "face" : "outline", vertices.Length, indices.Count, seen, peaks);
        }).ToArray();
    }

    private static void ReviewMixedRain()
    {
        var heavy = new FmNode { GroupId = "hidden", KeyBind = "A", UseCustomRainColor = true,
            RainGradientPaint = ReviewEightStops(), UseCustomRainDotted = true, RainDotLength = 1, RainGapLength = 1 };
        var plain = new FmNode { KeyBind = "B" };
        var p = new ProfileData { KeyViewerStyle = KeyviewerStyle.Custom, EnableRainGradient = true, RainFadePx = 50,
            CustomNodes = new List<FmNode> { heavy, plain },
            LayerGroups = new List<FmLayerGroup> { new() { Id = "hidden", Visible = false } } };
        KeyViewer.Settings = new KeyViewerSettings { Data = p };
        var system = new RainSystem(KeyViewer.Settings);
        var fallbackCost = Method(typeof(RainSystem), "CurrentLayerVertexCost")
            .CreateDelegate<Func<RawRain, int>>(system);
        var fallback = new RawRain(0) { isGhost = true, dotted = true, dotLength = 1, gapLength = 1 };
        Check(fallbackCost(fallback) == 96, "without a tiled sprite, dotted ghost bodies still reserve their ordinary mesh geometry");
        var create = Method(typeof(RainSystem), "CreateRainDropForKey").CreateDelegate<Action<int, Key, bool>>(system);
        Key MakeKey(FmNode node)
        {
            var key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
            key.CustomNode = node;
            key.keySize = new Vector2(60, 60);
            key.rainList = new List<RawRain>();
            return key;
        }
        Key key = MakeKey(plain), other = MakeKey(heavy);
        create(0, key, false);
        create(0, key, true);
        Check(key.rainList.Count == 2 && key.rainList[1].isGhost,
            $"an inactive eight-stop dotted node cannot block the first ordinary or ghost drop (admitted {key.rainList.Count}/2)");
        p.LayerGroups[0].Visible = true;
        create(1, other, false);
        Check(other.rainList.Count == 1, "the complex dotted drop itself fits an otherwise light layer with a 50px exit fade");
        int kept = other.rainList.Count;
        create(0, key, false);
        Check(key.rainList.Count == 3 && other.rainList.Count == kept, "mixed live geometry preserves the expensive drop and still admits the cheap one");
        long Used() => (long)typeof(RainSystem).GetField("liveLayerVertices", Hidden)!.GetValue(system)!;
        long initial = Used();
        create(1, other, false);
        Check(other.rainList.Count == 1 && Used() == initial, "a second costly reservation is refused without charging or removing the first");
        var removed = other.rainList[0];
        other.rainList.Clear();
        system.ReturnRawRain(removed);
        long cheap = Used();
        system.ReturnRawRain(removed);
        Check(cheap > 0 && cheap < initial && Used() == cheap, "recycling releases exactly the removed drop's reservation and is idempotent");
        create(1, other, false);
        Check(other.rainList.Count == 1 && Used() == initial, "the freed budget can be reused by an equally expensive drop");
        for (int i = 0; i < 140; i++) create(0, key, false);
        int keptCount = key.rainList.Count;
        long capped = Used();
        create(0, key, false);
        Check(keptCount == 128 && key.rainList.Count == 128 && Used() == capped, "per-key eviction credits the outgoing live reservation exactly once");
        system.ClearActiveDrops(null!);
        Check(Used() == 0, "teardown releases weighted reservations even when the key array is gone");
    }
}
