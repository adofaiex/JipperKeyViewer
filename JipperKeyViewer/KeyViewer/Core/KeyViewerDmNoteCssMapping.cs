// DmNote CSS theme → FreeMake node mapping / DmNote CSS 主题 → FreeMake 节点映射
//
// Resolve the declarations matching one node; inline values compete with rendered properties,
// not with the custom properties that DM Note's default rules consume.
using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using JipperKeyViewer.KeyViewer.Settings;

namespace JipperKeyViewer.KeyViewer
{
    internal sealed class DmNoteCssMapping
    {
        /// <summary>font-weight at or above this is bold in CSS. / 该值及以上视为 CSS 粗体。</summary>
        internal const int BoldWeight = 600;

        private static readonly char[] ClassSeparators = { ' ', ',', '\t', '\r', '\n' };
        internal static string[] ClassNames(string names)
            => names.Split(ClassSeparators, StringSplitOptions.RemoveEmptyEntries);

        private static readonly DmNoteCssScope EmptyScope = new DmNoteCssScope();
        private static readonly DmNoteCssMapping Empty = new DmNoteCssMapping(EmptyScope, EmptyScope, EmptyScope, EmptyScope);
        internal readonly DmNoteCssScope Idle, Active, CounterIdle, CounterActive;

        private DmNoteCssMapping(DmNoteCssScope idle, DmNoteCssScope active,
            DmNoteCssScope counterIdle, DmNoteCssScope counterActive)
        {
            Idle = idle;
            Active = active;
            CounterIdle = counterIdle;
            CounterActive = counterActive;
        }

        public static DmNoteCssMapping ForNode(DmNoteCssTheme theme, string className, bool useCss)
        {
            if (!useCss || theme == null || !theme.HasAny) return Empty;
            var idle = theme.Idle.Copy();
            var active = theme.Active.Copy();
            var counterIdle = theme.CounterIdle.Copy();
            var counterActive = theme.CounterActive.Copy();
            if (!string.IsNullOrWhiteSpace(className))
            {
                bool emphasis = className.IndexOf("highlight", StringComparison.OrdinalIgnoreCase) >= 0
                    || className.IndexOf("emphasis", StringComparison.OrdinalIgnoreCase) >= 0;
                foreach (string token in ClassNames(className))
                {
                    if (theme.ClassIdle.TryGetValue(token, out var ci)) idle.MergeFrom(ci);
                    if (theme.ClassActive.TryGetValue(token, out var ca)) active.MergeFrom(ca);
                    if (theme.ClassCounters.TryGetValue(token, out var counters))
                    {
                        counterIdle.MergeFrom(counters.CounterIdle);
                        counterActive.MergeFrom(counters.CounterActive);
                        if (emphasis)
                        {
                            counterIdle.MergeFrom(counters.CounterEmphasisIdle);
                            counterActive.MergeFrom(counters.CounterEmphasisActive);
                        }
                    }
                }
                if (emphasis)
                {
                    counterIdle.MergeFrom(theme.CounterEmphasisIdle);
                    counterActive.MergeFrom(theme.CounterEmphasisActive);
                }
            }
            counterIdle.InheritVariables(idle);
            counterActive.InheritVariables(active);
            return new DmNoteCssMapping(idle, active, counterIdle, counterActive);
        }

        public static void Apply(FmNode node, DmNoteCssTheme theme, string className, bool useCustomCss)
        {
            if (node != null && useCustomCss && theme != null && theme.HasAny)
                KeyViewer.ApplyDmNoteNodeStyles(node, null, null, ForNode(theme, className, true), null);
        }

