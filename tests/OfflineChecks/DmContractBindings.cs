using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal static partial class Program
{
    private delegate bool SampleDmSlot(Func<KeyCode, bool> held, out int presses, out bool newBinding);

    private static void DmContractBindings()
    {
        using var sandbox = new StorageAuditWorkspace();
        string work = sandbox.CreateCase("dmnote-bindings");
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        var viewer = MasterViewer("Old", 6, "Old");
        var type = typeof(KeyViewer);
        string source = Path.Combine(work, "Slots.json");
        var preset = JObject.Parse("""
            {
              "selectedKeyType":"missing",
              "keys":{"missing":["X"],"play":[{"keys":["A","B"],"match":"all"},
                {"keys":["C","D"],"match":"any"},"NUMPAD RETURN","1"]},
              "keyPositions":{"empty":[],"play":[
                {"x":0,"y":0,"count":16777217,"counter":{"enabled":false,"animation":{"enabled":true}}},
                {"x":60,"y":0,"count":16777216,"counter":{"enabled":true},"perKeyKps":true,"displayText":"Choice"},
                {"position":{"x":120,"y":0,"count":2147483647,"counter":{"enabled":false}},"countInTotal":false},
                {"x":180,"y":0,"count":0}]},
              "statPositions":{"empty":[],"play":[{"x":0,"y":60,"statType":"kps"},
                {"x":60,"y":60,"statType":"total","displayText":"Page total","counter":{"enabled":false}},
                {"x":120,"y":60,"type":"total"}, {"x":180,"y":60}]}
            }
            """);
        (bool ok, string message) Import()
        {
            File.WriteAllText(source, preset.ToString());
            object?[] args = { source, null };
            bool ok = (bool)Method(type, "ImportDmNotePresetFile").Invoke(viewer, args)!;
            return (ok, (string)args[1]!);
        }

        var result = Import();
        Check(result.ok, "missing selection skips an empty first tab and imports the populated tab: " + result.message);
        string path = Path.Combine(profiles, "Slots.json");
        var stored = (JArray)JObject.Parse(File.ReadAllText(path))["CustomNodes"]!;
        Check(stored.Count == 7 && stored.Take(4).Select(n => (string?)n["KeyBind"])
            .SequenceEqual(new[] { "A+B", "C|D", "KeypadEnter", "Alpha1" }),
            "all/any slots and ordinary bindings come from the chosen page and survive publication");
        Check(stored.Take(4).Select(n => (int)n["Count"]!).SequenceEqual(new[] { 16777217, 16777216, int.MaxValue, 0 }),
            "adjacent integers past float precision, Int32.MaxValue and zero survive actual import to disk");
        Check(stored.Cast<JObject>().All(n => n["parsedBinding"] == null && n["Binding"] == null),
            "only the binding string is persisted; parsed keys and input state are transient");
        var profile = KeyViewer.Settings.Data;
        FmNode all = profile.CustomNodes[0], any = profile.CustomNodes[1];
        Check(all.CustomText == "A+B" && any.CustomText == "Choice" && profile.CustomNodes[3].CustomText == "1",
            "compound defaults are readable; an explicit displayText and a legacy scalar label win");
        Check(all.HideCount && !all.CounterAnimEnabled && all.CountInTotal && !any.HideCount
            && profile.CustomNodes[2].HideCount && !profile.CustomNodes[3].HideCount,
            "counter.enabled hides the value (including nested settings), not the key or its statistics");
        Check(profile.CustomNodes.Skip(4).Select(n => (n.NodeType, n.KeyBind, n.CustomText, n.HideCount))
            .SequenceEqual(new[] { (1, "", "KPS", false), (2, "", "Page total", true), (2, "", "Total", false) })
            && result.message.Contains("statType"),
            "equally long key/stat arrays remain independent; typed, custom and legacy panels keep their labels");

        // Drive the same sampling method as Update; only the physical/replay readings are supplied here.
        Key MakeKey(FmNode node)
        {
            var key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
            key.CustomNode = node;
            typeof(Key).GetField(nameof(Key.KpsLog))!.SetValue(key, new Queue<long>());
            return key;
        }
        Key chord = MakeKey(all), choice = MakeKey(any);
        var times = new Queue<long>();
        type.GetField("PressTimes", Hidden)!.SetValue(viewer, times);
        type.GetField("groupTotals", Hidden)!.SetValue(viewer, new Dictionary<string, long>());
        type.GetField("customKpsGroups", Hidden)!.SetValue(viewer, new HashSet<string> { all.GroupId, any.GroupId });
        Method(type, "RecalculateCustomTotalCount").Invoke(viewer, null);
        int startTotal = profile.TotalCount;
        var record = Method(type, "RecordCustomInputPress").CreateDelegate<Action<Key, FmNode, long, ProfileData>>(viewer);
        var sampleMethod = Method(typeof(Key), "SampleCustomBinding");
        (bool active, int presses, bool changed) Frame(Key key, params KeyCode[] held)
        {
            var sample = sampleMethod.CreateDelegate<SampleDmSlot>(key);
            bool active = sample(held.Contains, out int presses, out bool changed);
            for (int i = 0; i < presses; i++) record(key, key.CustomNode, 1000, profile);
            return (active, presses, changed);
        }

        Check(Frame(chord, KeyCode.B, KeyCode.A) == (true, 0, true)
            && Frame(chord, KeyCode.B) == (false, 0, false)
            && Frame(chord, KeyCode.B, KeyCode.A) == (true, 1, false)
            && Frame(chord, KeyCode.A, KeyCode.B) == (true, 0, false)
            && Frame(chord, KeyCode.A) == (false, 0, false)
            && Frame(chord, KeyCode.A, KeyCode.B) == (true, 1, false),
            "all seeds without counting and only counts transitions into a complete chord, in either order");
        Check(Frame(choice) == (false, 0, true)
            && Frame(choice, KeyCode.C) == (true, 1, false)
            && Frame(choice, KeyCode.C, KeyCode.D) == (true, 1, false)
            && Frame(choice, KeyCode.D) == (true, 0, false)
            && Frame(choice, KeyCode.D) == (true, 0, false)
            && Frame(choice) == (false, 0, false)
            && Frame(choice, KeyCode.C, KeyCode.D) == (true, 2, false),
            "any counts new members during a hold, including two fresh keys in one sample, and releases only when empty");
        Check(profile.TotalCount == startTotal + 6 && all.Count == 16777219 && any.Count == 16777220
            && times.Count == 6 && choice.KpsLog.Count == 4,
            "compound presses reach the real node, Total, KPS and per-key queues, including a hidden counter");
        Check(AuditCalls(type, "ProcessCustomKeysInUpdate", "SampleCustomBinding")
            && AuditCalls(type, "ProcessCustomKeysInUpdate", "RecordCustomInputPress")
            && AuditCalls(type, "ProcessCustomKeysInUpdate", "ApplyCustomKeyEdge")
            && EditorReviewInstructions(Method(type, "ProcessCustomKeysInUpdate")).Any(i =>
                i.member is MethodInfo m && m.DeclaringType?.Name == "KeySource" && m.Name == "GetKey"),
            "the compiled Unity Update path samples physical/replay input and connects counts separately from visual/rain edges");

        var bind = Method(type, "TrySetEditorKeyBinding").CreateDelegate<Func<FmNode, KeyCode, bool>>(viewer);
        var append = Method(type, "TryAppendEditorKeyBinding").CreateDelegate<Func<FmNode, KeyCode, bool, bool>>();
        Check(bind(any, KeyCode.Return) && any.KeyBind == "Return"
            && Frame(choice, KeyCode.C, KeyCode.D) == (false, 0, true)
            && Frame(choice, KeyCode.Return) == (true, 1, false),
            "ordinary capture replaces an any binding; former members stop triggering and main Enter works");
        Check(append(any, KeyCode.KeypadEnter, false) && any.KeyBind == "Return+KeypadEnter"
            && Frame(choice, KeyCode.Return) == (false, 0, true)
            && Frame(choice, KeyCode.Return, KeyCode.KeypadEnter) == (true, 1, false),
            "editing a chord preserves distinct main and keypad Enter bindings");
        Check(append(any, KeyCode.Return, true) && any.KeyBind == "Return|KeypadEnter"
            && Frame(choice, KeyCode.KeypadEnter) == (true, 0, true)
            && !append(any, KeyCode.Return, true),
            "an existing member switches match mode without duplication or a phantom press");
        var clone = any.Clone();
        Check(clone.KeyBind == any.KeyBind && Frame(MakeKey(clone), KeyCode.Return) == (true, 0, true),
            "cloned nodes retain the binding but do not inherit held state");
        Check(bind(all, KeyCode.None) && all.KeyBind == ""
            && Frame(chord, KeyCode.A, KeyCode.B) == (false, 0, true),
            "Clear removes every member of an all binding");
        Method(type, "SaveCurrentProfile").Invoke(viewer, null);
        object?[] loadArgs = { "Slots", null };
        Check((bool)Method(type, "LoadProfile").Invoke(viewer, loadArgs)!
            && KeyViewer.Settings.Data.CustomNodes[0].KeyBind == ""
            && KeyViewer.Settings.Data.CustomNodes[1].KeyBind == "Return|KeypadEnter"
            && KeyViewer.Settings.Data.CustomNodes[1].Count == 16777222,
            "edited, cleared and counted bindings survive a profile save and reload");
        Check(AuditCalls(type, "DrawEditorKeyBindCapture", "TrySetEditorKeyBinding")
            && AuditCalls(type, "DrawEditorKeyBindCapture", "TryAppendEditorKeyBinding"),
            "the editor capture row uses both tested replacement and combination edits");

        preset["selectedKeyType"] = "empty";
        string before = File.ReadAllText(path);
        Check(!Import().ok && KeyViewer.Settings.CurrentProfile == "Slots" && File.ReadAllText(path) == before,
            "an explicitly selected empty tab is not silently replaced or published");

        preset = JObject.Parse("""
            {"selectedKeyType":"gone","keyPositions":{"first":[],"later":[{"x":0,"y":0}]},
             "statPositions":{"first":[{"type":"total","x":0,"y":0}]},"keys":{"first":["A"],"later":["B"]}}
            """);
        Check(Import().ok && KeyViewer.Settings.Data.CustomNodes.Single().CustomText == "Total",
            "a fallback page populated only by stat positions precedes a later key page");

        preset = JObject.Parse("""
            {"keys":{"broken":[{"match":"all","keys":["A","unmappable member"]},"A",
                {"match":"any","keys":["B","B"]}]},
             "keyPositions":{"broken":[{"x":0,"y":0},{"x":60,"y":0,"count":2147483648},{"x":120,"y":0,"count":-5}]}}
            """);
        result = Import();
        var mixed = KeyViewer.Settings.Data.CustomNodes;
        Check(result.ok && mixed[0].KeyBind == "" && mixed[0].CustomText == "" && mixed[2].KeyBind == ""
            && mixed[1].KeyBind == "A" && result.message.Contains("broken") && result.message.Contains("1, 3")
            && Frame(MakeKey(mixed[0]), KeyCode.A) == (false, 0, true),
            "unrepresentable chords stay wholly unbound and identify their slots without dropping valid neighbors");
        Check(mixed[1].Count == int.MaxValue && mixed[2].Count == 0,
            "out-of-range imported counts saturate at the supported bounds");

        var editable = new FmNode { Id = 1, KeyBind = "A+B", CustomText = "Custom", Count = 5 };
        var doc = new ProfileData { CustomNodes = new List<FmNode> { editable } };
        var editor = NewFullAuditEditorViewer(doc);
        Method(type, "SeedEditorHistoryBaseline").Invoke(editor, null);
        Check(append(editable, KeyCode.B, true) && editable.CustomText == "Custom",
            "switching match mode preserves an explicit face label");
        Method(type, "PushEditorHistory").Invoke(editor, new object[] { false });
        editable.Count++;
        Method(type, "EditorUndo").Invoke(editor, null);
        Check(doc.CustomNodes.Single().KeyBind == "A+B" && doc.CustomNodes[0].Count == 6,
            "undo restores the all binding without rewinding gameplay counts");
        Method(type, "EditorRedo").Invoke(editor, null);
        Check(doc.CustomNodes.Single().KeyBind == "A|B" && doc.CustomNodes[0].Count == 6,
            "redo restores the any binding without rewinding gameplay counts");
        var eight = new FmNode { KeyBind = "A+B+C+D+E+F+G" };
        Check(append(eight, KeyCode.H, false) && !append(eight, KeyCode.I, false)
            && eight.KeyBind == "A+B+C+D+E+F+G+H",
            "editor accepts the eighth member and preserves the binding when a ninth is refused");
    }
}
