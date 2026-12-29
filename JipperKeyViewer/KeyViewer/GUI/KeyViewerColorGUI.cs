// Settings GUI: Colors tab content / 设置界面:颜色 标签页内容
// Normal color settings, per-key colors, full-keyboard unified colors, KPS/Total colors, and the shared color picker (RGBA + hex). / 普通配色、每键独立颜色、全键盘统一配色、KPS/Total 配色,以及通用颜色选择器(RGBA + Hex)

using System.Collections.Generic;
using UnityEngine;

using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer : MonoBehaviour
    {
        /// <summary>Repaint the drops already on screen after a global rain colour change. The rain
        /// system may not exist yet (overlay disabled), and Keys may be mid-rebuild; RefreshDropColors
        /// handles both. / 全局雨色改动后重绘在屏雨滴。雨滴系统可能尚未创建（覆盖层关闭），Keys 也
        /// 可能正在重建；RefreshDropColors 两者都能处理。
        /// </summary>
        private void RefreshRainDropColors()
        {
            var rain = rainSystem;
            if (rain != null) rain.RefreshDropColors(Keys);
        }

        /// <summary>Translated colour-slot labels, rebuilt only when the language changes. Plain
        /// strings — NOT a static GUIContent, which would drag IMGUIModule into the static ctor. /
        /// 已翻译的颜色槽标签，仅在语言变化时重建。必须是纯字符串——静态 GUIContent 会把 IMGUIModule
        /// 拖进静态构造。
        /// </summary>
        private string[] ColorNames = new string[12];
        private string colorLabelLang;
        // Scratch tables for the per-event default colours. They read LIVE settings, so they must be
        // refilled every event — but the array itself does not have to be reallocated.
        // 每事件默认色的暂存表。它们读的是**实时**设置，故每事件都要重填，但数组本身不必重新分配。
        private readonly Color[] globalColorDefaults = new Color[12];
        private readonly Color[] kpsTotalDefaults = new Color[3];
        private readonly Color[] fullKeyboardDefaults = new Color[6];

        private void DrawColorSettings()
        {
            GUILayout.BeginVertical("box");
            // The LABEL table below is the one that actually got hoisted; this default-colour table
            // did not, even though the note claimed "these two array literals" had both been hoisted.
            // A comment promising a fix that is not in the code is worse than no comment — it stops
            // the next reader from looking. Fill a shared table instead.
            // 下方真正被提上去的是**标签表**；这张默认色表**并没有**，而注释却声称「这两个数组
            // 字面量」都已提为静态。**承诺了代码里并不存在的修复的注释比没有注释更糟**——它会让下一个
            // 读者不再去查。改为填充共享表。
            globalColorDefaults[0] = Background; globalColorDefaults[1] = BackgroundClicked;
            globalColorDefaults[2] = Outline; globalColorDefaults[3] = OutlineClicked;
            globalColorDefaults[4] = Text; globalColorDefaults[5] = TextClicked;
            globalColorDefaults[6] = RainColor; globalColorDefaults[7] = RainColor2; globalColorDefaults[8] = RainColor3;
            globalColorDefaults[9] = GhostRainColorDefault; globalColorDefaults[10] = GhostRainColor2Default;
            globalColorDefaults[11] = GhostRainColor3Default;
            Color[] defaultColors = globalColorDefaults;
            // Hoisted: the Colors tab is the one people leave open, and this array literal was
            // rebuilt on EVERY IMGUI event (IMGUI fires Layout + Repaint per frame). I18n.Tr does
            // not allocate, so the keys can be resolved once per language and the label table
            // rebuilt only when the language changes — the same caching DrawTabBar already uses.
            // Must stay non-GUI types: a static GUIContent/GUILayoutOption would drag
            // UnityEngine.IMGUIModule into this type's static ctor.
            // 提为缓存：颜色页正是人们一直开着的那一页，而这个数组字面量此前在**每个** IMGUI 事件
            // （每帧 Layout + Repaint）都重建一次。I18n.Tr 本身不分配，故键可按语言解析一次、
            // 标签表只在语言变化时重建——与 DrawTabBar 同一套缓存。
            // 必须保持非 GUI 类型：静态 GUIContent/GUILayoutOption 会把 UnityEngine.IMGUIModule
            // 拖进本类型的静态构造。
            if (colorLabelLang != I18n.Lang)
            {
                colorLabelLang = I18n.Lang;
                ColorNames = new[] {
                    I18n.Tr("color_bg"), I18n.Tr("color_bg_clicked"), I18n.Tr("color_outline"), I18n.Tr("color_outline_clicked"),
                    I18n.Tr("color_text"), I18n.Tr("color_text_clicked"),
                    I18n.Tr("color_rain1"), I18n.Tr("color_rain2"), I18n.Tr("color_rain3"),
                    I18n.Tr("ghost_rain_color1"), I18n.Tr("ghost_rain_color2"), I18n.Tr("ghost_rain_color3")
                };
            }
            string[] colorNames = ColorNames;
            for (int i = 0; i < 12; i++)
            {
                if (i >= 6 && i < 9 && !Settings.Data.EnableRainEffect)
                    continue;
                if (i >= 9 && !Settings.Data.EnableGhostRain)
                    continue;
                ColorExpanded[i] = DrawFoldoutButton(colorNames[i], ColorExpanded[i]);
                using var section = new KeyViewerUiTheme.FoldoutBody(nameof(ColorExpanded), ColorExpanded[i], i);
                if (section.Visible)
                {
                    GUILayout.BeginVertical("box");
                    GUILayout.BeginHorizontal();
                    GUILayout.Space(15);
                    Color currentColor = GetColorByIndex(i);
                    Color newColor = DrawColorPicker(colorNames[i], currentColor, defaultColors[i]);
                    if (newColor != currentColor)
                    {
                        SetColorByIndex(i, newColor);
                        UpdateAllKeyColors();
                        // Indices 6..11 are the rain / ghost-rain colours. A drop's colour is baked
                        // in at creation and UpdateAllKeyColors does not touch the rain system, so
                        // with a tall track and a slow speed the on-screen drops kept the old
                        // colour for seconds — the control looked broken. Repaint them in place.
                        // 下标 6..11 是雨滴/鬼雨颜色。雨滴颜色在创建时烙入，而 UpdateAllKeyColors
                        // 不碰雨滴系统，故高轨道配慢速度时在屏雨滴会保持旧色好几秒——控件看起来像
                        // 坏了。现就地重绘它们。
                        if (i >= 6) RefreshRainDropColors();
                        SaveSettingsFromGui();
                    }
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                }
            }
            GUILayout.Space(5);
            DrawKpsTotalColors(MaxKeySlots, I18n.Tr("kps_colors"), ref kpsColorType);
            GUILayout.Space(3);
            DrawKpsTotalColors(MaxKeySlots + 1, I18n.Tr("total_colors"), ref totalColorType);
            GUILayout.EndVertical();
        }

        // ===== KPS & Total independent color state / KPS 与 Total 独立配色状态 =====
        int kpsColorType = -1;
        int totalColorType = -1;

        private static Color KpsTotalColor(int pi, int t) => pi == MaxKeySlots
            ? t switch { 0 => Settings.Data.KpsBackground, 1 => Settings.Data.KpsOutline, _ => Settings.Data.KpsText }
            : t switch { 0 => Settings.Data.TotalBackground, 1 => Settings.Data.TotalOutline, _ => Settings.Data.TotalText };

        private static void SetKpsTotalColor(int pi, int t, Color c)
        {
            if (pi == MaxKeySlots)
            {
                if (t == 0) Settings.Data.KpsBackground = c;
                else if (t == 1) Settings.Data.KpsOutline = c;
                else Settings.Data.KpsText = c;
            }
            else
            {
                if (t == 0) Settings.Data.TotalBackground = c;
                else if (t == 1) Settings.Data.TotalOutline = c;
                else Settings.Data.TotalText = c;
            }
        }

        // Reusable scratch for the two colour tables below. Both were array literals rebuilt on
        // EVERY IMGUI event, and both sections are on the Colors page that stays open: the KPS/Total
        // one is drawn twice per event, the full-keyboard one six times. The i18n labels cannot be
        // static (see the round-45 note: a static field initialiser would drag GUIContent /
        // GUILayoutOption into the type's static constructor and make callers that never draw the
        // settings page require UnityEngine.IMGUIModule — the Harness surfaces that as a load
        // failure), so the tables are instance scratch filled every time the section is drawn.
        // Colours are cheap and carry no i18n, so they stay a local.
        // 下面两张颜色表的复用暂存。二者此前都是**每个 IMGUI 事件**重建的数组字面量，而两个区块
        // 都在一直开着的「颜色」页上：KPS/Total 每事件画两次，全键盘六次。i18n 标签不能做成静态
        // （见第 45 轮：静态字段初始化器会把 GUIContent / GUILayoutOption 拖进类型的静态构造，
        // 使从不绘制设置页的调用方也需要 UnityEngine.IMGUIModule——Harness 会把它暴露成加载
        // 失败），故两张表是每次绘制区块时填充的实例暂存。颜色便宜且不含 i18n，仍是局部变量。
        private readonly string[] fkColorNames = new string[6];
        private readonly string[] kpsTotalTypeNames = new string[3];

        private void DrawKpsTotalColors(int pi, string label, ref int expandedType)
        {
            expandedType = DrawFoldoutButton(label, expandedType);
            using var panel = new KeyViewerUiTheme.FoldoutBody(nameof(DrawKpsTotalColors), expandedType >= 0, pi);
            if (!panel.Visible) return;

            kpsTotalTypeNames[0] = I18n.Tr("color_bg");
            kpsTotalTypeNames[1] = I18n.Tr("color_outline");
            kpsTotalTypeNames[2] = I18n.Tr("color_text");
            string[] typeNames = kpsTotalTypeNames;
            kpsTotalDefaults[0] = Background; kpsTotalDefaults[1] = Outline; kpsTotalDefaults[2] = Text;
            Color[] defaults = kpsTotalDefaults;

            for (int t = 0; t < 3; t++)
            {
                DrawFoldoutItemButton(typeNames[t], ref expandedType, t);
                using var palette = new KeyViewerUiTheme.FoldoutBody(nameof(DrawKpsTotalColors), expandedType == t, pi * 3 + t);
                if (!palette.Visible) continue;

                GUILayout.BeginVertical("box");
                GUILayout.BeginHorizontal();
                GUILayout.Space(15);
                Color cur = KpsTotalColor(pi, t);
                Color newColor = DrawColorPicker(typeNames[t], cur, defaults[t]);
                if (newColor != cur)
                {
                    SetKpsTotalColor(pi, t, newColor);
                    UpdateAllKeyColors();
                    SaveSettingsFromGui();
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }
        }

        // Per-frame counters naming the text fields of color pickers and slider rows (reset in
        // DrawSettingsWindow) so focus can be tracked per-field via control names on every IMGUI
        // version. / 每帧自增的字段命名计数器(在 DrawSettingsWindow 开头重置),颜色选择器与
        // 滑块行的文本框都用它跨版本稳定跟踪焦点。
        private static int colorPickerFieldSeq;
        private static int sliderFieldSeq;

        // In-progress text for named text fields (color pickers, slider text boxes), keyed by control
        // name. Persists across frames so a focused field isn't reset to the model value while its
        // value is being typed. / 命名文本框(颜色选择器、滑块文本框)的进行中输入(按控件名缓存),
        // 跨帧保留,避免输入过程中被模型值重置。
        //
        // Control names are POSITIONAL ("cpi_N"/"fsf_N" counters), so a buffer entry surviving the
        // disappearance of its control (foldout collapsed, tab switched) would attach to whatever
        // field inherits the sequence number next — showing stale half-typed text and COMMITTING it
        // to the wrong setting on the very first click. The per-pass set below garbage-collects
        // entries whose control wasn't drawn this pass, making stale reuse impossible.
        // 控件名是位置序号("cpi_N"/"fsf_N"计数器),缓冲条目若在控件消失(折叠/切标签)后存活,
        // 会附着到下一个继承该序号的字段上——点击的瞬间回显陈旧半输入文本并提交到错误的设置。
        // 下方的逐 pass 集合会回收"本 pass 未绘制"的条目,杜绝陈旧复用。
        private readonly Dictionary<string, string> textInputBuffer = new Dictionary<string, string>();
        private readonly HashSet<string> textCtrlsDrawnThisPass = new HashSet<string>();
        private readonly List<string> staleTextCtrlScratch = new List<string>();

        /// <summary>Start a GUI pass: reset the drawn-controls set (called from DrawSettingsWindow). / 开始一个 GUI pass:重置本 pass 已绘制控件集合(由 DrawSettingsWindow 调用)。</summary>
        private void BeginTextInputPass()
        {
            textCtrlsDrawnThisPass.Clear();
        }

        /// <summary>
        /// End a GUI pass: drop buffer entries whose control was not drawn this pass (folded away,
        /// tab switched, section hidden) — they must not leak into a different field that reuses
        /// the same positional name later.
        /// 结束一个 GUI pass:丢弃本 pass 未绘制其控件的缓冲条目(被折叠/切标签/隐藏)——
        /// 它们绝不能泄漏进之后复用同一位置序号的另一字段。
        /// </summary>
        private void EndTextInputPass()
        {
            if (textInputBuffer.Count == 0) return;
            // The focused field's entry survives explicitly (its control is normally drawn this
            // pass, but a future early-return could skip the field while focus lingers).
            // 焦点字段条目显式存活(其控件通常本 pass 在绘制,但未来提前 return 可能在焦点
            // 未移走时跳过字段绘制)。
            string focused = GUI.GetNameOfFocusedControl();
            staleTextCtrlScratch.Clear();
            foreach (var key in textInputBuffer.Keys)
            {
                // "fme_" buffers belong to the FreeMake editor window's own pass and are GC'd
                // there — never here. / "fme_" 前缀缓冲归 FreeMake 编辑器自己的 pass 回收，
                // 此处永不触碰。
                if (key.StartsWith("fme_", System.StringComparison.Ordinal)) continue;
                if (textCtrlsDrawnThisPass.Contains(key) || key == focused) continue;
                staleTextCtrlScratch.Add(key);
            }
            for (int i = 0; i < staleTextCtrlScratch.Count; i++)
                textInputBuffer.Remove(staleTextCtrlScratch[i]);
        }

        private string TextInputField(string ctrlName, string modelText, params GUILayoutOption[] options)
            => TextInputField(ctrlName, modelText, out _, options);

        private string TextInputField(string ctrlName, string modelText, out bool edited, GUILayoutOption[] options)
        {
            GUI.SetNextControlName(ctrlName);
            textCtrlsDrawnThisPass.Add(ctrlName);
            bool focused = GUI.GetNameOfFocusedControl() == ctrlName;
            string display = focused && textInputBuffer.TryGetValue(ctrlName, out string pending)
                ? pending : modelText;
            string txt = GUILayout.TextField(display, options);
            edited = !string.Equals(txt, display, System.StringComparison.Ordinal);
            if (focused) textInputBuffer[ctrlName] = txt;
            else textInputBuffer.Remove(ctrlName);
            return txt;
        }

        private bool TryEditCountField(string ctrl, string model, GUILayoutOption width, out int value)
        {
            singleOptionHolder[0] = width;
            string text = TextInputField(ctrl, model, out bool edited, singleOptionHolder);
            bool valid = int.TryParse(text.Replace("—", "").Trim(), out value) && value >= 0;
            // Only keep incomplete input. A complete number must follow subsequent gameplay
            // even while this control retains keyboard focus.
            if (valid || text == model) textInputBuffer.Remove(ctrl);
            return edited && valid;
        }

        private static void SetFixedSlotCount(ProfileData data, int slot, int value)
        {
            long total = (long)data.TotalCount + value - data.Count[slot];
            if (data.TotalCount == int.MaxValue || total >= int.MaxValue)
            {
                long slots = data.FixedSlotSum();
                int unslotted = data.FixedUnslottedCount(slots);
                total = slots - System.Math.Max(0, data.Count[slot]) + value + unslotted;
                data.FixedUnslottedCountAtLimit = total >= int.MaxValue ? unslotted : (int?)null;
            }
            data.Count[slot] = value;
            data.TotalCount = (int)System.Math.Max(0L, System.Math.Min(int.MaxValue, total));
        }

        /// <summary>Single-option overload. Unity's GUILayout.TextField only accepts
        /// params GUILayoutOption[], so an array is unavoidable at that boundary — but it need not
        /// be a NEW one per call. GUILayout consumes the array synchronously and retains nothing, so
        /// one instance array can be refilled and handed over repeatedly.
        ///
        /// This matters because a call passing exactly one argument binds HERE (an exact match beats
        /// params expansion), so every single-option call site in the app stops allocating: the
        /// settings page's numeric fields, the colour channels, and every field of the FreeMake
        /// property panel — ~31 of those on a default selection, each one previously allocating an
        /// array on every Layout and every Repaint.
        ///
        /// 单 option 重载。Unity 的 `GUILayout.TextField` 只接受 `params GUILayoutOption[]`，故在那个
        /// 边界上数组无法避免——但**不必每次都是新的**。GUILayout 同步消费该数组且不保留任何东西，
        /// 故一张实例数组可以反复填充后交出。
        ///
        /// 这一点很关键：**恰好传一个参数的调用会绑定到本重载**（精确匹配优先于 params 展开），于是
        /// 全应用每个单 option 调用点都不再分配：设置页的数字字段、取色器的通道、以及 FreeMake
        /// 属性面板的**每一个**字段（默认选区即约 31 个），此前每个字段在每次 Layout 和每次
        /// Repaint 都要分配一个数组。
        /// </summary>
        private string TextInputField(string ctrlName, string modelText, GUILayoutOption option)
        {
            singleOptionHolder[0] = option;
            return TextInputField(ctrlName, modelText, singleOptionHolder);
        }

        private readonly GUILayoutOption[] singleOptionHolder = new GUILayoutOption[1];

        /// <summary>Color to #RRGGBB, or #RRGGBBAA when alpha &lt; 255 / 颜色转 #RRGGBB,非不透明时输出 #RRGGBBAA</summary>
        private static string ColorToHex(Color c)
        {
            int r = Mathf.RoundToInt(Mathf.Clamp01(c.r) * 255f);
            int g = Mathf.RoundToInt(Mathf.Clamp01(c.g) * 255f);
            int b = Mathf.RoundToInt(Mathf.Clamp01(c.b) * 255f);
            int a = Mathf.RoundToInt(Mathf.Clamp01(c.a) * 255f);
            return a < 255 ? $"#{r:X2}{g:X2}{b:X2}{a:X2}" : $"#{r:X2}{g:X2}{b:X2}";
        }

        /// <summary>Parse #RRGGBB or #RRGGBBAA; 6-digit input sets alpha to opaque / 解析 #RRGGBB 或 #RRGGBBAA;6 位输入时 alpha 设为不透明</summary>
        private static bool TryParseHex(string input, out Color color)
        {
            color = Color.white;
            string s = string.IsNullOrEmpty(input) ? string.Empty : input.Trim().TrimStart('#');
            if (s.Length != 6 && s.Length != 8) return false;
            if (!uint.TryParse(s, System.Globalization.NumberStyles.HexNumber,
                System.Globalization.CultureInfo.InvariantCulture, out uint v))
                return false;
            if (s.Length == 6)
                color = new Color(((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f, 1f);
            else
                color = new Color(((v >> 24) & 0xFF) / 255f, ((v >> 16) & 0xFF) / 255f, ((v >> 8) & 0xFF) / 255f, (v & 0xFF) / 255f);
            return true;
        }

        /// <summary>Hex string cached by the exact colour it renders. ColorToHex allocates on every
        /// call, and the picker runs per colour per IMGUI event — with a per-key colour list open
        /// that is dozens of identical strings rebuilt per event forever. / 按其渲染的确切颜色
        /// 缓存的十六进制串。ColorToHex 每次调用都会分配，而取色器每颜色每 IMGUI 事件都跑一次
        /// ——打开每键配色列表时即每事件重复重建几十个完全相同的字符串，永不停歇。</summary>
        private static readonly Dictionary<int, string> hexStringCache = new Dictionary<int, string>(64);

        private static string ColorToHexCached(Color c)
        {
            int key = ((Color32)c).GetHashCode();
            if (hexStringCache.TryGetValue(key, out string cached)) return cached;
            string built = ColorToHex(c);
            // Bounded: distinct colours are few in practice, and an unbounded map keyed by hash
            // could grow without limit on a hand-edited profile. / 有界：实践中不同颜色很少，而按
            // 哈希的无界映射在手改配置下可能无限增长。
            if (hexStringCache.Count > 512) hexStringCache.Clear();
            hexStringCache[key] = built;
            return built;
        }

        /// <summary>Colour picker. `prefix` namespaces the generated control names: the FreeMake
        /// editor and the settings window are separate IMGUI passes that can be open at the SAME
        /// time, and both reset the shared sequence counter — with one shared prefix their Hex/RGB
        /// text buffers collided (typing in one window rewrote the other's field) and the settings
        /// pass's stale-buffer sweep deleted the editor's in-progress entries.
        /// 取色器。`prefix` 用于隔离控件名命名空间：FreeMake 编辑器与设置窗口是两个可同时打开的
        /// IMGUI pass，且共用同一个序号计数器——若前缀相同，两个窗口的 Hex/RGB 输入缓冲会互相
        /// 串写，设置窗口的陈旧缓冲清理还会删掉编辑器正在编辑的条目。</summary>
        private Color DrawColorPicker(string label, Color currentColor, Color defaultColor, string prefix = "cpi_")
        {
            GUILayout.BeginVertical();
            KeyViewerUiTheme.Label(label);

            // Unique control names allocated up-front in draw order so focus tracking stays stable.
            // 先按绘制顺序分配唯一的控件名,保证焦点跟踪一致。
            // The two prefixes are a closed set, so the per-pass sequence can be expanded once into
            // a lookup table instead of concatenating five strings per picker per event. `prefix`
            // selects WHICH table — indexing the table with the bare sequence (the first version
            // of this optimisation) handed the editor "cpi_N" names too, silently undoing the
            // fme_cpi_ namespacing this very method documents.
            // 两个前缀是封闭集合，故每次 pass 的序号可一次性展开成查表，而不必每个取色器每事件
            // 拼接五个字符串。`prefix` 决定用**哪一张**表——最初的优化拿裸序号去索引，于是编辑器
            // 也拿到了 "cpi_N"，静默废掉了本方法注释里写明的那套 fme_cpi_ 隔离。
            string[] names = string.Equals(prefix, EditorColorPickerPrefix, System.StringComparison.Ordinal)
                ? EditorColorPickerNames
                : SettingsColorPickerNames;
            string ctrlR, ctrlG, ctrlB, ctrlA, ctrlHex;
            if (colorPickerFieldSeq >= 0 && colorPickerFieldSeq + 5 <= names.Length)
            {
                int n = colorPickerFieldSeq;
                ctrlR = names[n]; ctrlG = names[n + 1]; ctrlB = names[n + 2];
                ctrlA = names[n + 3]; ctrlHex = names[n + 4];
                colorPickerFieldSeq += 5;
            }
            else
            {
                ctrlR = prefix + (++colorPickerFieldSeq);
                ctrlG = prefix + (++colorPickerFieldSeq);
                ctrlB = prefix + (++colorPickerFieldSeq);
                ctrlA = prefix + (++colorPickerFieldSeq);
                ctrlHex = prefix + (++colorPickerFieldSeq);
            }

            // `label` arrives already suffixed so the four call sites hand over interned literals
            // ("R:", "G:", …) instead of concatenating `name + ":"` on every IMGUI event — a
            // parameter is never constant-folded, so the old form allocated a string per channel,
            // per picker, per event.
            // `label` 传进来时**已带冒号**，故四个调用点直接给 interned 字面量（"R:"、"G:"…），
            // 而不再在每个 IMGUI 事件里拼 `name + ":"`——参数不会被常量折叠，旧写法等于每通道、
            // 每取色器、每事件分配一个字符串。
            void DrawChannel(string ctrl, string label, ref float channel)
            {
                GUILayout.BeginHorizontal();
                KeyViewerUiTheme.Label(label, ChannelLabelWidth);
                GUILayout.FlexibleSpace();
                channel = KeyViewerUiTheme.HorizontalSlider(channel, 0f, 1f,
                    names == EditorColorPickerNames ? editorChannelSliderWidth : ChannelSliderWidth);
                // Text input keeps Unity's 0-1 scale; use the Hex field below for precise values.
                // 文本框保持 0-1;要精确取色时用下面的 Hex 输入。
                string txt = TextInputField(ctrl, FormatChannel(ctrl, channel), ChannelEditWidth);
                if (float.TryParse(txt, out float val) && IsFiniteFloat(val))
                    channel = Mathf.Clamp01(val);
                GUILayout.EndHorizontal();
            }

            DrawChannel(ctrlR, "R:", ref currentColor.r);
            DrawChannel(ctrlG, "G:", ref currentColor.g);
            DrawChannel(ctrlB, "B:", ref currentColor.b);
            DrawChannel(ctrlA, "A:", ref currentColor.a);

            // Direct #RRGGBB / #RRGGBBAA hex entry. / 直接输入 #RRGGBB 或 #RRGGBBAA
            GUILayout.BeginHorizontal();
            KeyViewerUiTheme.Label("Hex:", ChannelLabelWidth);
            GUILayout.FlexibleSpace();
            string hex = TextInputField(ctrlHex, ColorToHexCached(currentColor), HexEditWidth);
            if (TryParseHex(hex, out Color parsed))
                currentColor = parsed;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (previewLabelLang != I18n.Lang)
            {
                previewLabelLang = I18n.Lang;
                previewLabel = I18n.Tr("preview") + ":";
            }
            KeyViewerUiTheme.Label(previewLabel, PreviewLabelWidth);
            GUILayout.FlexibleSpace();
            Rect previewRect = GUILayoutUtility.GetRect(100, 20);
            KeyViewerUiTheme.DrawPreview(previewRect, currentColor);
            GUILayout.EndHorizontal();
            if (KeyViewerUiTheme.Button(I18n.Tr("reset_default")))
            {
                currentColor = defaultColor;
            }
            GUILayout.EndVertical();
            return currentColor;
        }

        private int perKeyColorSelected = -1;
        private int perKeyColorTypeIndex = -1;

        private void DrawPerKeyColorSettings()
        {
            GUILayout.BeginVertical("box");
            KeyCode[] keyCodes = GetKeyCode();
            KeyCode[] footKeyCodes = GetFootKeyCode();
            // Every index below is driven by profile data (key arrays and the per-row back
            // sequence). EnsureSettingsArrays currently guarantees the lengths, but a load path
            // that bypassed it would throw IndexOutOfRange inside OnGUI — which disables the whole
            // settings window, not just this row. Skip what is not there instead.
            // 下面的索引全部来自配置数据（按键数组与每排序列）。EnsureSettingsArrays 目前保证了
            // 长度，但任何绕过它的加载路径都会在 OnGUI 内抛 IndexOutOfRange——整个设置窗口会被
            // 禁用，而不只是这一行。缺失的部分直接跳过。
            if (keyCodes == null || keyCodes.Length < 8)
            {
                GUILayout.EndVertical();
                return;
            }

            KeyViewerUiTheme.Label(I18n.Tr("row1_keys") + ":");
            GUILayout.BeginHorizontal();
            for (int i = 0; i < 8; i++) DrawPerKeyColorBtn(i, KeyToString(keyCodes[i]));
            GUILayout.EndHorizontal();

            byte[] backSequence = GetBackSequence();
            if (backSequence.Length > 0)
            {
                KeyViewerUiTheme.Label(I18n.Tr("row2_keys") + ":");
                GUILayout.BeginHorizontal();
                for (int b = 0; b < backSequence.Length && b < 8; b++)
                    if (backSequence[b] < keyCodes.Length)
                        DrawPerKeyColorBtn(backSequence[b], KeyToString(keyCodes[backSequence[b]]));
                GUILayout.EndHorizontal();
            }

            if (backSequence.Length > 8)
            {
                KeyViewerUiTheme.Label(I18n.Tr("row3_keys") + ":");
                GUILayout.BeginHorizontal();
                for (int b = 8; b < backSequence.Length; b++)
                {
                    // Body, not loop condition — the row-2 loop above does the same. As a
                    // condition this test terminates the loop, dropping every remaining row-3 key.
                    // 放在循环体而非循环条件——上方的第 2 排循环同样如此。作为条件时该检查会终止
                    // 循环，使第 3 排剩余所有按键一起消失。
                    if (backSequence[b] < keyCodes.Length)
                        DrawPerKeyColorBtn(backSequence[b], KeyToString(keyCodes[backSequence[b]]));
                }
                GUILayout.EndHorizontal();
            }

            if (footKeyCodes != null && footKeyCodes.Length > 0)
            {
                KeyViewerUiTheme.Label(I18n.Tr("foot_keys") + ":");
                int rows = footKeyCodes.Length <= 8 ? 1 : 2;
                for (int r = 0; r < rows; r++)
                {
                    GUILayout.BeginHorizontal();
                    int start = r * 8;
                    int end = Mathf.Min(start + 8, footKeyCodes.Length);
                    for (int f = start; f < end; f++)
                        DrawPerKeyColorBtn(FootKeyBase + f, KeyToString(footKeyCodes[f]));
                    GUILayout.EndHorizontal();
                }
            }

            GUILayout.Space(5);
            GUILayout.BeginHorizontal();
            DrawPerKeyColorBtn(MaxKeySlots, "KPS");
            DrawPerKeyColorBtn(MaxKeySlots + 1, "Total");
            GUILayout.EndHorizontal();

            if (perKeyColorSelected >= 0 && perKeyColorSelected < PerKeySlotCount)
                DrawPerKeyColorEditor(perKeyColorSelected);

            if (KeyViewerUiTheme.Button(I18n.Tr("per_key_color_reset")))
            { Settings.Data.InitPerKeyColors(); UpdateAllKeyColors(); SaveSettingsFromGui(); }
            if (KeyViewerUiTheme.Button(I18n.Tr("auto_rainbow")))
                AutoAssignRainbowColors();

            GUILayout.EndVertical();
        }

        // Cached button styles — IMGUI redraws every event; the old per-call new GUIStyle(...) in the
        // per-key loop was ~26 allocations per frame. textColor is set per call, before the single
        // Button that consumes the style. / 缓存的按钮样式——IMGUI 每事件重绘;旧实现在每键循环里
        // 逐调用 new GUIStyle(...) 约每帧 26 次分配。textColor 在每次调用时、紧随其后的唯一
        // Button 消费前设置。
        private static GUIStyle perKeyBtnStyle;
        private static GUIStyle redBtnStyle;

        private void DrawPerKeyColorBtn(int idx, string label)
        {
            // PerKeyBackground is populated by the ProfileData constructor, which FromJsonOverwrite
            // can bypass; a null/short array here would throw inside OnGUI and disable the whole
            // settings window. / PerKeyBackground 由 ProfileData 构造函数填充，而 FromJsonOverwrite
            // 可绕过构造函数；数组为 null 或过短会在 OnGUI 内抛异常并禁用整个设置窗口。
            Color c = idx >= 0 && Settings.Data.PerKeyBackground != null && idx < Settings.Data.PerKeyBackground.Length
                ? Settings.Data.PerKeyBackground[idx]
                : Color.white;
            if (perKeyBtnStyle == null) perKeyBtnStyle = new GUIStyle(GUI.skin.button);
            perKeyBtnStyle.normal.textColor = c.grayscale > 0.5f ? Color.black : Color.white;
            if (perKeyColorSelected == idx)
                GUI.backgroundColor = Color.Lerp(c, Color.white, 0.4f);
            else
                GUI.backgroundColor = c;
            bool pressed = KeyViewerUiTheme.Button(label, perKeyBtnStyle);
            GUI.backgroundColor = Color.white;
            if (pressed)
            {
                if (perKeyColorSelected != idx) perKeyColorTypeIndex = -1;
                perKeyColorSelected = perKeyColorSelected == idx ? -1 : idx;
            }
        }

        private static string PerKeyLabel(int s) => s switch
        {
            MaxKeySlots => "KPS",
            MaxKeySlots + 1 => "Total",
            _ => KeyToString(GetKeyCodeForIndex(s))
        };

        // Type sets per slot kind — static: the GUI redraws every event, so per-call new[] was steady
        // garbage. / 槽位类型集合——静态:GUI 每事件重绘,逐调用 new[] 是持续垃圾。
        private static readonly int[] PerKeyMainTypes = { 0, 1, 2, 3, 4, 5, 6, 7 };
        private static readonly int[] PerKeyFootTypes = { 0, 1, 2, 3, 4, 5 };
        private static readonly int[] KpsTotalTypes = { 0, 2, 4 };

        private static int[] PerKeyTypeOrder(int s) => s >= MaxKeySlots
            ? KpsTotalTypes
            : s >= FootKeyBase ? PerKeyFootTypes : PerKeyMainTypes;

        private bool DrawColorFoldout(int t, string name)
        {
            DrawFoldoutItemButton(name, ref perKeyColorTypeIndex, t);
            return perKeyColorTypeIndex == t;
        }

        private void DrawPerKeyColorEditor(int s)
        {
            GUILayout.Space(5);
            KeyViewerUiTheme.Label("Key " + s + " (" + PerKeyLabel(s) + ")");
            // Foot keys skip rain color types (6,7); PerKeyTypeOrder excludes them
            // 脚键不提供雨滴配色(6,7);PerKeyTypeOrder 已排除
            string rainKey = s < 8 ? "color_rain1" : s < 16 ? "color_rain2" : s < FootKeyBase ? "color_rain3" : "";

            // Reused scratch arrays. This method runs for EVERY key on EVERY IMGUI event, and the
            // three literal arrays below were three fresh allocations per key per event — with 24
            // keys and the ≥2 events per frame that is 150+ objects per frame, forever, on the
            // Colors tab. / 复用暂存数组。该方法对**每个**按键在**每个** IMGUI 事件里都跑，而下面
            // 三个数组字面量是每按键每事件三次新分配——24 个按键、每帧 ≥2 个事件即每帧 150+ 个
            // 对象，永不停歇，且就在 Colors 页上。
            PerKeyTypeNames[0] = I18n.Tr("color_bg"); PerKeyTypeNames[1] = I18n.Tr("color_bg_clicked");
            PerKeyTypeNames[2] = I18n.Tr("color_outline"); PerKeyTypeNames[3] = I18n.Tr("color_outline_clicked");
            PerKeyTypeNames[4] = I18n.Tr("color_text"); PerKeyTypeNames[5] = I18n.Tr("color_text_clicked");
            PerKeyTypeNames[6] = I18n.Tr(rainKey);
            PerKeyTypeNames[7] = rainKey.Length > 0 ? "Ghost " + PerKeyTypeNames[6] : PerKeyTypeNames[6];
            PerKeyTypeValues[0] = Settings.Data.PerKeyBackground[s]; PerKeyTypeValues[1] = Settings.Data.PerKeyBackgroundClicked[s];
            PerKeyTypeValues[2] = Settings.Data.PerKeyOutline[s]; PerKeyTypeValues[3] = Settings.Data.PerKeyOutlineClicked[s];
            PerKeyTypeValues[4] = Settings.Data.PerKeyText[s]; PerKeyTypeValues[5] = Settings.Data.PerKeyTextClicked[s];
            PerKeyTypeValues[6] = Settings.Data.PerKeyRainColor[s]; PerKeyTypeValues[7] = Settings.Data.PerKeyGhostRainColor[s];
            PerKeyTypeDefaults[0] = Background; PerKeyTypeDefaults[1] = BackgroundClicked;
            PerKeyTypeDefaults[2] = Outline; PerKeyTypeDefaults[3] = OutlineClicked;
            PerKeyTypeDefaults[4] = Text; PerKeyTypeDefaults[5] = TextClicked;
            // The rain default is PER ROW, not one global colour. The ProfileData ctor,
            // InitPerKeyColors, SafeEnsureRain and the v4->v5 migration all resolve slot i through
            // ProfileData.DefaultPerKeyRainColor(i), which maps slots 0-7/8-15/16-23 onto rain row
            // 1/2/3. Using the row-1 global here meant "reset default" on a row-2 or row-3 key wrote
            // a colour no other path would ever produce for that slot — so the picker's default
            // disagreed with what the same slot receives from a profile reset.
            // 雨色默认值是**按排**的，不是某一个全局色。ProfileData 构造函数、`InitPerKeyColors`、
            // `SafeEnsureRain` 与 v4→v5 迁移全都用 `ProfileData.DefaultPerKeyRainColor(i)` 解析槽位 i
            // （0-7/8-15/16-23 → 第 1/2/3 排）。此处用第 1 排的全局色，意味着对第 2、3 排的按键点
            // 「恢复默认」会写入一个**其它任何路径都不会为该槽位产生**的颜色——于是取色器的默认值与
            // 同一槽位在「重置配置」时得到的值互相矛盾。
            PerKeyTypeDefaults[6] = ProfileData.DefaultPerKeyRainColor(s);
            PerKeyTypeDefaults[7] = GhostRainColorDefault;
            string[] typeNames = PerKeyTypeNames;
            Color[] values = PerKeyTypeValues;
            Color[] defaults = PerKeyTypeDefaults;

            int[] typeOrder = PerKeyTypeOrder(s);
            for (int ti = 0; ti < typeOrder.Length; ti++)
            {
                int t = typeOrder[ti];
                bool expanded = DrawColorFoldout(t, typeNames[t]);
                using var palette = new KeyViewerUiTheme.FoldoutBody(nameof(perKeyColorTypeIndex), expanded, t);
                if (!palette.Visible) continue;

                GUILayout.BeginHorizontal();
                GUILayout.Space(15);
                GUILayout.BeginVertical("box");
                Color newColor = DrawColorPicker(typeNames[t], values[t], defaults[t]);
                if (newColor != values[t])
                {
                    SetPerKeyColor(s, t, newColor);
                    UpdateAllKeyColors();
                    // Types 6 and 7 are the per-key rain / ghost-rain colours, and they are the
                    // per-key counterpart of the global list's own `if (i >= 6) RefreshRainDropColors()`
                    // at the top of this file. A drop's colour is baked in at creation, and
                    // UpdateAllKeyColors only writes Keys[i].rainColor for the NEXT drop — so without
                    // this the drops already on screen kept the old colour. With a tall track and a
                    // slow speed (the rain page allows height up to 2000) that lasts many seconds,
                    // which is exactly the reported "the colour control does nothing". Ghost rain is
                    // the worst case: PerKeyGhostRainColor is read for LIVE drops in exactly one
                    // place in the whole codebase, RefreshDropColors, so without this call the
                    // per-key ghost-rain colour was effectively dead.
                    // 类型 6/7 是每键雨色/鬼雨色，与本文件顶部全局列表自己的
                    // `if (i >= 6) RefreshRainDropColors()` 恰好是一对。雨滴颜色在创建时烙入，而
                    // `UpdateAllKeyColors` 只写 `Keys[i].rainColor` 供**下一滴**使用——故缺了这一句，
                    // 已经在屏的雨滴就会保持旧色。高轨道配慢速度（雨滴页高度上限 2000）能持续数秒，
                    // 正是「颜色控件点了没反应」那条反馈。鬼雨最糟：`PerKeyGhostRainColor` 对
                    // **在飞**雨滴的读取点全仓**只有** `RefreshDropColors` 一处，缺了这一句，
                    // 每键鬼雨色基本等于死的。
                    if (t >= 6) RefreshRainDropColors();
                    SaveSettingsFromGui();
                }
                GUILayout.EndVertical();
                GUILayout.EndHorizontal();
            }

            if (s < MaxKeySlots && Settings.Data.Count != null && s < Settings.Data.Count.Length)
                DrawPerKeyCountReset(s);
        }

        private static readonly string[] PerKeyTypeNames = new string[8];
        private static readonly Color[] PerKeyTypeValues = new Color[8];
        private static readonly Color[] PerKeyTypeDefaults = new Color[8];

        /// <summary>Per-slot caches for the count row: control name, button label, and the count
        /// that label was built for. Sized for the widest slot count the fixed layouts use. The
        /// width option is an INSTANCE field: a static one would run the partial class's static
        /// constructor on first touch, pulling GUIContent/GUILayoutOption into type load and making
        /// every caller require UnityEngine.IMGUIModule — even ones that never draw a GUI. /
        /// 计数行按槽位的缓存：控件名、按钮文本、以及该文本所对应的计数。尺寸覆盖固定布局用到的
        /// 最大槽位数。宽度选项是**实例**字段：静态的会在该分部类首次被触碰时运行静态构造，
        /// 把 GUIContent/GUILayoutOption 拖进类型加载，使所有调用方都需要
        /// UnityEngine.IMGUIModule——包括从不绘制界面的那些。
        /// </summary>
        private static readonly string[] PerKeyCountCtrlNames = BuildPerKeyCountCtrlNames(MaxKeySlots);
        private static readonly string[] perKeyResetLabelText = new string[MaxKeySlots];
        private static readonly int[] perKeyResetLabelCache = new int[MaxKeySlots];
        // The label cache is compared against live state and is therefore keyed on more than the
        // count: the label is localized, so the language joins the key, and a null entry is treated
        // as "never built" rather than relying on an int sentinel -- a fresh config has Count[s] == 0
        // for every slot, so a 0 sentinel matched on the very first frame and left the button text
        // null (an empty button) until the count happened to change. / 标签缓存与实时状态比较，故键
        // 不止计数一个：标签是本地化的，故语言也是键的一部分；"尚未构建"改用 null 判定而非 int
        // 哨兵——全新配置的每个槽位 Count[s] 都是 0，0 哨兵在第一帧就命中，按钮文本保持 null
        // （空按钮）直到计数恰好变化。
        private static readonly string[] perKeyResetLabelLang = new string[MaxKeySlots];
        private static readonly System.Text.StringBuilder perKeyCtrlBuilder = new System.Text.StringBuilder(24);
        private readonly GUILayoutOption perKeyCountWidth = GUILayout.Width(64f);

        private static string[] BuildPerKeyCountCtrlNames(int count)
        {
            var names = new string[count];
            for (int i = 0; i < count; i++) names[i] = "perkey_cnt_" + i;
            return names;
        }

        private static string PerKeyCountCtrl(int slot)
        {
            if (slot < 0 || slot >= PerKeyCountCtrlNames.Length)
            {
                perKeyCtrlBuilder.Length = 0;
                perKeyCtrlBuilder.Append("perkey_cnt_").Append(slot);
                return perKeyCtrlBuilder.ToString();
            }
            return PerKeyCountCtrlNames[slot];
        }

        /// <summary>Pre-expanded "<prefix><n>" control names, one table per window. The prefixes
        /// are a closed set ("cpi_" for the settings window, "fme_cpi_" for the FreeMake editor)
        /// and the per-pass sequence counter only ever grows from 0, so every name a pass can
        /// produce is known up front. Falls back to concatenation if a pass ever exceeds the
        /// table. / 每个窗口一张「前缀 + 序号」控件名预展开表。前缀是封闭集合（设置窗口 "cpi_"、
        /// FreeMake 编辑器 "fme_cpi_"），且每次 pass 的序号只会从 0 递增，故某个 pass 可能产生的
        /// 每个名字都是预先已知的。若某个 pass 超出表长则退回拼接。</summary>
        private const int ColorPickerNameCount = 512;
        private const string EditorColorPickerPrefix = "fme_cpi_";
        private static readonly string[] SettingsColorPickerNames = BuildColorPickerNames("cpi_");
        private static readonly string[] EditorColorPickerNames = BuildColorPickerNames(EditorColorPickerPrefix);
        private readonly GUILayoutOption ChannelLabelWidth = GUILayout.Width(40f);
        private readonly GUILayoutOption ChannelSliderWidth = GUILayout.Width(128f);
        private readonly GUILayoutOption editorChannelSliderWidth = GUILayout.Width(88f);
        private readonly GUILayoutOption ChannelEditWidth = GUILayout.Width(72f);
        private readonly GUILayoutOption HexEditWidth = GUILayout.Width(160f);
        private readonly GUILayoutOption PreviewLabelWidth = GUILayout.Width(80f);
        // The preview caption is the same string for every picker; build it once per language
        // instead of concatenating I18n.Tr("preview") + ":" on every picker, every event.
        // 预览标题对每个取色器都是同一个字符串；按语言建一次，而不是每取色器每事件都拼一次。
        private string previewLabel;
        private string previewLabelLang;

        private static string[] BuildColorPickerNames(string prefix)
        {
            var names = new string[ColorPickerNameCount];
            for (int i = 0; i < ColorPickerNameCount; i++) names[i] = prefix + i;
            return names;
        }

        /// <summary>Channel echo, rebuilt only when THIS channel's value actually changes.
        ///
        /// This was a single shared slot — one float and one string for the whole type — while
        /// FormatChannel runs four times per picker (R, G, B, A) with four *different* values. The
        /// cache could therefore only ever hit when two adjacent channels happened to be exactly
        /// equal, i.e. almost never, so the "only rebuild on change" claim never actually saved
        /// anything: it formatted four strings per picker per event anyway. That is the third time
        /// this codebase has shipped a one-slot cache standing in for N consumers (groupTotals in
        /// round 46, the float-field echo in round 101, and this).
        ///
        /// Keyed by the field's control name, which is already unique per channel per picker
        /// (cpi_12, cpi_13, …) and is exactly the identity TextInputField uses for its buffer. Two
        /// pickers expanded at once therefore do not share an entry, and a value that genuinely
        /// changes still re-formats because the comparison is on the float.
        ///
        /// 通道回显，仅在**本通道**的值真的变化时重建。
        ///
        /// 此前是**全类型共享的一个槽**（一个 float + 一个 string），而 FormatChannel 每个取色器要
        /// 跑**四次**（R/G/B/A）且带着四个**不同**的值。故该缓存只有在相邻两通道恰好相等时才可能命中
        /// ——几乎永不命中，即「仅在变化时重建」这个说法**从未真正省下任何东西**：它照样每取色器
        /// 每事件格式化四个字符串。这已是本代码库第三次把「一个槽位」当成 N 个消费者来用
        /// （第 46 轮的 groupTotals、第 101 轮的浮点回显、以及此处）。
        ///
        /// 以控件名为键——它本就是每通道每取色器唯一的（cpi_12、cpi_13…），且正是 TextInputField
        /// 用来标识缓冲区的那个身份。故同时展开两个取色器不会共用同一条，且值真的变了仍会重新格式化，
        /// 因为比较的是 float 本身。
        /// </summary>
        private string FormatChannel(string ctrl, float v)
        {
            int i = channelEchoIndex(ctrl);
            if (i >= 0)
            {
                if (channelEchoText[i] != null && channelEchoValue[i] == v) return channelEchoText[i];
                channelEchoValue[i] = v;
                channelEchoText[i] = v.ToString("F2");
                return channelEchoText[i];
            }
            // Control name outside the table: no cache, just format. Same fall-through the
            // float-field echo uses for sequence numbers past its table.
            // 控件名不在表内：不缓存，直接格式化。与浮点回显对超表长序号的处理一致。
            return v.ToString("F2");
        }

        private static readonly float[] channelEchoValue = CreateChannelEchoValues();
        private static readonly string[] channelEchoText = new string[ChannelEchoSlots];
        private const int ChannelEchoSlots = 64;

        private static float[] CreateChannelEchoValues()
        {
            float[] v = new float[ChannelEchoSlots];
            for (int i = 0; i < v.Length; i++) v[i] = float.NaN;
            return v;
        }

        /// <summary>Map a control name to a cache slot by its trailing integer ("cpi_12" -> 12).
        /// A picker draws five consecutive names, so the trailing number IS the identity.
        ///
        /// Only the digits are parsed, so "cpi_12" and "fme_cpi_12" land on the SAME slot and the
        /// two windows share an entry. That is deliberate and harmless: the cached text is a pure
        /// function of the float, and the float is what gets compared before the cache is trusted, so
        /// a shared slot can only ever hand back the correct string. Separating the prefixes would
        /// buy nothing and cost a second table.
        /// 把控件名按其结尾整数映射到缓存槽（"cpi_12" -> 12）。一个取色器连画五个连续名字，
        /// 故结尾数字**就是**身份。
        ///
        /// 只解析数字，故 "cpi_12" 与 "fme_cpi_12" 落在**同一个**槽、两个窗口共用一条。这是**刻意**
        /// 且无害的：缓存里的文本是那个 float 的纯函数，而取用前比较的正是 float，故共用只可能交出
        /// 正确的字符串。按前缀分开既没收益，又要多一张表。
        /// </summary>
        private static int channelEchoIndex(string ctrl)
        {
            if (ctrl == null) return -1;
            int end = ctrl.Length - 1;
            while (end >= 0 && ctrl[end] >= '0' && ctrl[end] <= '9') end--;
            if (end == ctrl.Length - 1 || end < 0) return -1;
            int n = 0;
            for (int i = end + 1; i < ctrl.Length; i++)
            {
                n = n * 10 + (ctrl[i] - '0');
                if (n >= ChannelEchoSlots) return -1;
            }
            return n;
        }

        private static void SetPerKeyColor(int s, int t, Color color)
        {
            switch (t)
            {
                case 0: Settings.Data.PerKeyBackground[s] = color; break;
                case 1: Settings.Data.PerKeyBackgroundClicked[s] = color; break;
                case 2: Settings.Data.PerKeyOutline[s] = color; break;
                case 3: Settings.Data.PerKeyOutlineClicked[s] = color; break;
                case 4: Settings.Data.PerKeyText[s] = color; break;
                case 5: Settings.Data.PerKeyTextClicked[s] = color; break;
                case 6: Settings.Data.PerKeyRainColor[s] = color; break;
                case 7: Settings.Data.PerKeyGhostRainColor[s] = color; break;
            }
        }

        private void DrawPerKeyCountReset(int s)
        {
            GUILayout.Space(5);
            if (redBtnStyle == null)
                redBtnStyle = new GUIStyle(GUI.skin.button) { normal = { textColor = Color.red } };
            GUILayout.BeginHorizontal();
            // Manual count entry — the fixed-layout twin of the FreeMake editor's field: set
            // this key's count to any value, with the global TotalCount following the delta so
            // the Total panel stays truthful. Parses live while typing (same as the editor).
            // 手动输入计数——FreeMake 编辑器同款功能在固定布局这边的镜像：把该键计数设为
            // 任意值，全局 TotalCount 按差额同步。输入即解析（与编辑器一致）。
            // Both ToString calls and the two string concatenations ran for EVERY key on EVERY
            // IMGUI event, including the ones the user never scrolled to. Cache the button label
            // against the count it displays, and reuse one control name per slot.
            // 两次 ToString 与两处字符串拼接此前对**每个**按键在**每个** IMGUI 事件都执行，包括
            // 用户根本没滚到的那些。现把按钮文本按其显示的计数缓存，并为每个槽位复用一个控件名。
            int displayedCount = Settings.Data.Count[s];
            // Count + language + a null check make up the cache key. Comparing the count alone
            // left a brand-new profile with a null label on every slot, and left the text stale
            // after a language switch; either way the button below is handed null. / 计数、语言、
            // 以及一次 null 判定共同构成缓存键。只比计数会让全新配置的每个槽位拿到 null 标签，
            // 切语言后文本也陈旧——两种情况都会把 null 交给下面的按钮。
            if (perKeyResetLabelCache[s] != displayedCount
                || !string.Equals(perKeyResetLabelLang[s], I18n.Lang, System.StringComparison.Ordinal)
                || perKeyResetLabelText[s] == null)
            {
                perKeyResetLabelCache[s] = displayedCount;
                perKeyResetLabelLang[s] = I18n.Lang;
                perKeyResetLabelText[s] = I18n.Tr("reset_counts") + " (" + displayedCount.ToString() + ")";
            }
            if (TryEditCountField(PerKeyCountCtrl(s), displayedCount.ToString(), perKeyCountWidth, out int newCount)
                && newCount != displayedCount)
            {
                SetFixedSlotCount(Settings.Data, s, newCount);
                if (Keys != null && s < Keys.Length && Keys[s]?.value != null)
                    Keys[s].value.text = newCount.ToString();
                SaveSettingsFromGui();
            }
            if (KeyViewerUiTheme.Button(perKeyResetLabelText[s], redBtnStyle))
            {
                // Give this key's presses back to the Total, mirroring the FreeMake reset —
                // previously the per-key reset zeroed the count but left the Total counting
                // them forever. / 把该键的按压还给 Total，与 FreeMake 重置对齐——此前每键
                // 重置只清零计数，Total 却永远算着这些按压。
                SetFixedSlotCount(Settings.Data, s, 0);
                if (keyPressTimes != null && s < keyPressTimes.Length && keyPressTimes[s] != null)
                    keyPressTimes[s].Clear();
                if (lastPerKeyKps != null && s < lastPerKeyKps.Length)
                    lastPerKeyKps[s] = 0;
                if (Keys != null && s < Keys.Length && Keys[s]?.value != null)
                    Keys[s].value.text = "0";
                SaveSettingsFromGui();
            }
            GUILayout.EndHorizontal();
        }

        private static KeyCode GetKeyCodeForIndex(int idx)
        {
            KeyCode[] main = GetKeyCode();
            if (main != null && idx < main.Length) return main[idx];
            KeyCode[] foot = GetFootKeyCode();
            int fi = idx - FootKeyBase;
            if (foot != null && fi >= 0 && fi < foot.Length) return foot[fi];
            return KeyCode.None;
        }

        private void DrawColorSection()
        {
            ColorExpanded ??= new bool[12];

            if (KeyViewer.IsFullKeyboard)
            {
                DrawFullKeyboardColorSection();
                return;
            }
            if (IsCustomLayout)
            {
                // Per-key colors are per node in the editor; global colors still apply to
                // nodes without custom colors. / 每键颜色在编辑器里按节点配置；全局颜色仍
                // 作用于未开自定义配色的节点。
                KeyViewerUiTheme.Label(I18n.Tr("fm_color_hint"));
                DrawColorSettings();
                return;
            }
            bool pk = KeyViewerUiTheme.Switch(Settings.Data.EnablePerKeyColors, I18n.Tr("per_key_colors"));
            if (pk != Settings.Data.EnablePerKeyColors)
            {
                Settings.Data.EnablePerKeyColors = pk;
                ResetKeyViewer();
                UpdateAllKeyColors();
                SaveSettingsFromGui();
            }
            if (Settings.Data.EnablePerKeyColors)
                DrawPerKeyColorSettings();
            else
                DrawColorSettings();
        }

        // ======================== Full Keyboard (108K) color section ========================
        private void DrawFullKeyboardColorSection()
        {
            GUILayout.BeginVertical("box");

            bool unified = KeyViewerUiTheme.Switch(Settings.Data.EnableFullKeyboardUnifiedColor, I18n.Tr("fk_unified_color"));
            if (unified != Settings.Data.EnableFullKeyboardUnifiedColor)
            {
                Settings.Data.EnableFullKeyboardUnifiedColor = unified;
                UpdateAllKeyColors();
                SaveSettingsFromGui();
            }

            fkColorNames[0] = I18n.Tr("color_bg");
            fkColorNames[1] = I18n.Tr("color_bg_clicked");
            fkColorNames[2] = I18n.Tr("color_outline");
            fkColorNames[3] = I18n.Tr("color_outline_clicked");
            fkColorNames[4] = I18n.Tr("color_text");
            fkColorNames[5] = I18n.Tr("color_text_clicked");
            string[] names = fkColorNames;
            fullKeyboardDefaults[0] = Background; fullKeyboardDefaults[1] = BackgroundClicked;
            fullKeyboardDefaults[2] = Outline; fullKeyboardDefaults[3] = OutlineClicked;
            fullKeyboardDefaults[4] = Text; fullKeyboardDefaults[5] = TextClicked;
            Color[] defaults = fullKeyboardDefaults;
            for (int i = 0; i < 6; i++)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Space(15);
                Color cur = GetFullKeyboardColor(i);
                Color newColor = DrawColorPicker(names[i], cur, defaults[i]);
                if (newColor != cur)
                {
                    SetFullKeyboardColor(i, newColor);
                    UpdateAllKeyColors();
                    SaveSettingsFromGui();
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.Space(5);
            if (Settings.Data.FullKeyboardShowKpsTotal)
            {
                // KPS/Total colors only apply when unified color is OFF; with unified ON they follow
                // the FullKeyboard color set above, so hide these controls to avoid dead settings.
                // 仅当统一色关闭时 KPS/Total 单独配色才生效;开启时它们跟随上面的 FullKeyboard 配色,故隐藏入口避免无效设置。
                if (!Settings.Data.EnableFullKeyboardUnifiedColor)
                {
                    DrawKpsTotalColors(MaxKeySlots, I18n.Tr("kps_colors"), ref kpsColorType);
                    GUILayout.Space(3);
                    DrawKpsTotalColors(MaxKeySlots + 1, I18n.Tr("total_colors"), ref totalColorType);
                }
            }

            GUILayout.EndVertical();
        }

        private static Color GetFullKeyboardColor(int dim) => dim switch
        {
            0 => Settings.Data.FullKeyboardBackground,
            1 => Settings.Data.FullKeyboardBackgroundClicked,
            2 => Settings.Data.FullKeyboardOutline,
            3 => Settings.Data.FullKeyboardOutlineClicked,
            4 => Settings.Data.FullKeyboardText,
            _ => Settings.Data.FullKeyboardTextClicked
        };

        private static void SetFullKeyboardColor(int dim, Color c)
        {
            switch (dim)
            {
                case 0: Settings.Data.FullKeyboardBackground = c; break;
                case 1: Settings.Data.FullKeyboardBackgroundClicked = c; break;
                case 2: Settings.Data.FullKeyboardOutline = c; break;
                case 3: Settings.Data.FullKeyboardOutlineClicked = c; break;
                case 4: Settings.Data.FullKeyboardText = c; break;
                default: Settings.Data.FullKeyboardTextClicked = c; break;
            }
        }
    }
}
