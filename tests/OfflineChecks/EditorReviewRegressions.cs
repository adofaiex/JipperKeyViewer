using System.Reflection;
using System.Reflection.Emit;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using UnityEngine;
using JipperKeyViewer.KeyViewer.Settings;

internal static partial class Program
{
    private static void EditorReviewRegressions()
    {
        EditorDeletedCountRegressions();
        EditorRainNotificationRegressions();
        EditorKeyCaptureRegressions();
    }

    private static void EditorKeyCaptureRegressions()
    {
        Type viewer = typeof(KeyViewer);
        MethodInfo bindableMethod = Method(viewer, "IsEditorBindableKey");
        var isBindable = bindableMethod.CreateDelegate<Func<KeyCode, bool>>();

        Check(isBindable(KeyCode.Return), "FreeMake capture accepts the main Enter key");
        Check(isBindable(KeyCode.KeypadEnter), "FreeMake capture accepts keypad Enter");
        Check(!isBindable(KeyCode.None), "FreeMake capture rejects KeyCode.None");
        Check(!isBindable(KeyCode.Escape), "FreeMake capture reserves Escape for cancellation");
        Check(Enumerable.Range((int)KeyCode.Mouse0, 7).All(code => !isBindable((KeyCode)code)),
            "FreeMake capture rejects all seven mouse buttons");
        Check(isBindable(KeyCode.A), "FreeMake capture still accepts ordinary keys");

        var parseBinding = Method(viewer, "CustomNodeKeyCode").CreateDelegate<Func<FmNode, KeyCode>>();
        Check(parseBinding(new FmNode { KeyBind = KeyCode.Return.ToString() }) == KeyCode.Return,
            "the runtime resolves the main Enter binding written by capture");
        Check(parseBinding(new FmNode { KeyBind = KeyCode.KeypadEnter.ToString() }) == KeyCode.KeypadEnter,
            "the runtime keeps keypad Enter distinct from the main Enter binding");

        // IMGUI events require Unity. Inspect the compiled capture rows to ensure both use the
        // behavior-tested filter; this verifies wiring, not an in-game click/key interaction.
        var mainCapture = EditorReviewInstructions(Method(viewer, "DrawEditorKeyBindCapture"));
        var ghostCapture = EditorReviewInstructions(Method(viewer, "DrawEditorGhostBindCapture"));
        Check(mainCapture.Any(i => i.member is MethodBase m && m.Name == "IsEditorBindableKey")
            && ghostCapture.Any(i => i.member is MethodBase m && m.Name == "IsEditorBindableKey"),
            "main and ghost FreeMake capture both use the tested key filter");
        Check(mainCapture.Any(i => i.member is MethodBase m && m.Name == "EditorSettingsHotkey"),
            "main FreeMake capture still excludes the loader settings hotkey");
    }

