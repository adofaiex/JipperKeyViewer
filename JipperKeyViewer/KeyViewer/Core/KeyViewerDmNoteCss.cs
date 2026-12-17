// DmNote CSS companion parsing / DmNote CSS 伴随文件解析
//
// The preset may contain both property-panel values and a theme. Resolve supported CSS
// declarations here; node mapping combines them with JSON using the inline priority setting.
//
// SCOPE — a deliberate subset, not a CSS engine. Supported: rule blocks, comma lists,
// `:where()` / `:is()` expansion, attribute selectors, class selectors, descendant combinators,
// custom properties with `var()` and fallbacks, importance, selector specificity and source
// order. @keyframes/@media/@supports are skipped and reported.
// Explicitly NOT supported, and reported rather than silently dropped: backdrop-filter,
// letter-spacing, transition/animation, and JS plugins.
//
// CSS mask images are staged under CustomImages/dmnote-icons. A converted PNG can
// be displayed on the ordinary key; this parser does not run an SVG rasterizer.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace JipperKeyViewer.KeyViewer
{
    internal readonly struct DmNoteCssDeclaration
    {
        public readonly string Value;
        public readonly bool Important;
        public readonly int Order;
        public readonly (int Ids, int Classes, int Types) Specificity;

        public DmNoteCssDeclaration(string value, bool important, int order,
            (int Ids, int Classes, int Types) specificity = default)
        {
            Value = value;
            Important = important;
            Order = order;
            Specificity = specificity;
        }

        public int CompareTo(DmNoteCssDeclaration other)
            => (Important, Specificity, Order).CompareTo((other.Important, other.Specificity, other.Order));
        public override string ToString() => Value;
    }

    /// <summary>One parsed rule, already decomposed into the parts this importer can match.
    /// 单条已解析规则，分解为本导入器可匹配的部分。</summary>
    internal sealed class DmNoteCssRule
    {
        public string State;                 // "inactive" / "active" / null (both) / 状态
        /// <summary>State carried by `[data-counter-state="…"]`. DmNote's counters have their OWN
        /// state axis, separate from the key axis (`data-state`), and the two must not share a
        /// field: a selector may legitimately carry both attributes, and merging them into one
        /// slot would let a key-state value decide a counter scope (or the reverse). Resolved into
        /// <see cref="State"/> only once the rule is known to be a counter rule.
        /// `[data-counter-state="…"]` 携带的状态。DmNote 的计数器有**自己的**状态轴，与按键轴
        ///（`data-state`）分开，两者不能共用一个字段：一条选择器完全可能同时带两个属性，并进一个
        /// 槽位会让按键状态值决定计数作用域（或反之）。只在确定该规则是计数规则后才归并进
        /// <see cref="State"/>。</summary>
        public string CounterState;
        public bool Counter;                 // inside a .counter block / 位于 .counter 块内
        public string Emphasis;              // [data-counter-emphasis="…"] / 计数强调变体
        public bool Before;                  // a ::before pseudo-element / 伪元素
        public bool KeyElement;              // [data-key-element] or the presence-only [data-state]
        public bool Label;                   // the child glyph-paint span [data-key-label]
        public readonly List<string> Classes = new List<string>();
        /// <summary>Not readonly: ParseBlock shares one declaration map across every selector the
        /// block expands to, so a rule is filled in after construction. / 非只读：ParseBlock 在同
        /// 一个块展开出的全部选择器间共享一份声明表，故规则在构造后才填入。
        /// </summary>
        public Dictionary<string, DmNoteCssDeclaration> Decls;
        public (int Ids, int Classes, int Types) Specificity;
    }

    /// <summary>Resolved appearance for one DmNote state, or for its counter.
    /// 解析后的某一状态（或其计数）外观。</summary>
    internal sealed class DmNoteCssScope
    {
        public readonly Dictionary<string, DmNoteCssDeclaration> Decls =
            new Dictionary<string, DmNoteCssDeclaration>(StringComparer.Ordinal);

        public void Set(string name, DmNoteCssDeclaration candidate)
        {
            if (!Decls.TryGetValue(name, out var previous) || candidate.CompareTo(previous) >= 0)
                Decls[name] = candidate;
        }

        public void MergeFrom(DmNoteCssScope source)
        {
            foreach (var kv in source.Decls) Set(kv.Key, kv.Value);
        }

        public void InheritVariables(DmNoteCssScope parent)
        {
            foreach (var kv in parent.Decls)
                if (kv.Key.StartsWith("--", StringComparison.Ordinal) && !Decls.ContainsKey(kv.Key))
                    Decls[kv.Key] = new DmNoteCssDeclaration(parent.Get(kv.Key), false, -1);
        }

        /// <summary>A detached copy, so layering one scope over another never edits the parsed
        /// theme that the next node will read. / 独立副本：叠加作用域时不会改到下一个节点要读的
        /// 已解析主题。</summary>
        public DmNoteCssScope Copy()
        {
            var copy = new DmNoteCssScope();
            copy.MergeFrom(this);
            return copy;
        }

        public string Get(string name, string fallback = null)
            => Decls.TryGetValue(name, out var decl)
                ? DmNoteCss.ResolveVars(decl.Value, Decls, 0, name.StartsWith("label:", StringComparison.Ordinal)) : fallback;

        // An important custom property wins against other definitions of the VARIABLE. It does
        // not make the default rule using var(...) important against an inline PROPERTY.
        public string Property(string property, string variable, bool inline, string shorthand = null)
        {
            Decls.TryGetValue(property, out var direct);
            if (shorthand != null && Decls.TryGetValue(shorthand, out var other)
                && (direct.Value == null || other.CompareTo(direct) > 0))
                direct = other;
            if (direct.Value != null && (!inline || direct.Important))
                return DmNoteCss.ResolveVars(direct.Value, Decls, 0, property.StartsWith("label:", StringComparison.Ordinal));
            return !inline && variable != null ? Get(variable) : null;
        }
    }

    internal class DmNoteCounterCss
    {
        public readonly DmNoteCssScope CounterIdle = new DmNoteCssScope();
        public readonly DmNoteCssScope CounterActive = new DmNoteCssScope();
        public readonly DmNoteCssScope CounterEmphasisIdle = new DmNoteCssScope();
        public readonly DmNoteCssScope CounterEmphasisActive = new DmNoteCssScope();
    }

    /// <summary>Everything the importer needs out of a DmNote stylesheet.</summary>
    internal sealed class DmNoteCssTheme : DmNoteCounterCss
    {
        public bool HasAny;
        public readonly DmNoteCssScope Idle = new DmNoteCssScope();
        public readonly DmNoteCssScope Active = new DmNoteCssScope();
        /// <summary>Per-CLASS scopes. A rule whose selector names a class (`.clear`, `.fail`, …)
        /// describes only nodes carrying that className — in the shipped themes those rules exist
        /// purely to hide the label and paint a logo. Merging them into the global scope would
        /// apply `color: transparent` to EVERY key, which is the opposite of what the theme says.
        /// 按类作用域。带类选择器的规则只描述带该 className 的节点——现成主题里这类规则只用于
        /// 隐藏文字并绘制 logo；并入全局作用域会让 `color: transparent` 作用于**每个**按键，
        /// 与主题意图完全相反。
        /// </summary>
        public readonly Dictionary<string, DmNoteCssScope> ClassIdle =
            new Dictionary<string, DmNoteCssScope>(StringComparer.Ordinal);
        public readonly Dictionary<string, DmNoteCssScope> ClassActive =
            new Dictionary<string, DmNoteCssScope>(StringComparer.Ordinal);
        // A counter inside .red must not colour the counters of unrelated keys.
        internal readonly Dictionary<string, DmNoteCounterCss> ClassCounters =
            new Dictionary<string, DmNoteCounterCss>(StringComparer.Ordinal);
        /// <summary>Class name → data URI from its last ::before mask-image declaration.</summary>
        public readonly Dictionary<string, string> IconSvg =
            new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly DmNoteCssScope IconMasks = new DmNoteCssScope();
        /// <summary>class name → --logo-color, when the stylesheet overrides it. / 类名 → --logo-color。</summary>
        public readonly Dictionary<string, string> LogoColor =
            new Dictionary<string, string>(StringComparer.Ordinal);
        public readonly List<string> Warnings = new List<string>();
    }

    internal static class DmNoteCss
    {
        internal const int MaxStylesheetCharacters = 1024 * 1024;
        private const int MaxExpandedSelectorsPerRule = 256;
        private const int MaxExpandedSelectorsPerStylesheet = 4096;
        private const int MaxWarnings = 128;

        /// <summary>Parse a stylesheet. Never throws — a broken theme must degrade the import,
        /// not fail it. 解析样式表。绝不抛出：坏主题应降级导入而非使其失败。</summary>
        public static DmNoteCssTheme Parse(string css)
        {
            var theme = new DmNoteCssTheme();
            if (string.IsNullOrEmpty(css)) return theme;
            if (css.Length > MaxStylesheetCharacters)
            {
                AddWarning(theme, "css: stylesheet exceeds the 1 Mi-character limit and was ignored");
                return theme;
            }
            if (string.IsNullOrWhiteSpace(css)) return theme;
            try
            {
                int order = 0;
                int remainingSelectorBudget = MaxExpandedSelectorsPerStylesheet;
                foreach (string block in SplitBlocks(StripComments(css), theme))
                    if (ParseBlock(block, theme, ref order, ref remainingSelectorBudget)) break;
                // Class scopes count too: `DmNoteCssMapping.Apply` returns early when this is false,
                // so a sheet built ONLY from class rules (`.clear { --logo-color: … }`) used to be
                // accepted by the parser and then silently apply NOTHING. A rule can legitimately
                // be attributed purely by its class, and the mapping layer overlays class scopes
                // per node afterwards — so "has a class rule" must open the same gate.
                // 类作用域也算：`DmNoteCssMapping.Apply` 为 false 时直接早退，故**只由类规则构成**的
                // 样式表（`.clear { --logo-color: … }`）会被解析器接受、却静默**什么都不套用**。规则
                // 完全可以仅凭类名归属，而映射层之后会按节点叠加类作用域——故「有类规则」也必须开门。
                theme.HasAny = theme.Idle.Decls.Count > 0 || theme.Active.Decls.Count > 0
                    || theme.CounterIdle.Decls.Count > 0 || theme.CounterActive.Decls.Count > 0
                    || theme.CounterEmphasisIdle.Decls.Count > 0 || theme.CounterEmphasisActive.Decls.Count > 0
                    || theme.ClassIdle.Count > 0 || theme.ClassActive.Count > 0 || theme.IconSvg.Count > 0
                    || theme.ClassCounters.Count > 0;
            }
            catch (Exception e)
            {
                AddWarning(theme, "css parse failed: " + e.Message);
            }
            return theme;
        }

        private static void AddWarning(DmNoteCssTheme theme, string warning)
        {
            if (theme.Warnings.Count < MaxWarnings)
            {
                theme.Warnings.Add(warning);
                return;
            }
            if (theme.Warnings.Count == MaxWarnings)
                theme.Warnings.Add("css: additional stylesheet warnings suppressed");
        }

        // ---------- lexing / 词法 ----------

        private static string StripComments(string css)
        {
            var sb = new StringBuilder(css.Length);
            int i = 0;
            while (i < css.Length)
            {
                if (css[i] == '/' && i + 1 < css.Length && css[i + 1] == '*')
                {
                    int end = css.IndexOf("*/", i + 2, StringComparison.Ordinal);
                    if (end < 0) break;
                    i = end + 2;
                    continue;
                }
                sb.Append(css[i]);
                i++;
            }
            return sb.ToString();
        }

        /// <summary>Split into `selector { … }` chunks. At-rule blocks (and their BODIES) are
        /// dropped with a warning: an @media wrapper's inner rules never reach the parser as
        /// ordinary chunks, because the wrapper arrives here as ONE block whose body still contains
        /// `selector { … }` pairs — yielding that body verbatim would feed nested braces into
        /// ParseBlock, and evaluating the condition is out of scope. Dropping is the fail-closed
        /// choice, consistent with the compound-class decision: a style that is visibly missing
        /// beats one silently applied to screens the theme author scoped out. The warning must say
        /// DROPPED — it used to claim the rule was "applied unconditionally" while the code threw
        /// the body away, a self-contradicting diagnostic (compat audit core F7).
        /// / 切成 `选择器 { … }` 块。at-rule 块（连同其**主体**）被丢弃并警告：@media 包装的内部
        /// 规则不会作为普通块到达解析器——包装在这里是**一个**块，其主体里仍是成对的
        /// `选择器 { … }`，原样产出会把嵌套花括号喂给 ParseBlock，而求值条件本身超出范围。
        /// 丢弃是 fail-closed 的选择，与复合类那次的决策一致：明显缺失的样式胜过被静默套到
        /// 主题作者圈定屏幕之外的样式上。警告必须说**丢弃**——过去它声称规则「被无条件套用」，
        /// 而代码把主体扔了，诊断自相矛盾（兼容审计 core F7）。</summary>
        private static IEnumerable<string> SplitBlocks(string css, DmNoteCssTheme theme)
        {
            var results = new List<string>();
            int i = 0;
            var selector = new StringBuilder();
            while (i < css.Length)
            {
                char c = css[i];
                if (c == '{')
                {
                    int depth = 1;
                    int j = i + 1;
                    while (j < css.Length && depth > 0)
                    {
                        if (css[j] == '{') depth++;
                        else if (css[j] == '}') depth--;
                        if (depth > 0) j++;
                    }
                    if (depth != 0) { AddWarning(theme, "css: unbalanced braces"); break; }
                    string sel = selector.ToString().Trim();
                    string body = css.Substring(i + 1, j - i - 1);
                    if (sel.StartsWith("@"))
                    {
                        if (sel.StartsWith("@keyframes", StringComparison.OrdinalIgnoreCase))
                            AddWarning(theme, "css: @keyframes not animated");
                        else if (sel.StartsWith("@media", StringComparison.OrdinalIgnoreCase)
                              || sel.StartsWith("@supports", StringComparison.OrdinalIgnoreCase))
                            AddWarning(theme, "css: conditional rule dropped (media/supports not evaluated)");
                        else AddWarning(theme, "css: at-rule ignored (" + sel.Split(' ')[0] + ")");
                    }
                    else results.Add(sel + "{" + body + "}");
                    selector.Clear();
                    i = j + 1;
                    continue;
                }
                if (c == '}') { selector.Clear(); i++; continue; }
                selector.Append(c);
                i++;
            }
            return results;
        }

        private static bool ParseBlock(string block, DmNoteCssTheme theme, ref int order,
            ref int remainingSelectorBudget)
        {
            int brace = block.IndexOf('{');
            if (brace < 0) return false;
            string selectorList = block.Substring(0, brace).Trim();
            string body = block.Substring(brace + 1, block.Length - brace - 2);
            var decls = ParseDeclarations(body, ref order);
            if (decls.Count == 0) return false;
            foreach (string property in decls.Keys)
            {
                string key = property.ToLowerInvariant();
                if (key == "backdrop-filter" || key == "-webkit-backdrop-filter" || key == "letter-spacing"
                    || key == "animation" || key.StartsWith("animation-", StringComparison.Ordinal)
                    || key == "transition" || key.StartsWith("transition-", StringComparison.Ordinal))
                    AddWarning(theme, string.Format(JipperKeyViewer.KeyViewer.Util.I18n.Tr("dmnote_css_unsupported"), key));
            }
            var expandedSelectors = new List<(string Selector, (int Ids, int Classes, int Types) Specificity)>();
            foreach (string selector in SplitTopLevel(selectorList, ','))
            {
                var specificity = SelectorSpecificity(selector);
                if (!TryExpandSelectorList(selector, out List<string> selectors))
                {
                    AddWarning(theme, "css: selector expansion limit exceeded; selector ignored");
                    continue;
                }
                if (selectors.Count > remainingSelectorBudget - expandedSelectors.Count)
                {
                    AddWarning(theme, "css: stylesheet selector budget exceeded; remaining rules ignored");
                    return true;
                }
                foreach (string sel in selectors) expandedSelectors.Add((sel, specificity));
            }
            foreach (var selector in expandedSelectors)
            {
                var rule = new DmNoteCssRule { Decls = decls, Specificity = selector.Specificity };
                if (DescribeSelector(selector.Selector, rule, theme)) Apply(rule, theme);
            }
            remainingSelectorBudget -= expandedSelectors.Count;
            return false;
        }

        private static Dictionary<string, DmNoteCssDeclaration> ParseDeclarations(string body, ref int order)
        {
            var result = new DmNoteCssScope();
            foreach (string piece in SplitTopLevel(body, ';'))
            {
                int colon = piece.IndexOf(':');
                if (colon <= 0) continue;
                string name = piece.Substring(0, colon).Trim();
                string value = piece.Substring(colon + 1).Trim();
                if (name.Length == 0 || value.Length == 0) continue;
                if (!name.StartsWith("--", StringComparison.Ordinal)) name = name.ToLowerInvariant();
                int bang = value.LastIndexOf('!');
                bool important = bang >= 0 && value.Substring(bang + 1).Trim()
                    .Equals("important", StringComparison.OrdinalIgnoreCase);
                if (important) value = value.Substring(0, bang).TrimEnd();
                if (value.Length == 0) continue;
                result.Set(name, new DmNoteCssDeclaration(value, important, order++));
            }
            return result.Decls;
        }

        // Compute before expanding functional selectors: :where contributes zero, and every
        // alternative in :is has the specificity of its most specific argument.
        private static (int Ids, int Classes, int Types) SelectorSpecificity(string selector, int depth = 0)
        {
            int ids = 0, classes = 0, types = 0;
            for (int i = 0; i < selector.Length; i++)
            {
                char c = selector[i];
                if (c == '[')
                {
                    classes++;
                    int close = selector.IndexOf(']', i + 1);
                    if (close < 0) break;
                    i = close;
                    continue;
                }
                bool pseudo = c == ':';
                bool element = pseudo && i + 1 < selector.Length && selector[i + 1] == ':';
                if (element) i++;
                if (!pseudo && c != '.' && c != '#' && !char.IsLetter(c)) continue;
                int start = char.IsLetter(c) ? i : i + 1;
                int end = start;
                while (end < selector.Length && (char.IsLetterOrDigit(selector[end])
                    || selector[end] == '-' || selector[end] == '_')) end++;
                if (pseudo && end < selector.Length && selector[end] == '(')
                {
                    int close = MatchParen(selector, end);
                    if (close < 0) break;
                    if (depth < 6 && !string.Equals(selector.Substring(start, end - start), "where", StringComparison.OrdinalIgnoreCase))
                    {
                        (int Ids, int Classes, int Types) max = default;
                        foreach (string part in SplitTopLevel(selector.Substring(end + 1, close - end - 1), ','))
                        {
                            var specificity = SelectorSpecificity(part, depth + 1);
                            if (specificity.CompareTo(max) > 0) max = specificity;
                        }
                        ids += max.Ids;
                        classes += max.Classes;
                        types += max.Types;
                    }
                    i = close;
                    continue;
                }
                if (c == '#') ids++;
                else if (element || char.IsLetter(c) || (pseudo && selector.Substring(start, end - start) == "before")) types++;
                else classes++;
                i = end - 1;
            }
            return (ids, classes, types);
        }

        internal static IEnumerable<string> SplitTopLevel(string s, char sep)
        {
            int depth = 0;
            var sb = new StringBuilder();
            foreach (char c in s)
            {
                if (c == '(' || c == '[') depth++;
                else if (c == ')' || c == ']') depth--;
                if (depth == 0 && (c == sep || (sep == ' ' && char.IsWhiteSpace(c))))
                {
                    if (sb.Length != 0) yield return sb.ToString();
                    sb.Clear();
                    continue;
                }
                sb.Append(c);
            }
            if (sb.Length > 0) yield return sb.ToString();
        }

        /// <summary>Flatten a selector list, expanding :where()/:is() into their alternatives.
        /// 展开选择器列表，把 :where()/:is() 拆成各自的分支。</summary>
        private static bool TryExpandSelectorList(string list, out List<string> expandedSelectors)
        {
            if (HasTooManySelectorSeparators(list))
            {
                expandedSelectors = null;
                return false;
            }
            var current = new List<string>();
            foreach (string part in SplitTopLevel(list, ','))
            {
                if (current.Count == MaxExpandedSelectorsPerRule)
                {
                    expandedSelectors = null;
                    return false;
                }
                current.Add(part.Trim());
            }

            // Expand positive alternatives only. Leave :not() attached to its branch so the
            // matcher cannot mistake an exclusion for an unconditional rule.
            for (int pass = 0; pass < 6 && current.Count > 0; pass++)
            {
                var next = new List<string>();
                bool changed = false;
                foreach (string sel in current)
                {
                    bool expanded = false;
                    int open = sel.IndexOf(':');
                    while (open >= 0 && open + 1 < sel.Length)
                    {
                        int nameStart = open + 1;
                        int paren = sel.IndexOf('(', nameStart);
                        if (paren < 0) break;
                        string fn = sel.Substring(nameStart, paren - nameStart).Trim().ToLowerInvariant();
                        int close = MatchParen(sel, paren);
                        if (close < 0) break;
                        string args = sel.Substring(paren + 1, close - paren - 1);
                        if (fn != "is" && fn != "where") { open = sel.IndexOf(':', close); continue; }
                        var alts = new List<string>();
                        foreach (string a in SplitTopLevel(args, ',')) alts.Add(a.Trim());
                        if (alts.Count > MaxExpandedSelectorsPerRule - next.Count)
                        {
                            expandedSelectors = null;
                            return false;
                        }
                        expanded = true;
                        foreach (string a in alts)
                            next.Add(sel.Substring(0, open) + a + sel.Substring(close + 1));
                        break;
                    }
                    if (!expanded)
                    {
                        if (next.Count == MaxExpandedSelectorsPerRule)
                        {
                            expandedSelectors = null;
                            return false;
                        }
                        next.Add(sel);
                    }
                    changed |= expanded;
                }
                current = next;
                if (!changed) break;
            }
            expandedSelectors = current;
            return true;
        }

        private static bool HasTooManySelectorSeparators(string selector)
        {
            int separators = 0;
            for (int i = 0; i < selector.Length; i++)
                if (selector[i] == ',' && ++separators >= MaxExpandedSelectorsPerRule)
                    return true;
            return false;
        }

        private static int MatchParen(string s, int open)
        {
            int depth = 0;
            for (int i = open; i < s.Length; i++)
            {
                if (s[i] == '(') depth++;
                else if (s[i] == ')') { depth--; if (depth == 0) return i; }
            }
            return -1;
        }

        /// <summary>Decompose one compound selector. Returns false when it carries nothing this
        /// importer can act on (hover/focus/nth-child, ::after, compound classes, …). 分解单条复合
        /// 选择器；不含本导入器可响应的部分时返回 false。</summary>
        private static bool DescribeSelector(string sel, DmNoteCssRule rule, DmNoteCssTheme theme)
        {
            sel = sel.Trim();
            if (sel.Length == 0) return false;
            if (sel.IndexOf(":not(", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                AddWarning(theme, string.Format(JipperKeyViewer.KeyViewer.Util.I18n.Tr("dmnote_css_negation"), sel));
                return false;
            }
            if (sel.IndexOf(">", StringComparison.Ordinal) >= 0) return false;

            int nonCounterClassTokens = 0;
            foreach (string token in SplitSelectorTokens(sel))
            {
                string t = token;
                if (t.EndsWith("::before", StringComparison.OrdinalIgnoreCase))
                {
                    rule.Before = true;
                    t = t.Substring(0, t.Length - 8);
                }
                else if (t.EndsWith(":before", StringComparison.OrdinalIgnoreCase))
                {
                    rule.Before = true;
                    t = t.Substring(0, t.Length - 7);
                }
                else if (t.IndexOf("::", StringComparison.Ordinal) >= 0
                      || t.IndexOf(":hover", StringComparison.OrdinalIgnoreCase) >= 0
                      || t.IndexOf(":focus", StringComparison.OrdinalIgnoreCase) >= 0
                      || t.IndexOf(":active", StringComparison.OrdinalIgnoreCase) >= 0
                      || t.IndexOf(":nth-", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    return false;   // pseudo-states/animation steps are not importable
                }

                foreach (string attr in ExtractAttributes(t))
                {
                    // The yielded text is the WHOLE attribute (`data-state="inactive"`), not its
                    // name — comparing it to "data-state" never matches, which silently dropped
                    // every [data-state] rule and made idle and active render identically.
                    // 吐出的文本是**整个属性**（data-state="inactive"）而非属性名——拿它与
                    // "data-state" 比较永远不相等，于是每条 [data-state] 规则都被静默丢弃，
                    // 常态与按下被渲染成完全相同的样子。
                    int eq = attr.IndexOf('=');
                    string attrName = (eq < 0 ? attr : attr.Substring(0, eq)).Trim();
                    string attrValue = eq < 0 ? null : Unquote(attr.Substring(eq + 1));
                    if (attrName.Equals("data-state", StringComparison.OrdinalIgnoreCase))
                    {
                        if (attrValue != null)
                        {
                            if (rule.State != null && !string.Equals(rule.State, attrValue, StringComparison.Ordinal))
                                return false;
                            rule.State = attrValue;
                        }
                        rule.KeyElement = true;
                    }
                    else if (attrName.Equals("data-key-element", StringComparison.OrdinalIgnoreCase))
                    {
                        if (attrValue != null && !string.Equals(attrValue, "true", StringComparison.Ordinal))
                        {
                            AddWarning(theme, string.Format(JipperKeyViewer.KeyViewer.Util.I18n.Tr("dmnote_css_selector_unsupported"), sel));
                            return false;
                        }
                        rule.KeyElement = true;
                    }
                    else if (attrName.Equals("data-key-label", StringComparison.OrdinalIgnoreCase))
                    {
                        if (attrValue != null && attrValue.Length != 0)
                        {
                            AddWarning(theme, string.Format(JipperKeyViewer.KeyViewer.Util.I18n.Tr("dmnote_css_selector_unsupported"), sel));
                            return false;
                        }
                        rule.Label = true;
                    }
                    // DmNote's counter state axis. Recorded into its OWN field, never straight into
                    // `State`: `rule.Counter` is only set below, from the class list, so at this
                    // point we cannot yet know whether this attribute describes a counter or a
                    // stray key. Writing it to `State` here would leak a counter state onto the
                    // key axis (and vice versa) for any selector carrying both attributes.
                    // DmNote 的计数状态轴。记进**自己的**字段，绝不直接写 `State`：`rule.Counter`
                    // 只在下方由类名表设定，此处尚无法判断该属性描述的是计数还是按键。就地写进
                    // `State` 会让任何同时带两个属性的选择器把计数状态泄漏到按键轴上（反之亦然）。
                    else if (attrName.Equals("data-counter-state", StringComparison.OrdinalIgnoreCase))
                    {
                        if (attrValue != null)
                        {
                            if (rule.CounterState != null
                                && !string.Equals(rule.CounterState, attrValue, StringComparison.Ordinal))
                                return false;
                            rule.CounterState = attrValue;
                        }
                    }
                    else if (attrName.Equals("data-counter-emphasis", StringComparison.OrdinalIgnoreCase))
                        rule.Emphasis = attrValue;
                    else
                    {
                        AddWarning(theme, string.Format(JipperKeyViewer.KeyViewer.Util.I18n.Tr("dmnote_css_selector_unsupported"), sel));
                        return false;
                    }
                }
                // A compound class in ONE token (`.blue.special`) means AND: the element must carry
                // both classes. This importer keys every class effect by a single class name, so it
                // can only express OR — flattening the pair into two independent class scopes would
                // paint nodes carrying EITHER class, i.e. silently style nodes the selector never
                // matched. The official docs use exactly this form as their top-priority example
                // (`.blue.special[data-state='active']`), so it does occur in the wild. Dropping the
                // rule is the honest outcome: the style is visibly missing rather than misapplied.
                // FALSE-POSITIVE CHECK: `:is()`/`:where()` are expanded into separate selectors
                // BEFORE this runs, so each resulting token carries at most one class. A token with
                // several classes is therefore always a real compound selector, never an artefact.
                // 一个 token 内的复合类（`.blue.special`）意为 AND：元素须**同时**带两个类。本导入器
                // 的类效果以单个类名为键，只能表达 OR——把这一对摊成两个独立类作用域，会给「带其中
                // 任一」的节点上色，即静默地作用到选择器从未匹配的节点上。官方文档的**最高优先级示例**
                // 正是这种写法（`.blue.special[data-state='active']`），故现实中确实会出现。丢弃该规则
                // 才是诚实的结果：样式明显缺失，而不是被错误套用。
                // 误判检查：`:is()`/`:where()` 在此**之前**已展开为独立选择器，故每个 token 至多带一个
                // 类；token 出现多个类必然是真正的复合选择器，不会是展开的产物。
                var tokenClasses = new List<string>();
                foreach (string cls in ExtractClasses(t)) tokenClasses.Add(cls);
                if (tokenClasses.Count > 1)
                {
                    AddWarning(theme, "css: compound class selector ignored (" + t.Trim() + ")");
                    return false;
                }
                if (tokenClasses.Exists(cls => !cls.Equals("counter", StringComparison.Ordinal))
                    && ++nonCounterClassTokens > 1)
                {
                    AddWarning(theme, "css: descendant class selector ignored (" + sel + ")");
                    return false;
                }
                foreach (string cls in tokenClasses) rule.Classes.Add(cls);
            }
            // A rule carrying no class and no state and no counter/emphasis cannot be attributed to
            // any node, and applying it everywhere would colour unrelated layouts. `CounterState`
            // counts as attribution on its own: the official "State-based Styling" table documents
            // the bare `[data-counter-state="…"]` form (no `.counter` class).
            // 既无类、无状态、也非 counter/emphasis 的规则无法归属到任何节点；全局套用会给无关
            // 布局上色。`CounterState` 本身即构成归属：官方「基于状态的样式」表就记有无 `.counter`
            // 类的裸 `[data-counter-state="…"]` 写法。
            if (!rule.KeyElement && !rule.Label && rule.State == null && rule.CounterState == null
                && rule.Classes.Count == 0 && !rule.Counter && rule.Emphasis == null)
                return false;
            foreach (string cls in rule.Classes)
                if (cls.Equals("counter", StringComparison.Ordinal)) rule.Counter = true;
            // Now that the owner is known, fold the counter axis into the one state slot the merge
            // reads. Doing it HERE and not at the attribute site is the whole point: a selector may
            // carry both `[data-state]` and `[data-counter-state]` (e.g. `[data-state="active"]
            // .counter[...]`), and the counter scope must be decided by the counter axis.
            // 归属已明，才把计数状态轴并入合并读取的那唯一状态槽。**在此处**而非属性处归并正是
            // 关键：选择器可能同时带 `[data-state]` 与 `[data-counter-state]`（如
            // `[data-state="active"] .counter[...]`），计数作用域必须由计数轴决定。
            if (rule.CounterState != null)
            {
                // In DmNote's rendered markup the key and its counter use the same active signal.
                // Keep both constraints when they agree, and reject an impossible combination
                // instead of letting the counter state overwrite the parent key state.
                if (rule.State != null && !string.Equals(rule.State, rule.CounterState, StringComparison.Ordinal))
                    return false;
                rule.Counter = true;
                rule.State = rule.CounterState;
            }
            // `data-counter-emphasis` is the same kind of attribution as the state axis: DmNote
            // only ever writes it on counters, and the official state-based table spells it with
            // no `.counter` class. Without this fold such a rule has no class, no state and is not
            // a counter rule, so it falls through to the SHARED scope at the bottom of Apply —
            // i.e. an emphasis rule would silently repaint EVERY node's base colours, which is
            // worse than being dropped. The VALUE keeps its own meaning ("false"/"0"/"no"/"off"
            // mean the variant is OFF), resolved in the counter branch.
            // `data-counter-emphasis` 与状态轴同属归属信息：DmNote 只把它写在计数器上，官方
            // 「基于状态的样式」表也不带 `.counter` 类。缺了这一步，规则既无类也无状态、又不是
            // 计数规则，于是落到 Apply 末尾的**共享**作用域——即强调规则会静默重绘**每个**节点的
            // 基色，比被丢弃更糟。属性**值**仍保留自己的语义（"false"/"0"/"no"/"off" 表示该
            // 变体关闭），由计数分支解析。
            if (rule.Emphasis != null) rule.Counter = true;
            return true;
        }

        private static IEnumerable<string> ExtractAttributes(string token)
        {
            int i = 0;
            while ((i = token.IndexOf('[', i)) >= 0)
            {
                int close = token.IndexOf(']', i);
                if (close < 0) yield break;
                yield return token.Substring(i + 1, close - i - 1).Trim();
                i = close + 1;
            }
        }

        private static IEnumerable<string> SplitSelectorTokens(string selector)
        {
            int start = 0;
            int attributeDepth = 0;
            char quote = '\0';
            bool escaped = false;
            for (int i = 0; i < selector.Length; i++)
            {
                char c = selector[i];
                if (escaped)
                {
                    escaped = false;
                    continue;
                }
                if (c == '\\')
                {
                    escaped = true;
                    continue;
                }
                if (quote != '\0')
                {
                    if (c == quote) quote = '\0';
                    continue;
                }
                if (attributeDepth > 0 && (c == '\'' || c == '"'))
                {
                    quote = c;
                    continue;
                }
                if (c == '[') attributeDepth++;
                else if (c == ']' && attributeDepth > 0) attributeDepth--;
                else if (char.IsWhiteSpace(c) && attributeDepth == 0)
                {
                    if (i > start) yield return selector.Substring(start, i - start);
                    start = i + 1;
                }
            }
            if (start < selector.Length) yield return selector.Substring(start);
        }

        private static IEnumerable<string> ExtractClasses(string token)
        {
            int i = 0;
            while ((i = token.IndexOf('.', i)) >= 0)
            {
                int j = i + 1;
                while (j < token.Length && (char.IsLetterOrDigit(token[j]) || token[j] == '-' || token[j] == '_')) j++;
                if (j > i + 1) yield return token.Substring(i + 1, j - i - 1);
                i = j;
            }
        }

        private static string Unquote(string s)
        {
            s = s.Trim();
            if (s.Length >= 2 && ((s[0] == '"' && s[s.Length - 1] == '"') || (s[0] == '\'' && s[s.Length - 1] == '\'')))
                return s.Substring(1, s.Length - 2);
            return s;
        }

        // ---------- cascade / 层叠 ----------

        private static void Apply(DmNoteCssRule rule, DmNoteCssTheme theme)
        {
            // ::before rules only ever carry mask-image / logo colour; the glyph itself.
            // ::before 规则只承载 mask-image / logo 颜色，即图形本身。
            if (rule.Before)
            {
                foreach (string cls in rule.Classes)
                {
                    if (rule.Decls.TryGetValue("mask-image", out var uri))
                    {
                        theme.IconMasks.Set(cls, new DmNoteCssDeclaration(uri.Value, uri.Important, uri.Order, rule.Specificity));
                        theme.IconSvg[cls] = theme.IconMasks.Decls[cls].Value;
                    }
                    if (rule.Decls.TryGetValue("--logo-color", out var logo)) theme.LogoColor[cls] = logo.Value;
                }
                return;
            }

            if (rule.Counter)
            {
                // An explicit `data-counter-emphasis="false"` must not read as "emphasised": the
                // attribute's VALUE is the toggle, not its mere presence. DmNote themes write
                // ="false"/="0" to turn the variant OFF; the old emptiness-only test made every
                // spelled-out false value switch emphasis ON.
                // 显式的 `data-counter-emphasis="false"` 不能读成「强调」：属性的**值**才是开关，
                // 而不是它的存在。DmNote 主题会写 ="false"/="0" 来关闭该变体；旧的「非空即真」
                // 判定让每一个写明 false 的值都变成了开启强调。
                string emphasisRaw = (rule.Emphasis ?? "").Trim();
                bool emphasizedFalse = emphasisRaw.Equals("false", StringComparison.OrdinalIgnoreCase)
                    || emphasisRaw == "0"
                    || emphasisRaw.Equals("no", StringComparison.OrdinalIgnoreCase)
                    || emphasisRaw.Equals("off", StringComparison.OrdinalIgnoreCase);
                bool emphasis = emphasisRaw.Length > 0 && !emphasizedFalse;
                bool classScoped = false;
                foreach (string cls in rule.Classes)
                {
                    if (cls.Equals("counter", StringComparison.Ordinal)) continue;
                    classScoped = true;
                    if (!theme.ClassCounters.TryGetValue(cls, out var owner))
                        theme.ClassCounters[cls] = owner = new DmNoteCounterCss();
                    MergeCounter(owner, rule, emphasis);
                }
                if (!classScoped) MergeCounter(theme, rule, emphasis);
                return;
            }
            if (rule.Classes.Count > 0)
            {
                // `[data-state] .clear` carries BOTH a state and a class: it is still class-scoped,
                // and the state still decides which of the two class scopes it lands in.
                // `[data-state] .clear` 同时带状态与类：仍属类作用域，而状态决定进入两个类作用域
                // 中的哪一个。
                foreach (string cls in rule.Classes)
                {
                    if (cls.Equals("counter", StringComparison.Ordinal)) continue;
                    Merge(ClassScope(theme.ClassIdle, cls), rule, "inactive");
                    Merge(ClassScope(theme.ClassActive, cls), rule, "active");
                }
                return;
            }
            Merge(theme.Idle, rule, "inactive");
            Merge(theme.Active, rule, "active");
        }

        private static DmNoteCssScope ClassScope(Dictionary<string, DmNoteCssScope> map, string cls)
        {
            if (!map.TryGetValue(cls, out DmNoteCssScope scope)) { scope = new DmNoteCssScope(); map[cls] = scope; }
            return scope;
        }

        private static void MergeCounter(DmNoteCounterCss theme, DmNoteCssRule rule, bool emphasis)
        {
            Merge(emphasis ? theme.CounterEmphasisIdle : theme.CounterIdle, rule, "inactive");
            Merge(emphasis ? theme.CounterEmphasisActive : theme.CounterActive, rule, "active");
        }

        /// <summary>Apply a rule to one state scope. A rule carrying a state reaches ONLY that
        /// state; a state-less rule (a shared block) reaches both. Later rules win, which is also
        /// what CSS does for equal specificity — so source order alone decides the conflict.
        /// 把规则应用到某个状态作用域。带状态的规则**只**进入该状态，无状态的共享块进入两个；
        /// 后者胜出，这也正是 CSS 同优先级下的行为——故冲突只由源码顺序决定。
        /// </summary>
        private static void Merge(DmNoteCssScope scope, DmNoteCssRule rule, string targetState)
        {
            if (rule.State != null
                && !string.Equals(rule.State, targetState, StringComparison.Ordinal)) return;
            foreach (var kv in rule.Decls)
            {
                var decl = kv.Value;
                string property = rule.Label ? "label:" + kv.Key : kv.Key;
                scope.Set(property, new DmNoteCssDeclaration(decl.Value, decl.Important, decl.Order, rule.Specificity));
            }
        }

        // ---------- var() resolution / var() 解析 ----------

        internal static string ResolveVars(string value, Dictionary<string, DmNoteCssDeclaration> vars, int depth, bool label)
        {
            if (depth > 8 || value.IndexOf("var(", StringComparison.OrdinalIgnoreCase) < 0) return value;
            var sb = new StringBuilder();
            int i = 0;
            while (i < value.Length)
            {
                int open = value.IndexOf("var(", i, StringComparison.OrdinalIgnoreCase);
                if (open < 0) { sb.Append(value, i, value.Length - i); break; }
                sb.Append(value, i, open - i);
                int close = MatchParen(value, open + 3);
                if (close < 0) { sb.Append(value, open, value.Length - open); break; }
                var parts = new List<string>(SplitTopLevel(value.Substring(open + 4, close - open - 4), ','));
                string name = parts.Count > 0 ? parts[0].Trim() : "";
                string fallback = parts.Count > 1 ? parts[1].Trim() : null;
                bool local = label && vars.ContainsKey("label:" + name);
                if (vars.TryGetValue(local ? "label:" + name : name, out var sub))
                    sb.Append(ResolveVars(sub.Value, vars, depth + 1, local));
                else if (!string.IsNullOrEmpty(fallback))
                    sb.Append(ResolveVars(fallback, vars, depth + 1, label));
                // An unresolvable var() with no fallback resolves to nothing, which is what CSS
                // says too; the caller then sees an empty value and leaves its default alone.
                // 无后备且无法解析的 var() 解析为空，CSS 亦然；调用方随后看到空值，保持默认不变。
                i = close + 1;
            }
            return sb.ToString();
        }

        // ---------- colour / length helpers / 颜色与长度辅助 ----------

        /// <summary>Parse a CSS colour into the mod's float[4] RGBA. Returns null when the value is
        /// not a colour this importer understands (currentColor, a var() that did not resolve, …).
        /// 解析 CSS 颜色为 float[4] RGBA；无法识别时返回 null。</summary>
        public static float[] ParseColor(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            string v = value.Trim().ToLowerInvariant();
            if (v == "transparent") return new float[] { 0f, 0f, 0f, 0f };
            if (v.StartsWith("#", StringComparison.Ordinal))
            {
                string h = v.Substring(1);
                if (h.Length == 3 || h.Length == 4)
                {
                    var c = new float[4];
                    for (int i = 0; i < h.Length; i++)
                    {
                        if (!Hex(h[i], out int nib)) return null;
                        c[i] = nib / 15f;
                    }
                    c[3] = h.Length == 4 ? c[3] : 1f;
                    return c;
                }
                if (h.Length == 6 || h.Length == 8)
                {
                    var c = new float[4];
                    c[3] = 1f;
                    // A 6-digit hex carries no alpha: read THREE bytes, not four. The previous
                    // branch let both lengths through one `for (i < 4)` loop, so at i==3 it indexed
                    // h[6]/h[7] of a 6-char string and threw IndexOutOfRangeException. 6-digit hex
                    // is by far the most common CSS colour form, and this runs in the MAPPING layer
                    // — outside Parse's try/catch — so one ordinary colour aborted the whole preset
                    // import with "file is invalid".
                    // 6 位十六进制不带 alpha：**只读三个字节**。此前两种长度共用一个 `i < 4` 循环，
                    // i==3 时索引了 6 字符串的 h[6]/h[7] 并抛 IndexOutOfRangeException。6 位十六
                    // 十六进制是最常见的 CSS 颜色写法，且这里位于**映射层**——不在 Parse 的
                    // try/catch 内——于是一个普通颜色就让整份预设导入失败。
                    int bytes = h.Length / 2;
                    for (int i = 0; i < bytes; i++)
                    {
                        if (!Hex(h[i * 2], out int hi) || !Hex(h[i * 2 + 1], out int lo)) return null;
                        c[i] = (hi * 16 + lo) / 255f;
                    }
                    return c;
                }
                return null;
            }
            if (v.StartsWith("rgb", StringComparison.Ordinal) && v.Contains("("))
            {
                int open = v.IndexOf('('), close = v.IndexOf(')', open + 1);
                if (close < 0) return null;
                string channels = v.Substring(open + 1, close - open - 1);
                var parts = new List<string>(SplitTopLevel(channels, ','));
                if (parts.Count == 1)
                {
                    parts = new List<string>(SplitTopLevel(channels.Replace("/", " / "), ' '));
                    if (parts.Count == 5 && parts[3] == "/") parts.RemoveAt(3);
                    else if (parts.Count != 3) return null;
                }
                if (parts.Count != 3 && parts.Count != 4) return null;
                var c = new float[4];
                for (int i = 0; i < 3; i++)
                {
                    string p = parts[i].Trim();
                    bool pct = p.EndsWith("%", StringComparison.Ordinal);
                    if (pct) p = p.Substring(0, p.Length - 1);
                    if (!float.TryParse(p, NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                        || float.IsNaN(f) || float.IsInfinity(f)) return null;
                    c[i] = Math.Max(0f, Math.Min(1f, pct ? f / 100f : f / 255f));
                }
                c[3] = 1f;
                if (parts.Count >= 4)
                {
                    string a = parts[3].Trim();
                    bool pct = a.EndsWith("%", StringComparison.Ordinal);
                    if (pct) a = a.Substring(0, a.Length - 1);
                    if (!float.TryParse(a, NumberStyles.Float, CultureInfo.InvariantCulture, out float af)
                        || float.IsNaN(af) || float.IsInfinity(af)) return null;
                    c[3] = Math.Max(0f, Math.Min(1f, pct ? af / 100f : af));
                }
                return c;
            }
            switch (v)
            {
                case "black": return ParseColor("#000");
                case "silver": return ParseColor("#c0c0c0");
                case "gray": case "grey": return ParseColor("#808080");
                case "white": return ParseColor("#fff");
                case "maroon": return ParseColor("#800000");
                case "red": return ParseColor("#f00");
                case "purple": return ParseColor("#800080");
                case "fuchsia": case "magenta": return ParseColor("#f0f");
                case "green": return ParseColor("#008000");
                case "lime": return ParseColor("#0f0");
                case "olive": return ParseColor("#808000");
                case "yellow": return ParseColor("#ff0");
                case "navy": return ParseColor("#000080");
                case "blue": return ParseColor("#00f");
                case "teal": return ParseColor("#008080");
                case "aqua": case "cyan": return ParseColor("#0ff");
                default: return null;
            }
        }

        private static bool Hex(char c, out int v)
        {
            if (c >= '0' && c <= '9') { v = c - '0'; return true; }
            if (c >= 'a' && c <= 'f') { v = c - 'a' + 10; return true; }
            if (c >= 'A' && c <= 'F') { v = c - 'A' + 10; return true; }
            v = 0; return false;
        }

        /// <summary>Leading length in px. / 取开头的 px 长度。</summary>
        public static float ParsePx(string value, float fallback = float.NaN)
        {
            if (string.IsNullOrWhiteSpace(value)) return fallback;
            int i = 0;
            while (i < value.Length && (char.IsDigit(value[i]) || value[i] == '.' || value[i] == '-' || value[i] == '+')) i++;
            if (i == 0) return fallback;
            return float.TryParse(value.Substring(0, i), NumberStyles.Float, CultureInfo.InvariantCulture, out float f)
                ? f : fallback;
        }

        /// <summary>Scale factor out of `transform: scale(n)` (uniform only). / 从 transform 取 scale。</summary>
        public static float ParseScale(string transform)
        {
            if (string.IsNullOrWhiteSpace(transform)) return float.NaN;
            int i = transform.IndexOf("scale", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return float.NaN;
            i = transform.IndexOf('(', i);
            if (i < 0) return float.NaN;
            int close = MatchParen(transform, i);
            if (close < 0) return float.NaN;
            var parts = new List<string>(SplitTopLevel(transform.Substring(i + 1, close - i - 1), ','));
            if (parts.Count == 0) return float.NaN;
            return float.TryParse(parts[0].Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out float s)
                ? s : float.NaN;
        }

        /// <summary>First NON-inset shadow as (color, blur, yOffset). box-shadow is
        /// comma-separated, and an `inset` shadow has no drop-shadow meaning here.
        /// 取第一个**非** inset 阴影：(颜色, 模糊, y 偏移)。box-shadow 逗号分隔，而 inset 阴影在此
        /// 没有投影含义。
        /// </summary>
        public static bool TryParseDropShadow(string value, out float[] color, out float blur, out float offsetY)
        {
            color = null; blur = float.NaN; offsetY = float.NaN;
            if (string.IsNullOrWhiteSpace(value)) return false;
            foreach (string layer in SplitTopLevel(value, ','))
            {
                string s = layer.Trim();
                if (s.Length == 0 || s.StartsWith("inset", StringComparison.OrdinalIgnoreCase)) continue;
                // The colour is the last rgb()/hex token; the leading tokens are lengths.
                int paren = s.IndexOf('(');
                int rgbStart = s.LastIndexOf("rgb", StringComparison.OrdinalIgnoreCase);
                // The lengths are whatever precedes the COLOUR, and the colour starts either at
                // an `rgb(` or at the `#`. Testing `paren < rgbStart` only worked for the rgb form:
                // with a hex literal rgbStart is -1, so the condition is never true and the prefix
                // was cut at Substring(0, -1) — ArgumentOutOfRangeException, thrown from the mapping
                // layer, so a plain `box-shadow: 0 10px 22px #000` failed the entire import.
                // 长度部分就是颜色之前的内容，而颜色要么从 `rgb(` 开始、要么从 `#` 开始。此前只用
                // `paren < rgbStart` 判断，对 rgb 形式有效；十六进制字面量时 rgbStart 为 -1，条件
                // 永不成立，于是前缀被切成 Substring(0, -1)——ArgumentOutOfRangeException，且抛在
                // 映射层，于是一句普通的 `box-shadow: 0 10px 22px #000` 就让整份导入失败。
                int colorStart = rgbStart >= 0 ? rgbStart : s.IndexOf('#');
                if (rgbStart < 0)
                {
                    // No rgb()/hex either: the colour may be a NAMED one (`box-shadow: 0 6px 18px
                    // black`), which ParseColor understands — the border parser already relies on
                    // that. Take the LAST space-separated token as the colour candidate and treat
                    // whatever precedes it as the lengths; a non-colour token fails ParseColor and
                    // the layer is skipped exactly as before, so nothing new is accepted by
                    // accident. The old code only looked for `rgb(`/`#` and silently dropped the
                    // glow for every named-colour theme.
                    // 连 rgb()/十六进制都没有：颜色可能是**命名色**（`box-shadow: 0 6px 18px
                    // black`），ParseColor 认识它——边框解析早已依赖这一点。取最后一个空格分隔
                    // 的 token 作为颜色候选，其余前缀当作长度；非颜色 token 会让 ParseColor 失败，
                    // 该层照旧被跳过，因此不会意外接受任何新东西。旧代码只找 `rgb(`/`#`，所有
                    // 命名色主题的光效都被静默丢掉。
                    int lastSpace = s.LastIndexOf(' ');
                    if (lastSpace <= 0) continue;
                    color = ParseColor(s.Substring(lastSpace + 1).Trim());
                    if (color == null) continue;
                    colorStart = lastSpace;
                }
                else
                {
                    int close = MatchParen(s, rgbStart);
                    if (close < 0) continue;
                    color = ParseColor(s.Substring(rgbStart, close - rgbStart + 1));
                    if (color == null) continue;
                }
                string lengths = s.Substring(0, paren >= 0 && paren < colorStart ? paren : colorStart);
                var lens = new List<string>(SplitTopLevel(lengths.Trim(), ' '));
                // box-shadow length order is <offset-x> <offset-y> <blur> <spread> — four slots,
                // not two. Reading lens[0] as y and lens[1] as blur took the 10px y offset of
                // `0 10px 22px` as the blur radius, halving the glow on every imported key.
                // box-shadow 的长度顺序是 <偏移x> <偏移y> <模糊> <扩散>——四档而非两档。把
                // lens[0] 当 y、lens[1] 当 blur，会把 `0 10px 22px` 的 10px 偏移当成模糊半径，
                // 使每个导入按键的光效减半。
                offsetY = lens.Count > 1 ? ParsePx(lens[1]) : float.NaN;
                blur = lens.Count > 2 ? ParsePx(lens[2]) : float.NaN;
                return true;
            }
            return false;
        }

        /// <summary>Decode a supported image data URI into the file bytes to stage.</summary>
        public static byte[] ExtractDataUri(string url, out string extension)
        {
            extension = "svg";
            if (string.IsNullOrWhiteSpace(url)) return null;
            string s = url.Trim();
            int a = s.IndexOf("url(", StringComparison.OrdinalIgnoreCase);
            if (a < 0) return null;
            int open = s.IndexOf('(', a);
            int close = MatchParen(s, open);
            if (close < 0) return null;
            s = Unquote(s.Substring(open + 1, close - open - 1));
            if (!s.StartsWith("data:", StringComparison.OrdinalIgnoreCase)) return null;
            int comma = s.IndexOf(',');
            if (comma < 0) return null;
            string[] meta = s.Substring(5, comma - 5).Trim().ToLowerInvariant().Split(';');
            switch (meta[0])
            {
                case "image/svg+xml": extension = "svg"; break;
                case "image/png": extension = "png"; break;
                case "image/jpeg": extension = "jpg"; break;
                default: return null;
            }
            string payload = Uri.UnescapeDataString(s.Substring(comma + 1));
            if (Array.IndexOf(meta, "base64") >= 0)
            {
                try { return Convert.FromBase64String(payload); }
                catch (FormatException) { return null; }
            }
            return extension == "svg" ? Encoding.UTF8.GetBytes(payload) : null;
        }

        /// <summary>Resolve the stylesheet for a preset, in the order DM Note itself uses.
        ///
        /// DM Note's own import is TWO steps: load the JSON for the layout, then right-click the
        /// canvas and import a .css for THAT TAB. So a preset's own `customCSS.content` is never
        /// the theme the user ends up looking at — it is merely whatever stylesheet the author had
        /// loaded at save time, often from another machine's Downloads folder (`customCSS.path`
        /// pointed at C:\Users\user\Downloads\glassic.css in the preset on this machine). Trusting
        /// it first is how a preset imported as the wrong theme.
        ///
        /// Order: a same-base-name sibling .css, else the folder's only .css, else the embedded
        /// copy. That covers the two ways these folders are actually organised — `x.json` next to
        /// `x.css`, and one preset plus one theme under different names — while still falling back
        /// to the embedded copy for a preset shipped on its own.
        ///
        /// 按 DM Note 自身的两步导入顺序解析样式表。预设自带的 `customCSS.content` **不是**用户最终
        /// 看到的主题——它只是作者保存时碰巧加载的那份，常常来自另一台机器的下载目录。因此优先信任
        /// 外部 .css：先找同名兄弟文件，其次取该目录下唯一的 .css，最后才回退内嵌副本。
        /// </summary>
        public static string LoadCompanionCss(string presetPath, string embedded, out string source)
        {
            source = "embedded";
            try
            {
                string dir = Path.GetDirectoryName(presetPath);
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return embedded;
                string sameName = Path.Combine(dir, Path.GetFileNameWithoutExtension(presetPath) + ".css");
                if (File.Exists(sameName))
                {
                    string css = ReadCompanionCssFile(sameName);
                    source = "sibling: " + Path.GetFileName(sameName);
                    return css;
                }
                // Not a strict "only one" rule: skip the preset's own base name, and if exactly one
                // other .css is left take it. With several themes the choice is genuinely ambiguous,
                // so nothing is guessed.
                // 不是严格的「只有一个」规则：跳过预设自身的主文件名，若恰好还剩一个就采用它。
                // 有多个主题时选择确实有歧义，故不做猜测。
                var others = new List<string>();
                foreach (string f in Directory.GetFiles(dir, "*.css", SearchOption.TopDirectoryOnly))
                {
                    if (!string.Equals(Path.GetFileName(f), Path.GetFileName(sameName),
                            StringComparison.OrdinalIgnoreCase)) others.Add(f);
                }
                if (others.Count == 1)
                {
                    string css = ReadCompanionCssFile(others[0]);
                    source = "folder: " + Path.GetFileName(others[0]);
                    return css;
                }
                if (others.Count > 1) source = "ambiguous";
            }
            catch (InvalidDataException)
            {
                source = "oversized companion ignored; embedded fallback";
            }
            catch (Exception) { source = "unreadable"; }
            return embedded;
        }

        private static string ReadCompanionCssFile(string path)
        {
            using (var reader = new StreamReader(path, Encoding.UTF8, true))
            {
                var contents = new StringBuilder();
                var buffer = new char[8192];
                while (true)
                {
                    int remaining = MaxStylesheetCharacters + 1 - contents.Length;
                    int read = reader.Read(buffer, 0, Math.Min(buffer.Length, remaining));
                    if (read == 0) return contents.ToString();
                    contents.Append(buffer, 0, read);
                    if (contents.Length > MaxStylesheetCharacters)
                        throw new InvalidDataException("DmNote companion CSS exceeds the 1 Mi-character limit");
                }
            }
        }
    }
}
