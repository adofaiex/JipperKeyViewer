// Key MonoBehaviour: logical key / 按键 MonoBehaviour：逻辑按键
// Box geometry lives in the merged KeyShapeLayer; text lives under a per-key wrapper in the text
// canvas; rain drops live in the merged RainLayer reading key.rainList. This component stays on
// the key root, marking the key's position and holding state.
// 按键框几何在合并的 KeyShapeLayer 中；文本在文本画布的每键包裹层下；雨滴在合并 RainLayer 中读取
// key.rainList。本组件保留在按键根节点上，标记按键位置并持有状态。

using System.Collections.Generic;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Rain;

namespace JipperKeyViewer.KeyViewer
{
    /// <summary>
    /// Represents a single on-screen key / 表示一个屏幕上的按键
    /// Composed of a text label, count text, a shape slot in the merged layer, and an optional rain container / 由文本标签、计数文本、合并图层中的形状槽位和可选的雨滴容器组成
    /// </summary>
    public class Key : MonoBehaviour
    {
        /// <summary>Key label text (e.g. "Tab", "A") / 按键标签文本（如 "Tab"、"A"）</summary>
        public TextMeshProUGUI text;
        /// <summary>Press count text / 按键计数文本</summary>
        public TextMeshProUGUI value;
        public bool statSingleLineSeparated;
        /// <summary>Slot index in the merged KeyShapeLayer (-1 = none) / 合并 KeyShapeLayer 中的槽位索引（-1 = 无）</summary>
        public int shapeSlot = -1;
        /// <summary>Key box size (width, height) for layer/text positioning / 按键框尺寸（宽，高），用于图层与文本定位</summary>
        public Vector2 keySize;
        /// <summary>Rain color index (0=row1, 1=row2, 3=row3) / 雨滴颜色索引（0=第1排，1=第2排，3=第3排）</summary>
        public byte color;
        /// <summary>Pre-computed rain color for this key. This is the BOTTOM stop of a per-node two-
        /// colour body gradient. / 预先计算的该键雨滴颜色（按节点双色本体渐变的**底**色标）。
        /// The top stop deliberately has no field here: the rain system reads the node's own
        /// RainColorTop at the point of use, so a live colour edit cannot leave a stale mirror
        /// behind. / 顶色色标刻意**不**在这里设字段：雨滴系统在用时直接读节点自己的 RainColorTop，
        /// 故就地改色不会留下陈旧的镜像。</summary>
        public Color rainColor = Color.white;
        /// <summary>Counter bounce state  / 计数器弹跳状态（计数器弹跳动画）</summary>
        public bool Bouncing;
        public float BounceStart;
        public Vector2 BounceBasePos;
        /// <summary>Active rain drops list / 活跃中的雨滴列表</summary>
        public List<RawRain> rainList = new List<RawRain>();
        // The next image-list slot belongs to the key, not to the subset of drops still on screen.
        internal long rainSpriteCursor;
        /// <summary>Whether this key is currently pressed / 当前是否被按下</summary>
        public bool isPressed;
        /// <summary>UnscaledTime of this key's last rain press/release edge (-1 = none yet).
        /// Stateless tween anchors for the eased pressed-rain params: the current interpolated
        /// value is recomputed from (now - anchor) / duration at every drop creation, so a
        /// rebuild or layout switch can never desync an in-flight tween. /
        /// 该键最近一次雨滴按下/松开边沿的 UnscaledTime（-1 = 尚无）。供按下雨滴参数的无状态
        /// 缓动锚点：当前插值在每次雨滴创建时由 (now - anchor) / duration 重算，重建或切换布局
        /// 不可能让进行中的补间失步。</summary>
        public float rainPressEdgeTime = -1f;
        public float rainReleaseEdgeTime = -1f;
        /// <summary>False on a freshly created Key until the input poll has seeded isPressed from
        /// the PHYSICAL reading. Every overlay rebuild recreates all Keys with isPressed=false;
        /// without the seed, the first poll after a rebuild treated a key the user was holding as
        /// a brand-new press — count+1, TotalCount+1, KPS enqueue, a rain burst and a press
        /// animation per rebuild per held key. The seed applies visuals only (colors), never the
        /// edge side effects. Same first-sight convention the custom ghost path has always had.
        /// / 新建的 Key 在输入轮询首次以**物理**读数播种 isPressed 之前为假。每次覆盖层重建都会
        /// 以 isPressed=false 重建全部 Key；没有播种时，重建后的首次轮询会把用户正按住的键当成
        /// 全新按下——每次重建、每个按住的键都白加计数、总数、KPS、雨滴爆发与按压动画。播种
        /// 只施加视觉（颜色），绝不触发边沿副作用。与自定义鬼键路径一直以来的「首见」约定
        /// 相同。</summary>
        public bool PressStateSeeded;
        /// <summary>Running press-animation coroutine (null if none) / 运行中的按键动画协程（无则为 null）</summary>
        public Coroutine currentAnim;
        /// <summary>Text wrapper in the text canvas — center pivot over the key box, scaled on press / 文本画布中的文本包裹层，轴心在按键框中心，按压时缩放</summary>
        public Transform visuals;
        /// <summary>Base custom text positions before pressed-state offsets / 按下偏移前的自定义文字基准位置</summary>
        public Vector2 customTextBasePos;
        public Vector2 customValueBasePos;
        /// <summary>X offset for rain container alignment (0 for standard keys) / 雨滴容器的 X 偏移（标准按键为 0）</summary>
        public float rainOffsetX;
        /// <summary>DEPRECATED — no longer read by anything. Kept only so older saved layouts and
        /// any external code that writes it still compile.
        ///
        /// It used to be the key's own WIDTH (see SetupRainContainer), which is a different
        /// quantity from the drop's width, and rain alignment was computed against it. Because it
        /// is written in exactly ONE place — the FIXED-layout key factory — every FreeMake key
        /// kept the 50f default forever, so a node with Left/Right rain alignment had its drops
        /// offset by (50 - realWidth)/2 and hang outside the node box. The row defaults alone are
        /// 50/40/30, so row 2/3 nodes were visibly off with no user config at all. Alignment now
        /// uses the drop's own resolved width. Do not reintroduce a read of this field.
        /// 已废弃——**不再有任何读取点**。保留仅为让旧配置与外部写入代码仍能编译。
        ///
        /// 它过去存的是按键**自身宽度**（见 SetupRainContainer），与雨滴宽度是两个量，而雨滴
        /// 对齐正是拿它算的。由于它只有**固定布局**的按键工厂写过一次，每个 FreeMake 按键永远
        /// 保留 50f 默认值，于是左/右对齐的节点雨滴会按 (50 - 真实宽度)/2 偏移、挂在框外。
        /// 仅按排默认值本就是 50/40/30，故第 2/3 排节点在没任何配置时就已肉眼可见地偏。
        /// 对齐现已改用雨滴自身解析出的宽度。**不要**重新引入对本字段的读取。
        /// </summary>
        public float rainWidth = 50f;
        /// <summary>Backing node when this key belongs to a Custom layout / 自定义布局时对应的节点</summary>
        public FmNode CustomNode;
        private FmKeyBinding sampledBinding;
        private int heldMemberMask;

