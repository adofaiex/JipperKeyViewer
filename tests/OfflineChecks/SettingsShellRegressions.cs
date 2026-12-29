using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json;
using UnityEngine;

internal static partial class Program
{
    private static void PanelShadowRegressions(Type theme)
    {
        var styles = EditorReviewInstructions(Method(theme, "ConfigureModernStyles"));
        var panelType = theme.GetNestedType("PanelShadow", System.Reflection.BindingFlags.NonPublic)!;
        Check(styles.Any(i => i.member?.Name == "BodyShadow") && styles.Any(i => i.member?.Name == "SectionShadow")
            && styles.Count(i => i.member?.Name == "ApplyTo" && i.member.DeclaringType == panelType) >= 3
            && styles.Any(i => i.member is System.Reflection.FieldInfo field && field.Name == "ProfileListItem")
            && EditorReviewInstructions(Method(panelType, "ApplyTo")).Any(i => i.member?.Name == "set_overflow"),
            "workspace, section and active profile-card styles draw their baked shadow outside their layout rectangles");
        Check(EditorReviewInstructions(Method(panelType, "CreateTexture")).Any(i => i.member?.Name == "Sample")
            && EditorReviewInstructions(Method(theme, "DrawWindowShadow")).Any(i => i.member?.Name == "SliceBorder"),
            "panel textures use the production shadow sampler and the floating shadow keeps its slice borders");

        var sample = Method(panelType, "Sample");
        var face = new Color(0.04f, 0.05f, 0.06f, 0.61f);
        foreach (string name in new[] { "FloatingShadow", "CanvasShadow", "BodyShadow", "SectionShadow" })
        {
            object layer = theme.GetField(name, Hidden)!.GetValue(null)!;
            Color? fill = name == "FloatingShadow" ? null : face;
            Color Pixel(float x, float y) => (Color)sample.Invoke(layer, new object?[] { x, y, fill, false })!;
            int pad = (int)Method(panelType, "get_Padding").Invoke(layer, null)!;
            int radius = (int)panelType.GetField("radius", Hidden)!.GetValue(layer)!;
            int offset = (int)panelType.GetField("offsetY", Hidden)!.GetValue(layer)!;
            float opacity = (float)panelType.GetField("opacity", Hidden)!.GetValue(layer)!;
            float edge = radius + offset + 4f;
            float near = Pixel(0, -edge - 0.5f).a;
            float middle = Pixel(0, -edge - pad * 0.5f).a;
            float far = Pixel(0, -edge - pad + 0.5f).a;
            Check(near > opacity * 0.4f && near > middle && middle > opacity * 0.03f && far == 0f,
                name + " casts a visible shadow below the face and fades to transparent before the texture ends");
            float side = Pixel(edge + 0.5f, 0).a;
            Check(near > side && side > Pixel(0, edge + 0.5f).a && Pixel(-edge - 0.5f, 0).a == side
                && Pixel(edge + 0.5f, -edge - 0.5f).a < side,
                name + " follows the rounded contour with symmetric sides and a downward offset");
            if (fill.HasValue) Check(Pixel(0, 0).Equals(face), name + " preserves the translucent face color");
        }
        float Strength(string name) => (float)panelType.GetField("opacity", Hidden)!
            .GetValue(theme.GetField(name, Hidden)!.GetValue(null))!;
        Check(Strength("CanvasShadow") > Strength("BodyShadow") && Strength("CanvasShadow") > Strength("SectionShadow")
            && styles.Any(i => i.member?.Name == "canvasCardStyle")
            && styles.Any(i => i.member?.Name == "contentCardStyle"),
            "the deep canvas well and lighter content surface keep distinct depth and styling");
        Color selection = (Color)theme.GetField("Selection", Hidden)!.GetValue(null)!;
        float spread = Mathf.Max(selection.r, Mathf.Max(selection.g, selection.b))
            - Mathf.Min(selection.r, Mathf.Min(selection.g, selection.b));
        Check(spread < 0.06f && theme.GetField("SelectionAccent", Hidden) != null,
            "selected surfaces use a neutral graphite fill with a separate muted steel-blue marker");
        Color primary = (Color)theme.GetField("PrimaryAction", Hidden)!.GetValue(null)!;
        Color primaryHover = (Color)theme.GetField("PrimaryActionHover", Hidden)!.GetValue(null)!;
        Check(primary.r > 0.3f && primary.r < 0.5f && primary.g < 0.55f && primary.b < 0.62f
            && primaryHover.r > primary.r && primaryHover.g > primary.g && primaryHover.b > primary.b,
            "primary actions use a restrained slate fill with a brighter hover state instead of pale cyan");
        static float Contrast(Color a, Color b)
        {
            static float Channel(float value)
            {
                value = Mathf.Clamp01(value);
                return value <= 0.04045f ? value / 12.92f : Mathf.Pow((value + 0.055f) / 1.055f, 2.4f);
            }
            float first = 0.2126f * Channel(a.r) + 0.7152f * Channel(a.g) + 0.0722f * Channel(a.b);
            float second = 0.2126f * Channel(b.r) + 0.7152f * Channel(b.g) + 0.0722f * Channel(b.b);
            return (Mathf.Max(first, second) + 0.05f) / (Mathf.Min(first, second) + 0.05f);
        }
        Color primaryText = (Color)theme.GetField("Text", Hidden)!.GetValue(null)!;
        Check(Contrast(primary, primaryText) >= 4.5f && Contrast(primaryHover, primaryText) >= 4.5f,
            "primary action text remains readable in normal and hover states");
        var buttonFace = EditorReviewInstructions(Method(theme, "DrawButtonFace"));
        Check(buttonFace.Any(i => i.opcode == System.Reflection.Emit.OpCodes.Ldc_I4_1)
            && buttonFace.Any(i => i.member?.Name == "DrawStyledContent"),
            "pressed buttons draw the active palette state without changing the control sequence");

        var sectionMenu = EditorReviewInstructions(Method(typeof(KeyViewer), "DrawEditorSectionMenu"));
        Check(sectionMenu.Any(i => i.member?.DeclaringType == typeof(GUI) && i.member.Name == "Box")
            && sectionMenu.Any(i => i.member?.Name == "get_EditorPanelStyle"),
            "the FreeMake section picker has a shadowed card surface behind its buttons");
    }

