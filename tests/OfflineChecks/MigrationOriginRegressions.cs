using System.IO.Compression;
using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal static partial class Program
{
    // Exercise production storage entrypoints under a temporary loader, never the game directory.
    private static void MigrationOriginRegressions()
    {
        var directory = Directory.CreateTempSubdirectory("jkv-migration-origin-");
        var previousSettings = KeyViewer.Settings;
        var previousViewer = KeyViewer.instance;
        var loader = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        object? previousLoader = loader.GetValue(null);
        var type = typeof(KeyViewer);
        FieldInfo Field(string name) => type.GetField(name, Hidden)!;
        Action Call(KeyViewer target, string name) => Method(type, name).CreateDelegate<Action>(target);
        var serializer = (JsonSerializerSettings)typeof(ProfileData).GetField("ProfileSerializer", Hidden)!.GetValue(null)!;
        var choiceType = type.GetNestedType("ProfileMigrationChoice", BindingFlags.NonPublic)!;
        KeyViewer viewer = null!;
        string work = "", profiles = "", path = "", meta = "", stamps = "";
        int caseNumber = 0;
        var data = new ProfileData { Enabled = false, FootKeyViewerStyle = FootKeyviewerStyle.Key4,
            FullKpsPosition = new Vector2(.3f, .2f), FullTotalPosition = new Vector2(.7f, .4f) };
        data.Count[20] = 11;
        data.Count[21] = 22;
        data.Count[22] = 33;
        data.Count[23] = 44;
        data.Count[24] = 71;
        data.Count[25] = 89;
        var unstamped = JObject.Parse(JsonConvert.SerializeObject(data, serializer));
        // 1.7.2 had none of these three fields. Nonzero old AND new slots distinguish both choices.
        foreach (string key in new[] { "DataVersion", "NodeDefaultsVersion", "FootSlotsMigrationDeferred" })
            unstamped.Remove(key);
        void Reset(JObject document)
        {
            work = Directory.CreateDirectory(Path.Combine(directory.FullName, "case-" + ++caseNumber)).FullName;
            loader.SetValue(null, new OfflineLoader(work));
            profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
            path = Path.Combine(profiles, "Unstamped.json");
            meta = Path.Combine(work, "config", "settings.json");
            stamps = Path.Combine(work, "config", "migration-stamps.json");
            File.WriteAllText(path, document.ToString());
            File.WriteAllText(meta, "{\"Version\":6,\"CurrentProfile\":\"Unstamped\",\"ProfileNames\":[\"Unstamped\"]}");
            File.WriteAllText(stamps, "{}");
            viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(type);
            // Bypass MonoBehaviour's native constructor, but retain this managed initializer used by ClearKpsTimers.
            Field("customGroupPresses").SetValue(viewer, Activator.CreateInstance(Field("customGroupPresses").FieldType));
            KeyViewer.instance = viewer;
            KeyViewer.Settings = new KeyViewerSettings { Version = 6, CurrentProfile = "Unstamped",
                ProfileNames = new[] { "Unstamped" } };
            KeyViewer.Settings.Data.Enabled = false;
        }
        ProfileData ReadProfile(string file) => (ProfileData)Method(type, "ReadProfileDocument")
            .Invoke(null, new object[] { File.ReadAllText(file) })!;
        string Copy(int choice) => (string)Method(type, "CreateProfileMigrationCopy")
            .Invoke(viewer, new[] { Enum.ToObject(choiceType, choice) })!;
        void Resolve(int choice) => Method(type, "ResolveProfileMigration")
            .Invoke(viewer, new[] { Enum.ToObject(choiceType, choice) });
        bool Near(float a, float b) => Math.Abs(a - b) < .00001f;
        string CreatePackage(JObject document)
        {
            string package = Path.Combine(work, "origin.jkv");
            using var zip = ZipFile.Open(package, ZipArchiveMode.Create);
            using (var writer = new StreamWriter(zip.CreateEntry("settings.json").Open()))
                writer.Write(document.ToString());
            using (var writer = new StreamWriter(zip.CreateEntry("assets/probe.png").Open()))
                writer.Write("resource staging sentinel");
            return package;
        }
        try
        {
            Reset(unstamped);
            string json = File.ReadAllText(path);
            byte[] metaBefore = File.ReadAllBytes(meta), stampBefore = File.ReadAllBytes(stamps);
            var temporary = KeyViewer.Settings.Data;
            Call(viewer, "LoadProfileFromMeta")();
            Check(Field("profileLoadError").GetValue(viewer) is string
                && ReferenceEquals(temporary, KeyViewer.Settings.Data),
                "migration origin: an unstamped v6-shaped file is paused before publishing shifted counts or flipped Y");
            viewer.SaveSettings();
            Check(File.ReadAllText(path) == json && File.ReadAllBytes(meta).SequenceEqual(metaBefore)
                && File.ReadAllBytes(stamps).SequenceEqual(stampBefore),
                "migration origin: public lifecycle save preserves profile, metadata and sidecar after a paused load");
            Check(!Directory.EnumerateFiles(profiles).Any(p => p.Contains(".corrupt", StringComparison.Ordinal)),
                "migration origin: a valid ambiguous profile is not labelled corrupt");

            Call(viewer, "DismissProfileMigrationChoice")();
            viewer.SaveSettings();
            Check(Field("pendingMigrationProfile").GetValue(viewer) == null
                && Field("profileLoadError").GetValue(viewer) is string && File.ReadAllText(path) == json,
                "migration origin: dismissal hides recovery without granting write access to the temporary layout");
            Call(viewer, "LoadProfileFromMeta")();
            Check((string?)Field("pendingMigrationProfile").GetValue(viewer) == "Unstamped"
                && Convert.ToInt32(Field("migrationCopyChoice").GetValue(viewer)) == 0,
                "migration origin: reselecting the source reopens recovery with both conversions off");
            var copies = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int choice = 0; choice < 4; choice++)
            {
                string name = Copy(choice);
                copies.Add(name);
                var copy = ReadProfile(Path.Combine(profiles, name + ".json"));
                Check(copy.Count[24] == ((choice & 1) != 0 ? 11 : 71)
                    && copy.Count[25] == ((choice & 1) != 0 ? 22 : 89)
                    && Near(copy.FullKpsPosition.y, (choice & 2) != 0 ? .8f : .2f)
                    && Near(copy.FullTotalPosition.y, (choice & 2) != 0 ? .6f : .4f)
                    && copy.DataVersion == 6,
                    $"migration origin: explicit copy independently interprets foot slots and Y, choice={choice}");
            }
            copies.Add(Copy(0));
            Check(copies.Count == 5 && File.ReadAllText(path) == json
                && File.ReadAllBytes(meta).SequenceEqual(metaBefore) && File.ReadAllBytes(stamps).SequenceEqual(stampBefore),
                "migration origin: repeat recovery creates unique copies without changing source, metadata or sidecar");

            // A source may change while the UI is open. Recovery must read the new bytes, not a cached DTO.
            var replacement = (JObject)unstamped.DeepClone();
            ((JArray)replacement["Count"]!)[24] = 1234;
            File.WriteAllText(path, replacement.ToString());
            Check(ReadProfile(Path.Combine(profiles, Copy(0) + ".json")).Count[24] == 1234,
                "migration origin: recovery rereads the source rather than the startup document or stale preview");

            Reset(unstamped);
            Call(viewer, "LoadProfileFromMeta")();
            json = File.ReadAllText(path);
            Resolve(0);
            Check(Field("profileLoadError").GetValue(viewer) == null
                && Field("pendingMigrationProfile").GetValue(viewer) == null
                && KeyViewer.Settings.CurrentProfile != "Unstamped" && KeyViewer.Settings.Data.Count[24] == 71
                && Near(KeyViewer.Settings.Data.FullKpsPosition.y, .2f)
                && File.ReadAllText(path) == json,
                "migration origin: recovery activates the preserved copy while leaving the blocked original untouched; "
                + "active=" + KeyViewer.Settings.CurrentProfile + "; error=" + Field("lastSaveError").GetValue(viewer));
            viewer.SaveSettings();
            Check(File.ReadAllText(path) == json
                && JObject.Parse(File.ReadAllText(meta))["CurrentProfile"]!.Value<string>() == KeyViewer.Settings.CurrentProfile,
                "migration origin: later lifecycle saves target the activated copy, not the original");

            Reset(unstamped);
            Call(viewer, "LoadProfileFromMeta")();
            json = File.ReadAllText(path);
            temporary = KeyViewer.Settings.Data;
            File.Delete(meta);
            Directory.CreateDirectory(meta); // force the final activation metadata commit to fail
            Resolve(2);
            Check(KeyViewer.Settings.CurrentProfile == "Unstamped" && ReferenceEquals(temporary, KeyViewer.Settings.Data)
                && Field("profileLoadError").GetValue(viewer) is string
                && Field("pendingMigrationProfile").GetValue(viewer) is string
                && File.ReadAllText(path) == json
                && Directory.EnumerateFiles(profiles, "* - migrated*.json").Count() == 1,
                "migration origin: failed activation restores the protected document and retains the recovery copy");
            viewer.SaveSettings();
            Check(File.ReadAllText(path) == json, "migration origin: save after failed copy activation still protects the original");

            Reset(unstamped);
            Call(viewer, "LoadProfileFromMeta")();
            metaBefore = File.ReadAllBytes(meta);
            using (var locked = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                Resolve(0);
                Check(Directory.EnumerateFiles(profiles).Count() == 1
                    && File.ReadAllBytes(meta).SequenceEqual(metaBefore)
                    && Field("profileLoadError").GetValue(viewer) is string,
                    "migration origin: source-read failure creates no copy and does not change metadata or write protection");
            }

            Reset(unstamped);
            KeyViewer.Settings.CurrentProfile = "Active";
            KeyViewer.Settings.ProfileNames = new[] { "Active", "Unstamped" };
            var live = KeyViewer.Settings.Data;
            live.DataVersion = 6;
            live.Count[0] = 567;
            File.WriteAllText(Path.Combine(profiles, "Active.json"), JsonConvert.SerializeObject(live, serializer));
            json = File.ReadAllText(path);
            bool switched = Method(type, "SwitchProfile").CreateDelegate<Func<string, bool>>(viewer)("Unstamped");
            Check(!switched && ReferenceEquals(live, KeyViewer.Settings.Data) && live.Count[0] == 567
                && KeyViewer.Settings.CurrentProfile == "Active" && Field("profileLoadError").GetValue(viewer) == null
                && Field("pendingMigrationProfile").GetValue(viewer) is string && File.ReadAllText(path) == json,
                "migration origin: opening an ambiguous target leaves a healthy active profile usable");

            for (int version = 3; version <= 6; version++)
            {
                var known = (JObject)unstamped.DeepClone();
                known["DataVersion"] = version;
                Reset(known);
                Call(viewer, "LoadProfileFromMeta")();
                Check(Field("profileLoadError").GetValue(viewer) == null
                    && KeyViewer.Settings.Data.Count[24] == (version < 4 ? 11 : 71)
                    && Near(KeyViewer.Settings.Data.FullKpsPosition.y, version < 6 ? .8f : .2f),
                    $"migration origin: explicit v{version} follows its two versioned migration gates");
            }

            var noPositions = (JObject)unstamped.DeepClone();
            noPositions.Remove("FullKpsPosition");
            noPositions.Remove("FullTotalPosition");
            noPositions["FootKeyViewerStyle"] = (int)FootKeyviewerStyle.None;
            Reset(noPositions);
            Call(viewer, "LoadProfileFromMeta")();
            Check(Field("profileLoadError").GetValue(viewer) == null,
                "migration origin: unstamped profiles without either risky value migration still load");

            var feetOnly = (JObject)noPositions.DeepClone();
            feetOnly["FootKeyViewerStyle"] = (int)FootKeyviewerStyle.Key4;
            Reset(feetOnly);
            Call(viewer, "LoadProfileFromMeta")();
            Check(Field("profileLoadError").GetValue(viewer) is string,
                "migration origin: unstamped foot-key data requires a choice even when panel fields are absent");
            feetOnly["DataVersion"] = 3;
            Reset(feetOnly);
            KeyViewer.Settings.CurrentProfile = "Active";
            KeyViewer.Settings.ProfileNames = new[] { "Active", "Unstamped" };
            KeyViewer.Settings.Data.DataVersion = 6;
            bool batchSucceeded = (bool)Method(type, "MigrateAllProfileFiles").Invoke(viewer, null)!;
            var batched = ReadProfile(path);
            Check(batchSucceeded && batched.Count[24] == 11 && batched.DataVersion == 6
                && Near(batched.FullKpsPosition.y, new ProfileData().FullKpsPosition.y),
                "migration origin: trusted old batch migrates slots without flipping constructor-added panel defaults");
            KeyViewer.Settings.CurrentProfile = "Unstamped";
            Call(viewer, "LoadProfileFromMeta")();
            Check(Field("profileLoadError").GetValue(viewer) == null
                && KeyViewer.Settings.Data.Count[24] == 11
                && Near(KeyViewer.Settings.Data.FullKpsPosition.y, new ProfileData().FullKpsPosition.y),
                "migration origin: reloading batch-written data neither shifts counts nor flips newly materialized positions");

            Reset(unstamped);
            Method(type, "WriteMigrationStamp").Invoke(null, new object[] { "Unstamped",
                new ProfileData { DataVersion = 6, NodeDefaultsVersion = 1 } });
            Call(viewer, "LoadProfileFromMeta")();
            Check(Field("profileLoadError").GetValue(viewer) == null && KeyViewer.Settings.Data.Count[24] == 71
                && Near(KeyViewer.Settings.Data.FullKpsPosition.y, .2f),
                "migration origin: an exact file fingerprint restores reliable sidecar versions without re-migration");
            File.AppendAllText(path, " "); // changed length; retaining the same profile name is not evidence
            Call(viewer, "LoadProfileFromMeta")();
            Check(Field("profileLoadError").GetValue(viewer) is string,
                "migration origin: a stale sidecar cannot decide the origin of rewritten same-name files");

            foreach (bool yBatch in new[] { false, true })
            {
                Reset(unstamped);
                KeyViewer.Settings.CurrentProfile = "Active";
                KeyViewer.Settings.ProfileNames = new[] { "Active", "Unstamped" };
                KeyViewer.Settings.Data.DataVersion = 6;
                json = File.ReadAllText(path);
                if (yBatch) Method(type, "MigrateV5toV6").Invoke(viewer, new object[] { 5 });
                else Method(type, "MigrateAllProfileFiles").Invoke(viewer, null);
                Check(File.ReadAllText(path) == json,
                    $"migration origin: {(yBatch ? "Y" : "foot-slot")} batch leaves an ambiguous inactive profile unchanged");
            }

            Reset(unstamped);
            string package = CreatePackage(unstamped);
            bool rejected = false;
            try { Method(type, "PreparePackageImport").Invoke(null, new object[] { package, work, CancellationToken.None }); }
            catch (TargetInvocationException e) when (e.InnerException?.GetType().Name == "ProfileMigrationChoiceRequiredException")
            { rejected = true; }
            Check(rejected && !Directory.Exists(Path.Combine(work, ".jkv-staging"))
                && !Directory.Exists(Path.Combine(work, "CustomImages")),
                "migration origin: ambiguous package is rejected before resource staging or installation");
            foreach (int version in new[] { 3, 5, 6 })
            {
                var known = (JObject)unstamped.DeepClone();
                known["DataVersion"] = version;
                Reset(known);
                package = CreatePackage(known);
                using var prepared = (IDisposable)Method(type, "PreparePackageImport")
                    .Invoke(null, new object[] { package, work, CancellationToken.None })!;
                var imported = (ProfileData)prepared.GetType().GetField("Data")!.GetValue(prepared)!;
                Check(imported.DataVersion == 6 && imported.Count[24] == (version < 4 ? 11 : 71)
                    && Near(imported.FullKpsPosition.y, version < 6 ? .8f : .2f)
                    && !File.Exists(Path.Combine(work, "CustomImages", "probe.png")),
                    $"migration origin: package v{version} migrates before stamping and does not install staged resources early");
            }
        }
        finally
        {
            KeyViewer.Settings = previousSettings;
            KeyViewer.instance = previousViewer;
            loader.SetValue(null, previousLoader);
            directory.Delete(recursive: true);
        }
    }
}
