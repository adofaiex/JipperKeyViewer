using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json;
using UnityEngine;

internal static partial class Program
{
    private static void MasterReviewEditorFixes()
    {
        var saved = KeyViewer.Settings;
        try
        {
            LayoutCounterRoundTrip();
            CreatedNodeCountRoundTrip(false);
            CreatedNodeCountRoundTrip(true);
            ImageGroupTransitions();
            MultiSelectedSpriteSlots();
            EditorGlyphClipping();
            SharedGlyphEviction();
            EditorEmptyGroupRoundTrip();
            FixedDisplayIsolation();
            PerKeyKpsReenable();
        }
        finally { KeyViewer.Settings = saved; }
    }

    private delegate bool ClipGlyph(Rect area, Rect canvas, int width, int height, out Rect dest, out Rect uv);
    private static void EditorGlyphClipping()
    {
        var type = typeof(KeyViewer);
        var clip = Method(type, "ClipEditorGlyph").CreateDelegate<ClipGlyph>();
        var square = new Rect(10, 20, 100, 100);
        foreach (var (canvas, expectedUv) in new[] {
            (new Rect(60, 20, 50, 100), new Rect(.5f, 0, .5f, 1)),
            (new Rect(10, 20, 50, 100), new Rect(0, 0, .5f, 1)),
            (new Rect(10, 20, 100, 50), new Rect(0, .5f, 1, .5f)),
            (new Rect(10, 70, 100, 50), new Rect(0, 0, 1, .5f)) })
        {
            Check(clip(square, canvas, 32, 32, out var dest, out var uv) && dest == canvas && uv == expectedUv,
                $"clipping an editor glyph preserves scale and clips precisely the source UVs: {expectedUv}");
        }
        Check(clip(square, square, 200, 100, out var wide, out var full)
            && wide == new Rect(10, 45, 100, 50) && full == new Rect(0, 0, 1, 1), "fit glyph aspect ratio before clipping");
        Check(!clip(square, new Rect(10, 20, 100, 20), 200, 100, out _, out _),
            "a canvas intersecting only the empty letterbox draws no part of the glyph");
        Check(AuditCalls(type, "DrawEditorNode", "ClipEditorGlyph") && AuditCalls(type, "DrawEditorNode", "DrawTextureWithTexCoords")
            && AuditCalls(type, "DrawEditorNode", "EditorDmNoteGlyphTexture") && AuditCalls(type, "EditorDmNoteGlyphTexture", "LoadOwnedImage"),
            "actual editor preview draws clipped UVs and charges hidden glyphs to the profile image cache (IL)");
    }

    private static void SharedGlyphEviction()
    {
        Type type = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.Util.KvImageLoader", true)!;
        var cache = (System.Collections.IDictionary)type.GetField("textureCache", Hidden)!.GetValue(null)!;
        var ledger = type.GetField("liveCachedImageBytes", Hidden)!;
        long baseline = (long)ledger.GetValue(null)!;
        string missing = Path.Combine(Path.GetTempPath(), "absent-glyph-" + Guid.NewGuid().ToString("N") + ".png");
        Type cached = type.GetNestedType("CachedTexture", BindingFlags.NonPublic)!;
        object entry = Activator.CreateInstance(cached, nonPublic: true)!;
        cached.GetField("LastWidth")!.SetValue(entry, 32);
        cached.GetField("LastHeight")!.SetValue(entry, 32);
        int notices = 0;
        Action<string, Texture2D?> observer = (path, image) => { if (path == missing && image == null) notices++; };
        var signal = type.GetEvent("CachedImageChanged", Hidden)!;
        signal.GetAddMethod(true)!.Invoke(null, new object[] { observer });
        try
        {
            cache.Add(missing, entry);
            ledger.SetValue(null, baseline + 4096);
            var resolve = Method(typeof(KeyViewer), "ResolveCustomImagePath").CreateDelegate<Func<string, string?>>();
            Check(resolve(missing) == null && resolve(missing) == null && notices == 1 && !cache.Contains(missing)
                && (long)ledger.GetValue(null)! == baseline, "a missing shared glyph detaches once and returns only its own cached bytes");
            Type viewer = typeof(KeyViewer);
            Check(AuditCalls(viewer, "CreateDmNoteIcon", "TrackLiveImage")
                && AuditCalls(viewer, "CreateCustomImageObject", "BindLayoutImage")
                && AuditCalls(viewer, "BindLayoutImage", "TrackLiveImage")
                && AuditCalls(viewer, "TrackLiveImage", "add_CachedImageChanged")
                && AuditCalls(viewer, "ClearLiveImages", "remove_CachedImageChanged")
                && AuditCalls(viewer, "ReleaseCustomTextures", "ClearLiveImages")
                && AuditCalls(viewer, "OnDestroy", "ClearLiveImages"),
                "glyphs and ordinary images share one file-change subscription which is released on rebuild or teardown (IL)");
            var refresh = EditorReviewInstructions(Method(viewer, "RefreshLiveImages"));
            Check(refresh.Any(i => i.opcode == System.Reflection.Emit.OpCodes.Stfld && i.member?.Name == "CustomTexNormal")
                && refresh.Any(i => i.opcode == System.Reflection.Emit.OpCodes.Stfld && i.member?.Name == "CustomTexPressed")
                && AuditCalls(viewer, "RefreshLiveImages", "ApplyCustomKeyImage")
                && AuditCalls(viewer, "RefreshLiveImages", "SetCustomImageTexture"),
                "cache invalidation and refresh reach normal, pressed, and decoration image targets (IL)");
            Check(AuditCalls(viewer, "EditorApplyPreset", "BeginProfile"),
                "new preset profiles release outgoing editor-only artwork even when the overlay is off (IL)");
        }
        finally
        {
            signal.GetRemoveMethod(true)!.Invoke(null, new object[] { observer });
            cache.Remove(missing);
            ledger.SetValue(null, baseline);
        }
    }