    private static void EditorDeletedCountRegressions()
    {
        Type historyType = typeof(KeyViewer).Assembly.GetType(
            "JipperKeyViewer.KeyViewer.Editor.EditorHistory", throwOnError: true)!;
        Type countType = historyType.GetNestedType("CountEdit", BindingFlags.NonPublic)!;
        object history = Activator.CreateInstance(historyType, nonPublic: true)!;
        var push = Method(historyType, "Push").CreateDelegate<Action<string>>(history);
        var undo = Method(historyType, "Undo").CreateDelegate<Func<string, string?>>(history);
        var redo = Method(historyType, "RedoWithCounts")
            .CreateDelegate<Func<string, List<FmNode>, string?>>(history);
        var clear = Method(historyType, "Clear").CreateDelegate<Action>(history);
        PropertyInfo toUndo = historyType.GetProperty("CountsToUndo", Hidden)!;
        PropertyInfo toRedo = historyType.GetProperty("CountsToRedo", Hidden)!;
        MethodInfo apply = Method(countType, "Apply");
        var sourceCounts = new Dictionary<int, int> { [1] = 37, [2] = 0 };
        object deletion = Method(countType, "ForDeletedNodes").Invoke(null, new object[] { sourceCounts })!;
        var survivor = new FmNode { Id = 3, NodeType = 0, Count = 80 };
        var nodes = new List<FmNode> { survivor };
        push("before delete");
        Method(historyType, "PushCountEdit").Invoke(history, new[] { "after delete", deletion });
        survivor.Count = 89;

        Check(ReferenceEquals(toUndo.GetValue(history), deletion) && undo("after delete") == "before delete",
            "delete undo reaches the original layout in one step");
        // Snapshot restoration creates the missing nodes with stripped counters. The deletion
        // transition restores only those counters, not the survivor's gameplay increments.
        nodes.Insert(0, new FmNode { Id = 1, NodeType = 0 });
        nodes.Insert(1, new FmNode { Id = 2, NodeType = 0 });
        apply.Invoke(deletion, new object[] { nodes, true });
        Check(nodes[0].Count == 37 && nodes[1].Count == 0 && survivor.Count == 89,
            "undo delete restores counted and zero-count nodes without rolling back survivors");

        nodes[0].Count += 5;
        nodes[1].Count += 4;
        survivor.Count += 11;
        Check(ReferenceEquals(toRedo.GetValue(history), deletion) &&
            redo("before delete", nodes) == "after delete", "redo delete captures counts through its production entry");
        nodes.RemoveRange(0, 2);
        apply.Invoke(deletion, new object[] { nodes, false });
        survivor.Count += 3;
        undo("after delete");
        nodes.Insert(0, new FmNode { Id = 1, NodeType = 0 });
        nodes.Insert(1, new FmNode { Id = 2, NodeType = 0 });
        apply.Invoke(deletion, new object[] { nodes, true });
        Check(nodes[0].Count == 42 && nodes[1].Count == 4 && survivor.Count == 103,
            "second delete undo retains gameplay gained after the first undo, including initially zero counts");

        for (int cycle = 0; cycle < 4; cycle++)
        {
            nodes[0].Count++;
            nodes[1].Count += 2;
            survivor.Count += 3;
            redo("before delete", nodes);
            nodes.RemoveRange(0, 2);
            undo("after delete");
            nodes.Insert(0, new FmNode { Id = 1, NodeType = 0 });
            nodes.Insert(1, new FmNode { Id = 2, NodeType = 0 });
            apply.Invoke(deletion, new object[] { nodes, true });
        }
        Check(nodes[0].Count == 46 && nodes[1].Count == 12 && survivor.Count == 115,
            "repeated delete redo and undo never lose newly accumulated counts");

        Type viewerType = typeof(KeyViewer);
        var savedSettings = KeyViewer.Settings;
        try
        {
            var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(viewerType);
            viewerType.GetField("groupTotals", Hidden)!.SetValue(viewer,
                new Dictionary<string, long>(StringComparer.Ordinal));
            var profile = new ProfileData { CustomNodes = nodes };
            KeyViewer.Settings = new KeyViewerSettings { Data = profile };
            Method(viewerType, "RecalculateCustomTotalCount").Invoke(viewer, null);
            Check(profile.TotalCount == 173, "undo delete total derives from restored and unaffected live counts");
            nodes.RemoveRange(0, 2);
            Method(viewerType, "RecalculateCustomTotalCount").Invoke(viewer, null);
            Check(profile.TotalCount == 115, "redo delete total excludes removed nodes without resetting survivors");
        }
        finally { KeyViewer.Settings = savedSettings; }

        Check((long)countType.GetProperty("Bytes", Hidden)!.GetValue(deletion)! == 128L && sourceCounts.Count == 2,
            "delete count memory stays bounded to the entry's original ids and its byte budget");
        clear();
        Check(toUndo.GetValue(history) == null && toRedo.GetValue(history) == null &&
            (long)historyType.GetField("snapshotBytes", Hidden)!.GetValue(history)! == 0,
            "clearing history releases delete-count accounting");

        // Explicit count edits retain their fixed before/after semantics in both directions.
        object edit = Activator.CreateInstance(countType, Hidden, binder: null,
            args: new object[] { new Dictionary<int, int> { [3] = 20 }, 25 }, culture: null)!;
        Method(countType, "CaptureRemoving").Invoke(edit, new object[] { nodes, false });
        Method(countType, "CaptureRemoving").Invoke(edit, new object[] { nodes, true });
        apply.Invoke(edit, new object[] { nodes, true });
        Check(survivor.Count == 20, "delete-count preservation does not change manual count undo semantics");
        apply.Invoke(edit, new object[] { nodes, false });
        Check(survivor.Count == 25, "manual count redo still reapplies its explicit target");

        var editorRedo = EditorReviewInstructions(Method(viewerType, "EditorRedo"));
        Check(editorRedo.Any(i => i.member is MethodBase m && m.Name == "RedoWithCounts"),
            "the editor redo command uses the count-preserving production entry");
        var editorDelete = EditorReviewInstructions(Method(viewerType, "EditorDeleteSelection"));
        Check(editorDelete.Any(i => i.member is MethodBase m && m.Name == "ForDeletedNodes"),
            "the delete command creates a deletion transition instead of a fixed count edit");
    }

