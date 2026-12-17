using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;

internal static partial class Program
{
    private static void FullAuditEditorFixes()
    {
        var previous = KeyViewer.Settings;
        try
        {
            FullAuditGroupDeletion();
            FullAuditCanvasWipe();
            FullAuditNodeIdentity();
            FullAuditArrayCounts();
            FullAuditGlobalCountReset();
        }
        finally { KeyViewer.Settings = previous; }
    }

    private static KeyViewer NewFullAuditEditorViewer(ProfileData profile)
    {
        Type type = typeof(KeyViewer);
        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(type);
        // Initialize the managed fields reached by the actual commands without constructing a Unity component.
        foreach (string name in new[] { "editorSelection", "editorHistory", "groupTotals", "customGroupPresses",
                     "fmDragStart", "editorSelectionAtPress", "fmHitBuffer", "fmAlignLines", "fmResizeOrig",
                     "fmSiblingW", "fmSiblingH", "statKeyBuffer" })
        {
            FieldInfo field = type.GetField(name, Hidden)!;
            field.SetValue(viewer, Activator.CreateInstance(field.FieldType, nonPublic: true));
        }
        var cache = type.GetField("statKeyCache", Hidden)!;
        cache.SetValue(viewer, new List<Key>[] { new(), new(), new() });
        profile.KeyViewerStyle = KeyviewerStyle.Custom;
        KeyViewer.Settings = new KeyViewerSettings { Data = profile };
        return viewer;
    }

    private static void FullAuditGroupDeletion()
    {
        Type type = typeof(KeyViewer);
        int keyCap = (int)type.GetProperty("CustomKeyNodeCap", Hidden)!.GetValue(null)!;
        var nodes = Enumerable.Range(1, 8).Select(id => new FmNode { Id = id, NodeType = 3 }).ToList();
        var spareDecoration = nodes[0];
        for (int i = 0; i < keyCap - 1; i++) nodes.Add(new FmNode { Id = 100 + i });
        var group = new FmLayerGroup { Id = "g1", Name = "Layer" };
        var groupedImage = new FmNode { Id = 1000, NodeType = 3, GroupId = group.Id };
        var groupedKey = new FmNode { Id = 1001, NodeType = 3, GroupId = group.Id, KeyBind = "A", Count = 7 };
        nodes.Add(groupedImage);
        nodes.Add(groupedKey);
        var profile = new ProfileData { CustomNodes = nodes, LayerGroups = new List<FmLayerGroup> { group } };
        KeyViewer viewer = NewFullAuditEditorViewer(profile);
        var delete = Method(type, "EditorDeleteGroup").CreateDelegate<Func<int, bool>>(viewer);
        var activeGroup = type.GetField("fmActiveGroupId", Hidden)!;
        activeGroup.SetValue(viewer, group.Id);
        object history = type.GetField("editorHistory", Hidden)!.GetValue(viewer)!;
        var historyBytes = history.GetType().GetField("snapshotBytes", Hidden)!;
        Method(type, "SeedEditorHistoryBaseline").Invoke(viewer, null);
        long before = (long)historyBytes.GetValue(history)!;

        void CheckRefusal(string reason)
        {
            var original = profile.CustomNodes.Select(node => (node.Id, node.GroupId, node.Count)).ToArray();
            Check(!delete(0) && profile.LayerGroups.Single() == group
                && Equals(activeGroup.GetValue(viewer), group.Id)
                && profile.CustomNodes.Select(node => (node.Id, node.GroupId, node.Count)).SequenceEqual(original)
                && (long)historyBytes.GetValue(history)! == before, reason);
        }

        CheckRefusal("group deletion refuses nine ungrouped decorations and leaves the document and history intact");
        profile.CustomNodes.Remove(spareDecoration);
        var spareKey = new FmNode { Id = 1002 };
        profile.CustomNodes.Add(spareKey);
        CheckRefusal("group deletion counts a bound image toward the key cap and leaves the document intact");
        profile.CustomNodes.Remove(spareKey);

        int expectedNodes = profile.CustomNodes.Count;
        Check(delete(0) && profile.LayerGroups.Count == 0 && Equals(activeGroup.GetValue(viewer), "")
            && string.IsNullOrEmpty(groupedImage.GroupId) && string.IsNullOrEmpty(groupedKey.GroupId),
            "group deletion ungroups every member at the exact decoration and key limits");
        Method(type, "EnsureCustomNodes").Invoke(null, null);
        Check(profile.CustomNodes.Count == expectedNodes && groupedKey.Count == 7 && profile.TotalCount == 7,
            "a profile normalized after a successful group deletion retains all nodes and counts");
        Check(EditorReviewInstructions(Method(type, "DrawEditorGroupManager"))
            .Any(inst => inst.member is MethodBase method && method.Name == "EditorDeleteGroup"),
            "the group manager invokes the capacity-checked deletion command");
    }