    private static void LayoutCounterRoundTrip()
    {
        Type type = typeof(KeyViewer);
        var profile = new ProfileData();
        var viewer = NewFullAuditEditorViewer(profile);
        var change = Method(type, "ChangeKeyViewer").CreateDelegate<Action>(viewer);
        var press = Method(type, "RecordFixedPressCount").CreateDelegate<RecordFixedPress>();
        profile.KeyViewerStyle = KeyviewerStyle.Full108;
        for (int i = 0; i < 23; i++) press(profile, 0, out _);
        profile.KeyViewerStyle = KeyviewerStyle.Custom;
        change();
        Check(profile.TotalCount == 0, "an empty FreeMake layout has its own total even with the overlay closed");
        profile.SyncListsToArrays();
        var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
        profile = JsonConvert.DeserializeObject<ProfileData>(JsonConvert.SerializeObject(profile, serializer), serializer)!;
        profile.SyncArraysFromLists();
        KeyViewer.Settings.Data = profile;
        profile.KeyViewerStyle = KeyviewerStyle.Full108;
        change();
        press(profile, 0, out _);
        Check(profile.TotalCount == 24 && profile.Count.All(n => n == 0),
            "108K total survives FreeMake, serialization, and return without fabricating per-key counts");

        var edit = Method(type, "SetFixedSlotCount").CreateDelegate<Action<ProfileData, int, int>>();
        profile.TotalCount = 1;
        profile.Count[1] = 1;
        edit(profile, 0, int.MaxValue);
        Check(profile.TotalCount == int.MaxValue && profile.Count[0] == int.MaxValue, "manual slot edit saturates instead of wrapping Total to zero");
        edit(profile, 0, 0);
        Check(profile.TotalCount == 1 && profile.Count[0] == 0, "manual slot reset after saturation preserves the other key's count");
        var legacy = new ProfileData { KeyViewerStyle = KeyviewerStyle.Custom, TotalCount = 91, Count = new[] { 10, 4 } };
        legacy.SyncArraysFromLists();
        KeyViewer.Settings.Data = legacy;
        legacy.KeyViewerStyle = KeyviewerStyle.Key12;
        change();
        Check(legacy.TotalCount == 14, "legacy FreeMake profile uses recoverable fixed key counts, not its unrelated node total");
    }

    private static void CreatedNodeCountRoundTrip(bool paste)
    {
        Type type = typeof(KeyViewer);
        const string icon = "dmnote-icons/badge.png";
        var source = new FmNode { Id = 1, KeyBind = "A", Count = 11, DmNoteIconPath = icon };
        var profile = new ProfileData { CustomNodes = new List<FmNode> { source }, CustomNodeNextId = 2 };
        var viewer = NewFullAuditEditorViewer(profile);
        type.GetField("editorClipboard", Hidden)!.SetValue(viewer, new List<FmNode>());
        void Command(string name, params object[] args) => Method(type, name).Invoke(viewer, args);
        Command("SeedEditorHistoryBaseline");
        Command("EditorSelectAll");
        if (paste)
        {
            Command("EditorCopySelection");
            Command("EditorPaste");
        }
        else Command("EditorArraySelection", true, 1, 15f);
        var press = Method(type, "RecordCustomPressCount").CreateDelegate<Func<FmNode, ProfileData, bool>>(viewer);
        int copyId = profile.CustomNodes[1].Id;
        for (int i = 1; i <= 3; i++)
        {
            press(profile.CustomNodes[1], profile);
            Command("EditorUndo");
            Check(profile.CustomNodes.Count == 1 && profile.TotalCount == 11, $"undo creation removes only the copy (paste={paste}, cycle={i})");
            Command("EditorRedo");
            Check(profile.CustomNodes[1].Id == copyId && profile.CustomNodes[1].Count == i && profile.TotalCount == 11 + i,
                $"redo restores the copy's latest gameplay count (paste={paste}, cycle={i})");
        }
        var copy = profile.CustomNodes[1];
        Check(copy.NodeType == 0 && copy.KeyBind == "A" && copy.DmNoteIconPath == icon && string.IsNullOrEmpty(copy.ImagePath),
            $"copying an imported glyph and restoring its history retains the original key underneath (paste={paste})");
    }

