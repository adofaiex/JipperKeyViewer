using System.Text;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static partial class Program
{
    private static void ReviewProfileRecovery()
    {
        using var workspace = new StorageAuditWorkspace();
        InterruptedInlineProfileSplit(workspace);
        LockedPresetProfile(workspace.CreateCase("preset"));
    }

    private static void InterruptedInlineProfileSplit(StorageAuditWorkspace workspace)
    {
        int[] counts = new int[36];
        counts[0] = 41;
        counts[20] = 17;
        string inline = new JObject
        {
            ["Version"] = 2, ["Count"] = JArray.FromObject(counts),
            ["FootKeyViewerStyle"] = (int)FootKeyviewerStyle.Key4, ["TotalLabel"] = "donor-label"
        }.ToString();
        string SetUp(string name)
        {
            string root = workspace.CreateCase(name);
            Directory.CreateDirectory(Path.Combine(root, "config", "profiles"));
            File.WriteAllText(Path.Combine(root, "config", "settings.json"), inline);
            return Path.Combine(root, "config");
        }

        // LoadSettingsProfiles starts just after Unity's native flat-JSON reader. Populate
        // the inline fields from disk each time; never carry a migrated model into a retry.
        KeyViewer LoadInline(string config)
        {
            string raw = File.ReadAllText(Path.Combine(config, "settings.json"));
            var viewer = MasterViewer("Default", JObject.Parse(raw).Value<int>("Version"));
            JsonConvert.PopulateObject(raw, KeyViewer.Settings.Data);
            return viewer;
        }

        string donor = SetUp("successful-split");
        var split = Method(typeof(KeyViewer), "MigrateV2toV3");
        var donorViewer = LoadInline(donor);
        Check((bool)split.Invoke(donorViewer, null)!, "the real v2 split produces its v3 checkpoint");
        byte[] checkpoint = File.ReadAllBytes(Path.Combine(donor, "profiles", "Default.json"));
        var generated = JObject.Parse(Encoding.UTF8.GetString(checkpoint));
        Check((int)generated["Count"]![24]! == 17 && (int)generated["Count"]![20]! == 0,
            "the checkpoint includes the actual legacy foot-slot conversion");
        string existing = Path.Combine(donor, "profiles", "Existing.json");
        File.WriteAllBytes(existing, checkpoint);
        byte[] donorMeta = File.ReadAllBytes(Path.Combine(donor, "settings.json"));
        var saveAs = Method(typeof(KeyViewer), "SaveAsProfile").CreateDelegate<Func<string, bool>>(donorViewer);
        Check(!saveAs("Existing") && KeyViewer.Settings.CurrentProfile == "Default"
            && File.ReadAllBytes(existing).SequenceEqual(checkpoint) && File.ReadAllBytes(Path.Combine(donor, "settings.json")).SequenceEqual(donorMeta),
            "identical contents authorize v2 split recovery only; Save As still refuses an existing profile");

        string interrupted = SetUp("interrupted-split");
        string profile = Path.Combine(interrupted, "profiles", "Default.json");
        string meta = Path.Combine(interrupted, "settings.json");
        string stamps = Path.Combine(interrupted, "migration-stamps.json");
        File.WriteAllBytes(profile, checkpoint); // Process stopped after file publication, before meta or sidecar.
        long timestamp = File.GetLastWriteTimeUtc(profile).ToFileTimeUtc();
        var blocked = LoadInline(interrupted);
        using (File.OpenRead(meta)) RunProfileStartup(blocked);
        blocked.SaveSettings();
        Check(KeyViewer.Settings.Version == 2 && File.ReadAllText(meta) == inline
            && File.ReadAllBytes(profile).SequenceEqual(checkpoint) && !File.Exists(stamps),
            "a metadata lock during resume cannot remove, rewrite or claim the existing split result");
        blocked = LoadInline(interrupted);
        using (File.Open(profile, FileMode.Open, FileAccess.Read, FileShare.None)) RunProfileStartup(blocked);
        Check(KeyViewer.Settings.Version == 2 && File.ReadAllText(meta) == inline
            && File.ReadAllBytes(profile).SequenceEqual(checkpoint) && !File.Exists(stamps),
            "an unreadable split result cannot authorize metadata migration");

        var resumed = LoadInline(interrupted);
        using (File.OpenRead(profile))
            Check((bool)split.Invoke(resumed, null)!,
                "restart accepts the exact migration output even when it can only read the profile");
        Check(File.GetLastWriteTimeUtc(profile).ToFileTimeUtc() == timestamp && File.ReadAllBytes(profile).SequenceEqual(checkpoint)
            && JObject.Parse(File.ReadAllText(meta)).Value<int>("Version") == 3,
            "resume publishes the missing metadata without replacing the checkpoint");
        RunProfileStartup(resumed);
        var final = JObject.Parse(File.ReadAllText(profile));
        Check(KeyViewer.Settings.Version == 6 && JObject.Parse(File.ReadAllText(meta)).Value<int>("Version") == 6
            && KeyViewer.Settings.Data.Count[24] == 17 && (int)final["Count"]![24]! == 17
            && (int)final["Count"]![0]! == 41 && final.Value<string>("TotalLabel") == "donor-label",
            "the remaining startup migrations complete without applying the split twice");

        string different = SetUp("conflicting-split");
        profile = Path.Combine(different, "profiles", "Default.json");
        meta = Path.Combine(different, "settings.json");
        string other = Encoding.UTF8.GetString(checkpoint).Replace("donor-label", "other-label", StringComparison.Ordinal);
        File.WriteAllText(profile, other);
        File.SetLastWriteTimeUtc(profile, DateTime.FromFileTimeUtc(timestamp));
        Check(new FileInfo(profile).Length == checkpoint.Length && other.Contains("other-label", StringComparison.Ordinal),
            "the conflicting profile differs only in the label, with the same counts, byte length and timestamp");
        blocked = LoadInline(different);
        RunProfileStartup(blocked);
        blocked.SaveSettings();
        Check(KeyViewer.Settings.Version == 2 && File.ReadAllText(meta) == inline && File.ReadAllText(profile) == other
            && !File.Exists(Path.Combine(different, "migration-stamps.json")),
            "a different same-name profile is never reused, overwritten, stamped or removed");
    }

    private static void LockedPresetProfile(string work)
    {
        Type type = typeof(KeyViewer);
        var node = new FmNode { Id = 91, KeyBind = "Z", CustomText = "saved label", Count = 32 };
        var original = new ProfileData { Enabled = false, CustomNodes = new List<FmNode> { node }, CustomNodeNextId = 92 };
        var viewer = NewFullAuditEditorViewer(original);
        KeyViewer.instance = viewer;
        KeyViewer.Settings.CurrentProfile = "Canvas";
        string[] names = KeyViewer.Settings.ProfileNames = new[] { "Canvas" };
        KeyViewer.Settings.Language = "en";
        foreach (string fieldName in new[] { "editorClipboard", "customGhostStates" })
        {
            var field = type.GetField(fieldName, Hidden)!;
            field.SetValue(viewer, Activator.CreateInstance(field.FieldType));
        }
        void Command(string name, params object[] args) => Method(type, name).Invoke(viewer, args);
        Method(type, "EnsureSettingsArrays").Invoke(null, null);
        original.key12Text[0] = "preset source";
        original.Count[0] = 8;
        Command("RecalculateCustomTotalCount");
        viewer.SaveSettings();
        Command("SeedEditorHistoryBaseline");
        Command("EditorApplyCanvasSelection", node, false, false);
        Command("EditorCopySelection");
        node.CustomText = "pending label";
        Command("PushEditorHistory", false);
        var history = type.GetField("editorHistory", Hidden)!.GetValue(viewer)!;
        bool CanUndo() => (bool)history.GetType().GetProperty("CanUndo", Hidden)!.GetValue(history)!;
        Check(CanUndo(), "the original canvas has a real unsaved undoable edit before the preset command");

        string config = Path.Combine(work, "config");
        string profiles = Path.Combine(config, "profiles");
        string active = Path.Combine(profiles, "Canvas.json");
        string meta = Path.Combine(config, "settings.json");
        string stamps = Path.Combine(config, "migration-stamps.json");
        byte[] oldActive = File.ReadAllBytes(active), oldMeta = File.ReadAllBytes(meta), oldStamps = File.ReadAllBytes(stamps);
        long oldMtime = File.GetLastWriteTimeUtc(active).ToFileTimeUtc();
        var nodesBefore = original.CustomNodesData;
        var groupsBefore = original.LayerGroupsData;
        using (File.OpenRead(meta)) Command("EditorApplyPreset", (int)KeyviewerStyle.Key12, true);
        Check(ReferenceEquals(KeyViewer.Settings.Data, original) && KeyViewer.Settings.CurrentProfile == "Canvas"
            && ReferenceEquals(KeyViewer.Settings.ProfileNames, names) && ReferenceEquals(original.CustomNodesData, nodesBefore)
            && ReferenceEquals(original.LayerGroupsData, groupsBefore) && node.CustomText == "pending label" && CanUndo(),
            "a rejected preset keeps the exact document, names, live edit and undo history");
        var clipboard = (List<FmNode>)type.GetField("editorClipboard", Hidden)!.GetValue(viewer)!;
        Check(clipboard.Count == 1 && ReferenceEquals(type.GetField("fmActiveNode", Hidden)!.GetValue(viewer), node)
            && !string.IsNullOrEmpty((string?)type.GetProperty("LastSaveError", Hidden)!.GetValue(viewer)),
            "preset failure retains clipboard and selection and reports the save error");
        Check(File.ReadAllBytes(active).SequenceEqual(oldActive) && File.GetLastWriteTimeUtc(active).ToFileTimeUtc() == oldMtime
            && File.ReadAllBytes(meta).SequenceEqual(oldMeta) && File.ReadAllBytes(stamps).SequenceEqual(oldStamps)
            && Directory.GetFiles(profiles).SequenceEqual(new[] { active }),
            "locked metadata leaves the original files and sidecar fingerprint intact and no orphan preset");
        NewStorageAuditViewer(); // Pending callbacks on a replaced component cannot publish profiles.
        try
        {
            Command("EditorApplyPreset", (int)KeyviewerStyle.Key12, true);
            Check(ReferenceEquals(KeyViewer.Settings.Data, original) && CanUndo()
                && File.ReadAllBytes(active).SequenceEqual(oldActive) && File.ReadAllBytes(meta).SequenceEqual(oldMeta)
                && File.ReadAllBytes(stamps).SequenceEqual(oldStamps) && Directory.GetFiles(profiles).SequenceEqual(new[] { active }),
                "a preset command from a replaced viewer cannot publish or switch the shared document");
        }
        finally { KeyViewer.instance = viewer; }
        using (File.OpenRead(active)) Command("EditorApplyPreset", (int)KeyviewerStyle.Key12, true);
        Check(ReferenceEquals(KeyViewer.Settings.Data, original) && CanUndo() && File.ReadAllBytes(active).SequenceEqual(oldActive)
            && File.ReadAllBytes(meta).SequenceEqual(oldMeta) && File.ReadAllBytes(stamps).SequenceEqual(oldStamps)
            && Directory.GetFiles(profiles).SequenceEqual(new[] { active }),
            "failure to flush the outgoing canvas also preserves both files and the edit timeline");
        Command("EditorUndo");
        Check(original.CustomNodes.Single().CustomText == "saved label", "undo after the failed switch restores the previous edit");
        Command("EditorRedo");
        Check(original.CustomNodes.Single().CustomText == "pending label", "redo after the failed switch restores the pending edit");

        original.CustomNodes.Single().CustomText = "latest outgoing";
        Command("EditorApplyPreset", (int)KeyviewerStyle.Key12, true);
        string selected = KeyViewer.Settings.CurrentProfile;
        var current = JObject.Parse(File.ReadAllText(Path.Combine(profiles, selected + ".json")));
        string baseName = "12K-" + I18n.Tr("fm_presets");
        Check(selected == baseName && KeyViewer.Settings.ProfileNames.SequenceEqual(new[] { "Canvas", selected })
            && !ReferenceEquals(KeyViewer.Settings.Data, original) && !CanUndo() && clipboard.Count == 0
            && type.GetProperty("LastSaveError", Hidden)!.GetValue(viewer) == null,
            $"retry uses original preset and resets editor state. selected={selected}; expected={baseName}; names={string.Join(",", KeyViewer.Settings.ProfileNames)}; same={ReferenceEquals(KeyViewer.Settings.Data, original)}; undo={CanUndo()}; clipboard={clipboard.Count}; error={type.GetProperty("LastSaveError", Hidden)!.GetValue(viewer)}");
        Check(JObject.Parse(File.ReadAllText(meta)).Value<string>("CurrentProfile") == selected
            && (string?)JObject.Parse(File.ReadAllText(active))["CustomNodes"]![0]!["CustomText"] == "latest outgoing"
            && (string?)current["CustomNodes"]![0]!["CustomText"] == "preset source"
            && (int)current["CustomNodes"]![0]!["Count"]! == 8 && current.Value<int>("TotalCount") == 8
            && JObject.Parse(File.ReadAllText(stamps))[selected] != null,
            "a successful preset commits both documents, the selected name, counts and migration stamp");

        string orphan = Path.Combine(profiles, baseName + " 2.json");
        const string unrelated = """{"DataVersion":6,"Count":[57]}""";
        File.WriteAllText(orphan, unrelated);
        Command("EditorApplyPreset", (int)KeyviewerStyle.Key12, true);
        Check(KeyViewer.Settings.CurrentProfile == baseName + " 3" && File.ReadAllText(orphan) == unrelated,
            "a preset name already used only on disk is skipped without replacing the other file");

        string backup = Path.Combine(work, "previous-canvas.bak");
        File.WriteAllBytes(backup, oldActive);
        Method(type, "RollbackProfileWrite").Invoke(null, new object[] { orphan, "our outgoing write", backup });
        Check(File.ReadAllText(orphan) == unrelated && File.ReadAllBytes(backup).SequenceEqual(oldActive),
            "rollback preserves a concurrent replacement and retains the original backup for recovery");
    }
}