    private static void FullAuditCanvasWipe()
    {
        Type type = typeof(KeyViewer);
        var profile = new ProfileData
        {
            CustomNodes = new List<FmNode>
            {
                new() { Id = 1, GroupId = "g1", Count = 36 },
                new() { Id = 2, GroupId = "g1" },
            },
            LayerGroups = new List<FmLayerGroup> { new() { Id = "g1", Name = "Layer" } },
        };
        KeyViewer viewer = NewFullAuditEditorViewer(profile);
        Method(type, "EnsureCustomNodes").Invoke(null, null);
        var wipe = Method(type, "EditorWipeCanvas").CreateDelegate<Action>(viewer);
        var undo = Method(type, "EditorUndo").CreateDelegate<Action>(viewer);
        var redo = Method(type, "EditorRedo").CreateDelegate<Action>(viewer);
        var snapshot = Method(type, "SnapshotEditorDocument").CreateDelegate<Func<string>>(viewer);
        var press = Method(type, "RecordCustomPressCount").CreateDelegate<Func<FmNode, ProfileData, bool>>(viewer);
        object history = type.GetField("editorHistory", Hidden)!.GetValue(viewer)!;
        Type historyType = history.GetType();
        var historyBytes = historyType.GetField("snapshotBytes", Hidden)!;
        var canUndo = historyType.GetProperty("CanUndo", Hidden)!;
        Method(type, "SeedEditorHistoryBaseline").Invoke(viewer, null);
        Method(type, "RecalculateCustomTotalCount").Invoke(viewer, null);
        press(profile.CustomNodes[0], profile);

        long baselineBytes = (long)historyBytes.GetValue(history)!;
        wipe();
        Check(profile.CustomNodes.Count == 0 && profile.LayerGroups.Count == 0 && profile.TotalCount == 0,
            "clear canvas removes both nodes and groups and zeroes total");
        long emptySnapshotBytes = snapshot().Length * 2L;
        long wipeBytes = (long)historyBytes.GetValue(history)!;
        undo();
        Check(profile.CustomNodes.Select(node => node.Count).SequenceEqual(new[] { 37, 0 })
            && profile.LayerGroups.Single().Id == "g1" && profile.TotalCount == 37,
            "undo clear restores the layout and counts from the moment it was cleared");

        for (int cycle = 1; cycle <= 2; cycle++)
        {
            foreach (FmNode node in profile.CustomNodes) press(node, profile);
            redo();
            Check(profile.CustomNodes.Count == 0 && profile.TotalCount == 0, "redo clears the canvas again, cycle " + cycle);
            undo();
            Check(profile.CustomNodes.Select(node => node.Count).SequenceEqual(new[] { 37 + cycle, cycle })
                && profile.TotalCount == 37 + cycle * 2,
                "undo restores every press since the previous undo, including an initially zero counter, cycle " + cycle);
        }

        const long countBytes = 64L + 32L * 2;
        Check(wipeBytes == baselineBytes + emptySnapshotBytes + countBytes
            && (long)historyBytes.GetValue(history)! == wipeBytes,
            "clear canvas bills the original count IDs to the timeline once across repeated redo");

        // The old entry plus both JSON snapshots exactly fit without the deletion counts.
        Method(historyType, "Clear").Invoke(history, null);
        var push = Method(historyType, "Push").CreateDelegate<Action<string>>(history);
        string baseline = snapshot();
        long limit = (long)historyType.GetField("MaxTimelineBytes", Hidden)!.GetRawConstantValue()!;
        push(new string('x', checked((int)((limit - emptySnapshotBytes) / 2 - baseline.Length))));
        push(baseline);
        wipe();
        undo();
        Check(!(bool)canUndo.GetValue(history)! && profile.TotalCount == 41
            && (long)historyBytes.GetValue(history)! <= limit,
            "the wipe count record evicts the oldest entry at the byte limit and retains undo of the wipe");
    }

