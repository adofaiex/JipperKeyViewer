using System.Runtime.CompilerServices;
using System.Text;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;
using Newtonsoft.Json.Linq;

internal static partial class Program
{
    private static void CheckWholeTabPanels(KeyViewer viewer, ProfileData profile)
    {
        Type type = typeof(KeyViewer);
        var kpsPanel = profile.CustomNodes.Single(n => n.NodeType == 1);
        var totalPanel = profile.CustomNodes.Single(n => n.NodeType == 2);
        var firstKey = profile.CustomNodes.Single(n => n.Count == 17);
        var lastKey = profile.CustomNodes.Single(n => n.Count == 7);
        var times = new Queue<long>();
        type.GetField("PressTimes", Hidden)!.SetValue(viewer, times);
        type.GetField("groupTotals", Hidden)!.SetValue(viewer, new Dictionary<string, long>());
        type.GetField("customKpsGroups", Hidden)!.SetValue(viewer, new HashSet<string> { kpsPanel.GroupId });
        Method(type, "RecalculateCustomTotalCount").Invoke(viewer, null);
        var record = Method(type, "RecordCustomPressCount").CreateDelegate<Func<FmNode, ProfileData, bool>>(viewer);
        var enqueue = Method(type, "EnqueueCustomGroupPress").CreateDelegate<Action<string, long>>(viewer);
        var total = Method(type, "CustomGroupTotal").CreateDelegate<Func<string, long>>(viewer);
        var kps = Method(type, "CustomGroupKps").CreateDelegate<Func<string, long, int>>(viewer);
        foreach (var key in new[] { firstKey, lastKey })
        {
            record(key, profile);
            times.Enqueue(1000);
            enqueue(key.GroupId, 1000);
        }
        Check(firstKey.GroupId != lastKey.GroupId && total(lastKey.GroupId) == 8
            && total(totalPanel.GroupId) == 26 && kps(kpsPanel.GroupId, 1000) == 2,
            "imported panels read the production whole-tab Total and KPS across both key groups");
    }

    private static void MasterDmNoteGroupLimits(string work)
    {
        static JObject Tab(int keyCount, int statCount)
        {
            var keys = new JArray();
            for (int i = 0; i < keyCount; i++) keys.Add(new JObject { ["dx"] = i % 100, ["dy"] = 20 });
            var stats = new JArray();
            for (int i = 0; i < statCount; i++) stats.Add(new JObject { ["statType"] = "KPS", ["dx"] = i, ["dy"] = 20 });
            return new JObject
            {
                ["keyPositions"] = new JObject { ["tab"] = keys }, ["statPositions"] = new JObject { ["tab"] = stats },
                ["keys"] = new JObject { ["tab"] = new JArray(Enumerable.Repeat("A", keyCount)) }
            };
        }
        static List<FmNode> Parse(JObject preset)
        {
            object?[] args = { preset.ToString(), null, null, null };
            if (!(bool)Method(typeof(KeyViewer), "TryParseDmNoteJson").Invoke(null, args)!)
                throw new Exception("Unexpected DM Note rejection: " + args[2]);
            return (List<FmNode>)args[1]!.GetType().GetField("Nodes")!.GetValue(args[1])!;
        }
        var single = Parse(Tab(110, 2));
        Check(single.Count == 112 && single.All(n => n.GroupId == "g1"),
            "a 112-slot tab keeps its original single group including its panels");
        var largest = Parse(Tab(113, 112));
        Check(largest.Count(n => n.NodeType == 1 && string.IsNullOrEmpty(n.GroupId)) == 112
            && largest.GroupBy(n => n.GroupId).All(g => g.Count() <= 112),
            "all 112 whole-page panels fit in the ungrouped bucket alongside two key groups");

        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string meta = Path.Combine(work, "config", "settings.json"), old = Path.Combine(profiles, "Old.json");
        const string header = """{"Version":6,"CurrentProfile":"Old","ProfileNames":["Old"]}""";
        const string saved = """{"DataVersion":6,"Count":[29]}""";
        File.WriteAllText(meta, header);
        File.WriteAllText(old, saved);
        var viewer = MasterViewer("Old", 6, "Old");
        void Reject(JObject document, string limit)
        {
            string path = Path.Combine(work, "Rejected.json");
            File.WriteAllText(path, document.ToString());
            object?[] args = { path, null };
            bool imported = (bool)Method(typeof(KeyViewer), "ImportDmNotePresetFile").Invoke(viewer, args)!;
            Check(!imported && ((string)args[1]!).Contains(limit) && File.ReadAllText(meta) == header
                && File.ReadAllText(old) == saved && Directory.GetFiles(profiles).Length == 1
                && !Directory.Exists(Path.Combine(work, ".jkv-staging")),
                "unrepresentable DM Note input reports the " + limit + "-slot limit before any save or staging");
        }
        // Visual groups and statistic scope are now independent. Even an overflow chunk
        // of stat panels can retain whole-tab semantics without overfilling a bucket.
        var manyStats = Parse(Tab(113, 113));
        Check(manyStats.Count == 226 && manyStats.Where(n => n.NodeType == 1).All(n => n.StatCountsWholeLayout)
            && manyStats.GroupBy(n => n.GroupId).All(g => g.Count() <= 112),
            "a 113th whole-layout panel can be grouped without changing what it counts or deleting keys");
        Reject(Tab(4095, 2), "4096");

        string staging = Path.Combine(work, ".jkv-staging");
        File.WriteAllText(staging, "unrelated file");
        string layout = Path.Combine(work, "Small.json");
        File.WriteAllText(layout, Tab(2, 1).ToString());
        object?[] small = { layout, null };
        Check((bool)Method(typeof(KeyViewer), "ImportDmNotePresetFile").Invoke(viewer, small)!
            && File.ReadAllText(staging) == "unrelated file",
            "a settings-only DM Note import does not need a writable asset staging directory");
        string large = Path.Combine(work, "Large.json");
        File.WriteAllText(large, Tab(2049, 0).ToString());
        object?[] many = { large, null };
        Check((bool)Method(typeof(KeyViewer), "ImportDmNotePresetFile").Invoke(viewer, many)!
            && ((string)many[1]!).Contains("2048") && KeyViewer.Settings.Data.CustomNodes.Count == 2049
            && KeyViewer.Settings.Data.CustomNodes.GroupBy(n => n.GroupId).All(g => g.Count() <= 112)
            && ((JArray)JObject.Parse(File.ReadAllText(Path.Combine(profiles, "Large.json")))["CustomNodes"]!).Count == 2049,
            "a large editable tab retains every key on disk and reports the simultaneous display limit");
    }

