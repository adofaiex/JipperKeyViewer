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
    private static void RenderingRegressions()
    {
        KeyShapeUvRegressions();
        ReviewRenderingRegressions();
        PreblurReviewRegressions();
        StatTextRegressions();
        CssDeclarationRegressions();
        RainGeometryRegressions();
        RainBatchRegressions();
    }

    private static void StatTextRegressions()
    {
        var position = Method(typeof(KeyViewer), "ResolveCustomTextRestPosition")
            .CreateDelegate<Func<FmNode, Vector2, bool, Vector2>>();
        var size = Method(typeof(KeyViewer), "ResolveCustomFontSizeMax")
            .CreateDelegate<Func<FmNode, bool, bool, float, float>>();
        var node = new FmNode
        {
            NodeType = 1, LabelOffsetX = 30f, LabelOffsetY = -20f,
            CountOffsetX = 10f, CountOffsetY = 5f,
            FontSize = 16f, CountFontSize = 0f, LabelScale = 1f, CountScale = 0.5f
        };
        var neutral = new Vector2(7f, -3f);
        Vector2 count = position(node, neutral, true);
        Check(count.x == 17f && count.y == 2f, "single-text stat position uses neutral base, not label offset plus count offset");
        Vector2 label = position(node, neutral, false);
        Check(label.x == 37f && label.y == -23f && position(node, neutral, true).x == 17f,
            "label and count transforms are independent and repeatable");
        foreach (int type in new[] { 1, 2 })
        {
            node.NodeType = type;
            Check(size(node, false, false, 24f) == 32f,
                $"every single-text stat type {type} uses CountScale, without a first-panel special case");
        }
        Check(size(node, false, true, 24f) == 16f && size(node, true, true, 24f) == 32f,
            "separate stat label and value keep their own scale compensation");
        node.CountFontSize = 20f;
        Check(size(node, false, false, 24f) == 40f && size(node, true, true, 24f) == 40f,
            "single and separate counters both honor explicit CountFontSize");
        node.FontSize = node.CountFontSize = 0f;
        Check(size(node, false, false, 24f) == 48f && size(node, false, true, 24f) == 24f,
            "inherited global font size is compensated by the applicable scale");
        node.NodeType = 0;
        Check(size(node, false, false, 24f) == 24f && size(node, true, true, 24f) == 48f,
            "ordinary key labels never become stat counters just because no value exists");
        node.FontSize = 12f;
        foreach (int type in new[] { 0, 3 })
        {
            node.NodeType = type;
            foreach (float scale in new[] { 0.5f, 0.75f, 1f, 2f })
            {
                node.LabelScale = scale;
                Check(size(node, false, true, 24f) == 12f,
                    $"key label type {type} scale {scale} does not inversely change its font-size ceiling");
            }
        }
        node.NodeType = 0;
        node.LabelScale = 0.5f;
        node.FontSize = 0f;
        Check(size(node, false, true, 24f) == 24f,
            "inherited label size does not double when label scale is halved");
        node.FontSize = 12f;
        node.CountFontSize = 20f;
        Check(size(node, false, true, 24f) * node.LabelScale == 6f,
            "a half-scale label keeps half its unscaled font-size ceiling after refresh");
        Check(size(node, true, true, 24f) == 40f,
            "label scale changes leave existing count-size compensation untouched");
        node.NodeType = 1;
        Check(size(node, false, true, 24f) == 12f && size(node, false, false, 24f) == 40f,
            "separate stat labels preserve label scaling while merged stat text keeps count sizing");
    }

    private static void CssDeclarationRegressions()
    {
        Assembly core = typeof(KeyViewer).Assembly;
        Type css = core.GetType("JipperKeyViewer.KeyViewer.DmNoteCss", true)!;
        Type mapping = core.GetType("JipperKeyViewer.KeyViewer.DmNoteCssMapping", true)!;
        MethodInfo parse = css.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!;
        MethodInfo apply = mapping.GetMethod("Apply", BindingFlags.Public | BindingFlags.Static)!;
        FmNode Map(string source, string classes)
        {
            object theme = parse.Invoke(null, new object[] { source })!;
            var node = new FmNode();
            apply.Invoke(null, new object[] { node, theme, classes, true });
            return node;
        }
        const string basis = ".a { --key-bg:#ff0000; } .b { --key-bg:#0000ff; }";
        FmNode before = Map(basis, "a b");
        FmNode after = Map(basis + " .a { --key-radius:10px; }", "a b");
        Check(before.Bg[2] == 1f && after.Bg[2] == 1f && after.Bg[0] == 0f && after.CornerRadius == 10f,
            "unrelated class radius declaration cannot reorder earlier background declarations");
        FmNode reverse = Map(basis + " .a { --key-radius:10px; }", "b a");
        Check(reverse.Bg[2] == 1f && reverse.CornerRadius == 10f,
            "className token order cannot override stylesheet declaration order");
        FmNode states = Map(".a[data-state='inactive'] { --key-bg:#ff0000; }"
            + ".b[data-state='inactive'] { --key-bg:#0000ff; }"
            + ".a[data-state='active'] { --key-bg:#00ff00; }", "a b");
        Check(states.Bg[2] == 1f && states.BgPressed[1] == 1f,
            "active class declarations cannot promote that class's inactive declarations");
        FmNode spacedAttribute = Map(".plain { --key-bg:#0000ff; }"
            + ".plain[data-state = \"active\"] { --key-bg:#ff0000; }", "plain");
        Check(spacedAttribute.Bg[2] == 1f && spacedAttribute.BgPressed[0] == 1f,
            "whitespace around an attribute selector equals sign preserves the active-state condition");
        FmNode caseRed = Map(".red { --key-bg:#ff0000; } .Red { --key-bg:#0000ff; }", "red");
        FmNode caseBlue = Map(".red { --key-bg:#ff0000; } .Red { --key-bg:#0000ff; }", "Red");
        Check(caseRed.Bg[0] == 1f && caseBlue.Bg[2] == 1f,
            "CSS class matching preserves case-sensitive red and Red names");
        FmNode variableCase = Map(".case { --Brand:#ff0000; --brand:#0000ff; --key-bg:var(--Brand); }", "case");
        Check(variableCase.Bg[0] == 1f,
            "CSS custom property names remain case-sensitive while resolving var references");
        object imageSelector = parse.Invoke(null, new object[] {
            "[data-key-element][data-key-image='true'] { --key-bg:#ffffff; }" })!;
        var plainNode = new FmNode();
        apply.Invoke(null, new object[] { plainNode, imageSelector, "", true });
        IEnumerable selectorWarnings = (IEnumerable)imageSelector.GetType().GetField("Warnings")!.GetValue(imageSelector)!;
        Check(plainNode.Bg == null && selectorWarnings.Cast<string>().Any(w => w.Contains("data-key-image", StringComparison.Ordinal)),
            "a selector with an unsupported image condition is skipped instead of matching ordinary keys");
        Check(Map(basis + " .a { --key-bg:#00ff00; }", "b a").Bg[1] == 1f,
            "a genuinely later declaration of the same property still wins");
        object shared = parse.Invoke(null, new object[] { "[data-state='inactive'] { --key-bg:#ff0000; } .a { --key-bg:#0000ff; }" })!;
        var first = new FmNode();
        var plain = new FmNode();
        apply.Invoke(null, new object[] { first, shared, "a", true });
        apply.Invoke(null, new object[] { plain, shared, "", true });
        Check(first.Bg[2] == 1f && plain.Bg[0] == 1f,
            "class merging never mutates shared defaults for later nodes");
    }

    private static void RainGeometryRegressions()
    {
        Type system = typeof(RainSystem);
        var cost = Method(system, "LayerVertexCost").CreateDelegate<Func<RawRain, bool, bool, bool, int>>();
        int Budget(bool dotted, bool glow, bool rounded) => cost(new RawRain(0) {
            dotted = dotted, dotLength = 1, gapLength = 1, glowEnabled = glow, glowRange = 20, glowOpacity = 1,
            outlineEnabled = true, outlineWidth = 2, shadowEnabled = true, outlineCornerRadius = rounded ? 20 : 0 }, false, true, true);
        var capacity = Method(typeof(RainLayer), "HasVertexCapacity").CreateDelegate<Func<int, int, bool>>();
        Check(Budget(false, false, true) == 224 && Budget(false, true, true) == 368
            && Budget(true, false, true) == 576 && Budget(true, true, true) == 720,
            "rain budgets include fade splits, rounded arcs and the independent glow ring");
        Check(Budget(false, false, false) == 32 && cost(new RawRain(0), false, false, true) == 4,
            "ordinary non-rounded rain avoids the rounded tessellation budget");
        Check(capacity(59996, 4) && !capacity(60000, 4) && !capacity(-1, 4)
            && !capacity(0, -1) && !capacity(0, int.MaxValue),
            "actual emitter capacity admits exact boundary and refuses overflow or malformed requests");
        MethodInfo outline = Method(typeof(RainLayer), "DrawRoundedRainOutline");
        MethodInfo glow = Method(typeof(RainLayer), "DrawRoundedRainGlowRing");
        MethodInfo dotted = Method(typeof(RainLayer), "DrawDottedRainRect");
        MethodInfo quad = Method(typeof(RainLayer), "AddQuad");
        using var vh = new VertexHelper();
        foreach (bool horizontal in new[] { false, true })
        foreach (bool reversed in new[] { false, true })
        foreach (bool simple in new[] { false, true })
        {
            vh.Clear();
            object[] args = { vh, new Rect(0f, 0f, 80f, 200f), 2f, 24f, 0, Color.white,
                0f, 200f, 200f, 80f, 200f, simple, horizontal, reversed };
            outline.Invoke(null, args);
            Check(vh.currentVertCount > 0 && vh.currentVertCount <= Budget(false, false, true) - 16,
                $"real rounded outline fits conservative budget, horizontal={horizontal} reversed={reversed} simple={simple}");
            vh.Clear();
            glow.Invoke(null, new object[] { vh, new Rect(0f, 0f, 80f, 200f), 24f, 16f, Color.white,
                0f, 200f, 200f, 80f, 200f, simple, horizontal, reversed });
            Check(vh.currentVertCount > 0 && vh.currentVertCount <= 208,
                $"real glow ring fits independent arc budget, horizontal={horizontal} reversed={reversed} simple={simple}");
        }
        vh.Clear();
        var rain = new RawRain(0) { dotLength = 1f, gapLength = 1f, dNear = 0f, dFar = 200f, trackHeight = 200f, fadePx = 80f };
        dotted.Invoke(null, new object[] { vh, rain, new Rect(0f, 0f, 80f, 200f), Color.white, Color.white, false, false, false });
        Check(vh.currentVertCount > 0 && vh.currentVertCount <= 24 * 8,
            "real dotted body stays within 24 possibly split bands");
        vh.Clear();
        object[] rounded = { vh, new Rect(0f, 0f, 80f, 200f), 2f, 24f, 0, Color.white,
            0f, 200f, 1000f, 0f, 200f, true, false, false };
        outline.Invoke(null, rounded);
        int one = vh.currentVertCount;
        Check(one == 208 && (60000 / Budget(false, false, true)) * one <= 60000,
            "real 208-vertex outline is covered before admission, not estimated as 12");
        for (int i = 1; i < 320; i++) outline.Invoke(null, rounded);
        Check(vh.currentVertCount == 60000,
            "320 real rounded outlines cannot exceed the actual shared mesh ceiling");
        quad.Invoke(null, new object[] { vh, 0f, 1f, 0f, 1f, 0f, 1f, 0f, 1f, Color.white, Color.white });
        Check(vh.currentVertCount == 60000, "ghost-tile AddQuad also refuses geometry after saturation");
    }

    private static void RainBatchRegressions()
    {
        Type planType = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.RainBatchPlan", true)!;
        Type partType = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.RainDrawPart", true)!;
        object plan = Activator.CreateInstance(planType, nonPublic: true)!;
        MethodInfo add = Method(planType, "Add");
        MethodInfo reset = Method(planType, "Reset");
        FieldInfo count = planType.GetField("Count", Hidden)!;
        FieldInfo truncated = planType.GetField("Truncated", Hidden)!;
        IList batches = (IList)planType.GetField("Batches", Hidden)!.GetValue(plan)!;
        // Never call Unity native constructors/equality. Only managed reference identity is tested.
        var a = (Texture)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        var b = (Texture)RuntimeHelpers.GetUninitializedObject(typeof(Texture2D));
        object all = Enum.Parse(partType, "All");
        object effects = Enum.Parse(partType, "Effects");
        object body = Enum.Parse(partType, "Body");
        var first = new RawRain(0);
        bool Add(Texture? texture, RawRain drop, object part)
            => (bool)add.Invoke(plan, new object?[] { texture, drop, true, part })!;
        Texture? TextureAt(int index) => (Texture?)batches[index]!.GetType().GetField("Texture", Hidden)!.GetValue(batches[index]);
        IList CommandsAt(int index) => (IList)batches[index]!.GetType().GetField("Commands", Hidden)!.GetValue(batches[index])!;
        Add(null, first, effects); Add(a, first, body); Add(a, new RawRain(0), body);
        Add(b, new RawRain(0), body); Add(a, new RawRain(0), body); Add(null, new RawRain(0), all);
        Check((int)count.GetValue(plan)! == 5 && CommandsAt(1).Count == 2,
            "adjacent same-texture bodies share a batch without merging nonadjacent runs");
        Check(ReferenceEquals(TextureAt(0), null) && ReferenceEquals(TextureAt(1), a)
            && ReferenceEquals(TextureAt(2), b) && ReferenceEquals(TextureAt(3), a)
            && ReferenceEquals(TextureAt(4), null),
            "white effects and A/B/A textures retain their transparent submission order");
        object command = CommandsAt(1)[0]!;
        Check(ReferenceEquals(command.GetType().GetField("Drop", Hidden)!.GetValue(command), first)
            && command.GetType().GetField("Part", Hidden)!.GetValue(command)!.Equals(body),
            "batch retains sprite body command and its drop reference");
        object pooled = batches[0]!;
        reset.Invoke(plan, null);
        Check((int)count.GetValue(plan)! == 0 && batches.Cast<object>().All(batch =>
            ((IList)batch.GetType().GetField("Commands", Hidden)!.GetValue(batch)!).Count == 0
            && ReferenceEquals(batch.GetType().GetField("Texture", Hidden)!.GetValue(batch), null)),
            "reset clears all drop and texture references, not just active count");
        Add(a, first, body);
        Check(ReferenceEquals(pooled, batches[0]), "batch objects are reused after reset");
        reset.Invoke(plan, null);
        int max = (int)planType.GetField("MaxBatches", Hidden)!.GetRawConstantValue()!;
        bool admitted = true;
        for (int i = 0; i < max; i++) admitted &= Add(i % 2 == 0 ? a : b, first, body);
        Check(admitted && !Add(a, first, body) && (bool)truncated.GetValue(plan)!
            && (int)count.GetValue(plan)! == max && !Add(b, first, body),
            "batch cap preserves an accepted prefix and refuses every later command");
        reset.Invoke(plan, null);
        Check(!(bool)truncated.GetValue(plan)! && Add(null, first, all),
            "reset recovers from texture-run saturation");

        var system = new RainSystem(null!);
        var live = (HashSet<RawRain>)typeof(RainSystem).GetField("liveDrops", Hidden)!.GetValue(system)!;
        FieldInfo sprites = typeof(RainSystem).GetField("liveSpriteDropCount", Hidden)!;
        PropertyInfo hasSprites = typeof(RainSystem).GetProperty("HasLiveSpriteDrops", Hidden)!;
        var sprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite));
        sprites.SetValue(system, 1);
        var returned = new RawRain(0) { sprite = sprite };
        live.Add(returned);
        system.ReturnRawRain(returned);
        Check(live.Count == 0 && !(bool)hasSprites.GetValue(system)!
            && ReferenceEquals(returned.sprite, null), "recycling last sprite drop restores the solid fast path and clears its sprite");
        object pool = typeof(RainSystem).GetField("rawRainPool", Hidden)!.GetValue(system)!;
        int maxPool = (int)typeof(RainSystem).GetField("MAX_RAWRAIN_POOL_SIZE", Hidden)!.GetRawConstantValue()!;
        MethodInfo push = pool.GetType().GetMethod("Push")!;
        for (int i = 1; i < maxPool; i++) push.Invoke(pool, new object[] { new RawRain(0) });
        var discarded = new RawRain(0) { sprite = sprite };
        live.Add(discarded); sprites.SetValue(system, 1);
        system.ReturnRawRain(discarded);
        Check(live.Count == 0 && !(bool)hasSprites.GetValue(system)!,
            "full pool still returns sprite bookkeeping before discarding the record");
    }
}