    private static void ImageGroupTransitions()
    {
        Type type = typeof(KeyViewer);
        var image = new FmNode { NodeType = 3, Id = 20, KeyBind = "A", CustomText = "saved" };
        var grouped = new FmNode { NodeType = 3, Id = 21, GroupId = "g" };
        var doc = new ProfileData { LayerGroups = new List<FmLayerGroup> { new() { Id = "g" } } };
        for (int i = 1; i <= 8; i++) doc.CustomNodes.Add(new FmNode { Id = i, NodeType = 3 });
        doc.CustomNodes.Add(image);
        doc.CustomNodes.Add(grouped);
        var viewer = NewFullAuditEditorViewer(doc);
        var bind = Method(type, "TrySetEditorKeyBinding").CreateDelegate<Func<FmNode, KeyCode, bool>>(viewer);
        Check(!bind(image, KeyCode.None) && image.KeyBind == "A" && image.CustomText == "saved",
            "unbinding at the decoration cap preserves the binding and label");
        object sel = type.GetField("editorSelection", Hidden)!.GetValue(viewer)!;
        sel.GetType().GetMethod("Add")!.Invoke(sel, new[] { grouped });
        var assign = Method(type, "AssignSelectionToGroup").CreateDelegate<Action<string>>(viewer);
        assign("");
        Check(grouped.GroupId == "g" && doc.CustomNodes.Count == 10, "ungroup refuses a ninth decoration without moving any siblings");
        Method(type, "EnsureCustomNodes").Invoke(null, null);
        Check(doc.CustomNodes.Any(n => n.Id == 1), "normalizing after refusal cannot delete the first decoration");
        doc.CustomNodes.RemoveAt(0);
        Check(bind(image, KeyCode.None), "unbinding with one decoration slot available succeeds");
        for (int i = 0; i < 112; i++) doc.CustomNodes.Add(new FmNode { Id = 100 + i });
        Check(!bind(image, KeyCode.B) && image.KeyBind == "", "binding a decoration at the key cap leaves it unbound");
        doc.CustomNodes.RemoveAt(doc.CustomNodes.Count - 1);
        Check(bind(image, KeyCode.B), "binding with one key slot free succeeds");
        assign("");
        Check(grouped.GroupId == "", "ungroup with one decoration slot free succeeds");
    }

    private static void EditorEmptyGroupRoundTrip()
    {
        Type type = typeof(KeyViewer);
        var doc = new ProfileData();
        var viewer = NewFullAuditEditorViewer(doc);
        Method(type, "SeedEditorHistoryBaseline").Invoke(viewer, null);
        Method(type, "EditorAddGroup").Invoke(viewer, null);
        string id = doc.LayerGroups.Single().Id;
        Method(type, "EditorUndo").Invoke(viewer, null);
        Check(doc.LayerGroups.Count == 0, "undo of new empty group restores empty group table");
        Method(type, "EditorRedo").Invoke(viewer, null);
        Method(type, "EnsureCustomNodes").Invoke(null, null);
        Check(doc.LayerGroups.Single().Id == id, "redo and normalization retain the deliberately created empty group");
        doc.LayerGroups.Single().KeepWhenEmpty = false; // legacy file has no marker
        doc.SyncListsToArrays();
        doc.SyncArraysFromLists();
        Method(type, "EnsureCustomNodes").Invoke(null, null);
        Check(doc.LayerGroups.Single().Id == id, "loading a pre-marker file preserves a valid named empty group");
    }