        internal bool SampleCustomBinding(System.Func<KeyCode, bool> isHeld, out int presses, out bool bindingChanged)
        {
            FmKeyBinding binding = CustomNode.Binding;
            bindingChanged = !ReferenceEquals(binding, sampledBinding);
            bool active = binding.Sample(isHeld, ref heldMemberMask, out presses);
            // On build or rebind, seed from held keys without manufacturing a count.
            if (bindingChanged) presses = 0;
            sampledBinding = binding;
            return active;
        }

        /// <summary>Same caching for the node's GHOST binding. Enum.TryParse scans ~500 KeyCode
        /// names with OrdinalIgnoreCase comparisons, so doing it per node per frame cost O(nodes ×
        /// 500) string compares every frame while the main binding above was already cached.
        /// 与节点**鬼键**绑定同款的缓存。Enum.TryParse 会对约 500 个 KeyCode 名字做
        /// OrdinalIgnoreCase 比较，故逐节点逐帧解析即每帧 O(节点数 × 500) 次字符串比较——而上面
        /// 的主绑定早已缓存。</summary>
        public KeyCode CustomGhostCode;
        public string CustomGhostBindCached;
        /// <summary>Per-key KPS press log for Custom nodes (ephemeral, rebuilt with the overlay) / 自定义节点的每键 KPS 队列（临时态，随覆盖层重建）</summary>
        public readonly Queue<long> KpsLog = new Queue<long>(32);
        /// <summary>Last per-key KPS value written to the counter text / 上一次写入计数文本的每键 KPS 值</summary>
        public int LastShownKps = int.MinValue;
        /// <summary>Last group Total written to a custom Total panel. Per KEY, not per group:
        /// several panels can share one group, and a group-keyed cache let the first panel
        /// suppress every sibling's refresh. / 上一次写入自定义 Total 面板的组总数。按「按键」
        /// 而非按「组」缓存：一个组可以有多个面板，按组缓存会让第一个面板把同组的其它面板
        /// 永远压掉不刷新。</summary>
        public long LastShownTotal = long.MinValue;
        /// <summary>Last group KPS written to a custom KPS panel — same per-key reasoning. /
        /// 上一次写入自定义 KPS 面板的组 KPS——同样按按键缓存。</summary>
        public int LastShownStatKps = int.MinValue;
        /// <summary>Image-key visuals: the RawImage replaces the shape-layer box, and the two
        /// textures swap on press / 图片按键视觉：RawImage 取代形状层盒子，两张贴图按压时切换</summary>
        public RectTransform CustomImageRect;
        internal Image DmNoteIcon;
        public RawImage CustomImage;
        public Texture2D CustomTexNormal;
        public Texture2D CustomTexPressed;
        internal Rendering.KvImagePlayback ImagePlayback;
        /// <summary>Active video texture for this image key, owned by KvVideoTextureManager.
        /// Static normal/pressed textures remain available for the press overlay and fallback. /
        /// 图片键当前视频纹理由 KvVideoTextureManager 管理；静态常态/按压纹理仍保留用于按压覆盖和回退。</summary>
        public RenderTexture CustomVideoTexture;
    }
}
