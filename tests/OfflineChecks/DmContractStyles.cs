using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json.Linq;
using System.Runtime.CompilerServices;
using UnityEngine;

internal static partial class Program
{
    private static void DmContractStyles()
    {
        static JObject Gradient(float angle, params (float pos, string color)[] stops) => new()
        {
            ["angle"] = angle, ["stops"] = new JArray(stops.Select(s =>
                new JObject { ["pos"] = s.pos, ["color"] = s.color }))
        };
        static bool Rgba(float[]? c, float r, float g, float b, float a = 1f) =>
            c?.Length == 4 && Math.Abs(c[0] - r) < 0.001f && Math.Abs(c[1] - g) < 0.001f
            && Math.Abs(c[2] - b) < 0.001f && Math.Abs(c[3] - a) < 0.001f;

        // Use the importer's preset entry, including theme parsing, class/state matching and
        // JSON conversion. Read warnings before the UI formats them or adds informational lines.
        static (FmNode Node, string[] Warnings) Import(JObject fields, string css = "")
        {
            fields["dx"] = 0;
            fields["dy"] = 0;
            fields["width"] = 80;
            fields["height"] = 40;
            var preset = new JObject
            {
                ["keyPositions"] = new JObject { ["test"] = new JArray(fields) },
                ["keys"] = new JObject { ["test"] = new JArray("A") },
                ["useCustomCSS"] = css.Length != 0, ["customCSS"] = new JObject { ["content"] = css }
            };
            object?[] args = { preset.ToString(), null, null, null };
            if (Method(typeof(KeyViewer), "TryParseDmNoteJson").Invoke(null, args) is not true)
                throw new InvalidOperationException("DM Note style preset rejected: " + args[2]);
            object doc = args[1]!;
            var nodes = (List<FmNode>)doc.GetType().GetField("Nodes")!.GetValue(doc)!;
            var warnings = doc.GetType().GetField("Warnings")!.GetValue(doc)!;
            var items = (IEnumerable<string>)warnings.GetType().GetProperty("Items")!.GetValue(warnings)!;
            return (nodes.Single(), items.ToArray());
        }

        const string css = "[data-state='inactive'] { --key-bg:#0000ff; font-weight:normal; --key-radius:12px; }"
            + "[data-state='active'] { color:#008000 !important; }"
            + ".counter[data-counter-state='active'] { --counter-color:#ff00ff; font-size:42px; }";
        JObject authored = JObject.Parse("""
            {"backgroundColor":"#ff0000","activeBackgroundColor":"#ffff00","borderColor":"#00ffff",
             "fontBold":true,"fontItalic":true,"activeFontColor":"#ffffff","borderRadius":3,
             "counter":{"fontBold":true,"fill":{"idle":"#000000","active":"#ffffff"}}}
            """);
        foreach (bool? mode in new bool?[] { null, false, true })
        {
            var fields = (JObject)authored.DeepClone();
            if (mode.HasValue) fields["useInlineStyles"] = mode.Value;
            FmNode n = Import(fields, css).Node;
            bool inline = mode == true;
            Check((inline ? Rgba(n.Bg, 1, 0, 0) : Rgba(n.Bg, 0, 0, 1))
                && Rgba(n.BgPressed, 1, 1, 0) && Rgba(n.Outline, 0, 1, 1)
                && n.CornerRadius == (inline ? 3f : 12f),
                $"DM Note inline={mode?.ToString() ?? "missing"}: only matching CSS properties and states compete");
            Check((n.FontStyleFlags & 3) == (inline ? 3 : 2) && n.UseCustomTextStyle
                && n.UseCustomCountFontStyle && (n.CountFontStyleFlags & 1) != 0
                && Rgba(n.TextColorPressed, 0f, 128f / 255f, 0f),
                $"DM Note inline={mode}: normal CSS weight does not clear unrelated italic; important actual color beats inline");
            Check(Rgba(n.CountTextColor, 0, 0, 0) && Rgba(n.CountTextColorPressed, 1, 0, 1),
                $"DM Note inline={mode}: CountDisplay keeps its ink as a CSS fallback in either typography mode");
        }

        var inlineKey = new JObject { ["useInlineStyles"] = true, ["backgroundColor"] = "#00ff00" };
        Check(Rgba(Import(inlineKey, "[data-state='inactive'] { --key-bg:#f00 !important; }").Node.Bg, 0, 1, 0),
            "important on a theme variable cannot beat an actual inline background");
        Check(Rgba(Import(inlineKey, "[data-state='inactive'] { background:#f00 !important; }").Node.Bg, 1, 0, 0),
            "important background shorthand can override an inline background-color");
        const string rank = "[data-state='inactive'] { --key-bg:#ff0000 ! important; --key-bg:#0000ff; }"
            + ".a[data-state='inactive'] { --key-bg:#0000ff; }";
        Check(Rgba(Import(new JObject { ["className"] = "a" }, rank).Node.Bg, 1, 0, 0),
            "a normal declaration cannot replace an important one in the same block or a more specific class rule");
        Check(Rgba(Import(new JObject { ["className"] = "a" }, rank
            + ".a[data-state='inactive'] { --key-bg:#0ff !important; }"
            + ".a[data-state='inactive'] { --key-bg:#0f0 !important; }").Node.Bg, 0, 1, 0),
            "important ties use specificity, then declaration order");
        Check(Rgba(Import(new JObject { ["className"] = "a" },
            ".a { --key-bg:#f00; } [data-state='inactive'] { --key-bg:#00f; }").Node.Bg, 0, 0, 1),
            "equal-specificity class and state selectors use stylesheet order, even across scopes");
        Check(Rgba(Import(new JObject { ["className"] = "a" },
            ".a { --ink:#f00; } [data-state='inactive'] { --key-bg:var(--ink); }"
            + ":where(.a[data-state='inactive']) { --key-bg:#00f; }").Node.Bg, 1, 0, 0),
            "zero-specificity :where cannot win a later tie, and var() sees matching class declarations");
        Check(Rgba(Import(new JObject { ["className"] = "a" },
            ":is(.a, .other[data-state='inactive']) { --key-bg:#f00; } .a { --key-bg:#00f; }").Node.Bg, 1, 0, 0),
            ":is uses its most specific argument even when a different argument matched");

        var shapes = new JObject
        {
            ["backgroundGradient"] = Gradient(0, (1, "#0000ff"), (0, "#ff0000")),
            ["activeBackgroundGradient"] = Gradient(180, (0, "#00ff00"), (1, "#ffffff")),
            ["borderGradient"] = Gradient(180, (0, "#ffffff"), (1, "#000000")),
            ["activeBorderGradient"] = Gradient(0, (0, "#ffff00"), (1, "#00ffff")),
            ["borderWidth"] = 3
        };
        var shape = Import(shapes);
        Check(shape.Node.UseBackgroundGradient && shape.Node.UsePressedBackgroundGradient
            && Rgba(shape.Node.BackgroundGradientTop, 0, 0, 1) && Rgba(shape.Node.BackgroundGradientBottom, 1, 0, 0)
            && Rgba(shape.Node.BackgroundGradientTopPressed, 0, 1, 0) && Rgba(shape.Node.BackgroundGradientBottomPressed, 1, 1, 1),
            "JSON angle zero points up, 180 points down, and out-of-order stops are sorted");
        Check(shape.Node.UseOutlineGradient && shape.Node.UsePressedOutlineGradient
            && Rgba(shape.Node.OutlineGradientTop, 1, 1, 1) && Rgba(shape.Node.OutlineGradientBottom, 0, 0, 0)
            && Rgba(shape.Node.OutlineGradientTopPressed, 0, 1, 1) && Rgba(shape.Node.OutlineGradientBottomPressed, 1, 1, 0)
            && !shape.Warnings.Any(w => w.StartsWith("borderGradient:") || w.StartsWith("activeBorderGradient:")),
            "both exact vertical border states keep their endpoint colours without an approximation warning");
        var reset = Import(shapes, "[data-state='inactive'] { --key-bg:#111; --key-border:0px solid #fff; }").Node;
        Check(reset.UsePressedBackgroundGradient && Rgba(reset.BackgroundGradientTop, 1f / 15f, 1f / 15f, 1f / 15f)
            && Rgba(reset.BackgroundGradientBottom, 1f / 15f, 1f / 15f, 1f / 15f)
            && Rgba(reset.BackgroundGradientTopPressed, 0, 1, 0) && reset.BorderThickness == 3f
            && reset.Outline[3] == 0f && Rgba(reset.OutlineGradientBottomPressed, 1, 1, 0),
            "a winning solid background or zero border clears only that state's saved gradient");
        var protectedImage = Import(shapes, "[data-state='inactive'] { background-color:#000; }").Node;
        Check(Rgba(protectedImage.BackgroundGradientTop, 0, 0, 1),
            "plain background-color does not reset a saved background-image");
        var cssImage = Import(shapes, "[data-state='inactive'] { --key-bg:#fff; --key-bg-image:linear-gradient(180deg,#0f0,#00f); }").Node;
        Check(Rgba(cssImage.BackgroundGradientTop, 0, 1, 0) && Rgba(cssImage.BackgroundGradientBottom, 0, 0, 1),
            "a replacement background image takes precedence over the public solid reset");

        var text = Import(new JObject
        {
            ["fontGradient"] = Gradient(90, (0, "#000000"), (1, "#ffffff")),
            ["activeFontGradient"] = Gradient(270, (0, "#ffaabb"), (1, "#00ff00")),
            ["counter"] = new JObject
            {
                ["fillIdleGradient"] = Gradient(90, (0, "#ff0000"), (1, "#0000ff")),
                ["fillActiveGradient"] = Gradient(270, (0, "#ffffff"), (1, "#000000"))
            }
        }).Node;
        Check(text.UseTextGradient && text.UsePressedTextGradient && !text.UseTextCornerGradient
            && Rgba(text.TextGradientLeft, 0, 0, 0) && Rgba(text.TextGradientRight, 1, 1, 1)
            && Rgba(text.TextGradientLeftPressed, 0, 1, 0) && Rgba(text.TextGradientRightPressed, 1, 170f / 255f, 187f / 255f),
            "key labels map distinct horizontal gradients in both directions and states");
        Check(text.UseCountTextGradient && text.UsePressedCountTextGradient
            && Rgba(text.CountTextGradientLeft, 1, 0, 0) && Rgba(text.CountTextGradientRight, 0, 0, 1)
            && Rgba(text.CountTextGradientLeftPressed, 0, 0, 0) && Rgba(text.CountTextGradientRightPressed, 1, 1, 1),
            "counter fill gradient state slots use their own endpoints");
        var tall = Import(new JObject { ["fontGradient"] = Gradient(0, (0, "#fff"), (1, "#000")) });
        Check(tall.Node.TextGradientPaint.Angle == 0f && !tall.Warnings.Any(w => w.StartsWith("fontGradient:")),
            "a vertical label keeps its glyph-space projection without a lossy-rotation warning");
        var diagonal = Import(new JObject { ["fontGradient"] = Gradient(45, (0, "#000"), (1, "#fff")) });
        Check(diagonal.Node.TextGradientPaint.Angle == 45f && !diagonal.Node.UseTextCornerGradient,
            "a shared diagonal label retains the original angle for the measured glyph box");
        var incompatible = Import(new JObject
        {
            ["fontGradient"] = Gradient(0, (0, "#000"), (1, "#fff")),
            ["activeFontGradient"] = Gradient(90, (0, "#f00"), (1, "#0f0"))
        });
        Check(!incompatible.Node.UseTextCornerGradient && incompatible.Node.UsePressedTextGradient
            && Rgba(incompatible.Node.TextGradientLeft, 1, 1, 1) && Rgba(incompatible.Node.TextGradientRight, 0, 0, 0)
            && Rgba(incompatible.Node.TextGradientLeftPressed, 1, 0, 0)
            && incompatible.Node.TextGradientPaint.Angle == 0 && incompatible.Node.TextGradientPaintPressed.Angle == 90,
            "distinct text states keep both original projection axes as well as editable endpoints");

        var rain = Import(new JObject
        {
            ["noteColor"] = "#fff", ["noteGradient"] = Gradient(180, (0, "#f008"), (1, "#00f")),
            ["backgroundGradient"] = Gradient(90, (0.25f, "#f00"), (0.4f, "#0f0"), (0.9f, "#00f"))
        });
        Check(rain.Node.UseCustomRainColor && Rgba(rain.Node.RainColorTop, 1, 0, 0, 8f / 15f)
            && Rgba(rain.Node.RainColorBottom, 0, 0, 1),
            "modern rain gradient wins over its legacy solid, preserving stop alpha");
        Check(rain.Node.UseBackgroundGradient && Rgba(rain.Node.BackgroundGradientTop, 1, 0, 0)
            && Rgba(rain.Node.BackgroundGradientBottom, 0, 0, 1)
            && rain.Node.BackgroundGradientPaint.Angle == 90
            && rain.Node.BackgroundGradientPaint.Positions.SequenceEqual(new[] { .25f, .4f, .9f })
            && rain.Node.BackgroundGradientPaint.Sample(.4f).g == 1f
            && !rain.Warnings.Any(w => w.StartsWith("backgroundGradient:")),
            "horizontal multi-stop shape retains the original green interior stop, positions and angle");
        var pressed = Import(new JObject { ["backgroundColor"] = "#f0f",
            ["activeBackgroundGradient"] = Gradient(180, (0, "#000"), (1, "#fff")) }).Node;
        Check(pressed.UseBackgroundGradient && pressed.UsePressedBackgroundGradient
            && Rgba(pressed.BackgroundGradientTop, 1, 0, 1) && Rgba(pressed.BackgroundGradientBottom, 1, 0, 1)
            && Rgba(pressed.BackgroundGradientBottomPressed, 1, 1, 1),
            "a pressed-only gradient enables the base renderer without colouring the idle state");
        var weight = Import(JObject.Parse("""
            {"fontWeight":100,"fontBold":true,"counter":{"fontWeight":300,"fontBold":true}}
            """)).Node;
        Check((weight.FontStyleFlags & 1) == 0 && (weight.CountFontStyleFlags & 1) != 0,
            "fontBold adds 300 before mapping to the TMP bold threshold for label and counter separately");
        var onlyLabel = Import(new JObject { ["fontBold"] = true, ["fontItalic"] = true }).Node;
        Check(onlyLabel.FontStyleFlags == 3 && onlyLabel.UseCustomCountFontStyle && onlyLabel.CountFontStyleFlags == 0,
            "an untouched counter does not become bold or italic when only its label was styled");
        var groupCss = ".red .counter[data-counter-state='active'] {--counter-color:#f00;}"
            + "[data-key-element] {--counter-color:#00f; --key-bg:#fff;}";
        Check(Rgba(Import(new JObject { ["className"] = "red" }, groupCss).Node.CountTextColorPressed, 1, 0, 0)
            && Rgba(Import(new JObject(), groupCss).Node.CountTextColorPressed, 0, 0, 1),
            "class-scoped counters do not recolour unrelated keys; public variables inherit from the key root");

        var rich = Import(new JObject
        {
            ["backgroundGradient"] = Gradient(90, (0, "#f00"), (.4f, "#0f0"), (1, "#00f")),
            ["activeBackgroundGradient"] = Gradient(90, (0, "#f00"), (.6f, "#fff"), (1, "#00f")),
            ["borderGradient"] = Gradient(90, (0, "#000"), (.5f, "#0f0"), (1, "#fff")),
            ["activeBorderGradient"] = Gradient(90, (0, "#f00"), (.5f, "#f00"), (.5f, "#00f"), (1, "#00f")),
            ["borderWidth"] = 4,
            ["fontGradient"] = Gradient(90, (0, "#f00"), (.5f, "#0f0"), (1, "#00f")),
            ["activeFontGradient"] = Gradient(270, (0, "#0ff"), (.3f, "#fff"), (1, "#f0f")),
            ["counter"] = new JObject { ["fillIdleGradient"] = Gradient(0, (0, "#000"), (1, "#fff")) },
            ["noteGradient"] = Gradient(45, (0, "#f006"), (.4f, "#0f0"), (1, "#00f")), ["noteOpacity"] = 50
        });
        var copy = rich.Node.Clone();
        Check(copy.BackgroundGradientPaint.Rgba.SequenceEqual(rich.Node.BackgroundGradientPaint.Rgba)
            && copy.BackgroundGradientPaintPressed.Positions.SequenceEqual(new[] { 0f, .6f, 1f })
            && copy.OutlineGradientPaintPressed.Positions.SequenceEqual(new[] { 0f, .5f, .5f, 1f })
            && copy.TextGradientPaintPressed.Angle == 270 && copy.CountTextGradientPaint.Angle == 0
            && copy.GetRainGradientPaint().Angle == 45 && Math.Abs(copy.GetRainGradientPaint().Sample(0).a - .2f) < 1e-5,
            "node JSON round-trip keeps positions, RGBA and independent state angles and rain alpha");
        var plainRain = Import(new JObject { ["noteGradient"] = Gradient(180, (0, "#f00"), (1, "#00f")) });
        Check(shape.Node.BackgroundGradientPaint == null && shape.Node.OutlineGradientPaintPressed == null
            && plainRain.Node.GetRainGradientPaint() == null,
            "opaque full-range vertical shape and rain pairs need no additional persisted paint");
        Check(rich.Warnings.Any(w => w.StartsWith("fontGradient:")) && !rich.Warnings.Any(w => w.StartsWith("backgroundGradient:")),
            "reports the glyph triangle sampling limit without claiming key shapes lost any stops");
        using (var workspace = new StorageAuditWorkspace())
        {
            string dir = workspace.CreateCase("gradient-profile");
            string profiles = Directory.CreateDirectory(Path.Combine(dir, "config", "profiles")).FullName;
            File.WriteAllText(Path.Combine(dir, "config", "settings.json"), "{}");
            var viewer = MasterViewer("Original", 6, "Original");
            string presetPath = Path.Combine(dir, "Paint.json");
            File.WriteAllText(presetPath, """
                {"keys":{"test":["A"]},"keyPositions":{"test":[{"dx":0,"dy":0,"borderWidth":2}]},
                 "useCustomCSS":true,"customCSS":{"content":"[data-state='inactive'] {--key-bg-image:linear-gradient(90deg,red,green 40%,blue); --key-border-image:linear-gradient(30deg,#f00, #0f0 35%, #00f);} [data-state='active'] {--key-bg-image:linear-gradient(270deg,#00f 10%,#fff,#f00 70%);}"}}
                """);
            object?[] args = { presetPath, null };
            Check(Method(typeof(KeyViewer), "ImportDmNotePresetFile").Invoke(viewer, args) is true,
                "formal .json file entry publishes and activates the multi-stop CSS profile: " + args[1]);
            var saved = JObject.Parse(File.ReadAllText(Path.Combine(profiles, "Paint.json")));
            var restored = saved["CustomNodes"]![0]!.ToObject<FmNode>()!;
            var savedPaint = restored.BackgroundGradientPaint;
            Check(savedPaint.Angle == 90 && savedPaint.Positions.SequenceEqual(new[] { 0f, .4f, 1f })
                && savedPaint.Rgba.Length == 12 && Math.Abs(savedPaint.Rgba[5] - 128f / 255f) < .001f
                && restored.OutlineGradientPaint.Angle == 30 && restored.OutlineGradientPaint.Positions[1] == .35f
                && restored.BackgroundGradientPaintPressed.Angle == 270
                && Math.Abs(restored.BackgroundGradientPaintPressed.Positions[1] - .4f) < 1e-5f,
                "published JSON retains CSS angles, complete RGBA and stop positions including an implicit percentage");
        }
        VerifyDmContractShapePixels(copy, Import(new JObject
        {
            ["backgroundGradient"] = Gradient(90, (0, "#ff0000"), (1, "#0000ff"))
        }).Node, Import(new JObject
        {
            ["backgroundGradient"] = Gradient(90, (0, "#ff000033"), (1, "#0000ff"))
        }).Node);
        VerifyDmContractGlyphs(copy);
        copy.RainColorTop[0] = .37f;
        copy.TextGradientLeftPressed[0] = .39f;
        Check(copy.GetRainGradientPaint() == null && Method(typeof(FmNode), "GetTextGradientPaint")
            .Invoke(copy, new object[] { false, true }) == null,
            "editing traditional rain/text swatches releases their old imported paint");
    }

