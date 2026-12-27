// Settings data model and serialization helpers / 设置数据模型和序列化辅助类
// All user-configurable options are stored here and persisted as JSON / 所有用户可配置选项都存储在这里并序列化为 JSON

using System;
using System.Collections.Generic;
using System.Globalization;
using Newtonsoft.Json;
using Newtonsoft.Json.Serialization;
using TMPro;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Settings
{
    [System.Serializable]
    [JsonObject(MemberSerialization.Fields)]
    public class ProfileData
    {
        public KeyviewerStyle KeyViewerStyle = KeyviewerStyle.Key16;
        public FootKeyviewerStyle FootKeyViewerStyle = FootKeyviewerStyle.Key4;

        public KeyCode[] key8 = {
            KeyCode.Tab, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.E, KeyCode.P, KeyCode.Equals, KeyCode.Backspace, KeyCode.Backslash
        };
        public string[] key8Text = new string[8];
        public KeyCode[] key10 = {
            KeyCode.Tab, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.E, KeyCode.P, KeyCode.Equals, KeyCode.Backspace, KeyCode.Backslash,
            KeyCode.Space, KeyCode.Comma
        };
        public string[] key10Text = new string[10];
        public KeyCode[] key12 = {
            KeyCode.Tab, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.E, KeyCode.P, KeyCode.Equals, KeyCode.Backspace, KeyCode.Backslash,
            KeyCode.Space, KeyCode.C, KeyCode.Comma, KeyCode.Period
        };
        public string[] key12Text = new string[12];
        public KeyCode[] key14 = {
            KeyCode.Tab, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.E, KeyCode.P, KeyCode.Equals, KeyCode.Backspace, KeyCode.Backslash,
            KeyCode.Space, KeyCode.C, KeyCode.Comma, KeyCode.Period, KeyCode.CapsLock, KeyCode.LeftShift
        };
        public string[] key14Text = new string[14];
        public KeyCode[] key16 = {
            KeyCode.Tab, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.E, KeyCode.P, KeyCode.Equals, KeyCode.Backspace, KeyCode.Backslash,
            KeyCode.Space, KeyCode.C, KeyCode.Comma, KeyCode.Period, KeyCode.CapsLock, KeyCode.LeftShift, KeyCode.Return, KeyCode.H
        };
        public string[] key16Text = new string[16];
        public KeyCode[] key20 = {
            KeyCode.Tab, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.E, KeyCode.P, KeyCode.Equals, KeyCode.Backspace, KeyCode.Backslash,
            KeyCode.Space, KeyCode.C, KeyCode.Comma, KeyCode.Period, KeyCode.CapsLock, KeyCode.LeftShift, KeyCode.Return, KeyCode.H,
            KeyCode.LeftControl, KeyCode.D, KeyCode.RightShift, KeyCode.Semicolon
        };
        public string[] key20Text = new string[20];
        public KeyCode[] key24 = {
            KeyCode.Tab, KeyCode.Alpha1, KeyCode.Alpha2, KeyCode.E, KeyCode.P, KeyCode.Equals, KeyCode.Backspace, KeyCode.Backslash,
            KeyCode.Space, KeyCode.C, KeyCode.Comma, KeyCode.Period, KeyCode.CapsLock, KeyCode.LeftShift, KeyCode.Return, KeyCode.H,
            KeyCode.LeftControl, KeyCode.D, KeyCode.RightShift, KeyCode.Q, KeyCode.Z, KeyCode.X, KeyCode.V, KeyCode.B
        };
        public string[] key24Text = new string[24];

        public KeyCode[] key108 = KeyViewer.BuildDefaultKey108();

        public KeyCode[] footkey2 = { KeyCode.F8, KeyCode.F3 };
        public KeyCode[] footkey4 = { KeyCode.F8, KeyCode.F3, KeyCode.F7, KeyCode.F2 };
        public KeyCode[] footkey6 = { KeyCode.F8, KeyCode.F3, KeyCode.F7, KeyCode.F2, KeyCode.F6, KeyCode.F1 };
        public KeyCode[] footkey8 = { KeyCode.F8, KeyCode.F4, KeyCode.F7, KeyCode.F3, KeyCode.F6, KeyCode.F2, KeyCode.F5, KeyCode.F1 };
        public KeyCode[] footkey10 = { KeyCode.F8, KeyCode.F4, KeyCode.F7, KeyCode.F3, KeyCode.F6, KeyCode.F2, KeyCode.F5, KeyCode.F1, KeyCode.F9, KeyCode.F10 };
        public KeyCode[] footkey12 = { KeyCode.F8, KeyCode.F4, KeyCode.F7, KeyCode.F3, KeyCode.F6, KeyCode.F2, KeyCode.F5, KeyCode.F1, KeyCode.F9, KeyCode.F10, KeyCode.F11, KeyCode.F12 };
        public KeyCode[] footkey14 = { KeyCode.F8, KeyCode.F4, KeyCode.F7, KeyCode.F3, KeyCode.F6, KeyCode.F2, KeyCode.F5, KeyCode.F1, KeyCode.F9, KeyCode.F10, KeyCode.F11, KeyCode.F12, KeyCode.F13, KeyCode.F14 };
        public KeyCode[] footkey16 = { KeyCode.F8, KeyCode.F4, KeyCode.F7, KeyCode.F3, KeyCode.F6, KeyCode.F2, KeyCode.F5, KeyCode.F1, KeyCode.F9, KeyCode.F10, KeyCode.F11, KeyCode.F12, KeyCode.F13, KeyCode.F14, KeyCode.F15, KeyCode.F16 };

        public string[] footkey2Text = new string[2];
        public string[] footkey4Text = new string[4];
        public string[] footkey6Text = new string[6];
        public string[] footkey8Text = new string[8];
        public string[] footkey10Text = new string[10];
        public string[] footkey12Text = new string[12];
        public string[] footkey14Text = new string[14];
        public string[] footkey16Text = new string[16];

        public KeyCode[] GhostKey8 = new KeyCode[8];
        public KeyCode[] GhostKey10 = new KeyCode[10];
        public KeyCode[] GhostKey12 = new KeyCode[12];
        public KeyCode[] GhostKey14 = new KeyCode[14];
        public KeyCode[] GhostKey16 = new KeyCode[16];
        public KeyCode[] GhostKey20 = new KeyCode[20];
        public KeyCode[] GhostKey24 = new KeyCode[24];

        public int[] Count = new int[KeyViewer.MaxKeySlots];
        public int TotalCount;
        // While FreeMake displays a total derived from its nodes, retain the fixed layout
        // accumulator (108K presses cannot be reconstructed from the per-key array).
        public int? FixedLayoutTotalBeforeCustom;
        // Below the display limit Total - sum(slots) already contains the 108K history.
        // At the limit retain that component separately so a later slot edit can recover it.
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
        public int? FixedUnslottedCountAtLimit;

        internal long FixedSlotSum()
        {
            long sum = 0;
            if (Count != null)
                foreach (int count in Count) sum += Math.Max(0, count);
            return sum;
        }

        internal int FixedUnslottedCount(long slotSum)
            => FixedUnslottedCountAtLimit.HasValue && TotalCount == int.MaxValue
                ? Math.Max(0, FixedUnslottedCountAtLimit.Value)
                : (int)Math.Max(0L, (long)TotalCount - slotSum);

        internal void RestoreFixedLayoutTotal()
        {
            if (!FixedLayoutTotalBeforeCustom.HasValue) return;
            TotalCount = FixedLayoutTotalBeforeCustom.Value;
            FixedLayoutTotalBeforeCustom = null;
        }
        /// <summary>Per-profile schema marker used to make migrations idempotent across a crash.
        /// Older files default to 0; normal saves advance it to the current meta version. /
        /// 单 Profile 架构标记，用于让迁移在崩溃后仍可幂等恢复。旧文件默认为 0，正常保存时
        /// 更新到当前 meta 版本。</summary>
        public int DataVersion;

        // Custom label text for KPS and Total displays / KPS 和 Total 显示的自定义标签文本
        // Default to the standard English labels. The GUI detects "user kept the default"
        // by string comparison with "KPS" / "Total" — no bool flag needed because Unity
        // JsonUtility serializes both null and "" identically, and treating the default
        // value as "use default" works as long as we initialize the field to that value.
        // / 默认填标准英文标签。GUI 通过与 "KPS"/"Total" 字符串对比判断"是否使用默认"——
        //   不要 bool 标志:JsonUtility 对 null 和 "" 序列化结果相同,直接用默认值即可。
        public string KpsLabel = "KPS";
        public string TotalLabel = "Total";

        public bool DownLocation;
        public float Size = 1f;
        public bool Enabled = true;

        public Color Background = KeyViewer.Background;
        public Color BackgroundClicked = KeyViewer.BackgroundClicked;
        public Color Outline = KeyViewer.Outline;
        public Color OutlineClicked = KeyViewer.OutlineClicked;
        public Color Text = KeyViewer.Text;
        public Color TextClicked = KeyViewer.TextClicked;
        public Color RainColor = KeyViewer.RainColor;
        public Color RainColor2 = KeyViewer.RainColor2;
        public Color RainColor3 = KeyViewer.RainColor3;

        public Color KpsBackground = KeyViewer.Background;
        public Color KpsOutline = KeyViewer.Outline;
        public Color KpsText = KeyViewer.Text;

        public Color TotalBackground = KeyViewer.Background;
        public Color TotalOutline = KeyViewer.Outline;
        public Color TotalText = KeyViewer.Text;

        // Global fixed-layout glow (FreeMake node glow is stored on FmNode separately).
        // Default off so existing fixed profiles remain unchanged. / 固定布局全局光效
        // （FreeMake 节点光效单独存于 FmNode）。默认关闭，既有固定布局配置不受影响。
        public bool EnableFixedKeyGlow;
        public bool FixedKeyGlowFollowBody = true;
        public Color FixedKeyGlowColor = Color.white;
        public float FixedKeyGlowSize = 20f;
        public float FixedKeyGlowOpacity = 0.7f;
        public bool FixedKeyGlowPressedOverride;
        public bool FixedKeyGlowFollowBodyPressed = true;
        public Color FixedKeyGlowColorPressed = Color.white;
        public float FixedKeyGlowSizePressed = 20f;
        public float FixedKeyGlowOpacityPressed = 0.7f;
        public bool EnableFixedBackgroundGradient;
        public Color FixedBackgroundGradientTop = Color.white;
        public Color FixedBackgroundGradientBottom = Color.black;
        public bool FixedBackgroundGradientPressedOverride;
        public Color FixedBackgroundGradientTopPressed = Color.white;
        public Color FixedBackgroundGradientBottomPressed = Color.black;
        public bool EnableFixedOutlineGradient;
        public Color FixedOutlineGradientTop = Color.white;
        public Color FixedOutlineGradientBottom = Color.black;
        public bool FixedOutlineGradientPressedOverride;
        public Color FixedOutlineGradientTopPressed = Color.white;
        public Color FixedOutlineGradientBottomPressed = Color.black;
        public bool EnableKeyTextGradient;
        public Color KeyTextGradientLeft = Color.white;
        public Color KeyTextGradientRight = Color.white;
        public bool EnableCountTextGradient;
        public Color CountTextGradientLeft = Color.white;
        public Color CountTextGradientRight = Color.white;
        public bool KeyTextGradientPressedOverride;
        public Color KeyTextGradientLeftPressed = Color.white;
        public Color KeyTextGradientRightPressed = Color.white;
        public bool CountTextGradientPressedOverride;
        public Color CountTextGradientLeftPressed = Color.white;
        public Color CountTextGradientRightPressed = Color.white;

        public bool EnableRainEffect = true;
        public bool EnableRainFade = true;
        public bool EnableGhostRain = false;
        public float RainFadeDuration = 0.5f;
        public bool EnableRainGradient = false;
        // Quartz-style rounded corners for the optional rain outline. Disabled by default and
        // never creates rain for Full108 (the existing no-rain guard remains authoritative).
        // Quartz 风格的可选雨滴描边圆角；默认关闭，Full108 仍由既有无雨守卫处理。
        public bool EnableRainRoundedOutline;
        public float RainOutlineCornerRadius;
        public int RainOutlineSides; // 0 = all, 1 = vertical, 2 = horizontal
        public bool EnableRainDotted;
        public float RainDotLength = 12f;
        public float RainGapLength = 8f;
        public float RainFadePx = 40f;
        public float RainEntryFadePx = 0f;
        public bool EnableRainGlow;
        public bool RainGlowFollowBody = true;
        public Color RainGlowColor = Color.white;
        public float RainGlowRange = 20f;
        public float RainGlowOpacity = 0.7f;
        public bool EnableRainForRow1 = true;
        public bool EnableRainForRow2 = true;
        public bool EnableRainForRow3 = true;
        public float RainSpeedRow1 = 100f;
        public float RainSpeedRow2 = 100f;
        public float RainSpeedRow3 = 100f;
        public float RainHeightRow1 = 275f;
        public float RainHeightRow2 = 275f;
        public float RainHeightRow3 = 275f;
        public float RainWidthRow1 = 50f;
        public float RainWidthRow2 = 40f;
        public float RainWidthRow3 = 30f;
        public float RainStartYRow1 = -223f;
        public float RainStartYRow2 = -169f;
        public float RainStartYRow3 = -115f;
        public float GhostRainStartYRow1 = -223f;
        public float GhostRainStartYRow2 = -169f;
        public float GhostRainStartYRow3 = -115f;
        public float GhostRainSpeedRow1 = 100f;
        public float GhostRainSpeedRow2 = 100f;
        public float GhostRainSpeedRow3 = 100f;
        public float GhostRainHeightRow1 = 275f;
        public float GhostRainHeightRow2 = 275f;
        public float GhostRainHeightRow3 = 275f;
        public float GhostRainWidthRow1 = 50f;
        public float GhostRainWidthRow2 = 40f;
        public float GhostRainWidthRow3 = 30f;

        public Vector2 MainKeyViewerPosition = new Vector2(0, 1);
        public Vector2 FootKeyViewerPosition = new Vector2(0.24f, 1f);
        public bool CustomPositionEnabled = false;

        public int FontIndex = 1;
        public string FontName = "";
        public int FontStyleFlags = 0;

        public bool EnableCountFormatting = false;
        public bool HideMainKeyCount = false;
        public bool EnablePerKeyKps = false;
        public bool StreamerMode = false;
        public bool StandardKeyWidth = false;
        public bool HideKpsTotalLabel = false;

        public float KeyFontSize = 20f;
        public bool EnablePressAnimation = false;
        public float PressAnimationScale = 0.95f;
        public bool EnablePressAnimationOnRain = false;
        // Press-animation easing, by name (see KvEasing). The old build hard-coded a plain linear
        // Lerp, so "linear" is the default and reproduces the previous feel exactly. /
        // 按压动画缓动，按名字取用（见 KvEasing）。旧版写死普通线性 Lerp，故默认 "linear" 精确
        // 复刻此前的观感。
        public string PressAnimationEasing = "linear";
        // Press-animation duration in milliseconds. The old hard-coded 80ms is the default. /
        // 按压动画时长（毫秒）。旧版写死的 80ms 即默认值。
        public float PressAnimationDurationMs = 80f;

        // ===== Overlay-wide press transform (Profile-level) / 覆盖层整体按下变换（Profile 级） =====
        // While ANY key is held, the whole overlay container eases from its resting pose to this
        // transform (and back on release), exactly like the reference mod's Profile VectorConfig.
        // Off by default; all values are consumed through clamps. / 任一按键按住期间，整个覆盖层
        // 容器从常态位姿缓动到该变换（松开时缓回），对齐参考模组的 Profile 级 VectorConfig。
        // 默认关闭；所有数值消费时都经钳制。
        public bool UseOverlayPressTransform;
        public float OverlayPressOffsetX;
        public float OverlayPressOffsetY;
        public float OverlayPressRotationX;
        public float OverlayPressRotationY;
        public float OverlayPressRotationZ;
        public float OverlayPressScaleX = 1f;
        public float OverlayPressScaleY = 1f;
        public string OverlayPressEasing = "linear";
        public float OverlayPressDurationMs = 80f;
        public string OverlayReleaseEasing = "linear";
        public float OverlayReleaseDurationMs = 80f;

        // ===== Text outline / shadow (key label and count text resolved separately) =====
        // Outline uses TMP's SDF outline (OUTLINE_ON + _OutlineWidth/_OutlineColor); shadow uses
        // the underlay pass (UNDERLAY_ON + _UnderlayColor/_UnderlayOffsetX/Y/_UnderlaySoftness).
        // Both live on the font MATERIAL, so a style change builds a NEW cached material instead
        // of mutating the shared font-asset material — mutating that would leak the style into
        // every TMP text in the game.
        // / 文字描边/阴影（按键标签与计数文本分别解析）。描边用 TMP 的 SDF 描边
        //（OUTLINE_ON + _OutlineWidth/_OutlineColor）；阴影用 underlay 通道（UNDERLAY_ON +
        // _UnderlayColor/_UnderlayOffsetX/Y/_UnderlaySoftness）。两者都挂在字体材质上，故样式
        // 变化会新建缓存材质，而不是改写共享的字体资源材质——改写会让样式泄漏到游戏内所有
        // TMP 文本。
        public bool EnableKeyTextOutline = false;
        public Color KeyTextOutlineColor = new Color(0f, 0f, 0f, 1f);
        public float KeyTextOutlineThickness = 0.2f;
        public bool EnableCountTextOutline = false;
        public Color CountTextOutlineColor = new Color(0f, 0f, 0f, 1f);
        public float CountTextOutlineThickness = 0.2f;
        // Shadow defaults reproduce the pre-1.7.2 hard-coded underlay exactly (black at 0.5 alpha,
        // offset 1,-1, no softness), so existing profiles keep the text look they already had.
        // / 阴影默认值精确复刻 1.7.2 之前写死的 underlay（黑 0.5、偏移 1,-1、无柔化），现有配置
        // 的文字观感保持不变。
        public bool EnableKeyTextShadow = true;
        public Color KeyTextShadowColor = new Color(0f, 0f, 0f, 0.5f);
        public float KeyTextShadowOffsetX = 1f;
        public float KeyTextShadowOffsetY = -1f;
        public float KeyTextShadowSoftness = 0f;
        public bool EnableCountTextShadow = true;
        public Color CountTextShadowColor = new Color(0f, 0f, 0f, 0.5f);
        public float CountTextShadowOffsetX = 1f;
        public float CountTextShadowOffsetY = -1f;
        public float CountTextShadowSoftness = 0f;

        public Color GhostRainColor = KeyViewer.GhostRainColorDefault;
        public Color GhostRainColor2 = KeyViewer.GhostRainColor2Default;
        public Color GhostRainColor3 = KeyViewer.GhostRainColor3Default;

        public bool EnableRainShadowRow1;
        public bool EnableRainShadowRow2;
        public bool EnableRainShadowRow3;
        public Color RainShadowColorRow1 = KeyViewer.RainShadowColorDefault;
        public Color RainShadowColorRow2 = KeyViewer.RainShadowColorDefault;
        public Color RainShadowColorRow3 = KeyViewer.RainShadowColorDefault;
        public float RainShadowOffsetXRow1 = 3f;
        public float RainShadowOffsetYRow1 = -3f;
        public float RainShadowOffsetXRow2 = 3f;
        public float RainShadowOffsetYRow2 = -3f;
        public float RainShadowOffsetXRow3 = 3f;
        public float RainShadowOffsetYRow3 = -3f;

        public bool EnableRainOutlineRow1;
        public bool EnableRainOutlineRow2;
        public bool EnableRainOutlineRow3;
        public Color RainOutlineColorRow1 = KeyViewer.RainOutlineColorDefault;
        public Color RainOutlineColorRow2 = KeyViewer.RainOutlineColorDefault;
        public Color RainOutlineColorRow3 = KeyViewer.RainOutlineColorDefault;
        public float RainOutlineWidthRow1 = 2f;
        public float RainOutlineWidthRow2 = 2f;
        public float RainOutlineWidthRow3 = 2f;

        public bool EnableGhostRainShadowRow1;
        public bool EnableGhostRainShadowRow2;
        public bool EnableGhostRainShadowRow3;
        public Color GhostRainShadowColorRow1 = KeyViewer.RainShadowColorDefault;
        public Color GhostRainShadowColorRow2 = KeyViewer.RainShadowColorDefault;
        public Color GhostRainShadowColorRow3 = KeyViewer.RainShadowColorDefault;
        public float GhostRainShadowOffsetXRow1 = 3f;
        public float GhostRainShadowOffsetYRow1 = -3f;
        public float GhostRainShadowOffsetXRow2 = 3f;
        public float GhostRainShadowOffsetYRow2 = -3f;
        public float GhostRainShadowOffsetXRow3 = 3f;
        public float GhostRainShadowOffsetYRow3 = -3f;

        public bool EnableGhostRainOutlineRow1;
        public bool EnableGhostRainOutlineRow2;
        public bool EnableGhostRainOutlineRow3;
        public Color GhostRainOutlineColorRow1 = KeyViewer.RainOutlineColorDefault;
        public Color GhostRainOutlineColorRow2 = KeyViewer.RainOutlineColorDefault;
        public Color GhostRainOutlineColorRow3 = KeyViewer.RainOutlineColorDefault;
        public float GhostRainOutlineWidthRow1 = 2f;
        public float GhostRainOutlineWidthRow2 = 2f;
        public float GhostRainOutlineWidthRow3 = 2f;

        public bool EnablePerKeyColors = false;

        // ===== Full 108-key keyboard unified color control / 全键盘统一配色控制 =====
        // Only background / outline / text (+ pressed variants); rain / ghost / KPS colors untouched / 仅背景/描边/文字，雨滴/鬼键/KPS 色不动
        public bool EnableFullKeyboardUnifiedColor = true;
        public Color FullKeyboardBackground = KeyViewer.Background;
        public Color FullKeyboardBackgroundClicked = KeyViewer.BackgroundClicked;
        public Color FullKeyboardOutline = KeyViewer.Outline;
        public Color FullKeyboardOutlineClicked = KeyViewer.OutlineClicked;
        public Color FullKeyboardText = KeyViewer.Text;
        public Color FullKeyboardTextClicked = KeyViewer.TextClicked;
        // Optional KPS / Total boxes in full-keyboard mode / 全键盘模式下可选的 KPS/Total 框
        public bool FullKeyboardShowKpsTotal = false;
        // Custom KPS / Total position (normalized 0-1, applied in full-keyboard mode). Y uses the
        // mod-wide convention (0 = top edge, 1 = bottom edge); the 0.88 default renders near the
        // bottom — the same on-screen spot the historical 0.12 default occupied under the old
        // inverted convention. / KPS/Total 自定义位置（归一化 0-1，仅全键盘生效）。Y 采用全
        // Mod 约定（0=贴顶，1=贴底）；0.88 默认值渲染在近底部——与旧反向约定下 0.12 默认值
        // 的屏幕位置相同。
        public Vector2 FullKpsPosition = new Vector2(0.62f, 0.88f);
        public Vector2 FullTotalPosition = new Vector2(0.71f, 0.88f);
        // KPS / Total box size in full-keyboard mode (width & height in px) / 全键盘下 KPS/Total 框的尺寸（宽高，像素）
        public float FullKeyboardKpsTotalSize = 150f;
        // Center the KPS / Total text+value (stacked, centered) instead of left-label / right-number / 居中显示 KPS/Total（上下堆叠居中）而非左文本右数值（仅 slim 布局生效，含全键盘）
        public bool KpsTotalCentered = false;
        // Opt-in: old profiles keep their merged single-line text and original positions.
        public bool IndependentStatTextPositions;
        public Vector2 KpsLabelOffset;
        public Vector2 KpsValueOffset;
        public Vector2 TotalLabelOffset;
        public Vector2 TotalValueOffset;
        // Stack KPS/Total label and value vertically when centered is enabled / 居中模式下将标签和数值上下堆叠
        public bool KpsTotalStackedWhenCentered = false;
        public Color[] PerKeyBackground;
        public Color[] PerKeyBackgroundClicked;
        public Color[] PerKeyOutline;
        public Color[] PerKeyOutlineClicked;
        public Color[] PerKeyText;
        public Color[] PerKeyTextClicked;
        public Color[] PerKeyRainColor;
        public Color[] PerKeyGhostRainColor;
        /// <summary>Optional custom outline sprite path ("" = built-in outline). /
        /// 可选自定义描边贴图路径（"" = 内置描边）。</summary>
        public string OutlineImagePath = "";

        /// <summary>Global rain pre-blur level: 0 = off (legacy hard rectangles), 1/2/3 ≈ a blur radius
        /// of 2/4/8 px baked on the CPU. A new field, so 0 keeps every existing profile unchanged.
        /// / 全局雨滴预模糊档位：0 = 关（旧矩形轨迹），1/2/3 约对应 2/4/8 像素半径，模糊在 CPU 侧烘进贴图。
        /// 新字段缺省为 0，旧配置行为不变。</summary>
        public byte RainBlurLevel;
        /// <summary>Global foreground blur (self-convolution on the glyph quads). Off by default:
        /// each distinct radius owns one material instance, i.e. one extra draw call per bucket.
        /// / 全局前景模糊（字形自身卷积）。默认关闭：每个不同半径对应一个材质实例，即每档一次额外 draw call。</summary>
        public bool EnableForegroundBlur;
        // The 2f initializer serves brand-new configs and the PopulateObject-onto-a-fresh-instance
        // load path (KeyViewer.cs), where the constructor runs and a missing key keeps 2f. The
        // DeserializeObject import paths (Packages / Editor / DmNote) build the object UNINITIALIZED
        // under Fields-mode serialization, so a missing key reads 0 — harmless while blur is off;
        // P2's GUI backfills 2f the first time the user enables blur (slider floor 0.25). NO
        // load-time heuristic backfill: it would rewrite legal values and violate the
        // version-stamp-first / no-silent-rewrite principle.
        // 2f 初始化器服务全新配置与「PopulateObject 到全新实例」的加载路径（KeyViewer.cs）：构造器
        // 已运行，缺失键保持 2f。DeserializeObject 导入路径（Packages / Editor / DmNote）在 Fields
        // 模式序列化下构造**未初始化**对象，缺失键读 0——模糊关闭时无害；P2 的 GUI 在用户首次开启
        // 模糊时补 2f（滑条下限 0.25）。**不做**加载期启发式回填：那会改写合法值，违反「版本戳优先 /
        // 禁止静默改写」原则。
        public float ForegroundBlurRadius = 2f;
        /// <summary>Foreground blur vibrancy: 0 = pure blur, 1 = saturation boost (Quartz-like).
        /// / 前景模糊鲜艳度：0 = 纯模糊，1 = 饱和度增强。</summary>
        public float ForegroundBlurVibrancy;
        /// <summary>Optional global rain sprite list: local images with count and corner radius. /
        /// 全局雨滴贴图列表：本地图片，带出现次数与圆角。</summary>
        public bool UseRainSpriteList;
        public List<RainSpriteConfig> RainSprites = new List<RainSpriteConfig>();

        // ===== Per-key text size / 每键字号 =====
        // PerKeyFontSize: 0 = use global KeyFontSize, >0 = override for this key.
        // / PerKeyFontSize: 0 = 使用全局 KeyFontSize, >0 = 该键独立字号。
        public bool EnablePerKeyTextSize = false;
        public float[] PerKeyFontSize;         // size MaxKeySlots+2, 0 = global default

        // ===== FreeMake custom layout / FreeMake 自定义布局 =====
        // Persisted as REAL nested arrays through Newtonsoft's Fields-mode resolver (the game's
        // JsonUtility drops class arrays/lists — the escaped-string carrier was a workaround for
        // that). The code-facing API is the CustomNodes/LayerGroups list properties; call
        // SyncListsToArrays() before serializing a ProfileData and SyncArraysFromLists() after
        // populating one. / 通过 Newtonsoft 字段模式解析器持久化为真正的嵌套数组（游戏自带的
        // JsonUtility 会丢弃类数组/类列表——转义字符串载体只是权宜）。代码侧 API 是
        // CustomNodes/LayerGroups 列表属性；序列化 ProfileData 前调用 SyncListsToArrays()，
        // 填充后调用 SyncArraysFromLists()。
        [JsonProperty("CustomNodes")] public FmNode[] CustomNodesData = new FmNode[0];
        [JsonProperty("LayerGroups")] public FmLayerGroup[] LayerGroupsData = new FmLayerGroup[0];
        public int CustomNodeNextId = 1;
        public int LayerGroupNextId = 1;
        internal string AllocateLayerGroupId()
        {
            string id;
            do { id = "g" + (LayerGroupNextId++).ToString(CultureInfo.InvariantCulture); }
            while (LayerGroups.Exists(g => g.Id == id));
            return id;
        }

        [System.NonSerialized] private List<FmNode> _customNodes;
        [System.NonSerialized] private List<FmLayerGroup> _layerGroups;

        /// <summary>Typed node list (built from the persisted array on first access). /
        /// 类型化节点列表（首次访问时从持久化数组构建）。</summary>
        [JsonIgnore] public List<FmNode> CustomNodes
        {
            get
            {
                if (_customNodes == null)
                    _customNodes = MaterializeNodes(CustomNodesData);
                return _customNodes;
            }
            set
            {
                if (value != null) value.RemoveAll(n => n == null);
                _customNodes = value ?? new List<FmNode>();
                CustomNodesData = _customNodes.ToArray();
            }
        }

        /// <summary>Copy a persisted node array into the working list, DROPPING null entries.
        /// Mirrors <see cref="MaterializeGroups"/> for the same reason — see that method for why
        /// the filter belongs at this boundary rather than in each consumer.
        ///
        /// Unlike LayerGroups, CustomNodes is not currently *broken* by a null entry: EnsureCustomNodes
        /// removes them at the top of its body, and every per-frame editor loop runs over
        /// editorSelection, which is null-filtered on insert. That is exactly why the asymmetry is
        /// worth closing — it is not obvious, it is not asserted anywhere, and the next consumer that
        /// iterates the working list directly (rather than the selection) would inherit a crash whose
        /// only defence is a cleanup function running somewhere else entirely.
        ///
        /// 与 `MaterializeGroups` 对称，理由见该方法。**当前** `CustomNodes` 并未因 null 而坏掉
        /// （`EnsureCustomNodes` 会在函数体开头剔除，编辑器逐帧循环走的 `editorSelection` 在插入时
        /// 就过滤了 null）——但正因如此这个不对称才值得消除：它不明显、无处断言，而下一个**直接**
        /// 遍历工作列表（而非选区）的消费方，会继承一个仅靠「别处某个清理函数恰好跑过」兜底的崩溃。
        /// </summary>
        private static List<FmNode> MaterializeNodes(FmNode[] data)
        {
            var list = new List<FmNode>(data == null ? 0 : data.Length);
            if (data == null) return list;
            for (int i = 0; i < data.Length; i++)
                if (data[i] != null) list.Add(data[i]);
            return list;
        }

        /// <summary>Copy a persisted group array into the working list, DROPPING null entries.
        ///
        /// LayerGroupsData is a Newtonsoft-deserialized FmLayerGroup[], and a JSON array may legally
        /// contain nulls ("LayerGroups": [null, {...}]) — Newtonsoft maps the token to a null
        /// reference, so the list ends up holding one. Three copies of "array becomes list" existed
        /// and none filtered, while the group-lookup predicate itself was already inconsistent about
        /// nulls: EditorGroupExists and the FirstOrDefault at KeyViewerEditor:3733 null-check the
        /// element, while the editor's group manager (KeyViewerEditor:2085) dereferences g.Id
        /// outright.
        ///
        /// EnsureCustomNodes does sweep nulls out — but only in its own body, and only once it runs.
        /// The exposed path is the property SETTER: RestoreEditorSnapshot assigns
        /// `Settings.Data.LayerGroups = doc.Groups` after an undo, and a snapshot taken from a
        /// profile that predates this filter re-injects the nulls without EnsureCustomNodes ever
        /// being consulted. The editor's group manager then dereferences them inside OnGUI, and an
        /// exception escaping an IMGUI callback disables that whole window for the rest of the
        /// session — the user cannot reopen the FreeMake editor without restarting the game.
        ///
        /// Filtering at the boundary where a persisted array or an assigned list becomes the working
        /// list fixes the whole class in one place, instead of patching call sites that drift apart.
        ///
        /// 把持久化数组复制成工作列表，并**丢弃 null 元素**。
        ///
        /// `LayerGroupsData` 是 Newtonsoft 反序列化出的 `FmLayerGroup[]`，而 JSON 数组可以合法地含
        /// null（`"LayerGroups": [null, {...}]`）——Newtonsoft 把该 token 映射成 null 引用，列表里就
        /// 会真的有一个。「数组变成列表」此前有三份拷贝且**都不过滤**，而组查找判据本身对 null 已经
        /// 不一致：`EditorGroupExists` 与 `KeyViewerEditor:3733` 的 `FirstOrDefault` 判了空元素，
        /// 编辑器的组管理器（`KeyViewerEditor:2085`）则直接解引用 `g.Id`。
        ///
        /// `EnsureCustomNodes` 确实会剔除 null——但只在它自己的函数体里、且只在它跑过一次之后。
        /// 真正暴露的路径是**属性的 setter**：`RestoreEditorSnapshot` 在撤销后执行
        /// `Settings.Data.LayerGroups = doc.Groups`，而一份取自本次过滤之前的老配置的快照会把
        /// null 重新注入，**全程不经过 EnsureCustomNodes**。随后编辑器的组管理器在 `OnGUI` 里
        /// 解引用它们——而**逃出 IMGUI 回调的异常会禁用整个窗口直到游戏重启**，用户连 FreeMake
        /// 编辑器都打不开。
        ///
        /// 在「持久化数组或被赋值的列表变成工作列表」这个**边界**上过滤一次，就地修掉整类问题，
        /// 而不是去改那些日后必然再次分叉的调用点。
        /// </summary>
        private static List<FmLayerGroup> MaterializeGroups(FmLayerGroup[] data)
        {
            var list = new List<FmLayerGroup>(data == null ? 0 : data.Length);
            if (data == null) return list;
            for (int i = 0; i < data.Length; i++)
                if (data[i] != null) list.Add(data[i]);
            return list;
        }

        /// <summary>Typed layer-group list / 类型化图层组列表。</summary>
        [JsonIgnore] public List<FmLayerGroup> LayerGroups
        {
            get
            {
                if (_layerGroups == null)
                    _layerGroups = MaterializeGroups(LayerGroupsData);
                return _layerGroups;
            }
            set
            {
                // Drop nulls in place rather than copying, so the caller's list stays aliased exactly
                // as before — restoring an undo snapshot relies on that. The only behaviour change is
                // that a null entry no longer survives.
                // 就地丢弃 null 而不是复制，以保持调用方列表照旧保持别名关系——恢复撤销快照依赖这一点。
                // 唯一的行为变化是 null 条目不再存活。
                if (value != null) value.RemoveAll(g => g == null);
                _layerGroups = value ?? new List<FmLayerGroup>();
                LayerGroupsData = _layerGroups.ToArray();
            }
        }

        /// <summary>Flush the working lists into the persisted array fields. MUST run before
        /// every profile serialization. / 把工作列表刷入持久化数组字段。每次 Profile 序列化前
        /// 必须调用。</summary>
        public void SyncListsToArrays()
        {
            CustomNodesData = (CustomNodes ?? new List<FmNode>()).ToArray();
            LayerGroupsData = (LayerGroups ?? new List<FmLayerGroup>()).ToArray();
        }

        /// <summary>Rebuild the working lists from the persisted array fields (after load). /
        /// 从持久化数组字段重建工作列表（加载后调用）。</summary>
        public void SyncArraysFromLists() => SyncArraysFromLists(Loader.Warning);

        internal void SyncArraysFromLists(Action<string> warn)
        {
            if (KeyViewerStyle == KeyviewerStyle.Custom && !FixedLayoutTotalBeforeCustom.HasValue)
            {
                // Older FreeMake files stored their node total in TotalCount. Only the fixed
                // per-key counts are recoverable; never transfer the FreeMake total to 108K.
                long total = 0;
                if (Count != null)
                    for (int i = 0; i < Math.Min(Count.Length, KeyViewer.MaxKeySlots); i++)
                        total += Math.Max(0, Count[i]);
                FixedLayoutTotalBeforeCustom = (int)Math.Min(int.MaxValue, total);
            }
            ImportLegacyCarriers(warn);
            _customNodes = MaterializeNodes(CustomNodesData);
            _layerGroups = MaterializeGroups(LayerGroupsData);
            // A named empty group was already a valid saved editor state before KeepWhenEmpty
            // existed. Don't discard it just because the user hadn't assigned a node yet.
            if (_layerGroups.Count > 0)
            {
                var used = new HashSet<string>(StringComparer.Ordinal);
                foreach (FmNode node in _customNodes)
                    if (!string.IsNullOrEmpty(node.GroupId)) used.Add(node.GroupId);
                foreach (FmLayerGroup group in _layerGroups)
                    if (!string.IsNullOrEmpty(group.Id) && !used.Contains(group.Id)) group.KeepWhenEmpty = true;
            }
            // Gate the legacy repair on the profile's OWN version stamp rather than on a value
            // heuristic. The heuristic could only ever be a guess — a user who genuinely wants
            // "no label, no glow" produces opacity 0 + scale 0.5 + GlowSize 0, which is exactly the
            // shape the broken build wrote, and every load then silently reset ~30 of their fields
            // and persisted the result. DataVersion removes the guess: it says whether the file on
            // disk was written before the field existed, and SaveCurrentProfile stamps it forward,
            // so the repair runs at most once per profile and never on a current one.
            // 用 Profile 自身的版本戳做闸门，而不是值启发式。启发式永远只能是猜测——真的想要
            // 「不要标签不要光晕」的用户做出的正是「不透明度 0 + 缩放 0.5 + GlowSize 0」，与错误构建
            // 写下的形状完全一致，于是每次加载都会静默重置他们约 30 个字段并落盘。DataVersion
            // 去掉了猜测：它说明磁盘上的文件是否写于该字段存在之前，而 SaveCurrentProfile 会把它
            // 向前盖章，故该修复每个 Profile 最多跑一次，且绝不在当前版本的 Profile 上跑。
            if (NodeDefaultsVersion < NodeTextDefaultsVersion) ApplyLegacyFmNodeDefaults(_customNodes);
            // Blur fields are new in 1.7.3 and are clamped for every node on every load, exactly like
            // the glow / gradient arrays: a config authored by 1.7.3-alpha.2's own editor cannot
            // contain NaN (the GUI parses "NaN" as 0), but a hand-edited or shared .jkv file can, and
            // a NaN radius would reach the shader as a NaN uniform and blank the label.
            // Missing keys need NO backfill: the four blur fields on FmNode deliberately have no
            // initializers, so field-mode deserialization reads them as 0/false — which is exactly
            // the "follow global / blur off" semantics. Every construction path (initialized ctor,
            // uninitialized Fields-mode object, PopulateObject onto either) therefore already yields
            // the correct default, and any backfill here would be a value heuristic that risks
            // rewriting legal user values (the SyncArraysFromLists principle above).
            // 缺失键**无需**回填：FmNode 的四个模糊字段刻意不带初始化器，字段模式反序列化读到的
            // 0/false 本身就是「跟随全局 / 模糊关闭」的正确语义。任何构造路径（已初始化构造器、
            // 未初始化的 Fields 模式对象、以及作用其上的 PopulateObject）都天然得到正确默认，此处
            // 再做回填就成了可能改写合法用户值的值启发式——违反上方 SyncArraysFromLists 的原则。
            for (int i = 0; i < _customNodes.Count; i++)
                SanitizeBlurFields(_customNodes[i]);
            // The global blur fields get the same defense: they can carry NaN from the same
            // hand-edited files, and each reaches a shader uniform (or the pre-blur cache lookup for
            // RainBlurLevel) on every rebuild. Clamp only the extremes — never rewrite a legal value,
            // including the legal 0 radius a freshly imported profile can read under Fields-mode
            // deserialization while blur is still off.
            // 全局模糊字段获得同等防御：同样可能被手工编辑的文件写入 NaN，且每个字段都会在重建时
            // 成为 shader uniform（RainBlurLevel 则进入预模糊缓存查表）。只钳极端值——绝不改写合法值，
            // 包括全新导入的配置在 Fields 模式反序列化下、模糊尚关闭时读到的合法 0 半径。
            SanitizeGlobalBlurFields();
        }

        /// <summary>Stamp for the FmNode legacy-defaults repair, on its own axis. 0 in every
        /// profile written before this field existed; <see cref="NodeTextDefaultsVersion"/> is
        /// stamped onto it by SaveCurrentProfile.
        ///
        /// This deliberately does NOT reuse <see cref="DataVersion"/>. DataVersion tracks the META
        /// schema version and only ever takes the values 0, 2, 3, 4, 5, 6 — the value 1 is never
        /// written. Gating on `DataVersion < NodeTextDefaultsVersion` therefore worked only by
        /// coincidence of history (the repaired fields all predate the field), and the documented
        /// escalation — bump NodeTextDefaultsVersion when you add a defaulted FmNode field — would
        /// have silently disabled the repair for every profile, including the broken ones it
        /// exists to fix.
        /// FmNode 旧默认值修复的**独立**版本戳。该字段出现之前写出的每个 Profile 都是 0；
        /// <see cref="NodeTextDefaultsVersion"/> 由 SaveCurrentProfile 盖上去。
        ///
        /// 刻意**不**复用 <see cref="DataVersion"/>：后者跟踪的是 **meta** 架构版本，且只会取
        /// 0/2/3/4/5/6——值 1 从未被写过。故用 `DataVersion < NodeTextDefaultsVersion` 当闸门
        /// 此前只是**历史的巧合**在生效（被修字段都早于该字段出现），而注释承诺的升级路径
        /// （新增带默认值的 FmNode 字段时递增 NodeTextDefaultsVersion）一旦被照做，就会对
        /// **所有** Profile 静默关掉修复——包括它本该修的那些坏配置。
        /// </summary>
        public int NodeDefaultsVersion;

        /// <summary>Set when a foot-slot migration was DECLINED because this build does not
        /// recognise the profile's FootKeyviewerStyle, so the v3-era foot counters are still parked
        /// on the OLD slots (20..) and must be shifted by a build that knows the style.
        ///
        /// This is a persisted marker, not a transient flag, because <c>DataVersion</c> alone cannot
        /// carry the state: MigrateFootSlots leaves DataVersion below 4 on purpose, and
        /// SaveCurrentProfile then unconditionally raises it to the meta version on the very next
        /// save. That forward stamp is CORRECT for every other profile and cannot simply be
        /// removed, but it consumes the escape hatch, so the v3 foot counters would read back as a
        /// permanent 0 — the round-38 bug, re-armed and now genuinely permanent. The stamp is
        /// therefore skipped while this flag is set, and cleared once the style is recognised (or
        /// explicitly resolved by the user in the GUI).
        ///
        /// 标记「本次脚键平移被**推迟**」：本构建不认识该 Profile 的 FootKeyviewerStyle，于是 v3
        /// 时代的脚键计数仍停在旧槽位（20..），必须由认识该样式的构建来平移。
        ///
        /// 这是**持久化**标记而非临时标志，因为 <c>DataVersion</c> 单独承载不了这个状态：
        /// MigrateFootSlots 是故意把 DataVersion 留在 4 以下，而 SaveCurrentProfile 随即在**下一次**
        /// 保存时无条件把它抬到 meta 版本。前向盖章对其余所有 Profile 都是**正确**的，不能简单
        /// 去掉，但它会吞掉这个逃生口——v3 的脚键计数就会读回永久的 0，即第 38 轮那个 bug 被
        /// 重新武装且这次真的永久。故此标志置位期间跳过该盖章；样式被认识（或用户在界面里显式
        /// 选定）后清除。/ 该字段参与序列化。</summary>
        public bool FootSlotsMigrationDeferred;

        /// <summary>Bump when a new defaulted FmNode field is added, so the one-shot legacy repair
        /// below re-runs for profiles written before the field existed. Gate:
        /// `NodeDefaultsVersion < NodeTextDefaultsVersion` in SyncArraysFromLists. The Harness
        /// asserts that EVERY FmNode field carrying a non-zero field initializer is listed in the
        /// repair, so a new field added without a repair entry fails a test instead of silently
        /// reading as 0.
        /// 新增带默认值的 FmNode 字段时递增，让下面的旧字段修复对更早写出的 Profile 仍然有效。
        /// 闸门：`SyncArraysFromLists` 里的 `NodeDefaultsVersion < NodeTextDefaultsVersion`。
        /// Harness 会断言**每一个**带非零字段初始化器的 FmNode 字段都在修复清单里，故新增字段
        /// 而漏加修复条目会让测试失败，而不是静默读成 0。</summary>
        public const int NodeTextDefaultsVersion = 1;

        /// <summary>The scale floor the runtime clamps to. A value sitting exactly here, on a node
        /// whose opacity is 0, is the fingerprint of the broken clamp (0 -> 0.5). / 运行时钳制的缩放下限。
        /// 位于该值、且不透明度为 0 的节点，即旧钳制（0 -> 0.5）的指纹。
        /// </summary>
        public const float NodeScaleFloor = 0.5f;

        /// <summary>Repair a node that still carries the legacy deserialization poison, for profiles
        /// the version gate can no longer reach.
        ///
        /// Why this exists at all: the one-shot gate is
        /// `NodeDefaultsVersion &lt; NodeTextDefaultsVersion`, and a profile that was ever stamped
        /// while still carrying the poison is skipped forever after. A real, current,
        /// DataVersion-6 export sat at NodeDefaultsVersion 1 with NodeTextDefaultsVersion 1 — 1 &lt; 1
        /// is false — so all 85 of its nodes kept TextOpacity 0 (every label invisible) and all four
        /// scale fields at exactly 0.5, i.e. every label drawn at half size. The gate was doing its
        /// job; it simply could not help a document that had already been marked as repaired.
        ///
        /// Why this is not the heuristic that was removed before: it does not guess from a bundle of
        /// weak signals. It keys on ONE value that cannot be a deliberate choice — a label opacity of
        /// 0, where the field's own default is 1 and hiding a label is HideLabel's job. Having
        /// established that this node is poisoned, attributing a scale sitting exactly on the clamp
        /// floor to the same broken clamp is evidence, not a guess. A node with a normal opacity and
        /// a deliberate half-size scale is left completely alone.
        ///
        /// Why it cannot thrash: the repair writes the opacities to 1, so the marker is gone from
        /// memory and the next rebuild cannot re-trigger it. If the file is never re-saved it simply
        /// repeats next session with the same result. Steady state therefore does NOT narrow the
        /// GUI: a healthy node may still be authored at 0.5.
        ///
        /// 修复仍带着旧反序列化毒值、且版本闸门**再也够不着**的节点。
        ///
        /// 为何需要它：一次性闸门是 `NodeDefaultsVersion &lt; NodeTextDefaultsVersion`，而一份**在仍
        /// 带着毒值时就被盖过章**的配置此后永远被跳过。一份真实的、当前版本的（DataVersion=6）
        /// 导出正是如此：NodeDefaultsVersion 为 1、NodeTextDefaultsVersion 也是 1——`1 &lt; 1` 为假
        /// ——于是它全部 85 个节点保持 TextOpacity 0（每个标签都不可见），且四个缩放字段**全部**恰好
        /// 等于 0.5，即每个标签都按一半大小绘制。闸门在**正确**地工作；它只是救不了一份早已被标记为
        /// 「已修复」的文档。
        ///
        /// 为何这不是当初被删掉的那套启发式：它**不**从一束弱信号去猜。它只认**一个**不可能是刻意
        /// 选择的值——标签不透明度为 0，而该字段自身的默认值是 1，隐藏标签是 `HideLabel` 的职责。
        /// 既已断定该节点被污染，那么把「恰好落在钳制下限上」的缩放归因于**同一次**坏钳制，是证据
        /// 而不是猜测。不透明度正常的节点、以及刻意设成一半大小的节点，完全不受影响。
        ///
        /// 为何不会反复触发：修复把不透明度写成 1，标记随即从内存中消失，下次重建无法再次触发。
        /// 若文件一直没被重新保存，则下次启动重复一次、结果相同。故稳态**不会**收窄 GUI：健康节点
        /// 仍可被设成 0.5。
        /// </summary>
        internal static bool RepairLegacyScaledTextPoison(FmNode node)
        {
            if (node == null) return false;
            // The clamp this repair exists to undo produced BOTH opacities at 0 together, so the
            // fingerprint is `&&`. It was `||`, which also matches a node where the user
            // deliberately hid ONE of the two texts — "show the label but not the count" is a
            // perfectly ordinary node, and the repair then lifted the other opacity back to 1 on
            // every load and persisted it.
            // 这个修复要抵消的钳制把**两个**不透明度**同时**压成 0，故特征是 `&&`。此前写成 `||`，
            // 于是也匹配「用户只把其中一个文字藏起来」的节点——「要标签不要计数」是完全正常的节点
            // 配方，而修复会在每次加载时把另一个不透明度拉回 1 并落盘。
            if (!(node.TextOpacity <= 0f && node.CountTextOpacity <= 0f)) return false;
            node.TextOpacity = 1f;
            node.CountTextOpacity = 1f;
            // The scales are DELIBERATELY left alone. An earlier version of this repair also lifted
            // them from the 0.5 floor, on the theory that 0.5 was the clamp's fingerprint. That was a
            // guess and it was wrong: LabelScale is a real, user-facing control, the layout may well
            // have been authored at 0.5, and LabelScale feeds RectTransform.localScale — which
            // interacts with the TMP auto-sizing that decides every key label's size
            // (enableAutoSizing is on unconditionally and nothing ever sets fontSize, so the label
            // is sized purely by the largest size that fits the rect). Halving the rect halves the
            // result, and raising the font size does not recover it. So "fixing" the scale doubled
            // the user's text instead of restoring it, and the honest answer to "my labels are too
            // small" is that the value is 0.5 — a value only they can decide to change.
            // 缩放字段**刻意不动**。本修复的早期版本还把它们从 0.5 下限提上来，理由是 0.5 是钳制的
            // 指纹。那是**猜测**，而且是错的：LabelScale 是真实的、面向用户的控件，布局很可能就是
            // 在 0.5 下做的；而 LabelScale 喂给 RectTransform.localScale——它与决定**每个**按键标签
            // 尺寸的 TMP 自动缩放相互作用（enableAutoSizing 无条件开启，且从来没有设置过 fontSize，
            // 故标签尺寸完全由「能塞进 rect 的最大尺寸」决定）。把 rect 减半，结果就减半，调大字号
            // 也找不回来。所以「修」缩放反而把用户的文字放大了一倍，而不是恢复它。
            return true;
        }

        /// <summary>Newtonsoft's field-only contract bypasses field initializers for an empty/
        /// legacy node object, leaving newly added non-zero defaults (notably TextOpacity and
        /// LabelScale) at 0. A zero label scale is an invalid runtime value and therefore an
        /// unambiguous marker.
        ///
        /// Callers MUST gate this on `DataVersion < NodeTextDefaultsVersion`. It used to carry its
        /// own second heuristic — "both opacities 0, both scales ≤ 0.5, glow 0, empty easing" — to
        /// catch nodes a broken build had already re-saved. That signature is not unique to the
        /// broken path: "no label, no glow" is a perfectly ordinary node recipe, and nodes written
        /// before the easing picker existed have an empty easing string naturally. Those nodes were
        /// silently reset — about 30 fields — on every load and every overlay rebuild, and the
        /// result was persisted. The version gate subsumes it: a re-saved broken profile has
        /// already been stamped forward, so it is never examined again.
        /// Also called from EnsureCustomNodes, which runs outside the versioned load path; there
        /// the same gate is applied by the caller.
        /// 旧节点缺失的新字段会变成 0；LabelScale=0 是不合法值可作标记。
        ///
        /// 调用方**必须**用 `DataVersion < NodeTextDefaultsVersion` 做闸门。它此前自带第二个启发式
        /// ——「双不透明度 0、双缩放 ≤0.5、Glow 0、缓动串为空」——用来抓已被错误构建重存的节点。
        /// 但该形状并非错误路径独有：「不要标签不要光晕」是完全正常的节点配方，而缓动选择器出现
        /// 之前写下的节点其缓动串天然为空。这些节点在每次加载与每次覆盖层重建时被静默重置约 30
        /// 个字段，结果还会被落盘。版本闸门覆盖了它：被错误构建重存过的 Profile 早已被向前盖章，
        /// 故永不再被检查。
        /// 另会被 EnsureCustomNodes 调用（它不在带版本控制的加载路径上），那里由调用方施加同样
        /// 的闸门。</summary>
        internal static void ApplyLegacyFmNodeDefaults(List<FmNode> nodes)
        {
            if (nodes == null) return;
            for (int i = 0; i < nodes.Count; i++)
                ApplyLegacyFmNodeDefaults(nodes[i]);
        }

        /// <summary>Clamp the 1.7.3 blur fields on a node that already opted in. Called for every node
        /// at load / rebuild time; the repair above only fixes the missing-key case.
        /// / 对已显式开启模糊的节点，钳制 1.7.3 的模糊字段。加载 / 重建时对每个节点调用；上面的修复只处理
        /// 键缺失的情况。</summary>
        internal static void SanitizeBlurFields(FmNode node)
        {
            if (node == null) return;
            // NaN passes every comparison, so it would reach the shader as a NaN uniform and make the
            // whole label vanish rather than blur; +Inf would be clamped to the cap anyway.
            // NaN 能通过一切比较，作为 NaN uniform 送进 shader 会让整段文字消失而不是变模糊；+Inf 反正会被
            // 钳到上限。
            if (!float.IsNaN(node.ForegroundBlurRadius) && !float.IsInfinity(node.ForegroundBlurRadius))
            {
                if (node.ForegroundBlurRadius < 0f) node.ForegroundBlurRadius = 0f;
                if (node.ForegroundBlurRadius > MaxForegroundBlurRadius)
                    node.ForegroundBlurRadius = MaxForegroundBlurRadius;
            }
            else
            {
                node.ForegroundBlurRadius = 0f;
            }
            if (!float.IsNaN(node.ForegroundBlurVibrancy) && !float.IsInfinity(node.ForegroundBlurVibrancy))
            {
                if (node.ForegroundBlurVibrancy < 0f) node.ForegroundBlurVibrancy = 0f;
                if (node.ForegroundBlurVibrancy > 1f) node.ForegroundBlurVibrancy = 1f;
            }
            else
            {
                node.ForegroundBlurVibrancy = 0f;
            }
            if (node.RainBlurLevel > MaxRainBlurLevel) node.RainBlurLevel = MaxRainBlurLevel;
        }

        /// <summary>Clamp the global blur fields on the ProfileData itself — the same defense
        /// <see cref="SanitizeBlurFields"/> gives the per-node fields, applied to the profile-level
        /// settings that drive the shader uniforms (and the rain pre-blur cache lookup for
        /// <see cref="RainBlurLevel"/>) on every rebuild. Hand-edited or shared configs can carry
        /// NaN/Inf in any of these. Only extremes are clamped; every legal value passes through
        /// untouched, including the legal 0 radius a freshly imported profile can read under
        /// Fields-mode deserialization while blur is still off (the GUI backfills 2f when the user
        /// first enables blur — no load-time value heuristics).
        /// / 对 ProfileData 自身的全局模糊字段做钳制——与 <see cref="SanitizeBlurFields"/> 给节点
        /// 字段的防御同款，作用于每次重建时驱动 shader uniform（RainBlurLevel 则驱动雨滴预模糊缓存
        /// 查表）的配置级字段。手工编辑或分享的配置可能在其中携带 NaN/Inf。只钳极端值；一切合法值
        /// 原样通过，包括全新导入的配置在 Fields 模式反序列化下、模糊尚关闭时读到的合法 0 半径
        /// （GUI 在用户首次开启模糊时补 2f——不做加载期值启发式）。</summary>
        internal void SanitizeGlobalBlurFields()
        {
            if (!float.IsNaN(ForegroundBlurRadius) && !float.IsInfinity(ForegroundBlurRadius))
            {
                if (ForegroundBlurRadius < 0f) ForegroundBlurRadius = 0f;
                if (ForegroundBlurRadius > MaxForegroundBlurRadius)
                    ForegroundBlurRadius = MaxForegroundBlurRadius;
            }
            else
            {
                ForegroundBlurRadius = 0f;
            }
            if (!float.IsNaN(ForegroundBlurVibrancy) && !float.IsInfinity(ForegroundBlurVibrancy))
            {
                if (ForegroundBlurVibrancy < 0f) ForegroundBlurVibrancy = 0f;
                if (ForegroundBlurVibrancy > 1f) ForegroundBlurVibrancy = 1f;
            }
            else
            {
                ForegroundBlurVibrancy = 0f;
            }
            if (RainBlurLevel > MaxRainBlurLevel) RainBlurLevel = MaxRainBlurLevel;
        }

        /// <summary>Upper bound for a node's foreground blur radius (px). 8 already reads as heavy
        /// defocus at UI scale; beyond it every radius would mint its own material instance for no
        /// visible difference. / 节点前景模糊半径上限（像素）。8 在 UI 尺度下已是重度虚化；再大只会
        /// 为看不出差别的档位多铸材质实例。</summary>
        internal const float MaxForegroundBlurRadius = 8f;
        /// <summary>Upper bound for the rain pre-blur level (1/2/3 ≈ 2/4/8 px). / 雨滴预模糊档位上限
        /// （1/2/3 约对应 2/4/8 像素）。</summary>
        internal const byte MaxRainBlurLevel = 3;

        internal static void ApplyLegacyFmNodeDefaults(FmNode node)
        {
            if (node == null) return;
            // The guard keys on LabelScale/CountScale, which DID NOT EXIST at 1.7.2 — a profile
            // authored then has no such key, both read 0, and every node fails this test. The body
            // must therefore only default fields that were introduced after 1.7.2; anything that
            // already existed then is a USER SETTING that the file carries faithfully and this
            // repair must never overwrite. Resetting those silently rewrote real user choices in
            // every pre-1.7.2 profile, and the result was persisted.
            // 守卫以 LabelScale/CountScale 为判据，而这两项在 1.7.2 **并不存在**——那时写的配置
            // 没有该键，两者都读成 0，于是每个节点都通过不了。修复体因此**只能**为 1.7.2 之后
            // 新增的字段补默认值；当时已存在的字段是**用户设置**，文件里忠实带着，修复绝不可
            // 覆盖。重置它们会静默改写每个 1.7.2 之前配置里的真实用户选择，且结果会被落盘。
            if (node.LabelScale > 0f && node.CountScale > 0f) return;
            // ---- 1.7.3-alpha.1-era fields: always default. Every profile written before this
            // build reads them as absent (0/false/null), and their initializers are what a
            // pre-1.7.3 node must end up with. / ---- 1.7.3-alpha.1 时代字段：总是补默认。此构建
            // 之前写出的所有配置都会把它们读成缺失（0/false/null），而它们的初始化器正是
            // 1.7.3 之前的节点应当得到的值。
            node.TextOpacity = 1f;
            node.CountTextOpacity = 1f;
            node.LabelScale = 1f;
            node.CountScale = 1f;
            node.PressedLabelScale = 1f;
            node.PressedCountScale = 1f;
            node.RainAlignment = 1;
            node.RainDotLength = 12f;
            node.RainGapLength = 8f;
            node.GhostRainDotLength = 12f;
            node.GhostRainGapLength = 8f;
            node.GlowFollowBody = true;
            node.GlowSize = 20f;
            node.GlowOpacity = 0.7f;
            node.GlowFollowBodyPressed = true;
            node.GlowSizePressed = 20f;
            node.GlowOpacityPressed = 0.7f;
            node.RainGlowFollowBody = true;
            node.RainGlowRange = 20f;
            node.RainGlowOpacity = 0.7f;
            node.DmNoteCounterOutsideAlign = "top";
            node.DmNoteCounterOutsideGap = 5f;
            // 1.7.3: blur defaults stay OFF / at the global value. RainBlurLevel 0 means "follow the
            // global setting" — NOT "no blur" — so an old profile keeps exactly the global behaviour
            // it already had, and a 1.7.3 node created by hand inherits the global rain blur.
            node.RainBlurLevel = 0;
            node.UseForegroundBlur = false;
            node.ForegroundBlurRadius = 0f;
            node.ForegroundBlurVibrancy = 0f;
            // ---- 1.7.2-era sentinel (compat audit C2, FIXED). The 22 fields below verifiably
            // existed at 1.7.2 and 1.7.2's field-mode writer serialized EVERY one of them on every
            // node — so their presence with any value is proof the node was written by 1.7.2 or
            // later, and they are USER DATA the repair must never overwrite. The discriminating
            // pair: CounterAnimBezier (initializer non-null, so an ABSENT field reads NULL — fields
            // mode deserializes [Serializable]+Fields types uninitialized, which is exactly the
            // round-33 observation "a new field absent from an old profile silently reads 0" that
            // made TextOpacity=0 hide labels) and CounterAnimDurationMs (initializer 300). A real
            // 1.6.x node therefore reads BOTH as absent (null / 0) and gets the 1.7.2 initializer
            // defaults below — precisely what 1.7.2 itself would have given it.
            // ADJUDICATION: an interim state of this file had downgraded this to an "open defect"
            // on the argument that an absent field keeps its CONSTRUCTOR initializer ("Bezier is
            // non-null on every node ever constructed"). That is not what happens on the only path
            // that reaches this repair with stale stamps: JsonConvert.PopulateObject on a
            // [Serializable]+Fields type constructs nodes uninitialized, so absent fields read
            // 0/null — the same empirically-proven behaviour round 33 fixed and round 48's
            // coverage-test header (:legacy FmNode repair has no compiler help) documents. The
            // Harness coverage test cannot catch the sentinel either way: it zeroes only numeric
            // fields (float[] skipped), leaves the array non-null, and every 1.7.2-era field is
            // in its pre172 exemption set. A false "1.7.2+" verdict would additionally require a
            // node that arrives HERE with a stale stamp while having in-memory initializer values
            // — impossible, because in-memory nodes belong to the current profile, whose stamp is
            // current, and the EnsureCustomNodes caller gates on that stamp.
            // / ---- 1.7.2 时代哨兵（兼容审计 C2，已修复）。下方 22 个字段经 tag 1.7.2 取证确实
            // 已存在，且 1.7.2 的字段模式序列化对每个节点**都会**写出它们——故它们带着任何值
            // 出现即证明该节点写于 1.7.2 或更晚，它们是修复绝不可覆盖的**用户数据**。判别对：
            // CounterAnimBezier（初始化器非 null，故**缺失**的字段读到 null——字段模式对
            // [Serializable]+Fields 类型走未初始化构造，正是第 33 轮实证「旧 Profile 缺失的新增
            // 字段静默读 0」的那条行为，TextOpacity=0 让标签消失即源于此）与
            // CounterAnimDurationMs（初始化器 300）。真实 1.6.x 节点两者都读成缺失（null / 0），
            // 于是拿到下方 1.7.2 初始化器默认值——正是 1.7.2 本身会给它的值。
            // 裁决记录：本文件的某个中间状态曾把这里降级成「未修缺陷」，论据是「缺失字段保留
            // 构造初始化器（Bezier 恒非 null）」。在**唯一**会带着陈旧版本戳到达本修复的路径上，
            // 事实并非如此：对 [Serializable]+Fields 类型做 JsonConvert.PopulateObject 时节点是
            // 未初始化构造的，缺失字段读 0/null——与第 33 轮修复所依据、第 48 轮覆盖测试开头
            // 注释所记载的实证行为一致。覆盖测试在两种哨兵取向下都不会失败：它只清零数值字段
            // （float[] 被跳过、数组保持非 null），且全部 1.7.2 时代字段都在其 pre172 豁免集里。
            // 哨兵若要误报「1.7.2+」，还需要一个「带着陈旧版本戳却持有内存初始化器值」的节点
            // ——不可能：内存节点属于当前配置，其版本戳是当前值，而 EnsureCustomNodes 调用方
            // 正是以该版本戳为闸门。
            bool has172Fields = node.CounterAnimBezier != null || node.CounterAnimDurationMs > 0f;
            if (has172Fields) return;
            node.CounterAnimEnabled = true;
            node.CounterAnimDurationMs = 300f;
            node.CounterAnimBezier = new float[] { 0.25f, 0.46f, 0.45f, 0.94f };
            // Override seeds for the rain tabs: the editor copies these current values when the
            // user first enables a per-node override, so they must start at their defaults too.
            node.RainShadowEnabled = true;
            node.RainShadowOffsetX = 3f;
            node.RainShadowOffsetY = -3f;
            node.RainOutlineWidth = 2f;
            node.GhostRainShadowEnabled = true;
            node.GhostRainShadowOffsetX = 3f;
            node.GhostRainShadowOffsetY = -3f;
            node.GhostRainOutlineWidth = 2f;
            node.TrailFadeEnabled = true;
            node.TrailFadePx = 50f;
            node.ReleaseFadeDuration = 0.5f;
            // The 1.7.2 text outline/shadow block, added together and therefore missed by every
            // earlier version of this list. A 1.6.x node reads all eight as 0/false, so it loses its
            // outline and shadow entirely — cosmetic rather than fatal, but it is exactly the class
            // of silent drift this repair exists to stop, and the Harness coverage test now fails
            // until each one is listed. / 1.7.2 的文字描边/阴影块，成批加入，故此前每一版清单都
            // 漏了它们。1.6.x 节点把这八个全读成 0/false，于是描边与阴影整个消失——是外观问题
            // 而非致命问题，但正是本修复要杜绝的那类静默漂移，且 Harness 覆盖测试会要求逐个列出。
            node.KeyTextOutlineThickness = 0.2f;
            node.KeyTextShadowEnabled = true;
            node.KeyTextShadowOffsetX = 1f;
            node.KeyTextShadowOffsetY = -1f;
            node.CountTextOutlineThickness = 0.2f;
            node.CountTextShadowEnabled = true;
            node.CountTextShadowOffsetX = 1f;
            node.CountTextShadowOffsetY = -1f;
            // Deliberately NOT defaulted: VideoLoop, PressAnimEnabled, PressAnimScale,
            // PressAnimDurationMs, PressAnimEasing, CountInTotal, Opacity, FontStyleFlags and
            // CounterAnimScale all existed at 1.7.2 and are user-settable — for 1.7.2+ nodes the
            // sentinel above returns before this point, and a 1.6.x node has never carried them,
            // so there is nothing to restore either way. 0 is also a legitimate user choice for
            // the membership/opacity fields: forcing it back to 1 made a deliberately hidden node
            // reappear on every load. They are covered instead by the coverage test below, which
            // only requires fields with a NON-1 default.
            // 刻意**不**补默认值：VideoLoop、PressAnim*、CountInTotal、Opacity、FontStyleFlags、
            // CounterAnimScale 在 1.7.2 就已存在且用户可设——1.7.2+ 的节点在上方哨兵处即返回，
            // 而 1.6.x 节点从未带过它们，两个方向都无可恢复之物。对成员/不透明度字段而言 0 同样
            // 可能是用户的合法选择：强行改回 1 会让刻意隐藏的节点每次加载都冒出来。它们由下方
            // 覆盖测试负责，该测试只要求非 1 默认值的字段。
        }

        // Interim-build string carriers (that build persisted the lists as escaped JSON strings
        // before the array refactor). Newtonsoft-only private fields: read when loading an old
        // profile, imported once into the arrays, then nulled so they are never written back.
        // 过渡构建的字符串载体（该构建在数组重构前把列表存成转义 JSON 字符串）。仅 Newtonsoft
        // 可见的私有字段：加载旧配置时读入，一次性导入数组，随后置空、写盘时省略。
        [JsonProperty("CustomNodesJson", NullValueHandling = NullValueHandling.Ignore)]
        private string LegacyCustomNodesJson;
        [JsonProperty("LayerGroupsJson", NullValueHandling = NullValueHandling.Ignore)]
        private string LegacyLayerGroupsJson;

        /// <summary>One-time import of the interim build's escaped-string carriers when the
        /// array fields are empty; clears the strings so they never serialize again. /
        /// 数组字段为空时一次性导入过渡构建的转义字符串载体；随后清空字符串，绝不再序列化。</summary>
        private void ImportLegacyCarriers(Action<string> warn)
        {
            bool customImported = true;
            bool groupsImported = true;
            if (!string.IsNullOrEmpty(LegacyCustomNodesJson)
                && (CustomNodesData == null || CustomNodesData.Length == 0))
            {
                try
                {
                    List<FmNode> parsed = JsonConvert.DeserializeObject<List<FmNode>>(
                        LegacyCustomNodesJson, ProfileSerializer);
                    if (parsed == null) throw new JsonSerializationException("legacy CustomNodesJson is null");
                    CustomNodesData = parsed.ToArray();
                }
                catch (Exception e)
                {
                    customImported = false;
                    warn($"KeyViewer: legacy CustomNodesJson import failed: {e.Message}");
                }
            }
            if (!string.IsNullOrEmpty(LegacyLayerGroupsJson)
                && (LayerGroupsData == null || LayerGroupsData.Length == 0))
            {
                try
                {
                    List<FmLayerGroup> parsed = JsonConvert.DeserializeObject<List<FmLayerGroup>>(
                        LegacyLayerGroupsJson, ProfileSerializer);
                    if (parsed == null) throw new JsonSerializationException("legacy LayerGroupsJson is null");
                    LayerGroupsData = parsed.ToArray();
                }
                catch (Exception e)
                {
                    groupsImported = false;
                    warn($"KeyViewer: legacy LayerGroupsJson import failed: {e.Message}");
                }
            }
            // Keep a malformed carrier in the file so a later load can retry it; clearing it
            // after only a warning would turn a recoverable parse error into silent data loss.
            // 解析失败时保留原载体，后续加载仍可重试；只警告后清空会把可恢复错误变成静默丢失。
            if (customImported) LegacyCustomNodesJson = null;
            if (groupsImported) LegacyLayerGroupsJson = null;
        }

        /// <summary>Shared Newtonsoft settings for ProfileData. Unity struct types (Color /
        /// Vector2/3/4) MUST go through <see cref="UnityStructConverter"/>: walking their
        /// contracts reads computed properties like Color.linear / Vector2.normalized, which are
        /// ECall icalls — calling them from Newtonsoft's compiled expression value providers
        /// crashed Mono natively (silent 0xc0000005 on every save, killing the game at the
        /// first scene-load save). The converter writes/reads plain fields only. Our own data
        /// classes carry [JsonObject(MemberSerialization.Fields)] so no member-mode plumbing is
        /// needed here. / ProfileData 专用 Newtonsoft 设置。Unity 结构体（Color/Vector2/3/4）
        /// 必须走 <see cref="UnityStructConverter"/>：遍历其契约会读取 Color.linear /
        /// Vector2.normalized 这类计算属性——它们是 ECall icall，从 Newtonsoft 编译的表达式
        /// 取值器里调用会让 Mono 原生崩溃（每次保存静默 0xc0000005，游戏死在首次场景加载
        /// 保存上）。转换器只读写纯字段。我们自己的数据类带
        /// [JsonObject(MemberSerialization.Fields)]，此处无需任何成员模式机关。</summary>
        internal static readonly JsonSerializerSettings ProfileSerializer = new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            Converters = { new UnityStructConverter() },
        };

        /// <summary>Serializer settings for the FreeMake editor's undo snapshots. Deliberately NOT
        /// ProfileSerializer: that one is Indented, and the undo stack holds whole documents under
        /// a 16 MB ceiling, so pretty-printing would roughly double its footprint for no benefit.
        /// It DOES share ProfileSerializer's converter and reference-loop handling, because the two
        /// paths serialize the SAME FmNode type and must agree on how it is written.
        ///
        /// Why this matters rather than being tidiness: FmNode currently stores every colour as
        /// float[4] and marks its one Unity reference [NonSerialized], so the default settings
        /// happen to work today. The moment someone "simplifies" one of those float[4]s to a real
        /// Color or Vector2 — a very natural edit, and one this file already documents as a trap
        /// for Vector4 — the profile save would keep working (it has UnityStructConverter) while
        /// the SNAPSHOT would not, and both snapshot call sites sit inside a try/catch. The user's
        /// undo would then silently stop recording anything, with no error anywhere. Sharing the
        /// converter makes the two paths agree by construction instead of by coincidence.
        /// / FreeMake 编辑器撤销快照的序列化设置。刻意**不**用 ProfileSerializer：那个是 Indented，
        /// 而撤销栈在 16 MB 上限下保存整份文档，美化输出会近乎把占用翻倍却毫无收益。但它**共用**
        /// ProfileSerializer 的转换器与循环引用处理——两条路径序列化的是**同一个** FmNode 类型，
        /// 必须对它的写法达成一致。
        ///
        /// 这不是洁癖而是实质问题：FmNode 目前把每个颜色都存成 float[4]、并给唯一的 Unity 引用加了
        /// [NonSerialized]，故默认设置**今天**恰好能用。但只要有人把其中某个 float[4]「简化」成真正
        /// 的 Color 或 Vector2（非常自然的改动，且本文件已就 Vector4 记下过这个坑），配置保存会继续
        /// 正常（它带 UnityStructConverter）而**快照**不会，且快照的两个调用点都在 try/catch 里——
        /// 于是用户的撤销会**静默**地什么都不再记录，且任何地方都没有报错。共用转换器让两条路径
        /// 靠构造一致，而不是靠巧合。
        /// </summary>
        internal static readonly JsonSerializerSettings EditorSnapshotSerializer = new JsonSerializerSettings
        {
            Formatting = Formatting.None,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            Converters = { new UnityStructConverter() },
        };

        /// <summary>Explicit field-only JSON for Unity struct types. /
        /// Unity 结构体类型的显式纯字段 JSON。</summary>
        internal sealed class UnityStructConverter : JsonConverter
        {
            public override bool CanConvert(Type objectType)
            {
                return objectType == typeof(Color) || objectType == typeof(Vector2)
                    || objectType == typeof(Vector3) || objectType == typeof(Vector4);
            }

            public override void WriteJson(JsonWriter writer, object value, JsonSerializer serializer)
            {
                writer.WriteStartObject();
                switch (value)
                {
                    case Color c:
                        writer.WritePropertyName("r"); writer.WriteValue(c.r);
                        writer.WritePropertyName("g"); writer.WriteValue(c.g);
                        writer.WritePropertyName("b"); writer.WriteValue(c.b);
                        writer.WritePropertyName("a"); writer.WriteValue(c.a);
                        break;
                    case Vector2 v2:
                        writer.WritePropertyName("x"); writer.WriteValue(v2.x);
                        writer.WritePropertyName("y"); writer.WriteValue(v2.y);
                        break;
                    case Vector3 v3:
                        writer.WritePropertyName("x"); writer.WriteValue(v3.x);
                        writer.WritePropertyName("y"); writer.WriteValue(v3.y);
                        writer.WritePropertyName("z"); writer.WriteValue(v3.z);
                        break;
                    case Vector4 v4:
                        writer.WritePropertyName("x"); writer.WriteValue(v4.x);
                        writer.WritePropertyName("y"); writer.WriteValue(v4.y);
                        writer.WritePropertyName("z"); writer.WriteValue(v4.z);
                        writer.WritePropertyName("w"); writer.WriteValue(v4.w);
                        break;
                }
                writer.WriteEndObject();
            }

            public override object ReadJson(JsonReader reader, Type objectType, object existingValue, JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null) return existingValue;
                float r = 0f, g = 0f, b = 0f, a = 0f, x = 0f, y = 0f, z = 0f, w = 0f;
                if (reader.TokenType == JsonToken.StartObject)
                {
                    reader.Read();
                    while (reader.TokenType == JsonToken.PropertyName)
                    {
                        string name = (string)reader.Value;
                        reader.Read();
                        // A single malformed component used to throw FormatException out of the
                        // converter, which aborted the WHOLE profile load: the file was then backed
                        // up as .corrupt and the user silently lost every setting. Skip the bad
                        // component and keep the rest of the struct. / 单个分量格式错误曾让整个配置
                        // 加载失败并被备份为 .corrupt，用户设置全部丢失；现在只跳过坏分量。
                        float f;
                        try { f = Convert.ToSingle(reader.Value, CultureInfo.InvariantCulture); }
                        catch { f = 0f; }
                        switch (name)
                        {
                            case "r": r = f; break;
                            case "g": g = f; break;
                            case "b": b = f; break;
                            case "a": a = f; break;
                            case "x": x = f; break;
                            case "y": y = f; break;
                            case "z": z = f; break;
                            case "w": w = f; break;
                        }
                        reader.Read();
                    }
                }
                if (objectType == typeof(Color)) return new Color(r, g, b, a);
                if (objectType == typeof(Vector2)) return new Vector2(x, y);
                if (objectType == typeof(Vector3)) return new Vector3(x, y, z);
                return new Vector4(x, y, z, w);
            }
        }

        public ProfileData()
        {
            key8Text = key8Text ?? new string[8];
            key10Text = key10Text ?? new string[10];
            key12Text = key12Text ?? new string[12];
            key14Text = key14Text ?? new string[14];
            key16Text = key16Text ?? new string[16];
            key20Text = key20Text ?? new string[20];
            key24Text = key24Text ?? new string[24];
            key108 = key108 ?? KeyViewer.BuildDefaultKey108();
            footkey2Text = footkey2Text ?? new string[2];
            footkey4Text = footkey4Text ?? new string[4];
            footkey6Text = footkey6Text ?? new string[6];
            footkey8Text = footkey8Text ?? new string[8];
            footkey10Text = footkey10Text ?? new string[10];
            footkey12Text = footkey12Text ?? new string[12];
            footkey14Text = footkey14Text ?? new string[14];
            footkey16Text = footkey16Text ?? new string[16];
            GhostKey8 = GhostKey8 ?? new KeyCode[8];
            GhostKey10 = GhostKey10 ?? new KeyCode[10];
            GhostKey12 = GhostKey12 ?? new KeyCode[12];
            GhostKey14 = GhostKey14 ?? new KeyCode[14];
            GhostKey16 = GhostKey16 ?? new KeyCode[16];
            GhostKey20 = GhostKey20 ?? new KeyCode[20];
            GhostKey24 = GhostKey24 ?? new KeyCode[24];
            Count = Count ?? new int[KeyViewer.MaxKeySlots];
            int n = KeyViewer.PerKeySlotCount;
            PerKeyBackground = SafeEnsure(PerKeyBackground, n, KeyViewer.Background);
            PerKeyBackgroundClicked = SafeEnsure(PerKeyBackgroundClicked, n, KeyViewer.BackgroundClicked);
            PerKeyOutline = SafeEnsure(PerKeyOutline, n, KeyViewer.Outline);
            PerKeyOutlineClicked = SafeEnsure(PerKeyOutlineClicked, n, KeyViewer.OutlineClicked);
            PerKeyText = SafeEnsure(PerKeyText, n, KeyViewer.Text);
            PerKeyTextClicked = SafeEnsure(PerKeyTextClicked, n, KeyViewer.TextClicked);
            PerKeyRainColor = SafeEnsureRain(PerKeyRainColor, n);
            PerKeyGhostRainColor = SafeEnsure(PerKeyGhostRainColor, n, KeyViewer.GhostRainColorDefault);
            PerKeyFontSize = SafeEnsureFloat(PerKeyFontSize, n, 0f);
        }

        /// <summary>The default per-key rain colour for slot `i`, shared by the constructor,
        /// EnsureSettingsArrays and InitPerKeyColors so the three cannot drift apart again.
        ///
        /// Rain is laid out in three colour-coded rows and the GLOBAL path already resolves per row
        /// (ApplyGlobalColorsToAll → rainSystem.GetRainColor(Keys[i].color)). The constructor and
        /// EnsureSettingsArrays used to fill every one of the 42 slots with the single row-1 colour
        /// instead, so a fresh profile with per-key colours enabled rendered rows 2 and 3 in row
        /// 1's colour, and — because ApplyPerKeyColorsToAll persists what it read — those wrong
        /// colours were written to disk and survived restarts until the user pressed "reset
        /// per-key colours", at which point the colours snapped to a different set than the ones
        /// they had. Purely cosmetic, but it is exactly the "the initializer disagrees with what
        /// the reset path forces" class, and the user-visible symptom (a setting that silently
        /// does not match the global equivalent) is the recurring complaint here.
        /// 槽位 `i` 的默认每键雨色，由构造函数、`EnsureSettingsArrays` 与 `InitPerKeyColors` 共用，
        /// 使三者无法再次漂移。
        ///
        /// 雨滴按三个颜色编码的排布局，而**全局**路径本就按排解析（ApplyGlobalColorsToAll →
        /// rainSystem.GetRainColor(Keys[i].color)）。构造函数与 `EnsureSettingsArrays` 此前却把 42 个
        /// 槽位**全部**填成第 1 排的颜色，于是新建配置 + 打开每键颜色时第 2、3 排会渲染成第 1 排的
        /// 颜色；而 `ApplyPerKeyColorsToAll` 会把它读到的写回，于是这些错误颜色被落盘、重启后仍在，
        /// 直到用户点「重置每键颜色」——那一刻颜色会跳到与此前不同的一套。纯属观感问题，但这正是
        /// 「初始化器与重置路径强制的结果不一致」那一类，而其用户可见症状（某项设置与全局对应项
        /// 静默对不上）恰是这里反复出现的抱怨。
        /// </summary>
        internal static Color DefaultPerKeyRainColor(int i)
        {
            return DefaultPerKeyRainColor(i, KeyViewer.RainColor, KeyViewer.RainColor2, KeyViewer.RainColor3);
        }

        /// <summary>Same per-row rule, resolved against an explicit set of row colours so a
        /// migration resizing one specific profile fills that profile's OWN globals rather than
        /// whatever the currently-loaded settings happen to hold. The v4→v5 migration explicitly
        /// documented that it filled "the same fill EnsureSettingsArrays applies" — which stopped
        /// being true when that path became per-row, leaving a third copy of the rule behind.
        /// 同一条按排规则，但用显式给出的一组排色解析，使某次迁移在为**特定** Profile 重定长度时
        /// 填的是该 Profile **自己**的全局色，而不是当前已加载配置里碰巧的值。v4→v5 迁移的注释
        /// 明确写着它填的是「EnsureSettingsArrays 所用的同一种填充」——而那条路径改成按排之后
        /// 这句话就不再为真，于是规则的第三份副本被留在了原地。
        /// </summary>
        internal static Color DefaultPerKeyRainColor(int i, Color row1, Color row2, Color row3)
        {
            if (i < 8) return row1;
            if (i < 16) return row2;
            if (i < KeyViewer.FootKeyBase) return row3;
            return row1;
        }

        private static Color[] SafeEnsureRain(Color[] arr, int len)
        {
            if (arr != null && arr.Length == len) return arr;
            Color[] r = new Color[len];
            for (int i = 0; i < len; i++) r[i] = DefaultPerKeyRainColor(i);
            if (arr != null) Array.Copy(arr, r, Math.Min(arr.Length, len));
            return r;
        }

        /// <summary>Same contract as the ctor path, for callers outside this file (EnsureSettingsArrays).
        /// 与构造函数那条路径同契约，供本文件之外（EnsureSettingsArrays）调用。</summary>
        internal static Color[] EnsureRainColorArray(Color[] arr, int len) => SafeEnsureRain(arr, len);

        /// <summary>Per-row variant for migrations, which resizes one specific profile and must use
        /// THAT profile's globals. / 按排版本，供迁移使用——它重定的是特定 Profile 的长度，
        /// 必须用**该 Profile** 自己的全局色。
        /// </summary>
        internal static Color[] EnsureRainColorArray(Color[] arr, int len, Color row1, Color row2, Color row3)
        {
            if (arr != null && arr.Length == len) return arr;
            Color[] r = new Color[len];
            for (int i = 0; i < len; i++) r[i] = DefaultPerKeyRainColor(i, row1, row2, row3);
            if (arr != null) Array.Copy(arr, r, Math.Min(arr.Length, len));
            return r;
        }

        private static Color[] SafeEnsure(Color[] arr, int len, Color fill)
        {
            if (arr != null && arr.Length == len) return arr;
            Color[] r = new Color[len];
            for (int i = 0; i < len; i++)
                r[i] = (arr != null && i < arr.Length) ? arr[i] : fill;
            return r;
        }

        private static float[] SafeEnsureFloat(float[] arr, int len, float fill)
        {
            if (arr != null && arr.Length == len) return arr;
            float[] r = new float[len];
            for (int i = 0; i < len; i++)
                r[i] = (arr != null && i < arr.Length) ? arr[i] : fill;
            return r;
        }

        public void InitPerKeyColors()
        {
            int n = KeyViewer.PerKeySlotCount;

            var oldBg = PerKeyBackground;
            var oldBgClicked = PerKeyBackgroundClicked;
            var oldOutline = PerKeyOutline;
            var oldOutlineClicked = PerKeyOutlineClicked;
            var oldText = PerKeyText;
            var oldTextClicked = PerKeyTextClicked;
            var oldRain = PerKeyRainColor;
            var oldGhostRain = PerKeyGhostRainColor;

            PerKeyBackground = new Color[n];
            PerKeyBackgroundClicked = new Color[n];
            PerKeyOutline = new Color[n];
            PerKeyOutlineClicked = new Color[n];
            PerKeyText = new Color[n];
            PerKeyTextClicked = new Color[n];
            PerKeyRainColor = new Color[n];
            PerKeyGhostRainColor = new Color[n];

            for (int i = 0; i < n; i++)
            {
                PerKeyBackground[i] = oldBg != null && i < oldBg.Length ? oldBg[i] : KeyViewer.Background;
                PerKeyBackgroundClicked[i] = oldBgClicked != null && i < oldBgClicked.Length
                    ? oldBgClicked[i] : KeyViewer.BackgroundClicked;
                PerKeyOutline[i] = oldOutline != null && i < oldOutline.Length ? oldOutline[i] : KeyViewer.Outline;
                PerKeyOutlineClicked[i] = oldOutlineClicked != null && i < oldOutlineClicked.Length
                    ? oldOutlineClicked[i] : KeyViewer.OutlineClicked;
                PerKeyText[i] = oldText != null && i < oldText.Length ? oldText[i] : KeyViewer.Text;
                PerKeyTextClicked[i] = oldTextClicked != null && i < oldTextClicked.Length
                    ? oldTextClicked[i] : KeyViewer.TextClicked;
            }

            for (int i = 0; i < n; i++)
            {
                if (oldRain != null && i < oldRain.Length)
                {
                    PerKeyRainColor[i] = oldRain[i];
                }
                else
                {
                    PerKeyRainColor[i] = DefaultPerKeyRainColor(i);
                }
                PerKeyGhostRainColor[i] = oldGhostRain != null && i < oldGhostRain.Length
                    ? oldGhostRain[i] : KeyViewer.GhostRainColorDefault;
            }
        }
    }

    /// <summary>
    /// One node of the FreeMake custom layout / FreeMake 自定义布局的单个节点
    /// NodeType: 0 = key, 1 = KPS panel, 2 = Total panel, 3 = image.
    /// Coordinates use the reference canvas (top-left origin, Y grows downward); the runtime
    /// converts to the overlay's bottom-left space at build time.
    /// / 坐标采用参考画布（左上原点，Y 向下），运行时在构建时换算为覆盖层的左下坐标系。
    /// </summary>
    [System.Serializable]
    [JsonObject(MemberSerialization.Fields)]
    public class FmNode
    {
        public int NodeType;
        public int Id;
        public string KeyBind = "";
        [NonSerialized] private FmKeyBinding parsedBinding;
        internal FmKeyBinding Binding
        {
            get
            {
                if (parsedBinding == null || parsedBinding.Source != KeyBind)
                    parsedBinding = new FmKeyBinding(this);
                return parsedBinding;
            }
        }
        public string GhostKey = "";
        public string CustomText = "";
        public string PressedText = "";
        public float X;
        public float Y;
        public float Width = 60f;
        public float Height = 60f;
        public int Depth;
        public int Count;
        public bool CountInTotal = true;
        public bool PerKeyKps;
        public bool RainEnabled;
        public bool Unselectable;
        public float Opacity = 1f;
        public string ImagePath = "";
        // A DmNote ::before glyph sits on a normal key face. It does not replace the node.
        public string DmNoteIconPath;
        // Video source for an image node. A non-empty VideoPath that points at a playable file makes
        // the node render a looping VideoPlayer into a RenderTexture INSTEAD of the PNG — the node
        // stays NodeType 3, so binding/counting/press/opacity/rain/layering all keep working. A
        // missing or unsupported file silently falls back to ImagePath. /
        // 图片节点的视频来源。VideoPath 非空且指向可播放文件时，节点改为把 VideoPlayer 循环渲染
        // 到 RenderTexture，而非使用 PNG——节点仍为 NodeType 3，故绑定/计数/按压/不透明度/雨滴/
        // 层级全部照常工作。文件缺失或格式不支持时静默回落到 ImagePath。
        public string VideoPath = "";
        public bool VideoLoop = true;
        // Four-corner gradient tint for image/video nodes (null arrays = white, i.e. no tint).
        // Applied by a BaseMeshEffect on the node's RawImage, so the existing opacity/tint path
        // is untouched. / 图片/视频节点的四角渐变染色（null 数组 = 白色，即无染色）。经 RawImage
        // 上的 BaseMeshEffect 应用，既有的不透明度/染色路径不受影响。
        public bool UseImageCornerGradient;
        public float[] ImageGradientTopLeft;
        public float[] ImageGradientTopRight;
        public float[] ImageGradientBottomLeft;
        public float[] ImageGradientBottomRight;
        public bool UseCustomColor;
        public bool DmNoteIdleTransparent;
        public bool DmNoteActiveTransparent;
        public bool DmNoteCounterOutside;
        public string DmNoteCounterOutsideAlign = "top";
        public float DmNoteCounterOutsideGap = 5f;
        internal bool IsDmNoteTransparent(bool pressed) => pressed ? DmNoteActiveTransparent : DmNoteIdleTransparent;
        internal bool IsDmNoteCounterTransparent(bool pressed)
            => IsDmNoteTransparent(pressed) && !DmNoteCounterOutside;

        internal Color ApplyDmNoteTransparency(Color color, bool pressed)
        {
            if (IsDmNoteTransparent(pressed)) color.a = 0f;
            return color;
        }
        public float[] Bg;
        public float[] BgPressed;
        public float[] Outline;
        public float[] OutlinePressed;
        /// <summary>Key-box rotation in degrees, XYZ; pressed variants are opt-in. / 按键框旋转角度（XYZ，度），按下覆盖为可选。</summary>
        public float RotationX;
        public float RotationY;
        public float RotationZ;
        public bool UsePressedRotation;
        public float RotationXPressed;
        public float RotationYPressed;
        public float RotationZPressed;
        // Per-node text colors (null = follow the global Text/TextClicked). /
        // 节点级文本颜色（null = 跟随全局 Text/TextClicked）。
        public float[] TextColor;
        public float[] TextColorPressed;
        public bool UseCustomCountTextColor;
        public float[] CountTextColor;
        public float[] CountTextColorPressed;
        public float TextOpacity = 1f;
        public float CountTextOpacity = 1f;

        // Per-node box glow, following Quartz's cached soft-sprite approach rather than
        // generating transparent shells. FollowBody keeps the glow tied to the current body
        // color; disabling it uses GlowColor. / 节点级盒子光效，参考 Quartz 的缓存柔光
        // Sprite 方案，不生成透明外壳。FollowBody 开启时跟随主体色，关闭后使用 GlowColor。
        public bool UseGlow;
        public bool GlowFollowBody = true;
        public float[] GlowColor;
        public float GlowSize = 20f;
        public float GlowOpacity = 0.7f;
        // Quartz keeps idle and active box shadows separate. Override is opt-in so old
        // profiles continue using the idle glow while a key is held. / Quartz 将常态与
        // 按下盒子阴影分开；该覆盖默认关闭，旧配置按住时仍沿用常态光效。
        public bool GlowPressedOverride;
        public bool GlowFollowBodyPressed = true;
        public float[] GlowColorPressed;
        public float GlowSizePressed = 20f;
        public float GlowOpacityPressed = 0.7f;

        // Optional vertical background gradient. Pressed colors are opt-in and otherwise the
        // idle gradient stays in place while held. / 可选垂直背景渐变；按下色独立选择，
        // 未启用时按住仍沿用常态渐变。
        public bool UseBackgroundGradient;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FmGradientPaint BackgroundGradientPaint, BackgroundGradientPaintPressed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FmGradientPaint OutlineGradientPaint, OutlineGradientPaintPressed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FmGradientPaint TextGradientPaint, TextGradientPaintPressed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FmGradientPaint CountTextGradientPaint, CountTextGradientPaintPressed;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public FmGradientPaint RainGradientPaint;

        public FmGradientPaint GetRainGradientPaint()
            => UseCustomRainColor && RainGradientPaint?.MatchesEndpoints(RainColorTop, RainColorBottom) == true
                ? RainGradientPaint : null;

        internal FmGradientPaint GetShapeGradientPaint(bool outline, bool pressed)
        {
            if (outline)
            {
                if (!UseOutlineGradient) return null;
                return pressed && UsePressedOutlineGradient
                    ? Bound(OutlineGradientPaintPressed, OutlineGradientTopPressed, OutlineGradientBottomPressed)
                    : Bound(OutlineGradientPaint, OutlineGradientTop, OutlineGradientBottom);
            }
            if (!UseBackgroundGradient) return null;
            return pressed && UsePressedBackgroundGradient
                ? Bound(BackgroundGradientPaintPressed, BackgroundGradientTopPressed, BackgroundGradientBottomPressed)
                : Bound(BackgroundGradientPaint, BackgroundGradientTop, BackgroundGradientBottom);
        }

        internal FmGradientPaint GetTextGradientPaint(bool count, bool pressed)
        {
            if (count)
            {
                if (!UseCountTextGradient || UseCountTextCornerGradient) return null;
                return pressed && UsePressedCountTextGradient
                    ? Bound(CountTextGradientPaintPressed, CountTextGradientLeftPressed, CountTextGradientRightPressed)
                    : Bound(CountTextGradientPaint, CountTextGradientLeft, CountTextGradientRight);
            }
            if (!UseTextGradient || UseTextCornerGradient) return null;
            return pressed && UsePressedTextGradient
                ? Bound(TextGradientPaintPressed, TextGradientLeftPressed, TextGradientRightPressed)
                : Bound(TextGradientPaint, TextGradientLeft, TextGradientRight);
        }

        private static FmGradientPaint Bound(FmGradientPaint paint, float[] first, float[] last)
            => paint != null && paint.MatchesEndpoints(first, last) ? paint : null;

        internal void SanitizeGradientPaints()
        {
            void Validate(ref FmGradientPaint paint)
            {
                if (paint != null && !paint.IsWellFormed()) paint = null;
            }
            Validate(ref BackgroundGradientPaint);
            Validate(ref BackgroundGradientPaintPressed);
            Validate(ref OutlineGradientPaint);
            Validate(ref OutlineGradientPaintPressed);
            Validate(ref TextGradientPaint);
            Validate(ref TextGradientPaintPressed);
            Validate(ref CountTextGradientPaint);
            Validate(ref CountTextGradientPaintPressed);
            Validate(ref RainGradientPaint);
        }
        public float[] BackgroundGradientTop;
        public float[] BackgroundGradientBottom;
        public bool UsePressedBackgroundGradient;
        public float[] BackgroundGradientTopPressed;
        public float[] BackgroundGradientBottomPressed;
        public bool UseOutlineGradient;
        public float[] OutlineGradientTop;
        public float[] OutlineGradientBottom;
        public bool UsePressedOutlineGradient;
        public float[] OutlineGradientTopPressed;
        public float[] OutlineGradientBottomPressed;
        // Per-side and per-corner border colours (FreeMake only). OFF by default, and while off this
        // block is never read — the outline colour and the vertical outline gradient above paint the
        // border exactly as before, so turning the switch back off RESTORES the original look rather
        // than leaving a stale override behind. Each side is one straight run of the border ring and
        // each corner is one arc; the four corners deliberately have their OWN colours instead of
        // inheriting from the nearest side, which is what makes a two-tone rounded frame possible.
        // 逐边与逐角的描边色（仅 FreeMake）。默认关闭，关闭期间本块**完全不被读取**——描边主色与
        // 上方的垂直描边渐变照原样绘制，故把开关关回去是**恢复原状**而不是留下残留覆盖。每条边是
        // 描边环的一段直线，每个角是一段弧；四个角刻意拥有**自己**的颜色而不继承最近的边，这才是
        // 双色圆角边框能做出来的原因。
        public bool UseBorderSideColors;
        public float[] BorderSideTop;
        public float[] BorderSideRight;
        public float[] BorderSideBottom;
        public float[] BorderSideLeft;
        public float[] BorderCornerTopLeft;
        public float[] BorderCornerTopRight;
        public float[] BorderCornerBottomRight;
        public float[] BorderCornerBottomLeft;
        // Static left-to-right glyph gradients. Unlike Quartz's animated path this is applied only
        // when the text/colors change, so counts do not trigger per-frame character scans.
        // 静态左右文字渐变；只在文字或颜色变化时重算，不按帧扫描字符。
        public bool UseTextGradient;
        public float[] TextGradientLeft;
        public float[] TextGradientRight;
        public bool UseTextCornerGradient;
        public float[] TextGradientTopLeft;
        public float[] TextGradientTopRight;
        public float[] TextGradientBottomLeft;
        public float[] TextGradientBottomRight;
        public bool UseCountTextGradient;
        public float[] CountTextGradientLeft;
        public float[] CountTextGradientRight;
        public bool UseCountTextCornerGradient;
        public float[] CountTextGradientTopLeft;
        public float[] CountTextGradientTopRight;
        public float[] CountTextGradientBottomLeft;
        public float[] CountTextGradientBottomRight;
        public bool UsePressedTextGradient;
        public float[] TextGradientLeftPressed;
        public float[] TextGradientRightPressed;
        public bool UsePressedCountTextGradient;
        public float[] CountTextGradientLeftPressed;
        public float[] CountTextGradientRightPressed;

        // ===== rain / 雨滴 =====
        // RainRow maps the node onto the three global rain parameter rows (speed / height /
        // width / start-Y / shadow / outline), so every existing rain slider applies. /
        // RainRow 把节点映射到全局三排雨滴参数（速度/高度/宽度/起始Y/阴影/描边），全部现有
        // 雨滴滑块因此对自定义节点生效。
        public int RainRow;
        // Per-node rain parameter overrides (0 = follow the mapped row's global settings). /
        // 节点级雨滴参数覆盖（0 = 跟随所在排的全局设置）。
        public float RainWidth;
        public float RainHeight;
        public float RainSpeed;
        public bool UseRainPressParams;
        public float RainWidthPressed;
        public float RainHeightPressed;
        public float RainSpeedPressed;
        // Per-param, per-direction easing for the pressed rain geometry: empty name / zero
        // duration = instant switch (the previous behaviour). Values are consumed through
        // KvEasing, so unknown names degrade to linear. / 按下雨滴几何的逐参数、逐方向缓动：
        // 空名/零时长 = 立即切换（即此前行为）。数值经 KvEasing 消费，未知名退化为 linear。
        public string RainWidthEasePress = "";
        public float RainWidthDurPress;
        public string RainWidthEaseRelease = "";
        public float RainWidthDurRelease;
        public string RainHeightEasePress = "";
        public float RainHeightDurPress;
        public string RainHeightEaseRelease = "";
        public float RainHeightDurRelease;
        public string RainSpeedEasePress = "";
        public float RainSpeedDurPress;
        public string RainSpeedEaseRelease = "";
        public float RainSpeedDurRelease;
        public float[] RainColorTopPressed;
        public float[] RainColorBottomPressed;
        public bool UseRainColorPressed;
        // Eased transition for the pressed rain colors (same instant default as the geometry). /
        // 按下雨色的缓动过渡（与几何同样的即时默认）。
        public string RainColorEasePress = "";
        public float RainColorDurPress;
        public string RainColorEaseRelease = "";
        public float RainColorDurRelease;
        // Per-node rain sprite transform (sprite-list drops only): scale / offset / rotation of
        // the image inside the drop's trail rect, with optional pressed values and easing. All
        // defaults are 0 = "no transform", so no legacy-repair entry is needed. /
        // 节点级雨滴贴图变换（仅作用于贴图列表雨滴）：贴图在轨迹矩形内的缩放/偏移/旋转，
        // 带可选按下值与缓动。默认全 0 = 无变换，故无需旧配置修复条目。
        public bool UseRainSpriteTransform;
        public float RainSpriteScale;
        public float RainSpriteOffsetX;
        public float RainSpriteOffsetY;
        public float RainSpriteRotation;
        public float RainSpriteScalePressed;
        public float RainSpriteOffsetXPressed;
        public float RainSpriteOffsetYPressed;
        public float RainSpriteRotationPressed;
        public string RainSpriteEasePress = "";
        public float RainSpriteDurPress;
        public string RainSpriteEaseRelease = "";
        public float RainSpriteDurRelease;
        public int RainDirection = 0;
        // Per-node rain gradient (top/bottom colors). UseCustomRainColor
        // switches both; when off the node follows its rain row's global color. /
        // 节点级雨滴渐变（顶/底双色渐变）。UseCustomRainColor 同时切换两色；关闭时
        // 跟随所在雨滴排的全局颜色。
        public bool UseCustomRainColor;
        public float[] RainColorTop;
        public float[] RainColorBottom;
        // Per-node rain offsets (px): X shifts the rain column, Y shifts the track start. /
        // 节点级雨滴偏移（像素）：X 平移雨滴列，Y 平移轨道起点。
        public float RainOffsetX;
        public float RainOffsetY;
        /// <summary>0 = left, 1 = center, 2 = right / 雨滴在节点内的水平对齐</summary>
        public int RainAlignment = 1;
        public bool UseCustomRainCornerRadius;
        public float RainCornerRadius;
        public bool UseCustomRainBorderSides;
        public int RainBorderSides;
        public bool UseCustomRainDotted;
        public float RainDotLength;
        public float RainGapLength;
        public bool UseCustomGhostRainCornerRadius;
        public float GhostRainCornerRadius;
        /// <summary>Ghost rain had per-node corner-radius and dotted overrides but no border-side
        /// one, so a node could not change the ghost outline direction the way it could for normal
        /// rain. 0 = all, 1 = vertical, 2 = horizontal — same encoding as RainBorderSides. /
        /// 鬼雨原本有节点级圆角与点状覆盖，却没有描边方向覆盖，节点无法像普通雨那样单独调整鬼雨
        /// 描边方向。0=全部、1=垂直、2=水平，与 RainBorderSides 同一套编码。</summary>
        public bool UseCustomGhostRainBorderSides;
        public int GhostRainBorderSides;
        public bool UseCustomGhostRainDotted;
        public float GhostRainDotLength;
        public float GhostRainGapLength;
        // ===== counter bounce / 计数器弹跳 =====
        // counter bounce animation: bezier ease, scale peak, duration. The bezier is a
        // float[4] (NOT Vector4 — Vector4's computed 'normalized' property sends Newtonsoft
        // into a self-referencing loop that threw on EVERY save). /
        // 计数器弹跳动画：贝塞尔缓动、峰值缩放、时长。贝塞尔用 float[4]（不用
        // Vector4——其计算属性 normalized 会让 Newtonsoft 陷入自引用循环，导致每次保存都抛异常）。
        public bool CounterAnimEnabled = true;
        public float CounterAnimScale = 1.1f;
        // Per-node press scale (the Display tab's press animation, sunk to the node). Master gate
        // stays global (EnablePressAnimation); PressAnimEnabled opts the node out, and
        // UseCustomPressAnim+PressAnimScale override the global scale value when set.
        // / 节点级按压缩放（显示页的按压缩放下沉到节点）。总开关仍是全局 EnablePressAnimation；
        // PressAnimEnabled 可按节点退出，UseCustomPressAnim+PressAnimScale 覆盖全局缩放值。
        public bool PressAnimEnabled = true;
        public bool UseCustomPressAnim;
        public float PressAnimScale = 0.9f;
        // Per-node press easing + duration. Off (the default) follows the global Display-tab
        // values; on, this node keeps its own curve and timing. / 节点级按压缓动与时长。关闭
        //（默认）跟随显示页的全局值；开启后该节点使用自己的曲线与时长。
        public bool UseCustomPressEasing;
        public string PressAnimEasing = "linear";
        public float PressAnimDurationMs = 80f;
        // Per-node KPS/Total text layout: follows the global centered/stacked/hide-label toggles
        // unless UseCustomStatLayout. node.HideLabel doubles as the value-only switch.
        // / 节点级 KPS/Total 文本布局：未开启 UseCustomStatLayout 时跟随全局的居中/堆叠/
        // 隐藏标签开关。node.HideLabel 兼作「仅数值」开关。
        public bool UseCustomStatLayout;
        // DmNote layer groups organize visuals; its KPS/Total always cover the selected tab.
        public bool StatCountsWholeLayout;
        [JsonIgnore] internal string StatGroupId => StatCountsWholeLayout ? "" : GroupId ?? "";
        // Imported elements rotate their text, face and track together. Old FreeMake layouts
        // keep independent rotations for the face and its contents.
        public bool UseDmNoteLayout;
        public bool ReverseRainTravel;
        public bool StatCentered;
        public bool StatStacked;
        // Per-node rain shadow/outline overrides: off → the selected row's settings apply (ghost
        // rain keeps following the ghost row settings). / 节点级雨滴阴影/描边覆盖：关闭时跟随
        // 所选排的设置（鬼雨始终跟随鬼雨排设置）。
        public bool UseCustomRainShadow;
        public bool RainShadowEnabled = true;
        public float[] RainShadowColor;
        public float RainShadowOffsetX = 3f;
        public float RainShadowOffsetY = -3f;
        public bool UseCustomRainOutline;
        public bool RainOutlineEnabled;
        public float[] RainOutlineColor;
        public float RainOutlineWidth = 2f;
        // Per-node GHOST rain shadow/outline overrides (same model as the normal-rain pair above;
        // off → the ghost-row settings apply). / 节点级鬼雨阴影/描边覆盖（与上方普通雨同模型；
        // 关闭 → 跟随鬼雨排设置）。
        public bool UseCustomGhostRainShadow;
        public bool GhostRainShadowEnabled = true;
        public float[] GhostRainShadowColor;
        public float GhostRainShadowOffsetX = 3f;
        public float GhostRainShadowOffsetY = -3f;
        public bool UseCustomGhostRainOutline;
        public bool GhostRainOutlineEnabled;
        public float[] GhostRainOutlineColor;
        public float GhostRainOutlineWidth = 2f;
        public bool UseCustomRainGlow;
        public bool RainGlowEnabled;
        public bool RainGlowFollowBody = true;
        public float[] RainGlowColor;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float[] RainGlowColorTop;
        public float RainGlowRange = 20f;
        public float RainGlowOpacity = 0.7f;
        // Per-node GHOST rain shape/offset params: off → ghost shares the node's normal rain
        // overrides (and the ghost row fallbacks); on → fully independent. /
        // 节点级鬼雨形状/偏移参数：关闭 → 鬼雨共用节点的普通雨覆盖（及鬼雨排回退）；开启 → 完全独立。
        public bool UseCustomGhostRainParams;
        public float GhostRainWidth;
        public float GhostRainHeight;
        public float GhostRainSpeed;
        public float GhostRainOffsetX;
        public float GhostRainOffsetY;
        // Per-node trail-top fade + release fade (the Rain tab's 顶部渐隐/松开淡出 sunk to the
        // node; off → the global toggles). / 节点级顶部渐隐与松开淡出（雨线页对应设置下沉到
        // 节点；关闭 → 跟随全局开关）。
        public bool UseCustomRainFade;
        public bool TrailFadeEnabled = true;
        public float TrailFadePx = 50f;
        public bool UseCustomRainEntryFade;
        public float TrailEntryFadePx = 0f;
        public bool ReleaseFadeEnabled;
        public float ReleaseFadeDuration = 0.5f;
        public float CounterAnimDurationMs = 300f;
        public float[] CounterAnimBezier = new float[] { 0.25f, 0.46f, 0.45f, 0.94f };
        // Layer group id ("" = ungrouped); groups carry a name and a visibility toggle. /
        // 图层组 id（"" = 未分组）；组带名称与可见性开关。
        public string GroupId = "";
        // The original pair remains the idle/held loop. Edges optionally play one cycle.
        public string ImagePathPress = "";
        public string ImagePathPressed = "";
        public string ImagePathRelease = "";
        public bool HideLabel;
        public bool HideLabelWhilePressed;
        // Per-node count hiding (independent of the global HideMainKeyCount). /
        // 逐节点隐藏计数（独立于全局「隐藏主按键计数」）。
        public bool HideCount;
        /// <summary>Keep the count visible while this node is held / 按住时仍显示计数</summary>
        public bool CountShowWhilePressed = true;
        /// <summary>Independent count text offset in pixels / 计数字独立偏移（像素）</summary>
        public float CountOffsetX;
        public float CountOffsetY;
        /// <summary>Independent label text offset in pixels / 标签文字独立偏移（像素）</summary>
        public float LabelOffsetX;
        public float LabelOffsetY;
        public bool IndependentStatTextPositions;
        public float LabelRotation;
        public float CountRotation;
        public float LabelScale = 1f;
        public float CountScale = 1f;
        public bool UsePressedLabelScale;
        public float PressedLabelScale = 1f;
        public bool UsePressedCountScale;
        public float PressedCountScale = 1f;
        public bool UsePressedLabelOffset;
        public float PressedLabelOffsetX;
        public float PressedLabelOffsetY;
        public bool UsePressedCountOffset;
        public float PressedCountOffsetX;
        public float PressedCountOffsetY;
        public bool UsePressedLabelRotation;
        public float PressedLabelRotation;
        public bool UsePressedCountRotation;
        public float PressedCountRotation;
        // Per-node count formatting: off = follow the global EnableCountFormatting; opting in
        // seeds the flag from the CURRENT global so the enabling action itself never changes
        // the rendered number. Applies to the node's own count AND, on stat nodes, the panel's
        // KPS/Total value. / 节点级计数格式：关 = 跟随全局 EnableCountFormatting；开启时从
        // 当前全局值播种，使开启动作本身不改变已显示的数字。作用于节点自身的计数，且在统计
        // 节点上作用于面板的 KPS/Total 数值。
        public bool UseCustomCountFormat;
        public bool CountThousandsSeparator;
        // Per-node box shape: corner radius in px (0 = the square 9-slice box) and border
        // thickness in px (0 = follow the sprite's own 9-slice border). A radius > 0 switches the
        // slot to the procedural rounded mesh, which is the only way to round a 9-sliced corner.
        // / 节点级盒子形状：圆角半径（像素，0 = 直角九宫格盒子）与边框厚度（像素，0 = 跟随
        // 贴图自带的九宫格边框）。半径 > 0 会把该槽位切到程序化圆角 mesh——这是让九宫格圆角
        // 唯一的办法。
        public float CornerRadius;
        public float BorderThickness;
        // 0 = use the global key font size / 0 = 使用全局按键字号
        public float FontSize;
        /// <summary>Per-node count font size (0 = follow the label/global size) / 节点级计数字号</summary>
        public float CountFontSize;
        /// <summary>Per-node TMP font style flags (bold/italic/underline/strikethrough) / 节点级 TMP 字体样式标志</summary>
        public int FontStyleFlags;
        public bool UseCustomCountFontStyle;
        public int CountFontStyleFlags;
        // Temporarily excluded from the runtime build; the editor dims it. /
        // 暂时从运行时构建中排除；编辑器里以低透明度显示。
        public bool Hidden;

        // ===== per-node text outline / shadow override / 节点级文字描边/阴影覆盖 =====
        // UseCustomTextStyle takes the node out of the global text-style settings for BOTH its
        // label and its count; the label and count each carry an independent outline + shadow
        // (the same split the Display tab exposes globally). / UseCustomTextStyle 让该节点的标签与
        // 计数文本同时脱离全局文字样式；标签与计数各自带独立的描边 + 阴影（与显示页的全局划分
        // 一致）。
        public bool UseCustomTextStyle;
        public bool KeyTextOutlineEnabled;
        public float[] KeyTextOutlineColor;
        public float KeyTextOutlineThickness = 0.2f;
        public bool KeyTextShadowEnabled = true;
        public float[] KeyTextShadowColor;
        public float KeyTextShadowOffsetX = 1f;
        public float KeyTextShadowOffsetY = -1f;
        public float KeyTextShadowSoftness;
        public bool CountTextOutlineEnabled;
        public float[] CountTextOutlineColor;
        public float CountTextOutlineThickness = 0.2f;
        public bool CountTextShadowEnabled = true;
        public float[] CountTextShadowColor;
        public float CountTextShadowOffsetX = 1f;
        public float CountTextShadowOffsetY = -1f;
        public float CountTextShadowSoftness;
        /// <summary>Optional custom outline sprite path ("" = built-in outline). /
        /// 可选自定义描边贴图路径（"" = 内置描边）。</summary>
        public string OutlineImagePath = "";
        /// <summary>Optional per-node rain sprite list: local images with count and corner radius. /
        /// 节点级雨滴贴图列表：本地图片，带出现次数与圆角。</summary>
        public bool UseRainSpriteList;
        public List<RainSpriteConfig> RainSprites = new List<RainSpriteConfig>();

        /// <summary>Per-node rain blur level (0 = follow the global setting, 1/2/3 ≈ 2/4/8 px).
        /// A new field: 0 keeps every node on the global value, so existing profiles are unchanged.
        /// / 节点级雨滴模糊档位（0 = 跟随全局，1/2/3 约对应 2/4/8 像素）。新字段缺省 0，旧配置沿用全局。</summary>
        public byte RainBlurLevel;
        /// <summary>Per-node foreground blur (self-convolution on this node's label / counter).
        /// Off by default; when off the node simply uses the global setting.
        /// / 节点级前景模糊（作用于该节点标签 / 计数）。默认关闭；关闭时沿用全局设置。</summary>
        public bool UseForegroundBlur;
        // No initializers on purpose: under Fields-mode deserialization an absent key reads
        // 0/false, which is exactly the "follow global / blur off" default for that node — so the
        // missing-key case needs no backfill on ANY construction path (initialized ctor,
        // uninitialized object, PopulateObject). 0 is a LEGAL value here, unlike the round-34
        // LabelScale trap where a bypassed initializer turned a non-zero default into an illegal 0;
        // a load-time backfill would be a value heuristic that risks rewriting real user settings.
        // 刻意不带初始化器：Fields 模式反序列化下缺失键读 0/false，正是该节点「跟随全局 / 模糊
        // 关闭」的默认语义——缺失键在任何构造路径（已初始化构造器、未初始化对象、PopulateObject）
        // 下都无需回填。0 在这里是**合法**值，不同于第 34 轮 LabelScale 的陷阱（初始化器被绕过使
        // 非零默认变成非法 0）；加载期回填属于可能改写真实用户设置的值启发式。
        public float ForegroundBlurRadius;
        public float ForegroundBlurVibrancy;

        /// <summary>Runtime-only back-reference to the built Key (never serialized — JsonUtility
        /// would write UnityEngine.Object references as instance IDs). / 仅运行时的 Key 反向引用
        /// （绝不序列化——JsonUtility 会把 UnityEngine.Object 引用写成实例 ID）。</summary>
        [System.NonSerialized] internal Key RuntimeKey;

        public FmNode() { }

        /// <summary>Deep copy via a JSON round-trip (FmNode contains only primitives, strings
        /// and float arrays — no Unity computed-property traps). / 经 JSON 往返的深拷贝（FmNode
        /// 仅含基础类型/字符串/浮点数组，无 Unity 计算属性陷阱）。</summary>
        public FmNode Clone()
        {
            return JsonConvert.DeserializeObject<FmNode>(JsonConvert.SerializeObject(this));
        }
    }

    /// <summary>
    /// One entry in a node's rain sprite list / 节点雨滴贴图列表中的一条
    /// </summary>
    [System.Serializable]
    [JsonObject(MemberSerialization.Fields)]
    public class RainSpriteConfig
    {
        public string Path = "";
        public int Count = 1;
        public float CornerRadius = 0f;
    }

    /// <summary>A named, visibility-toggled group of custom nodes (named visibility groups). /
    /// 自定义节点的命名可见性分组（命名可见性分组）。</summary>
    [System.Serializable]
    [JsonObject(MemberSerialization.Fields)]
    public class FmLayerGroup
    {
        public string Id = "";
        public string Name = "";
        public bool Visible = true;
        public bool KeepWhenEmpty;
    }

    /// <summary>
    /// Serializable settings data model for the mod / Mod 的可序列化设置数据模型
    /// Includes key bindings, layout configuration, colors, rain effect parameters, and positioning / 包含按键绑定、布局配置、颜色、雨滴效果参数和位置
    /// </summary>
    [System.Serializable]
    public class KeyViewerSettings
    {        // v6: full-keyboard KPS/Total position Y flipped to the mod-wide convention (0=top, 1=bottom).
        // / v6:全键盘 KPS/Total 位置 Y 翻转为全 Mod 约定(0=顶,1=底)。
        /// <summary>Current settings schema version. Read by the migration chain and by
        /// LoadSettings' "missing Version means unknown, not v1" guard, which cannot use the field
        /// initializer because JsonUtility does not run those. / 当前设置 schema 版本号。供迁移链
        /// 与 LoadSettings 的「版本号缺失=未知而非 v1」守卫使用——后者不能用字段初始化器，因为
        /// JsonUtility 不运行它们。</summary>
        public const int CurrentVersion = 6;
        public int Version = CurrentVersion;
        public string CurrentProfile = "Default";
        public string[] ProfileNames = new[] { "Default" };
        public string Language = "en";
        /// <summary>Last active settings GUI tab (persisted in meta JSON) / 上次停留的设置界面标签页(存入 meta JSON)</summary>
        public int UiTab;
        public SettingsWindowLayout WindowLayout = new SettingsWindowLayout();
        public ProfileData Data = new ProfileData();

        public KeyViewerSettings()
        {
            CurrentProfile = CurrentProfile ?? "Default";
            ProfileNames = ProfileNames ?? new[] { "Default" };
        }
    }

    [Serializable]
    public class SettingsWindowLayout
    {
        public bool Floating;
        public bool HorizontalTabs;
        public float X, Y, Width, Height;
        public int WidthPercent, HeightPercent;
        public float EditorX, EditorY, EditorWidth, EditorHeight;

        // Both serializers persist the four scalar fields, independent of Unity's Rect format.
        [JsonIgnore]
        internal Rect EditorRect
        {
            get => new Rect(EditorX, EditorY, EditorWidth, EditorHeight);
            set
            {
                EditorX = value.x;
                EditorY = value.y;
                EditorWidth = value.width;
                EditorHeight = value.height;
            }
        }
    }

    /// <summary>
    /// Font entry associating a display name with a TMP_FontAsset / 字体条目，将显示名称关联到 TMP_FontAsset
    /// </summary>
    public class FontEntry
    {
        public string name;
        public TMP_FontAsset font;
        public string sourceFontName;
        public FontEntry(string name, TMP_FontAsset font) { this.name = name; this.font = font; sourceFontName = name; }
    }

    /// <summary>
    /// Utility helpers for IMGUI drawing / IMGUI 绘制工具方法
    /// </summary>
    public static class GUIUtils
    {
        /// <summary>
        /// Draw a solid-color rectangle using GUI.DrawTexture / 使用 GUI.DrawTexture 绘制纯色矩形
        /// </summary>
        public static void DrawRect(Rect position, Color color)
        {
            Color prev = GUI.color;
            GUI.color = prev * color;
            GUI.DrawTexture(position, Texture2D.whiteTexture);
            GUI.color = prev;
        }
    }
}
