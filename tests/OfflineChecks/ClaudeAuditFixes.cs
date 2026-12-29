using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json.Linq;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private delegate bool FixedPressCount(ProfileData data, int slot, out int count);

    private static void ClaudeAuditStorageFixes()
    {
        using var workspace = new StorageAuditWorkspace();
        string work = workspace.CreateCase("active-profile-missing");
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string profilePath = Path.Combine(profiles, "A.json");
        string backupPath = Path.Combine(work, "A.saved");
        string otherPath = Path.Combine(profiles, "B.json");
        string metaPath = Path.Combine(work, "config", "settings.json");

        KeyViewer viewer = MasterViewer("A", 6, "A", "B");
        ProfileData profile = KeyViewer.Settings.Data;
        profile.KeyViewerStyle = KeyviewerStyle.Key12;
        profile.Count[0] = profile.TotalCount = 7;
        viewer.SaveSettings();
        File.WriteAllText(otherPath, "{\"Enabled\":false,\"Count\":[91],\"DataVersion\":6,\"TotalCount\":91}");
        RunProfileStartup(viewer);

        ProfileData live = KeyViewer.Settings.Data;
        FixedPressCount press = Method(typeof(KeyViewer), "RecordFixedPressCount").CreateDelegate<FixedPressCount>();
        for (int i = 0; i < 9; i++) press(live, 0, out _);
        File.Move(profilePath, backupPath);
        Action sync = Method(typeof(KeyViewer), "SyncProfilesWithDisk").CreateDelegate<Action>(viewer);
        Method(typeof(KeyViewer), "GuardedSave").Invoke(viewer, new object?[] { "the profile list", sync, null });

        Check(KeyViewer.Settings.CurrentProfile == "A"
            && ReferenceEquals(KeyViewer.Settings.Data, live)
            && live.Count[0] == 16
            && KeyViewer.Settings.ProfileNames.Contains("A")
            && (string?)typeof(KeyViewer).GetProperty("LastSaveError", Hidden)!.GetValue(viewer) is not null,
            "opening the profile list preserves an active in-memory document while its file is temporarily absent");
        Check((string?)JObject.Parse(File.ReadAllText(metaPath))["CurrentProfile"] == "A",
            "a missing active profile does not rewrite metadata to another profile");
        File.Move(backupPath, profilePath);
        Check(KeyViewer.Settings.CurrentProfile == "A" && ReferenceEquals(KeyViewer.Settings.Data, live) && live.Count[0] == 16,
            "restoring the backing file does not replace the active document before explicit reselection");
        Func<string, bool> switchProfile = Method(typeof(KeyViewer), "SwitchProfile").CreateDelegate<Func<string, bool>>(viewer);
        bool switchRefusedWhileSaveFails;
        using (var locked = new FileStream(profilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            switchRefusedWhileSaveFails = !switchProfile("B");
        Check(switchRefusedWhileSaveFails && KeyViewer.Settings.CurrentProfile == "A"
            && ReferenceEquals(KeyViewer.Settings.Data, live) && live.Count[0] == 16,
            "a failed save while switching away keeps the missing profile document active");
        Check(switchProfile("B") && KeyViewer.Settings.CurrentProfile == "B" && ReadFirstCount(profilePath) == 16,
            "switching away after a profile file is restored saves its live edits first");
        Check(switchProfile("A") && KeyViewer.Settings.Data.Count[0] == 16,
            "reloading the restored profile keeps edits from before it went missing");

        string unsyncedWork = workspace.CreateCase("missing-profile-without-resync");
        string unsyncedProfiles = Directory.CreateDirectory(Path.Combine(unsyncedWork, "config", "profiles")).FullName;
        string unsyncedA = Path.Combine(unsyncedProfiles, "A.json");
        string unsyncedBackup = Path.Combine(unsyncedWork, "A.saved");
        string unsyncedB = Path.Combine(unsyncedProfiles, "B.json");
        KeyViewer unsyncedViewer = MasterViewer("A", 6, "A", "B");
        KeyViewer.Settings.Data.KeyViewerStyle = KeyviewerStyle.Key12;
        KeyViewer.Settings.Data.Count[0] = KeyViewer.Settings.Data.TotalCount = 7;
        unsyncedViewer.SaveSettings();
        File.WriteAllText(unsyncedB, """{"Enabled":false,"Count":[91],"DataVersion":6,"TotalCount":91}""");
        RunProfileStartup(unsyncedViewer);
        ProfileData unsyncedLive = KeyViewer.Settings.Data;
        for (int i = 0; i < 9; i++) press(unsyncedLive, 0, out _);
        File.Move(unsyncedA, unsyncedBackup);
        Func<string, bool> unsyncedSwitch = Method(typeof(KeyViewer), "SwitchProfile").CreateDelegate<Func<string, bool>>(unsyncedViewer);
        Check(unsyncedSwitch("B") && KeyViewer.Settings.CurrentProfile == "B"
            && ReadFirstCount(unsyncedA) == 16 && File.Exists(unsyncedBackup),
            "switching profiles without an intervening list resync saves the live document whose file disappeared");

        string reselectWork = workspace.CreateCase("missing-profile-reselect");
        string reselectProfiles = Directory.CreateDirectory(Path.Combine(reselectWork, "config", "profiles")).FullName;
        string reselectA = Path.Combine(reselectProfiles, "A.json");
        string reselectBackup = Path.Combine(reselectWork, "A.saved");
        string reselectB = Path.Combine(reselectProfiles, "B.json");
        KeyViewer reselectViewer = MasterViewer("A", 6, "A", "B");
        KeyViewer.Settings.Data.KeyViewerStyle = KeyviewerStyle.Key12;
        KeyViewer.Settings.Data.Count[0] = KeyViewer.Settings.Data.TotalCount = 7;
        reselectViewer.SaveSettings();
        File.WriteAllText(reselectB, """{"Enabled":false,"Count":[91],"DataVersion":6,"TotalCount":91}""");
        RunProfileStartup(reselectViewer);
        ProfileData reselectLive = KeyViewer.Settings.Data;
        for (int i = 0; i < 9; i++) press(reselectLive, 0, out _);
        File.Move(reselectA, reselectBackup);
        Method(typeof(KeyViewer), "GuardedSave").Invoke(reselectViewer, new object?[] { "the profile list",
            Method(typeof(KeyViewer), "SyncProfilesWithDisk").CreateDelegate<Action>(reselectViewer), null });
        File.Move(reselectBackup, reselectA);
        Func<string, bool> reselect = Method(typeof(KeyViewer), "SwitchProfile").CreateDelegate<Func<string, bool>>(reselectViewer);
        Check(reselect("A") && KeyViewer.Settings.CurrentProfile == "A"
            && KeyViewer.Settings.Data.Count[0] == 16 && ReadFirstCount(reselectA) == 16,
            "explicitly reselecting a restored active profile saves its live data before reloading it");

        string bannerWork = workspace.CreateCase("save-error-scope");
        string bannerPath = Path.Combine(bannerWork, "config", "profiles", "A.json");
        KeyViewer bannerViewer = MasterViewer("A", 6, "A");
        ProfileData bannerProfile = KeyViewer.Settings.Data;
        bannerProfile.Count[0] = bannerProfile.TotalCount = 7;
        bannerViewer.SaveSettings();
        using (File.OpenRead(bannerPath))
        {
            bannerProfile.Count[0] = bannerProfile.TotalCount = 16;
            bannerViewer.SaveSettings();
            string failure = (string?)typeof(KeyViewer).GetProperty("LastSaveError", Hidden)!.GetValue(bannerViewer)!;
            KeyViewer.Settings.UiTab = 2;
            Action saveMeta = Method(typeof(KeyViewer), "SaveMetaOnly").CreateDelegate<Action>(bannerViewer);
            Method(typeof(KeyViewer), "GuardedSave").Invoke(bannerViewer, new object?[] { "the selected tab", saveMeta, null });
            Check(!string.IsNullOrEmpty(failure)
                && (string?)typeof(KeyViewer).GetProperty("LastSaveError", Hidden)!.GetValue(bannerViewer) == failure
                && ReadFirstCount(bannerPath) == 7,
                "a successful metadata-only write keeps the unresolved profile-save error visible");
        }

        string overlapWork = workspace.CreateCase("save-error-overlap");
        string overlapProfile = Path.Combine(overlapWork, "config", "profiles", "A.json");
        string overlapMeta = Path.Combine(overlapWork, "config", "settings.json");
        KeyViewer overlapViewer = MasterViewer("A", 6, "A");
        ProfileData overlapData = KeyViewer.Settings.Data;
        overlapData.Count[0] = overlapData.TotalCount = 7;
        overlapViewer.SaveSettings();
        string profileFailure;
        using (File.OpenRead(overlapProfile))
        {
            overlapData.Count[0] = overlapData.TotalCount = 16;
            overlapViewer.SaveSettings();
            profileFailure = (string?)typeof(KeyViewer).GetProperty("LastSaveError", Hidden)!.GetValue(overlapViewer)!;
            using (File.OpenRead(overlapMeta))
            {
                Action saveMeta = Method(typeof(KeyViewer), "SaveMetaOnly").CreateDelegate<Action>(overlapViewer);
                Method(typeof(KeyViewer), "GuardedSave").Invoke(overlapViewer,
                    new object?[] { "the selected tab", saveMeta, null });
            }
            Action retryMeta = Method(typeof(KeyViewer), "SaveMetaOnly").CreateDelegate<Action>(overlapViewer);
            Method(typeof(KeyViewer), "GuardedSave").Invoke(overlapViewer,
                new object?[] { "the selected tab", retryMeta, null });
            Check(!string.IsNullOrEmpty(profileFailure)
                && (string?)typeof(KeyViewer).GetProperty("LastSaveError", Hidden)!.GetValue(overlapViewer) == profileFailure
                && ReadFirstCount(overlapProfile) == 7,
                "a successful retry of a metadata write does not clear a separate unresolved profile-write error");
        }

        string metadataRetryWork = workspace.CreateCase("metadata-retry-after-full-save");
        string metadataRetryProfile = Path.Combine(metadataRetryWork, "config", "profiles", "A.json");
        string metadataRetryPath = Path.Combine(metadataRetryWork, "config", "settings.json");
        KeyViewer metadataRetryViewer = MasterViewer("A", 6, "A");
        ProfileData metadataRetryData = KeyViewer.Settings.Data;
        metadataRetryData.Count[0] = metadataRetryData.TotalCount = 7;
        metadataRetryViewer.SaveSettings();
        using (File.OpenRead(metadataRetryPath))
        {
            metadataRetryData.Count[0] = metadataRetryData.TotalCount = 16;
            metadataRetryViewer.SaveSettings();
            Check(ReadFirstCount(metadataRetryProfile) == 16
                && !string.IsNullOrEmpty((string?)typeof(KeyViewer).GetProperty("LastSaveError", Hidden)!.GetValue(metadataRetryViewer)),
                "a full save reports metadata failure after persisting the current profile");
        }
        Action retryMetadata = Method(typeof(KeyViewer), "SaveMetaOnly").CreateDelegate<Action>(metadataRetryViewer);
        Method(typeof(KeyViewer), "GuardedSave").Invoke(metadataRetryViewer,
            new object?[] { "the tab selection", retryMetadata, null });
        Check(string.IsNullOrEmpty((string?)typeof(KeyViewer).GetProperty("LastSaveError", Hidden)!.GetValue(metadataRetryViewer))
            && ReadFirstCount(metadataRetryProfile) == 16,
            "a successful metadata-only retry clears the metadata error without another full save");

        var selectTab = Method(typeof(KeyViewer), "SelectSettingsTab").CreateDelegate<Action<int>>(metadataRetryViewer);
        var banner = typeof(KeyViewer).GetProperty("LastSaveError", Hidden)!;
        using (File.OpenRead(metadataRetryPath))
        {
            selectTab(3);
            Check(!string.IsNullOrEmpty((string?)banner.GetValue(metadataRetryViewer)),
                "navigation reports a locked settings file");
        }
        metadataRetryViewer.SaveSettings();
        var restored = JObject.Parse(File.ReadAllText(metadataRetryPath));
        Check((int?)restored["UiTab"] == 3 && string.IsNullOrEmpty((string?)banner.GetValue(metadataRetryViewer)),
            "a full save retries navigation metadata and clears its failure without another tab click");
    }

    private static void ClaudeAuditEditorFixes()
    {
        KeyViewerSettings previousSettings = KeyViewer.Settings;
        KeyViewer previousViewer = KeyViewer.instance;
        try
        {
            Type type = typeof(KeyViewer);
            var first = new FmNode { Id = 1, GroupId = "g1", Count = 37, CountInTotal = true };
            var second = new FmNode { Id = 2, GroupId = "g2", Count = 54, CountInTotal = true };
            var profile = new ProfileData { CustomNodes = new List<FmNode> { first, second } };
            KeyViewer viewer = NewFullAuditEditorViewer(profile);
            KeyViewer.instance = viewer;
            KeyViewer.Settings.CurrentProfile = "Canvas";
            KeyViewer.Settings.ProfileNames = new[] { "Canvas" };
            Method(type, "EnsureSettingsArrays").Invoke(null, null);
            Method(type, "RecalculateCustomTotalCount").Invoke(viewer, null);
            Method(type, "OpenFreeMakeEditor").Invoke(viewer, null);
            Method(type, "EditorApplyCanvasSelection").Invoke(viewer, new object[] { first, false, false });

            void Command(string name, params object[] arguments)
            {
                try { Method(type, name).Invoke(viewer, arguments); }
                catch (TargetInvocationException error) when (
                    error.InnerException?.StackTrace?.Contains("UnityEngine.Time.get_unscaledTime", StringComparison.Ordinal) == true)
                {
                    // The offline Unity stubs do not provide Time. The command has already changed
                    // the document and history before its debounced-save timestamp is read.
                }
            }

            Command("ApplyEditorCountEdit", 88, false);
            Command("ExecuteCountReset");
            var record = Method(type, "RecordCustomPressCount").CreateDelegate<Func<FmNode, ProfileData, bool>>(viewer);
            record(second, profile);
            Command("EditorUndo");
            Check(first.Count == 0 && second.Count == 1 && profile.TotalCount == 1,
                "global count reset rebases earlier edit history so undo cannot restore pre-reset counts");

            Command("ApplyEditorCountEdit", 88, false);
            Command("ExecuteCountReset");
            FmNode liveFirst = profile.CustomNodes.Single(node => node.Id == first.Id);
            record(liveFirst, profile);
            record(liveFirst, profile);
            Command("EditorUndo");
            FmNode restoredFirst = profile.CustomNodes.Single(node => node.Id == first.Id);
            Check(restoredFirst.Count == 2 && profile.TotalCount == 2,
                $"undoing a pre-reset edit preserves new presses on the same key and its total (got {restoredFirst.Count}, {profile.TotalCount})");
        }
        finally
        {
            KeyViewer.Settings = previousSettings;
            KeyViewer.instance = previousViewer;
        }
    }

    private static void ClaudeAuditRenderingFixes()
    {
        KeyViewerSettings previousSettings = KeyViewer.Settings;
        try
        {
        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(typeof(KeyViewer));
        var groups = new List<FmLayerGroup>();
        for (int groupIndex = 0; groupIndex < 19; groupIndex++)
            groups.Add(new FmLayerGroup { Id = "g" + groupIndex, Name = "Group " + groupIndex, Visible = true });
        var nodes = new List<FmNode>();
        for (int i = 0; i < 2048; i++)
            nodes.Add(new FmNode { Id = i + 1, NodeType = 0, KeyBind = "A", GroupId = "g" + (i / 108), Depth = i });
        var panel = new FmNode { Id = 2049, NodeType = 1, GroupId = "g0", Depth = 2049 };
        nodes.Add(panel);
        var profile = new ProfileData { KeyViewerStyle = KeyviewerStyle.Custom, CustomNodes = nodes, LayerGroups = groups };
        KeyViewer.Settings = new KeyViewerSettings { Data = profile };
        Method(typeof(KeyViewer), "EnsureCustomNodes").Invoke(viewer, null);
        var visible = Method(typeof(KeyViewer), "CustomNodeVisible").CreateDelegate<Func<FmNode, bool>>();
        var hasSlot = Method(typeof(KeyViewer), "CustomNodeHasKey").CreateDelegate<Func<FmNode, bool>>();
        int limit = (int)typeof(KeyViewer).GetField("MaxVisibleCustomKeySlots", Hidden)!.GetRawConstantValue()!;
        List<FmNode> runtimeNodes = profile.CustomNodes.Where(visible).Where(hasSlot)
            .OrderBy(node => node.Depth).Take(limit).ToList();
        var renderedGroups = (HashSet<string>)Method(typeof(KeyViewer), "CollectCustomKpsGroups")
            .Invoke(null, new object[] { runtimeNodes })!;
        Check(profile.CustomNodes.Count == 2049 && visible(panel) && !runtimeNodes.Contains(panel)
            && runtimeNodes.Count(node => node.GroupId == "g0") == 108 && !renderedGroups.Contains("g0"),
            "a visible KPS panel outside the runtime slot limit does not register an unconsumed statistics group");
        KeyViewer.Settings = previousSettings;

        var queueViewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(typeof(KeyViewer));
        var queueGroups = new HashSet<string>(StringComparer.Ordinal) { "rendered" };
        var queues = new Dictionary<string, Queue<long>>(StringComparer.Ordinal);
        typeof(KeyViewer).GetField("customKpsGroups", Hidden)!.SetValue(queueViewer, queueGroups);
        typeof(KeyViewer).GetField("customGroupPresses", Hidden)!.SetValue(queueViewer, queues);
        Action<string, long> enqueue = Method(typeof(KeyViewer), "EnqueueCustomGroupPress").CreateDelegate<Action<string, long>>(queueViewer);
        for (int i = 0; i < 5000; i++) enqueue("rendered", i * 1000L);
        Check(queues["rendered"].Count == 2,
            "group KPS enqueue discards expired timestamps before appending new presses");

        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        MethodInfo draw = Method(typeof(RainLayer), "DrawDropCore");
        using var mesh = new VertexHelper();
        foreach (float bodyAlpha in new[] { 0f, 0.5f, 1f })
        {
            var drop = new RawRain(0)
            {
                direction = 0,
                dNear = 0f,
                dFar = 100f,
                trackHeight = 100f,
                rect = new Rect(0f, 0f, 20f, 100f),
                alpha = 1f,
                mainColor = new Color(1f, 1f, 1f, bodyAlpha),
                outlineColor = new Color(0f, 1f, 0f, 1f),
                outlineEnabled = true,
                outlineWidth = 3f,
                fadePx = 0f,
                scaleF = 1f
            };
            mesh.Clear();
            object effects = Enum.Parse(draw.GetParameters()[3].ParameterType, "Effects");
            draw.Invoke(layer, new object[] { mesh, drop, true, effects });
            UIVertex[] vertices = MasterReviewVertices(mesh);
            Check(vertices.Length > 0 && vertices.Max(vertex => vertex.color.a) == 255,
                "independent rain outline opacity is preserved when body alpha is " + bodyAlpha);
        }
        }
        finally { KeyViewer.Settings = previousSettings; }
    }

    private static void ClaudeAuditDmNoteImportFixes(StorageAuditWorkspace sandbox)
    {
        var bindings = ReviewDmImport(sandbox, "SymbolBindings", JObject.Parse("""
            {"selectedKeyType":"play","keys":{"play":["=","*",{"keys":["A","="],"match":"all"}]},
             "keyPositions":{"play":[{"x":0,"y":0},{"x":60,"y":0},{"x":120,"y":0}]}}
            """));
        Check(bindings.Ok && bindings.Nodes.Length == 3
            && bindings.Nodes[0].KeyBind == KeyCode.Equals.ToString()
            && bindings.Nodes[1].KeyBind == KeyCode.KeypadMultiply.ToString()
            && bindings.Nodes[2].KeyBind == "A+" + KeyCode.Equals,
            "DmNote symbol aliases and chords preserve equals and keypad-multiply bindings");

        var bounce = ReviewDmImport(sandbox, "Overshoot", JObject.Parse("""
            {"selectedKeyType":"play","keys":{"play":["A"]},"keyPositions":{"play":[
              {"x":0,"y":0,"counter":{"enabled":true,"animation":{"enabled":true,"presetId":"builtin-overshoot","bezier":[0.34,1.56,0.64,1.0]}}}]}}
            """));
        Check(bounce.Ok && Math.Abs(bounce.Nodes[0].CounterAnimBezier[1] - 1.56f) < 0.0001f,
            "DmNote imports valid Bezier Y control points above one for overshoot easing");

        var transparent = ReviewDmImport(sandbox, "TransparentState", JObject.Parse("""
            {"selectedKeyType":"play","keys":{"play":["A"]},"keyPositions":{"play":[
              {"x":0,"y":0,"className":"glow","activeTransparent":true,"backgroundColor":"#333333","activeBackgroundColor":"#ffff00",
               "activeBackgroundGradient":{"angle":90,"stops":[{"pos":0,"color":"#ff0000"},{"pos":1,"color":"#0000ff"}]},
               "borderWidth":3,"borderColor":"#00ff00","fontColor":"#ffffff","counter":{"enabled":true,"placement":"outside","align":"right","gap":12}}]}}
            """), """.glow[data-state="active"] { box-shadow: 0 0 8px #ff0000; }""");
        MethodInfo applyTransparency = Method(typeof(FmNode), "ApplyDmNoteTransparency");
        MethodInfo counterTransparency = Method(typeof(FmNode), "IsDmNoteCounterTransparent");
        Color visible = (Color)applyTransparency.Invoke(transparent.Nodes[0], new object[] { Color.white, false })!;
        Color hidden = (Color)applyTransparency.Invoke(transparent.Nodes[0], new object[] { Color.white, true })!;
        bool outsideCounterHidden = (bool)counterTransparency.Invoke(transparent.Nodes[0], new object[] { true })!;
        bool insideCounterHidden = (bool)counterTransparency.Invoke(
            new FmNode { DmNoteActiveTransparent = true }, new object[] { true })!;
        Check(transparent.Ok && !transparent.Nodes[0].DmNoteIdleTransparent
            && transparent.Nodes[0].DmNoteActiveTransparent && visible.a == 1f && hidden.a == 0f
            && !transparent.Nodes[0].HideLabel && !transparent.Nodes[0].HideCount
            && transparent.Nodes[0].UseGlow && transparent.Nodes[0].GlowPressedOverride
            && transparent.Nodes[0].DmNoteCounterOutside
            && transparent.Nodes[0].DmNoteCounterOutsideAlign == "right"
            && transparent.Nodes[0].DmNoteCounterOutsideGap == 12f
            && !outsideCounterHidden && insideCounterHidden,
            "DmNote transparent states survive import and suppress the whole runtime key state independently");
        Check(AuditCalls(typeof(KeyViewer), "ApplyCustomGlow", "IsDmNoteTransparent"),
            "the independent key-glow renderer skips transparent DmNote states");
        Check(AuditCalls(typeof(KeyViewer), "ApplyCustomKeyColors", "IsDmNoteCounterTransparent"),
            "the separate per-key count respects transparency only when it belongs inside the face");
        Check(AuditCalls(typeof(KeyViewer), "CreateCustomKey", "LayoutDmNoteOutsideCounter"),
            "the imported outside-counter placement is applied to the count text position");
        Vector2 outsidePosition = (Vector2)Method(typeof(KeyViewer), "ResolveDmNoteOutsideCounterPosition")
            .Invoke(null, new object[] { transparent.Nodes[0], new Vector2(60f, 60f), new Vector2(56f, 16f) })!;
        Check(outsidePosition == new Vector2(70f, 0f),
            "an outside counter's right alignment uses the imported key size and gap");

        var selectorValues = ReviewDmImport(sandbox, "SelectorValues", JObject.Parse("""
            {"keys":{"play":["A"]},"keyPositions":{"play":[{"x":0,"y":0}]}}
            """), """
            [data-key-element] { --key-bg:#0000ff; }
            [data-key-element="false"] { --key-bg:#ff0000; }
            [data-state="ACTIVE"] { --key-bg:#00ff00; }
            [data-state="inactive"][data-state="active"] { --key-bg:#ffff00; }
            """);
        Check(selectorValues.Ok
            && selectorValues.Nodes[0].Bg!.SequenceEqual(new[] { 0f, 0f, 1f, 1f })
            && selectorValues.Nodes[0].BgPressed!.SequenceEqual(new[] { 0f, 0f, 1f, 1f }),
            "CSS marker values, state casing and repeated contradictory state constraints are matched exactly");

        var counterStateConstraints = ReviewDmImport(sandbox, "CounterStateConstraints", JObject.Parse("""
            {"keys":{"play":["A"]},"keyPositions":{"play":[
              {"x":0,"y":0,"counter":{"enabled":true,"placement":"inside"}}]}}
            """), """
            .counter[data-counter-state="inactive"][data-counter-state="active"] { --counter-color:#ff0000; }
            .counter[data-counter-state="inactive"] { --counter-color:#00ff00; }
            [data-state="active"] .counter[data-counter-state="inactive"] { --counter-color:#ff00ff; }
            [data-state="active"] .counter[data-counter-state="active"] { --counter-color:#0000ff; }
            """);
        string counterStateDetail = counterStateConstraints.Nodes.Length == 0 ? "no node"
            : $"idle={string.Join(',', counterStateConstraints.Nodes[0].CountTextColor ?? Array.Empty<float>())}; active={string.Join(',', counterStateConstraints.Nodes[0].CountTextColorPressed ?? Array.Empty<float>())}";
        Check(counterStateConstraints.Ok
            && counterStateConstraints.Nodes.Length == 1
            && counterStateConstraints.Nodes[0].CountTextColor!.SequenceEqual(new[] { 0f, 1f, 0f, 1f })
            && counterStateConstraints.Nodes[0].CountTextColorPressed!.SequenceEqual(new[] { 0f, 0f, 1f, 1f }),
            "DmNote counter CSS rejects contradictory counter-state selectors and preserves matching parent/counter state pairs (" + counterStateDetail + ")");

        var reservedClass = ReviewDmImport(sandbox, "ReservedCounterCase", JObject.Parse("""
            {"keys":{"play":["A","B"]},"keyPositions":{"play":[
              {"x":0,"y":0,"className":"Counter"},{"x":60,"y":0}]}}
            """), ".Counter { color:#ff00ff; }");
        Check(reservedClass.Ok
            && reservedClass.Nodes[0].TextColor!.SequenceEqual(new[] { 1f, 0f, 1f, 1f })
            && reservedClass.Nodes[1].TextColor == null
            && reservedClass.Nodes.All(node => node.CountTextColor == null),
            "CSS preserves the case-sensitive user class Counter without routing it to the global counter scope");

        var glow = ReviewDmImport(sandbox, "InheritedGlow", JObject.Parse("""
            {"selectedKeyType":"play","keys":{"play":["A"]},"keyPositions":{"play":[
              {"x":0,"y":0,"noteGradient":{"angle":90,"stops":[{"pos":0,"color":"rgba(255,0,0,0)"},
                {"pos":1,"color":"rgba(0,0,255,0.5)"}]},"noteGlowEnabled":true,"noteGlowOpacity":100}]}}
            """));
        Check(glow.Ok && glow.Nodes[0].RainGlowEnabled
            && Math.Abs(glow.Nodes[0].RainGlowColor[3] - 1f) < 0.0001f
            && Math.Abs(glow.Nodes[0].RainGlowColorTop[3] - 1f) < 0.0001f,
            "inherited rain glow gradients preserve their own opacity when body stops are transparent");
    }
}
