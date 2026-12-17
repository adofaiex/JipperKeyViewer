using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal static partial class Program
{
    private static void ReviewDmNoteSemantics()
    {
        using var sandbox = new StorageAuditWorkspace();
        ReviewDmCounterInk(sandbox);
        ReviewDmSelectorExclusions(sandbox);
        ReviewDmCompanionCssLimit(sandbox);
        ReviewDmBackQuote(sandbox);
        ReviewDmFallbackPages(sandbox);
        ClaudeAuditDmNoteImportFixes(sandbox);
    }

    // Exercise the file importer, then read the profile it actually published.
    private static (bool Ok, string Message, FmNode[] Nodes) ReviewDmImport(
        StorageAuditWorkspace sandbox, string name, JObject preset, string? css = null)
    {
        string work = sandbox.CreateCase(name);
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        var viewer = MasterViewer("Original", 6, "Original");
        string source = Path.Combine(work, name + ".json");
        string target = Path.Combine(profiles, name + ".json");
        File.WriteAllText(source, preset.ToString());
        if (css != null) File.WriteAllText(Path.ChangeExtension(source, ".css"), css);
        object?[] args = { source, null };
        if (Method(typeof(KeyViewer), "ImportDmNotePresetFile").Invoke(viewer, args) is not true)
        {
            Check(!File.Exists(target) && KeyViewer.Settings.CurrentProfile == "Original",
                name + ": rejection does not activate or publish a different profile");
            return (false, (string)args[1]!, Array.Empty<FmNode>());
        }
        Check(KeyViewer.Settings.CurrentProfile == name, name + ": file import activated the published profile");
        var saved = JObject.Parse(File.ReadAllText(target));
        return (true, (string)args[1]!, saved["CustomNodes"]!.ToObject<FmNode[]>()!);
    }

    private static void ReviewDmCounterInk(StorageAuditWorkspace sandbox)
    {
        var preset = JObject.Parse("""
            {"selectedKeyType":"play","keys":{"play":["A","B"]},"keyPositions":{"play":[
                {"x":0,"y":0},{"x":60,"y":0,"className":"blue","useInlineStyles":true}]}}
            """);
        // Both declarations coexist in Rainbow's inactive rule. Its active counter is
        // transparent text over a gradient; losing that gradient is not a valid fix for idle ink.
        var rainbow = ReviewDmImport(sandbox, "Rainbow", preset, """
            .counter[data-counter-state="inactive"] {
              color: rgba(255, 255, 255, 0.8) !important;
              --counter-color: #474244;
              --counter-stroke-color: transparent;
            }
            .counter[data-counter-state="active"], .counter[data-counter-state="active"] * {
              background: linear-gradient(45deg, #f00, #0f0, #00f) !important;
              -webkit-background-clip: text !important;
              -webkit-text-fill-color: transparent !important;
              color: transparent !important;
            }
            .blue .counter[data-counter-state="active"] { --counter-color: #2ebef3; }
            """);
        Check(rainbow.Ok && rainbow.Nodes.Length == 2 && rainbow.Nodes.All(n =>
            n.UseCustomCountTextColor && n.CountTextColor.SequenceEqual(new[] { 1f, 1f, 1f, .8f })
            && n.CountTextGradientLeft.SequenceEqual(n.CountTextColor)
            && n.CountTextGradientRight.SequenceEqual(n.CountTextColor)),
            "Rainbow: the direct important idle ink survives alongside the grey variable, including its alpha");
        Check(rainbow.Nodes.All(n => n.UseCountTextGradient && n.UsePressedCountTextGradient
            && n.CountTextGradientPaintPressed?.Sample(.5f).g == 1f),
            "Rainbow: the active counter still exposes its gradient over both plain and blue keys");

        var neon = ReviewDmImport(sandbox, "Neon", preset, """
            .counter[data-counter-state="inactive"] { --counter-color:#474244; }
            .counter[data-counter-state="active"] { --counter-color:#ff2b80; }
            .blue .counter[data-counter-state="active"] { --counter-color:#2ebef3; }
            """);
        Check(neon.Ok && neon.Nodes.All(n => n.CountTextColor.SequenceEqual(new[] { 71/255f, 66/255f, 68/255f, 1f }))
            && neon.Nodes[0].CountTextColorPressed.SequenceEqual(new[] { 1f, 43/255f, 128/255f, 1f })
            && neon.Nodes[1].CountTextColorPressed.SequenceEqual(new[] { 46/255f, 190/255f, 243/255f, 1f }),
            "Neonsign: variable-only inactive, active and blue-class counter inks still apply");

        preset["keyPositions"]!["play"]![1]!["counter"] = JObject.Parse("""
            {"fillIdleGradient":{"angle":90,"stops":[{"pos":0,"color":"#000"},{"pos":1,"color":"#fff"}]}}
            """);
        var fill = ReviewDmImport(sandbox, "Fill", preset, """
            .counter { color:#f00 !important; --counter-color:#777; -webkit-text-fill-color:#0f0; }
            .blue .counter { background-image:linear-gradient(90deg,red,blue); -webkit-text-fill-color:currentColor; }
            """);
        Check(fill.Ok && fill.Nodes[0].CountTextColor.SequenceEqual(new[] { 0f, 1f, 0f, 1f })
            && fill.Nodes[1].CountTextColor.SequenceEqual(new[] { 1f, 0f, 0f, 1f }) && !fill.Nodes[1].UseCountTextGradient,
            "explicit glyph fill still wins, and currentColor uses the winning ordinary ink");
    }

    private static void ReviewDmSelectorExclusions(StorageAuditWorkspace sandbox)
    {
        var result = ReviewDmImport(sandbox, "Exclusions", JObject.Parse("""
            {"keys":{"play":["A","B","C"]},"keyPositions":{"play":[
                {"x":0,"y":0,"className":"plain"},{"x":60,"y":0},{"x":120,"y":0,"className":"accent"}]}}
            """), """
            [data-state="inactive"]:not(.plain), .accent[data-state="inactive"] { --key-bg:#f00; }
            [data-state="inactive"] { --key-bg:#00f; }
            :where([data-state="active"]) { --key-bg:#0ff; }
            :is(.accent, [data-key-element]:not(.plain))[data-state="active"] { --key-bg:#0f0; }
            """);
        Check(result.Ok && result.Nodes.Take(2).All(n => n.Bg.SequenceEqual(new[] { 0f, 0f, 1f, 1f }))
            && result.Nodes[2].Bg.SequenceEqual(new[] { 1f, 0f, 0f, 1f }),
            "an unsupported exclusion cannot repaint all keys with its specificity; its comma-list neighbor still matches");
        Check(result.Nodes.Take(2).All(n => n.BgPressed.SequenceEqual(new[] { 0f, 1f, 1f, 1f }))
            && result.Nodes[2].BgPressed.SequenceEqual(new[] { 0f, 1f, 0f, 1f }),
            "an exclusion inside :is fails closed on that branch without losing the supported alternative or :where");
        Check(result.Message.Contains(":not(.plain)"), "the import summary identifies the skipped exclusion");

        var descendant = ReviewDmImport(sandbox, "DescendantClasses", JObject.Parse("""
            {"keys":{"play":["A","B"]},"keyPositions":{"play":[
                {"x":0,"y":0,"className":"blue"},{"x":60,"y":0,"className":"special"}]}}
            """), """
            .blue .special[data-state="inactive"] { --key-bg:#f00; }
            [data-key-element] { --key-bg:#00f; }
            """);
        Check(descendant.Ok && descendant.Nodes.All(n => n.Bg.SequenceEqual(new[] { 0f, 0f, 1f, 1f }))
            && descendant.Message.Contains("descendant class selector ignored"),
            "a descendant selector with separate class tokens is dropped instead of styling either class by itself");

        string expandingSelector = "[data-key-element]"
            + string.Concat(Enumerable.Repeat(":is(.a,.b,.c,.d,.e,.f)", 6));
        var boundedExpansion = ReviewDmImport(sandbox, "CssExpansionBudget", JObject.Parse("""
            {"keys":{"play":["A"]},"keyPositions":{"play":[{"x":0,"y":0}]}}
            """), expandingSelector + " { --key-bg:#f00; }");
        Check(boundedExpansion.Ok && !boundedExpansion.Nodes[0].Bg.SequenceEqual(new[] { 1f, 0f, 0f, 1f })
            && boundedExpansion.Message.Contains("selector expansion limit exceeded")
            && boundedExpansion.Message.Length < 4096,
            "the normal importer skips exponential selector expansion with a bounded warning");
    }

    private static void ReviewDmCompanionCssLimit(StorageAuditWorkspace sandbox)
    {
        Type cssType = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.DmNoteCss", true)!;
        int maximumCharacters = (int)cssType.GetField("MaxStylesheetCharacters", Hidden)!.GetRawConstantValue()!;
        string presetPath = Path.Combine(sandbox.CreateCase("OversizedCss"), "Preset.json");
        File.WriteAllText(presetPath, "{}");
        using (var companion = new FileStream(Path.ChangeExtension(presetPath, ".css"), FileMode.CreateNew,
                   FileAccess.Write, FileShare.None))
            companion.SetLength(maximumCharacters + 1L);

        const string embedded = "[data-key-element] { --key-bg:#00f; }";
        object?[] args = { presetPath, embedded, null };
        string selected = (string)cssType.GetMethod("LoadCompanionCss", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, args)!;
        Check(selected == embedded && ((string)args[2]!).StartsWith("oversized companion", StringComparison.Ordinal),
            "an oversized companion stylesheet is bounded during reading and falls back to embedded CSS");

        object oversizedTheme = cssType.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, new object[] { new string(' ', maximumCharacters + 1) })!;
        var oversizedWarnings = (System.Collections.ICollection)oversizedTheme.GetType()
            .GetField("Warnings")!.GetValue(oversizedTheme)!;
        Check(oversizedWarnings.Count == 1 && ((System.Collections.IEnumerable)oversizedWarnings)
            .Cast<string>().Single().Contains("1 Mi-character limit"),
            "inline stylesheets above the input limit are rejected before parsing");

        var rules = new System.Text.StringBuilder();
        for (int i = 0; i < 4097; i++) rules.Append("[data-key-element] { --key-bg:#f00; }");
        object selectorTheme = cssType.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, new object[] { rules.ToString() })!;
        var selectorWarnings = (System.Collections.ICollection)selectorTheme.GetType()
            .GetField("Warnings")!.GetValue(selectorTheme)!;
        Check(selectorWarnings.Count == 1 && ((System.Collections.IEnumerable)selectorWarnings)
            .Cast<string>().Single().Contains("stylesheet selector budget exceeded"),
            "stylesheet-wide selector work stops at its total budget");

        var warningRules = new System.Text.StringBuilder();
        for (int i = 0; i < 200; i++) warningRules.Append("@unsupported { }");
        object warningTheme = cssType.GetMethod("Parse", BindingFlags.Public | BindingFlags.Static)!
            .Invoke(null, new object[] { warningRules.ToString() })!;
        var cappedWarnings = (System.Collections.ICollection)warningTheme.GetType()
            .GetField("Warnings")!.GetValue(warningTheme)!;
        Check(cappedWarnings.Count == 129 && ((System.Collections.IEnumerable)cappedWarnings)
            .Cast<string>().Last().Contains("additional stylesheet warnings suppressed"),
            "stylesheet diagnostics stop growing after the warning cap");
    }

    private static void ReviewDmBackQuote(StorageAuditWorkspace sandbox)
    {
        var result = ReviewDmImport(sandbox, "Keyboard", JObject.Parse("""
            {"keys":{"play":["GRAVE","SECTION",{"match":"all","keys":["A","GRAVE"]},
                {"match":"all","keys":["A","unknown member"]}]},
             "keyPositions":{"play":[{"x":0,"y":0},{"x":60,"y":0},{"x":120,"y":0},{"x":180,"y":0}]}}
            """));
        Check(result.Ok && result.Nodes.Select(n => n.KeyBind).SequenceEqual(
            new[] { "BackQuote", "BackQuote", "A+BackQuote", "" }),
            "GRAVE and SECTION bind BackQuote; an unknown chord member still invalidates the entire binding");
        var key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
        key.CustomNode = result.Nodes[2];
        var sample = Method(typeof(Key), "SampleCustomBinding").CreateDelegate<SampleDmSlot>(key);
        (bool Held, int Presses) Frame(params KeyCode[] held)
        {
            bool active = sample(held.Contains, out int presses, out _);
            return (active, presses);
        }
        Check(Frame() == (false, 0) && Frame(KeyCode.A) == (false, 0)
            && Frame(KeyCode.A, KeyCode.BackQuote) == (true, 1)
            && Frame(KeyCode.BackQuote, KeyCode.A) == (true, 0)
            && Frame(KeyCode.BackQuote) == (false, 0),
            "the imported all:[A,GRAVE] triggers exactly on completion and releases on an incomplete chord");
    }

    private static void ReviewDmFallbackPages(StorageAuditWorkspace sandbox)
    {
        var preset = JObject.Parse("""
            {"selectedKeyType":"removed","keys":{"bad":["F"],"stats":["G"],"later":["C","D"]},
             "keyPositions":{"bad":[null,{"x":1,"y":1,"width":"bad"},{"x":0}],
                 "stats":[],"later":[null,{"position":{"left":19,"top":8,"size":72}}]},
             "statPositions":{"bad":[{"type":"kps","x":0,"y":0,"height":-1}],
                 "stats":[{"type":"kpsAvg","x":0,"y":0},{"x":1,"y":1}]},
             "tabNoteOverrides":{"bad":{"speed":400},"later":{"speed":1000}}}
            """);
        var keys = ReviewDmImport(sandbox, "FallbackKeys", preset);
        Check(keys.Ok && keys.Nodes.Length == 1 && keys.Nodes[0].KeyBind == "D" && keys.Nodes[0].X == 19
            && keys.Nodes[0].Width == 72 && KeyViewer.Settings.Data.RainSpeedRow1 == 300,
            "fallback skips all-invalid geometry and unsupported-stat pages; names and settings follow the usable page");

        preset["statPositions"]!["stats"]![1] = JObject.Parse("""{"position":{"type":"total","left":3,"top":4}}""");
        var stats = ReviewDmImport(sandbox, "FallbackStats", preset);
        Check(stats.Ok && stats.Nodes.Length == 1 && stats.Nodes[0].NodeType == 2 && stats.Nodes[0].X == 3,
            "a valid stat in a page without keys precedes a later key page");

        preset["keyPositions"]!["empty"] = new JArray();
        preset["selectedKeyType"] = "empty";
        Check(!ReviewDmImport(sandbox, "SelectedEmpty", preset).Ok,
            "an explicitly selected empty page does not fall back");
        preset["selectedKeyType"] = "bad";
        Check(!ReviewDmImport(sandbox, "SelectedInvalid", preset).Ok,
            "an explicitly selected page containing only invalid rows does not import an unrelated page");

        var none = ReviewDmImport(sandbox, "NothingImportable", JObject.Parse("""
            {"selectedKeyType":"gone","keyPositions":{"bad":[{"width":-1}]},
             "statPositions":{"also-bad":[{"type":"maxKps","x":2,"y":1}]}}
            """));
        Check(!none.Ok && none.Message == JipperKeyViewer.KeyViewer.Util.I18n.Tr("dmnote_import_empty"),
            "if every fallback page has unusable rows, report an empty import rather than a missing table");
        preset["selectedKeyType"] = "removed";
        preset["keyPositions"]!["bad"] = new JArray(Enumerable.Repeat(0, 4096));
        var oversized = ReviewDmImport(sandbox, "RawRowLimit", preset);
        Check(!oversized.Ok && oversized.Message.Contains("4096"),
            "fallback cannot bypass the 4096 raw-row limit (4096 invalid keys plus a stat)");
        preset["keyPositions"]!["bad"] = new JArray(Enumerable.Repeat(0, 4095));
        Check(ReviewDmImport(sandbox, "AtRawRowLimit", preset).Ok,
            "a page exactly at the raw-row limit can be exhausted and the following stat page selected");
    }
}
