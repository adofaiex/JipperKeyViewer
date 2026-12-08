using System.Reflection;
using System.Reflection.Emit;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json;
using UnityEngine;

internal static partial class Program
{
    private static void StatTextPositionRegressions()
    {
        Type type = typeof(KeyViewer);
        var resolve = Method(type, "ResolveFixedStatTextOffset")
            .CreateDelegate<Func<ProfileData, bool, bool, Vector2>>();
        var sanitize = Method(type, "SanitizeStatTextOffset").CreateDelegate<Func<float, float>>();
        var separate = Method(type, "StatUsesSeparatedSingleLine")
            .CreateDelegate<Func<bool, bool, bool, bool>>();
        var baseX = Method(type, "SeparatedStatTextBaseX").CreateDelegate<Func<float, bool, float>>();
        var data = new ProfileData
        {
            IndependentStatTextPositions = true,
            KpsLabelOffset = new Vector2(11, 12), KpsValueOffset = new Vector2(21, 22),
            TotalLabelOffset = new Vector2(31, 32), TotalValueOffset = new Vector2(41, 42)
        };
        Check(resolve(data, true, false) == new Vector2(11, 12), "KPS title has its own X/Y");
        Check(resolve(data, true, true) == new Vector2(21, 22), "KPS value has its own X/Y");
        Check(resolve(data, false, false) == new Vector2(31, 32), "Total title has its own X/Y");
        Check(resolve(data, false, true) == new Vector2(41, 42), "Total value has its own X/Y");
        data.IndependentStatTextPositions = false;
        Check(resolve(data, true, false) == Vector2.zero && resolve(data, false, true) == Vector2.zero,
            "turning independent positions off ignores retained offsets without deleting them");
        data.IndependentStatTextPositions = true;
        Check(resolve(data, true, false) == new Vector2(11, 12), "reenabling restores retained offsets");
        Check(sanitize(float.NaN) == 0 && sanitize(float.PositiveInfinity) == 0
            && sanitize(float.NegativeInfinity) == 0, "malformed stat offsets cannot enter transforms");
        Check(sanitize(-200) == -200 && sanitize(200) == 200 && sanitize(201) == 200,
            "stat offset sanitizer preserves both UI endpoints");
        for (int bits = 0; bits < 8; bits++)
            Check(separate((bits & 1) != 0, (bits & 2) != 0, (bits & 4) != 0) == (bits == 5),
                "only opted-in centered single-line mode creates separate title/value texts");
        Check(baseX(160, false) == -40 && baseX(160, true) == 40,
            "split single-line title/value occupy separate centered halves");

        var profileSerializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
        var snapshotSerializer = (JsonSerializerSettings)typeof(ProfileData).GetField("EditorSnapshotSerializer", Hidden)!.GetValue(null)!;
        string json = JsonConvert.SerializeObject(data, profileSerializer);
        ProfileData restored = JsonConvert.DeserializeObject<ProfileData>(json, profileSerializer)!;
        Check(restored.IndependentStatTextPositions && resolve(restored, false, true) == new Vector2(41, 42),
            "profile save/load keeps global independent positions");
        restored = JsonConvert.DeserializeObject<ProfileData>("{\"Count\":[0]}", profileSerializer)!;
        Check(!restored.IndependentStatTextPositions && restored.KpsLabelOffset == Vector2.zero
            && resolve(restored, true, true) == Vector2.zero, "legacy profile stays on old layout with zero offsets");
        var node = new FmNode { NodeType = 1, IndependentStatTextPositions = true,
            LabelOffsetX = 15, LabelOffsetY = -16, CountOffsetX = -25, CountOffsetY = 26 };
        string snapshot = JsonConvert.SerializeObject(node, snapshotSerializer);
        FmNode nodeCopy = JsonConvert.DeserializeObject<FmNode>(snapshot, snapshotSerializer)!;
        Check(nodeCopy.IndependentStatTextPositions && nodeCopy.LabelOffsetX == 15 && nodeCopy.CountOffsetY == 26,
            "FreeMake undo snapshot keeps independent title/value setting and offsets");
        FmNode legacy = JsonConvert.DeserializeObject<FmNode>("{\"NodeType\":2}")!;
        Check(!legacy.IndependentStatTextPositions, "legacy FreeMake stats do not silently split");

        bool Calls(MethodInfo caller, string name) => EditorReviewInstructions(caller)
            .Any(i => i.member is MethodBase method && method.Name == name);
        Check(Calls(Method(type, "CreateKey"), "StatUsesSeparatedSingleLine")
            && Calls(Method(type, "CreateKey"), "ConfigureSeparatedStatText"), "creation is wired to separate single-line layout");
        Check(Calls(Method(type, "ApplyFixedStatTextOffsets"), "ResolveFixedStatTextOffset")
            && Calls(Method(type, "SetKpsTotalDisplay"), "ApplyFixedStatTextOffsets"), "live stat updates retain fixed offsets");
        var positionInstructions = EditorReviewInstructions(Method(type, "ApplyFixedStatTextOffsets")).ToList();
        Check(positionInstructions.Any(i => i.member is FieldInfo f && f.Name == "customTextBasePos")
            && positionInstructions.Any(i => i.member is FieldInfo f && f.Name == "customValueBasePos")
            && !Calls(Method(type, "ApplyFixedStatTextOffsets"), "get_anchoredPosition"),
            "fixed refresh reads both neutral bases and never adds to the already-shifted rect");
        var resolverCalls = positionInstructions.Select((instruction, index) => (instruction, index))
            .Where(item => item.instruction.member?.Name == "ResolveFixedStatTextOffset")
            .Select(item => item.index).ToArray();
        Check(resolverCalls.Length == 2, "fixed refresh resolves the two text objects separately");
        int labelCall = resolverCalls[0], valueCall = resolverCalls[1];
        Check(labelCall >= 5
            && positionInstructions[labelCall - 5].opcode == OpCodes.Ldarg_2
            && positionInstructions[labelCall - 4].opcode == OpCodes.Ldarg_1
            && positionInstructions[labelCall - 3].member?.Name == "value"
            && positionInstructions[labelCall - 2].opcode == OpCodes.Ldnull
            && positionInstructions[labelCall - 1].member?.Name == "op_Equality",
            "label resolver takes Key.value == null so value-only panels choose their value offset (IL data flow)");
        Check(valueCall >= 2
            && positionInstructions[valueCall - 2].opcode == OpCodes.Ldarg_2
            && positionInstructions[valueCall - 1].opcode == OpCodes.Ldc_I4_1,
            "second text resolver always takes the value selector (IL data flow)");
        Check(EditorReviewInstructions(Method(type, "CreateCustomKey"))
            .Any(i => i.member is FieldInfo f && f.DeclaringType == typeof(FmNode) && f.Name == "IndependentStatTextPositions"),
            "FreeMake creation uses the node split switch, not the fixed-layout switch");
        Check(EditorReviewInstructions(Method(type, "SetKpsTotalDisplay"))
            .Any(i => i.member is FieldInfo f && f.Name == "statSingleLineSeparated"),
            "split single-line updates do not revert to the combined label/value string");
        Check(Calls(Method(type, "DrawStatTextPositionSection"), "ApplyFixedStatTextOffsets")
            && Calls(Method(type, "DrawStatTextPositionSection"), "SaveSettingsFromGui"), "position UI refreshes and persists edits");
    }
}
