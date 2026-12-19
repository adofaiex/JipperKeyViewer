// Settings GUI window drawn inside UnityModManager / MelonLoader / 在 UnityModManager / MelonLoader 内绘制的设置 GUI 窗口
// Main window shell: hierarchical navigation, page chrome, and section dispatch / 主窗口外壳:层级导航、页面外壳与区块分派
// Section rendering lives in KeyViewerSettingsGUI / BindingGUI / RainGUI / ColorGUI partial files.
// 各区块绘制逻辑位于 KeyViewerSettingsGUI / BindingGUI / RainGUI / ColorGUI 分部文件中。

using System;
using System.Reflection;
using UnityEngine;

using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Util;
using JipperKeyViewer.KeyViewer.Editor;

namespace JipperKeyViewer.KeyViewer
{
    /// <summary>
    /// Settings window rendered via loader OnGUI / 通过加载器 OnGUI 渲染的设置窗口
    /// Uses IMGUI (GUILayout) for immediate-mode UI / 使用 IMGUI (GUILayout) 即时模式 UI
    /// Uses the loader's existing IMGUI callback with an internal scrollable page body / 沿用加载器 IMGUI 回调,页面正文在内容卡内滚动
    /// </summary>
    public partial class KeyViewer : MonoBehaviour
    {
        /// <summary>Number of settings tabs / 设置标签页数量</summary>
        const int TabCount = 6;
        /// <summary>Currently selected settings tab index / 当前选中的设置标签索引</summary>
        int settingsGuiTab;
        private int settingsGuiSubTab;
        private string[] cachedSettingsNavLabels;
        private string[] cachedSettingsSubNavLabels;
        private string[][] cachedSettingsAllSubNavLabels;
        private string cachedSettingsNavigationLanguage;
        private int cachedSettingsNavigationTab = -1;
        private Vector2 settingsNavScroll;
        private Vector2 settingsContentScroll;
        private readonly bool[] settingsNavigationExpanded = new bool[TabCount];
        private readonly float[] settingsNavigationProgress = new float[TabCount];
        private bool settingsNavigationInitialized;
        private static PropertyInfo settingsVisibleRectProperty;
        private static bool settingsVisibleRectProbed;
        private static readonly string[][] SettingsSubPageKeys =
        {
            new[] { "profile", "language", "count_options" },
            new[] { "key_layout", "stat_positions" },
            new[] { "font_style", "display_settings", "text_style", "visual_effects", "animations" },
            new[] { "rain_options" },
            new[] { "key_bindings" },
            new[] { "color_settings" }
        };
        /// <summary>
        /// Draw the settings window shell: header bar, tab bar, then the active tab's sections / 绘制设置窗口外壳:常驻栏、标签栏,然后分发到当前标签页的区块
        /// </summary>
        public void DrawSettingsWindow()
        {
            lastSettingsGuiFrame = Time.frameCount;
            // FreeMake is a root-level workspace. Suppress the settings shell while it is open so
            // its independent editor window does not compete with the navigation behind it.
            if (Settings == null || editorOpen) return;
            KeyViewerUiTheme.Scope theme = KeyViewerUiTheme.Apply();
            try { DrawSettingsWindowContents(); }
            finally { theme.Dispose(); }
        }

        /// <summary>Persistent red banner while the last settings write failed. Without it a full
        /// disk, a read-only profile folder or a file locked by a sync client silently discarded
        /// every change since the last successful save — the GUI looked completely normal. Stays up
        /// until a save succeeds. / 最近一次写盘失败时持续显示红色横幅。没有它，磁盘写满、目录
        /// 只读或被同步软件占用时，自上次成功保存以来的所有改动静默丢失，而界面看起来完全正常。
        /// 直到某次保存成功才消失。</summary>
        private static GUIStyle saveErrorStyle;

        private void DrawSaveFailureBanner()
        {
            string error = LastSaveError;
            if (string.IsNullOrEmpty(error)) return;
            if (saveErrorStyle == null)
                saveErrorStyle = new GUIStyle(GUI.skin.box) { normal = { textColor = new Color(1f, 0.45f, 0.45f) } };
            string label = profileLoadError != null && metadataLoadError == null
                ? "profile_load_blocked" : "save_failed";
            GUILayout.Label(I18n.Tr(label) + " " + error, saveErrorStyle);
        }

        private static readonly string[] TabKeys = { "general", "layout", "display", "rain", "keys", "colors" };