    private static void FullAuditNodeIdentity()
    {
        Type type = typeof(KeyViewer);
        var profile = new ProfileData
        {
            CustomNodeNextId = 1,
            CustomNodes = new List<FmNode>
            {
                new() { Id = 2, Count = 10 },
                new() { Id = 1, Count = 20 },
                new() { Id = 1, Count = 30 },
            },
        };
        KeyViewer viewer = NewFullAuditEditorViewer(profile);
        Method(type, "EnsureCustomNodes").Invoke(null, null);
        Check(profile.CustomNodes.Select(node => node.Id).Distinct().Count() == profile.CustomNodes.Count,
            "normalization reserves existing ids before assigning replacements");

        Method(type, "SeedEditorHistoryBaseline").Invoke(viewer, null);
        profile.CustomNodes[0].X += 10f;
        Method(type, "PushEditorHistory").Invoke(viewer, new object[] { false });
        Method(type, "EditorUndo").Invoke(viewer, null);
        Check(profile.CustomNodes.Select(node => node.Id).Distinct().Count() == profile.CustomNodes.Count
            && profile.CustomNodes.Select(node => node.Count).SequenceEqual(new[] { 10, 20, 30 }),
            "undo preserves each live counter when the source document has duplicate ids and a stale next-id cursor");
    }

    private static void FullAuditArrayCounts()
    {
        Type type = typeof(KeyViewer);
        var node = new FmNode { Id = 1, Count = 37 };
        var profile = new ProfileData { CustomNodeNextId = 2, CustomNodes = new List<FmNode> { node } };
        KeyViewer viewer = NewFullAuditEditorViewer(profile);
        Method(type, "EditorSelectAll").Invoke(viewer, null);
        Method(type, "EditorArraySelection").Invoke(viewer, new object[] { true, 2, 20f });
        Check(profile.CustomNodes.Select(copy => copy.Count).SequenceEqual(new[] { 37, 0, 0 })
            && profile.TotalCount == 37, "array copies start at zero and leave the original gameplay count and Total intact");
    }

    private static void FullAuditGlobalCountReset()
    {
        Type type = typeof(KeyViewer);
        var a = new FmNode { Id = 1, GroupId = "g1", Count = 37 };
        var b = new FmNode { Id = 2, GroupId = "g2", Count = 54 };
        var profile = new ProfileData { CustomNodes = new List<FmNode> { a, b } };
        KeyViewer viewer = NewFullAuditEditorViewer(profile);
        var total = Method(type, "CustomGroupTotal").CreateDelegate<Func<string, long>>(viewer);
        Method(type, "RecalculateCustomTotalCount").Invoke(viewer, null);
        Check(total("g1") == 37 && total("g2") == 54, "test starts with populated group totals");
        try { Method(type, "ExecuteCountReset").Invoke(viewer, null); }
        catch (TargetInvocationException e) when (
            e.InnerException?.StackTrace?.Contains("UnityEngine.Time.get_unscaledTime", StringComparison.Ordinal) == true)
        {
            // Only the final debounced save needs Unity Time. The reset already reached its display path.
        }
        Check(a.Count == 0 && b.Count == 0 && total("") == 0 && total("g1") == 0 && total("g2") == 0,
            "global reset clears live counts and the totals read by every group panel");
        var press = Method(type, "RecordCustomPressCount").CreateDelegate<Func<FmNode, ProfileData, bool>>(viewer);
        press(a, profile);
        Check(a.Count == 1 && total("") == 1 && total("g1") == 1 && total("g2") == 0,
            "the first new press increments only its group and the global total from zero");
    }
}