    private sealed class DmContractShapeLayer : KeyShapeLayer
    {
        // Only bypass the Unity canvas registration; Init, slot setters and DrawAll are production.
        public override void SetVerticesDirty() { }
    }

    private static void VerifyDmContractShapePixels(FmNode node, FmNode reportExample, FmNode translucent)
    {
        var shape = typeof(KeyShapeLayer);
        var sinkType = shape.Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.MeshArraySink", true)!;
        (Vector3[] Points, Color32[] Colors, Vector4[] Uvs, int[] Indices) Draw(bool outline, bool pressed,
            float radius = 0, int slots = 1, FmNode? input = null)
        {
            var n = input ?? node;
            var layer = (DmContractShapeLayer)RuntimeHelpers.GetUninitializedObject(typeof(DmContractShapeLayer));
            layer.Init(slots);
            shape.GetField("isOutline", Hidden)!.SetValue(layer, outline);
            var paint = Method(typeof(FmNode), "GetShapeGradientPaint").Invoke(n, new object[] { outline, pressed });
            float[] start = outline ? (pressed ? n.OutlineGradientTopPressed : n.OutlineGradientTop)
                : (pressed ? n.BackgroundGradientTopPressed : n.BackgroundGradientTop);
            float[] end = outline ? (pressed ? n.OutlineGradientBottomPressed : n.OutlineGradientBottom)
                : (pressed ? n.BackgroundGradientBottomPressed : n.BackgroundGradientBottom);
            Color C(float[] c) => new(c[0], c[1], c[2], c[3]);
            for (int i = 0; i < slots; i++)
            {
                layer.SetRect(i, i * 80f, 0, 80, 40);
                layer.SetVisible(i, true);
                layer.SetBorderThickness(i, 4f);
                if (radius != 0) layer.SetCornerRadius(i, radius);
                if (outline) layer.SetOutlineGradient(i, true, C(start), C(end));
                else layer.SetBackgroundGradient(i, true, C(start), C(end));
                Method(shape, "SetGradientPaint").Invoke(layer, new object?[] { i, outline, paint });
            }
            object sink = Activator.CreateInstance(sinkType, new object?[] { null })!;
            Method(shape, "DrawAll").Invoke(layer, new[] { sink });
            int count = (int)sinkType.GetProperty("VertexCount")!.GetValue(sink)!;
            int ic = (int)sinkType.GetField("indexCount", Hidden)!.GetValue(sink)!;
            T[] Stream<T>(string name, int length) =>
                ((T[])sinkType.GetField(name, Hidden)!.GetValue(sink)!).Take(length).ToArray();
            return (Stream<Vector3>("positions", count), Stream<Color32>("colors", count),
                Stream<Vector4>("uv0s", count), Stream<int>("indices", ic));
        }

        // Raster probe: interpolate the actual emitted triangle containing each key-space pixel.
        // Assertions use the fixture's independent expected colours, not the paint sampler.
        static Color Pixel((Vector3[] Points, Color32[] Colors, Vector4[] Uvs, int[] Indices) mesh, float x, float y)
        {
            var ix = mesh.Indices;
            for (int i = 0; i < ix.Length; i += 3)
            {
                Vector3 a = mesh.Points[ix[i]], b = mesh.Points[ix[i + 1]], c = mesh.Points[ix[i + 2]];
                float det = (b.y - c.y) * (a.x - c.x) + (c.x - b.x) * (a.y - c.y);
                if (Math.Abs(det) < 1e-8f) continue;
                float u = ((b.y - c.y) * (x - c.x) + (c.x - b.x) * (y - c.y)) / det;
                float v = ((c.y - a.y) * (x - c.x) + (a.x - c.x) * (y - c.y)) / det;
                float w = 1f - u - v;
                if (u < -1e-6f || v < -1e-6f || w < -1e-6f) continue;
                return (Color)mesh.Colors[ix[i]] * u + (Color)mesh.Colors[ix[i + 1]] * v + (Color)mesh.Colors[ix[i + 2]] * w;
            }
            return Color.clear;
        }
        static bool Near(Color c, float r, float g, float b, float a = 1f) =>
            Math.Abs(c.r - r) < .012f && Math.Abs(c.g - g) < .012f && Math.Abs(c.b - b) < .012f && Math.Abs(c.a - a) < .012f;

        var bg = Draw(false, false);
        Check(Near(Pixel(bg, 16, 5), .5f, .5f, 0) && Near(Pixel(bg, 16, 35), .5f, .5f, 0)
            && Near(Pixel(bg, 32, 20), 0, 1, 0) && Near(Pixel(bg, 56, 20), 0, .5f, .5f),
            "emitted background pixels are red → green at x=32 → blue across 80 px, independent of y");
        Check(bg.Points.Select((p, i) => Math.Abs(bg.Uvs[i].x - p.x / 80f) < 1e-5f
            && Math.Abs(bg.Uvs[i].y - p.y / 40f) < 1e-5f).All(v => v),
            "stop cuts interpolate the original sprite UVs at every emitted vertex");
        var simple = Draw(false, false, input: reportExample);
        Check(simple.Points.Length == 4 && Near(Pixel(simple, 20, 2), .75f, 0, .25f)
            && Near(Pixel(simple, 20, 38), .75f, 0, .25f) && Near(Pixel(simple, 60, 20), .25f, 0, .75f),
            "report's 90-degree red-blue surface remains a horizontal ramp with only four original vertices");
        var alpha = Draw(false, false, input: translucent);
        Check(translucent.BackgroundGradientPaint.BandCuts.Length > 2
            && Near(Pixel(alpha, 40, 20), 1f / 6f, 0f, 5f / 6f, .6f),
            "emitted translucent midpoint matches premultiplied CSS paint without a red fringe");
        Check(Near(Pixel(Draw(false, true, 6), 48, 20), 1, 1, 1)
            && Near(Pixel(Draw(false, false, 6), 32, 20), 0, 1, 0),
            "rounded shape uses the independently authored white and green middle stops on press and release");
        var ring = Draw(true, false);
        var hard = Draw(true, true, 7);
        Check(Near(Pixel(ring, 40, 38), 0, 1, 0) && Near(Pixel(ring, 40, 20), 0, 0, 0, 0)
            && Near(Pixel(hard, 39.9f, 38), 1, 0, 0) && Near(Pixel(hard, 40.1f, 38), 0, 0, 1),
            "square and rounded outline pixels retain the green stop, hollow interior and pressed hard edge");
        var heavy = Draw(false, false, 20, 600);
        Check(heavy.Points.Length > 50000 && heavy.Points.Length <= 62000
            && heavy.Indices.Length % 3 == 0 && heavy.Indices.All(i => i >= 0 && i < heavy.Points.Length),
            "dense multistop slot runs publish only complete triangles within the 62000-vertex shape budget");
        node.BackgroundGradientTop = new[] { 1f, 1f, 0f, 1f };
        var edited = Draw(false, false);
        Check(edited.Points.Length == 4 && Near(Pixel(edited, 40, 40), 1, 1, 0)
            && Near(Pixel(edited, 40, 0), 0, 0, 1),
            "editing the legacy upper swatch immediately draws the edited vertical colours, not stale imported paint");
    }