        private void EnsureSettingsNavigationLabels()
        {
            if (cachedSettingsNavLabels != null && cachedSettingsSubNavLabels != null
                && cachedSettingsAllSubNavLabels != null
                && cachedSettingsNavigationLanguage == I18n.Lang
                && cachedSettingsNavigationTab == settingsGuiTab)
                return;

            cachedSettingsNavigationLanguage = I18n.Lang;
            cachedSettingsNavigationTab = settingsGuiTab;
            cachedSettingsNavLabels = new string[TabCount];
            cachedSettingsAllSubNavLabels = new string[TabCount][];
            for (int i = 0; i < TabCount; i++)
            {
                cachedSettingsNavLabels[i] = I18n.Tr("tab_" + TabKeys[i]);
                string[] categoryKeys = SettingsSubPageKeys[i];
                cachedSettingsAllSubNavLabels[i] = new string[categoryKeys.Length];
                for (int sub = 0; sub < categoryKeys.Length; sub++)
                    cachedSettingsAllSubNavLabels[i][sub] = I18n.Tr(categoryKeys[sub]);
            }

            string[] keys = SettingsSubPageKeys[settingsGuiTab];
            if (cachedSettingsSubNavLabels == null || cachedSettingsSubNavLabels.Length != keys.Length)
                cachedSettingsSubNavLabels = new string[keys.Length];
            for (int i = 0; i < keys.Length; i++)
                cachedSettingsSubNavLabels[i] = I18n.Tr(keys[i]);
        }