        internal void ApplyEffects(FmNode node, bool inline, bool inlineScale)
        {
            // box-shadow is the theme's key glow. Only the drop shadow counts: the `inset` layers
            // are inner highlights, which the shared-soft-sprite glow cannot express, and drawing
            // them as an outer glow would visibly halo the key.
            // box-shadow 即主题的按键光效。只有投影算数：`inset` 层是内高光，共享柔光贴图无法表达，
            // 画成外发光会让按键明显起晕。
            if (DmNoteCss.TryParseDropShadow(Idle.Property("box-shadow", null, inline), out float[] glow, out float blur, out _)
                && glow != null)
            {
                node.UseGlow = true;
                node.GlowFollowBody = false;
                node.GlowColor = glow;
                node.GlowOpacity = 1f; // The color already carries the CSS alpha.
                if (!float.IsNaN(blur)) node.GlowSize = Mathf.Clamp(blur, 0f, 200f);
            }
            if (DmNoteCss.TryParseDropShadow(Active.Property("box-shadow", null, inline), out float[] glowP, out float blurP, out _)
                && glowP != null)
            {
                if (!node.UseGlow) node.GlowSize = 0f;
                node.UseGlow = true;
                node.GlowPressedOverride = true;
                node.GlowFollowBodyPressed = false;
                node.GlowColorPressed = glowP;
                node.GlowOpacityPressed = 1f;
                if (!float.IsNaN(blurP)) node.GlowSizePressed = Mathf.Clamp(blurP, 0f, 200f);
            }

            // `scale(1)` is the CSS identity, not a request to animate: enabling the override would
            // claim a press animation that does nothing. / `scale(1)` 是 CSS 恒等变换而非动画请求：
            // 打开该覆盖等于声称有个什么都不做的按压动画。
            float scale = DmNoteCss.ParseScale(Active.Property("transform", null, inlineScale));
            if (!float.IsNaN(scale) && scale > 0.01f && scale < 4f && Math.Abs(scale - 1f) > 0.001f)
            {
                node.UseCustomPressAnim = true;
                node.PressAnimScale = scale;
            }

            // -webkit-text-stroke: <width> <colour> is the themes' counter outline. / 计数描边。
            float[] stroke = ParseTextStroke(CounterIdle.Get("-webkit-text-stroke"), out float strokeWidth);
            float[] strokeActive = ParseTextStroke(CounterActive.Get("-webkit-text-stroke"), out float strokeWidthActive);
            float w = strokeWidth > 0f ? strokeWidth : strokeWidthActive;
            if (w > 0f && (stroke != null || strokeActive != null))
            {
                node.CountTextOutlineEnabled = true;
                node.CountTextOutlineThickness = Mathf.Clamp01(w / 8f);   // mod unit is 0..1
                if (stroke != null) node.CountTextOutlineColor = stroke;
                if (strokeActive != null) node.CountTextOutlineColor = strokeActive;
            }
        }

        /// <summary>`none`, or `&lt;width&gt; [style] &lt;color&gt;`. / `none` 或「宽度 [样式] 颜色」。</summary>
        internal static float[] ParseBorder(string value, out float width)
        {
            width = float.NaN;
            if (string.IsNullOrWhiteSpace(value)) return null;
            string v = value.Trim().ToLowerInvariant();
            if (v == "none" || v == "0" || v == "0px") { width = 0f; return null; }
            foreach (string token in DmNoteCss.SplitTopLevel(v, ' '))
            {
                if (token.EndsWith("px", StringComparison.Ordinal)
                    && float.TryParse(token.Substring(0, token.Length - 2), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out float w))
                {
                    width = w;
                    break;
                }
            }
            // The colour is whatever token is not a width and not a style keyword.
            // 颜色即非宽度、非样式关键字的那个 token。
            foreach (string token in DmNoteCss.SplitTopLevel(v, ' '))
            {
                if (token == "solid" || token == "dashed" || token == "dotted" || token == "none") continue;
                if (token.EndsWith("px", StringComparison.Ordinal)
                    || token == "thin" || token == "medium" || token == "thick") continue;
                float[] c = DmNoteCss.ParseColor(token);
                if (c != null) return c;
            }
            return null;
        }

        private static float[] ParseTextStroke(string value, out float width)
        {
            width = 0f;
            if (string.IsNullOrWhiteSpace(value)) return null;
            foreach (string token in DmNoteCss.SplitTopLevel(value.Trim(), ' '))
            {
                if (token.EndsWith("px", StringComparison.Ordinal)
                    && float.TryParse(token.Substring(0, token.Length - 2), NumberStyles.Float,
                        CultureInfo.InvariantCulture, out float w))
                {
                    if (width <= 0f) width = w;
                    continue;
                }
                float[] c = DmNoteCss.ParseColor(token);
                if (c != null && width > 0f) return c;
            }
            return null;
        }

        internal static int ParseWeight(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return -1;
            if (value.Trim().Equals("bold", StringComparison.OrdinalIgnoreCase)) return BoldWeight;
            if (value.Trim().Equals("normal", StringComparison.OrdinalIgnoreCase)) return 400;
            if (int.TryParse(value.Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out int w)) return w;
            return -1;
        }
    }
}