    private static void WorkspaceMotionRegressions(Type theme, Type viewerType, KeyViewer viewer)
    {
        var advance = Method(theme, "AdvanceMotion").CreateDelegate<Func<float, bool, float, float, float>>();
        float opened = advance(0f, true, 0.04f, 0.16f);
        float reversed = advance(opened, false, 0.02f, 0.16f);
        Check(Mathf.Approximately(opened, 0.25f) && Mathf.Approximately(reversed, 0.125f),
            "a partially opened control reverses from its current progress");
        Check(advance(0.1f, false, 0.05f, 0.1f) == 0f && advance(0.92f, true, 0.05f, 0.1f) == 1f
            && advance(0f, true, 1f, 0.1f) == 0.5f, "motion reaches exact endpoints and bounds large frame deltas");

        var beginFrame = Method(theme, "BeginFeedbackFrame").CreateDelegate<Action<int>>();
        var current = theme.GetField("feedback", Hidden)!;
        var previous = theme.GetField("previousFeedback", Hidden)!;
        beginFrame(21);
        var first = current.GetValue(null);
        beginFrame(21);
        Check(ReferenceEquals(first, current.GetValue(null)), "two IMGUI passes in one frame share control feedback");
        beginFrame(22);
        Check(ReferenceEquals(first, previous.GetValue(null)) && !ReferenceEquals(first, current.GetValue(null)),
            "a new frame advances repaint-only controls without requiring a Layout sample");

        var step = Method(viewerType, "AdvanceEditorMotion").CreateDelegate<Action<float>>(viewer);
        var presets = viewerType.GetField("fmPresetStripOpen", Hidden)!;
        var arrange = viewerType.GetField("fmArrangeStripOpen", Hidden)!;
        var strip = viewerType.GetField("visibleTools", Hidden)!;
        var progress = viewerType.GetField("toolsProgress", Hidden)!;
        presets.SetValue(viewer, true);
        step(0.04f);
        step(0.04f);
        float opening = (float)progress.GetValue(viewer)!;
        presets.SetValue(viewer, false);
        arrange.SetValue(viewer, true);
        step(0.02f);
        Check(strip.GetValue(viewer)!.ToString() == "Presets" && (float)progress.GetValue(viewer)! < opening,
            "a rapid tool switch keeps the outgoing strip until it is clipped");
        for (int i = 0; i < 6; i++) step(0.05f);
        Check(strip.GetValue(viewer)!.ToString() == "Arrange" && (float)progress.GetValue(viewer)! == 1f,
            "the last requested FreeMake strip becomes fully visible");
        arrange.SetValue(viewer, false);
        for (int i = 0; i < 3; i++) step(0.05f);
        Check(strip.GetValue(viewer)!.ToString() == "None" && (float)progress.GetValue(viewer)! == 0f,
            "closing the tool strip releases all reserved canvas space");
    }

