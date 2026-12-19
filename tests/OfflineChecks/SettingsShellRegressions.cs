using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using UnityEngine;

internal static partial class Program
{
    private static void SettingsShellRegressions()
    {
        Type type = typeof(KeyViewer);
        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(type);
        var selectedTab = type.GetField("settingsGuiTab", Hidden)!;
        var selectedSubTab = type.GetField("settingsGuiSubTab", Hidden)!;
        var contentScroll = type.GetField("settingsContentScroll", Hidden)!;
        selectedTab.SetValue(viewer, 2);
        selectedSubTab.SetValue(viewer, 3);
        contentScroll.SetValue(viewer, new Vector2(12f, 48f));
        Method(type, "SelectSettingsTab").CreateDelegate<Action<int>>(viewer)(2);
        Check((int)selectedSubTab.GetValue(viewer)! == 0
            && (Vector2)contentScroll.GetValue(viewer)! == Vector2.zero,
            "clicking the open category returns to its first page and resets the content scroll");

        var ensureLabels = Method(type, "EnsureSettingsNavigationLabels").CreateDelegate<Action>(viewer);
        selectedTab.SetValue(viewer, 3);
        ensureLabels();
        var labelsField = type.GetField("cachedSettingsSubNavLabels", Hidden)!;
        string[] rainLabels = (string[])((string[])labelsField.GetValue(viewer)!).Clone();
        selectedTab.SetValue(viewer, 4);
        ensureLabels();
        string[] keyLabels = (string[])labelsField.GetValue(viewer)!;
        Check(rainLabels.Length == keyLabels.Length && rainLabels[0] != keyLabels[0],
            "switching between categories with the same number of subpages refreshes the tree labels");
        selectedTab.SetValue(viewer, 2);
        ensureLabels();
        string[] displayLabels = (string[])labelsField.GetValue(viewer)!;
        Check(displayLabels.Length == 5 && displayLabels[1] != displayLabels[2],
            "display settings split key visibility, text shadow, effects and animation into separate pages");

        var expandedField = type.GetField("settingsNavigationExpanded", Hidden)!;
        var expanded = new bool[6];
        expandedField.SetValue(viewer, expanded);
        expanded[2] = true;
        var selectCategory = Method(type, "SelectSettingsCategoryFromNavigation").CreateDelegate<Action<int>>(viewer);
        selectCategory(2);
        Check(!expanded[2], "clicking the open navigation category collapses its child pages");
        selectCategory(2);
        Check(expanded[2], "clicking a collapsed active category reveals its child pages again");

        var progressField = type.GetField("settingsNavigationProgress", Hidden)!;
        var progress = new float[6];
        progress[2] = 1f;
        progressField.SetValue(viewer, progress);
        expanded[2] = false;
        type.GetField("settingsNavigationInitialized", Hidden)!.SetValue(viewer, true);
        Method(type, "AdvanceSettingsNavigationAnimation").CreateDelegate<Action<float>>(viewer)(0.11f);
        Check(Mathf.Approximately(progress[2], 0.5f),
            "navigation disclosure animation advances independently of IMGUI draw events");

        Check(type.GetField("fmLayerScroll", Hidden) != null
            && type.GetField("fmPropsScroll", Hidden) != null,
            "FreeMake keeps layer and inspector scrolling independent");

        var settingsEntry = EditorReviewInstructions(type.GetMethod("DrawSettingsWindow")!);
        Check(settingsEntry.Any(i => i.member?.Name == "DrawSettingsWindowContents")
            && settingsEntry.Any(i => i.member?.Name == "Apply")
            && settingsEntry.Any(i => i.member?.Name == "Dispose"),
            "the UMM/Melon callback draws the themed settings shell in its existing host and restores the host skin");
        Check(settingsEntry.Any(i => i.member?.Name == "editorOpen"),
            "the settings shell yields while the root-level FreeMake workspace is open");
        var settingsContents = EditorReviewInstructions(Method(type, "DrawSettingsWindowContents"));
        Check(settingsContents.Any(i => i.member?.Name == "DrawSettingsNavigationRail")
            && settingsContents.Any(i => i.member?.Name == "DrawSettingsPageContent")
            && settingsContents.Any(i => i.member?.Name == "get_ContentCardStyle"),
            "the host settings content keeps its category navigation, page dispatch and raised content card");
    }
}
