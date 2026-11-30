using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json.Linq;

internal static partial class Program
{
    // Exercise the public save entry used by OnDisable/OnDestroy/scene saves. Publication
    // order is controlled here; this does not execute Unity's native lifetime callbacks.
    private static void StorageOwnershipRegressions()
    {
        var directory = Directory.CreateTempSubdirectory("jkv-save-owner-");
        var previousSettings = KeyViewer.Settings;
        var previousViewer = KeyViewer.instance;
        var loader = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        object? previousLoader = loader.GetValue(null);
        var viewerType = typeof(KeyViewer);
        KeyViewer NewViewer() => (KeyViewer)RuntimeHelpers.GetUninitializedObject(viewerType);
        Action Call(KeyViewer viewer, string name) => Method(viewerType, name).CreateDelegate<Action>(viewer);
        FieldInfo Field(string name) => viewerType.GetField(name, Hidden)
            ?? throw new MissingFieldException(viewerType.FullName, name);
        const string original = "{\"Count\":[53],\"DataVersion\":6,\"NodeDefaultsVersion\":1,\"FontName\":\"Custom: Selected\",\"FontIndex\":7}";
        const string metadata = "{\"Version\":6,\"CurrentProfile\":\"Active\",\"ProfileNames\":[\"Active\"],\"UiTab\":3}";
        const string stamps = "{}";
        try
        {
            foreach (string mode in new[] { "profile-error", "metadata-error", "healthy" })
            {
                string work = Path.Combine(directory.FullName, mode);
                loader.SetValue(null, new OfflineLoader(work));
                string profiles = Directory.CreateDirectory(Path.Combine(work, "config", "profiles")).FullName;
                string name = mode == "metadata-error" ? "Default" : "Active";
                string path = Path.Combine(profiles, name + ".json");
                string metaPath = Path.Combine(work, "config", "settings.json");
                string stampPath = Path.Combine(work, "config", "migration-stamps.json");
                File.WriteAllText(path, original);
                File.WriteAllText(metaPath, metadata);
                File.WriteAllText(stampPath, stamps);

                var old = NewViewer();
                KeyViewer.instance = old;
                KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = name, ProfileNames = new[] { name } };
                Call(old, "LoadProfileFromMeta")();
                Check(KeyViewer.Settings.Data.Count[0] == 53
                    && KeyViewer.Settings.Data.FontName == "Custom: Selected",
                    "save ownership " + mode + ": old instance loaded the real profile before replacement");
                Field("settingsGuiTab").SetValue(old, 1);

                var current = NewViewer();
                KeyViewer.instance = current;
                KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = name, ProfileNames = new[] { name }, UiTab = 3 };
                Field("settingsGuiTab").SetValue(current, 3);
                string? protection = null;
                if (mode == "profile-error")
                {
                    using (File.Open(path, FileMode.Open, FileAccess.Read, FileShare.None))
                        Call(current, "LoadProfileFromMeta")();
                    protection = (string?)Field("profileLoadError").GetValue(current);
                }
                else if (mode == "metadata-error")
                {
                    Method(viewerType, "ProtectUnreadSettings")
                        .CreateDelegate<Action<Exception, bool>>(current)(new IOException("isolated read failure"), false);
                    protection = (string?)Field("metadataLoadError").GetValue(current);
                }
                else
                {
                    Call(current, "LoadProfileFromMeta")();
                    KeyViewer.Settings.Data.Count[0] = 71;
                    KeyViewer.Settings.Data.FontName = "Custom: Replacement";
                }
                if (mode != "healthy")
                    Check(!string.IsNullOrEmpty(protection),
                        "save ownership " + mode + ": production failure path protects the replacement");

                var document = KeyViewer.Settings.Data;
                int dataVersion = document.DataVersion;
                int defaultsVersion = document.NodeDefaultsVersion;
                old.SaveSettings();
                Check(File.ReadAllText(path) == original,
                    "save ownership " + mode + ": stale SaveSettings cannot overwrite the profile");
                Check(File.ReadAllText(metaPath) == metadata && File.ReadAllText(stampPath) == stamps,
                    "save ownership " + mode + ": stale save leaves metadata and migration stamps untouched");
                Check(KeyViewer.Settings.UiTab == 3 && ReferenceEquals(KeyViewer.Settings.Data, document)
                    && document.DataVersion == dataVersion && document.NodeDefaultsVersion == defaultsVersion,
                    "save ownership " + mode + ": stale save cannot mutate the replacement's tab or version stamps");

                current.SaveSettings();
                if (mode != "healthy")
                {
                    Check(File.ReadAllText(path) == original && File.ReadAllText(metaPath) == metadata
                        && File.ReadAllText(stampPath) == stamps,
                        "save ownership " + mode + ": owning instance still honors read-failure protection");
                }
                else
                {
                    var saved = JObject.Parse(File.ReadAllText(path));
                    var savedMeta = JObject.Parse(File.ReadAllText(metaPath));
                    var savedStamps = JObject.Parse(File.ReadAllText(stampPath));
                    Check(saved["Count"]![0]!.Value<long>() == 71
                        && saved["FontName"]!.Value<string>() == "Custom: Replacement"
                        && savedMeta["UiTab"]!.Value<int>() == 3
                        && savedStamps[name]!["DataVersion"]!.Value<int>() == document.DataVersion,
                        "save ownership: current instance still saves edited font, counts, metadata and stamps");

                    string profileBytes = File.ReadAllText(path);
                    string metaBytes = File.ReadAllText(metaPath);
                    string stampBytes = File.ReadAllText(stampPath);
                    KeyViewer.instance = null;
                    document.Count[0] = 99;
                    current.SaveSettings();
                    Check(File.ReadAllText(path) == profileBytes && File.ReadAllText(metaPath) == metaBytes
                        && File.ReadAllText(stampPath) == stampBytes,
                        "save ownership: an unregistered instance cannot save after ownership is cleared");
                }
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