    private static void EditorRainNotificationRegressions()
    {
        // IMGUI and Unity Time cannot run in this host. Inspect compiled callbacks, not source
        // text, to pin down the write -> notification wiring; this is not a visual/UI test.
        Type viewer = typeof(KeyViewer);
        var generated = new[] { viewer }.Concat(viewer.GetNestedTypes(Hidden))
            .SelectMany(t => t.GetMethods(Hidden | BindingFlags.Public | BindingFlags.DeclaredOnly))
            .Where(m => m.Name.StartsWith("<DrawEditorProperties>", StringComparison.Ordinal))
            .Select(m => (method: m, instructions: EditorReviewInstructions(m))).ToList();
        string[] fields =
        {
            "UseRainSpriteList", "UseRainSpriteTransform",
            "RainSpriteScale", "RainSpriteOffsetX", "RainSpriteOffsetY", "RainSpriteRotation",
            "RainSpriteScalePressed", "RainSpriteOffsetXPressed", "RainSpriteOffsetYPressed", "RainSpriteRotationPressed",
            "RainSpriteDurPress", "RainSpriteDurRelease",
            "RainWidthDurPress", "RainWidthDurRelease", "RainHeightDurPress", "RainHeightDurRelease",
            "RainSpeedDurPress", "RainSpeedDurRelease", "RainColorDurPress", "RainColorDurRelease",
        };
        foreach (string field in fields)
        {
            var writes = generated.Where(m => m.instructions.Any(i => i.opcode == OpCodes.Stfld &&
                i.member is FieldInfo f && f.DeclaringType == typeof(FmNode) && f.Name == field)).ToList();
            Check(writes.Count == 1 && writes[0].instructions.Count(i => i.member is MethodBase m &&
                    m.DeclaringType == viewer && m.Name == "EditorRainPropertyChanged") == 1,
                "rain field callback notifies history and save exactly once: " + field);
        }
        var notifier = EditorReviewInstructions(Method(viewer, "EditorRainPropertyChanged"));
        foreach (string call in new[] { "ClearActiveDrops", "PushEditorHistoryNudge", "SaveSettingsFromGui" })
            Check(notifier.Any(i => i.member is MethodBase m && m.Name == call),
                "rain notification reaches " + call);
        Check(!notifier.Any(i => i.member is MethodBase m &&
                (m.Name == "ResetKeyViewer" || m.Name == "RequestEditorRebuild" || m.Name == "EditorPropertyChanged")) &&
            notifier.Any(i => i.opcode == OpCodes.Stfld && i.member is FieldInfo f && f.Name == "editorInPlaceRefresh"),
            "rain notification suppresses the toggle's generic rebuild and does not rebuild key objects");
    }

    private static List<(OpCode opcode, MemberInfo? member)> EditorReviewInstructions(MethodInfo method)
    {
        var table = typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.FieldType == typeof(OpCode)).Select(f => (OpCode)f.GetValue(null)!)
            .ToDictionary(op => unchecked((ushort)op.Value));
        byte[] il = method.GetMethodBody()?.GetILAsByteArray() ?? Array.Empty<byte>();
        var result = new List<(OpCode, MemberInfo?)>();
        for (int offset = 0; offset < il.Length;)
        {
            ushort key = il[offset++];
            if (key == 0xfe) key = (ushort)(0xfe00 | il[offset++]);
            OpCode op = table[key];
            MemberInfo? member = null;
            int size;
            switch (op.OperandType)
            {
                case OperandType.InlineNone: size = 0; break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar: size = 1; break;
                case OperandType.InlineVar: size = 2; break;
                case OperandType.InlineI8:
                case OperandType.InlineR: size = 8; break;
                case OperandType.InlineSwitch: size = 4 + 4 * BitConverter.ToInt32(il, offset); break;
                default: size = 4; break;
            }
            if (op.OperandType == OperandType.InlineField || op.OperandType == OperandType.InlineMethod)
                member = method.Module.ResolveMember(BitConverter.ToInt32(il, offset),
                    method.DeclaringType?.GetGenericArguments(), method.GetGenericArguments());
            result.Add((op, member));
            offset += size;
        }
        return result;
    }
}
