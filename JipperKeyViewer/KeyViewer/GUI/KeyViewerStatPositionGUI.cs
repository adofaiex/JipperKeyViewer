using UnityEngine;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private void DrawStatTextPositionSection()
        {
            GUILayout.BeginVertical("box");
            bool enabled = KeyViewerUiTheme.Switch(Settings.Data.IndependentStatTextPositions,
                I18n.Tr("stat_independent_positions"));
            if (enabled != Settings.Data.IndependentStatTextPositions)
            {
                Settings.Data.IndependentStatTextPositions = enabled;
                ChangeKeyViewer(); // Adding/removing the single-line value text changes structure.
                SaveSettingsFromGui();
            }
            if (enabled)
            {
                KeyViewerUiTheme.Label(I18n.Tr("stat_position_help"));
                bool changed = DrawStatTextOffset("stat_kps_label", ref Settings.Data.KpsLabelOffset);
                changed |= DrawStatTextOffset("stat_kps_value", ref Settings.Data.KpsValueOffset);
                changed |= DrawStatTextOffset("stat_total_label", ref Settings.Data.TotalLabelOffset);
                changed |= DrawStatTextOffset("stat_total_value", ref Settings.Data.TotalValueOffset);
                if (changed)
                {
                    if (Kps != null) ApplyFixedStatTextOffsets(Kps, true);
                    if (Total != null) ApplyFixedStatTextOffsets(Total, false);
                    SaveSettingsFromGui();
                }
            }
            GUILayout.EndVertical();
        }

        private bool DrawStatTextOffset(string label, ref Vector2 offset)
        {
            KeyViewerUiTheme.Label(I18n.Tr(label));
            float x = SanitizeStatTextOffset(FloatSliderField("X", offset.x, -200f, 200f));
            float y = SanitizeStatTextOffset(FloatSliderField("Y", offset.y, -200f, 200f));
            if (x == offset.x && y == offset.y) return false;
            offset = new Vector2(x, y);
            return true;
        }
    }
}