    private static void MasterDmNote(string work)
    {
        const string svg = "<svg xmlns='http://www.w3.org/2000/svg'><path d='M1 1'/></svg>";
        const string pngBase64 = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mP8/x8AAwMCAO+ip1sAAAAASUVORK5CYII=";
        string dataUri = Convert.ToBase64String(Encoding.UTF8.GetBytes(svg));
        string css = ".icon::before {mask-image:url(data:image/svg+xml;base64," + dataUri + ");}"
            + ".keep::before {mask-image:url(data:image/svg+xml;base64," + dataUri + ");}"
            + ".legacy::before {mask-image:url(data:image/svg+xml;base64," + dataUri + ");}"
            + ".oldconverted::before {mask-image:url(data:image/svg+xml;base64," + dataUri + ");}"
            + ".raster::before {mask-image:url(data:image/png;base64," + pngBase64 + ");}"
            + ":is(.a,.b), .c {--key-border:2px solid rgba(255, 0, 0, 0.5);}"
            + "[data-state='inactive'] {--key-text-color:rgba(255,0,0,.5);}"
            + "[data-state='active'] {--key-text-color:rgba(0,0,255,1);}"
            + ".counter[data-counter-state='inactive'] {--counter-color:rgba(0,255,0,.5);}"
            + ".counter[data-counter-state='active'] {--counter-color:#ffffff;}"
            + ".effect[data-state='active'] {box-shadow:0 3px 12px rgba(0,0,0,.5) !important; transform:scale(.7) !important;}";

        var keys = new JArray();
        var names = new JArray();
        for (int i = 0; i < 113; i++)
        {
            keys.Add(new JObject { ["dx"] = i * 10, ["dy"] = 20, ["width"] = 40, ["height"] = 50 });
            names.Add("A");
        }
        keys[0]!["className"] = "icon effect a";
        keys[0]!["count"] = 17;
        keys[112]!["count"] = 7;
        keys[0]!["quartzLabelEnabled"] = false;
        keys[0]!["borderWidth"] = 0;
        keys[0]!["useInlineStyles"] = true;
        keys[0]!["noteBorderWidth"] = 3;
        keys[1]!["className"] = "b";
        keys[1]!["dy"] = 120;
        keys[1]!["height"] = 85;
        keys[1]!["noteAutoYCorrection"] = true;
        keys[2]!["className"] = "c";
        keys[2]!["dy"] = 220;
        keys[2]!["noteAutoYCorrection"] = false;
        keys[2]!["noteOffsetY"] = 11;
        keys[3]!["className"] = "raster";
        keys[4]!["dy"] = -180;
        keys[4]!["hidden"] = true;
        keys[5]!["className"] = "legacy";
        keys[6]!["borderWidth"] = 4;
        keys[6]!["noteBorderWidth"] = 0;
        keys[7]!["className"] = "keep";
        keys[8]!["className"] = "oldconverted";
        string preset = Path.Combine(work, "Layout.json");
        var document = new JObject
        {
            ["keys"] = new JObject { ["test"] = names },
            ["keyPositions"] = new JObject { ["test"] = keys },
            ["statPositions"] = new JObject { ["test"] = new JArray(
                new JObject { ["statType"] = "KPS", ["x"] = 0, ["y"] = 40 },
                new JObject { ["statType"] = "Total", ["x"] = 70, ["y"] = 40 }) },
            ["useCustomCSS"] = true,
            ["customCSS"] = new JObject { ["content"] = css }
        };
        File.WriteAllText(preset, document.ToString());
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string icons = Directory.CreateDirectory(Path.Combine(work, "CustomImages", "dmnote-icons")).FullName;
        string meta = Path.Combine(work, "config", "settings.json");
        File.WriteAllText(meta, "{}");
        string keep = Path.Combine(icons, "keep.svg");
        File.WriteAllText(keep, "local artwork");
        string legacyIcon = Path.Combine(icons, "legacy.svg");
        File.WriteAllText(legacyIcon, dataUri);
        byte[] converted = Convert.FromBase64String(pngBase64);
        string png = Path.Combine(icons, "icon.png");
        File.WriteAllBytes(png, converted);
        File.WriteAllBytes(Path.Combine(icons, "keep.png"), converted);
        File.WriteAllText(Path.Combine(icons, "oldconverted.svg"), dataUri);
        File.WriteAllBytes(Path.Combine(icons, "oldconverted.png"), converted);
        var viewer = MasterViewer("Original", 6, "Original");
        KeyViewer.Settings.Data.FixedLayoutTotalBeforeCustom = 86;
        var loadError = typeof(KeyViewer).GetField("profileLoadError", Hidden)!;
        bool Import(out string message)
        {
            object?[] args = { preset, null };
            bool success = (bool)Method(typeof(KeyViewer), "ImportDmNotePresetFile").Invoke(viewer, args)!;
            message = (string)args[1]!;
            return success;
        }
        string raster = Path.Combine(icons, "raster.raster.png");
        bool NoImportArtifacts() => !File.Exists(Path.Combine(icons, "icon.svg")) && !File.Exists(Path.Combine(icons, "raster.png"))
            && !File.Exists(raster)
            && !File.Exists(Path.Combine(profiles, "Layout.json")) && File.ReadAllText(keep) == "local artwork"
            && File.ReadAllText(legacyIcon) == dataUri && !File.Exists(Path.Combine(icons, "legacy (2).svg"))
            && !File.Exists(Path.Combine(icons, "keep (2).svg")) && File.ReadAllBytes(png).SequenceEqual(converted);

        loadError.SetValue(viewer, "saving paused");
        Check(!Import(out string failure) && failure.Contains("saving paused") && NoImportArtifacts(),
            "a DmNote import with paused saves leaves all existing images intact and publishes no files");
        loadError.SetValue(viewer, null);
        using (File.Open(meta, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!Import(out _) && NoImportArtifacts() && KeyViewer.Settings.CurrentProfile == "Original",
                "a late activation failure rolls back only newly published icons and the proposed profile");

        Check(Import(out string result), "DmNote can retry and activate its new profile after release: " + result);
        ProfileData active = KeyViewer.Settings.Data;
        FmNode first = active.CustomNodes.First(), second = active.CustomNodes[1], third = active.CustomNodes[2];
        var saved = JObject.Parse(File.ReadAllText(Path.Combine(profiles, "Layout.json")));
        Check(active.CustomNodes.Count == 115 && active.CustomNodes.Select(n => n.Id).SequenceEqual(Enumerable.Range(1, 115))
            && active.CustomNodes.GroupBy(n => n.GroupId).Select(g => g.Count()).SequenceEqual(new[] { 112, 1, 2 })
            && active.LayerGroups.Count == 2 && active.LayerGroupNextId == 3 && ((JArray)saved["CustomNodes"]!).Count == 115,
            "all 113 keys and both stat panels survive sanitization and disk reload in individually valid buckets");
        CheckWholeTabPanels(viewer, active);
        Check(active.FixedLayoutTotalBeforeCustom == 0, "a DmNote layout starts with its own fixed-layout total");
        Check(File.ReadAllBytes(Path.Combine(icons, "icon.svg")).SequenceEqual(Encoding.UTF8.GetBytes(svg))
            && File.ReadAllText(keep) == "local artwork" && File.ReadAllBytes(raster).SequenceEqual(converted),
            "SVG and PNG data URIs publish decoded bytes, and existing artwork is preserved");
        Check(File.ReadAllText(legacyIcon) == dataUri && File.ReadAllText(Path.Combine(icons, "legacy (2).svg")) == svg
            && active.CustomNodes[5].DmNoteIconPath == "dmnote-icons/legacy (2).png" && File.ReadAllText(Path.Combine(icons, "keep (2).svg")) == svg,
            "a stale Base64 export or a hand-edited SVG is retained alongside the newly decoded conversion source");
        Check(active.CustomNodes[7].DmNoteIconPath == "dmnote-icons/keep (2).png"
            && active.CustomNodes[8].DmNoteIconPath == "dmnote-icons/oldconverted.png",
            "converted PNGs are recovered for matching legacy sources but never borrowed from another theme");
        var resolveImage = Method(typeof(KeyViewer), "ResolveCustomImagePath").CreateDelegate<Func<string, string>>();
        var rasterKey = active.CustomNodes[3];
        Check(first.NodeType == 0 && first.KeyBind == "A" && string.IsNullOrEmpty(first.ImagePath)
            && File.ReadAllBytes(resolveImage(first.DmNoteIconPath)).SequenceEqual(converted)
            && rasterKey.NodeType == 0 && string.IsNullOrEmpty(rasterKey.ImagePath)
            && File.ReadAllBytes(resolveImage(rasterKey.DmNoteIconPath)).SequenceEqual(converted),
            "ordinary keys resolve both a converted sibling PNG and a directly embedded PNG through their overlay paths");
        Check(first.HideLabel && first.KeyBind == "A", "a hidden Quartz label remains hidden without unbinding its key");
        Check(first.BorderThickness == 0f && first.Outline[3] == 0f && first.UseCustomRainOutline
            && first.RainOutlineEnabled && first.RainOutlineWidth == 3f, "a zero key border leaves the independent 3px note border enabled");
        FmNode noNoteBorder = active.CustomNodes[6];
        Check(noNoteBorder.BorderThickness == 4f && noNoteBorder.UseCustomRainOutline
            && !noNoteBorder.RainOutlineEnabled, "an explicit zero note border remains off beside a nonzero key border");
        Check(second.BorderThickness == 2f && third.BorderThickness == 2f && second.Outline[0] == 1f
            && second.Outline[1] == 0f && second.Outline[3] == .5f && third.Outline[3] == .5f,
            "an ordinary selector after :is() survives and both keep the full rgba border token");
        Check(second.TextColor[3] * second.TextOpacity == .5f && second.TextColorPressed[3] * second.TextOpacity == 1f
            && second.CountTextColor[3] * second.CountTextOpacity == .5f && second.CountTextColorPressed[3] * second.CountTextOpacity == 1f,
            "the effective label and counter opacity is 0.5 idle and 1 pressed");
        Check(first.UseGlow && first.GlowSize == 0f && first.GlowPressedOverride && first.GlowSizePressed == 12f
            && first.GlowColorPressed[3] * first.GlowOpacityPressed == .5f, "a press-only drop shadow is absent at rest and visible on press");
        Check(active.EnablePressAnimation && first.PressAnimEnabled && first.UseCustomPressAnim && first.PressAnimScale == .7f
            && !second.PressAnimEnabled, "press-only scale enables the runtime profile and node gates without animating unrelated keys");
        var system = new RainSystem(KeyViewer.Settings);
        var birth = Method(typeof(RainSystem), "CreateRainDropForKey").CreateDelegate<Action<int, Key, bool>>(system);
        var place = Method(typeof(RainSystem), "UpdateRectAndTrail")
            .CreateDelegate<Action<RawRain, Key, int, Vector2, float, float>>(system);
        var center = Method(typeof(KeyViewer), "CustomNodeCenterY").CreateDelegate<Func<FmNode, float>>();
        float Origin(FmNode n)
        {
            var key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
            key.rainList = new List<RawRain>();
            key.CustomNode = n;
            key.keySize = new Vector2(n.Width, n.Height);
            birth(n.Id, key, false);
            var rain = key.rainList.Single();
            rain.UpdateLocation(true, 1f, 100f, 8f);
            place(rain, key, n.Id, new Vector2(n.X, center(n)), 100f, 1f);
            return rain.rect.yMin;
        }
        Check(Origin(first) == 1060f && Origin(second) == Origin(first) && Origin(third) == 849f,
            "auto-Y aligns distinct visible rows at their top edge; a local origin retains its downward DM Note offset");
        File.WriteAllBytes(Path.Combine(icons, "keep (2).png"), converted);
        Check(Import(out _) && File.Exists(resolveImage(KeyViewer.Settings.Data.CustomNodes[7].DmNoteIconPath))
            && KeyViewer.Settings.Data.CustomNodes[7].DmNoteIconPath == "dmnote-icons/keep (2).png"
            && !File.Exists(Path.Combine(icons, "keep (3).svg")) && File.ReadAllText(keep) == "local artwork"
            && File.ReadAllText(legacyIcon) == dataUri,
            "reimport reuses matching decoded variants and keeps both user files and the completed conversion");
    }
}
