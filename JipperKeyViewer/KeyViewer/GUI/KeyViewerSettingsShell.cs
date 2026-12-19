using UnityEngine;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private void DrawSettingsWindowContents()
        {
            colorPickerFieldSeq = 0;
            sliderFieldSeq = 0;
            BeginTextInputPass();
            GUILayout.BeginHorizontal(GUILayout.ExpandHeight(true));
            DrawSettingsNavigationRail(GetSettingsViewportWidth());
            GUILayout.Space(12f);
            GUILayout.BeginVertical(KeyViewerUiTheme.ContentCardStyle,
                GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawModalHeader();
            DrawSaveFailureBanner();
            DrawProfileMigrationRecovery();
            DrawSettingsPageHeader();
            Color previousBackground = GUI.backgroundColor;
            GUI.backgroundColor = Color.white;
            try
            {
                settingsContentScroll = GUILayout.BeginScrollView(settingsContentScroll, false, false,
                    GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
                DrawSettingsPageContent();
                GUILayout.EndScrollView();
            }
            finally
            {
                GUI.backgroundColor = previousBackground;
            }

            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
            EndTextInputPass();
        }

        private void DrawModalHeader()
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(Settings.CurrentProfile ?? string.Empty, KeyViewerUiTheme.ProfileStyle,
                GUILayout.MaxWidth(220f));
            GUILayout.FlexibleSpace();
            Color previousBackground = GUI.backgroundColor;
            Color previousContent = GUI.contentColor;
            bool newEnabled = KeyViewerUiTheme.Switch(Settings.Data.Enabled,
                I18n.Tr("key_display"),
                GUILayout.Width(176f), GUILayout.Height(28f));
            if (newEnabled != Settings.Data.Enabled)
            {
                Settings.Data.Enabled = newEnabled;
                SaveSettingsFromGui();
            }
            GUI.backgroundColor = KeyViewerUiTheme.Danger;
            GUI.contentColor = Color.white;
            if (GUILayout.Button(I18n.Tr("reset_counts"), KeyViewerUiTheme.EditorToolbarButtonStyle,
                GUILayout.MinWidth(112f), GUILayout.Height(28f)))
                ExecuteCountReset();
            GUI.backgroundColor = previousBackground;
            GUI.contentColor = previousContent;
            GUILayout.EndHorizontal();
        }

    }
}