    private static void MultiSelectedSpriteSlots()
    {
        var type = typeof(KeyViewer);
        var slot = Method(type, "GetOrAddRainSpriteSlot").CreateDelegate<Func<FmNode, int, RainSpriteConfig>>();
        var one = new FmNode { RainSprites = new List<RainSpriteConfig> { new() { Path = "A" } } };
        var tail = new RainSpriteConfig { Path = "tail", Count = 5, CornerRadius = 9 };
        var three = new FmNode { RainSprites = new List<RainSpriteConfig> { new(), new(), tail } };
        foreach (FmNode node in new[] { one, three }) slot(node, 0).Path = "changed";
        Check(one.RainSprites.Count == 1 && three.RainSprites.Count == 3 && three.RainSprites[0].Path == "changed"
            && ReferenceEquals(tail, three.RainSprites[2]) && tail.Path == "tail" && tail.Count == 5 && tail.CornerRadius == 9,
            "editing the selected sprite keeps all other paths, repetitions and corner radii");
        var old = new FmNode { RainSprites = null };
        slot(old, 1).Path = "new";
        Check(old.RainSprites is { Count: 2 } slots && slots[0] != null && slots[1].Path == "new",
            "slot edits extend an older short or absent list only through the edited slot");
    }

    private static void FixedDisplayIsolation()
    {
        var type = typeof(KeyViewer);
        var profile = new ProfileData { FullKeyboardShowKpsTotal = false };
        var viewer = NewFullAuditEditorViewer(profile);
        profile.Count[0] = 23; profile.Count[24] = 7;
        var preset = (List<FmNode>)Method(type, "BuildPresetNodes").Invoke(viewer, new object[] { KeyviewerStyle.Full108, 0 })!;
        Check(preset.Count > 100 && preset.All(n => n.Count == 0), "108K presets do not copy any counts from the ordinary layout");
        var slot = Method(type, "FixedFontSizeSlot").CreateDelegate<Func<int, int>>();
        profile.KeyViewerStyle = KeyviewerStyle.Full108;
        Check(slot(40) == -1 && slot(41) == -1 && slot(0) == -1 && slot(-1) == 40 && slot(-2) == 41,
            "108K O and P do not consume per-panel font size slots");
        profile.KeyViewerStyle = KeyviewerStyle.Key16;
        Check(slot(0) == 0 && slot(24) == 24 && slot(-2) == 41, "ordinary keys, feet and Total retain their size slots");
    }

    private static void PerKeyKpsReenable()
    {
        var type = typeof(KeyViewer);
        var profile = new ProfileData();
        var viewer = NewFullAuditEditorViewer(profile);
        profile.KeyViewerStyle = KeyviewerStyle.Key16;
        type.GetField("Keys", Hidden)!.SetValue(viewer, new Key[1]);
        var queue = new Queue<long>(new long[] { 10, 800 });
        type.GetField("keyPressTimes", Hidden)!.SetValue(viewer, new[] { queue });
        type.GetField("lastPerKeyKps", Hidden)!.SetValue(viewer, new[] { 2 });
        var mode = Method(type, "SetPerKeyKpsMode").CreateDelegate<Action<bool, long>>(viewer);
        mode(false, 900);
        mode(true, 1200);
        Check(queue.SequenceEqual(new long[] { 800 }) && (bool)type.GetField("_hasKeyPressActivity", Hidden)!.GetValue(viewer)!,
            "reopening the per-key KPS display first drops expired samples and continues draining recent ones");
        mode(false, 1250);
        mode(true, 3000);
        Check(queue.Count == 0 && !(bool)type.GetField("_hasKeyPressActivity", Hidden)!.GetValue(viewer)!,
            "reopening after idle shows zero without requiring another press");
    }

    private static void RejectedMelonCannotShutDownOwner()
    {
        var first = new OfflineLoader(root);
        var rejected = new OfflineLoader(root);
        JipperKeyViewer.Main.Init(first);
        try
        {
            JipperKeyViewer.Main.Init(rejected);
            Check(JipperKeyViewer.Main.IsActiveLoader(first) && !JipperKeyViewer.Main.IsActiveLoader(rejected),
                "second loader is not the owner even after it calls Init");
            Type melon = Assembly.LoadFrom(Path.Combine(root, "bin", "JipperKeyViewer.Loader.Melon.dll"))
                .GetType("JipperKeyViewer.LoaderMelon.JipperMelonMod", true)!;
            object entry = RuntimeHelpers.GetUninitializedObject(melon);
            FieldInfo field = melon.GetField("_handler", Hidden)!;
            field.SetValue(entry, RuntimeHelpers.GetUninitializedObject(field.FieldType));
            melon.GetMethod("OnDeinitializeMelon")!.Invoke(entry, null);
            Check(ReferenceEquals(JipperKeyViewer.Loader.Instance, first) && JipperKeyViewer.Main.IsActiveLoader(first),
                "actual deinitialization callback on a non-owning Melon entry leaves the active loader registered");
        }
        finally { JipperKeyViewer.Main.Shutdown(); }
        Check(JipperKeyViewer.Loader.Instance == null, "normal teardown still releases the registered loader");
    }
}
