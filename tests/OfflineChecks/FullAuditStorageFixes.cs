using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static partial class Program
{
    private static void FullAuditStorageFixes()
    {
        using var work = new StorageAuditWorkspace();
        ImageClipRefusals(work.CreateCase("image-clips"));
        ExportResourceBoundaries(work.CreateCase("export"));
        LegacyPackageRecovery(work.CreateCase("legacy-package"));
        PanelMigrationInterruption(work.CreateCase("migration"));
    }

    private static void ImageClipRefusals(string work)
    {
        var loader = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.Util.KvImageLoader", true)!;
        var clips = (System.Collections.IDictionary)loader.GetField("clips", Hidden)!.GetValue(null)!;
        var load = Method(loader, "LoadClip");
        var prune = Method(loader, "PruneImageClips");
        var folder = Directory.CreateDirectory(Path.Combine(work, "CustomImages"));
        var path = Path.Combine(folder.FullName, "button.svg");
        File.WriteAllText(path, "");
        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Check(load.Invoke(null, new object[] { path }) == null && !clips.Contains(path),
                "a file lock allows a retry without changing the image timestamp or length");
        }
        load.Invoke(null, new object[] { path });
        Check(clips.Contains(path), "an empty clip is examined again after unlock and cached as invalid");
        var nodes = new List<FmNode> { new() { NodeType = 3, KeyBind = "A", ImagePathRelease = "button.svg" } };
        prune.Invoke(null, new object[] { nodes });
        Check(clips.Contains(path), "a release-only animation retains its cache entry across an editor rebuild");
        nodes.Clear();
        prune.Invoke(null, new object[] { nodes });
        Check(!clips.Contains(path), "deleting the last referencing key releases the cached refusal");
    }

    private sealed class StorageAuditWorkspace : IDisposable
    {
        private readonly DirectoryInfo directory = Directory.CreateTempSubdirectory("jkv-storage-audit-");
        private readonly KeyViewerSettings previousSettings = KeyViewer.Settings;
        private readonly KeyViewer previousViewer = KeyViewer.instance;
        private readonly PropertyInfo loader = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        private readonly object? previousLoader = Loader.Instance;

        public string CreateCase(string name)
        {
            string path = Directory.CreateDirectory(Path.Combine(directory.FullName, name)).FullName;
            loader.SetValue(null, new OfflineLoader(path));
            return path;
        }

        public void Dispose()
        {
            loader.SetValue(null, previousLoader);
            KeyViewer.Settings = previousSettings;
            KeyViewer.instance = previousViewer;
            directory.Delete(recursive: true);
        }
    }

    private static KeyViewer NewStorageAuditViewer()
    {
        Type type = typeof(KeyViewer);
        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(type);
        FieldInfo presses = type.GetField("customGroupPresses", Hidden)!;
        presses.SetValue(viewer, Activator.CreateInstance(presses.FieldType));
        KeyViewer.instance = viewer;
        return viewer;
    }

    private static void FinishStorageAuditPackageJob(KeyViewer viewer)
    {
        Type type = typeof(KeyViewer);
        object job = type.GetField("packageJob", Hidden)!.GetValue(viewer)
            ?? throw new InvalidOperationException("Package job did not start");
        PropertyInfo completed = job.GetType().GetProperty("IsCompleted")!;
        if (!SpinWait.SpinUntil(() => (bool)completed.GetValue(job)!, TimeSpan.FromSeconds(10)))
            throw new TimeoutException("Package worker did not finish");
        Method(type, "PumpPackageJob").Invoke(viewer, null);
    }

    private static void ExportResourceBoundaries(string work)
    {
        Type type = typeof(KeyViewer);
        var viewer = NewStorageAuditViewer();
        KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = "Other" };
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string images = Directory.CreateDirectory(Path.Combine(work, "CustomImages")).FullName;
        string nested = Directory.CreateDirectory(Path.Combine(images, "art")).FullName;
        string fonts = Directory.CreateDirectory(Path.Combine(work, "CustomFont")).FullName;
        File.WriteAllText(Path.Combine(nested, "button.png"), "approved image bytes");
        File.WriteAllText(Path.Combine(nested, "press.gif"), "press frames");
        File.WriteAllText(Path.Combine(nested, "release.svg"), "release frames");
        File.WriteAllText(Path.Combine(fonts, "Example.otf"), "approved font bytes");
        File.WriteAllText(Path.Combine(work, "cwd-only.png"), "working-directory fixture");
        string archivePath = Path.Combine(work, "Packages", "Portable.jkv");
        string profilePath = Path.Combine(profiles, "Portable.json");
        var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
        var begin = Method(type, "BeginPackageExportCore").CreateDelegate<Action<string, float, int, int>>(viewer);
        void Export(ProfileData profile)
        {
            profile.SyncListsToArrays();
            string json = JsonConvert.SerializeObject(profile, serializer);
            File.WriteAllText(profilePath, json);
            begin("Portable", 1920, 1920, 1080);
            FinishStorageAuditPackageJob(viewer);
            Check(File.ReadAllText(profilePath) == json, "resource filtering preserves the live profile on disk");
        }

        var settings = new ProfileData { DataVersion = 6, FontName = "Custom: Example", OutlineImagePath = "missing.png" };
        settings.CustomNodes.Add(new FmNode { Id = 1, NodeType = 3, ImagePath = "art/button.png", ImagePathPressed = "cwd-only.png",
            ImagePathPress = "art/press.gif", ImagePathRelease = "art/release.svg" });
        string previousWorkingDirectory = Environment.CurrentDirectory;
        try
        {
            Environment.CurrentDirectory = work;
            Export(settings);
        }
        finally { Environment.CurrentDirectory = previousWorkingDirectory; }
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            ProfileData exported = new ProfileData();
            JsonConvert.PopulateObject(ReadStorageAuditEntry(archive, "settings.json"), exported, serializer);
            exported.SyncArraysFromLists();
            FmNode node = exported.CustomNodes.Single();
            Check(node.ImagePathPress == "press.gif" && node.ImagePathRelease == "release.svg"
                && ReadStorageAuditEntry(archive, "assets/press.gif") == "press frames"
                && ReadStorageAuditEntry(archive, "assets/release.svg") == "release frames",
                "image key transitions survive the full export and profile reload");
            Check(node.ImagePath == "button.png" && ReadStorageAuditEntry(archive, "assets/button.png") == "approved image bytes"
                && ReadStorageAuditEntry(archive, "fonts/Example.otf") == "approved font bytes",
                "export bundles legitimate nested images and CustomFont files");
            Check(node.ImagePathPressed == "" && exported.OutlineImagePath == "" && archive.GetEntry("assets/cwd-only.png") == null,
                "export omits missing references and ignores the runtime's working-directory fallback");
        }

        string target = Directory.CreateDirectory(Path.Combine(work, "receiver")).FullName;
        using (var prepared = (IDisposable)Method(type, "PreparePackageImport").Invoke(null,
            new object[] { archivePath, target, CancellationToken.None })!)
        {
            var profile = (ProfileData)prepared.GetType().GetField("Data")!.GetValue(prepared)!;
            var transaction = prepared.GetType().GetField("Transaction")!.GetValue(prepared)!;
            transaction.GetType().GetMethod("CommitFiles")!.Invoke(transaction, null);
            var image = profile.CustomNodes.Single();
            Check(File.ReadAllText(Path.Combine(target, "CustomImages", image.ImagePathPress)) == "press frames"
                && File.ReadAllText(Path.Combine(target, "CustomImages", image.ImagePathRelease)) == "release frames",
                "package import installs both animation files at the paths used by the imported key");
        }

        var import = Method(type, "ImportStateImage").CreateDelegate<Func<string, string>>();
        string other = Path.Combine(work, "press.gif");
        File.WriteAllText(other, "different state");
        Check(import(Path.Combine(nested, "press.gif")) == "press.gif" && import(other) == "press-2.gif"
            && import(other) == "press-2.gif" && File.ReadAllText(Path.Combine(images, "press.gif")) == "press frames"
            && File.ReadAllText(Path.Combine(images, "press-2.gif")) == "different state",
            "image import keeps different same-name states separate and reuses identical copies on retry");

        var safePath = Method(type, "GetSafePackageTargetPath").CreateDelegate<Func<string, string, string>>();
        bool outsideRejected = false;
        try { safePath(images, Path.Combine(work, "cwd-only.png")); }
        catch (InvalidDataException) { outsideRejected = true; }
        Check(outsideRejected, "resource containment rejects a canonical path outside the resource root");

        string fontLink = Path.Combine(fonts, "Linked.otf");
        string artLink = Path.Combine(images, "linked-art");
        try
        {
            File.CreateSymbolicLink(fontLink, Path.Combine(fonts, "Example.otf"));
            Directory.CreateSymbolicLink(artLink, nested);
        }
        catch (IOException e) when (OperatingSystem.IsWindows() && (e.HResult & 0xffff) == 1314)
        {
            Console.WriteLine("[SKIP] export reparse check: Windows did not grant symlink creation privilege");
            return;
        }
        settings.FontName = "Custom: Linked";
        settings.CustomNodes.Single().ImagePath = "linked-art/button.png";
        settings.CustomNodes.Single().ImagePathPressed = "";
        settings.CustomNodes.Single().ImagePathPress = "";
        settings.CustomNodes.Single().ImagePathRelease = "";
        Export(settings);
        using (var archive = ZipFile.OpenRead(archivePath))
        {
            Check(archive.Entries.Count == 2 && JObject.Parse(ReadStorageAuditEntry(archive, "settings.json"))
                ["CustomNodes"]![0]!["ImagePath"]!.Value<string>() == "",
                "export omits linked images and fonts and still publishes a settings-only package");
        }

        var prepare = Method(type, "PreparePackageExport");
        settings.FontName = "";
        settings.CustomNodes.Single().ImagePath = "art/button.png";
        settings.SyncListsToArrays();
        File.WriteAllText(profilePath, JsonConvert.SerializeObject(settings, serializer));
        object plan = prepare.Invoke(viewer, new object[] { "Portable", 1920f, 1920, 1080 })!;
        string original = Path.Combine(nested, "button.png");
        string relocated = Path.Combine(nested, "replacement.png");
        File.Move(original, relocated);
        File.CreateSymbolicLink(original, relocated);
        byte[] archiveBefore = File.ReadAllBytes(archivePath);
        bool workerRejected = false;
        try
        {
            using var result = (IDisposable)Method(type, "WritePackageArchive")
                .Invoke(null, new[] { plan, CancellationToken.None })!;
        }
        catch (TargetInvocationException e) when (e.InnerException is InvalidDataException) { workerRejected = true; }
        Check(workerRejected && File.ReadAllBytes(archivePath).SequenceEqual(archiveBefore)
            && !Directory.EnumerateFiles(Path.GetDirectoryName(archivePath)!, "*.tmp").Any(),
            "worker rechecks an image converted to a link and preserves the previous package");
    }

    private static string ReadStorageAuditEntry(ZipArchive archive, string name)
    {
        using var reader = new StreamReader(archive.GetEntry(name)!.Open());
        return reader.ReadToEnd();
    }

    private static void LegacyPackageRecovery(string work)
    {
        Type type = typeof(KeyViewer);
        var viewer = NewStorageAuditViewer();
        FieldInfo pending = type.GetField("pendingPackageMigration", Hidden)!;
        FieldInfo choiceField = type.GetField("migrationCopyChoice", Hidden)!;
        Type choiceType = choiceField.FieldType;
        string packages = Directory.CreateDirectory(Path.Combine(work, "Packages")).FullName;
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string source = Path.Combine(packages, "Legacy.jkv");
        string staged = Path.Combine(work, ".jkv-staging");
        string image = Path.Combine(work, "CustomImages", "button.png");
        string font = Path.Combine(work, "CustomFont", "Example.ttf");
        string originalProfile = Path.Combine(profiles, "Original.json");
        var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
        var live = new ProfileData { Enabled = false, DataVersion = 6, NodeDefaultsVersion = 1 };
        live.Count[0] = 53;
        KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = "Original", ProfileNames = new[] { "Original" }, Data = live };
        string originalJson = JsonConvert.SerializeObject(live, serializer);
        File.WriteAllText(originalProfile, originalJson);

        var legacy = new ProfileData { Enabled = false, KeyViewerStyle = KeyviewerStyle.Custom,
            FootKeyViewerStyle = FootKeyviewerStyle.Key4, FontName = "Custom: Example" };
        legacy.Count[20] = 23;
        legacy.Count[24] = 81;
        legacy.FullKpsPosition.y = .3f;
        legacy.FullTotalPosition.y = .4f;
        legacy.CustomNodes.Add(new FmNode { Id = 1, NodeType = 3, X = 160f, Y = 80f,
            Width = 60f, Height = 40f, ImagePath = "button.png" });
        legacy.SyncListsToArrays();
        JObject legacyJson = JObject.Parse(JsonConvert.SerializeObject(legacy, serializer));
        foreach (string key in new[] { "DataVersion", "NodeDefaultsVersion", "FootSlotsMigrationDeferred" }) legacyJson.Remove(key);

        void CreatePackage(string version, string imageContents)
        {
            File.Delete(source);
            using var archive = ZipFile.Open(source, ZipArchiveMode.Create);
            void Add(string entry, string contents)
            {
                using var writer = new StreamWriter(archive.CreateEntry(entry).Open());
                writer.Write(contents);
            }
            Add("settings.json", legacyJson.ToString());
            Add("package.json", JsonConvert.SerializeObject(new KvPackageInfo { Name = "Legacy layout", ModVersion = version,
                CanvasWidth = 1920f, ScreenWidth = 1920, ScreenHeight = 1080 }));
            Add("assets/button.png", imageContents);
            Add("fonts/Example.ttf", "fixture font bytes");
        }

        var begin = Method(type, "BeginPackageImport").CreateDelegate<Action<string>>(viewer);
        void Open()
        {
            begin("Legacy");
            FinishStorageAuditPackageJob(viewer);
        }

        CreatePackage("1.7.2.0", "fixture bitmap bytes");
        Open();
        object question = pending.GetValue(viewer) ?? throw new InvalidOperationException("No choice for the 1.7.2 package");
        Check(Convert.ToInt32(choiceField.GetValue(viewer)) == 0 && !Directory.Exists(staged)
            && File.ReadAllText(originalProfile) == originalJson,
            "normal 1.7.2 import prompts before staging and defaults to preserving both conventions");
        Method(type, "DismissProfileMigrationChoice").Invoke(viewer, null);
        Check(pending.GetValue(viewer) == null && !File.Exists(image) && !File.Exists(font),
            "dismissing the package choice leaves the original and resources alone");

        Open();
        CreatePackage("1.7.2.0", "different fixture bitmap bytes");
        Method(type, "ResolveProfileMigration").Invoke(viewer, new[] { Enum.ToObject(choiceType, 0) });
        FinishStorageAuditPackageJob(viewer);
        string message = (string)type.GetField("packageMessage", Hidden)!.GetValue(viewer)!;
        Check(message.Contains(I18n.Tr("pkg_source_changed"), StringComparison.Ordinal) && !Directory.Exists(staged)
            && !File.Exists(image) && File.ReadAllText(originalProfile) == originalJson,
            "confirmation rejects a package whose resources changed while the choice was open");

        CreatePackage("1.7.1.0", "fixture bitmap bytes");
        Open();
        Check(pending.GetValue(viewer) == null && !Directory.Exists(staged) && !File.Exists(image),
            "unknown package provenance still blocks staging and does not offer automatic conversion");

        CreatePackage("1.7.2.0", "fixture bitmap bytes");
        Open();
        question = pending.GetValue(viewer)!;
        byte[] identity = (byte[])question.GetType().GetField("Identity")!.GetValue(question)!;
        object Prepare(int choice) => Method(type, "PreparePackageImportCore").Invoke(null,
            new[] { source, work, CancellationToken.None, Enum.ToObject(choiceType, choice), identity })!;
        ProfileData DataOf(object prepared) => (ProfileData)prepared.GetType().GetField("Data")!.GetValue(prepared)!;

        using (var converted = (IDisposable)Prepare(2))
        {
            ProfileData selected = DataOf(converted);
            Check(NearStorageAuditValue(selected.FullKpsPosition.y, .7f) && selected.Count[24] == 81,
                "explicit v5 Y conversion leaves already-current foot slots in place");
        }
        using (var converted = (IDisposable)Prepare(1))
        {
            ProfileData selected = DataOf(converted);
            Check(NearStorageAuditValue(selected.FullKpsPosition.y, .3f) && selected.Count[24] == 23,
                "explicit pre-v4 foot conversion leaves already-current Y in place");
        }

        byte[] archiveBefore = File.ReadAllBytes(source);
        using (var prepared = (IDisposable)Prepare(0))
        {
            Check(!File.Exists(image) && !File.Exists(font) && DataOf(prepared).DataVersion == 6,
                "confirmed legacy package stages its resources and seals its migration choices before publication");
            Method(type, "ApplyPackageImport").Invoke(viewer, new object[] { "Legacy", prepared, 1440f });
        }
        ProfileData active = KeyViewer.Settings.Data;
        FmNode imported = active.CustomNodes.Single();
        Check(KeyViewer.Settings.CurrentProfile == "Legacy layout" && active.Count[24] == 81
            && NearStorageAuditValue(active.FullKpsPosition.y, .3f) && NearStorageAuditValue(active.FullTotalPosition.y, .4f),
            "recovery activates a new profile with the chosen legacy counts and panel positions");
        Check(NearStorageAuditValue(imported.X, 120f) && imported.Y == 80f && imported.Width == 45f && imported.Height == 40f,
            "recovered profile applies package canvas scaling before saving the new layout");
        Check(File.ReadAllText(image) == "fixture bitmap bytes" && File.ReadAllText(font) == "fixture font bytes"
            && archiveBefore.SequenceEqual(File.ReadAllBytes(source)) && File.ReadAllText(originalProfile) == originalJson
            && !Directory.EnumerateFileSystemEntries(staged).Any(),
            "legacy import installs images and fonts, preserves the ZIP and existing profile, and clears staging");
    }

    private static bool NearStorageAuditValue(float value, float expected) => Math.Abs(value - expected) < .00001f;

    private static void PanelMigrationInterruption(string work)
    {
        Type type = typeof(KeyViewer);
        var viewer = NewStorageAuditViewer();
        string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
        string active = Path.Combine(profiles, "PrePanels.json");
        string meta = Path.Combine(work, "config", "settings.json");
        KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = "PrePanels", Version = 4, ProfileNames = new[] { "PrePanels" } };
        File.WriteAllText(active, "{\"DataVersion\":4,\"Count\":[41]}");
        var defaults = new ProfileData();
        var load = Method(type, "LoadProfileFromMeta").CreateDelegate<Action>(viewer);
        load();
        Directory.CreateDirectory(meta);
        Method(type, "MigrateV4toV5").Invoke(viewer, null);
        JObject interrupted = JObject.Parse(File.ReadAllText(active));
        Check(KeyViewer.Settings.Version == 4 && interrupted["DataVersion"]!.Value<int>() == 6
            && NearStorageAuditValue(interrupted["FullKpsPosition"]!["y"]!.Value<float>(), defaults.FullKpsPosition.y),
            "failed v4-to-v5 metadata write leaves the newly materialized panel defaults stamped current");
        // The failed startup instance remains write-protected until the next launch.
        viewer = NewStorageAuditViewer();
        load = Method(type, "LoadProfileFromMeta").CreateDelegate<Action>(viewer);
        load();
        Check(KeyViewer.Settings.Data.Count[0] == 41 && KeyViewer.Settings.Data.FullKpsPosition.y == defaults.FullKpsPosition.y
            && KeyViewer.Settings.Data.FullTotalPosition.y == defaults.FullTotalPosition.y,
            "reloading the interrupted profile retains both new panel defaults");
        Directory.Delete(meta);

        string kpsOnly = Path.Combine(profiles, "OnlyKps.json");
        string totalOnly = Path.Combine(profiles, "OnlyTotal.json");
        const string partial = "{\"Count\":[13],\"DataVersion\":5,\"FullKpsPosition\":{\"x\":0.25,\"y\":0.2}}";
        const string otherPartial = "{\"Count\":[19],\"DataVersion\":5,\"FullTotalPosition\":{\"x\":0.4,\"y\":0.3}}";
        string missingY = Path.Combine(profiles, "MissingY.json");
        File.WriteAllText(kpsOnly, partial);
        File.WriteAllText(totalOnly, otherPartial);
        File.WriteAllText(missingY, "{\"Count\":[17],\"DataVersion\":5,\"FullKpsPosition\":{\"x\":0.25}}");
        KeyViewer.Settings.ProfileNames = new[] { "PrePanels", "OnlyKps", "OnlyTotal", "MissingY" };
        Method(type, "MigrateV5toV6").Invoke(viewer, new object[] { 5 });
        var read = Method(type, "ReadProfileDocument").CreateDelegate<Func<string, ProfileData>>();
        ProfileData kps = read(File.ReadAllText(kpsOnly));
        ProfileData total = read(File.ReadAllText(totalOnly));
        Check(kps.DataVersion == 6 && NearStorageAuditValue(kps.FullKpsPosition.y, .8f)
            && kps.FullTotalPosition.y == defaults.FullTotalPosition.y,
            "v5 batch flips the stored KPS Y without flipping a default-only Total Y");
        Check(total.DataVersion == 6 && NearStorageAuditValue(total.FullTotalPosition.y, .7f)
            && total.FullKpsPosition.y == defaults.FullKpsPosition.y,
            "v5 batch finds a Total-only document and preserves the default KPS Y");
        ProfileData missing = read(File.ReadAllText(missingY));
        Check(missing.DataVersion == 6 && missing.FullKpsPosition.x == .25f
            && missing.FullKpsPosition.y == defaults.FullKpsPosition.y,
            "v5 batch keeps a stored X and supplies the current default for missing Y");

        string early = Path.Combine(profiles, "BeforePanels.json");
        File.WriteAllText(early, "{\"Count\":[31],\"DataVersion\":3}");
        KeyViewer.Settings.ProfileNames = new[] { "PrePanels", "BeforePanels" };
        bool migrated = (bool)Method(type, "MigrateAllProfileFiles").Invoke(viewer, null)!;
        KeyViewer.Settings.CurrentProfile = "BeforePanels";
        load();
        Check(migrated && KeyViewer.Settings.Data.DataVersion == 6 && KeyViewer.Settings.Data.Count[0] == 31
            && KeyViewer.Settings.Data.FullKpsPosition.y == defaults.FullKpsPosition.y
            && KeyViewer.Settings.Data.FullTotalPosition.y == defaults.FullTotalPosition.y,
            "earlier foot batch stamps newly materialized panel defaults before a subsequent reload");
    }
}