    private static void SettingsShellRegressions()
    {
        Type type = typeof(KeyViewer);
        Type uiTheme = type.Assembly.GetType("JipperKeyViewer.KeyViewer.KeyViewerUiTheme", true)!;
        var edgeRect = Method(uiTheme, "ScrollEdgeRect");
        var top = (Rect)edgeRect.Invoke(null, new object[] { new Rect(8, 10, 132, 120), 28f, false })!;
        var bottom = (Rect)edgeRect.Invoke(null, new object[] { new Rect(8, 10, 132, 120), 28f, true })!;
        Check(top == new Rect(8, 10, 132, 28) && bottom == new Rect(8, 102, 132, 28)
            && (Rect)edgeRect.Invoke(null, new object[] { new Rect(8, 10, 132, 24), 28f, false })! == new Rect(8, 10, 132, 12),
            "navigation edge fades stay within the rail and never cover the scrollbar region");
        var fontSize = Method(type, "NavigationFontSize").CreateDelegate<Func<bool, float, int>>();
        Check(fontSize(false, 118) < fontSize(false, 128) && fontSize(true, 128) < fontSize(true, 180)
            && fontSize(false, 128) < fontSize(false, 180),
            "navigation labels scale down together when the floating window becomes narrow");
        var measureRow = EditorReviewInstructions(Method(type, "NavigationHeight"));
        var drawRow = EditorReviewInstructions(Method(type, "DrawNavigationRow"));
        Check(measureRow.Any(i => i.member?.Name == "NavigationLabelStyle")
            && measureRow.Any(i => i.member?.Name == "NavigationInset")
            && drawRow.Any(i => i.member?.Name == "NavigationLabelStyle")
            && drawRow.Any(i => i.member?.Name == "NavigationInset"),
            "narrow navigation measurement and drawing use the same font and inset rules");
        var railInstructions = EditorReviewInstructions(Method(type, "DrawSettingsNavigationRail"));
        var endScroll = railInstructions.FindIndex(i => i.member?.Name == "EndScrollView");
        var edgeFade = railInstructions.FindIndex(i => i.member?.Name == "ScrollEdgeFade");
        Check(endScroll >= 0 && edgeFade > endScroll
            && !EditorReviewInstructions(Method(uiTheme, "ScrollEdgeFade")).Any(i => i.member?.Name == "GetControlID"),
            "navigation overflow fades draw after the rail scroll view without adding controls");
        var themedSkin = EditorReviewInstructions(Method(uiTheme, "EnsureThemedSkin"));
        Check(themedSkin.Any(i => i.member?.Name == "fieldFocusedTexture")
            && themedSkin.Any(i => i.member?.Name == "get_focused")
            && themedSkin.Any(i => i.member?.Name == "set_background"),
            "native text fields receive a dedicated rounded focused background");
        Check(EditorReviewInstructions(Method(type, "DrawProfileSection")).Any(i => i.member?.Name == "SectionRule")
            && EditorReviewInstructions(Method(type, "DrawProfileFoldout")).Any(i => i.member?.Name == "QuietDisclosure")
            && EditorReviewInstructions(Method(type, "DrawProfileList")).Any(i => i.member?.Name == "ProfileChoice"),
            "profile headings, selected items and actions use distinct surfaces");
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

        var fitZoom = Method(type, "EditorFitZoom").CreateDelegate<Func<Vector2, Vector2, float>>();
        float smallestFit = fitZoom(new Vector2(164f, 204f), new Vector2(1920f, 1080f));
        Vector2 fittedExtent = new Vector2(1920f, 1080f) * smallestFit;
        Check(Mathf.Approximately(smallestFit, 132f / 1920f)
            && Mathf.Approximately(fittedExtent.x, 132f) && fittedExtent.y <= 172f,
            "Fit canvas accounts for the usable width in a minimum-size FreeMake view");
        float wideFit = fitZoom(new Vector2(164f, 204f), new Vector2(3840f, 1080f));
        var dragDelta = Method(type, "EditorDragDelta").CreateDelegate<Func<Vector2, Vector2, float, Vector2>>();
        Check(wideFit * 3840f <= 164f && Mathf.Approximately(
                dragDelta(Vector2.zero, new Vector2(12f, 0f), wideFit).x * wideFit, 12f),
            "a 32:9 canvas fits in a narrow editor and dragging follows the pointer at that zoom");

        var settingsShell = EditorReviewInstructions(Method(type, "DrawSettingsWindowContents"));
        var editorShell = EditorReviewInstructions(Method(type, "DrawFreeMakeWindow"));
        var confirmationCancel = EditorReviewInstructions(Method(type, "CancelClearConfirmationOutsidePointer"));
        Check(settingsShell.Any(i => i.member?.Name == "CancelClearConfirmationOutsidePointer")
            && editorShell.Any(i => i.member?.Name == "CancelClearConfirmationOutsidePointer")
            && confirmationCancel.Any(i => i.member?.Name == "get_rawType")
            && confirmationCancel.Any(i => i.member?.Name == "pendingClear"),
            "reset confirmations cancel from the original pointer event in both workspaces");

        var windowHost = EditorReviewInstructions(Method(type, "OnGUI"));
        Check(windowHost.Any(i => i.member?.Name == "DrawSettingsWindow")
            && windowHost.Any(i => i.member?.Name == "editorOpen")
            && !windowHost.Any(i => i.member?.Name == "Window")
            && windowHost.Any(i => i.member?.Name == "get_SettingsOpen"),
            "the component routes both workspaces through the same window host");
        var launcher = EditorReviewInstructions(Method(type, "DrawSettingsLauncher"));
        Check(launcher.Any(i => i.member?.Name == "launchSettings")
            && !launcher.Any(i => i.member?.Name == "Window"),
            "the loader callback queues opening the settings window outside its own GUI scope");
        var settingsEntry = EditorReviewInstructions(type.GetMethod("DrawSettingsWindow")!);
        Check(settingsEntry.Any(i => i.member?.Name == "DrawSettingsWindowContents")
            && settingsEntry.Any(i => i.member?.Name == "Window")
            && settingsEntry.Any(i => i.member?.Name == "Apply")
            && settingsEntry.Any(i => i.member?.Name == "Dispose"),
            "the standalone settings window restores the caller's GUI skin");
        Check(settingsEntry.Any(i => i.member?.Name == "editorOpen")
            && settingsEntry.Any(i => i.member?.Name == "DrawFreeMakeWindow")
            && settingsEntry.Any(i => i.member?.Name == "DrawFloatingBackdrop")
            && settingsEntry.Any(i => i.member?.Name == "DrawSettingsBackdrop"),
            "FreeMake and settings share the scaled host, glass and input shield");
        var editorContents = EditorReviewInstructions(Method(type, "DrawFreeMakeWindow"));
        Check(editorContents.Any(i => i.member?.Name == "DrawEditorLayerSidebar")
            && editorContents.Any(i => i.member?.Name == "HandleEditorCanvas")
            && editorContents.Any(i => i.member?.Name == "DrawEditorInspectorPane")
            && editorContents.Any(i => i.member?.Name == "get_CanvasCardStyle"),
            "the editor keeps its three work areas inside the settings theme");
        var settingsContents = EditorReviewInstructions(Method(type, "DrawSettingsWindowContents"));
        Check(new[] { "WorkspaceBounds", "DrawWorkspaceHeader", "WorkspaceFooter" }.All(shared =>
                settingsContents.Any(i => i.member?.Name == shared) && editorContents.Any(i => i.member?.Name == shared)),
            "settings and FreeMake use the same frame, title and footer layout");
        Check(settingsContents.Any(i => i.member?.Name == "DrawSettingsNavigationRail")
            && settingsContents.Any(i => i.member?.Name == "DrawSettingsPageContent")
            && settingsContents.Any(i => i.member?.Name == "get_ContentCardStyle"),
            "settings retain category navigation, page dispatch and a separate content surface");
        var effects = EditorReviewInstructions(Method(type, "DrawDisplaySection"));
        Check(effects.Any(i => i.member?.Name == "DrawEditorLink")
            && effects.Any(i => i.member?.Name == "DrawVisualEffectsSettings"),
            "visual effects provide a FreeMake entry for custom layouts and controls for fixed layouts");

        var bounds = Method(type, "SettingsBounds").CreateDelegate<Func<Vector2, SettingsWindowLayout, Rect>>();
        var viewport = new Vector2(1600, 900);
        var workspace = Method(type, "WorkspaceBounds").CreateDelegate<Func<Vector2, bool, Rect>>();
        Check(workspace(viewport, false) == new Rect(76, 108, 1448, 700),
            "both full-screen workspaces share the 108-unit title baseline and 808-unit card bottom");
        var compactFrame = workspace(new Vector2(720, 520), true);
        Check(Math.Abs(compactFrame.x - 23.2f) < 0.01f && Math.Abs(720 - compactFrame.xMax - compactFrame.x) < 0.01f
            && compactFrame.y == 64 && compactFrame.yMax == 478,
            "the smallest floating editor reserves symmetric margins and room for the title, footer and grip");
        var layout = JsonConvert.DeserializeObject<KeyViewerSettings>("{\"UiTab\":3}")!.WindowLayout;
        Check(!layout.Floating && !layout.HorizontalTabs && bounds(viewport, layout) == new Rect(0, 0, 1600, 900),
            "legacy metadata opens with a full viewport and expandable sidebar");
        layout.WidthPercent = 1;
        layout.HeightPercent = 110;
        Check(bounds(viewport, layout) == new Rect(320, 0, 960, 900),
            "settings percentages are bounded and keep the frame centered");
        layout.Floating = true;
        layout.Width = float.NaN;
        layout.Height = 560;
        Check(bounds(viewport, layout) == new Rect(320, 155, 960, 590),
            "a nonfinite saved size falls back to a centered floating window");
        layout.Width = 1;
        layout.Height = 1000;
        layout.X = -400;
        layout.Y = 800;
        Check(bounds(new Vector2(760, 540), layout) == new Rect(8, 8, 740, 524),
            "restoring on a smaller display keeps the title bar and resize grip in view");
        var editorBounds = Method(type, "EditorBounds").CreateDelegate<Func<Vector2, Rect, Rect>>();
        Check(editorBounds(viewport, default) == new Rect(120, 70, 1360, 760),
            "FreeMake starts with a centered canvas workspace independent of the settings window");
        Rect movedEditor = new Rect(72, 56, 920, 560);
        Check(editorBounds(viewport, movedEditor) == movedEditor
            && editorBounds(new Vector2(760, 540), movedEditor) == new Rect(8, 8, 744, 524),
            "the editor preserves a moved window and fits it to a smaller viewport");
        var editorRect = typeof(SettingsWindowLayout).GetProperty("EditorRect", Hidden)!;
        editorRect.SetValue(layout, movedEditor);
        string savedLayout = JsonConvert.SerializeObject(layout);
        var restoredLayout = JsonConvert.DeserializeObject<SettingsWindowLayout>(savedLayout)!;
        Check((Rect)editorRect.GetValue(restoredLayout)! == movedEditor && restoredLayout.X == -400
            && !savedLayout.Contains("EditorRect"), "FreeMake bounds round-trip independently of the settings window");
        Check(editorBounds(viewport, new Rect(float.NaN, 30, 920, 560)) == new Rect(340, 170, 920, 560)
            && editorBounds(viewport, new Rect(10, 20, float.PositiveInfinity, 560)) == editorBounds(viewport, default),
            "invalid persisted FreeMake coordinates or dimensions fall back to a usable window");

        var editorOpen = type.GetField("editorOpen", Hidden)!;
        var editingText = type.GetField("fmEditingText", Hidden)!;
        var canvasCalls = EditorReviewInstructions(Method(type, "HandleEditorCanvas"));
        Check(canvasCalls.Any(i => i.member?.DeclaringType == typeof(GUI) && i.member.Name == "BeginClip")
            && canvasCalls.Any(i => i.member?.DeclaringType == typeof(GUI) && i.member.Name == "EndClip")
            && !canvasCalls.Any(i => i.member?.DeclaringType == typeof(GUI) && i.member.Name == "BeginGroup"),
            "repaint-only canvas clipping preserves the following inspector controls' IDs and text focus");
        editorOpen.SetValue(viewer, true);
        Check(!viewer.CanToggleSettingsWithKey(KeyCode.Z, true) && !viewer.CanToggleSettingsWithKey(KeyCode.Delete, false)
            && viewer.CanToggleSettingsWithKey(KeyCode.Z, false), "editor shortcuts take priority over the Melon hotkey");
        editingText.SetValue(viewer, true);
        Check(!viewer.CanToggleSettingsWithKey(KeyCode.K, false) && viewer.CanToggleSettingsWithKey(KeyCode.F1, false),
            "editing a FreeMake text field protects typed letters while keeping the default function key available");
        editingText.SetValue(viewer, false);
        editorOpen.SetValue(viewer, false);
        var settingsText = type.GetField("settingsEditingText", Hidden)!;
        var open = type.GetProperty("SettingsOpen")!;
        open.SetValue(viewer, true);
        settingsText.SetValue(viewer, true);
        Check(!viewer.CanToggleSettingsWithKey(KeyCode.A, false) && !viewer.CanToggleSettingsWithKey(KeyCode.V, true)
            && viewer.CanToggleSettingsWithKey(KeyCode.F1, false), "settings text protects letters and paste from Melon hotkeys");
        settingsText.SetValue(viewer, false);
        Check(viewer.CanToggleSettingsWithKey(KeyCode.A, false), "a letter hotkey works after leaving a settings field");
        viewer.CancelBindingWithEscape();
        Check(viewer.SettingsOpen && (bool)type.GetField("settingsEscapeHeld", Hidden)!.GetValue(viewer)!,
            "Escape during binding capture leaves settings open and consumes the subsequent window keydown");
        open.SetValue(viewer, false);

        Type theme = type.Assembly.GetType("JipperKeyViewer.KeyViewer.KeyViewerUiTheme", true)!;
        var labelDrawing = EditorReviewInstructions(Method(theme, "LabelLayout"));
        var styledDrawing = EditorReviewInstructions(Method(theme, "DrawStyledContent"));
        Check(labelDrawing.Any(i => i.member?.Name == "GetRect")
            && labelDrawing.Count(i => i.member?.DeclaringType == typeof(GUI) && i.member.Name == "Label") == 1
            && !labelDrawing.Any(i => i.member?.Name == "GetControlID")
            && styledDrawing.Any(i => i.member?.Name == "DrawTextShadow")
            && styledDrawing.Any(i => i.member?.DeclaringType == typeof(GUIStyle) && i.member.Name == "Draw")
            && !styledDrawing.Any(i => i.member?.Name == "GetControlID"),
            "shadowed labels retain one layout and control draw while decorative text remains ID-free");
        Check(EditorReviewInstructions(Method(type, "DrawSettingsNavigationRail")).Any(i => i.member?.Name == "ScrollEdgeFade")
            && !EditorReviewInstructions(Method(theme, "ScrollEdgeFade")).Any(i => i.member?.Name == "GetControlID"),
            "navigation overflow feedback is drawn independently from interactive controls");
        PanelShadowRegressions(theme);
        WorkspaceMotionRegressions(theme, type, viewer);
        Check(settingsContents.Any(i => i.member?.Name == "ApplyWorkspaceAppearance")
            && editorContents.Any(i => i.member?.Name == "ApplyWorkspaceAppearance")
            && EditorReviewInstructions(Method(type, "ApplyWorkspaceAppearance")).Any(i => i.member?.Name == "set_color"),
            "both IMGUI windows apply the fade inside their own draw callbacks");
        Check(!EditorReviewInstructions(Method(type, "EditorHandleHit")).Any(i => i.member?.Name == "LayerSelection")
            && EditorReviewInstructions(Method(type, "DrawEditorResizeHandles")).Any(i => i.member?.Name == "LayerSelection"),
            "selection animation changes handle rendering while keeping the full hit target");
        var glass = EditorReviewInstructions(Method(theme, "DrawGlass"));
        Check(glass.Count(i => i.member is System.Reflection.MethodInfo draw && draw.Name == "DrawTexture"
                && draw.GetParameters().Length == 8 && draw.GetParameters()[7].ParameterType == typeof(float)) == 2
            && !glass.Any(i => i.member?.Name == "DrawTextureWithTexCoords"),
            "both the cropped backdrop and its tint use the rounded texture overload");
        var floating = EditorReviewInstructions(Method(type, "DrawFloatingBackdrop"));
        var release = EditorReviewInstructions(Method(type, "ReleaseBackdrop"));
        Check(floating.Any(i => i.member?.Name == "Blit") && floating.Any(i => i.member?.Name == "DrawGlass")
            && release.Any(i => i.member?.Name == "ReleaseFloatingBackdrop"),
            "floating glass is cropped before drawing and released with its source");
        var gesture = EditorReviewInstructions(Method(type, "HandleSettingsGesture"));
        var motion = EditorReviewInstructions(Method(type, "ContinueWindowGesture"));
        Check(gesture.Any(i => i.member?.Name == "DrawResizeGrip")
            && motion.Any(i => i.member?.Name == "set_EditorRect")
            && editorContents.Any(i => i.member?.Name == "HandleSettingsGesture")
            && settingsContents.Any(i => i.member?.Name == "HandleSettingsGesture"),
            "settings and FreeMake share grip handling with independent bounds");
        var finishPointer = EditorReviewInstructions(Method(type, "FinishEditorPointerBeforeWindowControls"));
        Check(finishPointer.Any(i => i.member?.Name == "settingsPointer")
            && finishPointer.Any(i => i.member?.Name == "editorRect"),
            "outside-canvas release uses the scaled pointer relative to the editor window");
        int pointerSample = settingsEntry.FindIndex(i => i.member?.Name == "settingsPointer");
        int capturedMotion = settingsEntry.FindIndex(i => i.member?.Name == "ContinueWindowGesture");
        Check(pointerSample >= 0 && capturedMotion > pointerSample
            && capturedMotion < settingsEntry.FindIndex(i => i.member?.Name == "Window")
            && motion.Any(i => i.member?.Name == "settingsPointer")
            && motion.Any(i => i.member?.Name == "EndSettingsGesture"),
            "captured drags and releases outside the old window bounds run before window dispatch");
        Check(pointerSample >= 0 && pointerSample < settingsEntry.FindIndex(i => i.member?.Name == "set_matrix")
            && gesture.Any(i => i.member?.Name == "settingsPointer")
            && !gesture.Any(i => i.member?.Name == "GUIToScreenPoint"),
            "scaled settings drags and releases use the same pointer space outside the moving window");
        var cell = Method(theme, "SegmentCell").CreateDelegate<Func<Rect, int, int, Rect>>();
        var hit = Method(theme, "HitSegment").CreateDelegate<Func<Rect, int, int, Vector2, int>>();
        var marker = Method(theme, "SegmentMarker").CreateDelegate<Func<Rect, Rect>>();
        Rect grid = new Rect(18, 37, 491, 60);
        Rect fourKeys = cell(grid, 5, 2);
        Rect fourteenKeys = cell(grid, 5, 7);
        Check(hit(grid, 5, 9, fourKeys.center) == 2 && hit(grid, 5, 9, fourteenKeys.center) == 7,
            "foot key rows resolve clicks to the matching cell at a nonzero origin");
        Check(marker(fourKeys).yMax == fourKeys.yMax && marker(fourteenKeys).yMax == grid.yMax
            && marker(fourKeys).center.x == fourKeys.center.x,
            "the 4K selection line stays below 4K rather than moving under 14K");
        Check(marker(cell(grid, 2, 0)).yMax < cell(grid, 2, 2).y,
            "the FreeMake Key selection line stays in the first row above Total");
        Check(hit(grid, 5, 9, new Vector2(fourKeys.xMax + 2, fourKeys.center.y)) == -1
            && hit(grid, 5, 9, new Vector2(fourKeys.center.x, fourKeys.yMax + 2)) == -1
            && hit(grid, 5, 9, cell(grid, 5, 9).center) == -1,
            "row gaps, column gaps and the vacant last cell do not change selection");
    }
}
