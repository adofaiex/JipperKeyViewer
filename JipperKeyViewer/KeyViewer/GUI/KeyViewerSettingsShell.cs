using UnityEngine;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private readonly int[] rememberedPages = new int[TabCount];
        private float pageProgress = 1f;
        private float rootMarker = -1f, childMarker = -1f;
        private Rect tabMarker;
        private bool revealSelection;
        private bool followMenuReveal;
        private int requestedCategory = -1, requestedPage = -1;
        private GUIStyle navigationSource, navigationLabel;

        // Settings and FreeMake share the same title, card and footer baselines.
        internal static Rect WorkspaceBounds(Vector2 size, bool floating)
        {
            float margin = Mathf.Clamp(size.x * 0.06f - 20f, 16f, 96f);
            float top = Mathf.Clamp(size.y * 0.12f, 64f, 132f);
            return Rect.MinMaxRect(margin, top, size.x - margin, size.y - (floating ? 42f : 92f));
        }

        private Rect WorkspaceFooter(Rect bounds) => new Rect(bounds.x, bounds.yMax + (floating ? 0f : 8f),
            bounds.width, floating ? 38f : 52f);

        private bool DrawWorkspaceHeader(Rect area, Rect title, string name, string caption)
        {
            bool close;
            if (floating)
            {
                KeyViewerUiTheme.ShadowLabel(new Rect(24f, 10f, title.xMax - 24f, 28f), caption, KeyViewerUiTheme.Caption);
                close = KeyViewerUiTheme.ButtonAt(new Rect(area.width - 48f, 8f, 36f, 32f), new GUIContent("×", I18n.Tr("settings_close")));
            }
            else
            {
                close = KeyViewerUiTheme.ButtonAt(new Rect(title.x, title.y - 56f, title.width, 44f),
                    "‹   " + I18n.Tr("settings_back"), KeyViewerUiTheme.NavTextStyle);
            }
            if (close)
            {
                ToggleSettingsWindow();
                return true;
            }
            var content = new GUIContent(name);
            var style = KeyViewerUiTheme.SettingsTitleStyle;
            if (title.width < 180f || style.CalcSize(content).x > title.width) style = KeyViewerUiTheme.SmallTitle;
            KeyViewerUiTheme.ShadowLabel(title, name, style);
            return false;
        }

        private void DrawSettingsWindowContents(int id)
        {
            ApplyWorkspaceAppearance();
            // Change the page at Layout so every event in the same pass sees identical controls.
            if (Event.current.type == EventType.Layout)
            {
                if (requestedCategory >= 0) SelectSettingsCategoryFromNavigation(requestedCategory);
                else if (requestedPage >= 0 && requestedPage != settingsGuiSubTab)
                {
                    settingsGuiSubTab = requestedPage;
                    ResetSettingsPage();
                }
                requestedCategory = requestedPage = -1;
            }
            EnsureSettingsNavigationLabels();
            Rect area = new Rect(Vector2.zero, settingsRect.size);
            Rect bounds = WorkspaceBounds(area.size, floating);
            float left = Mathf.Clamp(area.width * 0.32f - 60f, 180f, 440f);
            Rect actions = new Rect(left, floating ? 6f : bounds.y - 52f,
                (floating ? area.width - 56f : bounds.xMax) - left, 36f);
            CancelClearConfirmationOutsidePointer(Event.current,
                new Rect(actions.xMax - SettingsActionsWidth, actions.y + 1f, SettingsActionsWidth, actions.height - 2f));
            if (floating) HandleSettingsGesture(area, area.width - 56f - SettingsActionsWidth);
            var title = new Rect(bounds.x, bounds.y, left - bounds.x - 16f, 56f);
            if (DrawWorkspaceHeader(area, title, I18n.Tr("settings_title"), "Jipper Key Viewer")) return;
            DrawSettingsNavigationRail(new Rect(title.x, title.y, title.width, area.height - title.y - 20f));
            Rect right = Rect.MinMaxRect(left, bounds.y, bounds.xMax, bounds.yMax);
            Color color = GUI.color;
            float reveal = Mathf.SmoothStep(0f, 1f, pageProgress);
            if (followMenuReveal && !horizontalTabs)
                reveal = Mathf.Min(reveal, MenuReveal(settingsGuiTab, settingsGuiSubTab));
            float slide = (1f - reveal) * 10f;
            if (!horizontalTabs) GUI.color = color * new Color(1, 1, 1, reveal);
            float bodyY = DrawPageHeading(right, slide);
            GUI.color = color;
            Rect body = new Rect(left, bodyY, right.width, right.yMax - bodyY);
            GUI.Box(body, GUIContent.none, KeyViewerUiTheme.ContentCardStyle);
            bool enabled = GUI.enabled;
            GUI.enabled = enabled && reveal > KeyViewerUiTheme.InputRevealThreshold;
            GUI.color = color * new Color(1, 1, 1, reveal);
            colorPickerFieldSeq = sliderFieldSeq = 0;
            BeginTextInputPass();
            GUILayout.BeginArea(new Rect(body.x + 10f, body.y + 8f + slide, body.width - 20f, body.height - 16f));
            try
            {
                DrawSaveFailureBanner();
                settingsContentScroll = GUILayout.BeginScrollView(settingsContentScroll,
                    GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                try
                {
                    GUILayout.Space(6f);
                    DrawProfileMigrationRecovery();
                    DrawSettingsPageContent();
                    GUILayout.Space(8f);
                }
                finally { GUILayout.EndScrollView(); }
            }
            finally
            {
                GUILayout.EndArea();
                EndTextInputPass();
                GUI.color = color;
                GUI.enabled = enabled;
            }
            // Only text fields in this window have control names. Update polls bindings
            // before the next OnGUI, so relinquish capture as soon as the field gains focus.
            if (Event.current.type != EventType.Layout)
            {
                settingsEditingText = !string.IsNullOrEmpty(GUI.GetNameOfFocusedControl());
                if (settingsEditingText && SelectedKey >= 0 && changeState != 1)
                {
                    SelectedKey = -1;
                    changeState = 0;
                }
            }
            DrawSettingsActions(actions);
            if (!floating) KeyViewerUiTheme.Label(WorkspaceFooter(right),
                "Esc   ·   " + I18n.Tr("settings_back"), KeyViewerUiTheme.Caption);
            KeyViewerUiTheme.DrawTooltip(Event.current.mousePosition, area.size);
        }

        private void ResetSettingsPage()
        {
            pendingClear = ClearAction.None;
            settingsEditingText = false;
            settingsContentScroll = Vector2.zero;
            revealSelection = true;
            followMenuReveal = false;
            pageProgress = 0f;
            GUI.FocusControl(null);
            BeginTextInputPass();
            EndTextInputPass();
            KeyViewerUiTheme.ResetInteractions();
        }

        private const float SettingsActionsWidth = 328f;

        private enum ClearAction { None, Counts, Canvas }
        private ClearAction pendingClear;

        private void RequestClear(ClearAction action)
        {
            pendingClear = action;
            GUI.FocusControl(null);
            GUIUtility.keyboardControl = 0;
            SelectedKey = -1;
            changeState = 0;
            CancelEditorNodeCapture();
        }

        // Put Cancel under the original pointer, so a double-click cannot confirm a reset.
        private bool DrawClearConfirmation(Rect area, float cancelWidth, ClearAction action)
        {
            if (pendingClear != action) return false;
            Rect cancel = new Rect(area.xMax - cancelWidth, area.y, cancelWidth, area.height);
            Rect confirm = new Rect(area.x, area.y, area.width - cancelWidth - 8f, area.height);
            string label = action == ClearAction.Counts ? I18n.Tr("confirm_reset_counts")
                : string.Format(I18n.Tr("fm_confirm_wipe"), Settings.Data.CustomNodes.Count);
            if (KeyViewerUiTheme.ButtonAt(confirm, label, KeyViewerUiTheme.DangerButton))
            {
                pendingClear = ClearAction.None;
                if (action == ClearAction.Counts) ExecuteCountReset();
                else EditorWipeCanvas();
            }
            if (KeyViewerUiTheme.ButtonAt(cancel, I18n.Tr("pkg_cancel"))) pendingClear = ClearAction.None;
            return true;
        }

        private void CancelClearConfirmationOutsidePointer(Event e, Rect confirmationArea)
        {
            if (pendingClear != ClearAction.None && e.rawType == EventType.MouseDown
                && !confirmationArea.Contains(e.mousePosition))
                pendingClear = ClearAction.None;
        }

        private void DrawSettingsActions(Rect area)
        {
            float start = area.xMax - SettingsActionsWidth;
            KeyViewerUiTheme.Label(new Rect(area.x, area.y, start - area.x - 12f, area.height),
                Settings.CurrentProfile ?? string.Empty, KeyViewerUiTheme.Caption);
            if (DrawClearConfirmation(new Rect(start, area.y + 1f, SettingsActionsWidth, area.height - 2f),
                158f, ClearAction.Counts)) return;
            Rect toggle = new Rect(start, area.y, 170f, area.height);
            KeyViewerUiTheme.Label(new Rect(start, area.y, toggle.width - 62f, area.height),
                I18n.Tr("key_display"), KeyViewerUiTheme.Caption);
            bool enabled = KeyViewerUiTheme.SwitchAt(toggle, Settings.Data.Enabled);
            if (enabled != Settings.Data.Enabled)
            {
                Settings.Data.Enabled = enabled;
                SaveSettingsFromGui();
            }
            Rect reset = new Rect(toggle.xMax, area.y + 1f, area.xMax - toggle.xMax, area.height - 2f);
            if (KeyViewerUiTheme.ButtonAt(reset, I18n.Tr("reset_counts"), KeyViewerUiTheme.DangerButton))
                RequestClear(ClearAction.Counts);
        }

        private void DrawSettingsNavigationRail(Rect rail)
        {
            if (!settingsNavigationInitialized)
            {
                settingsNavigationExpanded[settingsGuiTab] = true;
                settingsNavigationProgress[settingsGuiTab] = 1f;
                settingsNavigationInitialized = revealSelection = true;
            }
            if (!floating) KeyViewerUiTheme.ShadowLabel(new Rect(rail.x + 2f, rail.y + 56f, rail.width, 24f), "Jipper Key Viewer", KeyViewerUiTheme.Caption);
            rail.yMin += floating ? 64f : 96f;
            float width = rail.width - 18f;
            float total = 0f, selectedTop = 0f, selectedBottom = 0f;
            for (int i = 0; i < TabCount; i++)
            {
                float start = total;
                total += NavigationHeight(i, -1, width);
                if (settingsGuiTab == i) { selectedTop = start; selectedBottom = total; }
                if (horizontalTabs) continue;
                for (int sub = 0; sub < SettingsSubPageKeys[i].Length; sub++)
                {
                    start = total;
                    total += NavigationHeight(i, sub, width);
                    if (settingsGuiTab == i && sub == settingsGuiSubTab && total > start)
                    {
                        selectedTop = start;
                        selectedBottom = total;
                    }
                }
            }
            if (revealSelection)
            {
                settingsNavScroll.y = Mathf.Min(selectedTop, Mathf.Max(settingsNavScroll.y, selectedBottom - rail.height));
                revealSelection = !horizontalTabs && settingsNavigationExpanded[settingsGuiTab]
                    && settingsNavigationProgress[settingsGuiTab] < 1f;
            }
            float maxScroll = Mathf.Max(0f, total - rail.height);
            settingsNavScroll.y = Mathf.Clamp(settingsNavScroll.y, 0f, maxScroll);
            settingsNavScroll = GUI.BeginScrollView(rail, settingsNavScroll, new Rect(0, 0, width, total), false, false,
                GUIStyle.none, GUI.skin.verticalScrollbar);
            float y = 0f;
            for (int i = 0; i < TabCount; i++)
            {
                DrawNavigationRow(i, -1, width, ref y);
                if (horizontalTabs) continue;
                for (int sub = 0; sub < SettingsSubPageKeys[i].Length; sub++)
                    DrawNavigationRow(i, sub, width, ref y);
            }
            GUI.EndScrollView();
            KeyViewerUiTheme.ScrollEdgeFade(new Rect(rail.x, rail.y, width, rail.height),
                28f, settingsNavScroll.y > 0.5f, settingsNavScroll.y < maxScroll - 0.5f);
        }

        private float MenuReveal(int tab, int sub)
        {
            if (sub < 0) return 1f;
            int gaps = SettingsSubPageKeys[tab].Length - 1;
            float delay = Mathf.Min(0.075f, 0.36f / Mathf.Max(1, gaps));
            return Mathf.SmoothStep(0f, 1f, (settingsNavigationProgress[tab] - sub * delay) / (1f - gaps * delay));
        }

        private float NavigationHeight(int tab, int sub, float width)
        {
            float reveal = MenuReveal(tab, sub);
            if (reveal <= 0f) return 0f;
            bool root = sub < 0;
            var style = NavigationLabelStyle(root, true, width);
            string label = root ? cachedSettingsNavLabels[tab] : cachedSettingsAllSubNavLabels[tab][sub];
            float textHeight = style.CalcHeight(new GUIContent(label), Mathf.Max(1f, width - NavigationInset(root, width) - NavigationEndInset(root)));
            return Mathf.Max(root ? 42f : 34f, textHeight + 8f) * reveal;
        }

        private float NavigationInset(bool root, float width)
        {
            if (!root) return width < 140f ? 24f : 40f;
            return width < 140f ? 30f : 40f;
        }

        private float NavigationEndInset(bool root) => root && !horizontalTabs ? 22f : 6f;

        internal static int NavigationFontSize(bool root, float width)
            => width < 120f ? 11 : width < 140f ? (root ? 14 : 12) : root ? 18 : 15;

        private GUIStyle NavigationLabelStyle(bool root, bool selected, float width)
        {
            var source = KeyViewerUiTheme.NavTextStyle;
            if (!ReferenceEquals(source, navigationSource))
            {
                navigationSource = source;
                navigationLabel = new GUIStyle(source);
            }
            navigationLabel.fontSize = NavigationFontSize(root, width);
            navigationLabel.fontStyle = selected ? FontStyle.Bold : FontStyle.Normal;
            navigationLabel.normal.textColor = selected ? (root ? KeyViewerUiTheme.Text : KeyViewerUiTheme.SelectionAccent) : KeyViewerUiTheme.Muted;
            return navigationLabel;
        }

        private void DrawNavigationRow(int tab, int sub, float width, ref float y)
        {
            float height = NavigationHeight(tab, sub, width);
            var rect = new Rect(0f, y, width, height);
            y += height;
            if (height < 1f) return;
            bool root = sub < 0;
            bool active = tab == settingsGuiTab && (root || sub == settingsGuiSubTab);
            float reveal = MenuReveal(tab, sub);
            bool interactive = root || (reveal > KeyViewerUiTheme.InputRevealThreshold && tab == settingsGuiTab);
            bool hover = interactive && rect.Contains(Event.current.mousePosition);
            var style = NavigationLabelStyle(root, active, width);
            Color before = GUI.color;
            GUI.color *= new Color(1f, 1f, 1f, reveal);
            KeyViewerUiTheme.DrawNavFeedback(tab, sub, rect, hover, active);
            if (root)
            {
                bool narrow = width < 140f;
                if (!horizontalTabs) KeyViewerUiTheme.DrawChevron(new Vector2(width - 12f, rect.center.y),
                    Mathf.SmoothStep(0f, 1f, settingsNavigationProgress[tab]));
                float size = narrow ? 14f : 20f;
                float iconX = narrow ? 10f : 12f;
                KeyViewerUiTheme.DrawMenuIcon(tab, new Rect(iconX, rect.center.y - size * 0.5f, size, size), active || hover);
            }
            if (active && Event.current.type == EventType.Repaint)
            {
                ref float marker = ref (root ? ref rootMarker : ref childMarker);
                float target = rect.center.y - 8f;
                float dt = Mathf.Min(Time.unscaledDeltaTime, 0.05f);
                marker = marker < 0 ? target : Mathf.Lerp(marker, target, 1f - Mathf.Exp(-18f * dt));
                KeyViewerUiTheme.DrawSelectionAccent(new Rect(root ? 2f : width < 140f ? 8f : 18f, marker, 2f, 16f));
            }
            float inset = NavigationInset(root, width);
            KeyViewerUiTheme.ShadowLabel(new Rect(inset, rect.y + 8f * (1f - reveal), Mathf.Max(1f, width - inset - NavigationEndInset(root)), height),
                root ? cachedSettingsNavLabels[tab] : cachedSettingsAllSubNavLabels[tab][sub], style);
            GUI.color = before;
            if (GUI.Button(rect, GUIContent.none, GUIStyle.none) && interactive)
            {
                if (root && (!horizontalTabs || !active)) requestedCategory = tab;
                else if (!root) requestedPage = sub;
            }
        }

        private float DrawPageHeading(Rect area, float slide)
        {
            if (!horizontalTabs)
            {
                KeyViewerUiTheme.ShadowLabel(new Rect(area.x, area.y + slide, area.width, 40f), cachedSettingsSubNavLabels[settingsGuiSubTab], KeyViewerUiTheme.PageTitleStyle);
                return area.y + 48f;
            }
            float x = area.x, y = area.y;
            for (int i = 0; i < cachedSettingsSubNavLabels.Length; i++)
            {
                var label = new GUIContent(cachedSettingsSubNavLabels[i]);
                float width = Mathf.Min(area.width, KeyViewerUiTheme.PageTitleStyle.CalcSize(label).x + 24f);
                if (x > area.x && x + width > area.xMax) { x = area.x; y += 40f; }
                var tab = new Rect(x, y, width, 40f);
                bool active = settingsGuiSubTab == i;
                KeyViewerUiTheme.DrawTabFeedback(i, tab, active);
                if (KeyViewerUiTheme.ButtonAt(tab, label, active ? KeyViewerUiTheme.TabOn : KeyViewerUiTheme.TabOff)) requestedPage = i;
                if (active && Event.current.type == EventType.Repaint)
                {
                    var target = new Rect(tab.x + 8f, tab.yMax - 3f, width - 16f, 2f);
                    tabMarker = KeyViewerUiTheme.AnimateMarker(tabMarker, target);
                    KeyViewerUiTheme.DrawSelectionAccent(tabMarker);
                }
                x += width;
            }
            return y + 48f;
        }

        private void DrawEditorLink(string key)
        {
            GUILayout.BeginVertical(KeyViewerUiTheme.Row);
            KeyViewerUiTheme.Label(I18n.Tr(key), KeyViewerUiTheme.Description, GUILayout.MinHeight(32f));
            if (KeyViewerUiTheme.Button(I18n.Tr("fm_open_editor"), KeyViewerUiTheme.PrimaryButton, GUILayout.Height(38f)))
                OpenFreeMakeEditor();
            GUILayout.EndVertical();
        }

        private int WindowPercentSlider(string label, int value)
        {
            float next = FloatSliderField(CachedFloatLabel(I18n.Tr(label)), value, 60, 100, "F0", arrowStep: 1f);
            return Mathf.Clamp(Mathf.RoundToInt(next), 60, 100);
        }

        private void DrawWindowPreferences()
        {
            var layout = WindowLayout;
            bool window = KeyViewerUiTheme.SwitchWithTip(layout.Floating, I18n.Tr("floating_window"), I18n.Tr("floating_tip"));
            bool tree = KeyViewerUiTheme.SwitchWithTip(!layout.HorizontalTabs, I18n.Tr("sidebar_groups"), I18n.Tr("sidebar_tip"));
            int width = WindowPercent(layout.WidthPercent), height = WindowPercent(layout.HeightPercent);
            if (!floating)
            {
                width = WindowPercentSlider("window_width", width);
                height = WindowPercentSlider("window_height", height);
            }
            if (KeyViewerUiTheme.Button(I18n.Tr("reset_default"), GUILayout.Height(32f)))
            {
                Settings.WindowLayout = new global::JipperKeyViewer.KeyViewer.Settings.SettingsWindowLayout();
                SaveWindowMetadata();
                return;
            }
            if (window == layout.Floating && tree == !layout.HorizontalTabs && width == WindowPercent(layout.WidthPercent)
                && height == WindowPercent(layout.HeightPercent)) return;
            layout.Floating = window;
            layout.HorizontalTabs = !tree;
            layout.WidthPercent = width;
            layout.HeightPercent = height;
            revealSelection = true;
            SaveSettingsFromGui();
        }
    }
}
