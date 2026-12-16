using System.IO.Compression;
using System.Text;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json.Linq;

internal static partial class Program
{
    private static void MasterDmNoteMaskRoundTrip(StorageAuditWorkspace workspace)
    {
        const string embeddedPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGP4z2D0HwAFZAIxz7QhCgAAAABJRU5ErkJggg==";
        const string convertedPng = "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR4nGMwYjD6DwACMAFkcbbIiQAAAABJRU5ErkJggg==";
        const string svg = "<svg xmlns='http://www.w3.org/2000/svg'><path d='M1 0L0 1'/></svg>";
        string svgUrl = "url(data:image/svg+xml;base64," + Convert.ToBase64String(Encoding.UTF8.GetBytes(svg)) + ")";
        string pngUrl = "url(data:image/png;base64," + embeddedPng + ")";
        string sender = workspace.CreateCase("mask-sender");
        var viewer = MasterViewer("Original", 6, "Original");
        var resolve = Method(typeof(KeyViewer), "ResolveCustomImagePath").CreateDelegate<Func<string, string>>();

        List<FmNode> Import(string tab, string css, params string[] classes)
        {
            var keys = new JArray(classes.Select((cls, index) => new JObject
            {
                ["dx"] = index * 64, ["dy"] = 20, ["className"] = cls, ["displayText"] = tab,
                ["backgroundColor"] = "#00ff00", ["borderWidth"] = 3, ["borderColor"] = "#ff0000"
            }));
            var document = new JObject
            {
                ["keyPositions"] = new JObject { ["test"] = keys },
                ["keys"] = new JObject { ["test"] = new JArray(classes.Select(_ => "A")) },
                ["useCustomCSS"] = true, ["customCSS"] = new JObject { ["content"] = css }
            };
            string path = Path.Combine(sender, tab + ".json");
            File.WriteAllText(path, document.ToString());
            object?[] args = { path, null };
            if (!(bool)Method(typeof(KeyViewer), "ImportDmNotePresetFile").Invoke(viewer, args)!)
                throw new InvalidOperationException("DM Note import: " + args[1]);
            return KeyViewer.Settings.Data.CustomNodes;
        }

        string badgeSvg = ".badge::before{mask-image:" + svgUrl + ";}";
        var waiting = Import("Waiting", badgeSvg, "badge").Single();
        string icons = Path.Combine(sender, "CustomImages", "dmnote-icons");
        string reservedPng = Path.Combine(icons, "badge.png");
        Check(File.ReadAllText(Path.Combine(icons, "badge.svg")) == svg && !File.Exists(reservedPng),
            "an SVG import publishes its source while reserving the sibling name for manual conversion");

        string existingRaster = Path.Combine(icons, "badge.raster.png");
        File.WriteAllBytes(existingRaster, Convert.FromBase64String(convertedPng));
        // The last .other rule changes a different property, so it must not change the mask winner.
        string rasterCss = ".other::before{mask-image:" + svgUrl + ";}.badge::before{mask-image:" + pngUrl
            + ";}.other::before{--logo-color:red;}";
        var masks = Import("Raster", rasterCss, "badge other", "other badge");
        Check(!File.Exists(reservedPng) && File.ReadAllText(Path.Combine(icons, "badge.svg")) == svg
            && File.ReadAllBytes(existingRaster).SequenceEqual(Convert.FromBase64String(convertedPng)),
            "a later same-class raster import cannot publish into another profile's pending SVG conversion");
        string rasterPath = masks[0].DmNoteIconPath;
        Check(!string.IsNullOrEmpty(rasterPath) && rasterPath == masks[1].DmNoteIconPath
            && File.ReadAllBytes(resolve(rasterPath)).SequenceEqual(Convert.FromBase64String(embeddedPng)),
            "both className orders select the last stylesheet mask declaration, not the last unrelated rule");
        Check(masks.All(n => n.NodeType == 0 && n.KeyBind == "A" && n.CustomText == "Raster" && !n.HideLabel
                && n.BorderThickness == 3 && n.Bg[1] == 1 && n.Outline[0] == 1 && string.IsNullOrEmpty(n.ImagePath))
            && waiting.NodeType == 0 && waiting.DmNoteIconPath == "dmnote-icons/badge.png",
            "a pseudo-element supplies only the icon path; the bound key, face, label and border survive");
        string reverseCss = ".badge::before{mask-image:" + pngUrl + ";}.other::before{mask-image:" + svgUrl + ";}";
        var reversed = Import("Reversed", reverseCss, "badge other", "other badge");
        Check(reversed.All(n => n.DmNoteIconPath == "dmnote-icons/other.png"),
            "reversing the stylesheet declarations reverses the chosen mask for both className orders");
        File.WriteAllBytes(reservedPng, Convert.FromBase64String(convertedPng));
        var reimport = Import("Combined", rasterCss, "badge other", "other badge");
        Check(reimport[0].DmNoteIconPath == rasterPath && File.ReadAllBytes(reservedPng).SequenceEqual(Convert.FromBase64String(convertedPng))
            && File.ReadAllBytes(resolve(rasterPath)).SequenceEqual(Convert.FromBase64String(embeddedPng)),
            "retrying raster import after conversion leaves both profiles' distinct PNG files unchanged");

        // Put both same-class masks into one shareable layout and install it on a fresh recipient.
        FmNode converted = waiting.Clone();
        converted.Id = KeyViewer.Settings.Data.CustomNodeNextId++;
        reimport.Add(converted);
        Method(typeof(KeyViewer), "BeginPackageExportCore").Invoke(viewer, new object[] { "Combined", 0f, 0, 0 });
        FinishStorageAuditPackageJob(viewer);
        string package = Path.Combine(sender, "Packages", "Combined.jkv");
        using (var zip = ZipFile.OpenRead(package))
        {
            var nodes = (JArray)JObject.Parse(ReadStorageAuditEntry(zip, "settings.json"))["CustomNodes"]!;
            string directName = nodes[0]!.Value<string>("DmNoteIconPath")!;
            string convertedName = nodes[2]!.Value<string>("DmNoteIconPath")!;
            Check(directName == Path.GetFileName(rasterPath) && convertedName == "badge.png" && directName != convertedName
                && zip.GetEntry("assets/" + directName) != null && zip.GetEntry("assets/" + convertedName) != null,
                "the flat .jkv contains distinct assets and portable icon references for both same-class masks");
        }
        Check(reimport[0].DmNoteIconPath == rasterPath && converted.DmNoteIconPath == "dmnote-icons/badge.png",
            "export rewrites icon paths only in the package, not in the live layout");

        string recipient = workspace.CreateCase("mask-recipient");
        string packages = Directory.CreateDirectory(Path.Combine(recipient, "Packages")).FullName;
        File.Copy(package, Path.Combine(packages, "Combined.jkv"));
        viewer = MasterViewer("Original", 6, "Original");
        Method(typeof(KeyViewer), "BeginPackageImport").Invoke(viewer, new object[] { "Combined" });
        FinishStorageAuditPackageJob(viewer);
        var installed = KeyViewer.Settings.Data.CustomNodes;
        Check(installed.Count == 3 && installed.All(n => n.NodeType == 0 && n.KeyBind == "A" && string.IsNullOrEmpty(n.ImagePath))
            && File.ReadAllBytes(resolve(installed[0].DmNoteIconPath)).SequenceEqual(Convert.FromBase64String(embeddedPng))
            && File.ReadAllBytes(resolve(installed[2].DmNoteIconPath)).SequenceEqual(Convert.FromBase64String(convertedPng)),
            "import on a clean recipient restores both actual icon images on ordinary keys");
    }
}