    private static void VerifyDmContractGlyphs(FmNode node)
    {
        var asm = System.Reflection.Assembly.Load("Unity.TextMeshPro");
        Type infoType = asm.GetType("TMPro.TMP_TextInfo", true)!;
        Type charType = asm.GetType("TMPro.TMP_CharacterInfo", true)!;
        Type meshType = asm.GetType("TMPro.TMP_MeshInfo", true)!;
        object info = RuntimeHelpers.GetUninitializedObject(infoType);
        var chars = Array.CreateInstance(charType, 2);
        for (int i = 0; i < 2; i++)
        {
            object c = Activator.CreateInstance(charType)!;
            charType.GetField("isVisible")!.SetValue(c, true);
            charType.GetField("vertexIndex")!.SetValue(c, i * 4);
            chars.SetValue(c, i);
        }
        var vertices = new[] { new Vector3(0,0), new Vector3(0,10), new Vector3(10,10), new Vector3(10,0),
            new Vector3(10,0), new Vector3(10,10), new Vector3(20,10), new Vector3(20,0) };
        var colors = new Color32[8];
        var meshes = Array.CreateInstance(meshType, 1);
        object mesh = Activator.CreateInstance(meshType)!;
        meshType.GetField("vertices")!.SetValue(mesh, vertices);
        meshType.GetField("colors32")!.SetValue(mesh, colors);
        meshes.SetValue(mesh, 0);
        infoType.GetField("meshInfo")!.SetValue(info, meshes);
        infoType.GetField("characterInfo")!.SetValue(info, chars);
        infoType.GetField("characterCount")!.SetValue(info, 2);
        Type viewer = typeof(KeyViewer);
        object snapshot = Activator.CreateInstance(viewer.GetNestedType("TextGradientState", Hidden)!, true)!;
        var write = Method(viewer, "PaintDetailedGlyphs");
        write.Invoke(null, new object[] { info, node.TextGradientPaint, 1f, snapshot });
        Check(colors[0].r == 255 && colors[2].g == 255 && colors[4].g == 255 && colors[7].b == 255,
            "actual TMP glyph colours sample left, green middle and right across the complete text ink box");
        write.Invoke(null, new object[] { info, node.TextGradientPaintPressed, .5f, snapshot });
        Check(colors[0].r == 255 && colors[0].b == 255 && colors[7].g == 255 && colors[7].b == 255
            && Math.Abs(colors[0].a - 128) <= 1, "pressed glyph vertices reverse direction and apply label opacity once");
        write.Invoke(null, new object[] { info, node.CountTextGradientPaint, 1f, snapshot });
        Check(colors[0].r == 0 && colors[1].r == 255 && colors[7].r == 0 && colors[6].r == 255,
            "both actual counter glyph quads use the vertical counter paint rather than label paint");
    }
}
