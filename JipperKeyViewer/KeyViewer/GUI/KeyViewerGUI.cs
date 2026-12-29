using UnityEngine;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer : MonoBehaviour
    {
        const int TabCount = 6;
        /// <summary>Currently selected settings tab index / 当前选中的设置标签索引</summary>
        int settingsGuiTab;
        private int settingsGuiSubTab;
        private string[] cachedSettingsNavLabels;
        private string[] cachedSettingsSubNavLabels;
        private string[][] cachedSettingsAllSubNavLabels;
        private string cachedSettingsNavigationLanguage;
        private Vector2 settingsNavScroll;
        private Vector2 settingsContentScroll;
        private readonly bool[] settingsNavigationExpanded = new bool[TabCount];
        private readonly float[] settingsNavigationProgress = new float[TabCount];
        private bool settingsNavigationInitialized;
        private static readonly string[][] SettingsSubPageKeys =
        {
            new[] { "profile", "language", "count_options", "window_layout" },
            new[] { "key_layout", "stat_positions" },
            new[] { "font_style", "display_settings", "text_style", "visual_effects", "animations" },
            new[] { "rain_options" },
            new[] { "key_bindings" },
            new[] { "color_settings" }
        };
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
            KeyViewerUiTheme.Label(I18n.Tr(label) + " " + error, saveErrorStyle);
        }

        private static readonly string[] TabKeys = { "general", "layout", "display", "rain", "keys", "colors" };

        private void EnsureSettingsNavigationLabels()
        {
            if (cachedSettingsAllSubNavLabels == null || cachedSettingsNavigationLanguage != I18n.Lang)
            {
                cachedSettingsNavigationLanguage = I18n.Lang;
                cachedSettingsNavLabels = new string[TabCount];
                cachedSettingsAllSubNavLabels = new string[TabCount][];
                for (int i = 0; i < TabCount; i++)
                {
                    cachedSettingsNavLabels[i] = I18n.Tr("tab_" + TabKeys[i]);
                    string[] keys = SettingsSubPageKeys[i];
                    cachedSettingsAllSubNavLabels[i] = new string[keys.Length];
                    for (int sub = 0; sub < keys.Length; sub++)
                        cachedSettingsAllSubNavLabels[i][sub] = I18n.Tr(keys[sub]);
                }
            }
            cachedSettingsSubNavLabels = cachedSettingsAllSubNavLabels[settingsGuiTab];
        }

        private void SelectSettingsCategoryFromNavigation(int tab)
        {
            if (tab == settingsGuiTab)
            {
                settingsNavigationExpanded[tab] = !settingsNavigationExpanded[tab];
                return;
            }

            rememberedPages[settingsGuiTab] = settingsGuiSubTab;
            SelectSettingsTab(tab);
            settingsGuiSubTab = rememberedPages[tab];
            ResetSettingsPage();
            for (int i = 0; i < TabCount; i++) settingsNavigationExpanded[i] = false;
            settingsNavigationExpanded[tab] = true;
            followMenuReveal = !horizontalTabs;
        }

        private void AdvanceSettingsNavigationAnimation(float deltaTime)
        {
            pageProgress = Mathf.MoveTowards(pageProgress, 1f, deltaTime / 0.14f);
            if (!settingsNavigationInitialized) return;
            float step = Mathf.Max(0f, deltaTime) / 0.22f;
            for (int i = 0; i < TabCount; i++)
                settingsNavigationProgress[i] = Mathf.MoveTowards(settingsNavigationProgress[i],
                    settingsNavigationExpanded[i] ? 1f : 0f, step);
            if (!settingsNavigationExpanded[settingsGuiTab] || settingsNavigationProgress[settingsGuiTab] >= 1f)
                followMenuReveal = false;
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
                    else if (settingsGuiSubTab == 2) DrawCountResetSection();
                    else DrawWindowPreferences();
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
                        else DrawEditorLink("fm_custom_pos_hint");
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
            Settings.UiTab = tab;
            SaveWindowMetadata();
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
