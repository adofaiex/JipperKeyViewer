using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private static void DmContractLayout()
    {
        using var workspace = new StorageAuditWorkspace();
        string work = workspace.CreateCase("dmnote-tab-layout");
        string config = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        var viewer = MasterViewer("Source", 6, "Source");
        File.WriteAllText(Path.Combine(work, "config", "settings.json"), "{}");
        KeyViewer.Settings.Data.EnableRainForRow1 = false;
        KeyViewer.Settings.Data.EnableRainForRow2 = false;
        KeyViewer.Settings.Data.EnableRainForRow3 = false;
        var doc = JObject.Parse("""
            { "selectedKeyType":"tab", "useCustomCSS":true, "useCustomJS":true,
              "customCSS":{"content":"[data-state='inactive'] { --key-bg: #ff0000; }"},
              "tabCssOverrides":{"other":{"enabled":false},"tab":{"enabled":true,"path":"donor/tab.css","content":"[data-state='inactive'] { --key-bg: #0000ff; }"}},
              "keys":{"tab":["A","B"]},
              "keyPositions":{"tab":[{"dx":0,"dy":0,"width":120,"height":40,"groupId":"rh","count":17,
                    "noteColor":"#ffffff","noteOpacity":75,"noteOpacityTop":0,"noteOpacityBottom":100,
                    "inactiveImage":"","activeImage":null,"noteGlowEnabled":true,"noteGlowColor":"#00ff00","noteGlowOpacity":80},
                {"dx":140,"dy":50,"width":60,"noteWidth":19,"groupId":"g4","count":7}]},
              "statPositions":{"tab":[{"dx":0,"dy":90,"statType":"total","groupId":"rh"}]},
              "layerGroups":{"tab":[{"id":"rh","name":"Right hand"},{"id":"g4","name":"Other"},{"id":"unused","name":"Empty"}]},
              "noteSettings":{"speed":500,"trackHeight":150,"reverseFadeTopPx":215},
              "tabNoteOverrides":{"other":{"speed":8000},"tab":{"speed":1000,"trackHeight":300,"reverse":true,"reverseFadeBottomPx":290}},
              "graphPositions":{"other":[{}],"tab":[]} }
            """);
        var import = Method(typeof(KeyViewer), "ImportDmNotePresetFile");
        string Import(string name, JObject json)
        {
            string path = Path.Combine(work, name + ".json");
            File.WriteAllText(path, json.ToString());
            object?[] args = { path, null };
            if (!(bool)import.Invoke(viewer, args)!) throw new InvalidOperationException("DM Note import failed: " + args[1]);
            return (string)args[1]!;
        }
        string summary = Import("First", doc);
        var p = KeyViewer.Settings.Data;
        FmNode a = p.CustomNodes[0], b = p.CustomNodes[1], stat = p.CustomNodes[2];
        Check(a.Bg.SequenceEqual(new[] { 0f, 0f, 1f, 1f }) && summary.Contains("tab: tab"), "selected tab stylesheet overrides embedded global CSS without opening the donor path");
        Check(p.RainHeightRow1 == 300 && p.RainSpeedRow1 == 300 && a.ReverseRainTravel
            && a.TrailEntryFadePx == 290 && a.UseCustomRainEntryFade && a.TrailFadePx == 215 && a.UseCustomRainFade,
            "track settings merge per field, convert speed once and retain 500px-capable spatial overrides");
        Check(p.EnableRainForRow1 && p.EnableRainForRow2 && p.EnableRainForRow3,
            "disabled fixed row switches on the source profile cannot silence imported key rain");
        Check(a.RainWidth == 120 && b.RainWidth == 19 && a.RainColorTop[3] == 0 && a.RainColorBottom[3] == 1,
            "omitted width follows its key, explicit width wins, and zero/opaque rain endpoints remain independent");
        Check(a.UseCustomRainGlow && a.RainGlowEnabled && a.RainGlowColor[1] == 1 && Math.Abs(a.RainGlowOpacity - .8f) < .001f,
            "a DmNote solid note glow maps to the actual node glow rather than being reported as skipped");
        Check(summary.Contains(I18n.Tr("dmnote_js_plugins")) && !summary.Contains(I18n.Tr("dmnote_skip_graph"))
            && !summary.Contains(I18n.Tr("dmnote_skip_images")), "empty media paths and empty current-tab tables do not create false positives");
        Check(p.LayerGroups.Select(g => g.Name).SequenceEqual(new[] { "Right hand", "Other", "Empty" })
            && a.GroupId == "rh" && b.GroupId == "g4" && stat.GroupId == "rh" && stat.StatCountsWholeLayout,
            "original groups, membership, and a named empty group survive profile activation");
        string actualScope = (string)typeof(FmNode).GetProperty("StatGroupId", Hidden)!.GetValue(stat)!;
        // The offline viewer is allocated without running MonoBehaviour's native constructor.
        typeof(KeyViewer).GetField("groupTotals", Hidden)!.SetValue(viewer, new Dictionary<string, long>());
        var total = Method(typeof(KeyViewer), "CustomGroupTotal").CreateDelegate<Func<string, long>>(viewer);
        Check(total("rh") == 17 && total(actualScope) == 24, "a grouped DmNote stat still counts the entire selected tab");
        Check(Method(typeof(ProfileData), "AllocateLayerGroupId").CreateDelegate<Func<string>>(p)() == "g5",
            "a later editor group does not collide with an imported group id");
        string saved = File.ReadAllText(Path.Combine(config, "First.json"));
        Check(JObject.Parse(saved)["CustomNodes"]![2]!["GroupId"]!.Value<string>() == "rh",
            "source membership is persisted, not just displayed during the first build");

        doc["tabCssOverrides"]!["tab"]!["enabled"] = false;
        summary = Import("TabOff", doc);
        Check(KeyViewer.Settings.Data.CustomNodes[0].Bg == null && !summary.Contains(I18n.Tr("dmnote_css_applied"))
            && summary.Contains(I18n.Tr("dmnote_js_plugins")), "per-tab CSS disable wins and does not suppress JavaScript disclosure");
        doc["tabCssOverrides"]!["tab"]!["enabled"] = true;
        doc["useCustomCSS"] = false;
        Import("GlobalOff", doc);
        Check(KeyViewer.Settings.Data.CustomNodes[0].Bg == null, "global CSS off disables a populated enabled tab stylesheet");
        doc["useCustomCSS"] = true;
        doc["tabCssOverrides"]!["tab"]!["path"] = "";
        Import("NoTabFile", doc);
        Check(KeyViewer.Settings.Data.CustomNodes[0].Bg[0] == 1f, "a tab CSS record without its file marker falls back to global CSS");
        doc.Remove("customCSS");
        doc.Remove("useCustomCSS");
        doc.Remove("noteSettings");
        doc["tabCssOverrides"]!["tab"]!["path"] = "tab.css";
        ((JObject)doc["tabNoteOverrides"]!["tab"]!).Remove("trackHeight");
        Import("SingleTab", doc);
        Check(KeyViewer.Settings.Data.RainHeightRow1 == 300 && KeyViewer.Settings.Data.RainSpeedRow1 == 300
            && KeyViewer.Settings.Data.CustomNodes[0].Bg[2] == 1, "single-tab export works without global CSS or note settings");
        doc.Remove("tabNoteOverrides");
        doc["noteSettings"] = new JObject { ["speed"] = 9999, ["fadePosition"] = "both" };
        Import("OldFades", doc);
        Check(Math.Abs(KeyViewer.Settings.Data.RainSpeedRow1 - 2999.7f) < .01f && KeyViewer.Settings.Data.RainEntryFadePx == 50
            && KeyViewer.Settings.Data.RainFadePx == 50 && !KeyViewer.Settings.Data.EnableRainFade,
            "fastest valid speed survives unit conversion and old two-ended fade migrates without a donor release fade");
        var sourceKey = (JObject)doc["keyPositions"]!["tab"]![0]!;
        sourceKey["noteEffectEnabled"] = false;
        sourceKey["noteEnabled"] = JValue.CreateNull();
        sourceKey["noteOpacity"] = 25;
        sourceKey["noteGlowColor"] = JObject.Parse("""{"type":"gradient","top":"#000000","bottom":"#ffffff"}""");
        sourceKey["noteGlowOpacityTop"] = 40;
        sourceKey["noteGlowOpacityBottom"] = 80;
        sourceKey["noteGradient"] = JObject.Parse("""{"angle":180,"stops":[{"pos":0,"color":"#000000"},{"pos":1,"color":"#ffffff"}]}""");
        Import("VerticalStops", doc);
        a = KeyViewer.Settings.Data.CustomNodes[0];
        Check(!a.RainEnabled && a.RainColorTop[3] == .25f && a.RainColorBottom[3] == .25f
            && a.RainColorTop[0] == 0f && a.RainColorBottom[0] == 1f,
            "a simple modern vertical paint uses its global opacity just like a multi-stop LUT; a null legacy switch cannot re-enable rain");
        Check(a.RainGlowColor[0] == 1f && a.RainGlowColorTop[0] == 0f && Math.Abs(a.RainGlowOpacity - .8f) < .001f
            && Math.Abs(a.RainGlowColorTop[3] * a.RainGlowOpacity - .4f) < .001f,
            "dmsnow-style glow retains its two colors and end opacities independently of body paint");
        DmContractRotatedRain();
        DmContractPaintedRain();
    }

    private static void DmContractRotatedRain()
    {
        const string input = """
            {"keys":{"test":["A","B","C"]},"keyPositions":{"test":[
              {"x":10,"y":0,"w":80,"h":60,"rotation":90},
              {"x":80,"y":100,"w":80,"h":60,"rotation":90,"noteAutoYCorrection":false},
              {"x":600,"y":400,"w":80,"h":60,"rotation":-90}]}}
            """;
        object?[] args = { input, null, null, null };
        Check((bool)Method(typeof(KeyViewer), "TryParseDmNoteJson").Invoke(null, args)!, "rotated DmNote tracks parse");
        var nodes = (List<FmNode>)args[1]!.GetType().GetField("Nodes")!.GetValue(args[1])!;
        Check(nodes[0].UseDmNoteLayout && nodes[0].RotationZ == -90f && Math.Abs(nodes[0].RainOffsetY - 68) < .001f
            && nodes[1].RainOffsetY == -2f && nodes[2].RainOffsetY == -2f,
            "clockwise maps to Unity Z, rotated hitlines align only to keys facing the same way");

        var key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
        key.keySize = new Vector2(8, 8);
        key.CustomNode = new FmNode { UseDmNoteLayout = true, ReverseRainTravel = true, RotationZ = -90 };
        var system = new RainSystem(new KeyViewerSettings { Data = new ProfileData { EnableRainGradient = false } });
        var place = Method(typeof(RainSystem), "UpdateRectAndTrail")
            .CreateDelegate<Action<RawRain, Key, int, Vector2, float, float>>(system);
        var rain = new RawRain(0) { NodeWidth = 8, growing = true, HasTrackBase = true, TrackBaseY = -267, StartOffsetY = 0,
            mainColor = Color.white, ColorTop = new Color(1, 1, 1, 0) };
        rain.UpdateLocation(true, 1f, 100f, 25f);
        place(rain, key, 0, Vector2.zero, 100f, 1f);
        Check(rain.dNear == 75 && rain.dFar == 100, "reverse mirrors the held interval to the far end of the original track");
        using var mesh = new VertexHelper();
        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        var draw = Method(typeof(RainLayer), "DrawDrop");
        draw.Invoke(layer, new[] { (object)mesh, rain, true, Enum.ToObject(draw.GetParameters()[3].ParameterType, 0) });
        var vertices = MasterReviewVertices(mesh);
        Check(vertices.Length == 4 && vertices.All(v => v.position.x > 82.9f && v.position.y >= -4.01f && v.position.y <= 4.01f)
            && vertices.Any(v => v.color.a == 0) && vertices.Any(v => v.color.a == 64),
            "the emitted reverse body rotates about the key and retains the actual far-quarter opacity range");
        rain.UpdateLocation(false, 1f, 100f, 10f);
        place(rain, key, 0, Vector2.zero, 100f, 1f);
        Check(rain.dNear == 65 && rain.dFar == 90, "released reverse body moves toward the same origin without changing length");
    }

    private static void DmContractPaintedRain()
    {
        const string input = """
            {"keys":{"test":["A"]},"keyPositions":{"test":[{"dx":0,"dy":0,"width":100,"height":60,
              "noteOpacity":50,"noteGradient":{"angle":90,"stops":[
                {"pos":0,"color":"#ff0000"},{"pos":0.35,"color":"#00ff00"},
                {"pos":0.35,"color":"#0000ff"},{"pos":1,"color":"#ffffff"}]}}]}}
            """;
        object?[] args = { input, null, null, null };
        Check((bool)Method(typeof(KeyViewer), "TryParseDmNoteJson").Invoke(null, args)!, "four-stop DmNote body imports");
        var node = ((List<FmNode>)args[1]!.GetType().GetField("Nodes")!.GetValue(args[1])!).Single();
        var key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
        key.CustomNode = node;
        var paint = node.GetRainGradientPaint();
        Check(paint?.Angle == 90 && paint.Positions.SequenceEqual(new[] { 0f, .35f, .35f, 1f }),
            "rain paint preserves its authored angle and hard interior stop");
        var drop = new RawRain(0) { rect = new Rect(0, 0, 100, 50), dNear = 25, dFar = 75, trackHeight = 100, scaleF = 1 };
        Method(typeof(RainSystem), "ApplyNodeRainOverrides").Invoke(null, new object[] { drop, key, false });
        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        var draw = Method(typeof(RainLayer), "DrawDrop");
        var body = Enum.ToObject(draw.GetParameters()[3].ParameterType, 2);
        using var vh = new VertexHelper();
        void Draw()
        {
            vh.Clear();
            draw.Invoke(layer, new[] { (object)vh, drop, true, body });
        }
        Draw();
        var vertices = MasterReviewVertices(vh);
        var edge = vertices.Where(v => Math.Abs(v.position.x - 35) < .001f).ToArray();
        Check(edge.Any(v => v.color.g == 255 && v.color.b == 0) && edge.Any(v => v.color.b == 255 && v.color.g == 0)
            && vertices.All(v => Math.Abs(v.color.a - 128) <= 1),
            "rain vertices split the horizontal hard stop at exactly 35px, retaining opacity");
        var data = new ProfileData { CustomNodes = new List<FmNode> { node } };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        Method(typeof(RainSystem), "SyncCachedSpeeds").Invoke(system, null);
        var vertexCost = Method(typeof(RainSystem), "CurrentLayerVertexCost");
        int reserved = (int)vertexCost.Invoke(system, new object[] { drop })!;
        Check(reserved >= vh.currentVertCount, "multi-stop rain is included in the live geometry reservation");
        // Premultiplied CSS can require more cuts than the number of authored stops.
        // Budget actual geometry, not just the two endpoints of a variable-alpha interval.
        var extra = new FmGradientPaint { Angle = 90, Positions = new[] { 0f, 1f },
            Rgba = new[] { 1f, 0f, 0f, .01f, 0f, 0f, 1f, 1f } };
        node.RainGradientPaint = extra;
        drop.fadePx = drop.entryFadePx = 0;
        Method(typeof(RainSystem), "ApplyNodeRainOverrides").Invoke(null, new object[] { drop, key, false });
        var separate = new RainSystem(new KeyViewerSettings { Data = data });
        Method(typeof(RainSystem), "SyncCachedSpeeds").Invoke(separate, null);
        Draw();
        int extraBudget = (int)vertexCost.Invoke(separate, new object[] { drop })!;
        Check(extra.BandCuts.Length > extra.Positions.Length && vh.currentVertCount > 6 && extraBudget >= vh.currentVertCount,
            "translucent multicolor rain reserves all the subdivision geometry its emitter actually writes");
        node.RainGradientPaint = paint;
        Method(typeof(RainSystem), "ApplyNodeRainOverrides").Invoke(null, new object[] { drop, key, false });
        paint!.Angle = 0f;
        Draw();
        vertices = MasterReviewVertices(vh);
        edge = vertices.Where(v => Math.Abs(v.position.y - 10) < .001f).ToArray();
        Check(edge.Any(v => v.color.g == 255 && v.color.b == 0) && edge.Any(v => v.color.b == 255 && v.color.g == 0),
            "the 35% stop stays at track distance 35 when the visible body starts at distance 25");
        drop.fadePx = 50;
        Draw();
        vertices = MasterReviewVertices(vh);
        Check(vertices.Where(v => v.position.y == 50).All(v => Math.Abs(v.color.a - 64) <= 1)
            && vertices.Any(v => v.position.y == 50), "the exit mask multiplies the shaded rain paint independently");
        drop.fadePx = 0;
        paint.Angle = 90f;
        node.UseRainColorPressed = true;
        node.RainColorBottomPressed = node.RainColorTopPressed = new[] { 1f, 0f, 1f, 1f };
        void ResolveColors(float time)
        {
            object?[] colors = { drop, node, Color.white, time, null, null };
            Method(typeof(RainSystem), "ResolveNormalRainColors").Invoke(null, colors);
            drop.mainColor = (Color)colors[4]!;
            drop.ColorTop = (Color)colors[5]!;
        }
        ResolveColors(1f);
        Draw();
        vertices = MasterReviewVertices(vh);
        Check(vertices.Length >= 4 && vertices.All(v => v.color.r == 255 && v.color.g == 0 && v.color.b == 255 && v.color.a == 255),
            "an editor-selected instant pressed rain colour replaces the whole imported paint, including the green interior");
        var channel = typeof(RawRain).GetField("PressChannels", Hidden)!;
        channel.SetValue(drop, Enum.Parse(channel.FieldType, "Color"));
        node.RainColorEasePress = "linear";
        node.RainColorDurPress = 1000;
        ResolveColors(.5f);
        Draw();
        vertices = MasterReviewVertices(vh);
        Check(vertices.Any(v => Math.Abs(v.position.x - 35) < .001f && Math.Abs(v.color.r - 128) <= 1
            && Math.Abs(v.color.g - 128) <= 1 && Math.Abs(v.color.b - 128) <= 1 && Math.Abs(v.color.a - 191) <= 1),
            "the existing press animation interpolates the authored middle stop as well as both endpoints");
        node.UseRainColorPressed = false;
        node.RainColorTop = new[] { .27f, .19f, .1f, 1f };
        Method(typeof(RainSystem), "ApplyNodeRainOverrides").Invoke(null, new object[] { drop, key, false });
        Check(node.GetRainGradientPaint() == null && typeof(RawRain).GetField("BodyPaint", Hidden)!.GetValue(drop) == null,
            "editing the legacy rain swatches detaches stale source paint from in-flight drops");
    }
}
