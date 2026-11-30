using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;

internal static partial class Program
{
    // Exercise the production catalogue/identity resolver without calling Unity native code.
    // Font assets, native unloading and baking are outside this test's boundary.
    private static void FontSelectionRegressions()
    {
        Type type = typeof(KeyViewer);
        var fonts = new List<FontEntry>();
        var index = Method(type, "ResolveFontSelectionIndex")
            .CreateDelegate<Func<ProfileData, IList<FontEntry>, int>>();
        FontEntry Entry(string name)
        {
            var entry = (FontEntry)RuntimeHelpers.GetUninitializedObject(typeof(FontEntry));
            entry.name = name;
            return entry;
        }
        var first = Entry("First");
        var selected = Entry("Custom: Selected");
        var other = Entry("Other");
        var profile = new ProfileData { FontName = selected.name, FontIndex = 1 };
        FontEntry? resolve()
        {
            int resolvedIndex = index(profile, fonts);
            return resolvedIndex < 0 ? null : fonts[resolvedIndex];
        }
        try
        {
            fonts.Clear();
            fonts.AddRange(new[] { first, selected, other });
            Check(ReferenceEquals(resolve(), selected) && profile.FontIndex == 1,
                "font identity resolves the initially selected font");

            fonts.RemoveAt(0); // Scene cleanup: the selected entry moves; Other takes its old slot.
            Check(ReferenceEquals(resolve(), selected) && profile.FontIndex == 0,
                "font list pruning synchronizes the picker index with the selected font name");
            Check(profile.FontIndex != fonts.IndexOf(other),
                "clicking the font in the old index is not mistaken for the unchanged selection");

            fonts.Insert(0, first);
            fonts.Reverse();
            Check(ReferenceEquals(resolve(), selected) && profile.FontIndex == fonts.IndexOf(selected),
                "font insertion and reordering retain the selected identity and highlight");

            profile.FontName = "custom: selected";
            profile.FontIndex = 0;
            Check(ReferenceEquals(resolve(), selected) && profile.FontIndex == fonts.IndexOf(selected)
                && profile.FontName == "custom: selected",
                "font identity matching is case insensitive without rewriting the saved name");

            fonts.Remove(selected);
            string requestedName = profile.FontName;
            Check(resolve() != null && profile.FontName == requestedName,
                "a temporarily unavailable font keeps its requested name while using a fallback");
            fonts.Add(selected);
            Check(ReferenceEquals(resolve(), selected) && profile.FontIndex == fonts.Count - 1,
                "a font returning in a different slot restores its identity without another click");

            profile.FontName = "";
            profile.FontIndex = fonts.IndexOf(other);
            Check(ReferenceEquals(resolve(), other) && profile.FontName == other.name,
                "legacy index-only font selection captures its name before the list can change");
            fonts.Reverse();
            Check(ReferenceEquals(resolve(), other) && profile.FontIndex == fonts.IndexOf(other),
                "legacy selection remains the same font after a later list reorder");

            fonts.Clear();
            Check(resolve() == null && profile.FontName == other.name,
                "an empty font list does not erase the user's selected font name");
        }
        finally
        {
            fonts.Clear();
        }
    }
}
