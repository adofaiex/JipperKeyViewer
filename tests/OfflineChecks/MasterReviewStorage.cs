using System.IO.Compression;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static partial class Program
{
    private static void MasterReviewStorage()
    {
        using var workspace = new StorageAuditWorkspace();
        MasterSplitMigration(workspace.CreateCase("inline-collision"));
        MasterBatchMigration(workspace.CreateCase("batch-v3"), 3);
        MasterBatchMigration(workspace.CreateCase("batch-v5"), 5);
        MasterDeferredProfile(workspace.CreateCase("choice-v3"), 3);
        MasterDeferredProfile(workspace.CreateCase("choice-v5"), 5);
        MasterSaveAs(workspace.CreateCase("save-as"));
        MasterPackageLimits(workspace.CreateCase("package-limits"));
        MasterPackageFont(workspace.CreateCase("package-font"));
        MasterDmNoteMaskRoundTrip(workspace);
        MasterDmNote(workspace.CreateCase("dmnote"));
        MasterDmNoteGroupLimits(workspace.CreateCase("dmnote-limits"));
    }

    private static KeyViewer MasterViewer(string current, int version, params string[] profiles)
    {
        KeyViewer.Settings = new KeyViewerSettings
        {
            Version = version, CurrentProfile = current, ProfileNames = profiles,
            Data = new ProfileData { Enabled = false }
        };
        return NewStorageAuditViewer();
    }

    private static void RunProfileStartup(KeyViewer viewer)
        => Method(typeof(KeyViewer), "LoadSettingsProfiles").Invoke(viewer, null);

    private static void MasterSplitMigration(string work)
    {
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string meta = Path.Combine(work, "config", "settings.json");
        string profile = Path.Combine(profiles, "Default.json");
        const string inline = """{"Version":2,"Count":[41]}""";
        const string collision = """{"DataVersion":6,"Count":[7]}""";
        File.WriteAllText(meta, inline);
        File.WriteAllText(profile, collision);
        KeyViewer Start()
        {
            var viewer = MasterViewer("Default", 2, "Default");
            KeyViewer.Settings.Data.Count[0] = 41;
            RunProfileStartup(viewer);
            return viewer;
        }

        Check(AuditCalls(typeof(KeyViewer), "LoadSettings", "LoadSettingsProfiles"),
            "the Unity settings loader runs the tested startup migration chain");
        KeyViewer failed = Start();
        Check(KeyViewer.Settings.Version == 2 && KeyViewer.Settings.Data.Count[0] == 41,
            "a v2 split conflict stops before the existing profile is loaded or the meta gate advances");
        KeyViewer.Settings.Data.Count[0] = 999;
        failed.SaveSettings();
        Check(File.ReadAllText(meta) == inline && File.ReadAllText(profile) == collision,
            "autosave after the conflict preserves both the inline v2 document and the user's existing file");
        string preserved = Path.Combine(profiles, "Previous.json");
        File.Move(profile, preserved);
        using (File.Open(meta, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            failed = Start();
            Check(KeyViewer.Settings.Version == 2 && !File.Exists(profile),
                "a v2 split whose metadata cannot commit rolls back only its newly created profile");
        }
        failed.SaveSettings();
        Check(File.ReadAllText(meta) == inline && !File.Exists(profile),
            "unlocking the metadata does not let the failed instance autosave");
        Start();
        Check(JObject.Parse(File.ReadAllText(meta)).Value<int>("Version") == 6
            && ReadFirstCount(profile) == 41 && File.ReadAllText(preserved) == collision,
            "the next launch migrates the original inline count and leaves the other profile intact");
    }

    private static void MasterBatchMigration(string work, int version)
    {
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string meta = Path.Combine(work, "config", "settings.json");
        string active = Path.Combine(profiles, "Active.json");
        string other = Path.Combine(profiles, "Other.json");
        string header = new JObject { ["Version"] = version, ["CurrentProfile"] = "Active",
            ["ProfileNames"] = new JArray("Active", "Other") }.ToString();
        int[] counts = new int[36];
        counts[20] = 23;
        string data = new JObject
        {
            ["DataVersion"] = version, ["Count"] = JArray.FromObject(counts),
            ["FootKeyViewerStyle"] = (int)FootKeyviewerStyle.Key4, ["FullKpsPosition"] = new JObject { ["y"] = .25f }
        }.ToString();
        File.WriteAllText(meta, header);
        File.WriteAllText(active, data);
        File.WriteAllText(other, data);
        var viewer = MasterViewer("Active", version, "Active", "Other");
        using (File.Open(other, FileMode.Open, FileAccess.Read, FileShare.None)) RunProfileStartup(viewer);
        KeyViewer.Settings.Data.Count[0] = 123;
        viewer.SaveSettings();
        Check(KeyViewer.Settings.Version == version && File.ReadAllText(meta) == header
            && File.ReadAllText(other) == data && ReadFirstCount(active) == 0,
            $"an inaccessible inactive v{version} file stops later migrations and subsequent autosave");
        viewer = MasterViewer("Active", version, "Active", "Other");
        RunProfileStartup(viewer);
        var finished = JObject.Parse(File.ReadAllText(other));
        Check(finished.Value<int>("DataVersion") == 6 && NearStorageAuditValue((float)finished["FullKpsPosition"]!["y"]!, .75f)
            && (version != 3 || (int)finished["Count"]![24]! == 23)
            && JObject.Parse(File.ReadAllText(meta)).Value<int>("Version") == 6,
            $"an unlocked inactive v{version} file is retried and migrated exactly once before the gate advances");
        string stampPath = Path.Combine(work, "config", "migration-stamps.json");
        bool stampsExist = File.Exists(stampPath);
        var migrationStamps = stampsExist ? JObject.Parse(File.ReadAllText(stampPath)) : new JObject();
        var inactiveStamp = migrationStamps.GetValue("Other", StringComparison.OrdinalIgnoreCase) as JObject;
        Check(inactiveStamp != null, stampsExist
            ? "the inactive profile's migration stamp is present (" + string.Join(",", migrationStamps.Properties().Select(property => property.Name)) + ")"
            : "the inactive profile migration stamp file was created");
        if (inactiveStamp == null) return;
        var inactiveInfo = new FileInfo(other);
        Check(inactiveStamp.Value<long>("ProfileLength") == inactiveInfo.Length
            && inactiveStamp.Value<long>("ProfileMtimeFt") == inactiveInfo.LastWriteTimeUtc.ToFileTimeUtc()
            && inactiveStamp.Value<int>("DataVersion") == finished.Value<int>("DataVersion"),
            $"the inactive v{version} migration sidecar fingerprint matches the rewritten profile");
    }

    private static void MasterDeferredProfile(string work, int version)
    {
        Type type = typeof(KeyViewer);
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string meta = Path.Combine(work, "config", "settings.json");
        string active = Path.Combine(profiles, "Active.json"), known = Path.Combine(profiles, "Known.json");
        string unknown = Path.Combine(profiles, "Unknown.json");
        string[] names = { "Active", "Unknown", "Known" };
        File.WriteAllText(meta, new JObject { ["Version"] = version, ["CurrentProfile"] = "Active",
            ["ProfileNames"] = JArray.FromObject(names) }.ToString());
        string data = new JObject { ["DataVersion"] = version, ["Enabled"] = false, ["Count"] = new JArray(7),
            ["FullKpsPosition"] = new JObject { ["y"] = .2f } }.ToString();
        File.WriteAllText(active, data);
        File.WriteAllText(known, data);
        const string original = """{"Enabled":false,"Count":[43],"FullKpsPosition":{"y":0.25}}""";
        File.WriteAllText(unknown, original);

        var viewer = MasterViewer("Active", version, names);
        RunProfileStartup(viewer);
        KeyViewer.Settings.Data.Count[0] = 77;
        viewer.SaveSettings();
        Check(JObject.Parse(File.ReadAllText(meta)).Value<int>("Version") == 6 && ReadFirstCount(active) == 77
            && File.ReadAllText(unknown) == original,
            $"an unstamped inactive profile defers only itself during v{version} startup; active edits still save");
        var select = Method(type, "SwitchProfile").CreateDelegate<Func<string, bool>>(viewer);
        Check(select("Known") && NearStorageAuditValue(KeyViewer.Settings.Data.FullKpsPosition.y, .8f),
            $"the v{version} batch migrates other known profiles and allows switching to them");
        Check(!select("Unknown") && KeyViewer.Settings.CurrentProfile == "Known"
            && (string?)type.GetField("pendingMigrationProfile", Hidden)!.GetValue(viewer) == "Unknown",
            "selecting the deferred profile opens its own choice without replacing the active document");
        var choice = type.GetNestedType("ProfileMigrationChoice", System.Reflection.BindingFlags.NonPublic)!;
        Method(type, "ResolveProfileMigration").Invoke(viewer, new[] { Enum.Parse(choice, "LegacyPanelY") });
        string current = KeyViewer.Settings.CurrentProfile;
        var copy = JObject.Parse(File.ReadAllText(Path.Combine(profiles, current + ".json")));
        var stamps = JObject.Parse(File.ReadAllText(Path.Combine(work, "config", "migration-stamps.json")));
        Check(current.StartsWith("Unknown - migrated", StringComparison.Ordinal) && copy.Value<int>("DataVersion") == 6
            && NearStorageAuditValue((float)copy["FullKpsPosition"]!["y"]!, .75f) && (int)copy["Count"]![0]! == 43
            && File.ReadAllText(unknown) == original && !File.Exists(unknown + ".corrupt") && stamps["Unknown"] == null,
            "the explicit conversion activates a new copy, never flipping, stamping or backing up the original");
    }

    private static void MasterSaveAs(string work)
    {
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string meta = Path.Combine(work, "config", "settings.json");
        string copy = Path.Combine(profiles, "Copy.json");
        File.WriteAllText(meta, "{}");
        var viewer = MasterViewer("Old", 6, "Old");
        KeyViewer.Settings.Data.Count[0] = 92;
        var save = Method(typeof(KeyViewer), "SaveAsProfile").CreateDelegate<Func<string, bool>>(viewer);
        using (File.Open(meta, FileMode.Open, FileAccess.Read, FileShare.Read))
            Check(!save("Copy") && !File.Exists(copy) && KeyViewer.Settings.CurrentProfile == "Old"
                && KeyViewer.Settings.ProfileNames.SequenceEqual(new[] { "Old" }),
                "Save As rolls back its copy and in-memory identity when only the metadata commit fails");
        Check(!File.Exists(Path.Combine(work, "config", "migration-stamps.json")),
            "the rejected Save As does not publish a sidecar entry for a nonexistent copy");
        File.WriteAllText(copy, "another writer's file");
        Check(!save("Copy") && File.ReadAllText(copy) == "another writer's file",
            "Save As cannot overwrite or roll back a preexisting destination");
        string replaced = "the other writer has the same text in a different encoding";
        File.WriteAllText(copy, replaced, System.Text.Encoding.Unicode);
        Method(typeof(KeyViewer), "RollbackCreatedProfile").Invoke(null, new object[] { copy, replaced });
        Check(File.Exists(copy) && File.ReadAllText(copy) == replaced,
            "rollback leaves externally replaced bytes intact even when they decode to the same text");
        File.Move(copy, Path.Combine(profiles, "Unrelated.json"));
        Check(save("Copy") && ReadFirstCount(copy) == 92 && JObject.Parse(File.ReadAllText(meta)).Value<string>("CurrentProfile") == "Copy",
            "the same name succeeds after resolving the metadata failure");
    }

    private static void MasterPackageLimits(string work)
    {
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string source = Path.Combine(profiles, "Layout.json");
        string package = Path.Combine(work, "Packages", "Layout.jkv");
        var viewer = MasterViewer("Other", 6, "Other", "Layout");
        var begin = Method(typeof(KeyViewer), "BeginPackageExportCore").CreateDelegate<Action<string, float, int, int>>(viewer);
        var data = new ProfileData { DataVersion = 6 };
        void AddGroup(int i)
        {
            string id = "g" + i;
            data.LayerGroups.Add(new FmLayerGroup { Id = id, Name = id, Visible = true });
            data.CustomNodes.Add(new FmNode { Id = i, KeyBind = "A", GroupId = id });
        }
        void WriteProfile()
        {
            data.SyncListsToArrays();
            var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
            File.WriteAllText(source, JsonConvert.SerializeObject(data, serializer));
        }
        for (int i = 1; i <= 64; i++) AddGroup(i);
        WriteProfile();
        begin("Layout", 1920f, 1920, 1080);
        FinishStorageAuditPackageJob(viewer);
        byte[] previous = File.ReadAllBytes(package);
        using (var pending = (IDisposable)Method(typeof(KeyViewer), "PreparePackageImport")
            .Invoke(null, new object[] { package, work, CancellationToken.None })!)
            Check(((ProfileData)pending.GetType().GetField("Data")!.GetValue(pending)!).LayerGroups.Count == 64,
                "all 64 groups round-trip through the package writer and reader");
        AddGroup(65);
        WriteProfile();
        begin("Layout", 1920f, 1920, 1080);
        string error = (string)typeof(KeyViewer).GetField("packageMessage", Hidden)!.GetValue(viewer)!;
        Check(error.Contains("65") && error.Contains("64") && typeof(KeyViewer).GetField("packageJob", Hidden)!.GetValue(viewer) == null
            && previous.SequenceEqual(File.ReadAllBytes(package)) && data.CustomNodes.Count == 65,
            "export rejects 65 groups before starting a writer, preserving the old package and source layout");
    }

    private static void MasterPackageFont(string work)
    {
        string dir = Directory.CreateDirectory(Path.Combine(work, "Packages")).FullName;
        string source = Path.Combine(dir, "Old.jkv");
        Directory.CreateDirectory(Path.Combine(work, "config", "profiles"));
        var viewer = MasterViewer("Original", 6, "Original");
        void Create(string? name, params string[] fonts)
        {
            File.Delete(source);
            using var archive = ZipFile.Open(source, ZipArchiveMode.Create);
            void Write(string entryName, string value)
            {
                using var writer = new StreamWriter(archive.CreateEntry(entryName).Open());
                writer.Write(value);
            }
            var json = new JObject { ["Count"] = new JArray(8), ["FontIndex"] = 1, ["Enabled"] = false,
                ["FullKpsPosition"] = new JObject { ["y"] = .25f } };
            if (name != null) json["FontName"] = name;
            Write("settings.json", json.ToString());
            Write("package.json", """{"Name":"Font copy","ModVersion":"1.7.2.0"}""");
            foreach (string font in fonts) Write("fonts/" + font, "fixture font");
        }
        IDisposable Prepare()
        {
            using var question = (IDisposable)Method(typeof(KeyViewer), "PreparePackageImport")
                .Invoke(null, new object[] { source, work, CancellationToken.None })!;
            byte[] identity = (byte[])question.GetType().GetField("MigrationIdentity")!.GetValue(question)!;
            var choice = typeof(KeyViewer).GetField("migrationCopyChoice", Hidden)!.FieldType;
            return (IDisposable)Method(typeof(KeyViewer), "PreparePackageImportCore")
                .Invoke(null, new[] { source, work, CancellationToken.None, Enum.ToObject(choice, 0), identity })!;
        }
        static ProfileData Profile(IDisposable p) => (ProfileData)p.GetType().GetField("Data")!.GetValue(p)!;
        Create(null, "Selected.OTF");
        using (var pending = Prepare())
        {
            Check(Profile(pending).FontName == "Custom: Selected",
                "a 1.7.2 index-only package derives a portable selection from its one font");
            Method(typeof(KeyViewer), "ApplyPackageImport").Invoke(viewer, new object[] { "Old", pending, 1920f });
            string copy = Path.Combine(work, "config", "profiles", "Font copy.json");
            Check(File.Exists(Path.Combine(work, "CustomFont", "Selected.OTF"))
                && JObject.Parse(File.ReadAllText(copy)).Value<string>("FontName") == "Custom: Selected",
                "activation persists the donor font name rather than the receiver's catalogue index");
        }
        Create("Game font", "Selected.ttf");
        using (var pending = Prepare())
            Check(Profile(pending).FontName == "Game font", "an explicit font selection takes precedence");
        Create(null, "First.ttf", "Second.otf");
        using (var pending = Prepare())
            Check(string.IsNullOrEmpty(Profile(pending).FontName), "an ambiguous archive does not invent a font selection");
    }
}