        private void DrawSettingsNavigationRail(float availableWidth)
        {
            EnsureSettingsNavigationLabels();
            if (!settingsNavigationInitialized)
            {
                settingsNavigationExpanded[settingsGuiTab] = true;
                settingsNavigationProgress[settingsGuiTab] = 1f;
                settingsNavigationInitialized = true;
            }
            float scale = Mathf.Min(Mathf.Clamp(Screen.height / 900f, 0.75f, 1.8f),
                availableWidth / 620f, Screen.height / 520f);
            float logicalWidth = availableWidth / Mathf.Max(0.01f, scale);
            float margin = Mathf.Clamp(logicalWidth * 0.06f - 20f, 16f, 96f);
            float left = Mathf.Clamp(logicalWidth * 0.32f - 60f, 128f, 440f);
            float railWidth = Mathf.Clamp((left - margin - 2f * 8f) * scale,
                180f, Mathf.Max(180f, availableWidth * 0.42f));
            GUILayout.BeginVertical(KeyViewerUiTheme.NavRailStyle, GUILayout.Width(railWidth),
                GUILayout.ExpandHeight(true));
            Color previousContent = GUI.contentColor;
            int clickedTab = -1;
            int clickedSubTab = -1;
            Rect activeRootRow = default;
            Rect activeSubRow = default;
            float activeSubReveal = 0f;
            try
            {
                GUILayout.Space(8f);
                GUILayout.Label(I18n.Tr("settings_title"), KeyViewerUiTheme.SettingsTitleStyle);
                GUILayout.Label("Jipper Key Viewer", KeyViewerUiTheme.ProfileStyle);
                GUILayout.Space(18f);

                settingsNavScroll = GUILayout.BeginScrollView(settingsNavScroll, false, false,
                    GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                for (int i = 0; i < TabCount; i++)
                {
                    bool selected = settingsGuiTab == i;
                    Rect rootRow = GUILayoutUtility.GetRect(1f, 42f,
                        GUILayout.ExpandWidth(true), GUILayout.Height(42f));
                    bool hovered = GUI.enabled && rootRow.Contains(Event.current.mousePosition);
                    GUIStyle rowStyle = selected
                        ? KeyViewerUiTheme.NavSelectedStyle : KeyViewerUiTheme.NavStyle;
                    rowStyle.Draw(rootRow, GUIContent.none, hovered, false, selected, false);
                    if (selected) activeRootRow = rootRow;
                    Rect icon = new Rect(rootRow.x + 18f, rootRow.center.y - 9f, 18f, 18f);
                    DrawSettingsNavIcon(icon, i, selected || hovered
                        ? KeyViewerUiTheme.Text : KeyViewerUiTheme.Muted);

                    float textX = icon.xMax + 10f;
                    Rect label = new Rect(textX, rootRow.y,
                        Mathf.Max(0f, rootRow.xMax - textX - 26f), rootRow.height);
                    GUI.Label(label, cachedSettingsNavLabels[i],
                        selected ? KeyViewerUiTheme.NavSelectedTextStyle : KeyViewerUiTheme.NavTextStyle);
                    Rect disclosure = new Rect(rootRow.xMax - 25f, rootRow.y, 16f, rootRow.height);
                    GUI.Label(disclosure, settingsNavigationExpanded[i]
                        || settingsNavigationProgress[i] > 0f ? "v" : "›",
                        KeyViewerUiTheme.NavDisclosureStyle);
                    if (GUI.Button(rootRow, GUIContent.none, GUIStyle.none))
                        clickedTab = i;
                    float reveal = settingsNavigationProgress[i];
                    if (reveal <= 0f) continue;
                    GUILayout.Space(3f);
                    string[] childLabels = cachedSettingsAllSubNavLabels[i];
                    for (int sub = 0; sub < childLabels.Length; sub++)
                    {
                        int gaps = cachedSettingsSubNavLabels.Length - 1;
                        float delayStep = Mathf.Min(0.075f, 0.36f / Mathf.Max(1, gaps));
                        float duration = 1f - gaps * delayStep;
                        float localReveal = (reveal - sub * delayStep) / duration;
                        if (localReveal <= 0f) continue;
                        float childReveal = Mathf.SmoothStep(0f, 1f, Mathf.Min(localReveal, 1f));
                        float rowHeight = 36f * childReveal;
                        bool active = selected && settingsGuiSubTab == sub;
                        GUILayout.BeginHorizontal();
                        GUILayout.Space(25f);
                        Rect subRow = GUILayoutUtility.GetRect(1f, rowHeight, GUILayout.ExpandWidth(true));
                        Color previousGuiColor = GUI.color;
                        GUI.color = new Color(previousGuiColor.r, previousGuiColor.g, previousGuiColor.b,
                            previousGuiColor.a * childReveal);
                        bool previousEnabled = GUI.enabled;
                        GUI.enabled = previousEnabled && selected && childReveal > 0.82f;
                        bool clicked = GUI.Button(subRow, childLabels[sub],
                            active ? KeyViewerUiTheme.SubNavSelectedStyle : KeyViewerUiTheme.SubNavStyle);
                        GUI.enabled = previousEnabled;
                        GUI.color = previousGuiColor;
                        if (active)
                        {
                            activeSubRow = subRow;
                            activeSubReveal = childReveal;
                        }
                        if (clicked)
                            clickedSubTab = sub;
                        GUILayout.EndHorizontal();
                    }
                    GUILayout.Space(7f * reveal);
                }
                if (activeRootRow.height > 0f && Event.current.type == EventType.Repaint)
                {
                    float railX = activeRootRow.x + 7f;
                    float top = activeRootRow.center.y - 8f;
                    float bottom = activeSubRow.height > 0f
                        ? activeSubRow.center.y + 8f : activeRootRow.center.y + 8f;
                    float alpha = activeSubRow.height > 0f ? activeSubReveal : 1f;
                    Color railColor = KeyViewerUiTheme.Accent;
                    railColor.a *= alpha;
                    GUIUtils.DrawRect(new Rect(railX, top, 2f, Mathf.Max(16f, bottom - top)), railColor);
                }
                GUILayout.EndScrollView();
                GUILayout.Space(8f);
            }
            finally
            {
                GUI.contentColor = previousContent;
                GUILayout.EndVertical();
            }

            if (clickedTab >= 0)
                SelectSettingsCategoryFromNavigation(clickedTab);
            else if (clickedSubTab >= 0)
            {
                if (settingsGuiSubTab != clickedSubTab) settingsContentScroll = Vector2.zero;
                settingsGuiSubTab = clickedSubTab;
            }
        }

        private static float GetSettingsViewportWidth()
        {
            if (!settingsVisibleRectProbed)
            {
                settingsVisibleRectProbed = true;
                try
                {
                    Type guiClip = Type.GetType("UnityEngine.GUIClip, UnityEngine.IMGUIModule")
                        ?? Type.GetType("UnityEngine.GUIClip, UnityEngine");
                    settingsVisibleRectProperty = guiClip?.GetProperty("visibleRect",
                        BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                }
                catch (Exception)
                {
                    settingsVisibleRectProperty = null;
                }
            }

            try
            {
                if (settingsVisibleRectProperty?.GetValue(null, null) is Rect visible
                    && visible.width > 0f && visible.width <= Screen.width)
                    return visible.width;
            }
            catch (Exception)
            {
                settingsVisibleRectProperty = null;
            }
            return Screen.width;
        }

        private void SelectSettingsCategoryFromNavigation(int tab)
        {
            if (tab == settingsGuiTab)
            {
                settingsNavigationExpanded[tab] = !settingsNavigationExpanded[tab];
                return;
            }

            SelectSettingsTab(tab);
            for (int i = 0; i < TabCount; i++) settingsNavigationExpanded[i] = false;
            settingsNavigationExpanded[tab] = true;
        }

        private void AdvanceSettingsNavigationAnimation(float deltaTime)
        {
            if (!settingsNavigationInitialized) return;
            float step = Mathf.Max(0f, deltaTime) / 0.22f;
            for (int i = 0; i < TabCount; i++)
                settingsNavigationProgress[i] = Mathf.MoveTowards(settingsNavigationProgress[i],
                    settingsNavigationExpanded[i] ? 1f : 0f, step);
        }

        private static void DrawSettingsNavIcon(Rect rect, int category, Color color)
        {
            if (Event.current.type != EventType.Repaint) return;
            float x = rect.x, y = rect.y, w = rect.width, h = rect.height;
            if (category == 0)
            {
                GUIUtils.DrawRect(new Rect(x + w * 0.36f, y + h * 0.36f, w * 0.28f, h * 0.28f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.44f, y + h * 0.05f, w * 0.12f, h * 0.22f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.44f, y + h * 0.73f, w * 0.12f, h * 0.22f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.05f, y + h * 0.44f, w * 0.22f, h * 0.12f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.73f, y + h * 0.44f, w * 0.22f, h * 0.12f), color);
                return;
            }
            if (category == 1)
            {
                DrawIconOutline(rect, color, 1.4f);
                GUIUtils.DrawRect(new Rect(x + w * 0.48f, y + 2f, 1f, h - 4f), color);
                GUIUtils.DrawRect(new Rect(x + 2f, y + h * 0.48f, w - 4f, 1f), color);
                return;
            }
            if (category == 2)
            {
                DrawIconOutline(new Rect(x + 1f, y + 2f, w - 2f, h - 6f), color, 1.4f);
                GUIUtils.DrawRect(new Rect(x + w * 0.42f, y + h - 3f, w * 0.16f, 1.4f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.30f, y + h - 1.5f, w * 0.40f, 1.2f), color);
                return;
            }
            if (category == 3)
            {
                GUIUtils.DrawRect(new Rect(x + w * 0.22f, y + 1f, 1.4f, h * 0.38f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.49f, y + h * 0.18f, 1.4f, h * 0.42f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.76f, y + 1f, 1.4f, h * 0.38f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.22f, y + h * 0.64f, 1.4f, h * 0.28f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.49f, y + h * 0.70f, 1.4f, h * 0.24f), color);
                GUIUtils.DrawRect(new Rect(x + w * 0.76f, y + h * 0.64f, 1.4f, h * 0.28f), color);
                return;
            }
            if (category == 4)
            {
                DrawIconOutline(rect, color, 1.4f);
                for (int row = 0; row < 2; row++)
                for (int column = 0; column < 3; column++)
                    GUIUtils.DrawRect(new Rect(x + 3f + column * 4f, y + 4f + row * 5f, 2f, 2f), color);
                return;
            }

            GUIUtils.DrawRect(new Rect(x + 2f, y + 2f, 5f, 5f), color);
            GUIUtils.DrawRect(new Rect(x + 10f, y + 2f, 5f, 5f), color);
            GUIUtils.DrawRect(new Rect(x + 2f, y + 10f, 5f, 5f), color);
            GUIUtils.DrawRect(new Rect(x + 10f, y + 10f, 5f, 5f), color);
        }

        private static void DrawIconOutline(Rect rect, Color color, float thickness)
        {
            GUIUtils.DrawRect(new Rect(rect.x, rect.y, rect.width, thickness), color);
            GUIUtils.DrawRect(new Rect(rect.x, rect.yMax - thickness, rect.width, thickness), color);
            GUIUtils.DrawRect(new Rect(rect.x, rect.y, thickness, rect.height), color);
            GUIUtils.DrawRect(new Rect(rect.xMax - thickness, rect.y, thickness, rect.height), color);
        }

        private void DrawSettingsPageHeader()
        {
            EnsureSettingsNavigationLabels();
            GUILayout.BeginHorizontal();
            GUILayout.Label(cachedSettingsNavLabels[settingsGuiTab], KeyViewerUiTheme.ProfileStyle);
            GUILayout.EndHorizontal();
            GUILayout.Label(cachedSettingsSubNavLabels[settingsGuiSubTab], KeyViewerUiTheme.PageTitleStyle);
            GUILayout.Space(5f);
            DrawThemeDivider();
            GUILayout.Space(7f);
        }

        private void DrawSettingsPageContent()
        {
            switch (settingsGuiTab)
            {
                case 0:
                    if (settingsGuiSubTab == 0)
                    {
                        DrawProfileSection();
                        DrawFolderButtons();
                        Loader.DrawExtraSettingsUI();
                    }
                    else if (settingsGuiSubTab == 1) DrawLanguageSection();
                    else DrawCountResetSection();
                    break;
                case 1:
                    if (settingsGuiSubTab == 0)
                    {
                        if (!IsCustomLayout) DrawCustomPositionSection();
                        DrawLayoutSection();
                    }
                    else
                    {
                        if (KeyViewer.IsFullKeyboard) DrawFullKeyboardKpsTotalSection();
                        if (!IsCustomLayout) DrawStatTextPositionSection();
                    }
                    break;
                case 2:
                    if (settingsGuiSubTab == 0) DrawFontSection();
                    else DrawDisplaySection();
                    break;
                case 3: DrawRainSection(); break;
                case 4: DrawBindingSection(); break;
                default: DrawColorSection(); break;
            }
        }

        private void SelectSettingsTab(int tab)
        {
            if (settingsGuiTab == tab)
            {
                if (settingsGuiSubTab != 0)
                {
                    settingsGuiSubTab = 0;
                    settingsContentScroll = Vector2.zero;
                }
                return;
            }
            // Cancel an armed rebind when leaving the Keys page so keyboard input cannot be
            // consumed while the user types in another page's fields.
            SelectedKey = -1;
            changeState = 0;
            settingsGuiTab = tab;
            settingsGuiSubTab = 0;
            settingsNavScroll = Vector2.zero;
            settingsContentScroll = Vector2.zero;
            cachedSettingsSubNavLabels = null;
            Settings.UiTab = tab;
            GuardedSave("the settings navigation", () => SaveMetaOnly());
        }

        private static void DrawThemeDivider()
        {
            Rect rect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.ExpandWidth(true));
            if (Event.current.type == EventType.Repaint)
                GUIUtils.DrawRect(rect, new Color(KeyViewerUiTheme.Muted.r, KeyViewerUiTheme.Muted.g,
                    KeyViewerUiTheme.Muted.b, 0.28f));
        }

        /// <summary>Re-apply the current rain style to the drops that are already falling, after a
        /// shadow/outline colour, width or offset was edited.
        ///
        /// A drop's shadow/outline state is baked in by CreateRainDropForKey and never re-read per
        /// frame, so without this every drop already on screen kept the old values and only newly
        /// spawned ones (one per key press) picked up the change — a visibly two-tone trail, for
        /// up to ~40 s at height 2000 / speed 50.
        ///
        /// Clearing (rather than repainting in place, as RefreshDropColors does for the body colour)
        /// is the deliberate choice here: the shadow/outline resolution is ~60 lines of row-indexed
        /// settings reads inside CreateRainDropForKey, and re-implementing it in a second place
        /// would let the two drift — a divergence that shows up as drops rendering a shadow the
        /// settings page says is disabled. Every other effect control on the same rain page already
        /// clears. Both handle a null rain system (overlay disabled) and a null Keys (mid-rebuild).
        /// 雨排阴影/描边的颜色、宽度、偏移被改动后，让**已在下落**的雨滴套用新样式。
        ///
        /// 雨滴的阴影/描边状态由 CreateRainDropForKey 烙入、且从不逐帧重读，故若不做这件事，
        /// 屏幕上每一滴都保持旧值，只有新生成的（每次按压一滴）才用新值——于是轨迹明显双色，
        /// 在高度 2000 / 速度 50 下可持续约 40 秒。
        ///
        /// 此处刻意**清空**（而非像 RefreshDropColors 对本体色那样就地重绘）：阴影/描边的解析是
        /// CreateRainDropForKey 里约 60 行按排索引的设置读取，在第二处重新实现会让两者漂移——
        /// 而漂移的症状正是雨滴渲染出设置页声称已关闭的阴影。同一雨排页上的其它效果控件本来就
        /// 都清空。两者都能处理雨滴系统为 null（覆盖层关闭）与 Keys 为 null（正在重建）。
        /// </summary>
        private void RefreshInFlightDrops()
        {
            if (rainSystem != null && Keys != null) rainSystem.ClearActiveDrops(Keys);
        }
    }
}
