// FreeMake custom layout runtime / FreeMake 自定义布局运行时
// Builds the overlay from ProfileData.CustomNodes instead of a fixed LayoutDesc. Every node
// carrying a binding (key nodes, KPS/Total panels, AND image nodes with a KeyBind) gets a
// runtime Key slot and participates in input / counting / rain; image nodes without a binding
// are pure decoration. Per-node state (count / colors / bindings / rain row) lives ON the
// FmNode, so list reordering from deletes can never scramble counts or colors across nodes.
// Rain: each node maps onto one of the three global parameter rows (speed / height / width /
// start-Y / shadow / outline) via RainRow, so every existing rain slider applies to custom
// nodes; the rain column anchors to the node's own rect.
// 以 ProfileData.CustomNodes 构建覆盖层而非固定 LayoutDesc。所有携带绑定的节点（按键、
// KPS/Total 面板、以及带 KeyBind 的图片节点）都获得运行时 Key 槽位并参与输入/计数/雨滴；
// 未绑定按键的图片节点为纯装饰。节点状态（计数/配色/绑定/雨滴排）内聚在 FmNode 上，删除
// 导致的列表序号位移绝不会让计数或配色串位。雨滴：每个节点经 RainRow 映射到全局三排参数
//（速度/高度/宽度/起始Y/阴影/描边），全部现有雨滴滑块对自定义节点生效；雨滴列锚定在节点
// 自身矩形上。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        /// <summary>Ghost-key press states for Custom nodes, keyed by node Id / 自定义节点鬼键按下态（按节点 Id）</summary>
        private readonly Dictionary<int, bool> customGhostStates = new Dictionary<int, bool>();
        private readonly Dictionary<FmNode, RectTransform> customImageRects = new Dictionary<FmNode, RectTransform>();
        private readonly Dictionary<FmNode, RawImage> customImageRaws = new Dictionary<FmNode, RawImage>();
        private readonly List<(FmNode Node, RawImage Raw, KvImagePlayback Playback)> animatedImages = new();
        private readonly Dictionary<FmNode, Image> customGlowImages = new Dictionary<FmNode, Image>();
        private Sprite customGlowSprite;
        private readonly HashSet<int> customVideoFallbackApplied = new HashSet<int>();

        /// <summary>Clear ghost-key edge state when the active document identity changes.
        /// Do not clear this on every overlay rebuild: holding a ghost key across a normal
        /// rebuild must not create a second synthetic press. / 文档身份变化时清理鬼键边沿状态。
        /// 普通覆盖层重建不能清理，否则按住鬼键跨重建会重复触发一次。 </summary>
        private void ResetCustomGhostStates() => customGhostStates.Clear();

        /// <summary>Shape-slot cursor for stat panels during a custom build — each panel gets
        /// its OWN slot (KeyIndex(-1/-2) collapsed them all onto one). /
        /// 自定义构建期间面板形状槽位游标——每块面板独占一槽（KeyIndex(-1/-2) 曾全部压成一槽）。</summary>
        private int customStatSlotCursor;

        // Per-GROUP press timestamps for grouped stat panels: a panel in group G shows the KPS
        // of G's keys only. Ungrouped panels keep the global PressTimes semantics. /
        // 按组的按压时间戳：G 组的面板只显示 G 组按键的 KPS。未分组面板保持全局语义。
        private readonly Dictionary<string, Queue<long>> customGroupPresses = new Dictionary<string, Queue<long>>();
        // Only groups with a visible KPS panel ever need a timestamp queue. Previously every
        // grouped key enqueued press times even when its group had no KPS panel (for example a
        // Total-only group), so that queue could grow for the whole session and was never drained.
        // 只有存在可见 KPS 面板的组才需要时间戳队列。此前 Total-only 组也会不断入队，而没有
        // 任何读取方排空，导致队列可在整个会话中持续增长。
        private readonly HashSet<string> customKpsGroups = new HashSet<string>(StringComparer.Ordinal);

        /// <summary>Append a press stamp to a group's queue. Ungrouped ("") is a no-op: the
        /// ungrouped panels read the already-drained GLOBAL PressTimes, so the "" bucket was
        /// enqueued into and never read — pure dead weight. /
        /// 向组队列追加按压时间戳。未分组（""）为空操作：未分组面板读取的是已排过的全局
        /// PressTimes，""桶入队后永不被读——纯死重。</summary>
        internal void EnqueueCustomGroupPress(string groupId, long timeMs)
        {
            string g = groupId ?? "";
            if (g.Length == 0 || !customKpsGroups.Contains(g)) return;
            if (!customGroupPresses.TryGetValue(g, out Queue<long> q))
                customGroupPresses[g] = q = new Queue<long>(64);
            while (q.Count > 0 && timeMs - q.Peek() > 1000) q.Dequeue();
            q.Enqueue(timeMs);
        }

        /// <summary>Group KPS right now: drains stale stamps, then counts. Ungrouped ("")
        /// mirrors the already-drained global PressTimes. / 组的当前 KPS：排掉过期戳后计数。
        /// 未分组（""）沿用调用方已排过的全局 PressTimes。</summary>
        private int CustomGroupKps(string groupId, long nowMs)
        {
            string g = groupId ?? "";
            if (g.Length == 0) return PressTimes != null ? PressTimes.Count : 0;
            if (!customGroupPresses.TryGetValue(g, out Queue<long> q)) return 0;
            while (q.Count > 0 && nowMs - q.Peek() > 1000) q.Dequeue();
            return q.Count;
        }

        /// <summary>Group total: sum of its counting keys' node counts. Ungrouped ("") is the
        /// global accumulated TotalCount. / 组总数：该组计入按键的节点计数之和。未分组（""）
        /// 为全局累计 TotalCount。</summary>
        private long CustomGroupTotal(string groupId)
        {
            string g = groupId ?? "";
            if (g.Length == 0) return Settings.Data.TotalCount;
            // Incremental, not a scan. This is called once per Total panel PER FRAME, and the scan
            // it replaced was a full CustomNodes walk with a string comparison per node — so P
            // panels cost O(P × N) node visits every frame. The two places a count changes are
            // RecordCustomPressCount (one press, incremental below) and RecalculateCustomTotalCount
            // (a structural/membership change, which invalidates and rebuilds). First use after a
            // rebuild builds lazily, so the table is always derived from the live document.
            // 增量维护而非扫描。该方法每帧被每块 Total 面板各调一次，而它取代的扫描是带每节点一次
            // 字符串比较的完整 CustomNodes 遍历——P 块面板即每帧 O(P × N) 次节点访问。计数变化的
            // 只有两处：RecordCustomPressCount（一次按压，下方增量）与 RecalculateCustomTotalCount
            // （结构/成员变化，令缓存失效并重建）。重建后的首次使用走惰性构建，故该表始终由
            // 实时文档推导而来。
            if (!groupTotalsValid || !ReferenceEquals(groupTotalsSource, Settings.Data)) RebuildGroupTotals();
            groupTotals.TryGetValue(g, out long cached);
            return cached;
        }

        private readonly Dictionary<string, long> groupTotals = new Dictionary<string, long>(StringComparer.Ordinal);
        private bool groupTotalsValid;
        /// <summary>The ProfileData instance the table was derived from. Keying validity on the
        /// document identity — not just on "did someone remember to call us" — makes the cache
        /// self-healing: any path that swaps Settings.Data (Profile switch, preset apply, .jkv
        /// import, DmNote import, a failed import's rollback) invalidates it automatically, even if
        /// that path never heard of this table. Without it, a missed invalidation would show a
        /// group total that silently disagrees with the document for the rest of the session.
        /// 该表所依据的 ProfileData 实例。以**文档身份**（而不只是「有没有人记得调我们」）作为
        /// 有效性判据，使缓存自愈：任何换掉 Settings.Data 的路径（切换配置、套用预设、.jkv
        /// 导入、DmNote 导入、导入失败的回滚）都会自动失效，即便那条路径根本不知道这张表的存在。
        /// 否则一次漏掉的失效会让某个组总数在**本次会话余下时间**里与文档静默不符。
        /// </summary>
        private ProfileData groupTotalsSource;

        private void BumpGroupTotal(string groupId)
        {
            if (string.IsNullOrEmpty(groupId) || !groupTotalsValid
                || !ReferenceEquals(groupTotalsSource, Settings.Data)) return;
            long current = groupTotals.TryGetValue(groupId, out long v) ? v : 0L;
            if (current < int.MaxValue) groupTotals[groupId] = current + 1;
        }

        /// <summary>Compute global and grouped totals in the same document pass. Stat panels
        /// consume counts; they cannot contribute their own. Ungrouped panels read the global sum.
        /// / 一次遍历计算全局和分组总数；统计面板只读计数，无组面板读取全局总数。</summary>
        private int RebuildGroupTotals()
        {
            groupTotalsValid = false;
            groupTotals.Clear();
            ProfileData source = Settings.Data;
            List<FmNode> nodes = source.CustomNodes;
            long total = 0L;
            if (nodes != null)
            {
                for (int i = 0; i < nodes.Count; i++)
                {
                    FmNode n = nodes[i];
                    if (!ContributesCustomTotal(n)) continue;
                    total += n.Count;
                    string g = n.GroupId;
                    if (string.IsNullOrEmpty(g)) continue;
                    long current = groupTotals.TryGetValue(g, out long v) ? v : 0L;
                    groupTotals[g] = Math.Min(int.MaxValue, current + n.Count);
                }
            }
            groupTotalsSource = source;
            groupTotalsValid = true;
            return (int)Math.Min(int.MaxValue, total);
        }

        private static bool ContributesCustomTotal(FmNode node)
            => node != null && node.CountInTotal && node.Count > 0
                && (node.NodeType == 0 || node.NodeType == 3) && CustomNodeHasKey(node);

        /// <summary>Recompute the global Custom Total from the node document. CountInTotal is a
        /// membership switch, so toggling it must reconcile existing node counts rather than
        /// leaving the old accumulator value behind. / 从节点文档重算 Custom 全局 Total。
        /// CountInTotal 是成员开关，切换时必须重算已有节点计数，不能留下旧累计值。 </summary>
        private void RecalculateCustomTotalCount()
        {
            Settings.Data.FixedLayoutTotalBeforeCustom ??= Settings.Data.TotalCount;
            Settings.Data.TotalCount = RebuildGroupTotals();
        }

        // Once a node saturates, its displayed totals must remain the sum of recorded counts.
        // KPS and input effects are handled independently of this accounting step.
        internal bool RecordCustomPressCount(FmNode node, ProfileData data)
        {
            int count = IncrementPressCount(node.Count);
            if (count == node.Count) return false;
            node.Count = count;
            if (node.CountInTotal)
            {
                data.TotalCount = IncrementPressCount(data.TotalCount);
                BumpGroupTotal(node.GroupId);
            }
            return true;
        }

        /// <summary>Write one custom stat panel with ITS OWN group's value. A panel in group G
        /// shows G's keys only; ungrouped panels mirror the global accumulator. / 把单个自定义
        /// 统计面板刷新为自己所属组的值。G 组的面板只显示 G 组按键，未分组面板镜像全局累计值。</summary>
        private void RefreshCustomStatKey(Key key)
        {
            if (key == null || key.CustomNode == null) return;
            string g = key.CustomNode.StatGroupId;
            if (key.CustomNode.NodeType == 1)
            {
                long now = Stopwatch != null ? Stopwatch.ElapsedMilliseconds : 0L;
                int kps = CustomGroupKps(g, now);
                key.LastShownStatKps = kps;
                SetKpsTotalDisplay(key, "KPS", FormatStatNumber(kps, key.CustomNode));
            }
            else if (key.CustomNode.NodeType == 2)
            {
                long total = CustomGroupTotal(g);
                key.LastShownTotal = total;
                SetKpsTotalDisplay(key, "Total", FormatStatNumber(total, key.CustomNode));
            }
        }

        /// <summary>Resolve the thousands-separator flag for one node: the node's override when
        /// it opted in, otherwise the global setting. Fixed-layout callers never come through
        /// here — they pass a null node and take the global. / 解析某节点的千分位开关：节点
        /// 已接管时用节点值，否则用全局设置。固定布局调用方不经过此处——传 null 节点即取全局。</summary>
        internal static bool NodeThousands(FmNode node)
        {
            return node != null && node.UseCustomCountFormat
                ? node.CountThousandsSeparator
                : Settings.Data.EnableCountFormatting;
        }

        /// <summary>Refresh every custom KPS/Total panel from its own group. / 按各自所属组
        /// 刷新全部自定义 KPS/Total 面板。</summary>
        private void RefreshCustomStatDisplays()
        {
            foreach (Key k in StatKeys(1)) RefreshCustomStatKey(k);
            foreach (Key k in StatKeys(2)) RefreshCustomStatKey(k);
            lastKps = PressTimes != null ? PressTimes.Count : 0;
            lastTotal = Settings.Data.TotalCount;
        }

        /// <summary>Keys with a live counter bounce animation / 正在进行计数器弹跳动画的按键</summary>
        private readonly List<Key> counterBounces = new List<Key>();

        /// <summary>Tick counter bounce animations: the value text scales up around its center
        /// with a cubic-bezier ease. / 计数器弹跳动画推进：数值文本绕中心以三次
        /// 贝塞尔缓动放大。</summary>
        private void TickCounterBounces()
        {
            for (int i = counterBounces.Count - 1; i >= 0; i--)
            {
                Key key = counterBounces[i];
                FmNode node = key != null ? key.CustomNode : null;
                if (key == null || node == null)
                {
                    if (i < counterBounces.Count) counterBounces.RemoveAt(i);
                    continue;
                }
                // Animate whichever text is VISIBLE: with HideCount the counter is the label slot.
                // / 动画当前可见的那个文本：HideCount 时计数位就是标签。
                TextMeshProUGUI target = node.HideCount || key.value == null ? key.text : key.value;
                if (target == null)
                {
                    if (i < counterBounces.Count) counterBounces.RemoveAt(i);
                    continue;
                }
                float t = Mathf.Clamp01((Time.unscaledTime - key.BounceStart) * 1000f / Mathf.Max(1f, node.CounterAnimDurationMs));
                float eased = CubicBezierEase(node.CounterAnimBezier, t);
                float scale = 1f + (node.CounterAnimScale - 1f) * (1f - eased);
                // The bounce must ride ON TOP of the node's own text transform. Writing the captured
                // press-time position back at the end (the old code) left the label permanently at
                // the pressed offset whenever the key was released mid-bounce, and scaling to 1.0
                // threw away LabelScale/CountScale. / 弹跳必须叠加在节点自身文字变换之上：旧实现在
                // 收尾时写回按下时的位置，按住中途松开会让标签永久停在按下偏移；缩放归 1 也会丢掉
                // LabelScale/CountScale。
                bool isCount = (key.value != null && target == key.value)
                    || (key.value == null && target == key.text
                        && (node.NodeType == 1 || node.NodeType == 2));
                bool pressed = key.isPressed;
                float baseScale = isCount
                    ? (pressed && node.UsePressedCountScale ? node.PressedCountScale : node.CountScale)
                    : (pressed && node.UsePressedLabelScale ? node.PressedLabelScale : node.LabelScale);
                Vector2 pressedOffset = Vector2.zero;
                if (pressed)
                {
                    if (isCount && node.UsePressedCountOffset)
                        pressedOffset = new Vector2(node.PressedCountOffsetX, node.PressedCountOffsetY);
                    else if (!isCount && node.UsePressedLabelOffset)
                        pressedOffset = new Vector2(node.PressedLabelOffsetX, node.PressedLabelOffsetY);
                }
                Vector2 restOffset = isCount
                    ? new Vector2(node.CountOffsetX, node.CountOffsetY)
                    : new Vector2(node.LabelOffsetX, node.LabelOffsetY);
                Vector2 basePos = (isCount ? key.customValueBasePos : key.customTextBasePos) + restOffset + pressedOffset;
                RectTransform rt = target.rectTransform;
                float finalScale = baseScale * scale;
                rt.localScale = new Vector3(finalScale, finalScale, 1f);
                Vector2 centerOffset = (new Vector2(0.5f, 0.5f) - rt.pivot) * rt.rect.size * (scale - 1f);
                rt.anchoredPosition = basePos + centerOffset;
                if (t >= 1f)
                {
                    key.Bouncing = false;
                    if (i < counterBounces.Count) counterBounces.RemoveAt(i);
                    // Hand the rect back to the single owner of the press transform so the resting
                    // scale/rotation/offset can never drift out of sync with the node settings.
                    // 把 rect 交还给按下变换的唯一管理者，避免静息缩放/旋转/偏移与节点设置漂移。
                    ApplyCustomPressedTextTransform(key, node, key.isPressed);
                }
            }
        }

        private static float CubicBezierEase(float[] b, float t)
        {
            if (t <= 0f) return 0f;
            if (t >= 1f) return 1f;
            float s = t;
            for (int i = 0; i < 6; i++)
            {
                float x = Bez(b[0], b[2], s) - t;
                if (Mathf.Abs(x) < 0.0005f) break;
                float dx = BezDeriv(b[0], b[2], s);
                if (Mathf.Abs(dx) < 0.0001f) break;
                s = Mathf.Clamp01(s - x / dx);
            }
            return Bez(b[1], b[3], s);
        }

        private static float Bez(float p1, float p2, float s)
        {
            float inv = 1f - s;
            return 3f * inv * inv * s * p1 + 3f * inv * s * s * p2 + s * s * s;
        }

        private static float BezDeriv(float p1, float p2, float s)
        {
            float inv = 1f - s;
            return 3f * inv * inv * p1 + 6f * inv * s * (p2 - p1) + 3f * s * s * (1f - p2);
        }

        // 108 keys (the full-keyboard preset) + KPS/Total panels + a little headroom. The old
        // MaxKeySlots(40) tie couldn't hold a 108K preset. / 108 键（全键盘预设）+ KPS/Total
        // 面板 + 少量余量。此前与 MaxKeySlots(40) 绑定的上限装不下 108K 预设。
        internal static int CustomKeyNodeCap => 112;
        private const int MaxVisibleCustomKeySlots = 2048;

        /// <summary>Shape-layer slot budget for stat panels: custom layouts carry one slot PER
        /// VISIBLE panel (several may exist — one per layer group); fixed layouts have exactly
        /// the classic two. / 面板占用的形状层槽位数：自定义布局每个可见面板一槽（可存在
        /// 多块——每个图层组各一）；固定布局恒为经典的两块。</summary>
        private static int CustomStatSlotCount()
        {
            if (!IsCustomLayout) return 2;
            int count = 0;
            foreach (FmNode n in Settings.Data.CustomNodes)
                if (n != null && (n.NodeType == 1 || n.NodeType == 2) && CustomNodeVisible(n)) count++;
            return count;
        }

        /// <summary>Whether a node takes a runtime Key slot: everything except an unbound image. /
        /// 节点是否占用运行时 Key 槽位：除未绑定按键的图片节点外全部占用。</summary>
        private static bool CustomNodeHasKey(FmNode node)
        {
            return node != null && (node.NodeType != 3 || !string.IsNullOrWhiteSpace(node.KeyBind));
        }

        internal static HashSet<string> CollectCustomKpsGroups(IEnumerable<FmNode> runtimeNodes)
        {
            var groups = new HashSet<string>(StringComparer.Ordinal);
            foreach (FmNode node in runtimeNodes)
                if (node != null && node.NodeType == 1) groups.Add(node.StatGroupId);
            return groups;
        }

        /// <summary>Rain row (0/1/2) → the RawRain color byte (0 = row 1, 1 = row 2, 3 = row 3). /
        /// 雨滴排（0/1/2）→ RawRain 颜色字节（0=第1排，1=第2排，3=第3排）。</summary>
        private static byte CustomRainRowByte(FmNode node)
        {
            int row = Mathf.Clamp(node.RainRow, 0, 2);
            return row == 0 ? (byte)0 : row == 2 ? (byte)3 : (byte)1;
        }

        /// <summary>Drop a malformed node colour array (wrong length or NaN/Inf component) so the
        /// callers fall back to their global default instead of writing bad vertex colours.
        /// 丢弃格式错误的节点颜色数组（长度不对或含 NaN/Inf），让调用方回退全局默认色。</summary>
        /// <summary>Scrub one per-node text outline/shadow scalar. Non-finite values fall back to the
        /// field's own initializer (so a bad file renders like a fresh node rather than like a
        /// broken one) and the rest are clamped into the slider's range.
        /// / 净化单个按节点文字描边/阴影标量。非有限值回退到该字段**自身的初始值**（故坏文件渲染起来
        /// 像一个全新节点，而不是像一个坏掉的节点），其余值钳进滑杆区间。</summary>
        private static float SanitizeTextStyle(float v, float fallback, float min, float max)
            => float.IsNaN(v) || float.IsInfinity(v) ? fallback : Mathf.Clamp(v, min, max);

        private static float[] SanitizeNodeColor(float[] color)
        {
            if (color == null) return null;
            if (color.Length != 4) return null;
            for (int i = 0; i < 4; i++)
                if (float.IsNaN(color[i]) || float.IsInfinity(color[i])) return null;
            return color;
        }

        /// <summary>Ensure the custom node list: drop nulls and hidden inconsistencies,
        /// assign missing ids, enforce caps and sane bounds. / 校验并钳制节点列表：去空、补 id、
        /// 强制上限与合理边界。</summary>
        /// <summary>Reused across EnsureCustomNodes calls so the id-uniqueness pass allocates
        /// nothing. / 跨 EnsureCustomNodes 调用复用，使 id 唯一性检查零分配。</summary>
        private static readonly HashSet<int> seenNodeIds = new HashSet<int>();
        private static readonly HashSet<int> reservedNodeIds = new HashSet<int>();

        private static void EnsureCustomNodes()
        {
            List<FmNode> nodes = Settings.Data.CustomNodes;
            if (nodes == null)
            {
                Settings.Data.CustomNodes = nodes = new List<FmNode>();
            }
            seenNodeIds.Clear();
            reservedNodeIds.Clear();
            for (int i = 0; i < nodes.Count; i++)
            {
                FmNode existing = nodes[i];
                if (existing != null && existing.Id > 0) reservedNodeIds.Add(existing.Id);
            }
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                FmNode node = nodes[i];
                if (node == null)
                {
                    nodes.RemoveAt(i);
                    continue;
                }
                // A hand-edited profile — or a merge of two documents — can carry the same Id twice.
                // Ids are the identity used by the editor's selection remapping, by undo's live-count
                // re-application, and by the capture state, so a duplicate silently made one of the
                // two nodes unselectable-by-id and credited the other's press count to it. The
                // original stayed authoritative; the later one is re-stamped.
                // 手改的配置——或两份文档合并——可能带重复 Id。而 Id 是编辑器选区重映射、撤销时
                // 实时计数回填与捕获状态共同使用的身份键，重复会让其中一个无法按 id 选中、并拿到
                // 另一个的按压计数。保留首个，后到的重新打戳。
                if (node.Id <= 0 || !seenNodeIds.Add(node.Id))
                {
                    node.Id = AllocateUniqueCustomNodeId();
                    seenNodeIds.Add(node.Id);
                }
                if (node.Id >= Settings.Data.CustomNodeNextId)
                    Settings.Data.CustomNodeNextId = node.Id == int.MaxValue ? int.MaxValue : node.Id + 1;
                // A legacy profile can reach here without SyncArraysFromLists (e.g. a package
                // export/import path); restore non-zero field defaults before clamping would
                // otherwise turn LabelScale=0 into 0.5 and leave TextOpacity=0 invisible.
                // Same DataVersion gate as the load path — this runs on every overlay rebuild, so
                // without the gate a current profile's deliberately-zero opacity/scale/glow would
                // be reset (and persisted) on every single rebuild.
                // 与加载路径用同一个 DataVersion 闸门——本方法每次覆盖层重建都跑，无闸门的话当前
                // 版本 Profile 里用户**故意**设的 0 不透明度/0 缩放/无光晕会在**每次**重建时被
                // 重置（并落盘）。
                // Same gate as the load path, and on the same independent stamp — see
                // ProfileData.NodeDefaultsVersion for why this is NOT DataVersion.
                // 与加载路径用同一个闸门、同一份独立版本戳——为何不是 DataVersion 见
                // ProfileData.NodeDefaultsVersion 的说明。
                if (Settings.Data.NodeDefaultsVersion < ProfileData.NodeTextDefaultsVersion)
                    ProfileData.ApplyLegacyFmNodeDefaults(node);
                // OUTSIDE that gate on purpose. The gate is one-shot, so a profile that was stamped
                // while still carrying the poison is skipped forever — which is exactly how a real
                // export ended up with every label invisible AND drawn at half size, at
                // NodeDefaultsVersion 1 against NodeTextDefaultsVersion 1. This repair is keyed on
                // an opacity of 0, which cannot be a deliberate choice, and it clears that marker as
                // it goes, so it cannot re-fire on later rebuilds. A healthy node is untouched.
                // 刻意放在那个闸门**之外**。闸门是一次性的，故一份在仍带毒值时就被盖过章的配置会被永远
                // 跳过——一份真实导出正是这样落到「每个标签都不可见、且按一半大小绘制」的：
                // NodeDefaultsVersion 为 1 而 NodeTextDefaultsVersion 也是 1。本修复以「不透明度为 0」
                // 为判据，而它不可能是刻意选择；且修好即清掉该标记，故后续重建不会再次触发。
                // 健康节点完全不受影响。
                ProfileData.RepairLegacyScaledTextPoison(node);
                // Hand-edited profiles may carry an unknown node type — treat as a key node. /
                // 手改配置可能带未知节点类型——按按键节点处理。
                if (node.NodeType is not (0 or 1 or 2 or 3)) node.NodeType = 0;
                // Mathf.Clamp passes NaN through (both comparisons are false) — sanitize first or
                // a hand-edited NaN reaches the geometry. / Mathf.Clamp 对 NaN 原样穿透（两个
                // 比较都为假）——先净化，否则手改的 NaN 会进入几何渲染。
                node.X = float.IsNaN(node.X) || float.IsInfinity(node.X) ? 0f : Mathf.Clamp(node.X, -8000f, 8000f);
                node.Y = float.IsNaN(node.Y) || float.IsInfinity(node.Y) ? 0f : Mathf.Clamp(node.Y, -8000f, 8000f);
                node.Width = float.IsNaN(node.Width) || float.IsInfinity(node.Width) ? 60f : Mathf.Clamp(node.Width, 10f, 2000f);
                node.Height = float.IsNaN(node.Height) || float.IsInfinity(node.Height) ? 60f : Mathf.Clamp(node.Height, 10f, 2000f);
                node.Opacity = float.IsNaN(node.Opacity) ? 1f : Mathf.Clamp01(node.Opacity);
                // These two reach KeyShapeLayer's SHARED merged mesh through
                // SetCornerRadius/SetBorderThickness, so a NaN here writes NaN vertices that corrupt
                // every key box on the canvas, not just this node — the same shared-mesh failure the
                // rain geometry and rain start-Y fixes were about. BorderThickness has a second
                // symptom: SetBorderThickness short-circuits on `borderThicknesses[slot] ==
                // thickness`, which is never true for NaN, so the layer also re-dirties every frame.
                // 这两个经 SetCornerRadius/SetBorderThickness 进入 KeyShapeLayer 的**共享**合并 mesh，
                // 故此处的 NaN 会写入 NaN 顶点、毁掉画布上**每一个**按键框而不只是这个节点——与雨滴
                // 几何、雨滴起始 Y 那两条修复是同一个共享 mesh 失效形态。BorderThickness 还有第二个
                // 症状：SetBorderThickness 以 `borderThicknesses[slot] == thickness` 提前返回，而它对
                // NaN 永不成立，于是该层还会每帧重新标脏。
                node.CornerRadius = float.IsNaN(node.CornerRadius) || float.IsInfinity(node.CornerRadius) ? 0f : Mathf.Max(0f, node.CornerRadius);
                node.BorderThickness = float.IsNaN(node.BorderThickness) || float.IsInfinity(node.BorderThickness) ? 0f : Mathf.Max(0f, node.BorderThickness);
                node.RotationX = float.IsNaN(node.RotationX) || float.IsInfinity(node.RotationX) ? 0f : Mathf.Clamp(node.RotationX, -180f, 180f);
                node.RotationY = float.IsNaN(node.RotationY) || float.IsInfinity(node.RotationY) ? 0f : Mathf.Clamp(node.RotationY, -180f, 180f);
                node.RotationZ = float.IsNaN(node.RotationZ) || float.IsInfinity(node.RotationZ) ? 0f : Mathf.Clamp(node.RotationZ, -180f, 180f);
                node.RotationXPressed = float.IsNaN(node.RotationXPressed) || float.IsInfinity(node.RotationXPressed) ? 0f : Mathf.Clamp(node.RotationXPressed, -180f, 180f);
                node.RotationYPressed = float.IsNaN(node.RotationYPressed) || float.IsInfinity(node.RotationYPressed) ? 0f : Mathf.Clamp(node.RotationYPressed, -180f, 180f);
                node.RotationZPressed = float.IsNaN(node.RotationZPressed) || float.IsInfinity(node.RotationZPressed) ? 0f : Mathf.Clamp(node.RotationZPressed, -180f, 180f);
                // The 1.7.2 text outline/shadow block. These are per-node overrides of the GLOBAL
                // text style, pushed into the cached font material by ApplyFontMaterial — a NaN
                // outline width or shadow offset reaches the material properties and the glyph
                // geometry. Round 48 added these to the LEGACY-defaults repair (so old profiles stop
                // reading them as 0) but the NaN path was never closed, because the repair only runs
                // on pre-DataVersion profiles and a NaN can arrive from a hand-edited file, a `.jkv`,
                // or a DmNote preset on a current-version profile.
                // 1.7.2 的文字描边/阴影整块。它们是全局文字样式的**按节点覆盖**，由 ApplyFontMaterial
                // 推入缓存字体材质——NaN 的描边宽度或阴影偏移会进入材质属性与字形几何。第 48 轮把它们
                // 加进了**旧字段默认值**修复（让旧配置不再读成 0），但 NaN 这条路从未封上：那条修复只对
                // DataVersion 之前的配置运行，而 NaN 可能来自手改文件、`.jkv`，或当前版本配置上的
                // DmNote 预设。
                // The ranges MUST match the editor's own Mathf.Clamp in KeyViewerEditor (0..1 /
                // -20..20 / 0..64) — a wider one is merely redundant, but a NARROWER one silently
                // rewrites a value the user legally chose, on every single load. That is the same
                // class of bug as the 0-opacity trap from round 48: sanitization that destroys data.
                // 范围**必须**与 KeyViewerEditor 自己的 Mathf.Clamp 一致（0..1 / -20..20 / 0..64）——
                // 更宽只是冗余，更**窄**则会在每次加载时静默改写用户合法选定的值。那与第 48 轮那条
                // 0 不透明度陷阱是同一类 bug：净化反而毁数据。
                node.KeyTextOutlineThickness = SanitizeTextStyle(node.KeyTextOutlineThickness, 0.2f, 0f, 1f);
                node.KeyTextShadowOffsetX = SanitizeTextStyle(node.KeyTextShadowOffsetX, 1f, -20f, 20f);
                node.KeyTextShadowOffsetY = SanitizeTextStyle(node.KeyTextShadowOffsetY, -1f, -20f, 20f);
                node.KeyTextShadowSoftness = SanitizeTextStyle(node.KeyTextShadowSoftness, 0f, 0f, 64f);
                node.CountTextOutlineThickness = SanitizeTextStyle(node.CountTextOutlineThickness, 0.2f, 0f, 1f);
                node.CountTextShadowOffsetX = SanitizeTextStyle(node.CountTextShadowOffsetX, 1f, -20f, 20f);
                node.CountTextShadowOffsetY = SanitizeTextStyle(node.CountTextShadowOffsetY, -1f, -20f, 20f);
                node.CountTextShadowSoftness = SanitizeTextStyle(node.CountTextShadowSoftness, 0f, 0f, 64f);
                node.DmNoteCounterOutsideGap = float.IsNaN(node.DmNoteCounterOutsideGap) || float.IsInfinity(node.DmNoteCounterOutsideGap)
                    ? 5f : Mathf.Clamp(node.DmNoteCounterOutsideGap, 0f, 500f);
                if (node.DmNoteCounterOutsideAlign != "bottom" && node.DmNoteCounterOutsideAlign != "left"
                    && node.DmNoteCounterOutsideAlign != "right")
                    node.DmNoteCounterOutsideAlign = "top";
                node.GlowSize = float.IsNaN(node.GlowSize) || float.IsInfinity(node.GlowSize) ? 20f : Mathf.Clamp(node.GlowSize, 0f, 50f);
                node.GlowOpacity = float.IsNaN(node.GlowOpacity) || float.IsInfinity(node.GlowOpacity) ? 0.7f : Mathf.Clamp01(node.GlowOpacity);
                node.GlowSizePressed = float.IsNaN(node.GlowSizePressed) || float.IsInfinity(node.GlowSizePressed) ? 20f : Mathf.Clamp(node.GlowSizePressed, 0f, 50f);
                node.GlowOpacityPressed = float.IsNaN(node.GlowOpacityPressed) || float.IsInfinity(node.GlowOpacityPressed) ? 0.7f : Mathf.Clamp01(node.GlowOpacityPressed);
                // The 1.7.3-alpha.2 blur fields become shader uniforms (foreground) or a pre-blur cache
                // key (rain) on every rebuild, and a NaN radius blanks the whole label instead of
                // blurring it. Reuse the load-time clamp so both paths share ONE range authority —
                // duplicating the bounds here is how sanitization silently narrows a legal value.
                // 1.7.3-alpha.2 的模糊字段在每次重建时都会成为 shader uniform（前景）或预模糊缓存
                // 键（雨滴），NaN 半径会让整段标签消失而不是变模糊。复用加载期钳制，让两条路径共用
                // **同一份**范围权威——在此另写一遍边界正是净化静默收窄合法值的由来。
                ProfileData.SanitizeBlurFields(node);
                node.RainRow = Mathf.Clamp(node.RainRow, 0, 2);
                node.FontSize = float.IsNaN(node.FontSize) || node.FontSize < 0f ? 0f : Mathf.Min(node.FontSize, 72f);
                node.CountFontSize = float.IsNaN(node.CountFontSize) || node.CountFontSize < 0f ? 0f : Mathf.Min(node.CountFontSize, 72f);
                node.CountOffsetX = float.IsNaN(node.CountOffsetX) || float.IsInfinity(node.CountOffsetX) ? 0f : Mathf.Clamp(node.CountOffsetX, -200f, 200f);
                node.CountOffsetY = float.IsNaN(node.CountOffsetY) || float.IsInfinity(node.CountOffsetY) ? 0f : Mathf.Clamp(node.CountOffsetY, -200f, 200f);
                node.TextOpacity = float.IsNaN(node.TextOpacity) || float.IsInfinity(node.TextOpacity) ? 1f : Mathf.Clamp01(node.TextOpacity);
                node.CountTextOpacity = float.IsNaN(node.CountTextOpacity) || float.IsInfinity(node.CountTextOpacity) ? 1f : Mathf.Clamp01(node.CountTextOpacity);
                node.LabelOffsetX = float.IsNaN(node.LabelOffsetX) || float.IsInfinity(node.LabelOffsetX) ? 0f : Mathf.Clamp(node.LabelOffsetX, -200f, 200f);
                node.LabelOffsetY = float.IsNaN(node.LabelOffsetY) || float.IsInfinity(node.LabelOffsetY) ? 0f : Mathf.Clamp(node.LabelOffsetY, -200f, 200f);
                node.LabelRotation = float.IsNaN(node.LabelRotation) || float.IsInfinity(node.LabelRotation) ? 0f : Mathf.Clamp(node.LabelRotation, -180f, 180f);
                node.CountRotation = float.IsNaN(node.CountRotation) || float.IsInfinity(node.CountRotation) ? 0f : Mathf.Clamp(node.CountRotation, -180f, 180f);
                node.LabelScale = float.IsNaN(node.LabelScale) || float.IsInfinity(node.LabelScale) ? 1f : Mathf.Clamp(node.LabelScale, 0.5f, 2f);
                node.CountScale = float.IsNaN(node.CountScale) || float.IsInfinity(node.CountScale) ? 1f : Mathf.Clamp(node.CountScale, 0.5f, 2f);
                node.PressedLabelScale = float.IsNaN(node.PressedLabelScale) || float.IsInfinity(node.PressedLabelScale) ? 1f : Mathf.Clamp(node.PressedLabelScale, 0.5f, 2f);
                node.PressedCountScale = float.IsNaN(node.PressedCountScale) || float.IsInfinity(node.PressedCountScale) ? 1f : Mathf.Clamp(node.PressedCountScale, 0.5f, 2f);
                node.PressedLabelOffsetX = float.IsNaN(node.PressedLabelOffsetX) || float.IsInfinity(node.PressedLabelOffsetX) ? 0f : Mathf.Clamp(node.PressedLabelOffsetX, -200f, 200f);
                node.PressedLabelOffsetY = float.IsNaN(node.PressedLabelOffsetY) || float.IsInfinity(node.PressedLabelOffsetY) ? 0f : Mathf.Clamp(node.PressedLabelOffsetY, -200f, 200f);
                node.PressedCountOffsetX = float.IsNaN(node.PressedCountOffsetX) || float.IsInfinity(node.PressedCountOffsetX) ? 0f : Mathf.Clamp(node.PressedCountOffsetX, -200f, 200f);
                node.PressedCountOffsetY = float.IsNaN(node.PressedCountOffsetY) || float.IsInfinity(node.PressedCountOffsetY) ? 0f : Mathf.Clamp(node.PressedCountOffsetY, -200f, 200f);
                node.PressedLabelRotation = float.IsNaN(node.PressedLabelRotation) || float.IsInfinity(node.PressedLabelRotation) ? 0f : Mathf.Clamp(node.PressedLabelRotation, -180f, 180f);
                node.PressedCountRotation = float.IsNaN(node.PressedCountRotation) || float.IsInfinity(node.PressedCountRotation) ? 0f : Mathf.Clamp(node.PressedCountRotation, -180f, 180f);
                node.RainOffsetX = float.IsNaN(node.RainOffsetX) ? 0f : Mathf.Clamp(node.RainOffsetX, -2000f, 2000f);
                node.RainOffsetY = float.IsNaN(node.RainOffsetY) ? 0f : Mathf.Clamp(node.RainOffsetY, -2000f, 2000f);
                node.RainAlignment = Mathf.Clamp(node.RainAlignment, 0, 2);
                node.RainCornerRadius = float.IsNaN(node.RainCornerRadius) || float.IsInfinity(node.RainCornerRadius) ? 0f : Mathf.Clamp(node.RainCornerRadius, 0f, 20f);
                node.RainBorderSides = Mathf.Clamp(node.RainBorderSides, 0, 2);
                node.GhostRainBorderSides = Mathf.Clamp(node.GhostRainBorderSides, 0, 2);
                // Dot length keeps 0: it is the node's explicit "dotted off" state, and clamping it
                // up to 1 turned every such node into 1px dots that the user could then not undo.
                // 点长保留 0：它是节点"显式关闭点状"的取值，钳到 1 会把这类节点变成 1 像素点、
                // 且用户无法再关掉。
                node.RainDotLength = float.IsNaN(node.RainDotLength) || float.IsInfinity(node.RainDotLength) ? 12f : Mathf.Clamp(node.RainDotLength, 0f, 100f);
                node.RainGapLength = float.IsNaN(node.RainGapLength) || float.IsInfinity(node.RainGapLength) ? 8f : Mathf.Clamp(node.RainGapLength, 0f, 100f);
                node.GhostRainCornerRadius = float.IsNaN(node.GhostRainCornerRadius) || float.IsInfinity(node.GhostRainCornerRadius) ? 0f : Mathf.Clamp(node.GhostRainCornerRadius, 0f, 20f);
                node.GhostRainDotLength = float.IsNaN(node.GhostRainDotLength) || float.IsInfinity(node.GhostRainDotLength) ? 12f : Mathf.Clamp(node.GhostRainDotLength, 0f, 100f);
                node.GhostRainGapLength = float.IsNaN(node.GhostRainGapLength) || float.IsInfinity(node.GhostRainGapLength) ? 8f : Mathf.Clamp(node.GhostRainGapLength, 0f, 100f);
                node.CounterAnimScale = float.IsNaN(node.CounterAnimScale) ? 1.1f : Mathf.Clamp(node.CounterAnimScale, 1f, 2f);
            // Same divisor pattern as CounterAnimDurationMs below, on the press animation's own
            // duration — a zero/NaN here is a divide-by-zero in the press tick.
            // 与下方 CounterAnimDurationMs 同样的除数形态，作用于按下动画自身的时长——此处的 0/NaN
            // 就是按下 tick 里的一次除零。
            node.PressAnimDurationMs = float.IsNaN(node.PressAnimDurationMs) || node.PressAnimDurationMs <= 0f
                ? 80f : Mathf.Min(node.PressAnimDurationMs, 5000f);
                node.CounterAnimDurationMs = node.CounterAnimDurationMs <= 0f || float.IsNaN(node.CounterAnimDurationMs)
                    ? 300f
                    : Mathf.Min(node.CounterAnimDurationMs, 5000f);
                // Hand-edited profiles could carry a null/short bezier — CubicBezierEase indexes
                // [0..3] raw. / 手改配置可能带空/短贝塞尔——CubicBezierEase 直接索引 [0..3]。
                if (node.CounterAnimBezier == null || node.CounterAnimBezier.Length != 4)
                    node.CounterAnimBezier = new float[] { 0.25f, 0.46f, 0.45f, 0.94f };
                else
                    for (int b = 0; b < 4; b++)
                        if (float.IsNaN(node.CounterAnimBezier[b]) || float.IsInfinity(node.CounterAnimBezier[b]))
                            node.CounterAnimBezier[b] = b == 0 ? 0.25f : b == 1 ? 0.46f : b == 2 ? 0.45f : 0.94f;
                // The colour arrays added with the glow/gradient features were the only FmNode
                // fields WITHOUT sanitization: NodeColor accepts any 4-length array, so a NaN or a
                // hand-edited out-of-range component reached the mesh vertex colours and made the key
                // box (or the glyphs) render black/garbage. Normalize them exactly like the scalars.
                // 光效/渐变新增的颜色数组是唯一未被净化的 FmNode 字段：NodeColor 只看长度 4，
                // NaN 或超范围分量会直接写进 mesh 顶点色，使按键框/文字渲染成黑色或乱色。
                node.Bg = SanitizeNodeColor(node.Bg);
                node.BgPressed = SanitizeNodeColor(node.BgPressed);
                node.Outline = SanitizeNodeColor(node.Outline);
                node.OutlinePressed = SanitizeNodeColor(node.OutlinePressed);
                node.TextColor = SanitizeNodeColor(node.TextColor);
                node.TextColorPressed = SanitizeNodeColor(node.TextColorPressed);
                node.CountTextColor = SanitizeNodeColor(node.CountTextColor);
                node.CountTextColorPressed = SanitizeNodeColor(node.CountTextColorPressed);
                node.GlowColor = SanitizeNodeColor(node.GlowColor);
                node.GlowColorPressed = SanitizeNodeColor(node.GlowColorPressed);
                node.SanitizeGradientPaints();
                node.BackgroundGradientTop = SanitizeNodeColor(node.BackgroundGradientTop);
                node.BackgroundGradientBottom = SanitizeNodeColor(node.BackgroundGradientBottom);
                node.BackgroundGradientTopPressed = SanitizeNodeColor(node.BackgroundGradientTopPressed);
                node.BackgroundGradientBottomPressed = SanitizeNodeColor(node.BackgroundGradientBottomPressed);
                node.OutlineGradientTop = SanitizeNodeColor(node.OutlineGradientTop);
                node.OutlineGradientBottom = SanitizeNodeColor(node.OutlineGradientBottom);
                node.OutlineGradientTopPressed = SanitizeNodeColor(node.OutlineGradientTopPressed);
                node.OutlineGradientBottomPressed = SanitizeNodeColor(node.OutlineGradientBottomPressed);
                // Per-side / per-corner border colours (FreeMake only). Same authority as every other
                // colour array above: a length other than 4 or any NaN/Inf component becomes null,
                // which the apply path reads as "fall back to the solid outline colour". A bad colour
                // must degrade to the previous behaviour, never paint a black or garbage border —
                // these eight values go straight into mesh vertex colours.
                // 逐边/逐角描边色（仅 FreeMake）。与上方所有颜色数组共用同一份权威：长度不是 4 或含
                // 任何 NaN/Inf 分量即为 null，应用路径把 null 读作「回退到描边实色」。坏颜色必须退化
                // 成原有行为，绝不能画出黑色或乱色描边——这八个值会直接写进 mesh 顶点色。
                node.BorderSideTop = SanitizeNodeColor(node.BorderSideTop);
                node.BorderSideRight = SanitizeNodeColor(node.BorderSideRight);
                node.BorderSideBottom = SanitizeNodeColor(node.BorderSideBottom);
                node.BorderSideLeft = SanitizeNodeColor(node.BorderSideLeft);
                node.BorderCornerTopLeft = SanitizeNodeColor(node.BorderCornerTopLeft);
                node.BorderCornerTopRight = SanitizeNodeColor(node.BorderCornerTopRight);
                node.BorderCornerBottomRight = SanitizeNodeColor(node.BorderCornerBottomRight);
                node.BorderCornerBottomLeft = SanitizeNodeColor(node.BorderCornerBottomLeft);
                node.TextGradientLeft = SanitizeNodeColor(node.TextGradientLeft);
                node.TextGradientRight = SanitizeNodeColor(node.TextGradientRight);
                node.TextGradientLeftPressed = SanitizeNodeColor(node.TextGradientLeftPressed);
                node.TextGradientRightPressed = SanitizeNodeColor(node.TextGradientRightPressed);
                node.TextGradientTopLeft = SanitizeNodeColor(node.TextGradientTopLeft);
                node.TextGradientTopRight = SanitizeNodeColor(node.TextGradientTopRight);
                node.TextGradientBottomLeft = SanitizeNodeColor(node.TextGradientBottomLeft);
                node.TextGradientBottomRight = SanitizeNodeColor(node.TextGradientBottomRight);
                node.CountTextGradientLeft = SanitizeNodeColor(node.CountTextGradientLeft);
                node.CountTextGradientRight = SanitizeNodeColor(node.CountTextGradientRight);
                node.CountTextGradientLeftPressed = SanitizeNodeColor(node.CountTextGradientLeftPressed);
                node.CountTextGradientRightPressed = SanitizeNodeColor(node.CountTextGradientRightPressed);
                node.CountTextGradientTopLeft = SanitizeNodeColor(node.CountTextGradientTopLeft);
                node.CountTextGradientTopRight = SanitizeNodeColor(node.CountTextGradientTopRight);
                node.CountTextGradientBottomLeft = SanitizeNodeColor(node.CountTextGradientBottomLeft);
                node.CountTextGradientBottomRight = SanitizeNodeColor(node.CountTextGradientBottomRight);
                node.RainColorTop = SanitizeNodeColor(node.RainColorTop);
                node.RainColorBottom = SanitizeNodeColor(node.RainColorBottom);
                node.RainColorTopPressed = SanitizeNodeColor(node.RainColorTopPressed);
                node.RainColorBottomPressed = SanitizeNodeColor(node.RainColorBottomPressed);
                // Absent from legacy JSON, this List deserializes as null and stayed null — the
                // editor then read first.RainSprites.Count on the very next GUI event after the
                // user ticked "rain sprite list" (the "0" count parsed and clamped up to 1) and
                // took the whole OnGUI pass down, every frame, with the toggle already saved.
                // Initialize here instead of in the editor: one choke point covers the toggle, a
                // hand-edited UseRainSpriteList=true, and the multi-select batch path alike.
                // 旧 JSON 缺席时该 List 反序列化为 null 且一直保持 null——用户勾选「雨滴贴图列表」
                // 后的下一个 GUI 事件编辑器就会读 first.RainSprites.Count（"0" 的计数被解析并钳到
                // 1），整个 OnGUI 中断、每帧复发，而开关早已落盘。在这里而不是编辑器里初始化：一个
                // 咽喉点同时覆盖开关回调、手编 UseRainSpriteList=true 与多选批量路径。
                if (node.RainSprites == null) node.RainSprites = new List<RainSpriteConfig>();
                node.RainSprites.RemoveAll(r => r == null || string.IsNullOrWhiteSpace(r.Path) || r.Count <= 0);
                node.RainShadowColor = SanitizeNodeColor(node.RainShadowColor);
                node.RainOutlineColor = SanitizeNodeColor(node.RainOutlineColor);
                node.RainGlowColor = SanitizeNodeColor(node.RainGlowColor);
                node.RainGlowColorTop = SanitizeNodeColor(node.RainGlowColorTop);
                node.GhostRainShadowColor = SanitizeNodeColor(node.GhostRainShadowColor);
                node.GhostRainOutlineColor = SanitizeNodeColor(node.GhostRainOutlineColor);
                node.PressAnimScale = float.IsNaN(node.PressAnimScale) ? 0.9f : Mathf.Clamp(node.PressAnimScale, 0.3f, 2f);
                node.RainShadowOffsetX = float.IsNaN(node.RainShadowOffsetX) ? 3f : Mathf.Clamp(node.RainShadowOffsetX, -50f, 50f);
                node.RainShadowOffsetY = float.IsNaN(node.RainShadowOffsetY) ? -3f : Mathf.Clamp(node.RainShadowOffsetY, -50f, 50f);
                node.RainOutlineWidth = float.IsNaN(node.RainOutlineWidth) ? 2f : Mathf.Clamp(node.RainOutlineWidth, 0f, 50f);
                node.RainGlowRange = float.IsNaN(node.RainGlowRange) || float.IsInfinity(node.RainGlowRange) ? 20f : Mathf.Clamp(node.RainGlowRange, 0f, 50f);
                node.RainGlowOpacity = float.IsNaN(node.RainGlowOpacity) || float.IsInfinity(node.RainGlowOpacity) ? 0.7f : Mathf.Clamp01(node.RainGlowOpacity);
                // The per-node geometry trio was the ONLY rain field left unsanitized — every other
                // Rain*/GhostRain* value above gets NaN/Inf scrubbed and clamped. These three reach
                // RawRain.UpdateLocation raw, and there the failure is not "a wrong number": a huge
                // speed overflows y to Infinity, `sizeY = Inf - Inf + height` becomes NaN, and the
                // recycle test is `if (sizeY < 0)` — which is FALSE for NaN. The drop is therefore
                // never retired, and its NaN vertices go into the SHARED merged rain mesh every
                // frame, permanently corrupting the whole rain canvas. The per-ROW globals got this
                // clamp in an earlier round; the per-node path simply never followed. The editor's
                // own node fields only did Mathf.Max(0f, v), so a typed value got through there too.
                // 每节点几何三元组是**唯一**未被净化的雨滴字段——上面每一个 Rain*/GhostRain* 值都
                // 过了 NaN/Inf 净化与钳制。这三个值原样进入 RawRain.UpdateLocation，而那里的失败
                // 并非「数字不对」：过大的速度让 y 溢出成 Inf，`sizeY = Inf - Inf + height` 变成
                // NaN，而回收判据是 `if (sizeY < 0)`——对 NaN 为**假**。于是该雨滴永不退役，其 NaN
                // 顶点每帧写进**共享**合并雨滴 mesh，整块雨滴画布永久损坏。按排全局值在更早一轮
                // 补上了同样钳制，按节点这条路径只是没跟上。编辑器自身的节点字段也只有
                // Mathf.Max(0f, v)，故键入的值同样能溜过去。
                node.RainWidth = float.IsNaN(node.RainWidth) || float.IsInfinity(node.RainWidth) ? 0f : Mathf.Clamp(node.RainWidth, 0f, 2000f);
                node.RainHeight = float.IsNaN(node.RainHeight) || float.IsInfinity(node.RainHeight) ? 0f : Mathf.Clamp(node.RainHeight, 0f, 2000f);
                node.RainSpeed = float.IsNaN(node.RainSpeed) || float.IsInfinity(node.RainSpeed) ? 0f : Mathf.Clamp(node.RainSpeed, 0f, 5000f);
                node.RainWidthPressed = float.IsNaN(node.RainWidthPressed) || float.IsInfinity(node.RainWidthPressed) ? 0f : Mathf.Clamp(node.RainWidthPressed, 0f, 2000f);
                node.RainHeightPressed = float.IsNaN(node.RainHeightPressed) || float.IsInfinity(node.RainHeightPressed) ? 0f : Mathf.Clamp(node.RainHeightPressed, 0f, 2000f);
                node.RainSpeedPressed = float.IsNaN(node.RainSpeedPressed) || float.IsInfinity(node.RainSpeedPressed) ? 0f : Mathf.Clamp(node.RainSpeedPressed, 0f, 5000f);
                // Eased pressed-rain transition times: ms, 0 = instant. A NaN duration would make
                // the tween's (now - edge) / duration NaN, and KvEasing.Ease would hand NaN on to
                // Mathf.Lerp — both endpoints poisoned for every drop born during that window. /
                // 缓动按下雨滴的过渡时长：毫秒，0 = 即时。NaN 时长会让补间的 (now - edge) / duration
                // 变成 NaN，KvEasing.Ease 再把 NaN 交给 Mathf.Lerp——该窗口内出生的每一滴都会带毒。
                node.RainWidthDurPress = float.IsNaN(node.RainWidthDurPress) || float.IsInfinity(node.RainWidthDurPress) ? 0f : Mathf.Clamp(node.RainWidthDurPress, 0f, 2000f);
                node.RainWidthDurRelease = float.IsNaN(node.RainWidthDurRelease) || float.IsInfinity(node.RainWidthDurRelease) ? 0f : Mathf.Clamp(node.RainWidthDurRelease, 0f, 2000f);
                node.RainHeightDurPress = float.IsNaN(node.RainHeightDurPress) || float.IsInfinity(node.RainHeightDurPress) ? 0f : Mathf.Clamp(node.RainHeightDurPress, 0f, 2000f);
                node.RainHeightDurRelease = float.IsNaN(node.RainHeightDurRelease) || float.IsInfinity(node.RainHeightDurRelease) ? 0f : Mathf.Clamp(node.RainHeightDurRelease, 0f, 2000f);
                node.RainSpeedDurPress = float.IsNaN(node.RainSpeedDurPress) || float.IsInfinity(node.RainSpeedDurPress) ? 0f : Mathf.Clamp(node.RainSpeedDurPress, 0f, 2000f);
                node.RainSpeedDurRelease = float.IsNaN(node.RainSpeedDurRelease) || float.IsInfinity(node.RainSpeedDurRelease) ? 0f : Mathf.Clamp(node.RainSpeedDurRelease, 0f, 2000f);
                node.RainColorDurPress = float.IsNaN(node.RainColorDurPress) || float.IsInfinity(node.RainColorDurPress) ? 0f : Mathf.Clamp(node.RainColorDurPress, 0f, 2000f);
                node.RainColorDurRelease = float.IsNaN(node.RainColorDurRelease) || float.IsInfinity(node.RainColorDurRelease) ? 0f : Mathf.Clamp(node.RainColorDurRelease, 0f, 2000f);
                // Sprite transform: scale 0 means "natural size" (1.0 at resolution), offsets px,
                // rotation degrees. A NaN scale would reach the merged rain mesh as NaN vertex
                // positions (the renderer's IsFinite guard would drop the drop, but the stored
                // value would stay poisoned). / 贴图变换：缩放 0 = 原始尺寸（解析时按 1.0），
                // 偏移像素、旋转角度。NaN 缩放会以 NaN 顶点位置到达合并雨滴 mesh（渲染器的
                // IsFinite 守卫会丢掉该截，但存储值仍是毒值）。
                node.RainSpriteScale = float.IsNaN(node.RainSpriteScale) || float.IsInfinity(node.RainSpriteScale) ? 0f : Mathf.Clamp(node.RainSpriteScale, 0f, 10f);
                node.RainSpriteScalePressed = float.IsNaN(node.RainSpriteScalePressed) || float.IsInfinity(node.RainSpriteScalePressed) ? 0f : Mathf.Clamp(node.RainSpriteScalePressed, 0f, 10f);
                node.RainSpriteOffsetX = float.IsNaN(node.RainSpriteOffsetX) || float.IsInfinity(node.RainSpriteOffsetX) ? 0f : Mathf.Clamp(node.RainSpriteOffsetX, -200f, 200f);
                node.RainSpriteOffsetY = float.IsNaN(node.RainSpriteOffsetY) || float.IsInfinity(node.RainSpriteOffsetY) ? 0f : Mathf.Clamp(node.RainSpriteOffsetY, -200f, 200f);
                node.RainSpriteRotation = float.IsNaN(node.RainSpriteRotation) || float.IsInfinity(node.RainSpriteRotation) ? 0f : Mathf.Clamp(node.RainSpriteRotation, -180f, 180f);
                node.RainSpriteOffsetXPressed = float.IsNaN(node.RainSpriteOffsetXPressed) || float.IsInfinity(node.RainSpriteOffsetXPressed) ? 0f : Mathf.Clamp(node.RainSpriteOffsetXPressed, -200f, 200f);
                node.RainSpriteOffsetYPressed = float.IsNaN(node.RainSpriteOffsetYPressed) || float.IsInfinity(node.RainSpriteOffsetYPressed) ? 0f : Mathf.Clamp(node.RainSpriteOffsetYPressed, -200f, 200f);
                node.RainSpriteRotationPressed = float.IsNaN(node.RainSpriteRotationPressed) || float.IsInfinity(node.RainSpriteRotationPressed) ? 0f : Mathf.Clamp(node.RainSpriteRotationPressed, -180f, 180f);
                node.RainSpriteDurPress = float.IsNaN(node.RainSpriteDurPress) || float.IsInfinity(node.RainSpriteDurPress) ? 0f : Mathf.Clamp(node.RainSpriteDurPress, 0f, 2000f);
                node.RainSpriteDurRelease = float.IsNaN(node.RainSpriteDurRelease) || float.IsInfinity(node.RainSpriteDurRelease) ? 0f : Mathf.Clamp(node.RainSpriteDurRelease, 0f, 2000f);
                node.GhostRainShadowOffsetX = float.IsNaN(node.GhostRainShadowOffsetX) ? 3f : Mathf.Clamp(node.GhostRainShadowOffsetX, -50f, 50f);
                node.GhostRainShadowOffsetY = float.IsNaN(node.GhostRainShadowOffsetY) ? -3f : Mathf.Clamp(node.GhostRainShadowOffsetY, -50f, 50f);
                node.GhostRainOutlineWidth = float.IsNaN(node.GhostRainOutlineWidth) ? 2f : Mathf.Clamp(node.GhostRainOutlineWidth, 0f, 50f);
                node.GhostRainWidth = float.IsNaN(node.GhostRainWidth) ? 0f : Mathf.Clamp(node.GhostRainWidth, 0f, 2000f);
                node.GhostRainHeight = float.IsNaN(node.GhostRainHeight) ? 0f : Mathf.Clamp(node.GhostRainHeight, 0f, 2000f);
                node.GhostRainSpeed = float.IsNaN(node.GhostRainSpeed) ? 0f : Mathf.Clamp(node.GhostRainSpeed, 0f, 5000f);
                node.GhostRainOffsetX = float.IsNaN(node.GhostRainOffsetX) ? 0f : Mathf.Clamp(node.GhostRainOffsetX, -2000f, 2000f);
                node.GhostRainOffsetY = float.IsNaN(node.GhostRainOffsetY) ? 0f : Mathf.Clamp(node.GhostRainOffsetY, -2000f, 2000f);
                node.TrailFadePx = float.IsNaN(node.TrailFadePx) ? 50f : Mathf.Clamp(node.TrailFadePx, 0f, 500f);
                node.TrailEntryFadePx = float.IsNaN(node.TrailEntryFadePx) || float.IsInfinity(node.TrailEntryFadePx)
                    ? 0f : Mathf.Clamp(node.TrailEntryFadePx, 0f, 500f);
                node.ReleaseFadeDuration = float.IsNaN(node.ReleaseFadeDuration) ? 0.5f : Mathf.Clamp(node.ReleaseFadeDuration, 0f, 5f);
            }
            // Per-GROUP caps: each layer group (and the ungrouped bucket) gets its own key-like
            // and unbound-image budgets — a 108K preset group no longer eats every other group's
            // allowance. Stat panels count toward their group's key-like pool. /
            // 按组上限：每个图层组（与未分组桶）各有一份按键类/未绑定图片预算——108K 预设组
            // 不再吃光其它组的额度。面板计入所在组的按键类池。
            var keyLikeByGroup = new Dictionary<string, int>();
            var imagesByGroup = new Dictionary<string, int>();
            int GroupCount(Dictionary<string, int> map, string g)
            {
                return map.TryGetValue(g, out int v) ? v : 0;
            }
            for (int i = nodes.Count - 1; i >= 0; i--)
            {
                FmNode node = nodes[i];
                string g = node.GroupId ?? "";
                if (node.NodeType == 3 && !CustomNodeHasKey(node))
                {
                    int im = GroupCount(imagesByGroup, g) + 1;
                    imagesByGroup[g] = im;
                    if (im > 8) nodes.RemoveAt(i);
                }
                else
                {
                    int k = GroupCount(keyLikeByGroup, g) + 1;
                    keyLikeByGroup[g] = k;
                    if (k > CustomKeyNodeCap) nodes.RemoveAt(i);
                }
            }
            // Layer groups: drop null/degenerate entries and ungroup dangling references. /
            // 图层组：剔除空/退化条目，悬空引用取消分组。
            List<FmLayerGroup> groups = Settings.Data.LayerGroups;
            if (groups == null) Settings.Data.LayerGroups = groups = new List<FmLayerGroup>();
            for (int i = groups.Count - 1; i >= 0; i--)
                if (groups[i] == null || string.IsNullOrEmpty(groups[i].Id)) groups.RemoveAt(i);
            foreach (FmNode node in nodes)
                if (!string.IsNullOrEmpty(node.GroupId) && !groups.Exists(g => g.Id == node.GroupId))
                    node.GroupId = "";

            // Auto-generated groups are pruned with their last member. A group explicitly
            // created (or saved) while empty remains available for assignment after redo.
            for (int i = groups.Count - 1; i >= 0; i--)
            {
                var group = groups[i];
                if (!group.KeepWhenEmpty && !keyLikeByGroup.ContainsKey(group.Id) && !imagesByGroup.ContainsKey(group.Id))
                    groups.RemoveAt(i);
            }
        }

        private static int AllocateUniqueCustomNodeId()
        {
            int candidate = Math.Max(1, Settings.Data.CustomNodeNextId);
            while (reservedNodeIds.Contains(candidate) || seenNodeIds.Contains(candidate))
                candidate = candidate == int.MaxValue ? 1 : candidate + 1;

            reservedNodeIds.Add(candidate);
            Settings.Data.CustomNodeNextId = candidate == int.MaxValue ? int.MaxValue : candidate + 1;
            return candidate;
        }

        /// <summary>Key-like node count within ONE group ("" = ungrouped bucket). /
        /// 单个组内的按键类节点数（"" = 未分组桶）。</summary>
        private static int KeyLikeCountInGroup(string groupId)
        {
            string g = groupId ?? "";
            int c = 0;
            foreach (FmNode n in Settings.Data.CustomNodes)
            {
                if (n == null || (n.GroupId ?? "") != g) continue;
                if (n.NodeType != 3 || CustomNodeHasKey(n)) c++;
            }
            return c;
        }

        /// <summary>Unbound decorative-image count within ONE group. /
        /// 单个组内的未绑定装饰图片数。</summary>
        private static int UnboundImageCountInGroup(string groupId)
        {
            string g = groupId ?? "";
            int c = 0;
            foreach (FmNode n in Settings.Data.CustomNodes)
            {
                if (n == null || (n.GroupId ?? "") != g || n.NodeType != 3) continue;
                if (!CustomNodeHasKey(n)) c++;
            }
            return c;
        }

        private static int CustomKeyNodeCount()
        {
            int count = 0;
            foreach (FmNode node in Settings.Data.CustomNodes)
                if (CustomNodeHasKey(node) && CustomNodeVisible(node)) count++;
            return count; // per-group caps enforced in EnsureCustomNodes / 按组上限由 EnsureCustomNodes 执行
        }

        /// <summary>Runtime center Y of a node: stored top-left origin converted to the overlay's
        /// bottom-left pivot. / 节点运行时中心 Y：存储的左上原点换算为覆盖层左下轴心。</summary>
        private static float CustomNodeCenterY(FmNode node)
        {
            return 1080f - node.Y - node.Height * 0.5f;
        }

        /// <summary>All CREATED runtime keys of a stat type (custom layouts may carry several
        /// panels — one per visible layer group; hidden groups' nodes are never created). Fixed
        /// layouts return an empty list — they use the single Kps/Total refs. /
        /// 某面板类型的全部已创建运行时按键（自定义布局可携带多块——每个可见图层组各一；
        /// 隐藏组的节点不会创建）。固定布局返回空列表——它们用单一 Kps/Total 引用。</summary>
        // Shared scratch list for StatKeys: every one of its call sites foreach-es the result
        // to completion before the next call (verified: sequential, never nested), so a reused
        // buffer is safe and the per-frame "new List" allocations stop. Callers must not hold
        // the returned reference. / StatKeys 的共享暂存列表：全部调用点都在下一次调用前
        // foreach 完毕（已核实：顺序、无嵌套），复用缓冲安全，同时消灭每帧 new List 分配。
        // 调用方不得持有返回引用。
        private readonly List<Key> statKeyBuffer = new List<Key>(8);

        /// <summary>Per-type panel lists, plus the Keys array instance they were derived from.
        /// StatKeys used to rescan every slot on every call, and the per-frame KPS/Total refresh
        /// calls it once per type — so a 112-slot custom document paid ~224 reference checks per
        /// frame purely to rediscover an unchanging set. Keying validity on the array IDENTITY
        /// (not on "did someone remember to clear it") makes the cache self-healing: any rebuild
        /// that assigns a fresh Keys array invalidates it automatically.
        /// 按面板类型缓存的列表 + 其来源 Keys 数组实例。StatKeys 此前每次调用都重新扫描全部槽位，
        /// 而逐帧 KPS/Total 刷新每种类型各调一次——112 槽自定义文档每帧因此要付约 224 次引用
        /// 检查去重新发现一个不会变化的集合。以**数组身份**（而非「有没有人记得清缓存」）作为
        /// 有效性判据，使缓存自愈：任何重新赋值 Keys 数组的重建都会自动失效。</summary>
        private readonly List<Key>[] statKeyCache = { new List<Key>(4), new List<Key>(4), new List<Key>(4) };
        private Key[] statKeyCacheSource;

        private List<Key> StatKeys(int type)
        {
            if (type < 0 || type >= statKeyCache.Length) return statKeyBuffer;
            if (Keys == null) return statKeyBuffer;
            if (!ReferenceEquals(statKeyCacheSource, Keys))
            {
                statKeyCacheSource = Keys;
                for (int t = 0; t < statKeyCache.Length; t++) statKeyCache[t].Clear();
                for (int i = 0; i < Keys.Length; i++)
                {
                    Key k = Keys[i];
                    if (k == null || k.CustomNode == null) continue;
                    int nodeType = k.CustomNode.NodeType;
                    if (nodeType < 0 || nodeType >= statKeyCache.Length) continue;
                    statKeyCache[nodeType].Add(k);
                }
            }
            return statKeyCache[type];
        }

        /// <summary>Show/hide every stat panel (streamer mode). Custom layouts iterate all
        /// created panels; fixed layouts toggle the single refs. / 显隐全部面板（主播模式）。
        /// 自定义布局遍历全部已创建面板；固定布局切换单一引用。</summary>
        private void SetStatsVisible(bool active)
        {
            if (IsCustomLayout)
            {
                foreach (Key k in StatKeys(1)) SetKeyObjectActive(k, active);
                foreach (Key k in StatKeys(2)) SetKeyObjectActive(k, active);
            }
            else
            {
                SetKeyObjectActive(Kps, active);
                SetKeyObjectActive(Total, active);
            }
        }

        private void InitializeCustomLayout()
        {
            List<FmNode> nodes = Settings.Data.CustomNodes;
            KvVideoTextureManager.BeginBuild(Settings.Data);
            try
            {
            // Stat panels draw after the key slots, one shape slot each. /
            // 面板排在按键槽位之后绘制，各占一个形状槽。
            customStatSlotCursor = Keys.Length;
            customGroupPresses.Clear();
            customKpsGroups.Clear();
            customImageRects.Clear();
            customImageRaws.Clear();
            animatedImages.Clear();
            customGlowImages.Clear();
            customVideoFallbackApplied.Clear();
            // Normalize a legacy/drifted global Total against the node document before the first
            // panel refresh. / 首次刷新面板前，按节点文档归一化旧版或漂移的全局 Total。
            RecalculateCustomTotalCount();
            // The "already shown" caches live on Key (LastShownStatKps/LastShownTotal) and are
            // rebuilt with the overlay — keys are recreated on every rebuild, so nothing to clear.
            // 「已显示」缓存挂在 Key 上（LastShownStatKps/LastShownTotal），随覆盖层重建——
            // 每次重建按键都是新建的，无需清理。
            // Slot nodes in Depth order so the merged mesh draws lowest Depth first. /
            // 按 Depth 排序分配槽位，使合并 mesh 从低 Depth 先画。
            List<FmNode> slotNodes = nodes
                .Where(CustomNodeVisible)
                .Where(CustomNodeHasKey)
                .OrderBy(n => n.Depth)
                .Take(MaxVisibleCustomKeySlots)
                .ToList();
            customKpsGroups.UnionWith(CollectCustomKpsGroups(slotNodes));
            int slot = 0;
            int runStart = 0;
            KeyShapeLayer run = keyShapeLayer;
            bool afterIcon = false;
            foreach (FmNode node in slotNodes)
            {
                if (afterIcon && node.NodeType != 3 && run != null)
                {
                    // Insert the next shapes after the previous icon's TextRoot and before
                    // this key's texts. Image nodes draw their bodies in the separate image layer.
                    run.SetDrawSlots(Keys, runStart, slot);
                    run = AppendCustomShapeRun(run);
                    runStart = slot;
                    afterIcon = false;
                }
                Key key = CreateCustomKey(node, slot);
                Keys[slot++] = key;
                if (key.DmNoteIcon != null) afterIcon = true;
            }
            if ((afterIcon || runStart != 0) && run != null)
                run.SetDrawSlots(Keys, runStart, slot);
            // Dedicated Kps/Total references point at their nodes' keys (created above). /
            // 专用 Kps/Total 引用指向上面创建的对应节点按键。
            Kps = slotNodes.FirstOrDefault(n => n.NodeType == 1)?.RuntimeKey;
            Total = slotNodes.FirstOrDefault(n => n.NodeType == 2)?.RuntimeKey;
            // Unbound image nodes are pure decoration. / 未绑定按键的图片节点为纯装饰。
            // The Take(2048) matches the key-slot loop above and is NOT redundant with it: a node is
            // EITHER a key slot OR a decoration, so the cap there never bounded this loop. Without
            // one, a document full of unbound image nodes created one GameObject + one texture each.
            // 此处的 Take(2048) 与上方按键槽位循环一致，且**不**冗余：一个节点要么是按键槽位、
            // 要么是装饰，上限管不到这个循环。没有它，满是未绑定图片节点的文档会为每个节点创建
            // 一个 GameObject + 一张贴图。
            int decorationCount = 0;
            foreach (FmNode node in nodes)
            {
                if (node == null || node.NodeType != 3 || CustomNodeHasKey(node) || !CustomNodeVisible(node)) continue;
                if (decorationCount++ >= 2048) break;
                CreateCustomImageObject(node);
                ApplyCustomGlow(node, false);
            }
            OrderCustomImageRects();
            }
            finally
            {
                // EndBuild retires the players this pass did not stamp. Without the finally, any
                // throw between BeginBuild and here (a malformed node, a failed texture load) left
                // the generation bumped but the sweep un-run: every player created in this pass and
                // every player from the previous one stayed alive decoding with nothing on screen.
                // EndBuild 回收本次未打标的播放器。没有 finally 时，BeginBuild 与此处之间的任何
                // 异常（节点数据异常、贴图加载失败）都会让代次已自增而回收未执行：本轮创建的与
                // 上一轮遗留的播放器全部继续解码，屏幕上却什么都没有。
                KvVideoTextureManager.EndBuild();
            }
        }

        private KeyShapeLayer AppendCustomShapeRun(KeyShapeLayer previous)
        {
            RectTransform background = CreateFullStretchRect("KeyShapes", textLayer);
            var run = background.gameObject.AddComponent<KeyShapeLayer>();
            var outline = CreateFullStretchRect("KeyOutlines", background).gameObject.AddComponent<KeyShapeLayer>();
            previous.AttachNextRun(run, outline);
            return run;
        }

        private void ApplyCustomGlow(FmNode node, bool pressed)
        {
            if (node == null || keyGlowLayer == null) return;
            Image image;
            bool usePressedGlow = pressed && node.GlowPressedOverride;
            float rawSize = usePressedGlow ? node.GlowSizePressed : node.GlowSize;
            float rawOpacity = usePressedGlow ? node.GlowOpacityPressed : node.GlowOpacity;
            float size = float.IsNaN(rawSize) || float.IsInfinity(rawSize)
                ? 20f : Mathf.Clamp(rawSize, 0f, 50f);
            float opacity = float.IsNaN(rawOpacity) || float.IsInfinity(rawOpacity)
                ? 0.7f : Mathf.Clamp01(rawOpacity);
            bool visible = CustomNodeVisible(node);
            if (!visible || node.IsDmNoteTransparent(pressed) || !node.UseGlow || size <= 0f)
            {
                if (customGlowImages.TryGetValue(node, out image) && image != null)
                    image.enabled = false;
                return;
            }

            if (!customGlowImages.TryGetValue(node, out image) || image == null)
            {
                GameObject glowObject = new GameObject("Glow_" + node.Id);
                glowObject.transform.SetParent(keyGlowLayer, false);
                RectTransform rect = glowObject.AddComponent<RectTransform>();
                rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0f, 1f);
                if (node.UseDmNoteLayout) rect.pivot = new Vector2(.5f, .5f);
                image = glowObject.AddComponent<Image>();
                image.sprite = GetCustomGlowSprite();
                image.type = Image.Type.Sliced;
                image.raycastTarget = false;
                customGlowImages[node] = image;
            }

            float pad = Mathf.Max(2f, size);
            RectTransform glowRect = (RectTransform)image.transform;
            Vector2 wantedPos = new Vector2(node.X - pad, -(node.Y - pad));
            if (node.UseDmNoteLayout)
            {
                wantedPos = new Vector2(node.X + node.Width * .5f, -node.Y - node.Height * .5f);
                glowRect.localRotation = Quaternion.Euler(0f, 0f, pressed && node.UsePressedRotation ? node.RotationZPressed : node.RotationZ);
            }
            Vector2 wantedSize = new Vector2(node.Width + pad * 2f, node.Height + pad * 2f);
            // This runs on EVERY press/release. Writing anchoredPosition/sizeDelta/sibling index
            // unconditionally dirties the canvas batch for a rect that almost never moved; only the
            // actual press-dependent values (colour) are expected to change.
            // 该方法每次按压/松开都会调用：无条件写位置/尺寸/兄弟序号会白白弄脏 canvas 批次，
            // 而这些值几乎不变；真正随按压变化的只有颜色。
            if (glowRect.anchoredPosition != wantedPos) glowRect.anchoredPosition = wantedPos;
            if (glowRect.sizeDelta != wantedSize) glowRect.sizeDelta = wantedSize;
            int wantedSibling = Mathf.Clamp(node.Depth, 0, 60);
            if (glowRect.GetSiblingIndex() != wantedSibling) glowRect.SetSiblingIndex(wantedSibling);

            Color body = node.NodeType == 3
                ? (node.UseCustomColor ? NodeColor(node.Outline, Settings.Data.Outline) : Settings.Data.Outline)
                : node.NodeType == 1
                    ? (node.UseCustomColor ? NodeColor(node.Bg, Settings.Data.KpsBackground) : Settings.Data.KpsBackground)
                    : node.NodeType == 2
                        ? (node.UseCustomColor ? NodeColor(node.Bg, Settings.Data.TotalBackground) : Settings.Data.TotalBackground)
                        : node.UseCustomColor
                            ? NodeColor(pressed ? node.BgPressed : node.Bg,
                                pressed ? Settings.Data.BackgroundClicked : Settings.Data.Background)
                            : (pressed ? Settings.Data.BackgroundClicked : Settings.Data.Background);
            bool followBody = usePressedGlow ? node.GlowFollowBodyPressed : node.GlowFollowBody;
            float[] glowColor = usePressedGlow ? node.GlowColorPressed : node.GlowColor;
            Color glow = followBody ? body : NodeColor(glowColor, body);
            glow.a *= opacity;
            image.enabled = true;
            image.color = glow;
        }

        private void ApplyCustomBackgroundGradient(FmNode node, bool pressed)
        {
            if (node == null || keyShapeLayer == null || node.RuntimeKey == null) return;
            int slot = node.RuntimeKey.shapeSlot;
            // slot < 0 means the node has no shape slot at all (unbound image / stat panel), so there
            // is nothing to clear — calling the setter with a negative index was a dead call.
            // slot<0 表示节点没有形状槽位（未绑定图片/面板），无需清理；此前是无效调用。
            if (slot < 0) return;
            if (node.IsDmNoteTransparent(pressed))
            {
                keyShapeLayer.SetGradientPaint(slot, false, null);
                keyShapeLayer.SetBackgroundGradient(slot, false, Color.clear, Color.clear);
                return;
            }
            if (!node.UseBackgroundGradient)
            {
                keyShapeLayer.SetGradientPaint(slot, false, null);
                keyShapeLayer.SetBackgroundGradient(slot, false, Color.white, Color.white);
                return;
            }

            Color normal = node.NodeType == 1
                ? node.UseCustomColor ? NodeColor(node.Bg, Settings.Data.KpsBackground) : Settings.Data.KpsBackground
                : node.NodeType == 2
                    ? node.UseCustomColor ? NodeColor(node.Bg, Settings.Data.TotalBackground) : Settings.Data.TotalBackground
                    : node.UseCustomColor ? NodeColor(node.Bg, Settings.Data.Background) : Settings.Data.Background;
            Color active = node.NodeType == 1 || node.NodeType == 2
                ? normal
                : node.UseCustomColor
                    ? NodeColor(node.BgPressed, Settings.Data.BackgroundClicked)
                    : Settings.Data.BackgroundClicked;
            bool usePressed = pressed && node.UsePressedBackgroundGradient;
            Color top = NodeColor(usePressed ? node.BackgroundGradientTopPressed : node.BackgroundGradientTop,
                usePressed ? active : normal);
            Color bottom = NodeColor(usePressed ? node.BackgroundGradientBottomPressed : node.BackgroundGradientBottom,
                usePressed ? active : normal);
            keyShapeLayer.SetGradientPaint(slot, false, node.GetShapeGradientPaint(false, pressed));
            keyShapeLayer.SetBackgroundGradient(slot, true, top, bottom);
        }

        private void ApplyCustomOutlineGradient(FmNode node, bool pressed)
        {
            if (node == null || keyShapeLayer == null || node.RuntimeKey == null) return;
            int slot = node.RuntimeKey.shapeSlot;
            if (slot < 0) return;
            if (node.IsDmNoteTransparent(pressed))
            {
                keyShapeLayer.SetGradientPaint(slot, true, null);
                keyShapeLayer.SetOutlineGradient(slot, false, Color.clear, Color.clear);
                return;
            }

            Color normal = node.NodeType == 1
                ? node.UseCustomColor ? NodeColor(node.Outline, Settings.Data.KpsOutline) : Settings.Data.KpsOutline
                : node.NodeType == 2
                    ? node.UseCustomColor ? NodeColor(node.Outline, Settings.Data.TotalOutline) : Settings.Data.TotalOutline
                    : node.UseCustomColor ? NodeColor(node.Outline, Settings.Data.Outline) : Settings.Data.Outline;
            Color active = node.NodeType == 1
                ? node.UseCustomColor ? NodeColor(node.OutlinePressed, normal) : normal
                : node.NodeType == 2
                    ? node.UseCustomColor ? NodeColor(node.OutlinePressed, normal) : normal
                    : node.UseCustomColor
                        ? NodeColor(node.OutlinePressed, Settings.Data.OutlineClicked)
                        : Settings.Data.OutlineClicked;

            // The vertical outline gradient and the per-side palette are INDEPENDENT switches —
            // either can be on alone. The gradient branch therefore must NOT return early: the
            // old early return swallowed everything below it, which would have made the per-side
            // colours unreachable whenever the gradient was off (the common case).
            // 垂直描边渐变与逐边调色板是**互相独立**的开关——任一可单独开启。故渐变分支**不得**
            // 提前返回：旧的提前返回会把下面的一切吞掉，那会让逐边颜色在渐变关闭时（常见情形）
            // 永远无法生效。
            bool usePressed = pressed && node.UsePressedOutlineGradient;
            keyShapeLayer.SetGradientPaint(slot, true, node.GetShapeGradientPaint(true, pressed));
            if (!node.UseOutlineGradient)
                keyShapeLayer.SetOutlineGradient(slot, false, Color.white, Color.white);
            else
                keyShapeLayer.SetOutlineGradient(slot, true,
                    NodeColor(usePressed ? node.OutlineGradientTopPressed : node.OutlineGradientTop, usePressed ? active : normal),
                    NodeColor(usePressed ? node.OutlineGradientBottomPressed : node.OutlineGradientBottom, usePressed ? active : normal));

            // Per-side / per-corner border colours (FreeMake only). While they are on they cover
            // the whole border, including the outline gradient — that is the point of an
            // override. While the key is HELD the classic pressed outline colour takes over, so
            // the press feedback survives instead of being frozen out by the palette.
            // 逐边/逐角描边色（仅 FreeMake）。启用时它们覆盖整圈描边（含描边渐变）——这正是
            // 「覆盖」的含义。按住期间回到经典的按压描边色，故按压反馈得以保留，不会被调色板
            // 冻住。
            bool sidesActive = node.UseBorderSideColors && !pressed;
            keyShapeLayer.SetBorderSideColors(slot, sidesActive,
                NodeColor(node.BorderSideTop, normal),
                NodeColor(node.BorderSideRight, normal),
                NodeColor(node.BorderSideBottom, normal),
                NodeColor(node.BorderSideLeft, normal),
                NodeColor(node.BorderCornerTopLeft, normal),
                NodeColor(node.BorderCornerTopRight, normal),
                NodeColor(node.BorderCornerBottomRight, normal),
                NodeColor(node.BorderCornerBottomLeft, normal));
        }

        private void ApplyFixedBackgroundGradients()
        {
            if (IsCustomLayout || keyShapeLayer == null || Keys == null) return;
            for (int i = 0; i < Keys.Length; i++)
                ApplyFixedBackgroundGradient(Keys[i], Keys[i] != null && Keys[i].isPressed);
            ApplyFixedBackgroundGradient(Kps, Kps != null && Kps.isPressed);
            ApplyFixedBackgroundGradient(Total, Total != null && Total.isPressed);
        }

        private void ApplyFixedBackgroundGradient(Key key, bool pressed)
        {
            if (IsCustomLayout || key == null || keyShapeLayer == null) return;
            ProfileData d = Settings.Data;
            bool usePressed = pressed && d.FixedBackgroundGradientPressedOverride;
            keyShapeLayer.SetBackgroundGradient(key.shapeSlot, d.EnableFixedBackgroundGradient,
                usePressed ? d.FixedBackgroundGradientTopPressed : d.FixedBackgroundGradientTop,
                usePressed ? d.FixedBackgroundGradientBottomPressed : d.FixedBackgroundGradientBottom);
        }

        private void ApplyFixedOutlineGradients()
        {
            if (IsCustomLayout || keyShapeLayer == null || Keys == null) return;
            for (int i = 0; i < Keys.Length; i++)
                ApplyFixedOutlineGradient(Keys[i], Keys[i] != null && Keys[i].isPressed);
            ApplyFixedOutlineGradient(Kps, Kps != null && Kps.isPressed);
            ApplyFixedOutlineGradient(Total, Total != null && Total.isPressed);
        }

        private void ApplyFixedOutlineGradient(Key key, bool pressed)
        {
            if (IsCustomLayout || key == null || keyShapeLayer == null) return;
            ProfileData d = Settings.Data;
            bool usePressed = pressed && d.FixedOutlineGradientPressedOverride;
            keyShapeLayer.SetOutlineGradient(key.shapeSlot, d.EnableFixedOutlineGradient,
                usePressed ? d.FixedOutlineGradientTopPressed : d.FixedOutlineGradientTop,
                usePressed ? d.FixedOutlineGradientBottomPressed : d.FixedOutlineGradientBottom);
        }

        private void ApplyFixedKeyGlows()
        {
            if (IsCustomLayout)
            {
                ClearFixedGlowImages();
                return;
            }
            if (keyGlowLayer == null || Keys == null) return;
            keyGlowLayer.SetSiblingIndex(0);
            for (int i = 0; i < Keys.Length; i++)
                ApplyFixedGlow(Keys[i], i, Keys[i] != null && Keys[i].isPressed);
            ApplyFixedGlow(Kps, -1, Kps != null && Kps.isPressed);
            ApplyFixedGlow(Total, -2, Total != null && Total.isPressed);
        }

        private void ApplyFixedGlow(Key key, int index, bool pressed)
        {
            if (key == null) return;
            ProfileData d = Settings.Data;
            bool usePressedGlow = pressed && d.FixedKeyGlowPressedOverride;
            float rawSize = usePressedGlow ? d.FixedKeyGlowSizePressed : d.FixedKeyGlowSize;
            float rawOpacity = usePressedGlow ? d.FixedKeyGlowOpacityPressed : d.FixedKeyGlowOpacity;
            float size = float.IsNaN(rawSize) || float.IsInfinity(rawSize)
                ? 20f : Mathf.Clamp(rawSize, 0f, 50f);
            float opacity = float.IsNaN(rawOpacity) || float.IsInfinity(rawOpacity)
                ? 0.7f : Mathf.Clamp01(rawOpacity);
            bool visible = key.visuals == null || key.visuals.gameObject.activeSelf;
            Image image;
            if (!visible || !d.EnableFixedKeyGlow || size <= 0f || keyGlowLayer == null)
            {
                if (fixedGlowImages.TryGetValue(key, out image) && image != null)
                    image.enabled = false;
                return;
            }

            RectTransform source = key.transform as RectTransform;
            if (source == null) return;
            if (!fixedGlowImages.TryGetValue(key, out image) || image == null)
            {
                GameObject glowObject = new GameObject("GlowFixed_" + index);
                glowObject.transform.SetParent(keyGlowLayer, false);
                RectTransform rect = glowObject.AddComponent<RectTransform>();
                // Anchors/pivot mirror the key root and never change for the life of the key, so
                // they are copied once here instead of on every press.
                // 锚点/轴心与按键根一致且终生不变，只在建时复制一次，不再每次按压都写。
                rect.anchorMin = source.anchorMin;
                rect.anchorMax = source.anchorMax;
                rect.pivot = source.pivot;
                image = glowObject.AddComponent<Image>();
                image.sprite = GetCustomGlowSprite();
                image.type = Image.Type.Sliced;
                image.raycastTarget = false;
                fixedGlowImages[key] = image;
            }

            float pad = Mathf.Max(2f, size);
            RectTransform glowRect = (RectTransform)image.transform;
            Vector2 wantedPos = new Vector2(source.anchoredPosition.x - pad, source.anchoredPosition.y);
            Vector2 wantedSize = new Vector2(source.sizeDelta.x + pad * 2f, source.sizeDelta.y + pad * 2f);
            // Called on every press/release like the FreeMake path: skip unchanged rect writes so an
            // unchanged key does not dirty the canvas batch for nothing.
            // 同样每次按压都会调用：未变化的矩形不重写，避免无谓地弄脏 canvas 批次。
            if (glowRect.anchoredPosition != wantedPos) glowRect.anchoredPosition = wantedPos;
            if (glowRect.sizeDelta != wantedSize) glowRect.sizeDelta = wantedSize;
            int wantedSibling = Mathf.Clamp(index >= 0 ? index : index == -1 ? 62 : 63, 0, 63);
            if (glowRect.GetSiblingIndex() != wantedSibling) glowRect.SetSiblingIndex(wantedSibling);

            Color body = FixedGlowBodyColor(index, pressed, d);
            bool followBody = usePressedGlow ? d.FixedKeyGlowFollowBodyPressed : d.FixedKeyGlowFollowBody;
            Color glow = followBody ? body : (usePressedGlow ? d.FixedKeyGlowColorPressed : d.FixedKeyGlowColor);
            glow.a *= opacity;
            image.color = glow;
            image.enabled = true;
        }

        private static Color FixedGlowBodyColor(int index, bool pressed, ProfileData d)
        {
            if (index == -1) return d.KpsBackground;
            if (index == -2) return d.TotalBackground;
            if (KeyViewer.IsFullKeyboard)
            {
                bool unified = d.EnableFullKeyboardUnifiedColor;
                return pressed
                    ? (unified ? d.FullKeyboardBackgroundClicked : d.BackgroundClicked)
                    : (unified ? d.FullKeyboardBackground : d.Background);
            }
            if (d.EnablePerKeyColors && d.PerKeyBackground != null && d.PerKeyBackgroundClicked != null
                && index >= 0 && index < d.PerKeyBackground.Length && index < d.PerKeyBackgroundClicked.Length)
                return pressed ? d.PerKeyBackgroundClicked[index] : d.PerKeyBackground[index];
            return pressed ? d.BackgroundClicked : d.Background;
        }

        private void SetFixedGlowVisible(Key key, bool visible)
        {
            if (key == null) return;
            if (fixedGlowImages.TryGetValue(key, out Image image) && image != null)
                image.enabled = visible && Settings.Data.EnableFixedKeyGlow;
        }

        private void ClearFixedGlowImages()
        {
            foreach (Image image in fixedGlowImages.Values)
                if (image != null) Destroy(image.gameObject);
            fixedGlowImages.Clear();
        }

        private Key CreateCustomKey(FmNode node, int slot)
        {
            float cy = CustomNodeCenterY(node);
            bool isStat = node.NodeType == 1 || node.NodeType == 2;
            bool isImage = node.NodeType == 3;
            byte rainByte = CustomRainRowByte(node);
            bool statHideLabel = false;
            Key key;
            if (isStat)
            {
                // KPS/Total panels use the dedicated -1/-2 indices so the full KPS/Total
                // machinery applies (SetKpsTotalDisplay etc.). The text mode comes from
                // StatTextMode — the node's layout override (UseCustomStatLayout) or the global
                // toggles. / KPS/Total 面板使用专属 -1/-2 索引，使完整 KPS/Total 机制生效
                //（SetKpsTotalDisplay 等）。文本模式来自 StatTextMode——节点的布局覆盖
                //（UseCustomStatLayout）或全局开关。
                StatTextMode(node, out bool statSlim, out bool statCentered, out bool statStacked, out statHideLabel);
                key = CreateKey(node.NodeType == 1 ? -1 : -2, node.X, cy, node.Width, -1, statSlim, true, node.Height, false, statHideLabel, statCentered, statStacked, customStatSlotCursor++, node.IndependentStatTextPositions);
            }
            else
            {
                key = CreateKey(slot, node.X, cy, node.Width,
                    node.RainEnabled ? rainByte : -1, false, true, node.Height);
            }
            key.CustomNode = node;
            node.RuntimeKey = key;
            if (node.NodeType == 0 && !string.IsNullOrWhiteSpace(node.DmNoteIconPath))
                CreateDmNoteIcon(key, node);

            if (isImage)
            {
                // Image keys draw no box — the RawImage replaces the shape-layer slot (kept
                // assigned but invisible so rain-follow press scaling still has an index). /
                // 图片按键不画盒子——RawImage 取代形状层槽位（槽位保留但不可见，使雨滴跟随
                // 的按压缩放仍有索引可用）。
                if (keyShapeLayer != null && key.shapeSlot >= 0)
                    keyShapeLayer.SetVisible(key.shapeSlot, false);
                CreateCustomImageObject(node, key);
                // Still apply the text/glow side of the color pass: image nodes were previously
                // skipped entirely, so their node glow and text colors only appeared after the
                // FIRST key press (unbound decorations applied them right away, which made the two
                // FreeMake paths inconsistent). ApplyCustomKeyColors already skips the box colors
                // for NodeType 3. / 图片节点仍要走文字与光效部分：此前整条分支被跳过，节点光效
                // 与文字色要等第一次按压才生效（未绑定装饰却立即生效，两条路径不一致）。
                ApplyCustomKeyColors(key, node, false);
            }
            else if (!isStat)
            {
                ApplyCustomKeyColors(key, node, false);
            }
            else
            {
                ApplyCustomSpecialColors(key, node, false);
            }

            key.rainColor = node.UseCustomRainColor
                ? NodeColor(node.RainColorBottom, rainSystem.GetRainColor(rainByte))
                : rainSystem.GetRainColor(rainByte);
            // The TOP stop used to be mirrored into a key.rainColorTop field here, but nothing ever
            // read it — the rain system resolves the node's top colour straight from CustomNode (see
            // ResolveRainTopColor), precisely so a live colour edit could not go stale. Keeping the
            // write meant a second, dead copy of the same value that the next person would assume
            // was live and debug the wrong field.
            // 顶色色标此前在此镜像进 key.rainColorTop 字段，但**从无任何读取点**——雨滴系统直接
            // 从 CustomNode 解析节点顶色（见 ResolveRainTopColor），正是为了避免就地改色变陈旧。
            // 保留那次写入等于多了一份同值的死副本，下一个人会以为它是活的、从而查错字段。
            key.rainOffsetX = Mathf.Clamp(node.RainOffsetX, -2000f, 2000f);

            // Creation and scene/font refresh share the same auto-size ceiling. LabelScale is
            // applied separately by the text transform; it must not inversely raise this ceiling.
            // 创建与场景/字体刷新共用字号上限；标签缩放由文字变换单独应用，不反向抬高上限。
            // Count text, including single-text stat panels, retains its existing sizing rule.
            // 计数文字（含单文本统计面板）保留既有字号规则。
            key.text.fontSizeMax = ResolveCustomFontSizeMax(node, false, key.value != null, Settings.Data.KeyFontSize);
            if (key.value != null)
                key.value.fontSizeMax = ResolveCustomFontSizeMax(node, true, true, Settings.Data.KeyFontSize);
            // Same gate as the material in UpdateAllFonts: a node inherits the global font style
            // until it opts in, and never cancels it by default. Un-gated here, a profile with a
            // bold global and all-zero node flags rendered every key unbold while the per-node
            // control the user could see had no effect at all.
            // 与 UpdateAllFonts 里材质同一把门控：节点在勾选之前继承全局字体样式，绝不默认取消。
            // 不加门控时，一份「全局粗体、节点全 0」的配置会让每个按键都渲染成常规体，而界面上
            // 那个用户看得见的节点控件却完全没有作用。
            bool nodeHasStyle = node.UseCustomTextStyle;
            FontStyles nodeFontStyle = nodeHasStyle
                ? (FontStyles)node.FontStyleFlags
                : (FontStyles)Settings.Data.FontStyleFlags;
            key.text.fontStyle = nodeFontStyle;
            if (key.value != null)
                key.value.fontStyle = nodeHasStyle && node.UseCustomCountFontStyle
                    ? (FontStyles)node.CountFontStyleFlags
                    : nodeFontStyle;
            if (!isStat)
            {
                UpdateCustomKeyLabel(key, node, false);
                if (key.value != null) key.value.text = node.PerKeyKps ? "0" : FormatCount(node.Count, node);
            }
            ApplyCustomShapeStyle(key, node);
            ApplyCustomTextStyles(key, node);
            if (!statHideLabel) LayoutCustomTexts(key, node);
            LayoutDmNoteOutsideCounter(key, node);
            ApplyCustomTextOffsets(key, node);
            ApplyCustomGlow(node, false);
            return key;
        }

        private static void LayoutDmNoteOutsideCounter(Key key, FmNode node)
        {
            if (key?.value == null || node == null || !node.DmNoteCounterOutside) return;
            RectTransform rect = key.value.rectTransform;
            Vector2 textSize = rect.sizeDelta;
            rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(0.5f, 0.5f);
            rect.anchoredPosition = ResolveDmNoteOutsideCounterPosition(node, key.keySize, textSize);
            key.value.alignment = TextAlignmentOptions.Center;
        }

        internal static Vector2 ResolveDmNoteOutsideCounterPosition(FmNode node, Vector2 keySize, Vector2 textSize)
        {
            float gap = Mathf.Clamp(node.DmNoteCounterOutsideGap, 0f, 500f);
            float halfWidth = keySize.x * 0.5f;
            float halfHeight = keySize.y * 0.5f;
            float halfTextHeight = textSize.y * 0.5f;
            switch (node.DmNoteCounterOutsideAlign)
            {
                case "bottom": return new Vector2(0f, -halfHeight - gap + halfTextHeight);
                case "left": return new Vector2(-halfWidth - gap - textSize.x * 0.5f, 0f);
                case "right": return new Vector2(halfWidth + gap + textSize.x * 0.5f, 0f);
                default: return new Vector2(0f, halfHeight + gap - halfTextHeight);
            }
        }

        /// <summary>Re-layout label/count texts after HideLabel/HideCount: hiding the count
        /// centers the label across the whole box (the same look as the fixed layout's
        /// hide-main-count), and hiding the label centers the count. / HideLabel/HideCount
        /// 切换后重排标签/计数文本：隐藏计数后标签居中占满整框（与固定布局的隐藏主键计数
        /// 同款观感），隐藏文字后计数居中。</summary>
        private static void LayoutCustomTexts(Key key, FmNode node)
        {
            if (key.text == null) return;
            bool hideLabel = node.HideLabel;
            bool hideCount = node.HideCount;
            if (key.value != null) key.value.gameObject.SetActive(!hideCount);
            key.text.gameObject.SetActive(!hideLabel);
            if (hideCount && !hideLabel)
            {
                RectTransform lt = key.text.rectTransform;
                lt.anchorMin = lt.anchorMax = lt.pivot = new Vector2(0.5f, 0.5f);
                lt.anchoredPosition = Vector2.zero;
                lt.sizeDelta = new Vector2(key.keySize.x - 4f, key.keySize.y - 4f);
                key.text.alignment = TextAlignmentOptions.Center;
            }
            else if (hideLabel && !hideCount && key.value != null)
            {
                RectTransform vt = key.value.rectTransform;
                vt.anchorMin = vt.anchorMax = vt.pivot = new Vector2(0.5f, 0.5f);
                vt.anchoredPosition = Vector2.zero;
                vt.sizeDelta = new Vector2(key.keySize.x - 4f, key.keySize.y - 4f);
                key.value.alignment = TextAlignmentOptions.Center;
            }
        }

        internal static Vector2 ResolveCustomTextRestPosition(FmNode node, Vector2 neutralBase, bool countText)
            => neutralBase + (countText ? new Vector2(node.CountOffsetX, node.CountOffsetY)
                : new Vector2(node.LabelOffsetX, node.LabelOffsetY));

        private static void ApplyCustomTextOffsets(Key key, FmNode node)
        {
            if (key == null || node == null) return;
            // Base-and-add, not "+=" on the live rect: LayoutCustomTexts has just authored the
            // neutral position, so capture it once and add the node offset on top. Accumulating on
            // the live value would drift by the offset again on any re-entrant call.
            // 先取中性基准再加节点偏移，而不是在当前 rect 上累加：任何再次进入的路径都会重复叠加。
            if (key.text != null)
            {
                RectTransform rt = key.text.rectTransform;
                Vector2 basePos = rt.anchoredPosition;
                rt.anchoredPosition = ResolveCustomTextRestPosition(node, basePos, false);
                rt.localRotation = Quaternion.Euler(0f, 0f, node.LabelRotation);
                rt.localScale = Vector3.one * node.LabelScale;
                key.customTextBasePos = basePos;
            }
            if (key.value != null)
            {
                RectTransform rt = key.value.rectTransform;
                Vector2 basePos = rt.anchoredPosition;
                rt.anchoredPosition = ResolveCustomTextRestPosition(node, basePos, true);
                rt.localRotation = Quaternion.Euler(0f, 0f, node.CountRotation);
                rt.localScale = Vector3.one * node.CountScale;
                key.customValueBasePos = basePos;
            }
            else if ((node.NodeType == 1 || node.NodeType == 2) && key.text != null)
            {
                RectTransform rt = key.text.rectTransform;
                // The label block above already moved this rect; only its saved neutral base is reusable.
                Vector2 basePos = key.customTextBasePos;
                rt.anchoredPosition = ResolveCustomTextRestPosition(node, basePos, true);
                rt.localRotation = Quaternion.Euler(0f, 0f, node.CountRotation);
                rt.localScale = Vector3.one * node.CountScale;
                key.customValueBasePos = basePos;
            }
        }

        private static void ApplyCustomPressedTextTransform(Key key, FmNode node, bool pressed)
        {
            if (key == null || node == null) return;
            // customTextBasePos / customValueBasePos hold the NEUTRAL layout position; the node's own
            // resting offset is added on top here so both the resting and pressed states stay derived
            // from one base (and the pressed offset never accumulates).
            // 基准位置是中性布局值：节点自身偏移在这里叠加，按下偏移只做加法，不会累积。
            if (key.text != null)
            {
                float scale = pressed && node.UsePressedLabelScale ? node.PressedLabelScale : node.LabelScale;
                float rotation = pressed && node.UsePressedLabelRotation ? node.PressedLabelRotation : node.LabelRotation;
                Vector2 rest = key.customTextBasePos + new Vector2(node.LabelOffsetX, node.LabelOffsetY);
                Vector2 offset = pressed && node.UsePressedLabelOffset
                    ? new Vector2(node.PressedLabelOffsetX, node.PressedLabelOffsetY) : Vector2.zero;
                key.text.rectTransform.anchoredPosition = rest + offset;
                key.text.rectTransform.localScale = Vector3.one * scale;
                key.text.rectTransform.localRotation = Quaternion.Euler(0f, 0f, rotation);
            }
            if (key.value != null)
            {
                float scale = pressed && node.UsePressedCountScale ? node.PressedCountScale : node.CountScale;
                float rotation = pressed && node.UsePressedCountRotation ? node.PressedCountRotation : node.CountRotation;
                Vector2 rest = key.customValueBasePos + new Vector2(node.CountOffsetX, node.CountOffsetY);
                Vector2 offset = pressed && node.UsePressedCountOffset
                    ? new Vector2(node.PressedCountOffsetX, node.PressedCountOffsetY) : Vector2.zero;
                key.value.rectTransform.anchoredPosition = rest + offset;
                key.value.rectTransform.localScale = Vector3.one * scale;
                key.value.rectTransform.localRotation = Quaternion.Euler(0f, 0f, rotation);
            }
            else if ((node.NodeType == 1 || node.NodeType == 2) && key.text != null)
            {
                float scale = pressed && node.UsePressedCountScale ? node.PressedCountScale : node.CountScale;
                float rotation = pressed && node.UsePressedCountRotation ? node.PressedCountRotation : node.CountRotation;
                Vector2 rest = key.customValueBasePos + new Vector2(node.CountOffsetX, node.CountOffsetY);
                Vector2 offset = pressed && node.UsePressedCountOffset
                    ? new Vector2(node.PressedCountOffsetX, node.PressedCountOffsetY) : Vector2.zero;
                key.text.rectTransform.anchoredPosition = rest + offset;
                key.text.rectTransform.localScale = Vector3.one * scale;
                key.text.rectTransform.localRotation = Quaternion.Euler(0f, 0f, rotation);
            }
        }

        /// <summary>Create the RawImage for an image node. With a Key it becomes the key's
        /// visual (textures swap on press); without one it is pure decoration. / 为图片节点创建
        /// RawImage。携带按键时它就是按键的视觉本体（按压时切换贴图）；否则为纯装饰。</summary>
        private void CreateCustomImageObject(FmNode node, Key key = null)
        {
            // An unbound decoration can be a node that had a Key before this rebuild.
            node.RuntimeKey = key;
            GameObject go = new GameObject("CustomImage_" + node.Id);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.SetParent(KeyViewerSizeObject.transform, false);
            rt.anchorMin = rt.anchorMax = Vector2.zero;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(node.X + node.Width * 0.5f, CustomNodeCenterY(node));
            rt.sizeDelta = new Vector2(node.Width, node.Height);
            // Sibling order is normalized after all image nodes are created; setting every image
            // to slot 0 here reverses their actual draw order. / 图片全部创建后统一规范 sibling
            // 顺序；这里每次都设为 0 会反转实际绘制顺序。
            RawImage raw = go.AddComponent<RawImage>();
            customImageRaws[node] = raw;
            raw.raycastTarget = false;
            // A video node renders the VideoPlayer's RenderTexture instead of a PNG. The node stays
            // NodeType 3, so everything else about it (binding, counting, press, rain, layering) is
            // untouched. When the file is missing/unsupported GetOrCreate returns null and this
            // falls through to the static-image path — a typo degrades to a placeholder, not to an
            // invisible node. / 视频节点渲染 VideoPlayer 的 RenderTexture 而非 PNG。节点仍为
            // NodeType 3，故其它一切（绑定、计数、按压、雨滴、层级）不受影响。文件缺失/不支持时
            // GetOrCreate 返回 null，本方法继续走静态图片路径——路径写错只退化为占位图，而非
            // 变成看不见的节点。
            RenderTexture video = string.IsNullOrWhiteSpace(node.VideoPath)
                ? null
                : KvVideoTextureManager.GetOrCreate(node.Id, node.VideoPath, node.VideoLoop, node.Width, node.Height);
            Texture2D normal = BindLayoutImage(raw, node, key, pressed: false, load: video == null || key != null);
            KvImagePlayback playback = null;
            if (KvImagePlayback.Needed(node, key != null))
            {
                playback = KvImagePlayback.Load(node, key != null);
                playback.Reset(false, Stopwatch?.ElapsedMilliseconds ?? 0L);
                animatedImages.Add((node, raw, playback));
                if (KvImageLoader.IsClipPath(node.ImagePath))
                    normal = playback.IdleFrame;
            }
            if (video == null && normal == null &&
                (!string.IsNullOrWhiteSpace(node.ImagePath) || !string.IsNullOrWhiteSpace(node.VideoPath)))
                Loader.Warning($"KeyViewer: custom image/video '{node.ImagePath}{node.VideoPath}' not found, drew a placeholder");

            if (key != null)
            {
                key.CustomImageRect = rt;
                key.CustomImage = raw;
                key.ImagePlayback = playback;
                key.CustomVideoTexture = video;
                key.CustomTexNormal = normal;
                key.CustomTexPressed = BindLayoutImage(raw, node, key, pressed: true);
                ApplyCustomKeyImage(key, node);
            }
            else
            {
                SetCustomImageTexture(raw, video != null ? (Texture)video : normal, node.Opacity);
            }
            customImageRects[node] = rt;
            ApplyImageCornerGradient(node, raw);
        }

        private struct LiveImageBinding
        {
            public Graphic Target;
            public FmNode Node;
            public Key Key;
            public bool Pressed;
        }

        private readonly Dictionary<string, List<LiveImageBinding>> liveImages =
            new Dictionary<string, List<LiveImageBinding>>(StringComparer.OrdinalIgnoreCase);
        private readonly List<Texture2D> uncachedLayoutTextures = new List<Texture2D>();

        private Texture2D BindLayoutImage(RawImage raw, FmNode node, Key key, bool pressed, bool load = true)
        {
            string configured = pressed ? node.ImagePathPressed : node.ImagePath;
            if (KvImageLoader.IsClipPath(configured)) return null;
            bool exists = LocateCustomImage(configured, out string path);
            if (path == null) return null;
            Texture2D texture = load && exists ? LoadLayoutTexture(path) : null;
            TrackLiveImage(path, new LiveImageBinding { Target = raw, Node = node, Key = key, Pressed = pressed });
            return texture;
        }

        private Texture2D LoadLayoutTexture(string path)
        {
            Texture2D texture = KvImageLoader.LoadTextureCached(path);
            // A file can disappear after decode but before the cache records its identity.
            // Keep ownership even if a later refresh replaces the displayed texture.
            if (texture != null && !KvImageLoader.IsCacheOwned(texture)) uncachedLayoutTextures.Add(texture);
            return texture;
        }

        private void CreateDmNoteIcon(Key key, FmNode node)
        {
            bool exists = LocateCustomImage(node.DmNoteIconPath, out string path);
            if (path == null) return;
            Sprite sprite = exists ? KvImageLoader.GetOrCreateImageSprite(path) : null;
            var go = new GameObject("DmNoteIcon", typeof(RectTransform), typeof(Image));
            var rect = (RectTransform)go.transform;
            rect.SetParent(key.visuals, false);
            rect.SetAsFirstSibling(); // The label and count still draw above the glyph.
            rect.anchorMin = Vector2.zero;
            rect.anchorMax = Vector2.one;
            Vector2 inset = Vector2.one * Mathf.Clamp(node.BorderThickness, 0f, Mathf.Min(node.Width, node.Height) * 0.5f);
            rect.offsetMin = inset;
            rect.offsetMax = -inset;
            var image = go.GetComponent<Image>();
            image.raycastTarget = false;
            // Reserve the correct draw position even when the file has not been converted yet.
            image.enabled = sprite != null;
            image.sprite = sprite;
            image.preserveAspect = true;
            image.color = new Color(1f, 1f, 1f, Mathf.Clamp01(node.Opacity));
            key.DmNoteIcon = image;
            TrackLiveImage(path, new LiveImageBinding { Target = image });
        }

        private void TrackLiveImage(string path, LiveImageBinding binding)
        {
            if (liveImages.Count == 0) KvImageLoader.CachedImageChanged += RefreshLiveImages;
            if (!liveImages.TryGetValue(path, out List<LiveImageBinding> bindings))
            {
                bindings = new List<LiveImageBinding>();
                liveImages.Add(path, bindings);
            }
            bindings.Add(binding);
        }

        private void RefreshLiveImages(string path, Texture2D texture)
        {
            if (!liveImages.TryGetValue(path, out List<LiveImageBinding> bindings)) return;
            foreach (LiveImageBinding binding in bindings)
            {
                if (binding.Target == null) continue;
                if (binding.Target is Image glyph)
                {
                    Sprite sprite = KvImageLoader.SpriteForImage(path, texture);
                    glyph.sprite = sprite;
                    glyph.enabled = sprite != null;
                }
                else if (binding.Key != null)
                {
                    if (binding.Pressed) binding.Key.CustomTexPressed = texture;
                    else binding.Key.CustomTexNormal = texture;
                    ApplyCustomKeyImage(binding.Key, binding.Node);
                }
                else if (binding.Target is RawImage decoration && !(decoration.texture is RenderTexture))
                {
                    // A playing video owns its displayed frame; the PNG is only a fallback.
                    SetCustomImageTexture(decoration, texture, binding.Node.Opacity);
                }
            }
        }

        private void ClearLiveImages()
        {
            if (liveImages != null && liveImages.Count != 0)
            {
                KvImageLoader.CachedImageChanged -= RefreshLiveImages;
                liveImages.Clear();
            }
            if (uncachedLayoutTextures == null) return;
            foreach (Texture2D texture in uncachedLayoutTextures)
                if (texture != null) Destroy(texture);
            uncachedLayoutTextures.Clear();
        }

        private static Texture ResolveCustomKeyImage(Key key)
        {
            if (key.isPressed && key.CustomTexPressed != null) return key.CustomTexPressed;
            return key.CustomVideoTexture != null ? (Texture)key.CustomVideoTexture : key.CustomTexNormal;
        }

        private static void ApplyCustomKeyImage(Key key, FmNode node)
            => SetCustomImageTexture(key.CustomImage, ResolveCustomKeyImage(key), node.Opacity);

        private void UpdateImageAnimations(long nowMs)
        {
            foreach (var item in animatedImages)
            {
                Key key = item.Node.RuntimeKey;
                if (item.Raw == null || (key == null && item.Raw.texture is RenderTexture)) continue;
                if (item.Playback.Generation != KvImageLoader.ClipGeneration)
                {
                    item.Playback.Refresh(item.Node, key != null);
                    if (key != null && KvImageLoader.IsClipPath(item.Node.ImagePath))
                        key.CustomTexNormal = item.Playback.IdleFrame;
                }
                Texture frame = item.Playback.Sample(key != null && key.isPressed, nowMs,
                    key?.CustomTexNormal, key?.CustomTexPressed, key?.CustomVideoTexture);
                if (frame != item.Raw.texture) SetCustomImageTexture(item.Raw, frame, item.Node.Opacity);
            }
        }

        private static void SetCustomImageTexture(RawImage raw, Texture texture, float opacity)
        {
            raw.texture = texture;
            float alpha = Mathf.Clamp01(opacity);
            raw.color = texture != null ? new Color(1f, 1f, 1f, alpha)
                : new Color(0.25f, 0.25f, 0.28f, 0.85f * alpha);
        }

        /// <summary>Attach/update/remove the four-corner gradient effect on an image node's
        /// RawImage. Missing corner arrays degrade to white (no-op) — same convention as the
        /// text corner gradient. Called at creation and from the editor's in-place colour commit;
        /// never rebuilds the overlay. / 在图片节点的 RawImage 上挂载/更新/移除四角渐变效果。
        /// 角色数组缺失退化为白色（无操作）——与文字四角渐变同一约定。创建时与编辑器就地取色
        /// 提交时调用；从不重建覆盖层。</summary>
        private void ApplyImageCornerGradient(FmNode node, RawImage raw)
        {
            if (node == null || raw == null) return;
            KvImageCornerGradient effect = raw.GetComponent<KvImageCornerGradient>();
            if (!node.UseImageCornerGradient)
            {
                if (effect != null) Destroy(effect);
                return;
            }
            if (effect == null) effect = raw.gameObject.AddComponent<KvImageCornerGradient>();
            effect.SetCorners(NodeCornerColor(node.ImageGradientTopLeft), NodeCornerColor(node.ImageGradientTopRight),
                NodeCornerColor(node.ImageGradientBottomLeft), NodeCornerColor(node.ImageGradientBottomRight));
        }

        /// <summary>In-place refresh of one node's image corner gradient — the editor's colour
        /// commit path (slider drags) calls this so a corner colour change never rebuilds the
        /// overlay. Missing runtime image (node not built yet) is a silent no-op. /
        /// 就地刷新单个节点的图片四角渐变——编辑器取色提交路径（滑杆拖动）调用此方法，使四角
        /// 改色永不重建覆盖层。运行时图片缺失（节点尚未构建）时静默无操作。</summary>
        internal void RefreshImageCornerGradient(FmNode node)
        {
            if (node == null || !customImageRects.TryGetValue(node, out RectTransform rt) || rt == null) return;
            ApplyImageCornerGradient(node, rt.GetComponent<RawImage>());
        }

        /// <summary>One corner colour: null/short arrays fall back to white (untinted), matching
        /// how the text corner gradient treats absent data. / 单个角色：null/短数组回退白色
        /// （不染色），与文字四角渐变对缺失数据的处理一致。</summary>
        internal static Color NodeCornerColor(float[] rgba)
        {
            const float def = 1f;
            if (rgba == null || rgba.Length < 4) return new Color(def, def, def, def);
            float r = rgba[0], g = rgba[1], b = rgba[2], a = rgba[3];
            if (float.IsNaN(r) || float.IsInfinity(r)) r = def;
            if (float.IsNaN(g) || float.IsInfinity(g)) g = def;
            if (float.IsNaN(b) || float.IsInfinity(b)) b = def;
            if (float.IsNaN(a) || float.IsInfinity(a)) a = def;
            return new Color(r, g, b, a);
        }

        /// <summary>Place all image RawImages below the shape layers in stable Depth order.
        /// The editor uses the same image-first, Depth-ascending bucket, so hit selection and
        /// runtime overlap agree. / 将所有图片 RawImage 放在形状层之前，并按 Depth 稳定排序；
        /// 与编辑器使用相同的图片优先、Depth 升序规则保持一致。 </summary>
        private void OrderCustomImageRects()
        {
            int sibling = 0;
            // Keep the shared glow layer behind image bodies, then order images by Depth. /
            // 先把共享光效层固定在图片本体之后（下方），再按 Depth 排列图片。
            if (keyGlowLayer != null) keyGlowLayer.SetSiblingIndex(sibling++);
            foreach (FmNode node in Settings.Data.CustomNodes
                .Where(n => n != null && customImageRects.ContainsKey(n))
                .OrderBy(n => n.Depth))
            {
                RectTransform rect = customImageRects[node];
                if (rect == null) continue;
                rect.SetSiblingIndex(sibling++);
            }
        }

        /// <summary>Destroy every custom-image texture (keyed + decoration) and drop the
        /// references. Unity's overloaded null makes this idempotent — a second call is a no-op.
        /// Called from ResetKeyViewer/DisableKeyViewer BEFORE the GameObjects go away.
        /// / 销毁全部自定义图片贴图（带键+装饰）并清引用。Unity 重载的判空使其幂等——
        /// 二次调用为空操作。由 ResetKeyViewer/DisableKeyViewer 在 GameObject 销毁前调用。
        /// </summary>
        private void ReleaseCustomGlowSprite()
        {
            if (customGlowSprite == null) return;
            if (customGlowSprite.texture != null) Destroy(customGlowSprite.texture);
            Destroy(customGlowSprite);
            customGlowSprite = null;
        }

        private void ClearCustomGlowImages()
        {
            foreach (Image image in customGlowImages.Values)
                if (image != null) Destroy(image.gameObject);
            customGlowImages.Clear();
        }

        private void ReleaseCustomTextures()
        {
            animatedImages.Clear();
            ClearLiveImages();
            ClearTextGradientStates();
            ClearFixedGlowImages();
            ClearCustomGlowImages();
            // Cache-owned textures survive this call on purpose — KvImageLoader's cross-rebuild
            // cache hands the SAME instance to the next rebuild, and destroying it here would both
            // free memory the next build still needs and leave the cache pointing at a dead
            // object. They are released once, by KvImageLoader.ReleaseCachedTextures(), on full
            // teardown. Everything not in that cache is still ours to destroy as before.
            // 缓存持有的贴图刻意**不**在此销毁——KvImageLoader 的跨重建缓存会把**同一个**实例交给
            // 下一次构建，在这里销毁它既会释放下一次构建仍需要的显存，也会让缓存指向一个死对象。
            // 它们由 KvImageLoader.ReleaseCachedTextures() 在完全拆解时一次性释放。不在缓存里的
            // 仍照旧由我们销毁。
            if (Keys != null)
            {
                for (int i = 0; i < Keys.Length; i++)
                {
                    Key k = Keys[i];
                    if (k == null) continue;
                    // A cache-owned texture is deliberately ALIVE after this call (see above), so
                    // dropping the field is throwing away a reference to something still perfectly
                    // usable. The rebuild is supposed to re-fetch it, but `Keys` is an array that
                    // outlives an individual rebuild, and every one of those re-fetches is another
                    // chance to miss: a node whose image object is not rebuilt, a build that returns
                    // early, a key slot reused by a different node. Each miss leaves the key drawing
                    // nothing, with no error anywhere — the texture is right there, still valid, in
                    // the cache, and the field pointing at it was nulled for no reason.
                    //
                    // Keeping the reference is safe in both directions. If the rebuild does re-fetch,
                    // the field is simply overwritten with the same instance. If it does not, the key
                    // still draws its image instead of going blank. Nothing is leaked: the cache
                    // still owns the texture and still releases it once, on full teardown.
                    //
                    // 缓存持有的贴图在此调用之后刻意**仍然存活**（见上），所以丢掉字段等于扔掉一个
                    // 完全可用的引用。重建本应重新取回它，但 `Keys` 是一个**跨重建存活**的数组，
                    // 每一次重新取回都是又一次可能漏掉的机会：某个节点的图片对象没有被重建、某次
                    // 构建提前返回、某个键槽被别的节点复用。每一次漏掉都让该按键什么都不画，
                    // 且**没有任何报错**——贴图就在缓存里、完好无损，而指向它的字段被毫无理由地置空。
                    //
                    // 保留引用在两个方向上都安全：若重建确实重新取回，字段只是被同一个实例覆盖；
                    // 若没有，该按键仍会画出它的图片而不是变空白。**没有泄漏**：贴图仍归缓存所有，
                    // 仍只在完全拆解时释放一次。
                    if (!KvImageLoader.IsCacheOwned(k.CustomTexNormal))
                        k.CustomTexNormal = null;
                    if (!KvImageLoader.IsCacheOwned(k.CustomTexPressed))
                        k.CustomTexPressed = null;
                    k.CustomImage = null;
                    k.ImagePlayback = null;
                    k.CustomImageRect = null;
                    k.CustomVideoTexture = null;
                }
            }
            customImageRects.Clear();
            customImageRaws.Clear();
            customGlowImages.Clear();
            customVideoFallbackApplied.Clear();
        }

        /// <summary>Resolve an image reference: absolute path as-is, otherwise relative to
        /// CustomImages/ under the mod directory. / 解析图片引用：绝对路径原样，否则相对 Mod
        /// 目录下 CustomImages/。</summary>
        internal static string ResolveCustomImagePath(string path)
            => LocateCustomImage(path, out string location) ? location : null;

        // Even when a relative file is missing, a live RawImage can subscribe to its
        // canonical CustomImages path and pick up a later successful load.
        private static bool LocateCustomImage(string path, out string location)
        {
            location = null;
            if (string.IsNullOrWhiteSpace(path)) return false;
            try
            {
                bool absolute = Path.IsPathRooted(path);
                location = Path.GetFullPath(absolute ? path : Path.Combine(Loader.ResolveModPath(), "CustomImages", path));
                if (KvImageLoader.ImageFileExists(location)) return true;
                if (!absolute)
                {
                    string legacy = Path.GetFullPath(path);
                    if (KvImageLoader.ImageFileExists(legacy)) { location = legacy; return true; }
                }
                return false;
            }
            catch (Exception)
            {
                location = null;
                return false;
            }
        }

        private Sprite GetCustomGlowSprite()
        {
            if (customGlowSprite != null) return customGlowSprite;
            const int size = 64;
            const int margin = 22;
            Texture2D texture = new Texture2D(size, size, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
            };
            Color[] pixels = new Color[size * size];
            for (int y = 0; y < size; y++)
            {
                float ty = Mathf.Clamp01(Mathf.Min(y, size - 1 - y) / (float)margin);
                float ay = ty * ty * (3f - 2f * ty);
                for (int x = 0; x < size; x++)
                {
                    float tx = Mathf.Clamp01(Mathf.Min(x, size - 1 - x) / (float)margin);
                    float ax = tx * tx * (3f - 2f * tx);
                    pixels[y * size + x] = new Color(1f, 1f, 1f, ax * ay);
                }
            }
            texture.SetPixels(pixels);
            texture.Apply(false, false);
            customGlowSprite = Sprite.Create(texture, new Rect(0f, 0f, size, size),
                new Vector2(0.5f, 0.5f), 100f, 0, SpriteMeshType.FullRect,
                new Vector4(margin, margin, margin, margin));
            return customGlowSprite;
        }

        internal static Color NodeColor(float[] arr, Color fallback)
        {
            return arr != null && arr.Length == 4
                ? new Color(arr[0], arr[1], arr[2], arr[3])
                : fallback;
        }

        /// <summary>Runtime visibility of a node: the Hidden flag AND its layer group's toggle. /
        /// 节点运行时可见性：Hidden 标志与其图层组开关的组合。</summary>
        private static bool CustomNodeVisible(FmNode node)
        {
            if (node.Hidden) return false;
            if (string.IsNullOrEmpty(node.GroupId)) return true;
            foreach (FmLayerGroup group in Settings.Data.LayerGroups)
                if (group != null && group.Id == node.GroupId) return group.Visible;
            return true;
        }

        /// <summary>Apply node outline/shadow overrides or independently enabled foreground blur.
        /// / 应用节点的描边/阴影覆盖，或独立开启的前景模糊。</summary>
        private void ApplyCustomTextStyles(Key key, FmNode node)
        {
            if (key == null || node == null || (!node.UseCustomTextStyle && !node.UseForegroundBlur)) return;
            TMP_FontAsset font = GetCurrentFont();
            if (font == null) return;
            if (key.text != null)
            {
                Material m = GetTextStyleMaterial(font, KvTextStyle.Resolve(Settings.Data, node, KvTextKind.KeyLabel), key.text);
                // Through the reference-counted setter: a direct assignment would leave the cached
                // material's use count stale, so it could either never be evicted or be evicted
                // while this text still renders with it (blank text). / 走引用计数 setter：直接赋值
                // 会让缓存材质的使用计数失真，材质要么永远无法回收，要么在该文本仍在使用时被回收
                // （文字变空白）。
                if (m != null) ApplyFontMaterial(key.text, m);
            }
            if (key.value != null)
            {
                Material m = GetTextStyleMaterial(font, KvTextStyle.Resolve(Settings.Data, node, KvTextKind.Count), key.value);
                if (m != null) ApplyFontMaterial(key.value, m);
            }
        }

        /// <summary>Push the node's box shape (corner radius / border thickness) into the merged
        /// shape layer. Image nodes draw no box, so their slot keeps the defaults. / 把节点的盒子
        /// 形状（圆角半径/边框厚度）写入合并形状层。图片节点不画盒子，其槽位保持默认值。</summary>
        private void ApplyCustomShapeStyle(Key key, FmNode node)
        {
            if (key == null || keyShapeLayer == null || key.shapeSlot < 0) return;
            if (node.NodeType == 3) return;
            keyShapeLayer.SetCornerRadius(key.shapeSlot, node.CornerRadius);
            keyShapeLayer.SetBorderThickness(key.shapeSlot, node.BorderThickness);
        }

        private void ApplyCustomBoxRotation(Key key, FmNode node, bool pressed)
        {
            if (keyShapeLayer == null || key.shapeSlot < 0) return;
            Vector3 rotation = pressed && node.UsePressedRotation
                ? new Vector3(node.RotationXPressed, node.RotationYPressed, node.RotationZPressed)
                : new Vector3(node.RotationX, node.RotationY, node.RotationZ);
            keyShapeLayer.SetRotation(key.shapeSlot, rotation);
            if (node.UseDmNoteLayout && key.visuals != null)
                key.visuals.localRotation = Quaternion.Euler(rotation);
            else if (key.DmNoteIcon != null)
                key.DmNoteIcon.rectTransform.localRotation = Quaternion.Euler(rotation);
        }

        /// <summary>A label/count opacity of 0 does not mean "make it invisible" — it means the
        /// field was never set. / 标签/计数不透明度为 0 不表示「让它不可见」，而表示该字段从未被设置。
        ///
        /// Three things write this field and all three could produce 0 for a node nobody ever
        /// touched: old profiles deserialized before the field existed read 0 instead of the
        /// initializer's 1 (JsonUtility and Newtonsoft field-mode both skip field initializers),
        /// the DmNote importer copied it straight out of a parsed colour's alpha, and a NaN clamps
        /// to 0 through Mathf.Clamp01. Rendered, that is a key with no label at all and nothing on
        /// screen to explain it.
        ///
        /// Zero is therefore treated as "unset" and rendered as fully opaque. That is not a
        /// narrowing of what the GUI allows: hiding a label is HideLabel's job, and it does that
        /// better — it also re-centres the count. Every other value in 0..1 is honoured unchanged,
        /// so a deliberate 0.2 still reads as 0.2.
        ///
        /// 标签/计数不透明度为 0 不表示「让它不可见」，而表示该字段从未被设置。
        ///
        /// 有三处会写这个字段，且都可能给一个**从未被碰过**的节点写出 0：字段存在之前写下的旧配置
        /// （JsonUtility 与 Newtonsoft 字段模式都跳过字段初始化器）读出来是 0 而不是初始化器的 1；
        /// DmNote 导入器直接照抄解析出来的颜色 alpha；NaN 经 `Mathf.Clamp01` 也会变成 0。
        /// 渲染出来的后果是**一个完全没有标签的按键**，且屏幕上没有任何东西能解释。
        ///
        /// 故 0 被当作「未设置」、按完全不透明渲染。这**不是**收窄 GUI 允许的范围：隐藏标签是
        /// `HideLabel` 的职责，而且它做得更好——它还会把计数重新居中。0..1 里的其它取值一律照旧，
        /// 故刻意设的 0.2 仍读作 0.2。
        /// </summary>
        internal static float EffectiveTextOpacity(FmNode node, bool count)
        {
            if (node == null) return 1f;
            float a = count ? node.CountTextOpacity : node.TextOpacity;
            if (float.IsNaN(a) || float.IsInfinity(a) || a <= 0f) return 1f;
            return a > 1f ? 1f : a;
        }

        internal static float EffectiveLabelOpacity(FmNode node) => EffectiveTextOpacity(node, false);
        internal static float EffectiveCountOpacity(FmNode node) => EffectiveTextOpacity(node, true);

        private void ApplyCustomKeyColors(Key key, FmNode node, bool pressed)
        {
            ProfileData d = Settings.Data;
            // Image keys draw no box — only their texts follow the press colors. /
            // 图片按键无盒子——只有文本跟随按压配色。
            if (node.NodeType != 3)
            {
                Color bg = node.UseCustomColor ? NodeColor(node.Bg, d.Background) : d.Background;
                Color bgPressed = node.UseCustomColor ? NodeColor(node.BgPressed, d.BackgroundClicked) : d.BackgroundClicked;
                Color ol = node.UseCustomColor ? NodeColor(node.Outline, d.Outline) : d.Outline;
                Color olPressed = node.UseCustomColor ? NodeColor(node.OutlinePressed, d.OutlineClicked) : d.OutlineClicked;
                bg = node.ApplyDmNoteTransparency(bg, pressed);
                bgPressed = node.ApplyDmNoteTransparency(bgPressed, pressed);
                ol = node.ApplyDmNoteTransparency(ol, pressed);
                olPressed = node.ApplyDmNoteTransparency(olPressed, pressed);
                SetShapeColors(key, pressed ? bgPressed : bg, pressed ? olPressed : ol);
                ApplyCustomBoxRotation(key, node, pressed);
            }
            /// <summary>Per-node text colors (null arrays fall back to the globals). /
            /// 节点级文本颜色（数组为空回落全局）。</summary>
            Color txt = node.UseCustomColor && node.TextColor != null ? NodeColor(node.TextColor, d.Text) : d.Text;
            Color txtPressed = node.UseCustomColor && node.TextColorPressed != null ? NodeColor(node.TextColorPressed, d.TextClicked) : d.TextClicked;
            if (key.text != null)
                key.text.enabled = !node.IsDmNoteTransparent(pressed) && !node.HideLabel && (!pressed || !node.HideLabelWhilePressed);
            if (key.value != null)
                key.value.enabled = !node.IsDmNoteCounterTransparent(pressed) && !node.HideCount && (!pressed || node.CountShowWhilePressed);
            if (key.DmNoteIcon != null) key.DmNoteIcon.enabled = !node.IsDmNoteTransparent(pressed);
            Color labelColor = pressed ? txtPressed : txt;
            labelColor.a *= EffectiveLabelOpacity(node);
            // With a glyph gradient active, the SOLID colour must stay white. TMP's colour setter
            // schedules a mesh rebuild and GenerateTextMesh() repaints every vertex from that
            // colour, so writing the pressed solid here is what wipes the gradient; the gradient
            // pass cannot win the race because it runs earlier in the same frame. The pressed
            // gradient variant (resolved in ResolveTextGradient) supplies the real pressed
            // colours, so nothing is lost.
            // 文字渐变生效时，实色必须保持白色。TMP 的颜色 setter 会安排一次 mesh 重建，
            // GenerateTextMesh() 会用该颜色重绘每个顶点，故在此写按下实色正是抹掉渐变的动作；
            // 渐变 pass 在同一帧内跑得更早，赢不了这个竞态。按下渐变变体（由
            // ResolveTextGradient 解析）提供真实的按下颜色，故不会有任何损失。
            key.text.color = node.UseTextGradient ? Color.white : labelColor;
            if (key.value != null)
            {
                Color countTxt = node.UseCustomCountTextColor && node.CountTextColor != null
                    ? NodeColor(node.CountTextColor, txt) : txt;
                Color countTxtP = node.UseCustomCountTextColor && node.CountTextColorPressed != null
                    ? NodeColor(node.CountTextColorPressed, txtPressed) : txtPressed;
                countTxt.a *= EffectiveCountOpacity(node);
                countTxtP.a *= EffectiveCountOpacity(node);
                key.value.color = node.UseCountTextGradient ? Color.white : (pressed ? countTxtP : countTxt);
            }
            ApplyCustomGlow(node, pressed);
            ApplyCustomBackgroundGradient(node, pressed);
            ApplyCustomOutlineGradient(node, pressed);
        }

        /// <summary>KPS/Total nodes keep the dedicated Kps*/Total* colors (no per-node override in v1). /
        /// KPS/Total 节点沿用专属 Kps*/Total* 配色（v1 不做节点级覆盖）。</summary>
        /// <summary>KPS/Total panels follow the dedicated Kps*/Total* colors, with the node
        /// color override (UseCustomColor) taking precedence — all node types share the same
        /// override fields. / KPS/Total 面板跟随专属 Kps*/Total* 颜色，
        /// 节点配色覆盖（UseCustomColor）优先——所有节点类型共用同一组覆盖字段。
        /// KPS/Total 专属色没有按压变体，节点覆盖色有。</summary>
        private void ApplyCustomSpecialColors(Key key, FmNode node, bool pressed)
        {
            bool isKps = node.NodeType == 1;
            Color bg, bgP, ol, olP;
            if (node.UseCustomColor)
            {
                bg = NodeColor(node.Bg, isKps ? Settings.Data.KpsBackground : Settings.Data.TotalBackground);
                // The dedicated KPS/Total sets have no pressed variants — node pressed colors
                // fall back to the node's own idle color. / 专属 KPS/Total 色没有按压变体——
                // 节点按压色回退到节点自身的常态色。
                bgP = NodeColor(node.BgPressed, bg);
                ol = NodeColor(node.Outline, isKps ? Settings.Data.KpsOutline : Settings.Data.TotalOutline);
                olP = NodeColor(node.OutlinePressed, ol);
            }
            else
            {
                bg = isKps ? Settings.Data.KpsBackground : Settings.Data.TotalBackground;
                bgP = bg;
                ol = isKps ? Settings.Data.KpsOutline : Settings.Data.TotalOutline;
                olP = ol;
            }
            bg = node.ApplyDmNoteTransparency(bg, pressed);
            bgP = node.ApplyDmNoteTransparency(bgP, pressed);
            ol = node.ApplyDmNoteTransparency(ol, pressed);
            olP = node.ApplyDmNoteTransparency(olP, pressed);
            SetShapeColors(key, pressed ? bgP : bg, pressed ? olP : ol);
            ApplyCustomBoxRotation(key, node, pressed);
            // Per-node text colors on stat panels: base falls back to the dedicated Kps/Total
            // text color, the pressed variant to the node's own base (dedicated sets have no
            // pressed variant). / 面板节点的节点级文本颜色：常态回落专属 Kps/Total 文本色，
            // 按压变体回落节点自身常态色（专属色无按压变体）。
            void SetColor(TMP_Text text, bool count)
            {
                if (text == null) return;
                text.enabled = !node.IsDmNoteTransparent(pressed) && (count ? !node.HideCount && (!pressed || node.CountShowWhilePressed)
                    : !node.HideLabel && (!pressed || !node.HideLabelWhilePressed));
                Color color = ResolveCustomStatColor(node, count, pressed);
                color.a *= EffectiveTextOpacity(node, count);
                text.color = (count ? node.UseCountTextGradient : node.UseTextGradient) ? Color.white : color;
            }
            SetColor(key.text, PrimaryTextShowsStatValue(key, node, pressed));
            SetColor(key.value, true);
            ApplyCustomGlow(node, pressed);
            ApplyCustomBackgroundGradient(node, pressed);
            ApplyCustomOutlineGradient(node, pressed);
        }

        private bool PrimaryTextShowsStatValue(Key key, FmNode node, bool pressed)
        {
            if (node == null || (node.NodeType != 1 && node.NodeType != 2) || key.value != null) return false;
            StatTextMode(node, out _, out _, out _, out bool valueOnly);
            var visibility = ResolveStatTextVisibility(node, valueOnly, pressed);
            return !visibility.Label && visibility.Value;
        }

        private static Color ResolveCustomStatColor(FmNode node, bool count, bool pressed)
        {
            Color color = node.NodeType == 1 ? Settings.Data.KpsText : Settings.Data.TotalText;
            if (node.UseCustomColor)
            {
                color = NodeColor(node.TextColor, color);
                if (pressed) color = NodeColor(node.TextColorPressed, color);
            }
            if (count && node.UseCustomCountTextColor)
                color = NodeColor(pressed ? node.CountTextColorPressed : node.CountTextColor, color);
            return color;
        }

        private void UpdateCustomKeyLabel(Key key, FmNode node, bool pressed)
        {
            string label = pressed && !string.IsNullOrEmpty(node.PressedText) ? node.PressedText
                : !string.IsNullOrEmpty(node.CustomText)
                    ? node.CustomText
                    : node.Binding.DisplayName;
            key.text.text = label;
        }

        internal static KeyCode CustomNodeKeyCode(FmNode node)
        {
            if (string.IsNullOrWhiteSpace(node.KeyBind)) return KeyCode.None;
            return Enum.TryParse(node.KeyBind, true, out KeyCode parsed) ? parsed : KeyCode.None;
        }

        /// <summary>Ids whose video decoder has failed and whose node therefore still needs the
        /// static fallback. A fallback is a ONE-TIME reaction to an error callback, yet the scan
        /// that applied it walked every CustomNode on every single frame — a per-frame
        /// IsNullOrWhiteSpace + two hash probes per node, on a document that may hold 2048 of
        /// them. Registered from OnVideoError so an ordinary frame does no scanning at all. /
        /// 解码失败、因而仍需套用静态回退图的节点 id。回退是对一次错误回调的**一次性**反应，
        /// 而施加它的扫描此前每帧遍历每个 CustomNode——每帧每节点一次 IsNullOrWhiteSpace 加两次
        /// 哈希探针，而文档最多可有 2048 个节点。改由 OnVideoError 登记，使普通帧完全不扫描。</summary>
        private static readonly HashSet<int> pendingVideoFallbacks = new HashSet<int>();

        /// <summary>Called by the video manager when a node's decoder errors. / 视频管理器在某个
        /// 节点解码出错时调用。</summary>
        internal static void NoteVideoDecodeFailure(int nodeId) => pendingVideoFallbacks.Add(nodeId);

        private void UpdateCustomVideoFallbacks()
        {
            // Nothing failed → nothing to do. This is the overwhelmingly common case. /
            // 没有失败 → 无事可做。这占绝大多数情况。
            if (pendingVideoFallbacks.Count == 0) return;
            if (Settings.Data?.CustomNodes == null) return;
            foreach (FmNode node in Settings.Data.CustomNodes)
            {
                if (node == null || node.NodeType != 3 || string.IsNullOrWhiteSpace(node.VideoPath)
                    || customVideoFallbackApplied.Contains(node.Id)
                    || !pendingVideoFallbacks.Contains(node.Id)
                    || !KvVideoTextureManager.HasFailed(node.Id)) continue;
                RawImage raw;
                if (!customImageRaws.TryGetValue(node, out raw) || raw == null) continue;

                // Key-bound images already retained their static normal texture during creation;
                // unbound decoration images load theirs only after a decoder failure.
                Key key = node.RuntimeKey;
                if (key != null) key.CustomVideoTexture = null;
                Texture2D normal = key != null ? key.CustomTexNormal : null;
                if (normal == null)
                {
                    string path = ResolveCustomImagePath(node.ImagePath);
                    normal = KvImageLoader.IsClipPath(path) ? KvImageLoader.LoadClip(path)?.Frames[0] : LoadLayoutTexture(path);
                    if (key != null) key.CustomTexNormal = normal;
                }
                if (key != null) ApplyCustomKeyImage(key, node);
                else SetCustomImageTexture(raw, normal, node.Opacity);
                customVideoFallbackApplied.Add(node.Id);
                pendingVideoFallbacks.Remove(node.Id);
            }
            // Anything still pending belongs to a node that no longer exists (deleted, or rebuilt
            // away) — keeping it would make this scan run forever on a document that has no video
            // failures at all. / 仍待处理的项属于已不存在的节点（被删除或重建掉）——留着会让这次
            // 扫描在一个根本没有视频失败的文档上永远运行。
            //
            // The extra `customVideoFallbackApplied.Count > 0` guard this used to carry defeated the
            // prune in exactly the case it exists for. A pending id that never got applied — because
            // the node was deleted, or because it has no RawImage — is NOT in the applied set, and
            // the applied set is cleared on every build, so at the moment the id went stale the
            // guard read false and the id survived forever. Concretely: node 7's decoder errors, the
            // user deletes node 7 (or switches profile) before the next tick, the scan finds
            // nothing to apply, the prune is skipped, and UpdateCustomVideoFallbacks then walks
            // every CustomNodes entry — with an IsNullOrWhiteSpace plus three hash probes each —
            // on every frame for the rest of the session. That is precisely the per-frame
            // full-document scan this whole pending-set design was built to avoid.
            // 此前这里多带的一个 `customVideoFallbackApplied.Count > 0` 判据，恰好在剪枝唯一存在的
            // 场景里废掉了剪枝。一个**从未被施加**的待处理 id（节点被删、或没有 RawImage）不在
            // 已施加集合里；而已施加集合每次构建都会清空，于是该 id 变陈旧的瞬间判据读到 false，
            // 该 id 永久存活。具体表现：节点 7 的解码器报错，用户在下一 tick 之前删掉节点 7（或
            // 切换配置），扫描没有可施加的项，剪枝被跳过，此后 UpdateCustomVideoFallbacks 每帧
            // 遍历全部 CustomNodes（每节点一次 IsNullOrWhiteSpace 加三次哈希探测），直到会话结束。
            // 这**正是**整个待处理集合设计要避免的逐帧全文档扫描。
            if (pendingVideoFallbacks.Count > 0)
            {
                customFallbackPruneBuffer.Clear();
                foreach (int id in pendingVideoFallbacks)
                {
                    // Drop an id whose fallback is ALREADY applied. The scan above skips those
                    // (customVideoFallbackApplied.Contains -> continue), so they can never be
                    // consumed, which makes them permanently inert — and this prune used to test
                    // the exact opposite (`if (!Applied.Contains(id))`), i.e. it kept precisely the
                    // ids that could never drain. An id could get in that state whenever a player
                    // raised errorReceived twice, and the consequence was not cosmetic: the set
                    // never emptied, its Count == 0 fast path stopped firing, and this method went
                    // back to walking every node every frame.
                    // OnVideoError now refuses to re-add an already-Failed entry, which stops that
                    // at the source. Pruning this case as well is the point: the set then recovers
                    // on its own no matter which caller put an id in it, instead of depending on
                    // every future call site being careful. That is the same self-healing rule the
                    // group-total cache was given.
                    // 丢弃「回退**已**施加」的 id。上面的扫描会跳过它们（customVideoFallbackApplied
                    // .Contains -> continue），故它们永远无法被消费，也就**永久失效**——而此前这个剪枝
                    // 判的恰好**相反**（`if (!Applied.Contains(id))`），即它**保留**的正是永远排不空的
                    // 那些 id。只要某个播放器两次触发 errorReceived，id 就会进入这个状态；后果并非外观
                    // 问题：集合永不为空，`Count == 0` 快路径不再触发，本方法退回逐帧遍历每个节点。
                    // OnVideoError 现已拒绝对已 Failed 的条目重新添加，从源头堵住；而这里同时剪掉该
                    // 情况，正是要点所在：集合此后能**自愈**，无论将来是哪个调用方把 id 塞进来，
                    // 而不必依赖每一个新调用点都足够小心——与组总数缓存采用的自愈规则相同。
                    if (!customVideoFallbackApplied.Contains(id)) customFallbackPruneBuffer.Add(id);
                }
                for (int i = 0; i < customFallbackPruneBuffer.Count; i++)
                    pendingVideoFallbacks.Remove(customFallbackPruneBuffer[i]);
            }
        }

        private static readonly List<int> customFallbackPruneBuffer = new List<int>();

        // ======================== per-frame input / 逐帧输入 ========================

        private void ProcessCustomKeysInUpdate(long nowMs)
        {
            UpdateCustomVideoFallbacks();
            ProfileData d = Settings.Data;
            bool rainEnabled = d.EnableRainEffect;
            for (int i = 0; i < Keys.Length; i++)
            {
                Key key = Keys[i];
                if (key == null || key.CustomNode == null) continue;
                FmNode node = key.CustomNode;
                bool current = key.SampleCustomBinding(KeySource.GetKey, out int presses, out bool bindingChanged);

                if (node.NodeType == 0 || node.NodeType == 3)
                {
                    if (bindingChanged)
                    {
                        key.ImagePlayback?.Reset(current, nowMs);
                        if (rainEnabled && node.RainEnabled && key.isPressed)
                            rainSystem.ReleaseRainEffect(key.shapeSlot, key);
                        ApplyCustomKeyPressVisuals(key, node, current);
                        UpdateCustomKeyLabel(key, node, current);
                    }
                    else if (current != key.isPressed)
                        ApplyCustomKeyEdge(key, node, current, d);

                    for (int press = 0; press < presses; press++)
                        RecordCustomInputPress(key, node, nowMs, d);

                    // Ghost binding: same edge semantics as the fixed layouts' ghost keys, and the
                    // same parse caching as the main binding above. / 鬼键：与固定布局鬼键相同的
                    // 边沿语义，并复用上方主绑定那套解析缓存。
                    if (!string.Equals(key.CustomGhostBindCached, node.GhostKey, StringComparison.Ordinal))
                    {
                        key.CustomGhostBindCached = node.GhostKey;
                        key.CustomGhostCode = string.IsNullOrWhiteSpace(node.GhostKey)
                            || !Enum.TryParse(node.GhostKey, true, out KeyCode parsedGhost)
                            ? KeyCode.None : parsedGhost;
                    }
                    KeyCode ghostCode = key.CustomGhostCode;
                    if (ghostCode != KeyCode.None)
                    {
                        bool ghostNow = KeySource.GetKey(ghostCode);
                        // First-sight default must be FALSE (key up), not the current reading —
                        // defaulting to `ghostNow` swallowed the press edge every time and ghost
                        // rain NEVER fired on custom layouts. / 首见默认必须是"未按下"而非当前
                        // 读数——默认成 ghostNow 会每次吞掉按下边沿，自定义布局的鬼雨从未触发过。
                        if (!customGhostStates.TryGetValue(node.Id, out bool ghostPrev)) ghostPrev = false;
                        if (ghostNow != ghostPrev)
                        {
                            customGhostStates[node.Id] = ghostNow;
                            if (rainEnabled && d.EnableGhostRain && node.RainEnabled)
                            {
                                if (ghostNow) rainSystem.TriggerGhostRain(i, key);
                                else rainSystem.ReleaseGhostRain(i, key);
                            }
                        }
                    }
                    else
                    {
                        customGhostStates.Remove(node.Id);
                    }

                    // Per-key KPS display drains its own log. / 每键 KPS 显示消费自己的队列。
                    if (node.PerKeyKps && key.value != null)
                    {
                        while (key.KpsLog.Count > 0 && nowMs - key.KpsLog.Peek() > 1000)
                            key.KpsLog.Dequeue();
                        int kps = key.KpsLog.Count;
                        if (key.LastShownKps != kps)
                        {
                            key.LastShownKps = kps;
                            NumBuffer.Format(kps, NodeThousands(node), out var buf, out int off, out int len);
                            key.value.SetText(buf, off, len);
                        }
                    }
                }
                else if (current != key.isPressed)
                {
                    // KPS/Total bindings drive appearance only, never their own counts.
                    key.isPressed = current;
                    ApplyCustomPressedTextTransform(key, node, current);
                    ApplyCustomSpecialColors(key, node, current);
                    RefreshCustomStatKey(key);
                }
            }
            if (animatedImages.Count != 0) UpdateImageAnimations(nowMs);
            if (rainEnabled) rainSystem.UpdateEffects(Keys);
            // Same reason as the fixed layout: without this, turning rain off mid-play left every
            // in-flight drop frozen, the merged mesh stuck on its last vertices, and the user saw
            // the drops "come back to life" in mid-air when the toggle came back on. The other rain
            // sub-toggles in the GUI already clear their drops the same way.
            // 与固定布局同理：不加这句，游玩中关掉雨滴会让所有在途雨滴冻结、合并 mesh 停在最后
            // 一帧的顶点，用户重新打开时会看到雨滴在半空"复活"。GUI 里其它雨滴子开关本就以同样
            // 方式清理。
            else rainSystem.ClearActiveDrops(Keys);
        }

        private void ApplyCustomKeyPressVisuals(Key key, FmNode node, bool down)
        {
            key.isPressed = down;
            if (key.text != null)
                key.text.gameObject.SetActive(!node.HideLabel && (!down || !node.HideLabelWhilePressed));
            if (key.value != null)
                key.value.gameObject.SetActive(!node.HideCount && (!down || node.CountShowWhilePressed));
            ApplyCustomPressedTextTransform(key, node, down);
            if (key.CustomImage != null) ApplyCustomKeyImage(key, node);
            ApplyCustomKeyColors(key, node, down);
            if (!string.IsNullOrEmpty(node.PressedText)) UpdateCustomKeyLabel(key, node, down);
        }

        private void ApplyCustomKeyEdge(Key key, FmNode node, bool down, ProfileData d)
        {
            ApplyCustomKeyPressVisuals(key, node, down);
            // Press scale — the same animation the fixed layouts run from ProcessKeyGroup; the
            // custom input path used to skip it entirely, so 按压缩放 did nothing here. Per-node:
            // PressAnimEnabled opts out, UseCustomPressAnim overrides the global scale value.
            // / 按压缩放——与固定布局在 ProcessKeyGroup 里启动的同一动画；自定义输入路径此前
            // 完全没启动它，导致「按压缩放」在这里不生效。节点级：PressAnimEnabled 可退出，
            // UseCustomPressAnim 覆盖全局缩放值。
            if (d.EnablePressAnimation && node.PressAnimEnabled)
            {
                float pressScale = node.UseCustomPressAnim ? node.PressAnimScale : d.PressAnimationScale;
                float scaleTarget = down ? pressScale : 1f;
                if (key.currentAnim != null)
                    StopCoroutine(key.currentAnim);
                key.currentAnim = StartCoroutine(AnimateKeyScale(key, scaleTarget, PressAnimDurationFor(key)));
            }
            if (d.EnableRainEffect && node.RainEnabled)
            {
                if (down) rainSystem.TriggerRainEffect(key.shapeSlot, key);
                else rainSystem.ReleaseRainEffect(key.shapeSlot, key);
            }
        }

        private void RecordCustomInputPress(Key key, FmNode node, long timeMs, ProfileData d)
        {
            bool countChanged = RecordCustomPressCount(node, d);
            // CountInTotal controls Total membership only. KPS must continue to see every
            // physical/replay press, including nodes excluded from Total. / CountInTotal 只控制
            // Total 成员资格；KPS 仍必须看到所有物理/回放按压，包括被排除在 Total 之外的节点。
            PressTimes.Enqueue(timeMs);
            // KPS group queues must record EVERY press in the group, not just those whose
            // nodes opt into CountInTotal — otherwise a group with CountInTotal=false on all
            // its keys would always show KPS 0. / KPS 组队列必须记录该组的每次按压，而非仅
            // 记录选择 CountInTotal 的节点——否则全组 CountInTotal=false 时 KPS 恒为 0。
            EnqueueCustomGroupPress(node.GroupId, timeMs);
            // Counter bounce : kick on press — on whichever text is
            // visible (label when the count is hidden). / 计数器弹跳
            // （计数器弹跳动画）：按下时启动——作用在当前可见的文本上（计数隐藏时为标签）。
            if (node.CounterAnimEnabled && node.CounterAnimScale > 1.001f
                && (key.value != null || key.text != null))
            {
                if (!key.Bouncing)
                {
                    key.Bouncing = true;
                    TextMeshProUGUI target = node.HideCount || key.value == null ? key.text : key.value;
                    // Store the NEUTRAL base, not the live rect: the press transform has already
                    // been applied at this point, so capturing the rect would bake the pressed
                    // offset into the bounce's resting position. / 存中性基准而非当前 rect：此刻
                    // 按下变换已生效，捕获 rect 会把按下偏移固化进弹跳的静止位置。
                    key.BounceBasePos = target == key.value && key.value != null
                        ? key.customValueBasePos : key.customTextBasePos;
                    counterBounces.Add(key);
                }
                key.BounceStart = Time.unscaledTime;
            }
            if (node.PerKeyKps)
            {
                key.KpsLog.Enqueue(timeMs);
                _hasKeyPressActivity = true;
            }
            if (countChanged && key.value != null && !node.PerKeyKps)
            {
                NumBuffer.Format(node.Count, NodeThousands(node), out var buf, out int off, out int len);
                key.value.SetText(buf, off, len);
            }
        }

        private void ApplyCustomAllColors()
        {
            for (int i = 0; i < Keys.Length; i++)
            {
                Key key = Keys[i];
                if (key == null || key.CustomNode == null) continue;
                FmNode node = key.CustomNode;
                if (node.NodeType == 0 || node.NodeType == 3) ApplyCustomKeyColors(key, node, key.isPressed);
                else ApplyCustomSpecialColors(key, node, key.isPressed);

                // Global rain color changes must update the cached colors used by the next drop.
                // Previously only shape/text colors were refreshed, so non-overridden Custom nodes
                // kept the old color until a full rebuild. / 全局雨色变化要同步下一滴使用的缓存色；
                // 旧实现只刷新盒子/文字颜色，未覆盖的 Custom 节点要等完整重建才换色。
                byte rainByte = CustomRainRowByte(node);
                key.rainColor = node.UseCustomRainColor
                    ? NodeColor(node.RainColorBottom, rainSystem.GetRainColor(rainByte))
                    : rainSystem.GetRainColor(rainByte);
            }
        }

        private void RefreshCustomCountDisplays()
        {
            for (int i = 0; i < Keys.Length; i++)
            {
                Key key = Keys[i];
                if (key == null || key.CustomNode == null || key.value == null) continue;
                FmNode node = key.CustomNode;
                if (node.NodeType == 0 || node.NodeType == 3)
                {
                    if (node.PerKeyKps)
                    {
                        key.LastShownKps = int.MinValue; // force rewrite / 强制下帧重写
                    }
                    else
                    {
                        key.value.text = FormatCount(node.Count, node);
                    }
                }
            }
        }
    }
}
