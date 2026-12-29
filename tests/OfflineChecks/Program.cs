using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Runtime.Loader;
using System.Security.Cryptography;
using System.Text.Json;
using JipperKeyViewer;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json;
using UnityEngine;

internal static partial class Program
{
    private const BindingFlags Hidden = BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.Instance;
    private static string root = "";
    private static int passed;

    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("Usage: OfflineChecks <repo-root> <smoke|input|rendering|editor|storage|package|all|bench-totals|bench-package>");
            return 2;
        }
        root = Path.GetFullPath(args[0]);
        AssemblyLoadContext.Default.Resolving += (context, name) =>
        {
            string path = Path.Combine(root, "libs", name.Name + ".dll");
            return File.Exists(path) ? context.LoadFromAssemblyPath(path) : null;
        };

        var suites = new Dictionary<string, Action>(StringComparer.Ordinal)
        {
            ["smoke"] = Smoke,
            ["input"] = Input,
            ["rendering"] = Rendering,
            ["editor"] = Editor,
            ["storage"] = Storage,
            ["package"] = Package,
        };
        try
        {
            if (args[1] == "bench-totals") { BenchTotals(); return 0; }
            if (args[1] == "bench-package") { BenchPackage(); return 0; }
            if (args[1] == "all")
                foreach (Action suite in suites.Values) suite();
            else if (suites.TryGetValue(args[1], out Action? run)) run();
            else throw new ArgumentException("Unknown suite: " + args[1]);
            Console.WriteLine($"[{args[1]}] {passed} passed, 0 failed");
            return passed > 0 ? 0 : 1;
        }
        catch (Exception e)
        {
            Console.Error.WriteLine($"[{args[1]}] {passed} passed, >=1 failed: {e}");
            return 1;
        }
    }

    private static void Check(bool ok, string what)
    {
        if (!ok) throw new InvalidOperationException(what);
        ++passed;
        Console.WriteLine("[PASS] " + what);
    }

    private static MethodInfo Method(Type type, string name) => type.GetMethod(name, Hidden)
        ?? throw new MissingMethodException(type.FullName, name);

    private static void Smoke()
    {
        var core = typeof(KeyViewer).Assembly;
        string coreFile = Path.Combine(root, "bin", "JipperKeyViewer.dll");
        Check(File.ReadAllBytes(core.Location).AsSpan().SequenceEqual(File.ReadAllBytes(coreFile)),
            "running against the freshly built Release core");
        using var info = JsonDocument.Parse(File.ReadAllText(Path.Combine(root, "JipperKeyViewer", "Info.json")));
        string version = info.RootElement.GetProperty("Version").GetString()!;
        Check(core.GetName().Version == Version.Parse(version.Split('-')[0] + ".0"), "core assembly version matches Info.json");

        var umm = Assembly.LoadFrom(Path.Combine(root, "bin", "JipperKeyViewer.Loader.UMM.dll"));
        var melon = Assembly.LoadFrom(Path.Combine(root, "bin", "JipperKeyViewer.Loader.Melon.dll"));
        Check(umm.GetName().Version == core.GetName().Version && melon.GetName().Version == core.GetName().Version,
            "UMM and Melon assembly versions match core");
        string entry = info.RootElement.GetProperty("EntryMethod").GetString()!;
        int sep = entry.LastIndexOf('.');
        Check(umm.GetType(entry[..sep], throwOnError: true)!.GetMethod(entry[(sep + 1)..]) is { IsStatic: true, ReturnType: var ret }
            && ret == typeof(bool), "UMM entry method matches Info.json");
        var melonInfo = melon.GetCustomAttributesData().Single(a => a.AttributeType.Name == "MelonInfoAttribute");
        Check(melonInfo.ConstructorArguments[2].Value as string == version, "MelonInfo version matches Info.json");

        using Stream shimResource = core.GetManifestResourceStream("JipperKeyViewer.TgtCompat.KeyViewer.dll")!;
        using var bytes = new MemoryStream();
        shimResource.CopyTo(bytes);
        var shim = Assembly.Load(bytes.ToArray());
        Check(shim.GetName().Name == "KeyViewer" && shim.GetType("KeyViewer.Core.Input.KeyInput")
            ?.GetMethod("GetKey", new[] { typeof(KeyCode) }) is { IsStatic: true, ReturnType: var shimRet }
            && shimRet == typeof(bool), "embedded TGT shim exports bool GetKey(KeyCode)");

        foreach (string asset in new[] { "KeyBackground.png", "KeyOutline.png", "GhostRain.png",
                     "MAPLESTORY_OTF_BOLD.OTF", "cjkFonts-regular-normalized.otf" })
        {
            using Stream packed = core.GetManifestResourceStream("JipperKeyViewer.Assets." + asset)!;
            using var inflate = new DeflateStream(packed, CompressionMode.Decompress);
            using var src = File.OpenRead(Path.Combine(root, "JipperKeyViewer", "assets", asset));
            Check(SHA256.HashData(inflate).AsSpan().SequenceEqual(SHA256.HashData(src)), "embedded resource matches source: " + asset);
        }
    }

    private static void Input()
    {
        AuditInputAndDmNote();
        var type = typeof(KeyViewer);
        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(type);
        type.GetField("groupTotals", Hidden)!.SetValue(viewer, new Dictionary<string, long>(StringComparer.Ordinal));
        var key = new FmNode { NodeType = 0, GroupId = "A", Count = 7 };
        var noTotal = new FmNode { NodeType = 0, GroupId = "A", Count = 30, CountInTotal = false };
        var repaired = new FmNode { NodeType = 0, GroupId = "A", Count = -23 };
        var cap = new FmNode { NodeType = 0, GroupId = "C", Count = int.MaxValue };
        var profile = new ProfileData
        {
            CustomNodes = new List<FmNode>
            {
                key, noTotal, repaired,
                new FmNode { NodeType = 1, GroupId = "A", Count = 100 },
                new FmNode { NodeType = 2, GroupId = "A", Count = 200 },
                new FmNode { NodeType = 3, GroupId = "A", Count = 300 },
                new FmNode { NodeType = 3, GroupId = "B", KeyBind = "K", Count = 11 },
                new FmNode { NodeType = 0, Count = 2 },
            },
        };
        KeyViewer.Settings = new KeyViewerSettings { Data = profile };
        var recalc = Method(type, "RecalculateCustomTotalCount").CreateDelegate<Action>(viewer);
        var group = Method(type, "CustomGroupTotal").CreateDelegate<Func<string, long>>(viewer);
        recalc();
        Check(profile.TotalCount == 20 && group("") == 20, "global total excludes stats, decorations, negatives and opted-out keys");
        Check(group("A") == 7 && group("B") == 11 && group("empty") == 0, "group totals use the same membership rule as global");
        var inc = Method(type, "IncrementPressCount").CreateDelegate<Func<int, int>>();
        Check(inc(10) == 11 && inc(-5) == 1, "fixed count increments and recovers a negative saved counter");
        Check(inc(int.MaxValue - 1) == int.MaxValue && inc(int.MaxValue) == int.MaxValue, "Int32 counter saturates without wrapping");
        var press = Method(type, "RecordCustomPressCount").CreateDelegate<Func<FmNode, ProfileData, bool>>(viewer);
        Check(press(key, profile) && key.Count == 8 && profile.TotalCount == 21 && group("A") == 8,
            "counting press updates key, group and global totals");
        Check(press(noTotal, profile) && noTotal.Count == 31 && profile.TotalCount == 21 && group("A") == 8,
            "excluded key keeps its own count without touching group or global totals");
        Check(press(repaired, profile) && repaired.Count == 1 && profile.TotalCount == 22 && group("A") == 9,
            "repairing a negative node count adds exactly one to totals");
        profile.CustomNodes.Insert(0, cap);
        recalc();
        Check(profile.TotalCount == int.MaxValue && group("C") == int.MaxValue && group("B") == 11,
            "saturated global total does not skip subsequent groups");
        Check(!press(cap, profile) && cap.Count == int.MaxValue && profile.TotalCount == int.MaxValue && group("C") == int.MaxValue,
            "press at the node ceiling leaves all persisted totals stable");
        Check(press(key, profile) && profile.TotalCount == int.MaxValue && group("A") == 10,
            "other groups continue counting after global saturation");
        recalc();
        Check(group("A") == 10 && profile.TotalCount == int.MaxValue, "incremental totals agree with a full rebuild");
    }

    private static void Rendering()
    {
        ReviewMixedRain();
        ReviewCrowdedFaces();
        AuditRuntimeRendering();
        ClaudeAuditRenderingFixes();
        FullAuditRainFixes();
        MasterReviewRain();
        FontSelectionRegressions();
        RenderingRegressions();
            RainEntryFadeRegressions();
            RainEntryBudgetRegressions();
            GhostEntryBudgetRegressions();
        StatTextPositionRegressions();
        DmNoteIconDepthRegressions();
        var bucket = Method(typeof(KeyViewer), "GetBlurFontSizeBucket").CreateDelegate<Func<float, int>>();
        var factor = Method(typeof(KeyViewer), "GetForegroundBlurFactor").CreateDelegate<Func<float, int, float>>();
        Check(bucket(8f) == bucket(11f) && Math.Abs(factor(4f, bucket(11f)) - 1.32f) < 1e-5f,
            "same size bucket uses one calibrated value, even if first text is 8 or 11 px");
        Check(bucket(1f) != bucket(float.NaN) && bucket(float.PositiveInfinity) == bucket(24f),
            "tiny labels cannot share the fallback 24 px bucket");
        Check(factor(float.NaN, bucket(24f)) == 1f && factor(0f, bucket(24f)) == 1f,
            "invalid or disabled radius keeps neutral edge factor");
        Check(factor(8f, bucket(40f)) == 3f && factor(8f, bucket(7f)) <= 1.35f
            && float.IsFinite(factor(8f, bucket(float.MaxValue))),
            "blur band cannot exceed 5% of actual text size and stays finite for malformed sizes");

        Type video = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.KvVideoTextureManager", true)!;
        Type videoEntry = video.GetNestedType("Entry", BindingFlags.NonPublic)!;
        object first = Activator.CreateInstance(videoEntry, nonPublic: true)!;
        object second = Activator.CreateInstance(videoEntry, nonPublic: true)!;
        foreach (object entry in new[] { first, second })
        {
            videoEntry.GetField("Width")!.SetValue(entry, 64);
            videoEntry.GetField("Height")!.SetValue(entry, 64);
        }
        const long slice = 64L * 64 * 4;
        FieldInfo bytes = video.GetField("liveTextureBytes", Hidden)!;
        object? original = bytes.GetValue(null);
        try
        {
            bytes.SetValue(null, slice * 2);
            var release = Method(video, "ReturnTextureBudget");
            release.Invoke(null, new[] { first });
            release.Invoke(null, new[] { first });
            Check((long)bytes.GetValue(null)! == slice, "error followed by teardown cannot return another video's budget");
            release.Invoke(null, new[] { second });
            Check((long)bytes.GetValue(null)! == 0, "both entries return exactly their own budget");
        }
        finally { bytes.SetValue(null, original); }
    }

    private static void Editor()
    {
        ReviewSaturatedTotal();
        FullAuditEditorFixes();
        ClaudeAuditEditorFixes();
        MasterReviewEditorFixes();
        EditorReviewRegressions();
        EditorMouseGestureRegressions();
        SettingsShellRegressions();
        Type type = typeof(KeyViewer).Assembly.GetType("JipperKeyViewer.KeyViewer.Editor.EditorHistory", throwOnError: true)!;
        object history = Activator.CreateInstance(type, nonPublic: true)!;
        var push = Method(type, "Push").CreateDelegate<Action<string>>(history);
        var undo = Method(type, "Undo").CreateDelegate<Func<string, string?>>(history);
        var redo = Method(type, "Redo").CreateDelegate<Func<string, string?>>(history);
        var finalize = Method(type, "ReplaceTop").CreateDelegate<Func<string, bool>>(history);
        push("baseline");
        push("mid-drag");
        Check(finalize("drag-finished"), "editor can finalize the active drag snapshot");
        push("next-edit");
        Check(undo("next-edit") == "drag-finished" && undo("drag-finished") == "baseline",
            "undo returns final drag geometry and then the initial document");
        Check(redo("baseline") == "drag-finished", "redo restores the completed drag");
        push("branch");
        Check(redo("branch") == null, "editing after undo discards the old redo branch");

        var clear = Method(type, "Clear").CreateDelegate<Action>(history);
        var nudge = Method(type, "PushNudge").CreateDelegate<Action<string, float>>(history);
        clear();
        push("start");
        nudge("nudge-first", 10f);
        nudge("nudge-end", 10.1f);
        push("next-edit");
        Check(undo("next-edit") == "nudge-end" && undo("nudge-end") == "start",
            "one undo entry retains the final nudge state when followed by a separate edit");
        nudge("new-branch", 10.2f);
        Check(redo("new-branch") == null && undo("new-branch") == "start",
            "a nudge after undo starts a new branch even within the merge window");

        clear();
        long limit = (long)type.GetField("MaxTimelineBytes", Hidden)!.GetRawConstantValue()!;
        string almostFull = new('x', checked((int)(limit / 2) - 16));
        push(almostFull);
        push("middle");
        push("top");
        string completed = new('y', 32);
        Check(finalize(completed) && undo(completed) == "middle" && undo("middle") == null,
            "final drag snapshots evict the oldest entry when the byte limit would be exceeded");

        clear();
        push("base"); push("middle"); push("top");
        string oversized = new('z', checked((int)(limit / 2) + 1));
        Check(undo(oversized) == "middle" && redo("middle") == null,
            "undo drops oversized redo history without moving the cursor off its restored state");

        clear();
        var nodes = new List<FmNode> { new() { Id = 1, Count = 25 }, new() { Id = 2, Count = 73 } };
        object edit = Activator.CreateInstance(type.GetNestedType("CountEdit", BindingFlags.NonPublic)!, Hidden,
            binder: null, args: new object[] { new Dictionary<int, int> { [1] = 18 }, 20 }, culture: null)!;
        var applyCounts = Method(edit.GetType(), "Apply").CreateDelegate<Action<List<FmNode>, bool>>(edit);
        var undoCounts = type.GetProperty("CountsToUndo", Hidden)!;
        var redoCounts = type.GetProperty("CountsToRedo", Hidden)!;
        push("before count edit");
        Method(type, "PushCountEdit").Invoke(history, new[] { "after count edit", edit });
        push("position moved");
        Check(undoCounts.GetValue(history) == null && undo("position moved") == "after count edit" && nodes[0].Count == 25,
            "layout undo leaves gameplay count added after a manual edit intact");
        Check(ReferenceEquals(undoCounts.GetValue(history), edit) && undo("after count edit") == "before count edit",
            "one undo step reaches the original counts without inserting a duplicate layout entry");
        applyCounts(nodes, true);
        Check(nodes[0].Count == 18 && nodes[1].Count == 73, "count undo restores only the edited key");
        Check(ReferenceEquals(redoCounts.GetValue(history), edit) && redo("before count edit") == "after count edit",
            "redo retains the count edit after taking a new layout snapshot during undo");
        applyCounts(nodes, false);
        Check(nodes[0].Count == 20 && nodes[1].Count == 73 && redoCounts.GetValue(history) == null,
            "count redo reapplies the edited value; the next layout step has no count change");
    }

    private static void Package()
    {
        PackageWorkflow();
        PackageCopyLimits();
        Type transaction = typeof(KeyViewer).GetNestedType("PackageImportTransaction", BindingFlags.NonPublic)!;
        string tempRoot = Path.GetFullPath(Path.GetTempPath());
        var dir = Directory.CreateTempSubdirectory("jkv-package-");
        string work = dir.FullName;
        PropertyInfo loaderInstance = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        IModLoader? previous = Loader.Instance;
        try
        {
            loaderInstance.SetValue(null, new OfflineLoader(work));
            string images = Directory.CreateDirectory(Path.Combine(work, "CustomImages")).FullName;
            string profiles = Directory.CreateDirectory(Path.Combine(work, "profiles")).FullName;
            string existingAsset = Path.Combine(images, "existing.png");
            string newAsset = Path.Combine(images, "new.png");
            string blockedAsset = Path.Combine(images, "blocked.png");
            File.WriteAllText(existingAsset, "local asset");
            Directory.CreateDirectory(blockedAsset);
            using var bytes = new MemoryStream();
            using (var output = new ZipArchive(bytes, ZipArchiveMode.Create, leaveOpen: true))
                foreach (string name in new[] { "existing.png", "new.png", "blocked.png" })
                    using (var writer = new StreamWriter(output.CreateEntry("assets/" + name).Open())) writer.Write("packaged " + name);
            using var archive = new ZipArchive(bytes, ZipArchiveMode.Read);

            object tx = Activator.CreateInstance(transaction)!;
            var stage = transaction.GetMethod("Stage")!.CreateDelegate<Action<ZipArchiveEntry, string, string, string>>(tx);
            var commitFiles = transaction.GetMethod("CommitFiles")!.CreateDelegate<Action>(tx);
            var rollback = transaction.GetMethod("Rollback")!.CreateDelegate<Action>(tx);
            foreach (var entry in archive.Entries) stage(entry, "assets", images, "assets/");
            Check(!File.Exists(newAsset), "package staging does not publish assets");

            string imported = Path.Combine(profiles, "Imported.json");
            string existingBackup = imported + ".corrupt";
            File.WriteAllText(existingBackup, "local backup");
            MethodInfo commitProfile = transaction.GetMethod("CommitProfile")!;
            commitProfile.CreateDelegate<Action<string, string>>(tx)(imported, "{}");
            Check(File.Exists(imported), "new import profile is published before activation");
            bool failed = false;
            try { commitFiles(); }
            catch (IOException) { failed = true; }
            catch (UnauthorizedAccessException) { failed = true; }
            Check(failed && File.ReadAllText(newAsset) == "packaged new.png" && File.ReadAllText(existingAsset) == "local asset",
                "commit fault happens after one asset is moved; existing local asset is untouched");
            rollback();
            Check(!File.Exists(imported) && !File.Exists(newAsset) && Directory.Exists(blockedAsset)
                && File.ReadAllText(existingAsset) == "local asset" && File.ReadAllText(existingBackup) == "local backup",
                "fault rollback removes imported files and keeps the pre-existing asset, directory and backup");

            object contested = Activator.CreateInstance(transaction)!;
            string contestedPath = Path.Combine(profiles, "Contested.json");
            File.WriteAllText(contestedPath, "other writer"); // created after the importer selected the name
            bool occupied = false;
            try { commitProfile.CreateDelegate<Action<string, string>>(contested)(contestedPath, "import"); }
            catch (IOException) { occupied = true; }
            transaction.GetMethod("Rollback")!.Invoke(contested, null);
            Check(occupied && File.ReadAllText(contestedPath) == "other writer" && !Directory.EnumerateFiles(profiles, "*.tmp").Any(),
                "same-name conflict preserves the other writer's profile and cleans the staged file");
            Check(!Directory.EnumerateFileSystemEntries(Path.Combine(work, ".jkv-staging")).Any(), "package staging directories are removed");
        }
        finally
        {
            loaderInstance.SetValue(null, previous);
            if (!string.Equals(Path.GetDirectoryName(work), Path.TrimEndingDirectorySeparator(tempRoot), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected test directory: " + work);
            dir.Delete(recursive: true);
        }
    }

    private static void PackageWorkflow()
    {
        var dir = Directory.CreateTempSubdirectory("jkv-workflow-");
        string work = dir.FullName;
        var type = typeof(KeyViewer);
        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(type);
        PropertyInfo instance = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        IModLoader? previousLoader = Loader.Instance;
        KeyViewerSettings previousSettings = KeyViewer.Settings;
        try
        {
            instance.SetValue(null, new OfflineLoader(work));
            string config = Directory.CreateDirectory(Path.Combine(work, "config")).FullName;
            string profiles = Directory.CreateDirectory(Path.Combine(config, "profiles")).FullName;
            string packages = Directory.CreateDirectory(Path.Combine(work, "Packages")).FullName;
            string images = Directory.CreateDirectory(Path.Combine(work, "CustomImages")).FullName;
            string active = Path.Combine(profiles, "Active.json");
            string settings = Path.Combine(config, "settings.json");
            const string saved = "{\"Count\":[37],\"DataVersion\":6}";
            const string meta = "{\"Version\":6,\"ProfileNames\":[\"Active\"],\"CurrentProfile\":\"Active\",\"Unrelated\":true}";
            File.WriteAllText(active, saved);
            File.WriteAllText(settings, meta);
            File.WriteAllText(Path.Combine(images, "local.png"), "local bytes");
            Directory.CreateDirectory(active + ".tmp");
            string[] liveNames = { "Active" };
            var live = new ProfileData { DataVersion = 6 };
            live.Count[0] = 54;
            KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = "Active", ProfileNames = liveNames, Data = live };

            using (var zip = ZipFile.Open(Path.Combine(packages, "Fault.jkv"), ZipArchiveMode.Create))
            {
                void Add(string name, string data)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(name).Open());
                    writer.Write(data);
                }
                Add("settings.json", saved);
                Add("assets/local.png", "packaged version");
                Add("assets/fresh.png", "new image");
                Add("fonts/optional.ttf", "font fixture; never loaded by Unity");
            }
            var beginImport = Method(type, "BeginPackageImport").CreateDelegate<Action<string>>(viewer);
            var pump = Method(type, "PumpPackageJob").CreateDelegate<Action>(viewer);
            var cancel = Method(type, "CancelPackageJob").CreateDelegate<Action>(viewer);
            var jobField = type.GetField("packageJob", Hidden)!;
            var messageField = type.GetField("packageMessage", Hidden)!;
            void WaitPrepared()
            {
                object job = jobField.GetValue(viewer) ?? throw new InvalidOperationException("Package job did not start");
                var completion = job.GetType().GetProperty("IsCompleted")!;
                if (!SpinWait.SpinUntil(() => (bool)completion.GetValue(job)!, TimeSpan.FromSeconds(10)))
                    throw new TimeoutException("Package worker did not finish");
            }
            void WaitCleanup()
            {
                if (type.GetField("packageCleanup", Hidden)!.GetValue(viewer) is Task cleanup)
                {
                    if (!cleanup.Wait(TimeSpan.FromSeconds(10))) throw new TimeoutException("Package cleanup did not finish");
                    cleanup.GetAwaiter().GetResult();
                }
            }
            void Import(string name) { beginImport(name); WaitPrepared(); pump(); }

            beginImport("Fault");
            WaitPrepared();
            string staging = Path.Combine(work, ".jkv-staging");
            Check(Directory.EnumerateFiles(staging, "fresh.png", SearchOption.AllDirectories).Any()
                && !File.Exists(Path.Combine(images, "fresh.png")) && !File.Exists(Path.Combine(profiles, "Fault.json")),
                "the completed import worker stages resources without publishing them or activating a profile");
            cancel();
            WaitCleanup();
            pump();
            Check(!Directory.EnumerateFileSystemEntries(staging).Any() && File.ReadAllText(settings) == meta,
                "cancelling a completed import before its main-thread handoff removes staging and leaves settings untouched");

            beginImport("Fault");
            WaitPrepared();
            var other = new ProfileData();
            KeyViewer.Settings.Data = other;
            pump();
            Check(ReferenceEquals(KeyViewer.Settings.Data, other) && !Directory.EnumerateFileSystemEntries(staging).Any()
                && messageField.GetValue(viewer) as string == JipperKeyViewer.KeyViewer.Util.I18n.Tr("pkg_profile_changed"),
                "switching profiles during background preparation drops the stale import");
            KeyViewer.Settings.Data = live;

            Import("Fault");
            Check(KeyViewer.Settings.CurrentProfile == "Active"
                && ReferenceEquals(KeyViewer.Settings.Data, live) && live.Count[0] == 54,
                "actual .jkv import aborts activation when the previous profile cannot be saved");
            Check(File.ReadAllText(settings) == meta && File.ReadAllText(active) == saved,
                "activation failure leaves existing metadata and profile bytes untouched");
            Check(ReferenceEquals(KeyViewer.Settings.ProfileNames, liveNames)
                && !File.Exists(Path.Combine(profiles, "Fault.json")) && !File.Exists(Path.Combine(images, "fresh.png"))
                && !File.Exists(Path.Combine(work, "CustomFont", "optional.ttf"))
                && File.ReadAllText(Path.Combine(images, "local.png")) == "local bytes"
                && !Directory.EnumerateFileSystemEntries(Path.Combine(work, ".jkv-staging")).Any(),
                "failed real import restores the list and removes only its new files and staging");

            Directory.Delete(active + ".tmp");
            // The old save now succeeds. The deliberately uninitialized viewer cannot rebuild
            // the overlay after loading Fault, exercising rollback after the target load.
            Import("Fault");
            Check(ReadFirstCount(active) == 54 && File.ReadAllText(settings) == meta
                && ReferenceEquals(KeyViewer.Settings.Data, live) && ReferenceEquals(KeyViewer.Settings.ProfileNames, liveNames)
                && !File.Exists(Path.Combine(profiles, "Fault.json")) && !File.Exists(Path.Combine(images, "fresh.png")),
                "failed overlay rebuild keeps the saved outgoing edits and removes the imported resources");

            var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
            var data = new ProfileData { OutlineImagePath = "draw/outline.png", FontName = "Custom: Fixture" };
            var node = new FmNode { Id = 42, OutlineImagePath = "draw/outline.png", ImagePath = "local.png" };
            string privatePath = Path.Combine(work, "private.png");
            File.WriteAllText(privatePath, "private bytes");
            string art = Directory.CreateDirectory(Path.Combine(images, "draw")).FullName;
            File.WriteAllText(Path.Combine(art, "outline.png"), "outline bytes");
            File.WriteAllText(Path.Combine(art, "rain.png"), "rain bytes");
            string fonts = Directory.CreateDirectory(Path.Combine(work, "CustomFont")).FullName;
            File.WriteAllText(Path.Combine(fonts, "Fixture.ttf"), "fixture font bytes");
            data.RainSprites.Add(new RainSpriteConfig { Path = "draw/rain.png", Count = 3 });
            node.RainSprites.Add(new RainSpriteConfig { Path = privatePath });
            node.RainSprites.Add(new RainSpriteConfig { Path = "draw/rain.png", Count = 2 });
            data.CustomNodes.Add(node);
            data.SyncListsToArrays();
            string source = Path.Combine(profiles, "Portable.json");
            string sourceJson = JsonConvert.SerializeObject(data, serializer);
            File.WriteAllText(source, sourceJson);

            var beginExport = Method(type, "BeginPackageExportCore").CreateDelegate<Action<string, float, int, int>>(viewer);
            string output = Path.Combine(packages, "Portable.jkv");
            File.WriteAllText(output, "previous package");
            beginExport("Portable", 0, 1920, 1080); // zero disables Unity-dependent resolution adaptation
            WaitPrepared();
            Check(File.ReadAllText(output) == "previous package" && Directory.EnumerateFiles(packages, "*.tmp").Count() == 1,
                "the export worker leaves the previous package visible until the main-thread handoff");
            cancel();
            WaitCleanup();
            pump();
            Check(File.ReadAllText(output) == "previous package" && !Directory.EnumerateFiles(packages, "*.tmp").Any(),
                "cancelling prepared export preserves the previous package and removes the new temporary archive");
            beginExport("Portable", 0, 1920, 1080);
            WaitPrepared();
            pump();
            Check(File.Exists(output) && File.ReadAllText(source) == sourceJson,
                "real ZIP export leaves the source profile byte-for-byte unchanged");
            using (var zip = ZipFile.OpenRead(output))
            {
                string Read(string name)
                {
                    using var reader = new StreamReader(zip.GetEntry(name)!.Open());
                    return reader.ReadToEnd();
                }
                var exported = new ProfileData();
                JsonConvert.PopulateObject(Read("settings.json"), exported, serializer);
                exported.SyncArraysFromLists();
                FmNode result = exported.CustomNodes.Single();
                Check(exported.OutlineImagePath == "outline.png" && result.OutlineImagePath == "outline.png"
                    && Read("assets/outline.png") == "outline bytes",
                    "global and node outlines share one flattened ZIP resource");
                Check(exported.RainSprites.Single().Path == "rain.png" && exported.RainSprites.Single().Count == 3
                    && result.RainSprites.Last().Path == "rain.png" && result.RainSprites.Last().Count == 2
                    && Read("assets/rain.png") == "rain bytes" && zip.Entries.Count(e => e.Name == "rain.png") == 1,
                    "global and node rain sprites retain counts and share one bundled resource");
                Check(result.RainSprites.All(sprite => sprite.Path != privatePath) && zip.GetEntry("assets/private.png") == null
                    && exported.FontName == "Custom: Fixture" && Read("fonts/Fixture.ttf") == "fixture font bytes",
                    "ZIP carries the named custom font and omits absolute rain image references and contents");
                Method(type, "ValidatePackageArchive").CreateDelegate<Action<ZipArchive>>()(zip);
            }

            // An export produced by production code reaches the real import switch under the same
            // injected outgoing save fault, including with a dormant name already on disk.
            KeyViewer.Settings.ProfileNames = new[] { "Active", "Portable (2)" };
            File.WriteAllText(Path.Combine(profiles, "PORTABLE (3).json"), saved);
            var uniqueName = Method(type, "MakeUniqueProfileName").CreateDelegate<Func<string, string>>(viewer);
            Check(uniqueName("Portable") == "Portable (4)", "name allocation skips both registered and on-disk case-insensitive collisions");
            Directory.CreateDirectory(active + ".tmp");
            Import("Portable");
            Check(File.ReadAllText(source) == sourceJson
                && !File.Exists(Path.Combine(profiles, "Portable (4).json")),
                "exported archive imports as a separate name and rolls back cleanly if activation fails");
        }
        finally
        {
            KeyViewer.Settings = previousSettings;
            instance.SetValue(null, previousLoader);
            if (!string.Equals(Path.GetDirectoryName(work), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test directory: " + work);
            dir.Delete(recursive: true);
        }
    }

    private delegate void PackageByteCopy(Stream source, Stream target, byte[] buffer, long entryLimit,
        long totalLimit, ref long total, CancellationToken cancellation);

    private static void PackageCopyLimits()
    {
        var copy = Method(typeof(KeyViewer), "CopyPackageBytes").CreateDelegate<PackageByteCopy>();
        byte[] scratch = new byte[4];
        using var sink = new MemoryStream();
        long total = 4; // previously written archive bytes, including the text entries
        using (var input = new MemoryStream(new byte[8]))
        {
            bool rejected = false;
            try { copy(input, sink, scratch, 12, 10, ref total, CancellationToken.None); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && sink.Length == 4 && total == 8, "archive byte budget rejects a chunk before it crosses the total limit");
        }
        using (var input = new MemoryStream(new byte[4]))
        {
            bool rejected = false;
            try { copy(input, sink, scratch, 3, 100, ref total, CancellationToken.None); }
            catch (InvalidDataException) { rejected = true; }
            Check(rejected && sink.Length == 4 && total == 8, "a single oversized entry cannot consume otherwise available archive space");
        }
        using (var input = new MemoryStream(new byte[2]))
        {
            copy(input, sink, scratch, 2, 10, ref total, CancellationToken.None);
            Check(sink.Length == 6 && total == 10, "an entry that exactly fits both archive limits is copied completely");
        }
        using (var input = new MemoryStream(new byte[2]))
        {
            bool cancelled = false;
            try { copy(input, sink, scratch, 10, 100, ref total, new CancellationToken(true)); }
            catch (OperationCanceledException) { cancelled = true; }
            Check(cancelled && input.Position == 0 && sink.Length == 6, "a cancelled copy reads and writes no additional bytes");
        }
    }

    private sealed class OfflineLoader(string rootPath) : IModLoader
    {
        public string ModPath => rootPath;
        public bool IsSettingsWindowVisible => false;
        public KeyCode SettingsHotkey => KeyCode.None;
        public void Log(string message) { }
        public void Warning(string message) { }
        public void Error(string message) { }
        public event Action<float> OnUpdate { add { } remove { } }
        public event Action<bool> OnToggle { add { } remove { } }
        public event Action OnGUI { add { } remove { } }
        public event Action OnSaveGUI { add { } remove { } }
        public void DrawExtraSettings() { }
    }

    private static void Storage()
    {
        AuditHostShutdown();
        RejectedMelonCannotShutDownOwner();
        FullAuditStorageFixes();
        MasterReviewStorage();
        ReviewDmNoteSemantics();
        ClaudeAuditStorageFixes();
        ReviewProfileRecovery();
        DmContractLayout();
        DmContractBindings();
        DmContractStyles();
        var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
        var data = new ProfileData { TotalCount = int.MaxValue };
        data.CustomNodes.Add(new FmNode { Id = 1, NodeType = 0, Count = int.MaxValue });
        data.SyncListsToArrays();
        string json = JsonConvert.SerializeObject(data, serializer);
        var copy = new ProfileData();
        JsonConvert.PopulateObject(json, copy, serializer);
        copy.SyncArraysFromLists();
        Check(copy.TotalCount == int.MaxValue && copy.CustomNodes.Single().Count == int.MaxValue,
            "existing profile schema round-trips saturated totals and node counts");

        using var buffer = new MemoryStream();
        using (var output = new ZipArchive(buffer, ZipArchiveMode.Create, leaveOpen: true))
        using (var writer = new StreamWriter(output.CreateEntry("profile.json").Open())) writer.Write(json);
        using var archive = new ZipArchive(buffer, ZipArchiveMode.Read);
        var read = Method(typeof(KeyViewer), "ReadPackageEntryTextCore");
        Check((string)read.Invoke(null, new object[] { archive.GetEntry("profile.json")!, 1024L * 1024, CancellationToken.None, 0L })! == json,
            "bounded ZIP profile reader round-trips a synthetic profile");
        var write = Method(typeof(KeyViewer), "WriteAllTextSafe").CreateDelegate<Action<string, string>>();
        var resolve = Method(typeof(KeyViewer), "GetSafePackageTargetPath").CreateDelegate<Func<string, string, string>>();
        var dir = Directory.CreateTempSubdirectory("jkv-offline-");
        try
        {
            string path = resolve(dir.FullName, "profile.json");
            write(path, json);
            write(path, "{\"Count\":[2]}");
            Check(File.ReadAllText(path) == "{\"Count\":[2]}" && !File.Exists(path + ".tmp"),
                "safe write creates and replaces the profile in the test directory");
            Check(resolve(Path.Combine(dir.FullName, "missing"), "image.png") == Path.Combine(dir.FullName, "missing", "image.png"),
                "package accepts a new resource directory");
            string link = Path.Combine(dir.FullName, "resource-link");
            bool createdLink = false;
            try
            {
                Directory.CreateSymbolicLink(link, dir.FullName);
                createdLink = true;
                bool denied = false;
                try { resolve(link, "image.png"); }
                catch (InvalidDataException) { denied = true; }
                Check(denied, "package destination guard rejects a linked resource directory");
            }
            catch (IOException e) when (!createdLink && OperatingSystem.IsWindows()
                && (e.HResult & 0xffff) == 1314)
            {
                Console.WriteLine("[SKIP] linked directory check: Windows did not grant symlink creation privilege");
            }
            finally
            {
                if (createdLink) Directory.Delete(link);
            }
        }
        finally
        {
            File.Delete(Path.Combine(dir.FullName, "profile.json"));
            File.Delete(Path.Combine(dir.FullName, "profile.json.tmp"));
            dir.Delete();
        }

        MigrationOriginRegressions();
        StorageOwnershipRegressions();
        ProfileSwitchFailures();
        StartupStorageFailures();
    }

    private static void StartupStorageFailures()
    {
        var rootDir = Directory.CreateTempSubdirectory("jkv-startup-");
        string work = rootDir.FullName;
        KeyViewerSettings previousSettings = KeyViewer.Settings;
        KeyViewer previousViewer = KeyViewer.instance;
        PropertyInfo instance = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        object? previousLoader = instance.GetValue(null);
        var viewerType = typeof(KeyViewer);
        // Match Awake's registration so these tests reach the read-failure guards, not
        // the stale-instance early return added at the public save entry.
        KeyViewer NewViewer()
        {
            var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(viewerType);
            KeyViewer.instance = viewer;
            return viewer;
        }
        Action Call(KeyViewer viewer, string name) => Method(viewerType, name).CreateDelegate<Action>(viewer);
        try
        {
            instance.SetValue(null, new OfflineLoader(work));
            string profileDir = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
            string metaPath = Path.Combine(work, "config", "settings.json");
            string activePath = Path.Combine(profileDir, "Active.json");
            string defaultPath = Path.Combine(profileDir, "Default.json");
            const string saved = "{\"Count\":[53],\"DataVersion\":6}";
            const string existingBackup = "previous backup";
            File.WriteAllText(activePath, saved);
            File.WriteAllText(activePath + ".corrupt", existingBackup);
            KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = "Active", ProfileNames = new[] { "Active" } };
            var lockedViewer = NewViewer();
            bool keptRunning = true;
            using (File.Open(activePath, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                try { Call(lockedViewer, "LoadProfileFromMeta")(); }
                catch (IOException) { keptRunning = false; }
            }
            lockedViewer.SaveSettings();
            Check(keptRunning && File.ReadAllText(activePath) == saved,
                "startup sharing violation keeps running and cannot overwrite the unlocked profile");
            Check(File.ReadAllText(activePath + ".corrupt") == existingBackup && !File.Exists(activePath + ".corrupt.1"),
                "a temporary read error does not rotate the corruption backup");

            File.Delete(activePath);
            var missingViewer = NewViewer();
            Call(missingViewer, "LoadProfileFromMeta")();
            Call(missingViewer, "SyncProfilesWithDisk")();
            Check(KeyViewer.Settings.CurrentProfile == "Active" && !File.Exists(defaultPath) && !File.Exists(metaPath),
                "refreshing a missing startup profile does not create Default or rewrite metadata");
            File.WriteAllText(activePath, saved);
            missingViewer.SaveSettings();
            Check(File.ReadAllText(activePath) == saved, "autosave leaves a profile that appears after startup untouched");
            var switchProfile = Method(viewerType, "SwitchProfile").CreateDelegate<Func<string, bool>>(missingViewer);
            ProfileData temporary = KeyViewer.Settings.Data;
            // The offline viewer cannot rebuild a Unity overlay. A failed explicit retry must
            // restore the temporary document AND its write protection.
            Check(!switchProfile("Active") && ReferenceEquals(KeyViewer.Settings.Data, temporary),
                "a failed rebuild on an explicit retry preserves the temporary document");
            missingViewer.SaveSettings();
            Check(File.ReadAllText(activePath) == saved, "an explicit retry that rolls back does not remove write protection");

            var saveAs = Method(viewerType, "SaveAsProfile").CreateDelegate<Func<string, bool>>(missingViewer);
            File.WriteAllText(Path.Combine(profileDir, "Taken.json"), saved);
            KeyViewer.Settings.Data.Count[0] = 103;
            Check(!saveAs("Taken") && KeyViewer.Settings.CurrentProfile == "Active"
                && ReadFirstCount(Path.Combine(profileDir, "Taken.json")) == 53,
                "Save As cannot replace an existing destination and retains the temporary document");
            Check(saveAs("Recovered") && ReadFirstCount(Path.Combine(profileDir, "Recovered.json")) == 103
                && File.ReadAllText(activePath) == saved,
                "Save As can persist temporary edits to a separate profile without touching the original");
            KeyViewer.Settings.Data.Count[0] = 104;
            missingViewer.SaveSettings();
            Check(ReadFirstCount(Path.Combine(profileDir, "Recovered.json")) == 104, "normal autosave resumes for the new profile");

            var damagedViewer = NewViewer();
            string damagedPath = Path.Combine(profileDir, "Damaged.json");
            File.WriteAllText(damagedPath, "{}");
            Directory.CreateDirectory(damagedPath + ".corrupt");
            KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = "Damaged", ProfileNames = new[] { "Damaged" } };
            Call(damagedViewer, "LoadProfileFromMeta")();
            damagedViewer.SaveSettings();
            Check(File.ReadAllText(damagedPath) == "{}", "failure to back up malformed JSON never authorizes overwriting its bytes");
            Directory.Delete(damagedPath + ".corrupt");
            File.WriteAllText(damagedPath + ".corrupt", existingBackup);
            Directory.CreateDirectory(damagedPath + ".corrupt.1");
            Call(damagedViewer, "LoadProfileFromMeta")();
            Check(File.ReadAllText(damagedPath + ".corrupt") == existingBackup,
                "failed backup rotation leaves the last backup intact");

            var metaViewer = NewViewer();
            const string meta = "{\"Version\":6,\"CurrentProfile\":\"Active\",\"ProfileNames\":[\"Active\"]}";
            File.WriteAllText(metaPath, meta);
            using (File.Open(metaPath, FileMode.Open, FileAccess.Read, FileShare.None))
                Call(metaViewer, "LoadSettings")();
            metaViewer.SaveSettings();
            Check(KeyViewer.Settings.Data != null && File.ReadAllText(metaPath) == meta && !File.Exists(defaultPath),
                "locked startup metadata leaves usable in-memory defaults without replacing either file on autosave");

            string newWork = Directory.CreateDirectory(Path.Combine(work, "first-launch")).FullName;
            instance.SetValue(null, new OfflineLoader(newWork));
            var firstViewer = NewViewer();
            Call(firstViewer, "LoadSettings")();
            Check(File.Exists(Path.Combine(newWork, "config", "settings.json"))
                && ReadFirstCount(Path.Combine(newWork, "config", "profiles", "Default.json")) == 0,
                "real first launch creates metadata and the default profile");

            string orphanWork = Directory.CreateDirectory(Path.Combine(work, "metadata-missing")).FullName;
            string orphanDir = Directory.CreateDirectory(Path.Combine(orphanWork, "config", "profiles")).FullName;
            string orphanPath = Path.Combine(orphanDir, "Default.json");
            File.WriteAllText(orphanPath, saved);
            instance.SetValue(null, new OfflineLoader(orphanWork));
            Call(NewViewer(), "LoadSettings")();
            Check(KeyViewer.Settings.Data?.Count[0] == 53 && File.ReadAllText(orphanPath) == saved
                && File.Exists(Path.Combine(orphanWork, "config", "settings.json")),
                "missing metadata reuses a readable on-disk default without rewriting it");

            string emptyDir = Path.Combine(newWork, "config", "profiles");
            File.Delete(Path.Combine(emptyDir, "Default.json"));
            instance.SetValue(null, new OfflineLoader(newWork));
            KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = "Restoring", ProfileNames = new[] { "Restoring" } };
            Call(firstViewer, "SyncProfilesWithDisk")();
            Check(KeyViewer.Settings.CurrentProfile == "Restoring" && !File.Exists(Path.Combine(emptyDir, "Default.json")),
                "an empty scan does not rename or recreate a profile after startup");
        }
        finally
        {
            KeyViewer.Settings = previousSettings;
            KeyViewer.instance = previousViewer;
            instance.SetValue(null, previousLoader);
            if (!string.Equals(Path.GetDirectoryName(work), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test directory: " + work);
            rootDir.Delete(recursive: true);
        }
    }

    private static void ProfileSwitchFailures()
    {
        var rootDir = Directory.CreateTempSubdirectory("jkv-switch-");
        string work = rootDir.FullName;
        KeyViewerSettings previousSettings = KeyViewer.Settings;
        PropertyInfo loaderInstance = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        object? previousLoader = loaderInstance.GetValue(null);
        try
        {
            loaderInstance.SetValue(null, new OfflineLoader(work));
            string profileDir = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
            string activePath = Path.Combine(profileDir, "Active.json");
            const string saved = "{\"Count\":[7],\"DataVersion\":6}";
            File.WriteAllText(activePath, saved);
            string brokenPath = Path.Combine(profileDir, "Broken.json");
            File.WriteAllText(brokenPath, "{}");
            var live = new ProfileData { DataVersion = 6 };
            live.Count[0] = 53;
            KeyViewer.Settings = new KeyViewerSettings { Data = live, CurrentProfile = "Active", ProfileNames = new[] { "Active", "Broken" } };
            var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(typeof(KeyViewer));
            var switchProfile = Method(typeof(KeyViewer), "SwitchProfile").CreateDelegate<Func<string, bool>>(viewer);

            string blocked = Directory.CreateDirectory(activePath + ".tmp").FullName;
            Check(!switchProfile("Broken") && KeyViewer.Settings.CurrentProfile == "Active"
                && ReferenceEquals(KeyViewer.Settings.Data, live) && live.Count[0] == 53,
                "outgoing write failure aborts the switch and retains the unsaved live document");
            Check(File.ReadAllText(activePath) == saved && !File.Exists(brokenPath + ".corrupt"),
                "a blocked outgoing save leaves both profile files untouched and never opens the target");
            Directory.Delete(blocked);

            Check(!switchProfile("Broken") && ReferenceEquals(KeyViewer.Settings.Data, live) && live.Count[0] == 53,
                "failed target load preserves the original profile instance and active references");
            Check(File.Exists(brokenPath + ".corrupt") && ReadFirstCount(activePath) == 53,
                "outgoing edits were saved before a malformed target was rejected");

            string targetPath = Path.Combine(profileDir, "Target.json");
            File.WriteAllText(targetPath, "{\"Count\":[91],\"DataVersion\":6}");
            // In this offline object the runtime collections were not constructed: target load
            // succeeds, then the rebuild fails at ClearKpsTimers. Rollback must keep live data.
            Check(!switchProfile("Target") && KeyViewer.Settings.CurrentProfile == "Active"
                && ReferenceEquals(KeyViewer.Settings.Data, live) && live.Count[0] == 53,
                "failed rebuild restores the original profile object and name");
        }
        finally
        {
            KeyViewer.Settings = previousSettings;
            loaderInstance.SetValue(null, previousLoader);
            if (!string.Equals(Path.GetDirectoryName(work), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test directory: " + work);
            rootDir.Delete(recursive: true);
        }
    }

    private static int ReadFirstCount(string path)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(path));
        return json.RootElement.GetProperty("Count")[0].GetInt32();
    }

    // Opt-in comparison of caller-thread time; this is elapsed .NET time, not Unity frame time.
    private static void BenchPackage()
    {
        var dir = Directory.CreateTempSubdirectory("jkv-export-bench-");
        string work = dir.FullName;
        var viewerType = typeof(KeyViewer);
        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(viewerType);
        PropertyInfo instance = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        IModLoader? previousLoader = Loader.Instance;
        KeyViewerSettings previousSettings = KeyViewer.Settings;
        try
        {
            instance.SetValue(null, new OfflineLoader(work));
            KeyViewer.Settings = new KeyViewerSettings();
            string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
            string images = Directory.CreateDirectory(Path.Combine(work, "CustomImages")).FullName;
            var source = new ProfileData();
            source.CustomNodes.Add(new FmNode { Id = 1, VideoPath = "fixture.mp4" });
            source.SyncListsToArrays();
            var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
            File.WriteAllText(Path.Combine(profiles, "Benchmark.json"), JsonConvert.SerializeObject(source, serializer));
            byte[] fixture = new byte[32 * 1024 * 1024];
            new System.Random(15123).NextBytes(fixture);
            File.WriteAllBytes(Path.Combine(images, "fixture.mp4"), fixture);
            string output = Path.Combine(work, "Packages", "Benchmark.jkv");

            var begin = viewerType.GetMethod("BeginPackageExportCore", Hidden)?.CreateDelegate<Action<string, float, int, int>>(viewer);
            var legacy = viewerType.GetMethod("ExportProfilePackageCore", Hidden)?.CreateDelegate<Func<string, float, int, int, string>>(viewer);
            var pump = viewerType.GetMethod("PumpPackageJob", Hidden)?.CreateDelegate<Action>(viewer);
            var jobField = viewerType.GetField("packageJob", Hidden);
            var callerTimes = new List<double>();
            var elapsedTimes = new List<double>();
            for (int attempt = 0; attempt < 4; attempt++)
            {
                long start = Stopwatch.GetTimestamp();
                double caller;
                if (begin != null)
                {
                    begin("Benchmark", 0, 1920, 1080);
                    caller = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                    var job = jobField!.GetValue(viewer) ?? throw new InvalidOperationException("No pending package");
                    var isDone = job.GetType().GetProperty("IsCompleted")!;
                    if (!SpinWait.SpinUntil(() => (bool)isDone.GetValue(job)!, TimeSpan.FromSeconds(15)))
                        throw new TimeoutException("Package benchmark timed out");
                    long publishStart = Stopwatch.GetTimestamp();
                    pump!();
                    caller += Stopwatch.GetElapsedTime(publishStart).TotalMilliseconds;
                }
                else
                {
                    if (legacy!("Benchmark", 0, 1920, 1080) != output) throw new InvalidOperationException("Legacy export failed");
                    caller = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                }
                double elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                using var zip = ZipFile.OpenRead(output);
                using var payload = zip.GetEntry("assets/fixture.mp4")!.Open();
                if (!SHA256.HashData(payload).SequenceEqual(SHA256.HashData(fixture))) throw new InvalidDataException("Exported payload differs");
                if (attempt != 0) { callerTimes.Add(caller); elapsedTimes.Add(elapsed); }
            }
            callerTimes.Sort(); elapsedTimes.Sort();
            Console.WriteLine($"32 MiB fixture, {(begin == null ? "synchronous" : "background")}: caller median {callerTimes[1]:F2} ms, elapsed median {elapsedTimes[1]:F2} ms");
        }
        finally
        {
            viewerType.GetMethod("CancelPackageJob", Hidden)?.Invoke(viewer, null);
            if (viewerType.GetField("packageCleanup", Hidden)?.GetValue(viewer) is Task cleanup
                && !cleanup.Wait(TimeSpan.FromSeconds(15))) throw new TimeoutException("Benchmark cleanup timed out");
            KeyViewer.Settings = previousSettings;
            instance.SetValue(null, previousLoader);
            if (!string.Equals(Path.GetDirectoryName(work), Path.TrimEndingDirectorySeparator(Path.GetFullPath(Path.GetTempPath())),
                StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("Unexpected test directory: " + work);
            dir.Delete(recursive: true);
        }
    }

    // Opt-in microbenchmark, with no CI timing threshold. Run old/new DLLs in separate processes.
    private static void BenchTotals()
    {
        var type = typeof(KeyViewer);
        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(type);
        type.GetField("groupTotals", Hidden)!.SetValue(viewer, new Dictionary<string, long>(StringComparer.Ordinal));
        var recalc = Method(type, "RecalculateCustomTotalCount").CreateDelegate<Action>(viewer);
        Console.WriteLine("core sha256: " + Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(type.Assembly.Location))));
        foreach (int size in new[] { 112, 4096 })
        {
            var doc = new ProfileData();
            for (int i = 0; i < size; i++)
                doc.CustomNodes.Add(new FmNode { NodeType = 0, Count = 37, GroupId = i % 4 == 0 ? "" : "G" + i % 64 });
            KeyViewer.Settings = new KeyViewerSettings { Data = doc };
            int iterations = 1_000_000 / size;
            for (int i = 0; i < iterations; i++) recalc();
            var samples = new double[7];
            for (int trial = 0; trial < samples.Length; trial++)
            {
                long start = Stopwatch.GetTimestamp();
                for (int i = 0; i < iterations; i++) recalc();
                samples[trial] = Stopwatch.GetElapsedTime(start).TotalMicroseconds / iterations;
            }
            Check(doc.TotalCount == 37 * size, $"benchmark total for {size} nodes");
            Array.Sort(samples);
            Console.WriteLine($"{size} nodes: median {samples[samples.Length / 2]:F3} us/rebuild");
        }
    }
}
