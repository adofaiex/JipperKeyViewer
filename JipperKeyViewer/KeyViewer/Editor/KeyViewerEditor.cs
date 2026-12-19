// FreeMake editor — an independent IMGUI window (its own MonoBehaviour OnGUI, a root-level
// GUI.Window that floats above the loader's settings panel). Canvas interactions: draw-order
// hit testing, click-picking that prefers the already-selected node in an overlap stack,
// double-click cycling through stacked hits, incremental drag deltas with a snap correction
// layered on top (the mouse never fights the snap), screen-edge/center snapping, "actually
// aligned" guide lines, and marquee selection with Shift-to-select locked background images.
// Undo is a whole-list JSON snapshot stack (EditorHistory).
// FreeMake 编辑器——独立 IMGUI 弹窗（挂在组件自己的 OnGUI 上，根级 GUI.Window，浮于加载器
// 设置面板之上）。画布交互：绘制序命中测试、重叠栈中优先保持已选中项、双击在堆叠命中间
// 循环拣选、累计增量式拖拽叠加吸附修正（鼠标不会与吸附打架）、屏幕边缘/中心吸附、"实际
// 对齐才显示"的对齐线、框选 + Shift 选锁定背景图。撤销为整表 JSON 快照栈（EditorHistory）。

using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using UnityEngine;

using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;
using JipperKeyViewer.KeyViewer.Editor;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private const int FmWindowId = 7717;
        private const float FmDoubleClickTime = 0.35f;
        private const float FmDoubleClickDist = 8f;
        private const float FmMinWindowWidth = 720f;
        private const float FmMinWindowHeight = 520f;
        private const float FmMinimapWidth = 150f;

        private enum FmGesture { None, Pending, DragNodes, Marquee, Resize }
        private enum FmCanvasPointer { None, Edit, Minimap, Pan }

        private bool editorOpen;
        private Rect editorRect = new Rect(90f, 60f, 1100f, 600f);
        private bool editorNeedsCentre = true;
        private Vector2 fmLayerScroll;
        private Vector2 fmScroll = Vector2.zero; // pan offset in screen px / 平移偏移（屏幕像素）
        private float fmZoom = 1f;
        private bool fmHasKeyFocus;
        private int fmWindowResizeControl;
        private Vector2 fmWindowResizePress;
        private Vector2 fmWindowResizeStart;
        private Vector2? fmPendingWindowSize;

        /// <summary>Editor selection: ordered list + membership set kept in sync. DrawEditorNode and
        /// DrawEditorMinimap ask "is this node selected?" once per node per frame, and
        /// List.Contains is O(n) — with everything selected on a 112-node document that is ~12k
        /// reference comparisons every frame just to pick highlight colours. The set makes it O(1)
        /// and, because every mutation goes through this type, the two can never disagree. /
        /// 编辑器选区：有序列表 + 同步的成员集合。DrawEditorNode 与 DrawEditorMinimap 每个节点
        /// 每帧都要问一次"是否选中"，而 List.Contains 是 O(n)——112 节点全选时每帧约 1.2 万次
        /// 引用比较，只为挑高亮颜色。集合让其变为 O(1)；所有修改都经由此类型，二者不会失步。</summary>
        private sealed class EditorSelectionList : IReadOnlyList<FmNode>
        {
            private readonly List<FmNode> order = new List<FmNode>();
            private readonly HashSet<FmNode> members = new HashSet<FmNode>();

            public int Count => order.Count;
            public FmNode this[int index] => order[index];

            public bool Contains(FmNode node) => node != null && members.Contains(node);

            public void Add(FmNode node)
            {
                if (node != null && members.Add(node)) order.Add(node);
            }

            public void AddRange(IEnumerable<FmNode> nodes)
            {
                if (nodes == null) return;
                foreach (FmNode n in nodes) Add(n);
            }

            public bool Remove(FmNode node)
            {
                if (node == null || !members.Remove(node)) return false;
                order.Remove(node);
                return true;
            }

            public void Clear()
            {
                order.Clear();
                members.Clear();
            }

            public List<FmNode> ToList() => new List<FmNode>(order);
            public IEnumerator<FmNode> GetEnumerator() => order.GetEnumerator();
            System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => order.GetEnumerator();
        }

        private readonly EditorSelectionList editorSelection = new EditorSelectionList();
        private readonly List<FmNode> editorClipboard = new List<FmNode>();
        private int editorPasteSerial;
        private readonly EditorHistory editorHistory = new EditorHistory();

        private FmGesture fmGesture;
        private FmCanvasPointer fmCanvasPointer;
        private int fmCanvasControl;
        private Vector2 fmLastPointerPosition;
        private Vector2 fmPressScreen;
        private Vector2 fmPressCanvas;
        private Vector2 fmMarqueeStart;
        private Vector2 fmMarqueeCur;
        private bool fmDragArmed;
        private bool fmDragMoved;
        private bool fmDragHistoryPushed;
        private bool fmAxisLocked;
        private bool fmLockToX;
        private bool fmMarqueeIncludeLocked;
        private readonly Dictionary<FmNode, Vector2> fmDragStart = new Dictionary<FmNode, Vector2>();
        /// <summary>The ACTIVE node of the selection — the last one the user clicked. The
        /// property panel shows THIS node's values (falling back to the list head when the
        /// selection came from a marquee/select-all, which has no click order). /
        /// 选区的活动节点——用户最后点击的那个。属性面板显示它的值（框选/全选没有点击顺序，
        /// 回落到列表首项）。</summary>
        private FmNode fmActiveNode;
        private readonly List<FmNode> fmHitBuffer = new List<FmNode>();
        private float fmLastClickTime = -10f;
        private Vector2 fmLastClickPos = new Vector2(float.MinValue, float.MinValue);
        private FmNode fmCaptureNode;
        private char fmCaptureJoin; // '\0' replaces; '+' and '|' extend the current binding.
        /// <summary>Node whose GHOST key is being captured (separate from the main binding
        /// capture). / 正在捕获鬼键的节点（与主键绑定捕获相互独立）。</summary>
        private FmNode fmCaptureGhostNode;
        private Vector2 fmPropsScroll;
        private GUIStyle fmNodeLabelStyle;
        private GUIStyle fmVideoGlyphStyle;
        /// <summary>Control id of the expanded per-node easing picker (null = none) / 展开的节点级缓动选择器的控件 id（null = 无）</summary>
        private string fmEasingPicker;
        private GUIStyle fmHintStyle;
        private readonly Dictionary<string, Texture2D> fmTexCache = new Dictionary<string, Texture2D>();
        /// <summary>Paths whose load already failed — kept apart from fmTexCache so a null result
        /// does not need to live in the texture map (see EditorNodeTexture). / 加载已失败的路径，
        /// 与 fmTexCache 分开存放，使 null 结果不必混在贴图表里（见 EditorNodeTexture）。</summary>
        private readonly HashSet<string> fmTexFailures = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private readonly List<string> fmScratchKeys = new List<string>();
        private readonly List<FmNode> fmOrderBuffer = new List<FmNode>();
        private bool fmGroupsExpanded = true;
        private string fmActiveGroupId = ""; // target group for new stat panels / 新建面板的目标组
        private Rect fmLastCanvasRect;
        private (int dx, int dy) fmResizeDirection;
        private bool fmResizeMoved;
        private bool fmResizeHistoryPushed;
        private Rect fmResizeBBox;
        private readonly List<KeyValuePair<FmNode, Rect>> fmResizeOrig = new List<KeyValuePair<FmNode, Rect>>();
        private readonly List<float> fmSiblingW = new List<float>();
        private readonly List<float> fmSiblingH = new List<float>();

        private struct FmAlignLine
        {
            public bool Vertical;
            public float Coord, Min, Max;
        }

        private readonly List<FmAlignLine> fmAlignLines = new List<FmAlignLine>();

        /// <summary>Open the editor (called from the Layout tab) / 打开编辑器（布局页按钮调用）</summary>
        internal void OpenFreeMakeEditor()
        {
            editorOpen = true;
            editorNeedsCentre = true;
            // The first edit must be undoable back to the state the editor opened on. Without
            // this seeded baseline the timeline started empty, position stayed at -1 after the
            // first Push and CanUndo was false — the user's first structural edit could never
            // be undone, and the one after it walked straight past it. /
            // 首次编辑必须能撤回到打开编辑器时的状态。没有这条基线时时间线从空开始，首次 Push
            // 后 position 停在 -1、CanUndo 为 false——首个结构编辑永远撤不掉，紧随其后的那次
            // 则直接跨过它。
            SeedEditorHistoryBaseline();
        }

        /// <summary>Root-level window host: a plain MonoBehaviour OnGUI keeps the popup fully
        /// independent of the loader's own window nesting. / 根级窗口宿主：组件自身的 OnGUI 让
        /// 弹窗完全独立于加载器窗口的嵌套。</summary>
        private void OnGUI()
        {
            if (Settings == null) return;
            if (!editorOpen) return;
            Event e = Event.current;
            if (e != null && e.type == EventType.MouseDown)
                fmHasKeyFocus = editorRect.Contains(e.mousePosition);
            editorRect.width = Mathf.Clamp(editorRect.width, FmMinWindowWidth, Mathf.Max(FmMinWindowWidth, Screen.width));
            editorRect.height = Mathf.Clamp(editorRect.height, FmMinWindowHeight, Mathf.Max(FmMinWindowHeight, Screen.height));
            editorRect.x = Mathf.Clamp(editorRect.x, 0f, Mathf.Max(0f, Screen.width - editorRect.width));
            editorRect.y = Mathf.Clamp(editorRect.y, 0f, Mathf.Max(0f, Screen.height - editorRect.height));
            FinishEditorPointerBeforeWindowControls(e);
            KeyViewerUiTheme.Scope theme = KeyViewerUiTheme.Apply();
            try
            {
                KeyViewerUiTheme.DrawWindowShadow(editorRect);
                editorRect = ApplyEditorWindowResize(GUI.Window(FmWindowId, editorRect,
                    DrawFreeMakeWindow, "FreeMake — " + (Settings.CurrentProfile ?? "")));
            }
            finally
            {
                theme.Dispose();
            }
        }

        private void DrawFreeMakeWindow(int id)
        {
            Event e = Event.current;
            HandleEditorResize(e);
            if (!IsCustomLayout)
            {
                GUILayout.BeginVertical(KeyViewerUiTheme.EditorPanelStyle, GUILayout.MinWidth(320f));
                GUILayout.Space(8f);
                GUILayout.Label(I18n.Tr("fm_not_custom_hint"), KeyViewerUiTheme.EditorMutedStyle);
                if (GUILayout.Button(I18n.Tr("fm_switch_custom"),
                    KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(34f)))
                {
                    Settings.Data.KeyViewerStyle = KeyviewerStyle.Custom;
                    ChangeKeyViewer();
                    SaveSettingsFromGui();
                    editorNeedsCentre = true;
                }
                GUILayout.EndVertical();
                GUI.DragWindow(new Rect(0, 0, 10000f, 24f));
                return;
            }

            DrawEditorToolbar();
            BeginTextInputPass();
            GUILayout.BeginHorizontal(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawEditorLayerSidebar();
            GUILayout.Space(8f);

            GUILayout.BeginVertical(KeyViewerUiTheme.EditorCanvasStyle, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            DrawEditorPanelHeading("fm_canvas");
            Rect canvasRect = GUILayoutUtility.GetRect(1f, 1f, GUILayout.MinWidth(180f),
                GUILayout.MinHeight(160f), GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            HandleEditorCanvas(canvasRect, e);
            GUILayout.EndVertical();

            GUILayout.Space(8f);
            DrawEditorInspectorPane();
            GUILayout.EndHorizontal();
            DrawEditorWorkspaceFooter();
            // EditorGcBuffers() below is this window's scoped sweep. Calling the shared
            // EndTextInputPass() here was wrong: it skips "fme_" entries (correct) but sweeps every
            // NON-"fme_" one — and this pass had just CLEARED textCtrlsDrawnThisPass, so that set
            // held only editor names. With both windows open, every settings-window text buffer was
            // therefore judged "not drawn" and dropped: click the FreeMake editor while typing a
            // hex colour or a slider value in the settings window and the in-progress text is
            // silently discarded. The only escape was `key == focused`, which stops applying the
            // moment focus moves into the editor — exactly the case that triggers it.
            // 下方 EditorGcBuffers() 才是本窗口的清扫。此前在此处调用共用的 EndTextInputPass()
            // 是错的：它跳过 "fme_" 条目（正确），却会清扫**所有非** "fme_" 的条目——而本 pass 刚
            // 清空过 textCtrlsDrawnThisPass，故该集合里只有编辑器的名字。于是两个窗口同时打开时，
            // 设置窗口的每一个文本缓冲都被判为「本 pass 未绘制」而丢弃：在设置窗口输入十六进制色或
            // 滑杆值时点一下 FreeMake 编辑器，进行中的文本就被静默清掉。唯一的豁免是
            // `key == focused`，而它恰好在焦点移进编辑器的那一刻失效——正是触发条件本身。
            GUI.DragWindow(new Rect(0f, 0f, Mathf.Max(0f, editorRect.width - 48f), 24f));
            EditorGcBuffers();
        }

        // ======================== toolbar / 工具栏 ========================

        private void DrawEditorToolbar()
        {
            Color previousBackground = GUI.backgroundColor;
            bool previousEnabled = GUI.enabled;
            GUI.backgroundColor = Color.white;
            GUILayout.BeginVertical(KeyViewerUiTheme.EditorToolbarStyle);
            GUI.backgroundColor = Color.white;
            try
            {
            GUILayout.BeginHorizontal();
            if (GUILayout.Button(I18n.Tr("fm_copy"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) EditorCopySelection();
            if (GUILayout.Button(I18n.Tr("fm_paste"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) EditorPaste();
            Color previousActionBackground = GUI.backgroundColor;
            GUI.backgroundColor = KeyViewerUiTheme.Danger;
            if (GUILayout.Button(I18n.Tr("fm_delete"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) EditorDeleteSelection();
            GUI.backgroundColor = previousActionBackground;
            GUILayout.Space(8f);
            GUI.enabled = editorHistory.CanUndo;
            if (GUILayout.Button(I18n.Tr("fm_undo"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) EditorUndo();
            GUI.enabled = editorHistory.CanRedo;
            if (GUILayout.Button(I18n.Tr("fm_redo"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) EditorRedo();
            GUI.enabled = previousEnabled;
            GUILayout.FlexibleSpace();
            GUILayout.Label(Settings.CurrentProfile ?? string.Empty, KeyViewerUiTheme.ProfileStyle, GUILayout.MaxWidth(190f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (GUILayout.Button(I18n.Tr("fm_select_all"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) EditorSelectAll();
            if (GUILayout.Button(I18n.Tr("fm_clear_sel"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f)))
            {
                editorSelection.Clear();
                fmActiveNode = null;
            }
            GUILayout.Space(6f);
            // Built-in layout presets (the fixed layouts' hardcoded arrangements, generated as
            // editable nodes) + canvas wipe. Both push history — Ctrl+Z restores. /
            // 内置布局预设（固定布局的硬编码排布生成为可编辑节点）与清空画布。两者都入撤销栈
            // ——Ctrl+Z 可恢复。
            if (GUILayout.Button(I18n.Tr("fm_presets"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) fmPresetStripOpen = !fmPresetStripOpen;
            if (GUILayout.Button(I18n.Tr("fm_arrange"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) fmArrangeStripOpen = !fmArrangeStripOpen;
            previousActionBackground = GUI.backgroundColor;
            GUI.backgroundColor = KeyViewerUiTheme.Danger;
            if (GUILayout.Button(I18n.Tr("fm_wipe"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f))) EditorWipeCanvas();
            GUI.backgroundColor = previousActionBackground;
            GUILayout.FlexibleSpace();
            if (GUILayout.Button(I18n.Tr("fm_close"), KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Height(29f)))
            {
                // Closing the editor flushes any pending debounced changes and cancels any
                // in-progress capture/drag so stale node references cannot eat the next keypress.
                // 关闭编辑器时冲刷挂起的去抖变更，并取消进行中的捕获/拖拽，避免旧节点引用吞掉下一次按键。
                FinishEditorCanvasPointer();
                editorOpen = false;
                fmHasKeyFocus = false;
                ClearEditorInteractionState();
                // Drop the undo timeline with the window. Every entry is a whole-document JSON
                // snapshot (~0.5 MB at 112 nodes), and only a Profile switch used to release them
                // — so a long session that opened and closed the editor dozens of times kept tens
                // of megabytes of dead history resident, and reopening showed an undo stack whose
                // base predated the window itself.
                // 随窗口一并丢弃撤销时间线。每条都是整份文档的 JSON 快照（112 节点时约 0.5 MB），
                // 而此前只有切换配置才释放——于是长时间会话里反复开关编辑器数十次，会常驻数十 MB
                // 的无用历史，重开后还会看到一条基线早于窗口本身的撤销栈。
                editorHistory.Clear();
                editorBaselineSeeded = false;
                SaveSettings();
            }
            GUILayout.EndHorizontal();
            // Preset strip: one click applies a built-in layout as editable nodes. The toggle
            // picks the target — a NEW profile (default, non-destructive) or the CURRENT
            // canvas (undoable replace). / 预设条：一键把内置布局生成为可编辑节点。开关选择
            // 目标——新建配置（默认，非破坏）或当前配置画布（可撤销的替换）。
            if (fmPresetStripOpen)
            {
                GUILayout.BeginHorizontal();
                fmPresetNewProfile = KeyViewerUiTheme.Switch(fmPresetNewProfile, I18n.Tr("fm_preset_new_profile"), GUILayout.MinWidth(120f));
                // Skips Custom by VALUE, not by position: `picked` is passed straight through as a
                // KeyviewerStyle, so the array must stay index-aligned with KeyLayoutNames. The old
                // inline truncation only skipped Custom because Custom happened to be declared last;
                // one more layout added after it would have shown a bogus "Custom" entry and hidden
                // the new layout, with no error anywhere. See KeyViewer.BuildPresetStripNames.
                // 按**取值**跳过 Custom 而非按位置：`picked` 会被直接当作 KeyviewerStyle 传下去，故
                // 该数组必须与 KeyLayoutNames 保持下标对齐。此前就地截尾之所以跳过 Custom，只因
                // Custom 恰好声明在最后；若在其后再加一个布局，就会多出一个假的「Custom」项并把刚加
                // 的布局藏起来，且不报任何错。详见 KeyViewer.BuildPresetStripNames。
                string[] names = BuildPresetStripNames();
                int picked = KeyViewerUiTheme.SelectionGrid(-1, names, names.Length, GUILayout.MinHeight(22f));
                GUILayout.EndHorizontal();
                if (picked >= 0)
                {
                    fmPresetStripOpen = false;
                    EditorApplyPreset(picked, fmPresetNewProfile);
                }
            }
            // Arrange strip: align/distribute the selection and stamp array copies. /
            // 排列条：对选区对齐/等距分布，以及阵列复制。
            if (fmArrangeStripOpen)
            {
                GUILayout.BeginHorizontal();
                GUI.enabled = editorSelection.Count >= 2;
                if (GUILayout.Button(I18n.Tr("fm_align_left"), GUILayout.MinWidth(34f))) EditorAlignSelection(0);
                if (GUILayout.Button(I18n.Tr("fm_align_hcenter"), GUILayout.MinWidth(34f))) EditorAlignSelection(1);
                if (GUILayout.Button(I18n.Tr("fm_align_right"), GUILayout.MinWidth(34f))) EditorAlignSelection(2);
                if (GUILayout.Button(I18n.Tr("fm_align_top"), GUILayout.MinWidth(34f))) EditorAlignSelection(3);
                if (GUILayout.Button(I18n.Tr("fm_align_vcenter"), GUILayout.MinWidth(34f))) EditorAlignSelection(4);
                if (GUILayout.Button(I18n.Tr("fm_align_bottom"), GUILayout.MinWidth(34f))) EditorAlignSelection(5);
                GUI.enabled = editorSelection.Count >= 3;
                if (GUILayout.Button(I18n.Tr("fm_dist_h"), GUILayout.MinWidth(34f))) EditorDistributeSelection(true);
                if (GUILayout.Button(I18n.Tr("fm_dist_v"), GUILayout.MinWidth(34f))) EditorDistributeSelection(false);
                GUI.enabled = true;
                GUILayout.EndHorizontal();
                GUILayout.BeginHorizontal();
                GUILayout.Label(I18n.Tr("fm_array_count"), GUILayout.Width(40f));
                fmArrayCountText = TextInputField("fme_arr_n", fmArrayCountText, GUILayout.Width(34f));
                GUILayout.Label(I18n.Tr("fm_array_spacing"), GUILayout.Width(40f));
                fmArraySpacingText = TextInputField("fme_arr_s", fmArraySpacingText, GUILayout.Width(44f));
                float arrayGap = 0f;
                bool arrayOk = int.TryParse(fmArrayCountText.Trim(), out int arrayN) && arrayN >= 1 && arrayN <= 200
                    && float.TryParse(fmArraySpacingText.Replace("—", "").Trim(), out arrayGap);
                GUI.enabled = arrayOk && editorSelection.Count > 0;
                if (GUILayout.Button(I18n.Tr("fm_array_h"), GUILayout.MinWidth(64f))) EditorArraySelection(true, arrayN, arrayGap);
                if (GUILayout.Button(I18n.Tr("fm_array_v"), GUILayout.MinWidth(64f))) EditorArraySelection(false, arrayN, arrayGap);
                GUI.enabled = true;
                GUILayout.EndHorizontal();
            }
            }
            finally
            {
                GUI.enabled = previousEnabled;
                GUILayout.EndVertical();
                GUI.backgroundColor = previousBackground;
            }
        }

        private bool fmPresetStripOpen;
        private bool fmPresetNewProfile = true;
        private bool fmArrangeStripOpen;
        private string fmArrayCountText = "4";
        private string fmArraySpacingText = "20";

        /// <summary>Apply a built-in layout preset. `newProfile` (default) lands it in a NEW
        /// profile cloned from the current one — the current layout untouched; otherwise it
        /// REPLACES the current canvas in place (undoable, one Ctrl+Z). /
        /// 应用内置布局预设。`newProfile`（默认）落进克隆自当前配置的新建 Profile——当前布局
        /// 原封不动；否则就地替换当前画布（可撤销，一步 Ctrl+Z 找回）。</summary>
        private void EditorApplyPreset(int styleIndex, bool newProfile = true)
        {
            if (styleIndex < 0 || styleIndex >= 8) return; // 0-7 = 12K/16K/20K/10K/8K/14K/24K/108K
            if (newProfile && (hostDestroyPending || !ReferenceEquals(instance, this))) return;
            KeyviewerStyle style = (KeyviewerStyle)styleIndex;
            List<FmNode> nodes = BuildPresetNodes(style, out int nextId);
            if (!newProfile)
            {
                // ADD into the current canvas — existing nodes stay untouched (a replace here
                // wiped the user's layout once). The batch lands in its OWN new layer group FIRST —
                // per-group stat uniqueness then keeps the preset's KPS/Total even when other
                // groups already carry panels. Shift out of overlap when needed. /
                // 追加进当前画布——现有节点原封不动（此前误做成整画布替换）。批次先落入自己的
                // 新建图层组——按组的面板唯一性因此能保住预设的 KPS/Total（即使其它组已有
                // 面板）。与现有节点重叠时整体挪到空白处。
                string presetGroupId = Settings.Data.AllocateLayerGroupId();
                Settings.Data.LayerGroups.Add(new FmLayerGroup
                {
                    Id = presetGroupId,
                    Name = KeyLayoutNames[styleIndex] + "-" + I18n.Tr("fm_presets"),
                    Visible = true,
                });
                foreach (FmNode n in nodes) n.GroupId = presetGroupId;
                List<FmNode> currentNodes = Settings.Data.CustomNodes;
                List<FmNode> add = nodes
                    .Where(n => !(n.NodeType == 1 && GroupHasStat(n.GroupId, 1))
                             && !(n.NodeType == 2 && GroupHasStat(n.GroupId, 2)))
                    .ToList();
                if (add.Count > 0 && currentNodes.Count > 0)
                {
                    float exMinX = currentNodes.Min(n => n.X), exMaxX = currentNodes.Max(n => n.X + n.Width);
                    float exMinY = currentNodes.Min(n => n.Y), exMaxY = currentNodes.Max(n => n.Y + n.Height);
                    float nxMin = add.Min(n => n.X), nxMax = add.Max(n => n.X + n.Width);
                    float nyMin = add.Min(n => n.Y), nyMax = add.Max(n => n.Y + n.Height);
                    bool overlap = nxMin < exMaxX && nxMax > exMinX && nyMin < exMaxY && nyMax > exMinY;
                    if (overlap)
                    {
                        // Prefer the free space to the right; fall below when it would run past
                        // the canvas reference width. / 优先放到现有内容右侧；超出画布参考宽度
                        // 则放到下方。
                        float dx = exMaxX + 20f - nxMin;
                        if (nxMax + dx > 1920f)
                        {
                            float dy = exMaxY + 20f - nyMin;
                            foreach (FmNode n in add) n.Y += dy;
                        }
                        else
                        {
                            foreach (FmNode n in add) n.X += dx;
                        }
                    }
                }
                Settings.Data.CustomNodeNextId = nextId;
                Settings.Data.CustomNodes.AddRange(add);
                EnsureCustomNodes();
                editorSelection.Clear();
                editorSelection.AddRange(add);
                PushEditorCreation(add);
                EditorMutated();
                return;
            }
            string oldName = Settings.CurrentProfile;
            string[] oldNames = Settings.ProfileNames;
            ProfileData oldData = Settings.Data;
            // Serialization refreshes these mirrors and stamps even before the file write.
            var oldNodes = oldData.CustomNodesData;
            var oldGroups = oldData.LayerGroupsData;
            int oldVersion = oldData.DataVersion, oldDefaults = oldData.NodeDefaultsVersion;
            int oldTab = Settings.UiTab;
            bool committed = false;
            GuardedSave("the preset profile", () =>
            {
                if (profileLoadError != null) throw new IOException(profileLoadError);
                string sourceJson = SerializeCurrentProfileForSave();
                var preset = JsonConvert.DeserializeObject<ProfileData>(sourceJson, ProfileData.ProfileSerializer);
                if (preset == null) throw new InvalidDataException("Could not clone the current profile");

                string baseName = KeyLayoutNames[styleIndex] + "-" + I18n.Tr("fm_presets");
                var used = new HashSet<string>(oldNames ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase) { oldName };
                string name = baseName;
                for (int k = 2; used.Contains(name) || File.Exists(GetProfilePath(name)); k++)
                    name = baseName + " " + k;
                string groupId = preset.AllocateLayerGroupId();
                preset.LayerGroups.Add(new FmLayerGroup { Id = groupId, Name = baseName, Visible = true });
                foreach (FmNode node in nodes) node.GroupId = groupId;
                preset.CustomNodes = nodes;
                preset.CustomNodeNextId = nextId;

                Settings.CurrentProfile = name;
                Settings.ProfileNames = (oldNames ?? Array.Empty<string>()).Concat(new[] { name }).ToArray();
                Settings.Data = preset;
                Settings.UiTab = settingsGuiTab;
                EnsureCustomNodes();
                if (IsCustomLayout) RecalculateCustomTotalCount();
                SavePresetWithOutgoingProfile(oldName, oldData, sourceJson);
                committed = true;
            }, () =>
            {
                Settings.CurrentProfile = oldName;
                Settings.ProfileNames = oldNames;
                Settings.Data = oldData;
                oldData.CustomNodesData = oldNodes;
                oldData.LayerGroupsData = oldGroups;
                oldData.DataVersion = oldVersion;
                oldData.NodeDefaultsVersion = oldDefaults;
                Settings.UiTab = oldTab;
            });
            if (!committed) return;

            guiSaveDirty = false;
            // History, selection, preview textures and the live overlay still belong to the
            // old canvas until both the preset file and its active name are on disk.
            try
            {
                ResetEditorHistoryForProfileSwitch();
                if (KeyViewerObject == null) KvImageLoader.BeginProfile(Settings.Data);
                else if (IsCustomLayout) ResetKeyViewer();
            }
            catch (Exception e) { Loader.Error($"Preset '{Settings.CurrentProfile}' was saved but could not be displayed: {e.Message}"); }
        }

        private List<FmNode> BuildPresetNodes(KeyviewerStyle style, out int nextId)
        {
            List<FmNode> nodes = new List<FmNode>();
            LayoutDesc layout = GetLayout(style);
            // Must mirror GetKeyCode's mapping — a missing case (Key16 was) silently fell to the
            // key24 default and preset nodes got the wrong profile's bindings. Texts likewise. /
            // 必须与 GetKeyCode 的映射一致——漏掉某个 case（此前漏了 Key16）会静默落到默认
            // 分支，预设节点就带上了错误的绑定数组。文本同理。
            string[] texts;
            KeyCode[] binds;
            switch (style)
            {
                case KeyviewerStyle.Key8: binds = Settings.Data.key8; texts = Settings.Data.key8Text; break;
                case KeyviewerStyle.Key10: binds = Settings.Data.key10; texts = Settings.Data.key10Text; break;
                case KeyviewerStyle.Key12: binds = Settings.Data.key12; texts = Settings.Data.key12Text; break;
                case KeyviewerStyle.Key14: binds = Settings.Data.key14; texts = Settings.Data.key14Text; break;
                case KeyviewerStyle.Key16: binds = Settings.Data.key16; texts = Settings.Data.key16Text; break;
                case KeyviewerStyle.Key20: binds = Settings.Data.key20; texts = Settings.Data.key20Text; break;
                case KeyviewerStyle.Key24: binds = Settings.Data.key24; texts = Settings.Data.key24Text; break;
                case KeyviewerStyle.Full108: binds = Settings.Data.key108; texts = null; break; // no per-key texts on 108K / 108K 无每键文本
                default: binds = Settings.Data.key16; texts = Settings.Data.key16Text; break;
            }
            int id = Settings.Data.CustomNodeNextId;
            FmNode NewNode(int type, float x, float centerY, float w, float h) => new FmNode
            {
                NodeType = type,
                Id = id++,
                X = x,
                Y = 1080f - centerY - h * 0.5f,
                Width = w,
                Height = h,
            };
            int[] counts = Settings.Data.Count;
            // 108K full keyboard: the shared slot table + the same 56px column-step/6px gap
            // math the fixed layout uses; tall keys (+/Enter) span two rows. The fixed keyboard
            // never rains, so preset nodes start with rain off. / 108K 全键盘：共享槽位表 +
            // 与固定布局相同的 56px 列步进/6px 间隙换算；竖长键（+/回车）跨两行。固定全键盘
            // 从不下雨，预设节点雨滴默认关闭。
            if (style == KeyviewerStyle.Full108)
            {
                const float U = 50f;
                const float colStep = 56f;
                const float gap = 6f;
                const float rightClusterShift = 4f * colStep;
                const float rowStep = 56f;
                foreach (var s in Full108SlotTable())
                {
                    float x = (float)s.x * colStep / U - (s.idx >= 78 ? rightClusterShift : 0f);
                    float w, h, cy;
                    if (s.idx == 95 || s.idx == 104)
                    {
                        w = colStep - gap;
                        h = rowStep + 50f;
                        cy = (s.idx == 95 ? (468f + 412f) : (300f + 356f)) * 0.5f;
                    }
                    else
                    {
                        w = (float)s.w * colStep / U - gap;
                        h = 50f;
                        cy = (float)s.y;
                    }
                    FmNode n = NewNode(0, x, cy, w, h);
                    KeyCode kc = s.idx < binds.Length ? binds[s.idx] : KeyCode.None;
                    if (kc != KeyCode.None) n.KeyBind = kc.ToString();
                    nodes.Add(n);
                }
                if (Settings.Data.FullKeyboardShowKpsTotal)
                {
                    float ktW = Settings.Data.FullKeyboardKpsTotalSize;
                    FmNode kps = NewNode(1, Settings.Data.FullKpsPosition.x * CanvasWidth,
                        (1f - Settings.Data.FullKpsPosition.y) * 1080f, ktW, 30f);
                    kps.CustomText = Settings.Data.KpsLabel;
                    nodes.Add(kps);
                    FmNode total = NewNode(2, Settings.Data.FullTotalPosition.x * CanvasWidth,
                        (1f - Settings.Data.FullTotalPosition.y) * 1080f, ktW, 30f);
                    total.CustomText = Settings.Data.TotalLabel;
                    nodes.Add(total);
                }
                nextId = id;
                return nodes;
            }
            // Rain start offsets: reproduce the fixed layout's launch line. The fixed rows tune
            // each row's start-Y so every row's trail head starts at the SAME height; custom
            // nodes always launch from node-top+2, which only matches row 1 by numbers. Seed
            // offY = rowStartY + 273 - height so preset rows 2/3 launch from the same line as
            // the fixed layout does (front row computes to 0 with the stock -223). /
            // 雨滴起始偏移：复刻固定布局的发射线。固定布局各排起始高度经过调校，各排雨滴头从
            // 同一高度起跳；自定义节点恒从节点顶边+2起跳，数值上只与第 1 排吻合。按
            // offY = 排起始Y + 273 - 节点高 播种，让预设的第 2/3 排也跳到同一条线（前排按
            // 出厂 -223 计算恰好为 0）。
            float RowStartY(int rainRow) => rainRow <= 0 ? Settings.Data.RainStartYRow1
                : rainRow == 1 ? Settings.Data.RainStartYRow2 : Settings.Data.RainStartYRow3;
            // Front row: 8 keys at the fixed layout's front-Y. Counts and custom texts carry over
            // from the source profile's per-slot arrays. / 前排：固定布局前排 Y 上的 8 键。
            // 计数与自定义文本按槽位从源配置的数组继承。
            for (int i = 0; i < 8 && i < binds.Length; i++)
            {
                FmNode n = NewNode(0, 54f * i, layout.frontY, 50f, 50f);
                if (binds[i] != KeyCode.None) n.KeyBind = binds[i].ToString();
                if (i < counts.Length) n.Count = counts[i];
                if (texts != null && i < texts.Length) n.CustomText = texts[i] ?? "";
                n.RainEnabled = true;
                n.RainOffsetY = RowStartY(0) + 273f - 50f;
                nodes.Add(n);
            }
            // Back extras + KPS/Total from the same LayoutDesc the fixed layout uses. /
            // 后排扩展与 KPS/Total 来自固定布局用的同一 LayoutDesc。
            if (layout.extras != null)
            {
                foreach (var e in layout.extras)
                {
                    if (e.index == -1 || e.index == -2)
                    {
                        FmNode n = NewNode(e.index == -1 ? 1 : 2, e.x, e.y, e.w, e.slim ? 30f : 50f);
                        n.CustomText = e.index == -1 ? Settings.Data.KpsLabel : Settings.Data.TotalLabel;
                        nodes.Add(n);
                    }
                    else if (e.index >= 0 && e.index < binds.Length)
                    {
                        FmNode n = NewNode(0, e.x, e.y, e.w, 50f);
                        if (binds[e.index] != KeyCode.None) n.KeyBind = binds[e.index].ToString();
                        if (e.index < counts.Length) n.Count = counts[e.index];
                        if (texts != null && e.index < texts.Length) n.CustomText = texts[e.index] ?? "";
                        n.RainEnabled = true;
                        n.RainRow = Mathf.Clamp(e.rainRow, 0, 2);
                        n.RainOffsetY = RowStartY(n.RainRow) + 273f - 50f;
                        nodes.Add(n);
                    }
                }
            }
            // Foot keys — same geometry as the fixed foot layout, when one is set. Counts/texts
            // map to the FootKeyBase-anchored slots. / 脚键——设置了脚键布局时，按固定脚键的
            // 几何生成。计数/文本按 FootKeyBase 起的槽位映射。
            int footSize = FootKeySize(Settings.Data.FootKeyViewerStyle);
            if (footSize > 0)
            {
                KeyCode[] footBinds = GetFootKeyCode();
                // GetFootKeyText(), not a fourth inline copy of the same style switch. The two
                // copies disagreed on the fallback arm: this one returned null where the canonical
                // returns new string[0]. Nothing crashed only because the very next line happened to
                // null-check the result — a new caller that did not would have NRE'd, and a new
                // FootKeyviewerStyle would have had to be taught to each copy separately.
                // 用 GetFootKeyText()，而非同一份样式 switch 的第四份内联拷贝。两份拷贝的回退分支
                // 并不一致：这里返回 null、正典返回 new string[0]。之所以没出事，只是因为紧接着那
                // 行恰好判了空——将来不判空的调用方就会 NRE；而新增样式则必须分别教给每一份拷贝。
                string[] footTexts = GetFootKeyText();
                for (int i = 0; i < footSize && i < footBinds.Length; i++)
                {
                    int col = footSize <= 8 || i < 8 ? i : i - 8;
                    int row = footSize <= 8 || i < 8 ? 0 : 1;
                    int baseY = footSize > 8 ? 15 + 34 : 15;
                    int x = 432 + col * 34;
                    if (footSize > 8 && row == 1) x += (8 - (footSize - 8)) * 17;
                    FmNode n = NewNode(0, x, baseY - row * 34, 30f, 30f);
                    if (footBinds[i] != KeyCode.None) n.KeyBind = footBinds[i].ToString();
                    n.HideCount = true; // foot keys hide counts by default (fixed-layout look) / 脚键默认隐藏计数（固定布局同款）
                    int slot = FootKeyBase + i;
                    if (slot < counts.Length) n.Count = counts[slot];
                    if (footTexts != null && i < footTexts.Length) n.CustomText = footTexts[i] ?? "";
                    nodes.Add(n);
                }
            }
            nextId = id;
            return nodes;
        }

        /// <summary>Clear the whole canvas (undoable). / 清空整个画布（可撤销）。</summary>
        private void EditorWipeCanvas()
        {
            List<FmNode> nodes = Settings.Data.CustomNodes;
            if (nodes.Count == 0) return;
            var removedCounts = new Dictionary<int, int>(nodes.Count);
            foreach (FmNode node in nodes)
            {
                ClearCaptureForNode(node);
                if (node != null) removedCounts[node.Id] = node.Count;
            }
            Settings.Data.CustomNodes = new List<FmNode>();
            CommitEditorDeletion(EditorHistory.CountEdit.ForDeletedNodes(removedCounts));
        }

        /// <summary>Seed a node's per-node rain shadow from its selected rain row's settings. /
        /// 用节点所选雨滴排的设置为其节点级雨滴阴影做种子。</summary>
        private static void SeedRainShadowFromRow(FmNode n)
        {
            ProfileData d = Settings.Data;
            int row = Mathf.Clamp(n.RainRow, 0, 2) + 1; // 1..3
            n.RainShadowEnabled = row == 1 ? d.EnableRainShadowRow1 : row == 2 ? d.EnableRainShadowRow2 : d.EnableRainShadowRow3;
            Color c = row == 1 ? d.RainShadowColorRow1 : row == 2 ? d.RainShadowColorRow2 : d.RainShadowColorRow3;
            n.RainShadowColor = new[] { c.r, c.g, c.b, c.a };
            n.RainShadowOffsetX = row == 1 ? d.RainShadowOffsetXRow1 : row == 2 ? d.RainShadowOffsetXRow2 : d.RainShadowOffsetXRow3;
            n.RainShadowOffsetY = row == 1 ? d.RainShadowOffsetYRow1 : row == 2 ? d.RainShadowOffsetYRow2 : d.RainShadowOffsetYRow3;
        }

        /// <summary>Seed a node's per-node rain outline from its selected rain row's settings. /
        /// 用节点所选雨滴排的设置为其节点级雨滴描边做种子。</summary>
        private static void SeedRainOutlineFromRow(FmNode n)
        {
            ProfileData d = Settings.Data;
            int row = Mathf.Clamp(n.RainRow, 0, 2) + 1; // 1..3
            n.RainOutlineEnabled = row == 1 ? d.EnableRainOutlineRow1 : row == 2 ? d.EnableRainOutlineRow2 : d.EnableRainOutlineRow3;
            Color c = row == 1 ? d.RainOutlineColorRow1 : row == 2 ? d.RainOutlineColorRow2 : d.RainOutlineColorRow3;
            n.RainOutlineColor = new[] { c.r, c.g, c.b, c.a };
            n.RainOutlineWidth = row == 1 ? d.RainOutlineWidthRow1 : row == 2 ? d.RainOutlineWidthRow2 : d.RainOutlineWidthRow3;
        }

        /// <summary>Seed a node's per-node rain glow from the global glow settings. /
        /// 用全局雨滴光效设置为节点级光效做种子。</summary>
        private void SeedRainGlowFromGlobals(FmNode n)
        {
            ProfileData d = Settings.Data;
            n.RainGlowEnabled = d.EnableRainGlow;
            n.RainGlowFollowBody = d.RainGlowFollowBody;
            Color c = d.RainGlowFollowBody ? rainSystem.GetRainColor(CustomRainRowByte(n)) : d.RainGlowColor;
            n.RainGlowColor = new[] { c.r, c.g, c.b, c.a };
            n.RainGlowRange = d.RainGlowRange;
            n.RainGlowOpacity = d.RainGlowOpacity;
        }

        /// <summary>Seed a node's per-node GHOST rain shadow from its selected ghost rain row. /
        /// 用节点所选排的鬼雨阴影设置为其节点级鬼雨阴影做种子。</summary>
        private static void SeedGhostRainShadowFromRow(FmNode n)
        {
            ProfileData d = Settings.Data;
            int row = Mathf.Clamp(n.RainRow, 0, 2) + 1; // 1..3
            n.GhostRainShadowEnabled = row == 1 ? d.EnableGhostRainShadowRow1 : row == 2 ? d.EnableGhostRainShadowRow2 : d.EnableGhostRainShadowRow3;
            Color c = row == 1 ? d.GhostRainShadowColorRow1 : row == 2 ? d.GhostRainShadowColorRow2 : d.GhostRainShadowColorRow3;
            n.GhostRainShadowColor = new[] { c.r, c.g, c.b, c.a };
            n.GhostRainShadowOffsetX = row == 1 ? d.GhostRainShadowOffsetXRow1 : row == 2 ? d.GhostRainShadowOffsetXRow2 : d.GhostRainShadowOffsetXRow3;
            n.GhostRainShadowOffsetY = row == 1 ? d.GhostRainShadowOffsetYRow1 : row == 2 ? d.GhostRainShadowOffsetYRow2 : d.GhostRainShadowOffsetYRow3;
        }

        /// <summary>Seed a node's per-node GHOST rain outline from its selected ghost rain row. /
        /// 用节点所选排的鬼雨描边设置为其节点级鬼雨描边做种子。</summary>
        private static void SeedGhostRainOutlineFromRow(FmNode n)
        {
            ProfileData d = Settings.Data;
            int row = Mathf.Clamp(n.RainRow, 0, 2) + 1; // 1..3
            n.GhostRainOutlineEnabled = row == 1 ? d.EnableGhostRainOutlineRow1 : row == 2 ? d.EnableGhostRainOutlineRow2 : d.EnableGhostRainOutlineRow3;
            Color c = row == 1 ? d.GhostRainOutlineColorRow1 : row == 2 ? d.GhostRainOutlineColorRow2 : d.GhostRainOutlineColorRow3;
            n.GhostRainOutlineColor = new[] { c.r, c.g, c.b, c.a };
            n.GhostRainOutlineWidth = row == 1 ? d.GhostRainOutlineWidthRow1 : row == 2 ? d.GhostRainOutlineWidthRow2 : d.GhostRainOutlineWidthRow3;
        }

        /// <summary>Seed a node's ghost rain shape/offset params from the current effective
        /// values (node normal-rain overrides when set, else the ghost row; offsets from the
        /// node's normal rain offsets). / 用当前生效值为鬼雨形状/偏移参数做种子（节点普通雨覆
        /// 盖优先，否则鬼雨排；偏移取节点普通雨偏移）。</summary>
        private static void SeedGhostRainParams(FmNode n)
        {
            ProfileData d = Settings.Data;
            int row = Mathf.Clamp(n.RainRow, 0, 2) + 1; // 1..3
            n.GhostRainWidth = n.RainWidth > 0f ? n.RainWidth
                : row == 1 ? d.GhostRainWidthRow1 : row == 2 ? d.GhostRainWidthRow2 : d.GhostRainWidthRow3;
            n.GhostRainHeight = n.RainHeight > 0f ? n.RainHeight
                : row == 1 ? d.GhostRainHeightRow1 : row == 2 ? d.GhostRainHeightRow2 : d.GhostRainHeightRow3;
            n.GhostRainSpeed = n.RainSpeed > 0f ? n.RainSpeed
                : row == 1 ? d.GhostRainSpeedRow1 : row == 2 ? d.GhostRainSpeedRow2 : d.GhostRainSpeedRow3;
            n.GhostRainOffsetX = n.RainOffsetX;
            n.GhostRainOffsetY = n.RainOffsetY;
        }

        /// <summary>Seed a node's trail-top fade + release fade from the current global toggles. /
        /// 用当前全局设置为节点的顶部渐隐与松开淡出做种子。</summary>
        private static void SeedRainFadeFromGlobals(FmNode n)
        {
            ProfileData d = Settings.Data;
            n.TrailFadeEnabled = d.EnableRainGradient;
            n.TrailFadePx = d.RainFadePx;
            n.ReleaseFadeEnabled = d.EnableRainFade;
            n.ReleaseFadeDuration = d.RainFadeDuration;
        }

        /// <summary>Return true if the target group already carries a stat node of the given type.
        /// When groupId is null/empty, fall back to the legacy "single KPS / single Total" rule
        /// so ungrouped mode is unchanged. / 若目标 group 已携带同类型面板返 true；groupId 为
        /// 空时退回旧版"全图 1 个 KPS / 1 个 Total"规则。</summary>
        private static bool GroupHasStat(string groupId, int statType)
        {
            if (string.IsNullOrEmpty(groupId))
                return Settings.Data.CustomNodes.Any(n => n != null && n.NodeType == statType);
            return Settings.Data.CustomNodes.Any(n => n != null
                && n.NodeType == statType && n.GroupId == groupId);
        }

        /// <summary>Does this group id still name a real layer group? A node must never be filed
        /// under an id that is not in the list: such a node is invisible in the group manager,
        /// ignores that group's visibility toggle, and cannot be reached by "select group".
        /// The empty id is the ungrouped default and always "exists". /
        /// 该组 id 是否仍指向一个真实的图层组？节点绝不能被归到不在表中的 id 名下：这样的节点在
        /// 组管理器里不可见、无视该组的可见性开关，也无法通过"选择该组"到达。空 id 是未分组
        /// 默认值，恒"存在"。</summary>
        private static bool EditorGroupExists(string groupId)
            => EditorGroupExists(Settings.Data.LayerGroups, groupId);

        /// <summary>Pure form, so the rule can be exercised without a live overlay. /
        /// 纯函数形式，故该规则无需活动覆盖层即可被验证。</summary>
        internal static bool EditorGroupExists(List<FmLayerGroup> groups, string groupId)
        {
            // The empty id is the ungrouped default and always "exists".
            // 空 id 是未分组默认值，恒"存在"。
            if (string.IsNullOrEmpty(groupId)) return true;
            if (groups == null) return false;
            for (int i = 0; i < groups.Count; i++)
                if (groups[i] != null && string.Equals(groups[i].Id, groupId, StringComparison.Ordinal))
                    return true;
            return false;
        }

        /// <summary>Create an image node and focus the video-path field. The toolbar's "video"
        /// button used to call this with the exact same arguments as the "image" button, producing
        /// a node with neither ImagePath nor VideoPath — a grey placeholder that still consumed one
        /// of the group's 8 unbound-image slots. / 创建图片节点后聚焦视频路径输入框。工具栏的
        /// 「视频」按钮此前与「图片」按钮参数完全相同，产出的是既无 ImagePath 也无 VideoPath
        /// 的未绑定节点——一个灰色占位框，还白占该组 8 个未绑定图片名额之一。</summary>
        private void EditorAddNode(int type, bool focusVideoPath = false)
        {
            string targetGroup = fmActiveGroupId;
            // An active group that no longer EXISTS must not be inherited. fmActiveGroupId is only
            // cleared by the group's delete button, so deleting a group through any other route (an
            // undo, a document switch, a profile load) leaves a dead id behind — and the next node
            // would be filed under it: invisible in the group manager, unaffected by that group's
            // visibility toggle, and unreachable by "select group". The empty group is the
            // documented default, so falling back to it is both safe and what the user expects.
            // 不再存在的活动组不得被继承。fmActiveGroupId 只在组删除按钮里清，故经其它途径删组
            // （撤销、文档切换、配置加载）会留下一个死 id——下一个节点就会被归到它名下：在组管理器
            // 里不可见、不受该组可见性开关控制、也无法通过"选择该组"到达。空组是文档化的默认值，
            // 落到它既安全又符合预期。
            if (!EditorGroupExists(targetGroup)) targetGroup = "";
            if ((type == 1 || type == 2) && GroupHasStat(targetGroup, type)) return;
            if (type != 3 && KeyLikeCountInGroup(targetGroup) >= CustomKeyNodeCap) return;
            if (type == 3 && UnboundImageCountInGroup(targetGroup) >= 8) return;
            Vector2 center = EditorViewCenter();
            FmNode node = new FmNode
            {
                NodeType = type,
                Id = Settings.Data.CustomNodeNextId++,
                X = center.x - 30f,
                Y = center.y - 30f,
                Width = 60f,
                Height = 60f,
                Depth = Settings.Data.CustomNodes.Count > 0 ? Settings.Data.CustomNodes.Max(n => n.Depth) + 1 : 0,
            };
            if (type == 1) node.CustomText = Settings.Data.KpsLabel;
            if (type == 2) node.CustomText = Settings.Data.TotalLabel;
            if (!string.IsNullOrEmpty(targetGroup)) node.GroupId = targetGroup;
            Settings.Data.CustomNodes.Add(node);
            editorSelection.Clear();
            editorSelection.Add(node);
            // Keep the new node the ACTIVE one so the panel (which shows the active node) and the
            // focus target are the one just created. / 保持新节点为活动节点，使面板显示与聚焦
            // 目标都是刚创建的这个。
            fmActiveNode = node;
            if (focusVideoPath) fmFocusVideoPathNextPass = true;
            PushEditorCreation(editorSelection);
            EditorMutated();
        }

        private void EditorDeleteSelection()
        {
            if (editorSelection.Count == 0) return;
            // Deleted nodes have no live count source when undo restores them. Keep their counts
            // on this transition; redo refreshes them before removing the nodes again.
            // 已删节点无法从实时文档回填计数；本条目保留它们，重做删除前更新为最新值。
            var removedCounts = new Dictionary<int, int>();
            for (int i = editorSelection.Count - 1; i >= 0; i--)
            {
                FmNode removed = editorSelection[i];
                ClearCaptureForNode(removed);
                if (removed != null) removedCounts[removed.Id] = removed.Count;
                Settings.Data.CustomNodes.Remove(removed);
            }
            CommitEditorDeletion(EditorHistory.CountEdit.ForDeletedNodes(removedCounts));
        }

        private void CommitEditorDeletion(EditorHistory.CountEdit counts)
        {
            editorSelection.Clear();
            // Prune groups that just lost their last member. / 剔除刚刚失去全部成员的组。
            EnsureCustomNodes();
            try
            {
                editorHistory.PushCountEdit(SnapshotEditorDocument(), counts);
            }
            catch (Exception e)
            {
                Loader.Warning($"KeyViewer: editor snapshot failed: {e.Message}");
            }
            EditorMutated();
        }

        private void EditorCopySelection()
        {
            editorClipboard.Clear();
            editorPasteSerial = 0;
            foreach (FmNode node in editorSelection)
            {
                if (node == null) continue;
                FmNode copy = node.Clone();
                // The clipboard holds a TEMPLATE, not a record of what the user did. Clone() copies
                // the live press count, so every paste added the SOURCE node's count to the
                // document again — duplicating a session's totals, and a second paste duplicated
                // them once more. A pasted node is a fresh node: its count starts at zero.
                // 剪贴板持有的是**模板**，不是用户做过什么的记录。Clone() 会复制实时按压计数，于是
                // 每次粘贴都把**源**节点的计数再加进文档一遍——把一次游玩的总数翻倍，第二次粘贴
                // 再翻一倍。粘贴出的节点是全新节点：计数从零开始。
                copy.Count = 0;
                editorClipboard.Add(copy);
            }
        }

        private void EditorPaste()
        {
            if (editorClipboard.Count == 0) return;
            editorPasteSerial++;
            float offset = 20f * editorPasteSerial;
            // Paste honors the node caps — the data list used to grow past them and
            // EnsureCustomNodes silently trimmed the excess on the next load. /
            // 粘贴遵守节点上限——此前数据列表可超限，下次加载时被静默裁剪。
            List<FmNode> pasted = new List<FmNode>();
            foreach (FmNode template in editorClipboard)
            {
                if (template == null) continue;
                // A clipboard entry can name a group that has since been deleted (the clipboard
                // outlives the document's group list — it is only cleared on a Profile switch).
                // Filing the paste under a dead id would reproduce the same invisible,
                // toggle-immune node the add path guards against, so re-home it to the default
                // group. The per-group budgets below then apply to that group, which is correct.
                // 剪贴板条目可能指向此后已删除的组（剪贴板的生命周期长于文档的组表——只在切换配置
                // 时清空）。把粘贴归到死 id 名下会复现与新增路径同样的问题：节点不可见且不受任何
                // 开关控制。故改挂到默认组；下方的按组预算也就作用在该组上，这正是应有的结果。
                string group = EditorGroupExists(template.GroupId) ? template.GroupId : "";
                if (template.NodeType == 1 && GroupHasStat(group, 1)) continue;
                if (template.NodeType == 2 && GroupHasStat(group, 2)) continue;
                bool keyLike = template.NodeType != 3 || !string.IsNullOrWhiteSpace(template.KeyBind);
                // Per-group budgets, recomputed per template (its group may differ). /
                // 按组预算，逐模板重算（各组不同）。
                int keyRoom = CustomKeyNodeCap - KeyLikeCountInGroup(group);
                int imageRoom = 8 - UnboundImageCountInGroup(group);
                if (keyLike && keyRoom <= 0) continue;
                if (!keyLike && imageRoom <= 0) continue;
                FmNode copy = template.Clone();
                copy.Id = Settings.Data.CustomNodeNextId++;
                copy.GroupId = group;
                copy.X += offset;
                copy.Y += offset;
                Settings.Data.CustomNodes.Add(copy);
                pasted.Add(copy);
            }
            if (pasted.Count == 0) return;
            editorSelection.Clear();
            editorSelection.AddRange(pasted);
            PushEditorCreation(pasted);
            EditorMutated();
        }

        private void EditorSelectAll()
        {
            editorSelection.Clear();
            foreach (FmNode node in Settings.Data.CustomNodes)
                if (node != null) editorSelection.Add(node);
        }

        /// <summary>Align the selection (modes 0-5: left / horizontal-center / right / top /
        /// vertical-center / bottom). Edge alignment preserves the existing gaps; center
        /// alignment uses each node's true center so differently-sized nodes are actually
        /// centered on the selection's center line. /
        /// 对齐选区（模式 0-5：左 / 水平居中 / 右 / 顶 / 垂直居中 / 底）。边缘对齐保留
        /// 原有间距；居中对齐按节点真实中心对齐，使不同尺寸的节点也真正位于选区中心线上。
        /// </summary>
        private void EditorAlignSelection(int mode)
        {
            List<FmNode> sel = new List<FmNode>();
            foreach (FmNode n in editorSelection) if (n != null) sel.Add(n);
            if (sel.Count < 2) return;
            // Both axes route through the same two pure helpers, which Harness can call directly:
            // the edge-anchor bug fixed here lived in the twin branches, so keeping ONE rule (plus
            // a test that pins it) is what stops the two copies drifting apart again.
            // 两根轴都走同一对纯函数，Harness 可直接调用：此处修掉的边缘锚定 bug 正藏在孪生
            // 分支里，故保留**一条**规则（外加钉住它的测试）才能防止两份实现再次漂移。
            if (mode <= 2)
            {
                sel.Sort((a, b) => a.X.CompareTo(b.X));
                if (mode == 1) ApplyAlignCenter(sel, false);
                else ApplyAlignEdgeChain(sel, false, mode != 0);
            }
            else
            {
                sel.Sort((a, b) => a.Y.CompareTo(b.Y));
                if (mode == 4) ApplyAlignCenter(sel, true);
                else ApplyAlignEdgeChain(sel, true, mode != 3);
            }
            // EditorPropertyChanged records the post-change state, saves, and rebuilds the
            // overlay. Do not push a second snapshot here: doing so creates a no-op undo step.
            // EditorPropertyChanged 已负责后置快照、保存和重建；不要再压第二条快照，否则会多出空撤销。
            EditorPropertyChanged();
        }

        /// <summary>Far edge of the selection along one axis (max of `origin + size`). The caller
        /// sorts first, so sel[0] already holds the minimum and only the far edge is computed. /
        /// 选区沿一根轴的远端边缘（`原点 + 尺寸` 的最大值）。调用方已排好序，故 sel[0] 即最小值，
        /// 此处只算远端。</summary>
        internal static float SelectionFarEdge(List<FmNode> sorted, bool vertical)
        {
            float far = float.MinValue;
            for (int i = 0; i < sorted.Count; i++)
            {
                FmNode n = sorted[i];
                float edge = vertical ? n.Y + n.Height : n.X + n.Width;
                if (edge > far) far = edge;
            }
            return far;
        }

        /// <summary>Centre-alignment: move every node so its TRUE centre lands on the selection's
        /// mid-line. Using each node's real size is what makes differently-sized nodes actually
        /// share a centre; the old code measured the midpoint from the near edge only and then
        /// offset by half a width, so mixed-size selections ended up visibly off-centre. /
        /// 居中：把每个节点移到其**真实**中心落在选区中线上。按真实尺寸计算才能使不同大小的节点
        /// 真正共线；旧代码只从近端边缘取中点再按半宽偏移，混合尺寸的选区会明显偏掉。</summary>
        internal static void ApplyAlignCenter(List<FmNode> sorted, bool vertical)
        {
            float near = vertical ? sorted[0].Y : sorted[0].X;
            float center = (near + SelectionFarEdge(sorted, vertical)) * 0.5f;
            foreach (FmNode n in sorted)
            {
                if (vertical) n.Y = center - n.Height * 0.5f;
                else n.X = center - n.Width * 0.5f;
            }
        }

        /// <summary>Edge alignment that preserves the ORIGINAL gaps, in either direction.
        ///
        /// `toFar == false` pins the selection's NEAR edge (left/top) and walks forward;
        /// `toFar == true` pins the FAR edge (right/bottom) and walks backward.
        ///
        /// The gap is measured from the ORIGINAL positions BEFORE anything moves. That ordering is
        /// the whole bug this replaced: the old right/bottom branch first assigned the near node
        /// to the far anchor and then measured the gap between the already-jumped node and its
        /// neighbour — a NEGATIVE gap. The chain mirrored left-to-right, only the last node's far
        /// edge stayed pinned, and with two equal-width nodes it was a no-op. Both directions now
        /// keep X/Y ascending and the same uniform spacing. /
        /// 保留**原始**间距的边缘对齐，两个方向共用。`toFar == false` 钉近端边缘（左/上）向前走；
        /// `toFar == true` 钉远端边缘（右/下）向后走。间距在移动**之前**按原始位置量取——这个顺序
        /// 正是被替换掉的 bug 本身：旧的右/底分支先把近端节点赋到远端锚点、再量它与邻居的间距，
        /// 得到**负**间距。链条左右镜像、只有最后一个节点的远端边缘仍被钉住，两个等宽节点时等于
        /// 没按。现在两个方向都保持 X/Y 递增与同一份均匀间距。</summary>
        internal static void ApplyAlignEdgeChain(List<FmNode> sorted, bool vertical, bool toFar)
        {
            if (sorted.Count < 2) return;
            float gap = vertical
                ? sorted[1].Y - (sorted[0].Y + sorted[0].Height)
                : sorted[1].X - (sorted[0].X + sorted[0].Width);
            if (!toFar)
            {
                // The near node is already at the near edge (the caller sorted ascending), so only
                // the rest of the chain moves. / 近端节点本就在近端边缘（调用方已升序排列），故只
                // 需铺开链条其余部分。
                for (int i = 1; i < sorted.Count; i++)
                {
                    if (vertical) sorted[i].Y = sorted[i - 1].Y + sorted[i - 1].Height + gap;
                    else sorted[i].X = sorted[i - 1].X + sorted[i - 1].Width + gap;
                }
            }
            else
            {
                // Pin the FAR edge of the outermost node and walk back, so the chain stays ordered.
                // 钉住最外节点的远端边缘并向回推，使链条保持有序。
                float far = SelectionFarEdge(sorted, vertical);
                FmNode last = sorted[sorted.Count - 1];
                if (vertical) last.Y = far - last.Height; else last.X = far - last.Width;
                for (int i = sorted.Count - 1; i > 0; i--)
                {
                    FmNode prev = sorted[i - 1], cur = sorted[i];
                    if (vertical) prev.Y = cur.Y - gap - prev.Height;
                    else prev.X = cur.X - gap - prev.Width;
                }
            }
        }

        /// <summary>Distribute the selection evenly along one axis: the OUTERMOST nodes stay
        /// put, the ones between spread to equal center spacing. Undoable. /
        /// 沿一根轴等距分布：最外侧两节点不动，中间的按中心等间距铺开。可撤销。</summary>
        private void EditorDistributeSelection(bool horizontal)
        {
            List<FmNode> sel = new List<FmNode>();
            foreach (FmNode n in editorSelection) if (n != null) sel.Add(n);
            if (sel.Count < 3) return;
            if (horizontal)
            {
                sel.Sort((a, b) => a.X.CompareTo(b.X));
                float first = sel[0].X + sel[0].Width * 0.5f;
                float last = sel[sel.Count - 1].X + sel[sel.Count - 1].Width * 0.5f;
                if (Math.Abs(last - first) < 0.001f) return;
                float step = (last - first) / (sel.Count - 1);
                for (int i = 1; i < sel.Count - 1; i++)
                    sel[i].X = first + step * i - sel[i].Width * 0.5f;
            }
            else
            {
                sel.Sort((a, b) => a.Y.CompareTo(b.Y));
                float first = sel[0].Y + sel[0].Height * 0.5f;
                float last = sel[sel.Count - 1].Y + sel[sel.Count - 1].Height * 0.5f;
                if (Math.Abs(last - first) < 0.001f) return;
                float step = (last - first) / (sel.Count - 1);
                for (int i = 1; i < sel.Count - 1; i++)
                    sel[i].Y = first + step * i - sel[i].Height * 0.5f;
            }
            // EditorPropertyChanged already records the post-change state and rebuilds the
            // overlay; a second Push here would add a duplicate/no-op undo entry.
            // EditorPropertyChanged 已负责后置快照和重建；再次 Push 会制造重复/空撤销。
            EditorPropertyChanged();
        }

        /// <summary>Stamp `count` copies of the selection along one axis, each offset by the
        /// selection's bounds size + gap. Honors the same per-group budgets as paste (stat
        /// exclusivity, key-like cap, unbound-image cap) and stops early when they run out.
        /// Structural, undoable, selects originals + copies. / 沿一根轴阵列复制选区 count 份，
        /// 每份偏移选区包围盒尺寸 + 间距。遵守与粘贴相同的按组预算（面板独占、按键上限、
        /// 未绑定图片上限），预算耗尽即停。结构性变更、可撤销、选中原件+副本。</summary>
        private void EditorArraySelection(bool horizontal, int count, float gap)
        {
            if (count < 1 || editorSelection.Count == 0) return;
            float minX = float.MaxValue, maxX = float.MinValue, minY = float.MaxValue, maxY = float.MinValue;
            foreach (FmNode n in editorSelection)
            {
                if (n == null) continue;
                minX = Math.Min(minX, n.X); maxX = Math.Max(maxX, n.X + n.Width);
                minY = Math.Min(minY, n.Y); maxY = Math.Max(maxY, n.Y + n.Height);
            }
            if (minX > maxX) return; // selection was all nulls / 选区全为空
            float dx = horizontal ? (maxX - minX) + gap : 0f;
            float dy = horizontal ? 0f : (maxY - minY) + gap;
            // Snapshot the templates: copies are APPENDED to editorSelection below, and
            // enumerating it directly while adding would throw. / 先快照模板：副本会追加进
            // editorSelection，边枚举边添加会抛异常。
            List<FmNode> templates = new List<FmNode>(editorSelection);
            int stamped = 0;
            for (int i = 1; i <= count; i++)
            {
                bool any = false;
                foreach (FmNode template in templates)
                {
                    if (template == null) continue;
                    if (template.NodeType == 1 && GroupHasStat(template.GroupId, 1)) continue;
                    if (template.NodeType == 2 && GroupHasStat(template.GroupId, 2)) continue;
                    bool keyLike = template.NodeType != 3 || !string.IsNullOrWhiteSpace(template.KeyBind);
                    if (keyLike && KeyLikeCountInGroup(template.GroupId) >= CustomKeyNodeCap) continue;
                    if (!keyLike && UnboundImageCountInGroup(template.GroupId) >= 8) continue;
                    FmNode copy = template.Clone();
                    copy.Count = 0;
                    copy.Id = Settings.Data.CustomNodeNextId++;
                    copy.X += dx * i;
                    copy.Y += dy * i;
                    Settings.Data.CustomNodes.Add(copy);
                    editorSelection.Add(copy);
                    any = true;
                }
                if (!any) break; // group budgets exhausted / 组预算耗尽
                stamped++;
            }
            if (stamped == 0) return;
            PushEditorCreation(editorSelection.Skip(templates.Count));
            EditorMutated();
        }

        private void PushEditorCreation(IEnumerable<FmNode> created)
        {
            try { editorHistory.PushCountEdit(SnapshotEditorDocument(), EditorHistory.CountEdit.ForCreatedNodes(created)); }
            catch (Exception e) { Loader.Warning($"KeyViewer: editor snapshot failed: {e.Message}"); }
        }

        private void EditorMutated()
        {
            // Keep the custom global Total derived from the document after any structural edit.
            // 任何结构编辑后都让 Custom 全局 Total 重新跟随节点文档。
            if (IsCustomLayout) RecalculateCustomTotalCount();
            // Structural changes save IMMEDIATELY (they are discrete, low-rate events and the
            // user's layout must survive a crash). / 结构性变更立即落盘（离散低频事件，布局必须
            // 在崩溃后存活）。
            SaveSettings();
            Loader.Log($"KeyViewer: saved {Settings.Data.CustomNodes.Count} custom nodes");
            if (KeyViewerObject != null && IsCustomLayout) ResetKeyViewer();
        }

        /// <summary>Toggle that only affects EDITOR behaviour (no runtime visual, no geometry, no
        /// node identity). EditorMutated would push history and request a full overlay rebuild —
        /// destroying and recreating every key GameObject — for a flag the running game cannot
        /// even see. / 只影响**编辑器**行为的开关（不改变运行时视觉、几何或节点身份）。
        /// EditorMutated 会压历史并请求整层重建——销毁重建所有按键 GameObject——而运行中的游戏
        /// 根本看不到这个标志。</summary>
        private void EditorOnlyChanged()
        {
            PushEditorHistoryNudge();
            SaveSettings();
        }

        // These fields are read when drops are created; no key objects need rebuilding.
        private void EditorRainPropertyChanged()
        {
            editorInPlaceRefresh = true;
            if (rainSystem != null && Keys != null) rainSystem.ClearActiveDrops(Keys);
            PushEditorHistoryNudge();
            SaveSettingsFromGui();
        }

        // Entrance fade is read live; keep current drops and avoid a key-layer rebuild.
        private void EditorRainEntryPropertyChanged()
        {
            editorInPlaceRefresh = true;
            rainSystem?.InvalidateGeometryBudget();
            PushEditorHistoryNudge();
            SaveSettingsFromGui();
        }

        private void RequestEditorRebuild()
        {
            if (KeyViewerObject != null && IsCustomLayout) ResetKeyViewer();
        }

        // ======================== history / 撤销 ========================

        // One timeline entry: the whole editable FreeMake document, not just the node list —
        // layer groups, the id counters and the global TotalCount live outside CustomNodes, and
        // omitting them made group/count edits unrestorable. The field names match the old
        // node-list JSON, so snapshots taken by earlier builds still parse. /
        // 单条时间线条目：整份可编辑 FreeMake 文档，而不仅是节点表——图层组、id 计数器与全局
        // TotalCount 都在 CustomNodes 之外，漏掉它们会让组/计数编辑无法恢复。字段名与旧的
        // 节点表 JSON 一致，早前构建拍的快照仍可解析。
        private sealed class FmDocumentSnapshot
        {
            public List<FmNode> Nodes;
            public List<FmLayerGroup> Groups;
            public int NodeNextId;
            public int GroupNextId;
            public int TotalCount;
            /// <summary>True when this entry deliberately carries NO live counters: the runtime
            /// per-node Count / global TotalCount are stripped on capture and re-applied from the
            /// live document on restore. Without it, undoing any layout or property edit after
            /// playing for a while silently rolled the accumulated keypress counts back — and
            /// EditorMutated saved that zeroed state to disk. Snapshots from earlier builds
            /// deserialize with this false and keep their original behaviour. / 该条目刻意不带
            /// 运行时计数：快照里剥离节点 Count 与全局 TotalCount，恢复时按 id 从实时文档回填。
            /// 否则游玩一段时间后撤销任何布局/属性编辑，都会把已累积的按键计数一起回滚，并被
            /// EditorMutated 落盘。旧快照反序列化为 false，行为不变。</summary>
            public bool PreserveCounts;
        }

        private bool editorBaselineSeeded;

        internal void SeedEditorHistoryBaseline()
        {
            if (editorBaselineSeeded) return;
            // Mark the baseline only after the snapshot call. If serialization fails, a later
            // open/retry can seed it instead of leaving CanUndo permanently disabled.
            // 只有快照成功后才标记基线；序列化失败时后续仍可重试，而不是永久禁用撤销。
            editorBaselineSeeded = PushEditorHistory(false);
        }

        internal void ResetEditorHistoryCounts() => editorHistory.ResetCountEdits();

        /// <summary>A profile switch swaps the whole document out from under the editor: drop the
        /// old timeline (restoring it would write the previous profile's nodes into the new one)
        /// and re-seed so the first edit in the new profile stays undoable. / 切换配置时整份文档
        /// 被换走：丢弃旧时间线（恢复它会把上一配置的节点写进新配置）并重新播种，使新配置里的
        /// 首次编辑仍可撤销。</summary>
        internal void ResetEditorHistoryForProfileSwitch()
        {
            editorHistory.Clear();
            editorBaselineSeeded = false;
            // The old selection/active-node/group references point into the previous document. /
            // 旧的选中项/活动节点/组引用指向上一份文档。
            editorSelection.Clear();
            editorClipboard.Clear();
            editorPasteSerial = 0;
            fmActiveNode = null;
            fmActiveGroupId = "";
            ClearEditorInteractionState();
            fmEasingPicker = null;
            fmPropsScroll = Vector2.zero;
            fmLayerScroll = Vector2.zero;
            fmPresetStripOpen = false;
            fmArrangeStripOpen = false;
            editorNeedsCentre = true;
            // Identity changed, so ghost edge state must not survive into the new document.
            ResetCustomGhostStates();
            SeedEditorHistoryBaseline();
        }

        private void ClearCaptureForNode(FmNode node)
        {
            if (node == null) return;
            if (fmCaptureNode == node) fmCaptureNode = null;
            if (fmCaptureGhostNode == node) fmCaptureGhostNode = null;
        }

        /// <summary>Disarm the editor's node-capture, if any. Called from the SETTINGS window when
        /// it arms a fixed-layout rebind, so one physical press cannot be consumed by both windows:
        /// ProcessKeySelection polls Input.GetKeyDown in Update, which runs before the editor's
        /// OnGUI KeyDown handling. / 解除编辑器的节点捕获（若有）。由**设置窗口**在武装固定布局
        /// 改键时调用，使同一次物理按键不会被两个窗口同时消费：ProcessKeySelection 在 Update 里
        /// 轮询 Input.GetKeyDown，早于编辑器的 OnGUI KeyDown 处理。
        /// </summary>
        internal void CancelEditorNodeCapture()
        {
            if (fmCaptureNode != null) fmCaptureNode = null;
            if (fmCaptureGhostNode != null) fmCaptureGhostNode = null;
        }

        /// <summary>Cancel editor input/gesture state that belongs to the current document.
        /// This is intentionally separate from the undo timeline: closing the window should
        /// abort a capture/drag, while Profile/document replacement additionally clears the
        /// timeline, selection, and clipboard. / 取消属于当前文档的编辑器输入与手势状态。
        /// 关闭窗口只需中止捕获/拖拽；切换配置或替换文档时还会清理时间线、选区和剪贴板。 </summary>
        private void ClearEditorInteractionState()
        {
            // NOT fmHasKeyFocus. That flag is the keyboard-shortcut gate, and it is only restored
            // by a MouseDown inside the canvas. Clearing it here made Ctrl+Z a one-shot: the very
            // first undo (which correctly calls this) armed the shortcut gate off, so every
            // SUBSEQUENT undo/redo, Delete, Escape, copy, paste and arrow nudge silently did
            // nothing until the user clicked the canvas again — and holding Ctrl+Z stepped back
            // exactly one entry. Window focus is not a gesture: the editor window being open is
            // already the precondition, and OnGUI returns early when it is not.
            // 这里**不能**清 fmHasKeyFocus。那是键盘快捷键的门槛，且只有画布内的 MouseDown 会
            // 恢复它。在此清掉会让 Ctrl+Z 变成一次性：第一次撤销（正确地调了本方法）就把门槛
            // 关掉，于是此后**所有**撤销/重做、删除、Esc、复制、粘贴与方向键微调都静默失效，
            // 直到用户再点一次画布——按住 Ctrl+Z 只退一步。窗口焦点不是手势：编辑器窗口已打开
            // 本身已是前提，未打开时 OnGUI 本就早退。
            ReleaseEditorCanvasPointer();
            ReleaseEditorWindowResize();
            fmPendingWindowSize = null;
            fmGesture = FmGesture.None;
            fmDragArmed = false;
            fmDragMoved = false;
            fmAxisLocked = false;
            fmLockToX = false;
            fmPressScreen = Vector2.zero;
            fmPressCanvas = Vector2.zero;
            fmMarqueeStart = Vector2.zero;
            fmMarqueeCur = Vector2.zero;
            fmDragStart.Clear();
            fmHitBuffer.Clear();
            fmAlignLines.Clear();
            fmResizeDirection = default;
            fmResizeOrig.Clear();
            fmResizeMoved = false;
            fmResizeHistoryPushed = false;
            ResetEditorDoubleClick();
            // A pending focus request belongs to the node that was about to be typed into; after a
            // document swap that field no longer exists. / 待处理的聚焦请求属于原本要输入的节点；
            // 文档被替换后该字段已不存在。
            fmFocusVideoPathNextPass = false;
            fmSiblingW.Clear();
            fmSiblingH.Clear();
            fmCaptureNode = null;
            fmCaptureGhostNode = null;
        }

        private string SnapshotEditorDocument()
        {
            List<FmNode> nodes = Settings.Data.CustomNodes;
            if (nodes != null && nodes.Count > 0)
            {
                // Strip the runtime counters from the captured document. Cloning (rather than
                // zeroing the live nodes and restoring them afterwards) keeps a serialization
                // throw from leaving the user's counts at zero.
                var stripped = new List<FmNode>(nodes.Count);
                for (int i = 0; i < nodes.Count; i++)
                {
                    FmNode live = nodes[i];
                    if (live == null) { stripped.Add(null); continue; }
                    FmNode copy = live.Clone();
                    copy.Count = 0;
                    stripped.Add(copy);
                }
                nodes = stripped;
            }
            // Uses EditorSnapshotSerializer, not the JsonConvert default — see its doc comment. Both
            // this and RestoreEditorSnapshot sit inside a try/catch, so a serialization throw would
            // not surface: undo would just silently stop recording, which is the worst possible
            // failure mode for a feature the user reaches for precisely when something went wrong.
            // 此处用 EditorSnapshotSerializer 而非 JsonConvert 默认设置——理由见其文档注释。本方法与
            // RestoreEditorSnapshot 都在 try/catch 里，故序列化抛异常不会浮出：撤销只会**静默**停止
            // 记录，而这对一项「用户正是在出问题时才去用」的功能是最坏的失败形态。
            return JsonConvert.SerializeObject(new FmDocumentSnapshot
            {
                Nodes = nodes,
                Groups = Settings.Data.LayerGroups,
                NodeNextId = Settings.Data.CustomNodeNextId,
                GroupNextId = Settings.Data.LayerGroupNextId,
                TotalCount = 0,
                PreserveCounts = true,
            }, ProfileData.EditorSnapshotSerializer);
        }

        /// <summary>Record the CURRENT document state as one timeline entry. `allowSave` is false
        /// for continuous edits (slider/text bursts) that already save through the debounced GUI
        /// path, true for discrete structural edits. / 把当前文档状态记为一条时间线记录。
        /// 连续编辑（滑杆/文本突发，已走 GUI 去抖保存）传 allowSave=false；离散的结构编辑传
        /// true。</summary>
        private bool PushEditorHistory(bool allowSave = true)
        {
            try
            {
                editorHistory.Push(SnapshotEditorDocument());
            }
            catch (Exception e)
            {
                Loader.Warning($"KeyViewer: editor snapshot failed: {e.Message}");
                return false;
            }
            if (allowSave) SaveSettings();
            return true;
        }

        /// <summary>Pure predicate for the nudge suppression guard, so the Harness can pin it.
        /// / 微调抑制守卫的纯谓词，供 Harness 锁死。</summary>
        internal static bool HistoryPushSuppressedForGesture(bool dragActive, bool resizeActive)
            => dragActive || resizeActive;

        /// <summary>Nudge variant: coalesces a burst of continuous edits into one entry. /
        /// 微调变体：把一连串连续编辑合并成一条记录。</summary>
        private void PushEditorHistoryNudge()
        {
            // Central gesture gate (deferred audit E10, PROVEN). The arrow-nudge block was the one
            // shortcut path that did NOT clear the gesture, so an arrow press mid-drag pushed a
            // nudge entry N on top of the drag's first-move entry D1; the next ApplyEditorDrag
            // recomputed from fmDragStart and wiped the nudge, and EndNodeDrag's ReplaceTop then
            // replaced N instead of D1 — Ctrl+Z restored MID-DRAG geometry, the exact failure
            // round 35's ReplaceTop exists to prevent. Resize is symmetric, and typing into a
            // property field while the canvas drag is held reaches here through
            // EditorPropertyChanged the same way. Suppressing the nudge during a gesture is
            // correct for every caller: the gesture's final ReplaceTop already commits the
            // end-state, which includes whatever the nudge would have captured. The invariant
            // "fmDragStart/fmResizeOrig non-empty ⟺ gesture in progress" is the same one
            // ApplyEditorDrag itself relies on (:2291), so no new assumption is introduced.
            // 中央手势闸（延迟审计 E10，已实锤）。方向键微调块是唯一**不**清手势的快捷键路径：
            // 拖拽中按一次方向键，会在拖拽的首帧条目 D1 之上再压一条微调 N；下一次 ApplyEditorDrag
            // 从 fmDragStart 重算几何并抹掉 N，而 EndNodeDrag 的 ReplaceTop 替换的是 **N** 而非
            // D1——于是 Ctrl+Z 恢复的是**拖拽中途**的几何，正是第 35 轮 ReplaceTop 要防的那个
            // 失效。缩放对称；画布拖拽按住时往属性框打字也经 EditorPropertyChanged 走到这里。
            // 对所有调用点而言手势期间抑制微调都是正确的：手势结束时的 ReplaceTop 已经提交了
            // 终态（自然包含微调本会捕获的内容）。「fmDragStart/fmResizeOrig 非空 ⟺ 手势进行中」
            // 正是 ApplyEditorDrag 自己依赖的不变式（:2291），没有引入任何新假设。
            if (HistoryPushSuppressedForGesture(fmDragStart.Count > 0, fmResizeOrig.Count > 0)) return;
            try
            {
                editorHistory.PushNudge(SnapshotEditorDocument(), Time.unscaledTime);
            }
            catch (Exception e)
            {
                Loader.Warning($"KeyViewer: editor snapshot failed: {e.Message}");
            }
        }

        private void EditorUndo()
        {
            if (!editorHistory.CanUndo) return;
            // Clear here too, not only at the keyboard call site. Undo/redo swap the whole node
            // list for freshly deserialized instances, so a live gesture holding the pre-undo
            // instances in fmDragStart/fmResizeOrig would keep writing coordinates into objects
            // that are no longer in the document — the node appears stuck and the canvas lies.
            // The keyboard path already did this; the TOOLBAR buttons did not, so the same undo
            // behaved differently depending on how it was triggered. Clearing is idempotent, so
            // doing it in both places costs nothing. / 撤销/重做会把整份节点表换成反序列化出的
            // 新实例；仍在进行的手势持有的是撤销前的旧实例，后续每帧都会往已不在文档里的对象写
            // 坐标，表现为节点卡住不动。键盘路径原本已清理，**工具栏按钮没有**，于是同一个撤销
            // 因触发方式不同而行为不同。清理是幂等的，两处都做没有代价。
            ClearEditorInteractionState();
            // Same guard as every other snapshot path (PushEditorHistory / ReplaceTop): a
            // serialization throw here used to escape into OnGUI on EVERY Ctrl+Z/Y — and the
            // interaction state was already cleared, so the gesture state was lost with nothing
            // undone. Undo aborts instead, exactly like a failed push.
            // 与其余所有快照路径同一保护（PushEditorHistory / ReplaceTop）：过去这里的序列化
            // 异常会在**每次** Ctrl+Z/Y 时逃进 OnGUI——且交互态已先被清掉，什么都没撤销还丢了
            // 手势状态。改为放弃本次撤销，与失败的压栈行为一致。
            string current;
            try { current = SnapshotEditorDocument(); }
            catch (Exception e) { Loader.Warning($"KeyViewer: editor snapshot failed: {e.Message}"); return; }
            var counts = editorHistory.CountsToUndo;
            counts?.CaptureRemoving(Settings.Data.CustomNodes, undo: true);
            RestoreEditorSnapshot(editorHistory.Undo(current), counts, undo: true);
        }

        private void EditorRedo()
        {
            if (!editorHistory.CanRedo) return;
            ClearEditorInteractionState();
            // Same guard as EditorUndo — see there. / 与 EditorUndo 同一保护，见彼处注释。
            string current;
            try { current = SnapshotEditorDocument(); }
            catch (Exception e) { Loader.Warning($"KeyViewer: editor snapshot failed: {e.Message}"); return; }
            var counts = editorHistory.CountsToRedo;
            RestoreEditorSnapshot(editorHistory.RedoWithCounts(current, Settings.Data.CustomNodes), counts, undo: false);
        }

        private void RestoreEditorSnapshot(string snapshot, EditorHistory.CountEdit counts, bool undo)
        {
            if (snapshot == null) return;
            try
            {
                FmDocumentSnapshot doc = string.IsNullOrEmpty(snapshot)
                    ? new FmDocumentSnapshot()
                    : JsonConvert.DeserializeObject<FmDocumentSnapshot>(snapshot, ProfileData.EditorSnapshotSerializer);
                // Capture the live counters BEFORE the document is replaced (the restored nodes are
                // fresh instances whose Count defaults to 0).
                var liveCounts = new Dictionary<int, int>();
                List<FmNode> liveNodes = Settings.Data.CustomNodes;
                if (doc != null && doc.PreserveCounts && liveNodes != null)
                    for (int i = 0; i < liveNodes.Count; i++)
                        if (liveNodes[i] != null) liveCounts[liveNodes[i].Id] = liveNodes[i].Count;
                int liveTotal = Settings.Data.TotalCount;

                Settings.Data.CustomNodes = doc?.Nodes ?? new List<FmNode>();
                Settings.Data.LayerGroups = doc?.Groups ?? new List<FmLayerGroup>();
                if (doc != null)
                {
                    // The id counter must only ever go UP. Restoring it verbatim rewinds it, and the
                    // timeline is walked freely in both directions: paste ids 5..9 (counter → 10),
                    // undo twice (counter → 5), add a node (takes id 5), redo (document now has TWO
                    // id-5 nodes). Ids are the identity used by selection remapping, undo's count
                    // re-application and the per-node IMGUI control names, so a collision silently
                    // folded one node away. Taking the max keeps undo/redo of the DOCUMENT exact
                    // while never re-issuing an id.
                    // id 计数器只能**单调上升**。原样恢复会把它倒转，而时间线可自由双向走：粘贴出
                    // id 5..9（计数器 → 10），撤销两次（计数器 → 5），新增节点（拿到 id 5），重做
                    // （文档里于是有**两个** id 5 的节点）。Id 是选区重映射、撤销计数回填与每节点
                    // IMGUI 控件名共用的身份键，冲突会静默吞掉其中一个。取最大值使文档的撤销/重做
                    // 保持精确，同时永不重复发放 id。
                    if (doc.NodeNextId > Settings.Data.CustomNodeNextId) Settings.Data.CustomNodeNextId = doc.NodeNextId;
                    if (doc.GroupNextId > Settings.Data.LayerGroupNextId) Settings.Data.LayerGroupNextId = doc.GroupNextId;
                    if (doc.PreserveCounts)
                    {
                        // Re-apply the live counters onto the restored instances by id. A node that
                        // did not exist before this undo entry simply keeps 0.
                        List<FmNode> restored = Settings.Data.CustomNodes;
                        for (int i = 0; i < restored.Count; i++)
                        {
                            FmNode n = restored[i];
                            if (n != null && liveCounts.TryGetValue(n.Id, out int count)) n.Count = count;
                        }
                        Settings.Data.TotalCount = liveTotal;
                    }
                    else
                    {
                        Settings.Data.TotalCount = doc.TotalCount;
                    }
                }
                EnsureCustomNodes();
                counts?.Apply(Settings.Data.CustomNodes, undo);
                SetEditorSelectionById(doc?.Nodes);
                // The restored document has a DIFFERENT group list, so the active group and the
                // easing picker can both be left pointing at things that no longer exist — the
                // Profile-switch path already cleared these, undo did not. A dangling group id
                // would additionally be inherited by the next added node (now guarded, but the
                // panel would still show a group that is not in the manager).
                // 恢复出的文档有**不同的**组表，故活动组与缓动选择器都可能指向已不存在的东西——
                // 切换配置的路径此前会清这两项，撤销不会。悬空的组 id 还会被下一个新增节点继承
                // （现已加守卫，但面板仍会显示一个不在组管理器里的组）。
                if (!EditorGroupExists(fmActiveGroupId)) fmActiveGroupId = "";
                // The easing picker is a popup keyed by a per-node control NAME. Undo swaps the node
                // list, so the node that owned that name may be gone and the popup would linger
                // over a control that is no longer drawn.
                // 缓动选择器是按每节点控件**名**为键的弹窗。撤销会换掉节点表，故拥有该名字的节点
                // 可能已消失，弹窗会悬在一个不再绘制的控件上。
                fmEasingPicker = null;
                EditorMutated();
                RefreshAllCountDisplay();
            }
            catch (Exception e)
            {
                Loader.Error($"KeyViewer: editor snapshot did not parse: {e.Message}");
            }
        }

        // Store the explicit count edit on its own history step, not in either neighbouring
        // layout snapshot. Later layout undo/redo therefore preserves intervening gameplay counts.
        // 手动改数与清零只在对应步骤记录受影响的键；普通布局撤销仍保留游玩计数。
        private void ApplyEditorCountEdit(int value, bool clearKeyKps)
        {
            var previous = new Dictionary<int, int>();
            foreach (FmNode node in editorSelection)
            {
                if (node == null || (node.NodeType != 0 && !(node.NodeType == 3 && !string.IsNullOrWhiteSpace(node.KeyBind)))) continue;
                if (node.Count != value) previous[node.Id] = node.Count;
            }
            if (previous.Count > 0)
            {
                try
                {
                    editorHistory.PushCountEdit(SnapshotEditorDocument(), new EditorHistory.CountEdit(previous, value));
                }
                catch (Exception e)
                {
                    Loader.Warning($"KeyViewer: editor count edit could not record its snapshot: {e.Message}");
                    return;
                }
            }
            foreach (FmNode node in editorSelection)
            {
                if (node == null || (node.NodeType != 0 && !(node.NodeType == 3 && !string.IsNullOrWhiteSpace(node.KeyBind)))) continue;
                node.Count = value;
                if (clearKeyKps && node.RuntimeKey != null)
                {
                    node.RuntimeKey.KpsLog.Clear();
                    node.RuntimeKey.LastShownKps = int.MinValue;
                }
            }
            RecalculateCustomTotalCount();
            RefreshAllCountDisplay();
            if (previous.Count > 0) SaveSettingsFromGui();
        }

        /// <summary>Re-select the restored nodes by id — the deserialized document holds fresh
        /// FmNode instances, so the pre-undo references would point at nodes no longer in the
        /// list. Unknown/gone ids and dangling group/active-node references drop out. /
        /// 按 id 重新选中恢复后的节点——反序列化出的文档是全新 FmNode 实例，撤销前的引用指向
        /// 已不在表里的节点。找不到的 id 与悬空的组/活动节点引用一并清除。</summary>
        private void SetEditorSelectionById(List<FmNode> nodes)
        {
            var byId = new Dictionary<int, FmNode>();
            if (nodes != null)
                foreach (FmNode n in nodes)
                    if (n != null) byId[n.Id] = n;
            var kept = new List<FmNode>();
            foreach (FmNode n in editorSelection)
                if (n != null && byId.TryGetValue(n.Id, out FmNode same)) kept.Add(same);
            editorSelection.Clear();
            editorSelection.AddRange(kept);
            if (fmActiveNode == null || !editorSelection.Contains(fmActiveNode))
                fmActiveNode = editorSelection.Count > 0 ? editorSelection[0] : null;
            // Undo/redo drops any binding capture — the node it pointed at may be gone. /
            // 撤销/重做清掉绑定捕获——它指向的节点可能已不存在。
            fmCaptureNode = null;
            fmCaptureGhostNode = null;
        }

        // ======================== canvas / 画布 ========================

        private Vector2 EditorOrigin(Rect rect)
        {
            return rect.center + fmScroll;
        }

        private Vector2 EditorCanvasOf(Rect rect, Vector2 screen)
        {
            return (screen - EditorOrigin(rect)) / Mathf.Max(0.05f, fmZoom);
        }

        private Vector2 EditorScreenOf(Rect rect, Vector2 canvasPos)
        {
            return EditorOrigin(rect) + canvasPos * fmZoom;
        }

        private void EditorZoomAt(Rect rect, Vector2 screen, float step)
        {
            float from = fmZoom;
            float to = Mathf.Clamp(from + step, 0.2f, 3f);
            if (Mathf.Approximately(from, to)) return;
            Vector2 anchor = EditorCanvasOf(rect, screen);
            fmZoom = to;
            // Keep the anchor point under the cursor: scroll = screen - origin adjustments. /
            // 让锚点保持在光标下：scroll = screen - origin 调整。
            fmScroll = screen - rect.center - anchor * to;
        }

        private Vector2 EditorViewCenter()
        {
            // View center in canvas coordinates; before the first layout pass fall back to the
            // screen-bounds center. / 画布坐标下的视口中心；首次布局前回退到屏幕范围中心。
            if (fmLastCanvasRect.width > 1f)
                return EditorCanvasOf(fmLastCanvasRect, fmLastCanvasRect.center);
            return new Vector2(CanvasWidth * 0.5f, 540f);
        }

        private void CentreEditorView(Rect rect)
        {
            float zoom = Mathf.Clamp(Mathf.Min(
                rect.width / (CanvasWidth + 80f),
                rect.height / (1080f + 80f)), 0.2f, 1.5f);
            fmZoom = zoom;
            fmScroll = -new Vector2(CanvasWidth * 0.5f, 540f) * zoom;
        }

        private void HandleEditorCanvas(Rect rect, Event e)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive);
            // GUILayout can return a placeholder during Layout or after a toolbar consumes the event.
            if (rect.width > 1f && rect.height > 1f)
            {
                fmLastCanvasRect = rect;
                if (editorNeedsCentre)
                {
                    CentreEditorView(rect);
                    editorNeedsCentre = false;
                }
            }
            else if (fmLastCanvasRect.width > 1f)
            {
                rect = fmLastCanvasRect;
            }

            if (e.type == EventType.Repaint)
            {
                DrawEditorCanvas(rect);
                DrawEditorMinimap(rect);
            }

            if (fmCanvasPointer != FmCanvasPointer.None)
            {
                int ownerButton = fmCanvasPointer == FmCanvasPointer.Pan ? 1 : 0;
                // Conditional toolbar controls can change the ID allocated on a later pass.
                // The gesture retains the original ID as long as it owns hotControl.
                if (GUIUtility.hotControl != fmCanvasControl)
                    FinishEditorCanvasPointer();
                else
                {
                    EventType pointerEvent = EditorPointerEvent(e.type, e.rawType, e.button, ownerButton,
                        Input.GetMouseButton(ownerButton));
                    if (pointerEvent == EventType.MouseDrag || pointerEvent == EventType.MouseUp)
                    {
                        bool released = pointerEvent == EventType.MouseUp;
                        if (!released || (fmCanvasPointer != FmCanvasPointer.Minimap
                            && e.mousePosition != fmLastPointerPosition))
                            MoveEditorCanvasPointer(rect, e);
                        if (released)
                        {
                            if (fmCanvasPointer == FmCanvasPointer.Minimap && !fmMinimapMoved)
                                CentreFromEditorMinimap(rect, e.mousePosition);
                            FinishEditorCanvasPointer();
                        }
                        e.Use();
                        return;
                    }
                    if (e.type == EventType.MouseDown || e.type == EventType.MouseDrag || e.type == EventType.MouseUp)
                    {
                        e.Use();
                        return;
                    }
                    // Process an actual MouseUp before considering the physical button state.
                    if (e.type == EventType.Repaint && !Input.GetMouseButton(ownerButton))
                        FinishEditorCanvasPointer();
                }
            }

            if (fmHasKeyFocus && e.type == EventType.KeyDown)
            {
                if (fmCanvasPointer == FmCanvasPointer.Edit && EditorKeyEndsPointerGesture(e))
                    FinishEditorCanvasPointer();
                HandleEditorShortcuts(e);
            }
            if (!rect.Contains(e.mousePosition)) return;

            if (e.type == EventType.ScrollWheel)
            {
                // Hold the canvas transform stable during a drag or resize.
                if (fmCanvasPointer == FmCanvasPointer.None && fmWindowResizeControl == 0)
                    EditorZoomAt(rect, e.mousePosition, -e.delta.y * 0.06f);
                e.Use();
                return;
            }
            if (e.type != EventType.MouseDown || !GUI.enabled || GUIUtility.hotControl != 0) return;

            if (e.button == 1)
            {
                CaptureEditorCanvasPointer(FmCanvasPointer.Pan, control, e.mousePosition);
                ResetEditorDoubleClick();
                e.Use();
            }
            else if (e.button == 0)
            {
                Rect minimap = FmMinimapRect(rect);
                if (minimap.Contains(e.mousePosition))
                {
                    // Only the visible viewport starts a drag. The minimap blocks picking nodes behind it.
                    ResetEditorDoubleClick();
                    if (ClipRect(FmMinimapViewportBox(rect, minimap), minimap).Contains(e.mousePosition))
                        CaptureEditorCanvasPointer(FmCanvasPointer.Minimap, control, e.mousePosition);
                    e.Use();
                    return;
                }

                CaptureEditorCanvasPointer(FmCanvasPointer.Edit, control, e.mousePosition);
                fmPressScreen = e.mousePosition;
                fmPressCanvas = EditorCanvasOf(rect, e.mousePosition);
                int handle = EditorHandleHit(rect, e.mousePosition);
                if (handle >= 0)
                {
                    ResetEditorDoubleClick();
                    fmResizeDirection = EditorActiveHandleDirs()[handle];
                    fmGesture = FmGesture.Resize;
                    BeginEditorResize();
                    e.Use();
                    return;
                }
                fmGesture = FmGesture.Pending;
                fmHitBuffer.Clear();
                fmHitBuffer.AddRange(HitTestEditorNodes(fmPressCanvas, e.shift));
                bool doubleClick = ConsumeEditorDoubleClick(e.mousePosition);
                FmNode target = PickEditorNode(fmHitBuffer, doubleClick, e.control);
                EditorApplyCanvasSelection(target, doubleClick, e.control);
                fmDragArmed = target != null && !e.control && !doubleClick && editorSelection.Contains(target);
                if (fmDragArmed) BeginNodeDrag();
                e.Use();
            }
        }

        internal static EventType EditorPointerEvent(EventType type, EventType rawType, int button, int ownerButton,
            bool ownerButtonHeld)
        {
            if (type != EventType.Ignore)
            {
                if (button != ownerButton) return EventType.Ignore;
                return type == EventType.MouseDrag || type == EventType.MouseUp ? type : EventType.Ignore;
            }

            // Unity can mark captured events outside GUI.Window as Ignore and set button to -1.
            // A released owner is the terminal event. If another mouse button was released, the
            // owner remains physically held and the capture must continue.
            if (rawType == EventType.MouseUp && !ownerButtonHeld) return EventType.MouseUp;
            if (rawType == EventType.MouseDrag && ownerButtonHeld) return EventType.MouseDrag;
            return EventType.Ignore;
        }

        private void CaptureEditorCanvasPointer(FmCanvasPointer pointer, int control, Vector2 position)
        {
            if (EditorHasFocusedTextField()) GUI.FocusControl(null);
            fmHasKeyFocus = true;
            fmCanvasPointer = pointer;
            fmCanvasControl = control;
            fmLastPointerPosition = position;
            GUIUtility.hotControl = control;
        }

        private void MoveEditorCanvasPointer(Rect rect, Event e)
        {
            Vector2 delta = e.mousePosition - fmLastPointerPosition;
            fmLastPointerPosition = e.mousePosition;
            switch (fmCanvasPointer)
            {
                case FmCanvasPointer.Edit: UpdateEditorGesture(rect, e); break;
                case FmCanvasPointer.Minimap: MoveEditorMinimap(rect, delta); break;
                case FmCanvasPointer.Pan: fmScroll += delta; break;
            }
        }

        private void ReleaseEditorCanvasPointer()
        {
            if (fmCanvasControl != 0 && GUIUtility.hotControl == fmCanvasControl)
                GUIUtility.hotControl = 0;
            fmCanvasControl = 0;
            fmCanvasPointer = FmCanvasPointer.None;
            fmMinimapMoved = false;
        }

        private void FinishEditorCanvasPointer()
        {
            bool editing = fmCanvasPointer == FmCanvasPointer.Edit;
            ReleaseEditorCanvasPointer();
            if (editing) EndEditorGesture();
        }

        private void FinishEditorPointerBeforeWindowControls(Event e)
        {
            if (e == null || fmCanvasPointer == FmCanvasPointer.None) return;
            int ownerButton = fmCanvasPointer == FmCanvasPointer.Pan ? 1 : 0;
            bool release = EditorPointerEvent(e.type, e.rawType, e.button, ownerButton,
                Input.GetMouseButton(ownerButton)) == EventType.MouseUp;
            bool newPress = e.type == EventType.MouseDown;
            if (!release && !newPress) return;

            Vector2 localPosition = e.mousePosition - editorRect.position;
            bool insideCanvas = fmLastCanvasRect.Contains(localPosition);
            if (release && insideCanvas) return;

            if (release && localPosition != fmLastPointerPosition)
            {
                Event finalMove = new Event(e)
                {
                    type = EventType.MouseDrag,
                    button = ownerButton,
                    mousePosition = localPosition
                };
                MoveEditorCanvasPointer(fmLastCanvasRect, finalMove);
            }
            if (release && fmCanvasPointer == FmCanvasPointer.Minimap && !fmMinimapMoved)
                CentreFromEditorMinimap(fmLastCanvasRect, localPosition);
            FinishEditorCanvasPointer();
        }

        private void OnApplicationFocus(bool focused)
        {
            if (focused) return;
            fmHasKeyFocus = false;
            ResetEditorDoubleClick();
            FinishEditorCanvasPointer();
            ReleaseEditorWindowResize();
        }

        private void OnApplicationPause(bool paused)
        {
            if (paused) OnApplicationFocus(false);
        }

        private void UpdateEditorGesture(Rect rect, Event e)
        {
            if (fmGesture == FmGesture.Resize)
            {
                UpdateEditorResize(rect, e);
                return;
            }
            if (fmGesture == FmGesture.Pending)
            {
                if ((e.mousePosition - fmPressScreen).sqrMagnitude < 25f) return;
                ResetEditorDoubleClick();
                if (fmDragArmed) fmGesture = FmGesture.DragNodes;
                else if (fmHitBuffer.Count == 0)
                {
                    fmGesture = FmGesture.Marquee;
                    fmMarqueeStart = fmPressCanvas;
                }
                else { fmGesture = FmGesture.None; return; }
            }
            Vector2 canvasPos = EditorCanvasOf(rect, e.mousePosition);
            if (fmGesture == FmGesture.DragNodes)
            {
                Vector2 delta = EditorDragDelta(fmPressScreen, e.mousePosition, fmZoom);
                fmDragMoved = true;
                if (!fmAxisLocked)
                {
                    fmLockToX = Mathf.Abs(delta.x) >= Mathf.Abs(delta.y);
                    fmAxisLocked = true;
                }
                if (e.shift)
                {
                    if (fmLockToX) delta.y = 0f;
                    else delta.x = 0f;
                }
                ApplyEditorDrag(delta.x, delta.y, e.alt);
                if (fmDragMoved && !fmDragHistoryPushed)
                {
                    fmDragHistoryPushed = true;
                    PushEditorHistory(false);
                }
            }
            else if (fmGesture == FmGesture.Marquee)
            {
                fmMarqueeCur = canvasPos;
                fmMarqueeIncludeLocked = e.shift;
            }
        }

        internal static Vector2 EditorDragDelta(Vector2 press, Vector2 current, float zoom)
            => (current - press) / Mathf.Max(0.05f, zoom);

        private static bool EditorKeyEndsPointerGesture(Event e)
            => EditorKeyEndsPointerGesture(e.keyCode);

        internal static bool EditorKeyEndsPointerGesture(KeyCode keyCode)
        {
            if (keyCode == KeyCode.LeftControl || keyCode == KeyCode.RightControl
                || keyCode == KeyCode.LeftShift || keyCode == KeyCode.RightShift
                || keyCode == KeyCode.LeftAlt || keyCode == KeyCode.RightAlt
                || keyCode == KeyCode.LeftCommand || keyCode == KeyCode.RightCommand)
                return false;
            return true;
        }

        private void EndEditorGesture()
        {
            if (fmGesture == FmGesture.Resize)
            {
                EndEditorResize();
            }
            else if (fmGesture == FmGesture.DragNodes)
            {
                EndNodeDrag();
            }
            else if (fmGesture == FmGesture.Marquee)
            {
                Rect band = EditorRectFromCorners(fmMarqueeStart, fmMarqueeCur);
                editorSelection.Clear();
                foreach (FmNode node in Settings.Data.CustomNodes)
                {
                    if (node == null) continue;
                    if (node.Unselectable && !fmMarqueeIncludeLocked) continue;
                    Rect nodeRect = new Rect(node.X, node.Y, node.Width, node.Height);
                    if (nodeRect.Overlaps(band)) editorSelection.Add(node);
                }
            }
            fmGesture = FmGesture.None;
            fmAlignLines.Clear();
            fmDragStart.Clear();
            fmDragHistoryPushed = false;
            fmResizeDirection = default;
        }

        private static Rect EditorRectFromCorners(Vector2 a, Vector2 b)
        {
            return new Rect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y), Mathf.Abs(b.x - a.x), Mathf.Abs(b.y - a.y));
        }

        private void BeginNodeDrag()
        {
            fmDragStart.Clear();
            foreach (FmNode node in editorSelection)
                if (node != null) fmDragStart[node] = new Vector2(node.X, node.Y);
            fmDragMoved = false;
            fmDragHistoryPushed = false;
            fmAxisLocked = false;
        }

        private void EndNodeDrag()
        {
            if (fmDragMoved)
            {
                // The drag pushed its snapshot on the FIRST moved frame. Undo works by writing
                // "current" into the entry it steps over, so a later undo of some OTHER edit would
                // return to that first-frame geometry and silently yank the node back to where the
                // drag happened to be on frame 1. Replace the top entry with the finished state.
                // 拖拽在第一个移动帧就压入了快照。撤销会把"当前状态"写进它跨过的那一条，因此撤销
                // 之后的其它编辑时，会回到第一帧的几何——节点被悄悄拽回拖拽中途。改为用最终态
                // 就地替换栈顶条目。
                ReplaceLastEditorSnapshot();
                SaveSettingsFromGui();
                RequestEditorRebuild();
            }
            fmAlignLines.Clear();
        }

        /// <summary>Overwrite the newest timeline entry with the current document (used at the end
        /// of drag/resize gestures, whose entry was pushed at the first moved frame). No-op when the
        /// timeline is empty. / 用当前文档覆盖时间线最新一条（拖拽/缩放手势在第一个移动帧就已压入
        /// 该条）。时间线为空时为空操作。</summary>
        private void ReplaceLastEditorSnapshot()
        {
            try
            {
                if (!editorHistory.ReplaceTop(SnapshotEditorDocument())) return;
            }
            catch (Exception e)
            {
                Loader.Warning($"KeyViewer: editor snapshot refresh failed: {e.Message}");
            }
        }

        /// <summary>Live geometry sync during drag/resize gestures: update the EXISTING runtime
        /// keys in place (rect / text wrapper / image) instead of a throttled full rebuild — no
        /// object churn, no rain clearing, every frame. A full rebuild still normalizes
        /// everything at gesture end. / 拖动/缩放手势期间的实时几何同步：就地更新既有运行时
        /// 按键（矩形/文本容器/图片），取代节流整建——无对象抖动、不清雨滴、逐帧生效。手势
        /// 结束时仍做一次完整重建归一。</summary>
        private void ApplyLiveGeometry()
        {
            if (Keys == null || keyShapeLayer == null) return;
            overlayCenterDirty = true;
            foreach (FmNode node in editorSelection)
            {
                if (node == null || node.RuntimeKey == null) continue;
                Key key = node.RuntimeKey;
                float cy = CustomNodeCenterY(node);
                key.keySize = new Vector2(node.Width, node.Height);
                RectTransform rt = (RectTransform)key.transform;
                rt.anchoredPosition = new Vector2(node.X, cy);
                if (keyShapeLayer != null && key.shapeSlot >= 0)
                {
                    keyShapeLayer.SetRect(key.shapeSlot, node.X, cy - node.Height * 0.5f, node.Width, node.Height);
                    // Shape edits (radius / border) ride the same live path as geometry, so the
                    // panel sliders show their effect without waiting for a full rebuild. /
                    // 形状编辑（圆角/边框）与几何走同一条实时路径，面板滑块无需等整建即可见。
                    if (node.NodeType != 3)
                    {
                        keyShapeLayer.SetCornerRadius(key.shapeSlot, node.CornerRadius);
                        keyShapeLayer.SetBorderThickness(key.shapeSlot, node.BorderThickness);
                    }
                }
                if (key.visuals != null)
                {
                    RectTransform vt = (RectTransform)key.visuals;
                    vt.anchoredPosition = new Vector2(node.X + node.Width * 0.5f, cy);
                    vt.sizeDelta = new Vector2(node.Width, node.Height);
                    // Keep the text width in sync with the box (height follows the layout mode). /
                    // 文本宽度与框同步（高度由布局模式决定）。
                    if (key.text != null)
                        key.text.rectTransform.sizeDelta = new Vector2(node.Width - 4f, key.text.rectTransform.sizeDelta.y);
                    if (key.value != null)
                        key.value.rectTransform.sizeDelta = new Vector2(node.Width - 4f, key.value.rectTransform.sizeDelta.y);
                }
                if (key.CustomImageRect != null)
                {
                    key.CustomImageRect.anchoredPosition = new Vector2(node.X + node.Width * 0.5f, cy);
                    key.CustomImageRect.sizeDelta = new Vector2(node.Width, node.Height);
                }
            }
        }

        // ======================== resize handles / 缩放手柄 ========================
        // Single selection gets 8-way handles; multi selection gets 4 corner handles that
        // scale the whole bounding box from the opposite corner (whole-box
        // resize). / 单选八向手柄；多选四角手柄自对角整体缩放包围盒（整体
        // 缩放语义）。

        private static readonly (int dx, int dy)[] FmHandleDirs8 =
            { (-1, -1), (0, -1), (1, -1), (-1, 0), (1, 0), (-1, 1), (0, 1), (1, 1) };
        private static readonly (int dx, int dy)[] FmHandleDirs4 =
            { (-1, -1), (1, -1), (-1, 1), (1, 1) };

        private (int dx, int dy)[] EditorActiveHandleDirs()
        {
            return editorSelection.Count == 1 ? FmHandleDirs8 : FmHandleDirs4;
        }

        private Rect EditorSelectionBounds()
        {
            Rect bbox = new Rect(float.MaxValue, float.MaxValue, 0f, 0f);
            bool any = false;
            foreach (FmNode node in editorSelection)
            {
                if (node == null) continue;
                Rect r = new Rect(node.X, node.Y, node.Width, node.Height);
                if (!any)
                {
                    bbox = r;
                    any = true;
                    continue;
                }
                bbox = Rect.MinMaxRect(
                    Mathf.Min(bbox.x, r.x), Mathf.Min(bbox.y, r.y),
                    Mathf.Max(bbox.xMax, r.xMax), Mathf.Max(bbox.yMax, r.yMax));
            }
            return any ? bbox : new Rect(0f, 0f, 0f, 0f);
        }

        private static Vector2 FmHandlePoint(Rect r, int dx, int dy)
        {
            return new Vector2(dx < 0 ? r.x : dx > 0 ? r.xMax : r.center.x,
                dy < 0 ? r.y : dy > 0 ? r.yMax : r.center.y);
        }

        private int EditorHandleHit(Rect canvasScreenRect, Vector2 screen)
        {
            if (editorSelection.Count == 0) return -1;
            Rect bbox = EditorSelectionBounds();
            float handleSize = EditorResizeHandleSize(new Vector2(bbox.width, bbox.height) * fmZoom);
            var dirs = EditorActiveHandleDirs();
            for (int i = 0; i < dirs.Length; i++)
            {
                Vector2 sp = EditorScreenOf(canvasScreenRect, FmHandlePoint(bbox, dirs[i].dx, dirs[i].dy));
                // Clamp EXACTLY like DrawEditorResizeHandles does. The draw clamps the handle
                // 4px inside the canvas, so a selection hanging off-screen shows a visible,
                // clickable-looking handle — while this hit test used to look for the cursor at
                // the REAL off-screen position. Clicking the drawn handle hit nothing and fell
                // through to picking/marquee, so the user dragged a selection band instead of
                // resizing, with no error.
                // 与 DrawEditorResizeHandles 完全一致地钳制。绘制端把手柄钳进画布内 4px，于是
                // 悬在画布外的选区会显示一个看似可点的手柄——而这里的命中判定却去找**画布外**
                // 的真实位置。点绘出来的手柄什么也点不中，落入拾取/框选分支，用户想缩放却拖出了
                // 一个选区带，且毫无报错。
                sp.x = Mathf.Clamp(sp.x, canvasScreenRect.x + 4f, canvasScreenRect.xMax - 4f);
                sp.y = Mathf.Clamp(sp.y, canvasScreenRect.y + 4f, canvasScreenRect.yMax - 4f);
                if (EditorResizeHandleHit(screen, sp, handleSize)) return i;
            }
            return -1;
        }

        internal static float EditorResizeHandleSize(Vector2 screenBoundsSize)
            => Mathf.Min(7f, Mathf.Min(screenBoundsSize.x, screenBoundsSize.y) * 0.3f);

        internal static bool EditorResizeHandleHit(Vector2 screen, Vector2 handleCenter, float halfSize)
            => Mathf.Abs(screen.x - handleCenter.x) <= halfSize
                && Mathf.Abs(screen.y - handleCenter.y) <= halfSize;

        private void BeginEditorResize()
        {
            fmResizeOrig.Clear();
            foreach (FmNode node in editorSelection)
                if (node != null)
                    fmResizeOrig.Add(new KeyValuePair<FmNode, Rect>(node, new Rect(node.X, node.Y, node.Width, node.Height)));
            fmResizeBBox = EditorSelectionBounds();
            fmResizeMoved = false;
            fmResizeHistoryPushed = false;
            // Sibling sizes for size-snapping during the resize. /
            // 兄弟节点尺寸表，供缩放时的尺寸吸附。
            fmSiblingW.Clear();
            fmSiblingH.Clear();
            foreach (FmNode node in Settings.Data.CustomNodes)
            {
                if (node == null || editorSelection.Contains(node)) continue;
                fmSiblingW.Add(node.Width);
                fmSiblingH.Add(node.Height);
            }
        }

        private void UpdateEditorResize(Rect rect, Event e)
        {
            Vector2 canvasPos = EditorCanvasOf(rect, e.mousePosition);
            if (!fmResizeMoved)
            {
                if ((canvasPos - fmPressCanvas).sqrMagnitude < 0.01f) return;
                fmResizeMoved = true;
            }
            const float minSize = 10f;
            (int dx, int dy) = fmResizeDirection;
            if (fmResizeOrig.Count == 1)
            {
                FmNode node = fmResizeOrig[0].Key;
                Rect o = fmResizeOrig[0].Value;
                float w = dx == 0 ? o.width : dx > 0 ? o.width + (canvasPos.x - fmPressCanvas.x) : o.width - (canvasPos.x - fmPressCanvas.x);
                float h = dy == 0 ? o.height : dy > 0 ? o.height + (canvasPos.y - fmPressCanvas.y) : o.height - (canvasPos.y - fmPressCanvas.y);
                w = Mathf.Max(minSize, w);
                h = Mathf.Max(minSize, h);
                // Size snapping: grid round + match sibling sizes (±4px); Alt bypasses. /
                // 尺寸吸附：网格取整 + 匹配兄弟节点尺寸（±4px）；Alt 临时关闭。
                if (!e.alt)
                {
                    if (dx != 0) w = EditorSnapSize(w, fmSiblingW);
                    if (dy != 0) h = EditorSnapSize(h, fmSiblingH);
                }
                if (e.shift && o.width > 0f && o.height > 0f)
                {
                    float aspect = o.width / o.height;
                    if (dx != 0 && dy != 0)
                    {
                        if (Mathf.Abs(w - o.width) >= Mathf.Abs(h - o.height)) h = w / aspect;
                        else w = h * aspect;
                    }
                    else if (dx != 0) h = w / aspect;
                    else if (dy != 0) w = h * aspect;
                }
                w = Mathf.Max(minSize, w);
                h = Mathf.Max(minSize, h);
                node.Width = w;
                node.Height = h;
                node.X = dx < 0 ? o.xMax - w : o.x;
                node.Y = dy < 0 ? o.yMax - h : o.y;
                ApplyLiveGeometry();
                PushResizeHistory();
                return;
            }
            // Multi-selection: scale the whole bounding box from the opposite corner, clamped
            // so no node drops below the minimum size. / 多选：自对角整体缩放包围盒，钳制保证
            // 任何节点不低于最小尺寸。
            float sx = 1f, sy = 1f;
            if (dx != 0)
            {
                float nw = dx > 0 ? fmResizeBBox.width + (canvasPos.x - fmPressCanvas.x) : fmResizeBBox.width - (canvasPos.x - fmPressCanvas.x);
                sx = Mathf.Max(0.05f, nw / Mathf.Max(1f, fmResizeBBox.width));
                foreach (var kv in fmResizeOrig)
                    sx = Mathf.Max(sx, minSize / Mathf.Max(1f, kv.Value.width));
            }
            if (dy != 0)
            {
                float nh = dy > 0 ? fmResizeBBox.height + (canvasPos.y - fmPressCanvas.y) : fmResizeBBox.height - (canvasPos.y - fmPressCanvas.y);
                sy = Mathf.Max(0.05f, nh / Mathf.Max(1f, fmResizeBBox.height));
                foreach (var kv in fmResizeOrig)
                    sy = Mathf.Max(sy, minSize / Mathf.Max(1f, kv.Value.height));
            }
            float anchorX = dx < 0 ? fmResizeBBox.xMax : fmResizeBBox.x;
            float anchorY = dy < 0 ? fmResizeBBox.yMax : fmResizeBBox.y;
            foreach (var kv in fmResizeOrig)
            {
                kv.Key.Width = kv.Value.width * sx;
                kv.Key.Height = kv.Value.height * sy;
                kv.Key.X = anchorX + (kv.Value.x - anchorX) * sx;
                kv.Key.Y = anchorY + (kv.Value.y - anchorY) * sy;
            }
            ApplyLiveGeometry();
            PushResizeHistory();
        }

        /// <summary>Record the post-resize geometry once per gesture — the incremental handler
        /// runs every drag frame, so only the first moved frame becomes a timeline entry. /
        /// 每次缩放手势只记录一次拖拽后的几何——增量处理逐帧运行，只有首个真正移动的帧入栈。</summary>
        private void PushResizeHistory()
        {
            if (!fmResizeMoved || fmResizeHistoryPushed) return;
            fmResizeHistoryPushed = true;
            PushEditorHistory(false);
        }

        private void EndEditorResize()
        {
            fmResizeOrig.Clear();
            fmResizeHistoryPushed = false;
            if (fmResizeMoved)
            {
                // Same reason as EndNodeDrag: replace the first-moved-frame entry with the final
                // geometry so a later undo cannot revert the size to mid-gesture. / 与 EndNodeDrag
                // 同理：用最终尺寸就地替换首个移动帧的条目，后续撤销才不会把尺寸退回手势中途。
                ReplaceLastEditorSnapshot();
                SaveSettingsFromGui();
                RequestEditorRebuild();
            }
        }

        /// <summary>Size snapping while resizing: grid rounding (5px) first, then a sibling-size
        /// match within ±4px — resizing a key to another key's exact width takes one gesture. /
        /// 缩放时的尺寸吸附：先按 5px 网格取整，再在 ±4px 内匹配兄弟节点尺寸——把一个键缩放
        /// 到与另一个键完全同宽只需一次手势。</summary>
        private static float EditorSnapSize(float value, List<float> siblingSizes)
        {
            const float grid = 5f;
            const float sizeMatch = 4f;
            float snapped = Mathf.Round(value / grid) * grid;
            if (siblingSizes != null)
            {
                float best = float.MaxValue;
                float at = snapped;
                foreach (float s in siblingSizes)
                {
                    float d = s - value;
                    if (Mathf.Abs(d) < Mathf.Abs(best))
                    {
                        best = d;
                        at = s;
                    }
                }
                if (Mathf.Abs(best) <= sizeMatch) snapped = at;
            }
            return Mathf.Max(10f, snapped);
        }

        private void DrawEditorResizeHandles(Rect rect)
        {
            if (editorSelection.Count == 0 || fmGesture == FmGesture.DragNodes || fmGesture == FmGesture.Marquee) return;
            Rect bbox = EditorSelectionBounds();
            if (bbox.width <= 0f && bbox.height <= 0f) return;
            float handleSize = EditorResizeHandleSize(new Vector2(bbox.width, bbox.height) * fmZoom);
            var dirs = EditorActiveHandleDirs();
            for (int i = 0; i < dirs.Length; i++)
            {
                Vector2 sp = EditorScreenOf(rect, FmHandlePoint(bbox, dirs[i].dx, dirs[i].dy));
                sp.x = Mathf.Clamp(sp.x, rect.x + 4f, rect.xMax - 4f);
                sp.y = Mathf.Clamp(sp.y, rect.y + 4f, rect.yMax - 4f);
                GUIUtils.DrawRect(new Rect(sp.x - handleSize, sp.y - handleSize,
                    handleSize * 2f, handleSize * 2f), Color.white);
                float innerSize = handleSize * (2f / 3f);
                GUIUtils.DrawRect(new Rect(sp.x - innerSize, sp.y - innerSize,
                    innerSize * 2f, innerSize * 2f), new Color(0.25f, 0.55f, 1f, 0.95f));
            }
        }

        // ======================== minimap / 小地图 ========================
        // Small bottom-right corner box. Its position is clamped INSIDE the canvas
        // rect, and the canvas rect is now guaranteed to fit the window (content minimums below
        // the window minimum), so the box can never escape. / 右下角小框。位置钳制在
        // 画布矩形内部，而画布矩形现在保证不超出窗口（内容最小值低于窗口最小值），因此小框
        // 永远不会出界。支持拖动白色视口框平移视图。

        private bool fmMinimapMoved;

        private Rect FmMinimapRect(Rect canvasRect)
        {
            float regionW = CanvasWidth + 200f;
            float regionH = 1080f + 200f;
            float boxW = FmMinimapWidth;
            float boxH = boxW * regionH / regionW;
            float x = Mathf.Clamp(canvasRect.xMax - boxW - 8f, canvasRect.x + 4f, canvasRect.xMax - boxW - 4f);
            float y = Mathf.Clamp(canvasRect.yMax - boxH - 8f, canvasRect.y + 4f, canvasRect.yMax - boxH - 4f);
            return new Rect(x, y, boxW, boxH);
        }

        /// <summary>The white viewport rectangle mapped into minimap box space. /
        /// 映射到小地图框空间的白色视口矩形。</summary>
        private Rect FmMinimapViewportBox(Rect canvasRect, Rect box)
        {
            float scale = Mathf.Min(box.width / (CanvasWidth + 200f), box.height / (1080f + 200f));
            Vector2 regionCenter = new Vector2(CanvasWidth * 0.5f, 540f);
            Vector2 boxCenter = box.center;
            Vector2 vpMin = EditorCanvasOf(canvasRect, canvasRect.min);
            Vector2 vpMax = EditorCanvasOf(canvasRect, canvasRect.max);
            Vector2 a = boxCenter + (new Vector2(Mathf.Min(vpMin.x, vpMax.x), Mathf.Min(vpMin.y, vpMax.y)) - regionCenter) * scale;
            return new Rect(a.x, a.y, Mathf.Abs(vpMax.x - vpMin.x) * scale, Mathf.Abs(vpMax.y - vpMin.y) * scale);
        }

        private void MoveEditorMinimap(Rect canvasRect, Vector2 delta)
        {
            if (delta == Vector2.zero) return;
            Rect box = FmMinimapRect(canvasRect);
            float scale = Mathf.Min(box.width / (CanvasWidth + 200f), box.height / (1080f + 200f));
            fmScroll -= delta * (fmZoom / scale);
            fmMinimapMoved = true;
        }

        private void CentreFromEditorMinimap(Rect canvasRect, Vector2 position)
        {
            Rect box = FmMinimapRect(canvasRect);
            float scale = Mathf.Min(box.width / (CanvasWidth + 200f), box.height / (1080f + 200f));
            Vector2 target = (position - box.center) / scale + new Vector2(CanvasWidth * 0.5f, 540f);
            fmScroll = -target * fmZoom;
        }

        private void DrawEditorMinimap(Rect canvasRect)
        {
            Rect box = FmMinimapRect(canvasRect);
            float scale = Mathf.Min(box.width / (CanvasWidth + 200f), box.height / (1080f + 200f));
            // Canvas (0,0) maps to the box's top-left area, NOT its center — the mapped region
            // is [−100, CanvasWidth+100] × [−100, 1180] centered on (CanvasWidth/2, 540);
            // forgetting the region-center subtraction shoves everything into the bottom-right
            // quadrant of the box. / 画布 (0,0) 映射到框的左上区域而非中心——映射区域以
            //(CanvasWidth/2, 540) 为中心；漏掉区域中心减法会把所有内容挤进框的右下象限。
            Vector2 regionCenter = new Vector2(CanvasWidth * 0.5f, 540f);
            Vector2 boxCenter = box.center;
            Rect MapRect(Rect r)
            {
                Vector2 a = boxCenter + (new Vector2(r.x, r.y) - regionCenter) * scale;
                return new Rect(a.x, a.y, r.width * scale, r.height * scale);
            }
            DrawRectOutline(MapRect(new Rect(0f, 0f, CanvasWidth, 1080f)), new Color(1f, 0.9f, 0.35f, 0.7f), 1f);
            foreach (FmNode node in EditorDrawOrder())
            {
                if (node.Hidden) continue;
                Color c = editorSelection.Contains(node)
                    ? new Color(1f, 0.82f, 0.15f, 0.95f)
                    : node.NodeType == 3 ? new Color(0.6f, 0.7f, 1f, 0.8f) : new Color(0.75f, 0.75f, 0.78f, 0.8f);
                Rect r = MapRect(new Rect(node.X, node.Y, node.Width, node.Height));
                GUIUtils.DrawRect(new Rect(r.x, r.y, Mathf.Max(1.5f, r.width), Mathf.Max(1.5f, r.height)), c);
            }
            DrawRectOutline(FmMinimapViewportBox(canvasRect, box), new Color(1f, 1f, 1f, 0.85f), 1f);
        }

        // ---- layer groups UI / 图层组 UI ----

        private void DrawEditorGroupManager()
        {
            fmGroupsExpanded = DrawFoldoutButton(I18n.Tr("fm_groups"), fmGroupsExpanded);
            if (!fmGroupsExpanded) return;
            GUILayout.Label(I18n.Tr("fm_groups_hint"), KeyViewerUiTheme.EditorMutedStyle);
            List<FmLayerGroup> groups = Settings.Data.LayerGroups;
            if (groups == null) return;
            for (int i = 0; i < groups.Count; i++)
            {
                FmLayerGroup g = groups[i];
                GUILayout.BeginVertical(KeyViewerUiTheme.EditorCanvasStyle);
                GUILayout.BeginHorizontal();
                string name = TextInputField("fme_g_" + g.Id, g.Name ?? "",
                    GUILayout.MinWidth(70f), GUILayout.ExpandWidth(true));
                if (!string.Equals(name, g.Name ?? "", StringComparison.Ordinal))
                {
                    g.Name = name;
                    PushEditorHistoryNudge();
                    SaveSettingsFromGui();
                }
                bool vis = KeyViewerUiTheme.Switch(g.Visible, I18n.Tr("fm_group_show"), GUILayout.MinWidth(62f));
                if (vis != g.Visible)
                {
                    g.Visible = vis;
                    PushEditorHistory(false);
                    EditorMutated();
                }
                GUILayout.EndHorizontal();

                GUILayout.BeginHorizontal();
                bool isActive = g.Id == fmActiveGroupId;
                string targetTip = isActive ? I18n.Tr("fm_gtip_target_on") : I18n.Tr("fm_gtip_target_off");
                if (GUILayout.Button(new GUIContent(isActive ? "◆" : "◇", targetTip),
                    KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Width(30f), GUILayout.Height(26f)))
                    fmActiveGroupId = isActive ? "" : g.Id;
                if (GUILayout.Button(new GUIContent("▣", I18n.Tr("fm_gtip_select")),
                    KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Width(30f), GUILayout.Height(26f)))
                {
                    editorSelection.Clear();
                    foreach (FmNode n in Settings.Data.CustomNodes)
                        if (n != null && n.GroupId == g.Id) editorSelection.Add(n);
                    fmActiveNode = editorSelection.Count > 0 ? editorSelection[0] : null;
                }
                bool previousEnabled = GUI.enabled;
                GUI.enabled = previousEnabled && editorSelection.Count > 0;
                string assignTip = string.Format(I18n.Tr("fm_gtip_assign"), editorSelection.Count, g.Name);
                if (GUILayout.Button(new GUIContent("＋  " + editorSelection.Count, assignTip),
                    KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.ExpandWidth(true), GUILayout.Height(26f)))
                {
                    AssignSelectionToGroup(g.Id);
                }
                GUI.enabled = previousEnabled;
                if (GUILayout.Button(new GUIContent("✕", I18n.Tr("fm_gtip_del")),
                    KeyViewerUiTheme.EditorToolbarButtonStyle, GUILayout.Width(30f), GUILayout.Height(26f))
                    && EditorDeleteGroup(i))
                {
                    GUILayout.EndHorizontal();
                    GUILayout.EndVertical();
                    break;
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
            }
            if (GUILayout.Button(I18n.Tr("fm_group_add"), KeyViewerUiTheme.EditorToolbarButtonStyle,
                GUILayout.MinWidth(140f), GUILayout.Height(29f)))
            {
                EditorAddGroup();
                SaveSettingsFromGui();
            }
        }

        private void EditorAddGroup()
        {
            var groups = Settings.Data.LayerGroups;
            string prefix = I18n.Tr("fm_group") + " ";
            int suffix = groups.Count + 1;
            string name;
            do { name = prefix + suffix++; } while (groups.Exists(g => g != null && g.Name == name));
            groups.Add(new FmLayerGroup { Id = Settings.Data.AllocateLayerGroupId(), Name = name,
                Visible = true, KeepWhenEmpty = true });
            PushEditorHistory(false);
        }

        private void AssignSelectionToGroup(string target)
        {
            int keysLeft = CustomKeyNodeCap - KeyLikeCountInGroup(target);
            int imagesLeft = 8 - UnboundImageCountInGroup(target);
            bool moved = false;
            int skipped = 0;
            foreach (FmNode node in editorSelection)
            {
                if ((node.GroupId ?? "") == target) continue;
                bool keyLike = CustomNodeHasKey(node);
                if (keyLike ? keysLeft <= 0 : imagesLeft <= 0) { skipped++; continue; }
                if (keyLike) keysLeft--; else imagesLeft--;
                node.GroupId = target;
                moved = true;
            }
            if (skipped != 0) Loader.Warning($"KeyViewer: group assign skipped {skipped} node(s) — per-group cap reached");
            if (!moved) return;
            PushEditorHistory(false);
            EditorMutated();
        }

        private bool EditorDeleteGroup(int index)
        {
            List<FmLayerGroup> groups = Settings.Data.LayerGroups;
            string groupId = groups[index].Id;
            int keyCount = KeyLikeCountInGroup("") + KeyLikeCountInGroup(groupId);
            int imageCount = UnboundImageCountInGroup("") + UnboundImageCountInGroup(groupId);
            // A group delete only ungroups its members. Reject a merge that a later load would
            // trim, which could otherwise remove even nodes that were outside the deleted group.
            // 删组只移出成员。提前拒绝加载时会被裁剪的合并，避免误删原本不在该组里的节点。
            if (keyCount > CustomKeyNodeCap || imageCount > 8)
            {
                Loader.Warning("KeyViewer: group deletion refused — its nodes would exceed the ungrouped node cap");
                return false;
            }
            groups.RemoveAt(index);
            foreach (FmNode node in Settings.Data.CustomNodes)
                if (node != null && node.GroupId == groupId) node.GroupId = "";
            if (fmActiveGroupId == groupId) fmActiveGroupId = "";
            PushEditorHistory(false);
            EditorMutated();
            return true;
        }

        /// <summary>Incremental drag with a snap correction on top: the accumulated delta is the
        /// raw mouse motion, snapping adds a one-shot correction — the mouse never fights the
        /// snap. / 累计增量式拖拽叠加吸附修正：累计量是原始鼠标运动，吸附加一次性修正——
        /// 鼠标永远不会与吸附打架。</summary>
        private void ApplyEditorDrag(float dx, float dy, bool noSnap)
        {
            if (fmDragStart.Count == 0) return;
            float corrX = 0f, corrY = 0f;
            fmAlignLines.Clear();
            if (!noSnap) EditorSnapDrag(dx, dy, out corrX, out corrY);
            float fx = dx + corrX;
            float fy = dy + corrY;
            foreach (KeyValuePair<FmNode, Vector2> kv in fmDragStart)
            {
                kv.Key.X = kv.Value.x + fx;
                kv.Key.Y = kv.Value.y + fy;
            }
            ApplyLiveGeometry();
        }

        /// <summary>Alignment snap against other nodes' L/C/R + T/C/B and the three screen
        /// lines (left edge / center / right edge of the real screen). Threshold is
        /// screen-constant (5px / zoom). Guide lines are emitted only for edges that are
        /// actually aligned after the correction. / 对其它节点的左/中/右、上/中/下以及真实
        /// 屏幕三条线（左缘/中心/右缘）做对齐吸附。阈值屏幕恒定（5px/zoom）。对齐线只在
        /// 修正后确实对齐的边上输出。</summary>
        /// <summary>Reusable scratch for EditorSnapDrag and EmitAlignLine. Both ran once per dragged
        /// node PER FRAME and allocated a List plus several float[3] each time — with every node
        /// selected on a 112-node document that is hundreds of short-lived arrays per frame.
        /// EditorSnapDrag 与 EmitAlignLine 的复用暂存：二者此前每个被拖节点、每帧都要新建
        /// List 与若干 float[3]——112 节点全选拖动时每帧数百个短命数组。</summary>
        private readonly List<FmNode> fmSnapRefs = new List<FmNode>();
        private readonly float[] fmSnapEdgesX = new float[3];
        private readonly float[] fmSnapEdgesY = new float[3];
        /// <summary>Set by the toolbar's "video" button; consumed on the next Repaint once the
        /// video-path field exists. / 工具栏「视频」按钮置位；下次 Repaint 字段绘出后即消费。</summary>
        private bool fmFocusVideoPathNextPass;

        private void EditorSnapDrag(float dx, float dy, out float corrX, out float corrY)
        {
            corrX = 0f;
            corrY = 0f;
            float snapLimit = 5f / Mathf.Max(0.05f, fmZoom);
            List<FmNode> refs = fmSnapRefs;
            refs.Clear();
            foreach (FmNode node in Settings.Data.CustomNodes)
                if (node != null && !fmDragStart.ContainsKey(node)) refs.Add(node);

            float bestX = float.MaxValue, bestY = float.MaxValue;
            float atX = 0f, atY = 0f;
            FmNode refXNode = null, refYNode = null;

            foreach (FmNode node in fmDragStart.Keys)
            {
                Vector2 start = fmDragStart[node];
                float w = node.Width, h = node.Height;
                float[] edgesX = fmSnapEdgesX;
                float[] edgesY = fmSnapEdgesY;
                edgesX[0] = start.x + dx; edgesX[1] = edgesX[0] + w * 0.5f; edgesX[2] = edgesX[0] + w;
                edgesY[0] = start.y + dy; edgesY[1] = edgesY[0] + h * 0.5f; edgesY[2] = edgesY[0] + h;

                void TryX(float candidate, FmNode owner)
                {
                    foreach (float edge in edgesX)
                    {
                        float diff = candidate - edge;
                        if (Math.Abs(diff) <= snapLimit && Math.Abs(diff) < Math.Abs(bestX))
                        {
                            bestX = diff;
                            atX = candidate;
                            refXNode = owner;
                        }
                    }
                }

                void TryY(float candidate, FmNode owner)
                {
                    foreach (float edge in edgesY)
                    {
                        float diff = candidate - edge;
                        if (Math.Abs(diff) <= snapLimit && Math.Abs(diff) < Math.Abs(bestY))
                        {
                            bestY = diff;
                            atY = candidate;
                            refYNode = owner;
                        }
                    }
                }

                TryX(0f, null);
                TryX(CanvasWidth * 0.5f, null);
                TryX(CanvasWidth, null);
                TryY(0f, null);
                TryY(540f, null);
                TryY(1080f, null);
                foreach (FmNode r in refs)
                {
                    float rw = r.Width, rh = r.Height;
                    TryX(r.X, r);
                    TryX(r.X + rw * 0.5f, r);
                    TryX(r.X + rw, r);
                    TryY(r.Y, r);
                    TryY(r.Y + rh * 0.5f, r);
                    TryY(r.Y + rh, r);
                }
            }

            if (Math.Abs(bestX) <= snapLimit)
            {
                corrX = bestX;
                float fx = dx + corrX, fy = dy;
                EmitAlignLine(true, atX, refXNode, fx, fy);
            }
            if (Math.Abs(bestY) <= snapLimit)
            {
                corrY = bestY;
                float fx = dx, fy = dy + corrY;
                EmitAlignLine(false, atY, refYNode, fx, fy);
            }
        }

        /// <summary>A guide line is drawn only when, after applying the correction, a selected
        /// edge really sits on the reference coordinate; its extent covers both the selected
        /// nodes and the reference node (±10px for screen lines). / 只有应用修正后选中边确实
        /// 落在参考坐标上才画线；线段范围覆盖选中节点与参考节点（屏幕线各延伸 10px）。</summary>
        private void EmitAlignLine(bool vertical, float coord, FmNode refNode, float fx, float fy)
        {
            float min = float.MaxValue, max = float.MinValue;
            bool aligned = false;
            // Reused 3-slot buffer instead of a fresh float[3] per selected node per frame.
            // 复用 3 元素暂存数组，不再每个选中节点每帧新建。
            float[] edges = fmSnapEdgesX;
            foreach (KeyValuePair<FmNode, Vector2> kv in fmDragStart)
            {
                FmNode node = kv.Key;
                float w = node.Width, h = node.Height;
                float x = kv.Value.x + fx, y = kv.Value.y + fy;
                if (vertical) { edges[0] = x; edges[1] = x + w * 0.5f; edges[2] = x + w; }
                else { edges[0] = y; edges[1] = y + h * 0.5f; edges[2] = y + h; }
                foreach (float edge in edges)
                {
                    if (Math.Abs(edge - coord) < 0.01f)
                    {
                        aligned = true;
                        float lo = vertical ? y : x;
                        float hi = vertical ? y + h : x + w;
                        if (lo < min) min = lo;
                        if (hi > max) max = hi;
                    }
                }
            }
            if (!aligned) return;
            // The guide spans the SELECTED nodes only. Reaching out to the reference node — as this
            // used to — made a drag that happened to snap to an edge anywhere else in the layout
            // draw a line from the selection clear across to that node, which reads as a box around
            // the whole group. Nothing about the selection changed: the frame and the handles come
            // from EditorSelectionBounds(), and only this overlay was reaching further.
            // 参考线只覆盖**选中**的节点。此前会延伸到参考节点——于是只要吸附到布局里别处的某条边，
            // 就会从选区一路画到那个节点，看上去像「框住了整个组」。选中本身没有变：框与拖动描点
            // 都来自 EditorSelectionBounds()，只有这条参考线伸得太远。
            if (refNode != null)
            {
                // A reference elsewhere in the layout would stretch the line back across it, so it
                // only counts when it already lies within the selection's own span. / 布局别处的
                // 参考节点会把线拉回去，故只有落在选区跨度内时才计入。
                float rlo = vertical ? refNode.Y : refNode.X;
                float rhi = vertical ? refNode.Y + refNode.Height : refNode.X + refNode.Width;
                if (rlo < max && rhi > min)
                {
                    if (rlo < min) min = rlo;
                    if (rhi > max) max = rhi;
                }
            }
            min -= 10f;
            max += 10f;
            fmAlignLines.Add(new FmAlignLine { Vertical = vertical, Coord = coord, Min = min, Max = max });
        }

        // ---- picking / 拣选 ----

        private List<FmNode> EditorDrawOrder()
        {
            fmOrderBuffer.Clear();
            foreach (FmNode node in Settings.Data.CustomNodes)
                if (node != null && node.NodeType == 3) fmOrderBuffer.Add(node);
            foreach (FmNode node in Settings.Data.CustomNodes)
                if (node != null && node.NodeType != 3) fmOrderBuffer.Add(node);
            // Stable sort: images bucket first, then Depth ascending within each bucket. /
            // 稳定排序：图片桶在前，桶内 Depth 升序。
            for (int i = 1; i < fmOrderBuffer.Count; i++)
            {
                FmNode cur = fmOrderBuffer[i];
                int curKey = cur.NodeType == 3 ? 0 : 1;
                int j = i - 1;
                while (j >= 0)
                {
                    FmNode prev = fmOrderBuffer[j];
                    int prevKey = prev.NodeType == 3 ? 0 : 1;
                    if (prevKey < curKey || (prevKey == curKey && prev.Depth <= cur.Depth)) break;
                    fmOrderBuffer[j + 1] = prev;
                    j--;
                }
                fmOrderBuffer[j + 1] = cur;
            }
            return fmOrderBuffer;
        }

        private List<FmNode> HitTestEditorNodes(Vector2 canvasPos, bool includeLocked)
        {
            // Topmost first = reverse draw order. / 最上层优先 = 绘制顺序的逆序。
            List<FmNode> order = EditorDrawOrder();
            List<FmNode> hits = new List<FmNode>();
            for (int i = order.Count - 1; i >= 0; i--)
            {
                FmNode node = order[i];
                if (node.Unselectable && !includeLocked) continue;
                if (canvasPos.x >= node.X && canvasPos.x <= node.X + node.Width
                    && canvasPos.y >= node.Y && canvasPos.y <= node.Y + node.Height)
                    hits.Add(node);
            }
            return hits;
        }

        private FmNode PickEditorNode(List<FmNode> hits, bool doubleClick, bool ctrl)
        {
            if (hits == null || hits.Count == 0) return null;
            if (doubleClick && hits.Count > 1)
            {
                // Cycle through the overlap stack: pick the hit AFTER the currently selected
                // one, wrapping around. / 在重叠栈中循环：选当前选中项之后的那个，环形回绕。
                FmNode sel = hits.FirstOrDefault(h => editorSelection.Contains(h));
                int idx = sel != null ? hits.IndexOf(sel) : -1;
                return hits[(idx + 1 + hits.Count) % hits.Count];
            }
            if (!ctrl)
            {
                FmNode sel = hits.FirstOrDefault(h => editorSelection.Contains(h));
                if (sel != null) return sel;
            }
            return hits[0];
        }

        private void EditorApplyCanvasSelection(FmNode target, bool doubleClick, bool ctrl)
        {
            // Clicking empty canvas deselects (unless Ctrl is held) — the old early-return made
            // it impossible to clear the selection by clicking away. /
            // 点击空白处取消选中（按住 Ctrl 除外）——旧的提前返回导致无法通过点空白取消选中。
            if (target == null)
            {
                if (!ctrl && !doubleClick && editorSelection.Count > 0) editorSelection.Clear();
                fmActiveNode = null;
                return;
            }
            if (doubleClick)
            {
                editorSelection.Clear();
                editorSelection.Add(target);
                fmActiveNode = target;
                return;
            }
            if (ctrl)
            {
                if (!editorSelection.Remove(target))
                {
                    editorSelection.Add(target);
                    fmActiveNode = target; // added → becomes the active node / 新加入 → 成为活动节点
                }
                else if (fmActiveNode == target) fmActiveNode = null; // toggled off / 切换移除
                return;
            }
            if (!editorSelection.Contains(target))
            {
                editorSelection.Clear();
                editorSelection.Add(target);
            }
            fmActiveNode = target;
        }

        private bool ConsumeEditorDoubleClick(Vector2 mousePos)
        {
            float now = Time.unscaledTime;
            Vector2 d = mousePos - fmLastClickPos;
            bool doubleClick = now - fmLastClickTime <= FmDoubleClickTime && d.sqrMagnitude <= FmDoubleClickDist * FmDoubleClickDist;
            fmLastClickTime = now;
            fmLastClickPos = mousePos;
            return doubleClick;
        }

        private void ResetEditorDoubleClick()
        {
            fmLastClickTime = float.NegativeInfinity;
        }

        // ---- canvas rendering / 画布绘制 ----

        private void DrawEditorCanvas(Rect rect)
        {
            GUIUtils.DrawRect(rect, KeyViewerUiTheme.Canvas);
            Vector2 origin = EditorOrigin(rect);
            // Grid / 网格
            float step = 50f * fmZoom;
            if (step >= 6f)
            {
                float startX = (origin.x - rect.x) % step;
                if (startX < 0) startX += step;
                for (float x = startX; x < rect.width; x += step)
                    GUIUtils.DrawRect(new Rect(rect.x + x, rect.y, 1f, rect.height), new Color(1f, 1f, 1f, 0.045f));
                float startY = (origin.y - rect.y) % step;
                if (startY < 0) startY += step;
                for (float y = startY; y < rect.height; y += step)
                    GUIUtils.DrawRect(new Rect(rect.x, rect.y + y, rect.width, 1f), new Color(1f, 1f, 1f, 0.045f));
            }
            // Game screen bounds / 游戏屏幕范围
            Rect bounds = new Rect(origin.x, origin.y, CanvasWidth * fmZoom, 1080f * fmZoom);
            Rect clipped = ClipRect(bounds, rect);
            if (clipped.width > 0f && clipped.height > 0f)
            {
                DrawRectOutline(clipped, new Color(1f, 0.9f, 0.35f, 0.75f), 1f);
                if (fmHintStyle == null)
                    fmHintStyle = new GUIStyle(GUI.skin.label) { fontSize = 12, normal = { textColor = new Color(1f, 0.9f, 0.35f, 0.85f) } };
                GUI.Label(new Rect(bounds.x + 5f, bounds.y + 3f, 240f, 18f),
                    string.Format(I18n.Tr("fm_screen_bounds"), CanvasWidth.ToString("F0")), fmHintStyle);
            }
            // Nodes / 节点
            foreach (FmNode node in EditorDrawOrder())
            {
                Rect sr = new Rect(origin.x + node.X * fmZoom, origin.y + node.Y * fmZoom,
                    node.Width * fmZoom, node.Height * fmZoom);
                if (!sr.Overlaps(rect)) continue;
                DrawEditorNode(node, sr, rect);
            }
            // Align lines / 对齐线
            foreach (FmAlignLine line in fmAlignLines)
            {
                Color col = new Color(1f, 0.85f, 0.2f, 0.95f);
                if (line.Vertical)
                {
                    float x = origin.x + line.Coord * fmZoom;
                    float y1 = Mathf.Max(rect.y, origin.y + line.Min * fmZoom);
                    float y2 = Mathf.Min(rect.yMax, origin.y + line.Max * fmZoom);
                    if (y2 > y1) GUIUtils.DrawRect(new Rect(x - 0.75f, y1, 1.5f, y2 - y1), col);
                }
                else
                {
                    float y = origin.y + line.Coord * fmZoom;
                    float x1 = Mathf.Max(rect.x, origin.x + line.Min * fmZoom);
                    float x2 = Mathf.Min(rect.xMax, origin.x + line.Max * fmZoom);
                    if (x2 > x1) GUIUtils.DrawRect(new Rect(x1, y - 0.75f, x2 - x1, 1.5f), col);
                }
            }
            // Marquee / 框选
            if (fmGesture == FmGesture.Marquee)
            {
                Rect band = EditorRectFromCorners(fmMarqueeStart, fmMarqueeCur);
                Rect bandScreen = new Rect(origin.x + band.x * fmZoom, origin.y + band.y * fmZoom,
                    band.width * fmZoom, band.height * fmZoom);
                GUIUtils.DrawRect(ClipRect(bandScreen, rect), new Color(1f, 0.92f, 0.4f, 0.12f));
                DrawRectOutline(ClipRect(bandScreen, rect), new Color(1f, 0.92f, 0.4f, 0.9f), 1f);
            }
            // Resize handles / 缩放手柄
            DrawEditorResizeHandles(rect);
        }

        private static Rect ClipRect(Rect r, Rect clip)
        {
            float xMin = Mathf.Max(r.x, clip.x);
            float yMin = Mathf.Max(r.y, clip.y);
            float xMax = Mathf.Min(r.xMax, clip.xMax);
            float yMax = Mathf.Min(r.yMax, clip.yMax);
            if (xMax <= xMin || yMax <= yMin) return new Rect(0, 0, 0, 0);
            return new Rect(xMin, yMin, xMax - xMin, yMax - yMin);
        }

        private void DrawRectOutline(Rect r, Color color, float t)
        {
            if (r.width <= 0f || r.height <= 0f) return;
            t = Mathf.Min(t, r.height * 0.5f, r.width * 0.5f);
            GUIUtils.DrawRect(new Rect(r.x, r.y, r.width, t), color);
            GUIUtils.DrawRect(new Rect(r.x, r.yMax - t, r.width, t), color);
            GUIUtils.DrawRect(new Rect(r.x, r.y + t, t, Mathf.Max(0f, r.height - 2f * t)), color);
            GUIUtils.DrawRect(new Rect(r.xMax - t, r.y + t, t, Mathf.Max(0f, r.height - 2f * t)), color);
        }

        // ---- rounded-rect preview / 圆角矩形预览 ----
        // The editor canvas mirrors the runtime box shape, so a radius typed in the panel must be
        // visible on the canvas. IMGUI has no rounded primitive, so the corners are filled with a
        // small per-row span scan (12 rows per corner): cheap, allocation-free, and exact enough
        // at canvas zoom. / 编辑器画布要反映运行时盒子形状，面板里输入的圆角必须能在画布上看到。
        // IMGUI 没有圆角图元，故用逐行跨度扫描填角（每角 12 行）：廉价、零分配，在画布缩放下
        // 足够精确。
        private const int FmCornerRows = 12;

        private static void DrawRoundedRect(Rect r, Color color, float radius)
        {
            if (r.width <= 0f || r.height <= 0f) return;
            float rad = Mathf.Max(0f, Mathf.Min(radius, Mathf.Min(r.width, r.height) * 0.5f));
            if (rad <= 0.5f)
            {
                GUIUtils.DrawRect(r, color);
                return;
            }
            // Middle band (full width) + two side bands minus the corner notches. /
            // 中间整宽带 + 两侧带（扣掉圆角缺口）。
            GUIUtils.DrawRect(new Rect(r.x, r.y + rad, r.width, r.height - 2f * rad), color);
            GUIUtils.DrawRect(new Rect(r.x + rad, r.y, r.width - 2f * rad, rad), color);
            GUIUtils.DrawRect(new Rect(r.x + rad, r.yMax - rad, r.width - 2f * rad, rad), color);
            int rows = FmCornerRows;
            float rowH = rad / rows;
            for (int i = 0; i < rows; i++)
            {
                // Half-width of the circle at this row, measured from the row's outer edge. /
                // 该行处圆的半宽（自该行外缘起算）。
                float dy = rad - (i + 0.5f) * rowH;
                float dx = rad - Mathf.Sqrt(Mathf.Max(0f, rad * rad - dy * dy));
                float w = rad - dx;
                if (w <= 0f) continue;
                float yTop = r.y + i * rowH;
                float yBot = r.yMax - (i + 1) * rowH;
                GUIUtils.DrawRect(new Rect(r.x + dx, yTop, w, rowH), color);
                GUIUtils.DrawRect(new Rect(r.xMax - dx - w, yTop, w, rowH), color);
                GUIUtils.DrawRect(new Rect(r.x + dx, yBot, w, rowH), color);
                GUIUtils.DrawRect(new Rect(r.xMax - dx - w, yBot, w, rowH), color);
            }
        }

        private static void DrawRoundedVerticalGradient(Rect r, Color top, Color bottom, float radius)
        {
            if (r.width <= 0f || r.height <= 0f) return;
            const int steps = 16;
            float rad = Mathf.Max(0f, Mathf.Min(radius, Mathf.Min(r.width, r.height) * 0.5f));
            for (int i = 0; i < steps; i++)
            {
                float y0 = r.yMin + r.height * i / steps;
                float y1 = r.yMin + r.height * (i + 1) / steps;
                float inset = 0f;
                if (rad > 0f)
                {
                    if (y0 < r.yMin + rad)
                    {
                        float dy = rad - (y0 - r.yMin);
                        inset = Mathf.Max(inset, rad - Mathf.Sqrt(Mathf.Max(0f, rad * rad - dy * dy)));
                    }
                    if (y1 > r.yMax - rad)
                    {
                        float dy = rad - (r.yMax - y1);
                        inset = Mathf.Max(inset, rad - Mathf.Sqrt(Mathf.Max(0f, rad * rad - dy * dy)));
                    }
                }
                float t = (i + 0.5f) / steps;
                GUIUtils.DrawRect(new Rect(r.xMin + inset, y0,
                    Mathf.Max(0f, r.width - inset * 2f), y1 - y0), Color.Lerp(bottom, top, t));
            }
        }

        private static void DrawRectOutlineGradient(Rect r, Color top, Color bottom, float width)
        {
            float w = Mathf.Min(width, Mathf.Min(r.width, r.height) * 0.5f);
            if (w <= 0f) return;
            DrawRoundedVerticalGradient(new Rect(r.xMin, r.yMin, r.width, w), top, bottom, 0f);
            DrawRoundedVerticalGradient(new Rect(r.xMin, r.yMax - w, r.width, w), top, bottom, 0f);
            DrawRoundedVerticalGradient(new Rect(r.xMin, r.yMin + w, w, Mathf.Max(0f, r.height - 2f * w)), top, bottom, 0f);
            DrawRoundedVerticalGradient(new Rect(r.xMax - w, r.yMin + w, w, Mathf.Max(0f, r.height - 2f * w)), top, bottom, 0f);
        }

        private void DrawEditorNode(FmNode node, Rect sr, Rect canvasRect)
        {
            bool selected = editorSelection.Contains(node);
            float dim = node.Hidden ? 0.25f : node.Unselectable && !selected ? 0.45f : 1f;
            if (node.UseGlow && node.GlowSize > 0f)
            {
                float size = Mathf.Clamp(node.GlowSize, 0f, 50f) * fmZoom;
                float pad = Mathf.Max(2f, size);
                Color body = node.NodeType == 3
                    ? (node.UseCustomColor ? NodeColor(node.Outline, Settings.Data.Outline) : Settings.Data.Outline)
                    : node.NodeType == 1
                        ? (node.UseCustomColor ? NodeColor(node.Bg, Settings.Data.KpsBackground) : Settings.Data.KpsBackground)
                        : node.NodeType == 2
                            ? (node.UseCustomColor ? NodeColor(node.Bg, Settings.Data.TotalBackground) : Settings.Data.TotalBackground)
                            : node.UseCustomColor ? NodeColor(node.Bg, Settings.Data.Background) : Settings.Data.Background;
                Color glow = node.GlowFollowBody ? body : NodeColor(node.GlowColor, body);
                Color previous = GUI.color;
                GUI.color = new Color(glow.r, glow.g, glow.b, Mathf.Clamp01(node.GlowOpacity) * dim);
                GUI.DrawTexture(new Rect(sr.x - pad, sr.y - pad, sr.width + pad * 2f, sr.height + pad * 2f),
                    GetCustomGlowSprite().texture, ScaleMode.StretchToFill);
                GUI.color = previous;
            }
            if (node.NodeType == 3)
            {
                Texture2D tex = EditorNodeTexture(node.ImagePath);
                if (tex != null)
                {
                    Color prev = GUI.color;
                    GUI.color = new Color(1f, 1f, 1f, Mathf.Clamp01(node.Opacity) * dim);
                    GUI.DrawTexture(ClipRect(sr, canvasRect), tex, ScaleMode.StretchToFill);
                    GUI.color = prev;
                }
                else
                {
                    GUIUtils.DrawRect(ClipRect(sr, canvasRect), new Color(0.3f, 0.3f, 0.34f, 0.9f * dim));
                }
                // Video nodes cannot be previewed here (the frame only exists in a RenderTexture at
                // runtime), so the canvas marks them with a play glyph and a brighter border — an
                // unmarked video node would be indistinguishable from a broken image node. /
                // 视频节点无法在此预览（画面只在运行时的 RenderTexture 里），故画布用播放符号与更亮
                // 的边框标记它们——不标记的话视频节点和坏掉的图片节点看起来完全一样。
                if (!string.IsNullOrWhiteSpace(node.VideoPath))
                {
                    Rect r = ClipRect(sr, canvasRect);
                    DrawRectOutline(r, WithAlpha(new Color(0.45f, 0.85f, 1f, 1f), dim), 2f);
                    if (fmVideoGlyphStyle == null)
                        fmVideoGlyphStyle = new GUIStyle(GUI.skin.label)
                        {
                            alignment = TextAnchor.MiddleCenter,
                            fontStyle = FontStyle.Bold,
                        };
                    fmVideoGlyphStyle.fontSize = Mathf.Max(9, Mathf.RoundToInt(22f * fmZoom));
                    fmVideoGlyphStyle.normal.textColor = WithAlpha(Color.white, dim);
                    GUI.Label(r, "▶", fmVideoGlyphStyle);
                }
            }
            else
            {
                ProfileData d = Settings.Data;
                Color bg = node.UseCustomColor ? NodeColor(node.Bg, d.Background) : d.Background;
                Color ol = node.UseCustomColor ? NodeColor(node.Outline, d.Outline) : d.Outline;
                Color gradientTop = node.UseBackgroundGradient ? NodeColor(node.BackgroundGradientTop, bg) : bg;
                Color gradientBottom = node.UseBackgroundGradient ? NodeColor(node.BackgroundGradientBottom, bg) : bg;
                Color outlineGradientTop = node.UseOutlineGradient ? NodeColor(node.OutlineGradientTop, ol) : ol;
                Color outlineGradientBottom = node.UseOutlineGradient ? NodeColor(node.OutlineGradientBottom, ol) : ol;
                // Mirror the runtime box shape. Rounded nodes: the outline color fills the
                // rounded rect and the background covers it inset by the border width (the
                // same ring the runtime mesh draws). Square nodes keep the legacy rect +
                // 1.5px marker outline. / 复刻运行时盒子形状。圆角节点：描边色填充圆角矩形，
                // 背景色按边框宽度内缩覆盖（与运行时 mesh 画的是同一个环）。直角节点沿用
                // 原矩形 + 1.5px 标记描边。
                Rect clipped = ClipRect(sr, canvasRect);
                if (node.CornerRadius > 0.5f)
                {
                    float b = node.BorderThickness > 0f ? node.BorderThickness * fmZoom : 1.5f;
                    if (node.UseOutlineGradient)
                        DrawRoundedVerticalGradient(clipped, WithAlpha(outlineGradientTop, dim), WithAlpha(outlineGradientBottom, dim),
                            node.CornerRadius * fmZoom);
                    else
                        DrawRoundedRect(clipped, WithAlpha(ol, dim), node.CornerRadius * fmZoom);
                    Rect inner = new Rect(clipped.x + b, clipped.y + b,
                        Mathf.Max(0f, clipped.width - 2f * b), Mathf.Max(0f, clipped.height - 2f * b));
                    if (node.UseBackgroundGradient)
                        DrawRoundedVerticalGradient(inner, WithAlpha(gradientTop, dim), WithAlpha(gradientBottom, dim),
                            Mathf.Max(0f, node.CornerRadius * fmZoom - b));
                    else
                        DrawRoundedRect(inner, WithAlpha(bg, dim), Mathf.Max(0f, node.CornerRadius * fmZoom - b));
                }
                else
                {
                    // Mirror the runtime square-ring border: custom thickness when set, the
                    // legacy 1.5px marker otherwise. / 复刻运行时直角描边环：有自定义厚度
                    // 用自定义值，否则沿用 1.5px 标记线。
                    float sq = node.BorderThickness > 0f ? node.BorderThickness * fmZoom : 1.5f;
                    if (node.UseBackgroundGradient)
                        DrawRoundedVerticalGradient(clipped, WithAlpha(gradientTop, dim), WithAlpha(gradientBottom, dim), 0f);
                    else
                        GUIUtils.DrawRect(clipped, WithAlpha(bg, dim));
                    if (node.UseOutlineGradient)
                        DrawRectOutlineGradient(clipped, WithAlpha(outlineGradientTop, dim), WithAlpha(outlineGradientBottom, dim), sq);
                    else
                        DrawRectOutline(clipped, WithAlpha(ol, dim), sq);
                }
                if (Event.current.type == EventType.Repaint && node.NodeType == 0 && !string.IsNullOrWhiteSpace(node.DmNoteIconPath))
                {
                    Texture2D glyph = EditorDmNoteGlyphTexture(node);
                    if (glyph != null)
                    {
                        float pad = Mathf.Max(0f, node.BorderThickness) * fmZoom;
                        var area = new Rect(sr.x + pad, sr.y + pad, Mathf.Max(0f, sr.width - 2f * pad), Mathf.Max(0f, sr.height - 2f * pad));
                        if (ClipEditorGlyph(area, canvasRect, glyph.width, glyph.height, out Rect dest, out Rect uv))
                        {
                            Color previous = GUI.color;
                            GUI.color = WithAlpha(Color.white, Mathf.Clamp01(node.Opacity) * dim);
                            GUI.DrawTextureWithTexCoords(dest, glyph, uv);
                            GUI.color = previous;
                        }
                    }
                }
                string label = node.NodeType == 1
                    ? (string.IsNullOrEmpty(node.CustomText) ? "KPS" : node.CustomText)
                    : node.NodeType == 2
                        ? (string.IsNullOrEmpty(node.CustomText) ? "Total" : node.CustomText)
                        : !string.IsNullOrEmpty(node.CustomText)
                            ? node.CustomText
                            : node.Binding.DisplayName;
                if (fmNodeLabelStyle == null)
                    fmNodeLabelStyle = new GUIStyle(GUI.skin.label)
                    {
                        alignment = TextAnchor.MiddleCenter,
                        clipping = TextClipping.Overflow,
                        fontStyle = FontStyle.Bold,
                    };
                fmNodeLabelStyle.fontSize = Mathf.Max(7, Mathf.RoundToInt(18f * fmZoom));
                fmNodeLabelStyle.normal.textColor = WithAlpha(d.Text, dim);
                if (node.NodeType != 0 || !node.HideLabel)
                    GUI.Label(ClipRect(sr, canvasRect), label, fmNodeLabelStyle);
            }
            if (selected)
            {
                // Multi-select: the ACTIVE node (whose values the property panel shows) gets a
                // distinct cyan, thicker frame; the rest stay yellow. / 多选时活动节点（属性
                // 面板显示其值的那个）用醒目的青色加粗框，其余保持黄色。
                bool active = fmActiveNode == node;
                DrawRectOutline(new Rect(sr.x - 2f, sr.y - 2f, sr.width + 4f, sr.height + 4f),
                    active ? KeyViewerUiTheme.Accent : KeyViewerUiTheme.Selection,
                    active ? 3.5f : 2f);
            }
        }

        /// <summary>Human-readable node name for the panel: key name / custom text / KPS /
        /// Total / image file name — mirrors the canvas label. / 面板用的节点人话名称：键名/
        /// 自定义文本/KPS/Total/图片文件名——与画布标签一致。</summary>
        private static string EditorNodeDisplayName(FmNode node)
        {
            if (node.NodeType == 1) return string.IsNullOrEmpty(node.CustomText) ? "KPS" : node.CustomText;
            if (node.NodeType == 2) return string.IsNullOrEmpty(node.CustomText) ? "Total" : node.CustomText;
            if (node.NodeType == 3)
                return string.IsNullOrWhiteSpace(node.ImagePath) ? I18n.Tr("fm_add_image") : System.IO.Path.GetFileName(node.ImagePath);
            if (!string.IsNullOrEmpty(node.CustomText)) return node.CustomText;
            return node.Binding.IsBound ? node.Binding.DisplayName : "?";
        }

        private static Color WithAlpha(Color c, float mul)
        {
            c.a *= mul;
            return c;
        }

        private Texture2D EditorDmNoteGlyphTexture(FmNode node)
        {
            if (node.RuntimeKey != null)
            {
                var image = node.RuntimeKey.DmNoteIcon;
                return image != null && image.sprite != null ? image.sprite.texture : null;
            }
            if (KeyViewerObject == null) KvImageLoader.BeginProfile(Settings.Data);
            return KvImageLoader.LoadOwnedImage(ResolveCustomImagePath(node.DmNoteIconPath));
        }

        private static bool ClipEditorGlyph(Rect area, Rect canvas, int width, int height, out Rect dest, out Rect uv)
        {
            dest = uv = default;
            if (width <= 0 || height <= 0 || area.width <= 0f || area.height <= 0f) return false;
            float scale = Mathf.Min(area.width / width, area.height / height);
            var size = new Vector2(width * scale, height * scale);
            var fit = new Rect(area.center - size * 0.5f, size);
            dest = ClipRect(fit, canvas);
            if (dest.width <= 0f || dest.height <= 0f) return false;
            // Screen Y increases downwards; texture V increases upwards.
            uv = new Rect((dest.xMin - fit.xMin) / fit.width, (fit.yMax - dest.yMax) / fit.height,
                dest.width / fit.width, dest.height / fit.height);
            return true;
        }

        private Texture2D EditorNodeTexture(string configured)
        {
            string path = ResolveCustomImagePath(configured);
            if (path == null) return null;
            // Negative cache, kept OUT of the texture dictionary. Caching a failed load in the same
            // map meant a corrupt or oversized file was re-read from disk and re-logged on EVERY
            // OnGUI repaint (2-3 times a frame, forever).
            // 负缓存与贴图字典分开。此前把加载失败也缓存进同一张表：损坏或超规格的文件会在**每个**
            // OnGUI 重绘（每帧 2-3 次，永远）被重新读盘并重新记一条日志。
            if (fmTexFailures.Contains(path)) return null;
            if (fmTexCache.TryGetValue(path, out Texture2D cached) && cached != null) return cached;
            Texture2D tex = KvImageLoader.LoadTexture(path);
            if (tex == null) fmTexFailures.Add(path);
            else fmTexCache[path] = tex;
            return tex;
        }

        // ---- resize corner / 缩放角 ----

        private void HandleEditorResize(Event e)
        {
            int control = GUIUtility.GetControlID(FocusType.Passive);
            Rect corner = EditorWindowResizeGrip(editorRect.size);
            if (e.type == EventType.Repaint)
                GUIUtils.DrawRect(new Rect(editorRect.width - 12f, editorRect.height - 4f, 8f, 2f),
                    WithAlpha(KeyViewerUiTheme.Muted, 0.55f));
            if (fmWindowResizeControl != 0 && GUIUtility.hotControl != fmWindowResizeControl)
                ReleaseEditorWindowResize();

            if (e.type == EventType.MouseDown && e.button == 0 && GUIUtility.hotControl == 0
                && GUI.enabled && corner.Contains(e.mousePosition))
            {
                if (EditorHasFocusedTextField())
                {
                    GUI.FocusControl(null);
                    GUIUtility.keyboardControl = 0;
                }
                fmHasKeyFocus = true;
                fmWindowResizeControl = control;
                fmWindowResizePress = e.mousePosition;
                fmWindowResizeStart = editorRect.size;
                GUIUtility.hotControl = control;
                e.Use();
                return;
            }

            if (fmWindowResizeControl == 0 || GUIUtility.hotControl != fmWindowResizeControl) return;
            EventType resizeEvent = EditorPointerEvent(e.type, e.rawType, e.button, 0, Input.GetMouseButton(0));
            if (resizeEvent == EventType.MouseDrag)
            {
                Vector2 available = new Vector2(
                    Mathf.Max(FmMinWindowWidth, Screen.width - editorRect.x),
                    Mathf.Max(FmMinWindowHeight, Screen.height - editorRect.y));
                fmPendingWindowSize = EditorWindowResizeSize(fmWindowResizeStart,
                    e.mousePosition - fmWindowResizePress, available);
                e.Use();
                return;
            }
            if (resizeEvent == EventType.MouseUp)
            {
                Vector2 available = new Vector2(
                    Mathf.Max(FmMinWindowWidth, Screen.width - editorRect.x),
                    Mathf.Max(FmMinWindowHeight, Screen.height - editorRect.y));
                fmPendingWindowSize = EditorWindowResizeSize(fmWindowResizeStart,
                    e.mousePosition - fmWindowResizePress, available);
                ReleaseEditorWindowResize(preservePendingSize: true);
                e.Use();
                return;
            }
            if (e.type == EventType.MouseDown || e.type == EventType.MouseDrag || e.type == EventType.MouseUp)
            {
                e.Use();
                return;
            }
            if (e.type == EventType.Repaint && !Input.GetMouseButton(0))
                ReleaseEditorWindowResize();
        }

        internal static Rect EditorWindowResizeGrip(Vector2 size)
            => new Rect(size.x - 20f, size.y - 20f, 20f, 20f);

        internal static Vector2 EditorWindowResizeSize(Vector2 startSize, Vector2 delta, Vector2 availableSize)
            => new Vector2(
                Mathf.Clamp(startSize.x + delta.x, FmMinWindowWidth, Mathf.Max(FmMinWindowWidth, availableSize.x)),
                Mathf.Clamp(startSize.y + delta.y, FmMinWindowHeight, Mathf.Max(FmMinWindowHeight, availableSize.y)));

        private Rect ApplyEditorWindowResize(Rect rect)
        {
            if (fmPendingWindowSize.HasValue)
            {
                Vector2 size = fmPendingWindowSize.Value;
                rect.width = size.x;
                rect.height = size.y;
                fmPendingWindowSize = null;
            }
            return rect;
        }

        private void ReleaseEditorWindowResize(bool preservePendingSize = false)
        {
            if (fmWindowResizeControl != 0 && GUIUtility.hotControl == fmWindowResizeControl)
                GUIUtility.hotControl = 0;
            fmWindowResizeControl = 0;
            if (!preservePendingSize) fmPendingWindowSize = null;
        }

        // ---- keyboard shortcuts / 快捷键 ----

        // Every text-entry control reachable while the editor is open. Delete/Backspace here
        // DELETES THE SELECTED NODES and persists the change, so a prefix that is missed turns an
        // ordinary text edit into data loss. The colour pickers (cpi_), the settings-style fields
        // (fsf_/kte_/kfte_) and the bind captures all share the same IMGUI focus space.
        // 编辑器打开时可聚焦的所有文本输入控件：此处的 Delete/Backspace 会删除选中节点并立即落盘，
        // 漏掉任何一个前缀都会把普通输入变成数据丢失。取色器（cpi_）与设置页字段共用同一 IMGUI
        // 焦点空间。
        private static readonly string[] EditorTextPrefixes = { "fme_", "cpi_", "fsf_", "kte_", "kfte_", "kv_" };
        // Scratch label tables for the property panel's SelectionGrids. Refilled per event (the
        // labels follow the language) instead of allocating a literal each time. One table per site
        // even though two of them hold the same three labels: a shared table would be safe only
        // because each is assigned and consumed before the next is filled, and "safe only because"
        // is exactly the kind of coupling that breaks the moment someone reorders two rows.
        // 属性面板 SelectionGrid 的标签暂存表。每事件重填（标签随语言变化），而不是每次分配一个字面量。
        // **每个位置一张表**，尽管其中两张装的是同样的三个标签：共用只有在「每张赋值后都被消费完、
        // 下一张才填」的前提下才安全，而这种「仅当……才安全」正是别人调整两行顺序就会踩塌的耦合。
        private readonly string[] editorRainRowNames = new string[3];
        private readonly string[] editorRainDirectionNames = new string[4];
        private readonly string[] editorRainAlignNames = new string[3];
        private readonly string[] editorBorderSideNames = new string[3];
        private readonly string[] editorGhostSideNames = new string[3];
        private readonly string[] editorNodeTypeNames = new string[4];

        private static bool EditorHasFocusedTextField()
        {
            string focused = GUI.GetNameOfFocusedControl();
            if (string.IsNullOrEmpty(focused)) return false;
            for (int i = 0; i < EditorTextPrefixes.Length; i++)
                if (focused.StartsWith(EditorTextPrefixes[i], StringComparison.Ordinal)) return true;
            return false;
        }

        private void HandleEditorShortcuts(Event e)
        {
            if (EditorHasFocusedTextField()) return;
            // Escape must ALWAYS be able to cancel an armed capture — the capture row handles it
            // when drawn, but between arming and the next properties pass (or in any state where
            // the row is not drawn) the gate below used to swallow Escape along with everything
            // else, leaving an armed state with no visible way out. With this, an armed capture
            // can at worst eat ONE keypress before Escape recovers it.
            // Escape 必须始终能取消已武装的捕获——捕获行在绘制时会处理它，但从武装到下一次
            // 属性 pass 之间（或任何该行未绘制的状态下），下面的门会把 Escape 和其它键一起吞掉，
            // 让武装态没有任何可见出路。有了这段，已武装的捕获最多吞掉**一次**按键，Escape 随后
            // 总能收回控制。
            if ((fmCaptureNode != null || fmCaptureGhostNode != null) && e.keyCode == KeyCode.Escape)
            {
                CancelEditorNodeCapture();
                e.Use();
                return;
            }
            if (fmCaptureNode != null) return;
            if (fmCaptureGhostNode != null) return;
            bool ctrl = e.control;
            switch (e.keyCode)
            {
                case KeyCode.Delete:
                case KeyCode.Backspace:
                    // Drop any in-flight gesture FIRST: Delete removes the nodes, and a live
                    // drag/resize would then keep writing coordinates into the removed instances
                    // while the canvas looked frozen.
                    // 先结束进行中的手势：Delete 会移除节点，仍在手势中的拖拽/缩放会继续往已删除
                    // 的实例写坐标，画布看起来像是卡死。
                    ClearEditorInteractionState();
                    EditorDeleteSelection();
                    e.Use();
                    return;
                case KeyCode.Escape:
                    ClearEditorInteractionState();
                    editorSelection.Clear();
                    e.Use();
                    return;
                case KeyCode.Z when ctrl:
                    // Undo/redo swap the whole node list for freshly deserialized instances. A live
                    // gesture still holds the PRE-undo instances in fmDragStart/fmResizeOrig, so
                    // every following frame would write into objects that are no longer in the
                    // document and the node would appear stuck.
                    // 撤销/重做会把整份节点表换成反序列化出的新实例；仍在进行的手势持有的是撤销
                    // 前的旧实例，后续每帧都会往已不在文档里的对象写坐标，表现为节点卡住不动。
                    ClearEditorInteractionState();
                    if (e.shift) EditorRedo();
                    else EditorUndo();
                    e.Use();
                    return;
                case KeyCode.Y when ctrl:
                    ClearEditorInteractionState();
                    EditorRedo();
                    e.Use();
                    return;
                case KeyCode.C when ctrl:
                    EditorCopySelection();
                    e.Use();
                    return;
                case KeyCode.V when ctrl:
                    ClearEditorInteractionState();
                    EditorPaste();
                    e.Use();
                    return;
                case KeyCode.A when ctrl:
                    EditorSelectAll();
                    e.Use();
                    return;
            }
            // Arrow-key nudge (IMGUI repeats KeyDown while held — the OS repeat does the job). /
            // 方向键微调（按住时 IMGUI 重复派发 KeyDown——系统重复即够用）。
            float dx = 0f, dy = 0f;
            switch (e.keyCode)
            {
                case KeyCode.LeftArrow: dx = -1f; break;
                case KeyCode.RightArrow: dx = 1f; break;
                case KeyCode.UpArrow: dy = -1f; break;
                case KeyCode.DownArrow: dy = 1f; break;
                default: return;
            }
            if (editorSelection.Count == 0) return;
            foreach (FmNode node in editorSelection)
            {
                node.X += dx;
                node.Y += dy;
            }
            e.Use();
            PushEditorHistoryNudge();
            SaveSettingsFromGui();
            RequestEditorRebuild();
        }

        // ---- property panel / 属性面板 ----

        /// <summary>Grow a selected node's rain-sprite list to the active node's length, and never
        /// leave it null. Multi-select edits indexed that list DIRECTLY, so a selected node with
        /// FEWER sprites than the active one threw ArgumentOutOfRangeException — and because the
        /// exception aborts the whole OnGUI pass, every control drawn after it (including the
        /// outline/border section further down) simply never appeared.
        /// 把被选中节点的雨滴贴图列表补齐到活动节点的长度，并保证非 null。多选编辑曾**直接**按下标
        /// 访问该列表，故贴图数少于活动节点的被选节点会抛 ArgumentOutOfRangeException——而异常会中断
        /// 整个 OnGUI 过程，于是它之后绘制的一切控件（更下面的描边/边框区）干脆从不出现。</summary>
        private static RainSpriteConfig GetOrAddRainSpriteSlot(FmNode n, int index)
        {
            if (n.RainSprites == null) n.RainSprites = new List<RainSpriteConfig>();
            while (n.RainSprites.Count <= index) n.RainSprites.Add(new RainSpriteConfig());
            return n.RainSprites[index] ??= new RainSpriteConfig();
        }

        private void DrawEditorProperties()
        {
            if (editorSelection.Count == 0)
            {
                GUILayout.Label(I18n.Tr("fm_no_selection_hint"), KeyViewerUiTheme.EditorMutedStyle);
                return;
            }
            // Panel shows the ACTIVE node's values — the last clicked one; marquee/select-all
            // (no click order) fall back to the list head. / 面板显示活动节点的值——最后点击
            // 的那个；框选/全选（无点击顺序）回落到列表首项。
            if (fmActiveNode == null || !editorSelection.Contains(fmActiveNode)) fmActiveNode = editorSelection[0];
            FmNode first = fmActiveNode;
            bool single = editorSelection.Count == 1;

            // The capture rows below are the ONLY UI that consumes an armed capture's KeyDown, and
            // they are drawn only for the single active node. Every selection change that makes
            // this panel stop drawing the armed node's row (click another node, click empty
            // canvas, Ctrl+click, marquee, group ▣, select-all, undo) used to leave the capture
            // ARMED and INVISIBLE: HandleEditorShortcuts returns while a capture is armed, so
            // Ctrl+Z/Y, Delete, copy/paste, arrows AND Escape all silently died until the user
            // happened to re-select that exact node or closed the editor. Disarm here — one
            // choke point that covers every path that changes the active node or the selection
            // size, instead of chasing each caller.
            // 下面的捕获行是唯一消费已武装捕获 KeyDown 的 UI，且只为「单个活动节点」绘制。任何
            // 让本面板不再绘制该节点捕获行的选区变化（点别的节点、点空白、Ctrl 多选、框选、组▣、
            // 全选、撤销），过去都会让捕获保持**已武装且不可见**：HandleEditorShortcuts 在捕获
            // 武装期间直接返回，于是 Ctrl+Z/Y、Delete、复制粘贴、方向键连同 Escape 全部静默失效，
            // 直到用户碰巧重新选中那个节点或关掉编辑器。在此解除武装——一个覆盖所有改变活动
            // 节点/选区大小路径的 choke point，不必逐个调用点去堵。
            if ((!single && (fmCaptureNode != null || fmCaptureGhostNode != null))
                || (fmCaptureNode != null && fmCaptureNode != first)
                || (fmCaptureGhostNode != null && fmCaptureGhostNode != first))
            {
                CancelEditorNodeCapture();
            }

            GUILayout.Label(string.Format(I18n.Tr("fm_selected_count"), editorSelection.Count));
            if (!single)
                GUILayout.Label("<i>" + string.Format(I18n.Tr("fm_shown_node"), EditorNodeDisplayName(first)) + "</i>");

            if (single)
            {
                DrawEditorNodeTypeCombo(first);
                DrawEditorKeyBindCapture(first);
                if (first.NodeType == 0 || first.NodeType == 3)
                    DrawEditorGhostBindCapture(first);
            }

            // X/Y are relative edits: the typed value is a DELTA from the active node applied to
            // every selected node, so the displayed basis and the delta basis must be the SAME
            // node. They used to differ (field showed selection[0], delta used the active node) —
            // after a Ctrl-click multi-select the panel displayed one node's X while typing
            // applied "v - <other node>.X", shifting the whole selection somewhere unexpected.
            // X/Y 是相对编辑：输入值是与活动节点的差值，施加到每个选中节点，因此显示基准与差值
            // 基准必须是同一个节点。此前两者不同（字段显示 selection[0]，差值用活动节点）——
            // Ctrl 多选后面板显示的是一个节点的 X，输入却按另一个节点的 X 求差，整组会跳到
            // 意料之外的位置。
            DrawEditorFloatField(I18n.Tr("fm_pos_x"), "fme_x_" + first.Id, n => n.X, v =>
            {
                float delta = v - first.X;
                foreach (FmNode n in editorSelection) n.X += delta;
                EditorPropertyChanged();
            }, "fm_help_pos_x", first);
            DrawEditorFloatField(I18n.Tr("fm_pos_y"), "fme_y_" + first.Id, n => n.Y, v =>
            {
                float delta = v - first.Y;
                foreach (FmNode n in editorSelection) n.Y += delta;
                EditorPropertyChanged();
            }, "fm_help_pos_y", first);
            DrawEditorFloatField(I18n.Tr("fm_width"), "fme_w_" + first.Id, n => n.Width, v =>
            {
                foreach (FmNode n in editorSelection) n.Width = Mathf.Max(10f, v);
                EditorPropertyChanged();
            }, "fm_help_width");
            DrawEditorFloatField(I18n.Tr("fm_height"), "fme_h_" + first.Id, n => n.Height, v =>
            {
                foreach (FmNode n in editorSelection) n.Height = Mathf.Max(10f, v);
                EditorPropertyChanged();
            }, "fm_help_height");

            // Box shape: corner radius + border thickness. Radius > 0 switches the slot to the
            // procedural rounded mesh; both values apply to every box-drawing node type (keys,
            // KPS/Total panels) but never to image nodes, which draw no box at all. /
            // 盒子形状：圆角半径 + 边框厚度。半径 > 0 会把槽位切到程序化圆角 mesh；两个值对
            // 所有会画盒子的节点类型生效（按键、KPS/Total 面板），但绝不作用于完全不画盒子的
            // 图片节点。
            if (first.NodeType != 3)
            {
                DrawEditorFloatField(I18n.Tr("fm_corner_radius"), "fme_cr_" + first.Id, n => n.CornerRadius, v =>
                {
                    foreach (FmNode n in editorSelection) n.CornerRadius = Mathf.Max(0f, v);
                    EditorPropertyChanged();
                }, "fm_help_corner_radius");
                DrawEditorFloatField(I18n.Tr("fm_border_thickness"), "fme_bt_" + first.Id, n => n.BorderThickness, v =>
                {
                    foreach (FmNode n in editorSelection) n.BorderThickness = Mathf.Max(0f, v);
                    EditorPropertyChanged();
                }, "fm_help_border_thickness");
                GUILayout.Label(I18n.Tr("fm_rotation"));
                DrawEditorFloatField("X", "fme_rot_x_" + first.Id, n => n.RotationX, v =>
                {
                    foreach (FmNode n in editorSelection) n.RotationX = Mathf.Clamp(v, -180f, 180f);
                    EditorPropertyChanged();
                }, "fm_help_rotation");
                DrawEditorFloatField("Y", "fme_rot_y_" + first.Id, n => n.RotationY, v =>
                {
                    foreach (FmNode n in editorSelection) n.RotationY = Mathf.Clamp(v, -180f, 180f);
                    EditorPropertyChanged();
                }, "fm_help_rotation");
                DrawEditorFloatField("Z", "fme_rot_z_" + first.Id, n => n.RotationZ, v =>
                {
                    foreach (FmNode n in editorSelection) n.RotationZ = Mathf.Clamp(v, -180f, 180f);
                    EditorPropertyChanged();
                }, "fm_help_rotation");
                DrawEditorToggle(I18n.Tr("fm_rotation_pressed_override"), first.UsePressedRotation, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UsePressedRotation = v;
                        if (v)
                        {
                            n.RotationXPressed = n.RotationX;
                            n.RotationYPressed = n.RotationY;
                            n.RotationZPressed = n.RotationZ;
                        }
                    }
                }, "fm_help_rotation");
                if (first.UsePressedRotation)
                {
                    DrawEditorFloatField("X", "fme_rot_xp_" + first.Id, n => n.RotationXPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RotationXPressed = Mathf.Clamp(v, -180f, 180f);
                        EditorPropertyChanged();
                    }, "fm_help_rotation");
                    DrawEditorFloatField("Y", "fme_rot_yp_" + first.Id, n => n.RotationYPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RotationYPressed = Mathf.Clamp(v, -180f, 180f);
                        EditorPropertyChanged();
                    }, "fm_help_rotation");
                    DrawEditorFloatField("Z", "fme_rot_zp_" + first.Id, n => n.RotationZPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RotationZPressed = Mathf.Clamp(v, -180f, 180f);
                        EditorPropertyChanged();
                    }, "fm_help_rotation");
                }
            }

            DrawEditorTextStyleSection(first);

            // Per-node count formatting (thousands separator): off = follow the global toggle;
            // opting in seeds the flag from the CURRENT global so enabling never changes the
            // rendered number. Applies to this node's own count, and on KPS/Total nodes to the
            // panel value. / 节点级计数格式（千分位）：关 = 跟随全局开关；开启时从当前全局值
            // 播种，使开启动作本身不改变已显示的数字。作用于本节点计数；KPS/Total 节点上
            // 作用于面板数值。
            DrawEditorToggle(I18n.Tr("fm_count_format_custom"), first.UseCustomCountFormat, v =>
            {
                foreach (FmNode n in editorSelection)
                {
                    n.UseCustomCountFormat = v;
                    if (v) n.CountThousandsSeparator = Settings.Data.EnableCountFormatting;
                }
                EditorPropertyChanged();
            });
            if (first.UseCustomCountFormat)
            {
                DrawEditorToggle(I18n.Tr("count_formatting"), first.CountThousandsSeparator, v =>
                {
                    foreach (FmNode n in editorSelection) n.CountThousandsSeparator = v;
                    EditorPropertyChanged();
                });
            }

            // Press-animation easing, per node / 节点级按压动画缓动
            DrawEditorToggle(I18n.Tr("fm_press_easing_custom"), first.UseCustomPressEasing, v =>
            {
                foreach (FmNode n in editorSelection)
                {
                    n.UseCustomPressEasing = v;
                    if (v)
                    {
                        n.PressAnimEasing = Settings.Data.PressAnimationEasing;
                        n.PressAnimDurationMs = Settings.Data.PressAnimationDurationMs;
                    }
                }
            }, "fm_help_press_easing_custom");
            if (first.UseCustomPressEasing)
            {
                DrawEditorEasingSelector("fme_ease_" + first.Id, first.PressAnimEasing, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressAnimEasing = v;
                });
                DrawEditorFloatField(I18n.Tr("press_anim_duration"), "fme_pad_" + first.Id, n => n.PressAnimDurationMs, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressAnimDurationMs = Mathf.Clamp(v, 10f, 2000f);
                    // Notify, or the edit is neither saved nor re-rendered — the sibling fields
                    // around every one of these already do. See DrawEditorFloatField. /
                    // 通知，否则改动既不入栈存盘也不重绘——这几处周边的同类字段本来就都会。
                    // 见 DrawEditorFloatField。
                    EditorPropertyChanged();
                }, "fm_help_press_easing_custom");
            }

            int depth = first.Depth;
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("fm_depth"), EditorFieldLabelWidth);
            DrawEditorHelpMarker("fm_help_depth");
            int newDepth = Mathf.RoundToInt(KeyViewerUiTheme.HorizontalSlider(depth, 0, 60));
            // Mixed depths show "—" (never parses → no accidental mass-apply); a deliberate
            // slider drag or typed number still applies to all. / 深度不一致时显示"—"（永不解析
            // →不会意外群发）；有意拖滑杆或输入数字仍然应用到全部。
            bool depthMixed = false;
            for (int i = 1; i < editorSelection.Count; i++)
                if (editorSelection[i].Depth != first.Depth) { depthMixed = true; break; }
            string depthText = TextInputField("fme_d_" + first.Id, depthMixed ? "—" : newDepth.ToString(), GUILayout.Width(56f));
            // Strip the mixed marker so typing over "—" parses (see DrawEditorFloatField). /
            // 剥掉混合标记，直接在"—"后输入也能解析（见 DrawEditorFloatField）。
            if (int.TryParse(depthText.Replace("—", "").Trim(), out int parsedDepth)) newDepth = Mathf.Clamp(parsedDepth, 0, 60);
            GUILayout.EndHorizontal();
            DrawEditorHelpBox("fm_help_depth");
            // A slider drag is deliberate intent on its own — it must NOT require the text box to
            // parse first (mixed "—" used to block dragging until the dash was deleted). Untouched
            // mixed selections stay safe: the slider sits at the active node's value → equal → no
            // apply. / 拖动滑杆本身就是明确意图——不应要求文本框先可解析（此前混合"—"会把滑杆
            // 堵到先删横线为止）。未触碰的混合选区仍然安全：滑杆停在活动节点的值上 → 相等 →
            // 不应用。
            if (newDepth != first.Depth)
            {
                foreach (FmNode n in editorSelection) n.Depth = newDepth;
                EditorPropertyChanged();
            }

            // Custom/pressed text + count toggles: keys AND bound image keys (an image key
            // renders label/count like a key — its runtime consumes CustomText, PressedText,
            // CountInTotal and PerKeyKps identically). / 自定义/按压文案 + 计数开关：按键与
            // 绑定了按键的图片按键通用（图片按键与按键同样渲染标签/计数——运行时对
            // CustomText、PressedText、CountInTotal、PerKeyKps 的消费完全一致）。
            if (first.NodeType == 1 || first.NodeType == 2)
            {
                DrawEditorToggle(I18n.Tr("fm_stat_whole_layout"), first.StatCountsWholeLayout, v =>
                {
                    foreach (FmNode n in editorSelection)
                        if (n.NodeType == 1 || n.NodeType == 2) n.StatCountsWholeLayout = v;
                });
                DrawEditorToggle(I18n.Tr("stat_independent_positions"), first.IndependentStatTextPositions, v =>
                {
                    foreach (FmNode n in editorSelection)
                        if (n.NodeType == 1 || n.NodeType == 2) n.IndependentStatTextPositions = v;
                }, "stat_position_help");
                // Stat panels have their own runtime label; unlike key nodes they do not use
                // PressedText/CountInTotal/PerKeyKps. / 统计面板拥有独立运行时标签；不同于按键节点，
                // 不显示按压文案、CountInTotal 或 PerKeyKps。
                DrawEditorTextField(I18n.Tr("fm_custom_text"), "fme_ct_" + first.Id, first.CustomText, v =>
                {
                    foreach (FmNode n in editorSelection) n.CustomText = v;
                    EditorPropertyChanged();
                }, "fm_help_custom_text");
            }
            else if (first.NodeType == 0 || (first.NodeType == 3 && !string.IsNullOrWhiteSpace(first.KeyBind)))
            {
                DrawEditorTextField(I18n.Tr("fm_custom_text"), "fme_ct_" + first.Id, first.CustomText, v =>
                {
                    foreach (FmNode n in editorSelection) n.CustomText = v;
                    EditorPropertyChanged();
                }, "fm_help_custom_text");
                DrawEditorTextField(I18n.Tr("fm_pressed_text"), "fme_pt_" + first.Id, first.PressedText, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedText = v;
                    EditorPropertyChanged();
                }, "fm_help_pressed_text");
                DrawEditorToggle(I18n.Tr("fm_count_in_total"), first.CountInTotal, v => { foreach (FmNode n in editorSelection) n.CountInTotal = v; }, "fm_help_count_in_total");
                DrawEditorToggle(I18n.Tr("fm_per_key_kps"), first.PerKeyKps, v => { foreach (FmNode n in editorSelection) n.PerKeyKps = v; }, "fm_help_per_key_kps");
            }
            if (first.NodeType == 3)
            {
                DrawEditorTextField(I18n.Tr("fm_image_path"), "fme_img_" + first.Id, first.ImagePath, v =>
                {
                    foreach (FmNode n in editorSelection) n.ImagePath = v;
                    EditorPropertyChanged();
                }, "fm_help_image_path");
                DrawEditorTextField(I18n.Tr("fm_pressed_image"), "fme_imgp_" + first.Id, first.ImagePathPressed, v =>
                {
                    foreach (FmNode n in editorSelection) n.ImagePathPressed = v;
                    EditorPropertyChanged();
                }, "fm_help_pressed_image");
                string videoCtrl = "fme_vid_" + first.Id;
                // The toolbar's "video" button asks for focus here so the user can type the file
                // immediately instead of hunting for the field in a long property panel. Only on
                // the Repaint pass after creation, and only while the user is not typing.
                // 工具栏的「视频」按钮会请求在此聚焦，让用户直接输入文件而不必在长属性面板里
                // 找该字段。仅在创建后的下一次 Repaint 生效，且用户未在输入其它字段时。
                if (fmFocusVideoPathNextPass && Event.current.type == EventType.Repaint && !EditorHasFocusedTextField())
                {
                    GUI.FocusControl(videoCtrl);
                    fmFocusVideoPathNextPass = false;
                }
                DrawEditorTextField(I18n.Tr("fm_video_path"), videoCtrl, first.VideoPath, v =>
                {
                    foreach (FmNode n in editorSelection) n.VideoPath = v;
                    EditorPropertyChanged();
                }, "fm_help_video_path");
                if (!string.IsNullOrWhiteSpace(first.VideoPath))
                {
                    DrawEditorToggle(I18n.Tr("fm_video_loop"), first.VideoLoop, v =>
                    {
                        foreach (FmNode n in editorSelection) n.VideoLoop = v;
                        EditorPropertyChanged();
                    }, "fm_help_video_loop");
                    // A video node's press texture still comes from the PNG pair; say so instead of
                    // letting the user assume the video swaps on press. / 视频节点的按压贴图仍来自
                    // PNG 对；明确说明，避免用户误以为按下会切换视频。
                    GUILayout.Label(I18n.Tr("fm_video_press_hint"));
                }
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(I18n.Tr("fm_import"), GUILayout.MinWidth(90f))) EditorImportImages();
                if (GUILayout.Button(I18n.Tr("fm_open_dir"), GUILayout.MinWidth(90f))) OpenCustomImagesDir();
                GUILayout.EndHorizontal();
                DrawEditorFloatField(I18n.Tr("fm_opacity"), "fme_o_" + first.Id, n => n.Opacity, v =>
                {
                    foreach (FmNode n in editorSelection) n.Opacity = Mathf.Clamp01(v);
                    EditorPropertyChanged();
                }, "fm_help_opacity");
                // Four-corner tint gradient, applied by a BaseMeshEffect on the RawImage — the
                // image keeps its own texture and the existing opacity/tint path is untouched.
                // Each corner defaults to white (no tint); it is applied in place, no rebuild. /
                // 四角染色渐变，由 RawImage 上的 BaseMeshEffect 应用——图片保留自身贴图，既有的
                // 不透明度/染色路径不受影响。每角默认白色（无染色）；就地生效，无需重建。
                DrawEditorToggle(I18n.Tr("fm_image_corner_gradient"), first.UseImageCornerGradient, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseImageCornerGradient = v;
                }, "fm_help_image_corner_gradient");
                if (first.UseImageCornerGradient)
                {
                    DrawEditorColorField(I18n.Tr("fm_image_corner_tl"), first.ImageGradientTopLeft, Color.white, arr => { foreach (FmNode n in editorSelection) n.ImageGradientTopLeft = arr; });
                    DrawEditorColorField(I18n.Tr("fm_image_corner_tr"), first.ImageGradientTopRight, Color.white, arr => { foreach (FmNode n in editorSelection) n.ImageGradientTopRight = arr; });
                    DrawEditorColorField(I18n.Tr("fm_image_corner_bl"), first.ImageGradientBottomLeft, Color.white, arr => { foreach (FmNode n in editorSelection) n.ImageGradientBottomLeft = arr; });
                    DrawEditorColorField(I18n.Tr("fm_image_corner_br"), first.ImageGradientBottomRight, Color.white, arr => { foreach (FmNode n in editorSelection) n.ImageGradientBottomRight = arr; });
                }
                if (!single)
                    GUILayout.Label(I18n.Tr("fm_bind_image_hint"));
            }
            // Stat nodes: centered/stacked toggles sit DIRECTLY on the panel (like the Display
            // tab) — clicking one takes over from the current global state automatically; no
            // master switch to discover first. "Follow global" resets the override. /
            // 面板节点：居中/堆叠开关直接平铺（与显示页同款）——点按即以当前全局状态为基准
            // 自动接管，无需先找总开关。「跟随全局」重置回跟随。
            if (first.NodeType == 1 || first.NodeType == 2)
            {
                // Display values: the override's when active, the global's when following. /
                // 显示值：接管时用节点值，跟随时用全局值。
                bool effCentered = first.UseCustomStatLayout ? first.StatCentered : KpsTotalCenteredApplies();
                bool effStacked = first.UseCustomStatLayout ? first.StatStacked : KpsTotalStackedApplies();
                void EnableOverride()
                {
                    foreach (FmNode n in editorSelection)
                    {
                        if (n.NodeType != 1 && n.NodeType != 2) continue;
                        if (n.UseCustomStatLayout) continue; // already independent / 已独立
                        n.StatCentered = KpsTotalCenteredApplies();
                        n.StatStacked = KpsTotalStackedApplies();
                        n.HideLabel = !KpsTotalIsSlim() && Settings.Data.HideKpsTotalLabel;
                        n.UseCustomStatLayout = true;
                    }
                }
                GUILayout.BeginHorizontal();
                bool newCentered = KeyViewerUiTheme.Switch(effCentered, I18n.Tr("fk_kps_total_centered"));
                DrawEditorHelpMarker("fm_help_stat_layout");
                GUILayout.EndHorizontal();
                DrawEditorHelpBox("fm_help_stat_layout");
                if (newCentered != effCentered)
                {
                    EnableOverride();
                    foreach (FmNode n in editorSelection)
                        if (n.NodeType == 1 || n.NodeType == 2) n.StatCentered = newCentered;
                    EditorPropertyChanged();
                }
                if (newCentered)
                {
                    bool newStacked = KeyViewerUiTheme.Switch(effStacked, I18n.Tr("kps_total_stacked"));
                    if (newStacked != effStacked)
                    {
                        EnableOverride();
                        foreach (FmNode n in editorSelection)
                            if (n.NodeType == 1 || n.NodeType == 2) n.StatStacked = newStacked;
                        EditorPropertyChanged();
                    }
                }
                if (first.UseCustomStatLayout)
                {
                    if (GUILayout.Button(I18n.Tr("fm_stat_follow_global"), GUILayout.MinWidth(110f)))
                    {
                        foreach (FmNode n in editorSelection)
                            if (n.NodeType == 1 || n.NodeType == 2) n.UseCustomStatLayout = false;
                        EditorPropertyChanged();
                    }
                }
                else
                {
                    GUILayout.Label("<i>" + I18n.Tr("fm_stat_following_global") + "</i>");
                }
            }
            // Rain: keys and image keys (an image needs a binding to have a trigger source). /
            // 雨滴：按键与图片按键（图片需绑定按键才有触发源）。
            bool rainCapable = first.NodeType == 0 || (first.NodeType == 3 && !string.IsNullOrWhiteSpace(first.KeyBind));
            if (rainCapable)
            {
                GUILayout.Label(I18n.Tr("fm_rain_row"));
                GUILayout.BeginHorizontal();
                // Refill the scratch rather than allocating a literal per event. The labels are
            // language-dependent, so they cannot be hoisted outright; a 3-element array reallocated
            // on every IMGUI event of an open editor window is pure waste.
            // 改为填充暂存而非每事件分配字面量。标签随语言变化故无法直接提上去；而在编辑器窗口
            // 开着时每 IMGUI 事件重新分配一个 3 元素数组纯属浪费。
            editorRainRowNames[0] = I18n.Tr("rain_row1"); editorRainRowNames[1] = I18n.Tr("rain_row2"); editorRainRowNames[2] = I18n.Tr("rain_row3");
            string[] rainRowNames = editorRainRowNames;
                int rainRow = KeyViewerUiTheme.SelectionGrid(Mathf.Clamp(first.RainRow, 0, 2), rainRowNames, 3, GUILayout.Height(20f));
                DrawEditorHelpMarker("fm_help_rain_row");
                GUILayout.EndHorizontal();
                DrawEditorHelpBox("fm_help_rain_row");
                GUILayout.Label(I18n.Tr("fm_rain_alignment"));
                editorRainAlignNames[0] = I18n.Tr("fm_rain_align_left"); editorRainAlignNames[1] = I18n.Tr("fm_rain_align_center"); editorRainAlignNames[2] = I18n.Tr("fm_rain_align_right");
            string[] rainAlignments = editorRainAlignNames;
                int rainAlignment = KeyViewerUiTheme.SelectionGrid(Mathf.Clamp(first.RainAlignment, 0, 2), rainAlignments, 3);
                if (rainAlignment != first.RainAlignment)
                {
                    foreach (FmNode n in editorSelection) n.RainAlignment = rainAlignment;
                    EditorPropertyChanged();
                }
                if (rainRow >= 0 && rainRow <= 2 && rainRow != first.RainRow)
                {
                    foreach (FmNode n in editorSelection) n.RainRow = rainRow;
                    EditorPropertyChanged();
                }
                DrawEditorToggle(I18n.Tr("fm_rain"), first.RainEnabled, v => { foreach (FmNode n in editorSelection) n.RainEnabled = v; }, "fm_help_rain_enable");
                DrawEditorToggle(I18n.Tr("fm_rain_sprite_list"), first.UseRainSpriteList, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseRainSpriteList = v;
                    EditorRainPropertyChanged();
                }, "fm_help_rain_sprite_list");
                // Rain pre-blur (0 = follow the global level). Only IMAGE drops are affected: the
                // blurred sprite is baked once per (path, level) and cached across rebuilds, so
                // dragging this slider never re-decodes a texture. ClearActiveDrops makes the change
                // visible immediately instead of waiting for the current drops to expire.
                // 雨滴预模糊（0 = 跟随全局档位）。仅影响**贴图**雨滴：模糊结果按 (路径, 档位) 烘焙一次
                // 并跨重建缓存，故拖动本滑条不会重新解码贴图。清空在场雨滴让改动立刻可见，而不是等
                // 当前这批自然结束。
                GUILayout.BeginHorizontal();
                GUILayout.Label(I18n.Tr("fm_rain_blur_level"), EditorFieldLabelWidth);
                DrawEditorHelpMarker("fm_help_rain_blur_level");
                int blurLevel = first.RainBlurLevel;
                int newBlur = Mathf.RoundToInt(
                    KeyViewerUiTheme.HorizontalSlider(blurLevel, 0f, ProfileData.MaxRainBlurLevel));
                bool blurMixed = false;
                for (int i = 1; i < editorSelection.Count; i++)
                    if (editorSelection[i].RainBlurLevel != first.RainBlurLevel)
                    { blurMixed = true; break; }
                string blurText = TextInputField("fme_rbl_" + first.Id,
                    blurMixed ? "—" : newBlur.ToString(), GUILayout.Width(56f));
                if (int.TryParse(blurText.Replace("—", "").Trim(), out int parsedBlur))
                    newBlur = Mathf.Clamp(parsedBlur, 0, ProfileData.MaxRainBlurLevel);
                GUILayout.EndHorizontal();
                DrawEditorHelpBox("fm_help_rain_blur_level");
                if (newBlur != first.RainBlurLevel)
                {
                    foreach (FmNode n in editorSelection) n.RainBlurLevel = (byte)newBlur;
                    if (rainSystem != null && Keys != null) rainSystem.ClearActiveDrops(Keys);
                    EditorPropertyChanged();
                }
                if (first.UseRainSpriteList)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(I18n.Tr("fm_rain_sprite_count"), EditorFieldLabelWidth);
                    int spriteCount = first.RainSprites?.Count ?? 0;
                    string spriteCountText = TextInputField("fme_rsn_" + first.Id, spriteCount.ToString(), EditorFieldEditWidth);
                    int newSpriteCount = spriteCount;
                    if (int.TryParse(spriteCountText.Trim(), out int parsedSpriteCount))
                        newSpriteCount = Mathf.Clamp(parsedSpriteCount, 1, 64);
                    GUILayout.EndHorizontal();
                    if (newSpriteCount != spriteCount)
                    {
                        while (first.RainSprites.Count < newSpriteCount)
                            first.RainSprites.Add(new RainSpriteConfig());
                        if (first.RainSprites.Count > newSpriteCount)
                            first.RainSprites.RemoveRange(newSpriteCount, first.RainSprites.Count - newSpriteCount);
                        if (rainSystem != null && Keys != null) rainSystem.ClearActiveDrops(Keys);
                        EditorPropertyChanged();
                    }
                    if (first.RainSprites != null)
                    {
                        for (int spriteIndex = 0; spriteIndex < first.RainSprites.Count; spriteIndex++)
                        {
                            RainSpriteConfig sprite = first.RainSprites[spriteIndex];
                            if (sprite == null) first.RainSprites[spriteIndex] = sprite = new RainSpriteConfig();
                            string itemCtrl = "fme_rsp_" + first.Id + "_" + spriteIndex;
                            GUILayout.BeginHorizontal();
                            GUILayout.Label($"{I18n.Tr("fm_rain_sprite")} {spriteIndex + 1}", EditorFieldLabelWidth);
                            string newPath = TextInputField(itemCtrl, sprite.Path ?? "", GUILayout.MinWidth(120f));
                            GUILayout.EndHorizontal();
                            if (!string.Equals(newPath, sprite.Path ?? "", StringComparison.Ordinal))
                            {
                                foreach (FmNode n in editorSelection)
                                    GetOrAddRainSpriteSlot(n, spriteIndex).Path = newPath;
                                if (rainSystem != null && Keys != null) rainSystem.ClearActiveDrops(Keys);
                                EditorPropertyChanged();
                            }
                            GUILayout.BeginHorizontal();
                            GUILayout.Label(I18n.Tr("fm_rain_sprite_repeat"), EditorFieldLabelWidth);
                            string repeatText = TextInputField(itemCtrl + "_n", sprite.Count.ToString(), EditorFieldEditWidth);
                            int newRepeat = sprite.Count;
                            if (int.TryParse(repeatText.Trim(), out int parsedRepeat))
                                newRepeat = Mathf.Clamp(parsedRepeat, 1, 1000);
                            GUILayout.EndHorizontal();
                            if (newRepeat != sprite.Count)
                            {
                                foreach (FmNode n in editorSelection)
                                    GetOrAddRainSpriteSlot(n, spriteIndex).Count = newRepeat;
                                if (rainSystem != null && Keys != null) rainSystem.ClearActiveDrops(Keys);
                                EditorPropertyChanged();
                            }
                            GUILayout.BeginHorizontal();
                            GUILayout.Label(I18n.Tr("fm_rain_sprite_corner"), EditorFieldLabelWidth);
                            string cornerText = TextInputField(itemCtrl + "_c", FormatFloatForDisplayCached(itemCtrl + "_c", sprite.CornerRadius), EditorFieldEditWidth);
                            float newCorner = sprite.CornerRadius;
                            if (float.TryParse(cornerText.Replace("—", "").Trim(), out float parsedCorner) && IsFiniteFloat(parsedCorner))
                                newCorner = Mathf.Clamp(parsedCorner, 0f, 20f);
                            GUILayout.EndHorizontal();
                            if (Math.Abs(newCorner - sprite.CornerRadius) > 0.001f)
                            {
                                foreach (FmNode n in editorSelection)
                                    GetOrAddRainSpriteSlot(n, spriteIndex).CornerRadius = newCorner;
                                if (rainSystem != null && Keys != null) rainSystem.ClearActiveDrops(Keys);
                                EditorPropertyChanged();
                            }
                        }
                    }
                }
                // ===== Rain sprite transform (sprite-list drops only) / 雨滴贴图变换（仅贴图列表雨滴）=====
                // Scale / offset / rotation of the image inside the drop's trail rect, with
                // optional pressed values and an independent press/release easing pair — the
                // DOTween-style "from A to B" model used by every other eased rain channel.
                // Scale is shown in PERCENT (0 = natural size, same as 100); offsets in px,
                // rotation in degrees. / 贴图在轨迹矩形内的缩放/偏移/旋转，带可选按下值与
                // 独立的按压/松开缓动组——与其它缓动雨滴通道同一套 DOTween 式「从 A 到 B」模型。
                // 缩放按**百分比**显示（0 = 原始尺寸，与 100 等价）；偏移像素、旋转角度。
                DrawEditorToggle(I18n.Tr("fm_rain_sprite_transform"), first.UseRainSpriteTransform, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseRainSpriteTransform = v;
                    EditorRainPropertyChanged();
                }, "fm_help_rain_sprite_transform");
                if (first.UseRainSpriteTransform)
                {
                    DrawEditorFloatField(I18n.Tr("fm_rain_sprite_scale"), "fme_rsts_" + first.Id, n => n.RainSpriteScale * 100f, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteScale = Mathf.Clamp(v / 100f, 0f, 10f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_sprite_transform");
                    DrawEditorFloatField(I18n.Tr("fm_rain_sprite_offset_x"), "fme_rstox_" + first.Id, n => n.RainSpriteOffsetX, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteOffsetX = Mathf.Clamp(v, -200f, 200f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_sprite_transform");
                    DrawEditorFloatField(I18n.Tr("fm_rain_sprite_offset_y"), "fme_rstoy_" + first.Id, n => n.RainSpriteOffsetY, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteOffsetY = Mathf.Clamp(v, -200f, 200f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_sprite_transform");
                    DrawEditorFloatField(I18n.Tr("fm_rain_sprite_rotation"), "fme_rstr_" + first.Id, n => n.RainSpriteRotation, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteRotation = Mathf.Clamp(v, -180f, 180f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_sprite_transform");
                    // Pressed values are absolute; leave them equal to the idle values for "no
                    // press change". / 按下值为绝对值；与常态相同时即「按下无变化」。
                    DrawEditorFloatField(I18n.Tr("fm_rain_sprite_scale_pressed"), "fme_rstsp_" + first.Id, n => n.RainSpriteScalePressed * 100f, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteScalePressed = Mathf.Clamp(v / 100f, 0f, 10f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_sprite_transform");
                    DrawEditorFloatField(I18n.Tr("fm_rain_sprite_offset_xp"), "fme_rstoxp_" + first.Id, n => n.RainSpriteOffsetXPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteOffsetXPressed = Mathf.Clamp(v, -200f, 200f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_sprite_transform");
                    DrawEditorFloatField(I18n.Tr("fm_rain_sprite_offset_yp"), "fme_rstoyp_" + first.Id, n => n.RainSpriteOffsetYPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteOffsetYPressed = Mathf.Clamp(v, -200f, 200f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_sprite_transform");
                    DrawEditorFloatField(I18n.Tr("fm_rain_sprite_rotation_pressed"), "fme_rstrp_" + first.Id, n => n.RainSpriteRotationPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteRotationPressed = Mathf.Clamp(v, -180f, 180f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_sprite_transform");
                    DrawEditorEasingSelector("fme_ease_rstp_" + first.Id, first.RainSpriteEasePress, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteEasePress = v;
                    }, "fm_rain_ease_press");
                    DrawEditorFloatField(I18n.Tr("fm_rain_dur_press"), "fme_rstdp_" + first.Id, n => n.RainSpriteDurPress, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteDurPress = Mathf.Clamp(v, 0f, 2000f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_ease");
                    DrawEditorEasingSelector("fme_ease_rstr_" + first.Id, first.RainSpriteEaseRelease, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteEaseRelease = v;
                    }, "fm_rain_ease_release");
                    DrawEditorFloatField(I18n.Tr("fm_rain_dur_release"), "fme_rstdr_" + first.Id, n => n.RainSpriteDurRelease, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpriteDurRelease = Mathf.Clamp(v, 0f, 2000f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_ease");
                }
                GUILayout.Label(I18n.Tr("fm_rain_direction"));
                editorRainDirectionNames[0] = I18n.Tr("fm_rain_dir_up"); editorRainDirectionNames[1] = I18n.Tr("fm_rain_dir_down"); editorRainDirectionNames[2] = I18n.Tr("fm_rain_dir_left"); editorRainDirectionNames[3] = I18n.Tr("fm_rain_dir_right");
                string[] rainDirections = editorRainDirectionNames;
                int rainDirection = KeyViewerUiTheme.SelectionGrid(Mathf.Clamp(first.RainDirection, 0, 3), rainDirections, 4, GUILayout.Height(20f));
                if (rainDirection >= 0 && rainDirection <= 3 && rainDirection != first.RainDirection)
                {
                    foreach (FmNode n in editorSelection) n.RainDirection = rainDirection;
                    if (rainSystem != null && Keys != null) rainSystem.ClearActiveDrops(Keys);
                    EditorPropertyChanged();
                }
                DrawEditorFloatField(I18n.Tr("rain_width"), "fme_rw_" + first.Id, n => n.RainWidth, v =>
                {
                    foreach (FmNode n in editorSelection) n.RainWidth = Mathf.Max(0f, v);
                    EditorPropertyChanged();
                }, "fm_help_rain_params");
                DrawEditorFloatField(I18n.Tr("rain_height"), "fme_rh_" + first.Id, n => n.RainHeight, v =>
                {
                    foreach (FmNode n in editorSelection) n.RainHeight = Mathf.Max(0f, v);
                    EditorPropertyChanged();
                }, "fm_help_rain_params");
                DrawEditorFloatField(I18n.Tr("rain_speed"), "fme_rs_" + first.Id, n => n.RainSpeed, v =>
                {
                    foreach (FmNode n in editorSelection) n.RainSpeed = Mathf.Max(0f, v);
                    EditorPropertyChanged();
                }, "fm_help_rain_params");
                DrawEditorToggle(I18n.Tr("fm_rain_press_params_custom"), first.UseRainPressParams, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseRainPressParams = v;
                        if (v)
                        {
                            n.RainWidthPressed = n.RainWidth;
                            n.RainHeightPressed = n.RainHeight;
                            n.RainSpeedPressed = n.RainSpeed;
                        }
                    }
                }, "fm_help_rain_press_params");
                if (first.UseRainPressParams)
                {
                    DrawEditorFloatField(I18n.Tr("rain_width_pressed"), "fme_rwp_" + first.Id, n => n.RainWidthPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainWidthPressed = Mathf.Max(0f, v);
                        EditorPropertyChanged();
                    }, "fm_help_rain_press_params");
                    DrawEditorFloatField(I18n.Tr("rain_height_pressed"), "fme_rhp_" + first.Id, n => n.RainHeightPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainHeightPressed = Mathf.Max(0f, v);
                        EditorPropertyChanged();
                    }, "fm_help_rain_press_params");
                    DrawEditorFloatField(I18n.Tr("rain_speed_pressed"), "fme_rsp_" + first.Id, n => n.RainSpeedPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpeedPressed = Mathf.Max(0f, v);
                        EditorPropertyChanged();
                    }, "fm_help_rain_press_params");
                    // Per-parameter, per-direction easing (DOTween-style). Each of width/height/
                    // speed tweens from its released value to the pressed one with its OWN press
                    // curve while held, and back with its own release curve. Empty name / zero
                    // duration = the old instant switch, so existing nodes are unaffected.
                    // / 逐参数、逐方向的缓动（DOTween 式）。宽度/高度/速度各自以自己的按压曲线从
                    // 常态值过渡到按下值，松开时以自己的松开曲线返回。缓动名为空 / 时长为 0 = 旧版
                    // 即时切换，故现有节点行为不变。
                    GUILayout.Label("<i>" + I18n.Tr("rain_width") + "</i>");
                    DrawEditorEasingSelector("fme_ease_rwp_" + first.Id, first.RainWidthEasePress, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainWidthEasePress = v;
                    }, "fm_rain_ease_press");
                    DrawEditorFloatField(I18n.Tr("fm_rain_dur_press"), "fme_rwdp_" + first.Id, n => n.RainWidthDurPress, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainWidthDurPress = Mathf.Clamp(v, 0f, 2000f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_ease");
                    DrawEditorEasingSelector("fme_ease_rwr_" + first.Id, first.RainWidthEaseRelease, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainWidthEaseRelease = v;
                    }, "fm_rain_ease_release");
                    DrawEditorFloatField(I18n.Tr("fm_rain_dur_release"), "fme_rwdr_" + first.Id, n => n.RainWidthDurRelease, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainWidthDurRelease = Mathf.Clamp(v, 0f, 2000f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_ease");
                    GUILayout.Label("<i>" + I18n.Tr("rain_height") + "</i>");
                    DrawEditorEasingSelector("fme_ease_rhp_" + first.Id, first.RainHeightEasePress, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainHeightEasePress = v;
                    }, "fm_rain_ease_press");
                    DrawEditorFloatField(I18n.Tr("fm_rain_dur_press"), "fme_rhdp_" + first.Id, n => n.RainHeightDurPress, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainHeightDurPress = Mathf.Clamp(v, 0f, 2000f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_ease");
                    DrawEditorEasingSelector("fme_ease_rhr_" + first.Id, first.RainHeightEaseRelease, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainHeightEaseRelease = v;
                    }, "fm_rain_ease_release");
                    DrawEditorFloatField(I18n.Tr("fm_rain_dur_release"), "fme_rhdr_" + first.Id, n => n.RainHeightDurRelease, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainHeightDurRelease = Mathf.Clamp(v, 0f, 2000f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_ease");
                    GUILayout.Label("<i>" + I18n.Tr("rain_speed") + "</i>");
                    DrawEditorEasingSelector("fme_ease_rsp_" + first.Id, first.RainSpeedEasePress, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpeedEasePress = v;
                    }, "fm_rain_ease_press");
                    DrawEditorFloatField(I18n.Tr("fm_rain_dur_press"), "fme_rsdp_" + first.Id, n => n.RainSpeedDurPress, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpeedDurPress = Mathf.Clamp(v, 0f, 2000f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_ease");
                    DrawEditorEasingSelector("fme_ease_rsr_" + first.Id, first.RainSpeedEaseRelease, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpeedEaseRelease = v;
                    }, "fm_rain_ease_release");
                    DrawEditorFloatField(I18n.Tr("fm_rain_dur_release"), "fme_rsdr_" + first.Id, n => n.RainSpeedDurRelease, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainSpeedDurRelease = Mathf.Clamp(v, 0f, 2000f);
                        EditorRainPropertyChanged();
                    }, "fm_help_rain_ease");
                }
                DrawEditorToggle(I18n.Tr("fm_use_custom_rain_color"), first.UseCustomRainColor, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseCustomRainColor = v;
                }, "fm_help_rain_color");
                if (first.UseCustomRainColor)
                {
                    // Two-color rain: separate top/bottom ends. /
                    // 雨滴双色：顶/底两端独立取色。
                    Color rowColor = rainSystem.GetRainColor(CustomRainRowByte(first));
                    DrawEditorColorField(I18n.Tr("fm_rain_color_top"), first.RainColorTop, rowColor, arr => { foreach (FmNode n in editorSelection) n.RainColorTop = arr; });
                    DrawEditorColorField(I18n.Tr("fm_rain_color_bottom"), first.RainColorBottom, rowColor, arr => { foreach (FmNode n in editorSelection) n.RainColorBottom = arr; });
                    DrawEditorToggle(I18n.Tr("fm_rain_color_pressed_override"), first.UseRainColorPressed, v =>
                    {
                        foreach (FmNode n in editorSelection)
                        {
                            n.UseRainColorPressed = v;
                            if (v)
                            {
                                n.RainColorTopPressed = n.RainColorTop;
                                n.RainColorBottomPressed = n.RainColorBottom;
                            }
                        }
                    }, "fm_help_rain_color");
                    if (first.UseRainColorPressed)
                    {
                        DrawEditorColorField(I18n.Tr("fm_rain_color_top_pressed"), first.RainColorTopPressed, rowColor, arr => { foreach (FmNode n in editorSelection) n.RainColorTopPressed = arr; });
                        DrawEditorColorField(I18n.Tr("fm_rain_color_bottom_pressed"), first.RainColorBottomPressed, rowColor, arr => { foreach (FmNode n in editorSelection) n.RainColorBottomPressed = arr; });
                        // Same DOTween-style pair for the COLOUR channel: the pressed colour
                        // eases in/out with its own curves, independent of geometry. / 颜色通道
                        // 的同款 DOTween 式缓动组：按下颜色以独立曲线进出，与几何互不影响。
                        DrawEditorEasingSelector("fme_ease_rcp_" + first.Id, first.RainColorEasePress, v =>
                        {
                            foreach (FmNode n in editorSelection) n.RainColorEasePress = v;
                        }, "fm_rain_ease_press");
                        DrawEditorFloatField(I18n.Tr("fm_rain_dur_press"), "fme_rcdp_" + first.Id, n => n.RainColorDurPress, v =>
                        {
                            foreach (FmNode n in editorSelection) n.RainColorDurPress = Mathf.Clamp(v, 0f, 2000f);
                            EditorRainPropertyChanged();
                        }, "fm_help_rain_ease");
                        DrawEditorEasingSelector("fme_ease_rcr_" + first.Id, first.RainColorEaseRelease, v =>
                        {
                            foreach (FmNode n in editorSelection) n.RainColorEaseRelease = v;
                        }, "fm_rain_ease_release");
                        DrawEditorFloatField(I18n.Tr("fm_rain_dur_release"), "fme_rcdr_" + first.Id, n => n.RainColorDurRelease, v =>
                        {
                            foreach (FmNode n in editorSelection) n.RainColorDurRelease = Mathf.Clamp(v, 0f, 2000f);
                            EditorRainPropertyChanged();
                        }, "fm_help_rain_ease");
                    }
                }
                DrawEditorFloatField(I18n.Tr("fm_rain_offset_x"), "fme_rox_" + first.Id, n => n.RainOffsetX, v =>
                {
                    foreach (FmNode n in editorSelection) n.RainOffsetX = Mathf.Clamp(v, -2000f, 2000f);
                    EditorPropertyChanged();
                }, "fm_help_rain_params");
                DrawEditorFloatField(I18n.Tr("fm_rain_offset_y"), "fme_roy_" + first.Id, n => n.RainOffsetY, v =>
                {
                    foreach (FmNode n in editorSelection) n.RainOffsetY = Mathf.Clamp(v, -2000f, 2000f);
                    EditorPropertyChanged();
                }, "fm_help_rain_params");
                DrawEditorToggle(I18n.Tr("fm_rain_entry_custom"), first.UseCustomRainEntryFade, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        if (v && !n.UseCustomRainEntryFade) n.TrailEntryFadePx = Settings.Data.RainEntryFadePx;
                        n.UseCustomRainEntryFade = v;
                    }
                    EditorRainEntryPropertyChanged();
                }, "fm_help_rain_entry");
                if (first.UseCustomRainEntryFade)
                    DrawEditorFloatField(I18n.Tr("rain_entry_fade"), "fme_tefp_" + first.Id, n => n.TrailEntryFadePx, v =>
                    {
                        foreach (FmNode n in editorSelection) n.TrailEntryFadePx = Mathf.Clamp(v, 0f, 500f);
                        EditorRainEntryPropertyChanged();
                    }, "fm_help_rain_entry");
                // Per-node trail-top fade + release fade (the Rain tab's 顶部渐隐/松开淡出 sunk
                // to the node). / 节点级顶部渐隐与松开淡出（雨线页对应设置下沉到节点）。
                DrawEditorToggle(I18n.Tr("fm_rain_fade_custom"), first.UseCustomRainFade, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseCustomRainFade = v;
                        if (v) SeedRainFadeFromGlobals(n);
                    }
                }, "fm_help_rain_fade");
                if (first.UseCustomRainFade)
                {
                    DrawEditorToggle(I18n.Tr("rain_gradient"), first.TrailFadeEnabled, v => { foreach (FmNode n in editorSelection) n.TrailFadeEnabled = v; }, "fm_help_rain_fade");
                    DrawEditorFloatField(I18n.Tr("gradient_percent"), "fme_tfp_" + first.Id, n => n.TrailFadePx, v =>
                    {
                        foreach (FmNode n in editorSelection) n.TrailFadePx = Mathf.Clamp(v, 0f, 500f);
                        EditorPropertyChanged();
                    }, "fm_help_rain_fade");
                    DrawEditorToggle(I18n.Tr("rain_fade"), first.ReleaseFadeEnabled, v => { foreach (FmNode n in editorSelection) n.ReleaseFadeEnabled = v; }, "fm_help_rain_fade");
                    DrawEditorFloatField(I18n.Tr("fade_duration"), "fme_rfd_" + first.Id, n => n.ReleaseFadeDuration, v =>
                    {
                        foreach (FmNode n in editorSelection) n.ReleaseFadeDuration = Mathf.Clamp(v, 0f, 5f);
                        EditorPropertyChanged();
                    }, "fm_help_rain_fade");
                }
                // Per-node shadow/outline overrides (the Rain tab's shadow/outline rows sunk to
                // the node; off → follow the selected row). / 节点级阴影/描边覆盖（雨线页的
                // 阴影/描边设置下沉到节点；关闭 → 跟随所选排）。
                DrawEditorToggle(I18n.Tr("fm_rain_shadow_custom"), first.UseCustomRainShadow, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseCustomRainShadow = v;
                        // Seed from the node's row so enabling takes over the CURRENT look — the
                        // unseeded state mixed node-default enable/offsets with row colors, which
                        // read as "the shadow ignores the per-node setting". / 从节点所在排做种子，
                        // 开启即接管当前外观——未做种子时节点默认开关/偏移与排颜色混搭，看起来
                        // 就是"阴影无视节点设置"。
                        if (v) SeedRainShadowFromRow(n);
                    }
                }, "fm_help_rain_shadow");
                if (first.UseCustomRainShadow)
                {
                    DrawEditorToggle(I18n.Tr("rain_shadow"), first.RainShadowEnabled, v => { foreach (FmNode n in editorSelection) n.RainShadowEnabled = v; }, "fm_help_rain_shadow");
                    DrawEditorColorField(I18n.Tr("rain_shadow_color"), first.RainShadowColor, new Color(0f, 0f, 0f, 0.35f), arr => { foreach (FmNode n in editorSelection) n.RainShadowColor = arr; });
                    DrawEditorFloatField("X", "fme_rshx_" + first.Id, n => n.RainShadowOffsetX, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainShadowOffsetX = Mathf.Clamp(v, -50f, 50f);
                        EditorPropertyChanged();
                    }, "fm_help_rain_shadow");
                    DrawEditorFloatField("Y", "fme_rshy_" + first.Id, n => n.RainShadowOffsetY, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainShadowOffsetY = Mathf.Clamp(v, -50f, 50f);
                        EditorPropertyChanged();
                    }, "fm_help_rain_shadow");
                }
                DrawEditorToggle(I18n.Tr("fm_rain_outline_custom"), first.UseCustomRainOutline, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseCustomRainOutline = v;
                        if (v) SeedRainOutlineFromRow(n);
                    }
                }, "fm_help_rain_outline");
                if (first.UseCustomRainOutline)
                {
                    DrawEditorToggle(I18n.Tr("rain_outline"), first.RainOutlineEnabled, v => { foreach (FmNode n in editorSelection) n.RainOutlineEnabled = v; }, "fm_help_rain_outline");
                    DrawEditorColorField(I18n.Tr("rain_outline_color"), first.RainOutlineColor, new Color(1f, 1f, 1f, 0.5f), arr => { foreach (FmNode n in editorSelection) n.RainOutlineColor = arr; });
                    DrawEditorFloatField(I18n.Tr("rain_outline_width"), "fme_row_" + first.Id, n => n.RainOutlineWidth, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainOutlineWidth = Mathf.Clamp(v, 0f, 50f);
                        EditorPropertyChanged();
                    }, "fm_help_rain_outline");
                }
                DrawEditorToggle(I18n.Tr("fm_rain_corner_custom"), first.UseCustomRainCornerRadius, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseCustomRainCornerRadius = v;
                        if (v) n.RainCornerRadius = Settings.Data.RainOutlineCornerRadius;
                    }
                }, "fm_help_rain_corner");
                if (first.UseCustomRainCornerRadius)
                {
                    DrawEditorFloatField(I18n.Tr("fm_rain_corner_radius"), "fme_rcr_" + first.Id, n => n.RainCornerRadius, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainCornerRadius = Mathf.Clamp(v, 0f, 20f);
                        // Notify, or the edit is neither saved nor re-rendered — the sibling fields
                        // around every one of these already do. See DrawEditorFloatField. /
                        // 通知，否则改动既不入栈存盘也不重绘——这几处周边的同类字段本来就都会。
                        // 见 DrawEditorFloatField。
                        EditorPropertyChanged();
                    }, "fm_help_rain_corner");
                }
                DrawEditorToggle(I18n.Tr("fm_rain_border_sides_custom"), first.UseCustomRainBorderSides, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseCustomRainBorderSides = v;
                }, "fm_help_rain_border_sides");
                if (first.UseCustomRainBorderSides)
                {
                    GUILayout.Label(I18n.Tr("rain_outline_sides"));
                    editorBorderSideNames[0] = I18n.Tr("rain_side_all"); editorBorderSideNames[1] = I18n.Tr("rain_side_vertical"); editorBorderSideNames[2] = I18n.Tr("rain_side_horizontal");
            string[] sides = editorBorderSideNames;
                    int selectedSides = KeyViewerUiTheme.SelectionGrid(Mathf.Clamp(first.RainBorderSides, 0, 2), sides, 3);
                    if (selectedSides != first.RainBorderSides)
                    {
                        foreach (FmNode n in editorSelection) n.RainBorderSides = selectedSides;
                        EditorPropertyChanged();
                    }
                }
                DrawEditorToggle(I18n.Tr("fm_rain_dotted_custom"), first.UseCustomRainDotted, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseCustomRainDotted = v;
                        if (v)
                        {
                            n.RainDotLength = Settings.Data.RainDotLength;
                            n.RainGapLength = Settings.Data.RainGapLength;
                        }
                    }
                }, "fm_help_rain_dotted");
                if (first.UseCustomRainDotted)
                {
                    DrawEditorFloatField(I18n.Tr("fm_rain_dot_length"), "fme_rdl_" + first.Id, n => n.RainDotLength, v =>
                    {
                        // 0 = dotted OFF for this node (the only way to keep the global toggle on
                        // everywhere else). / 0 = 该节点关闭点状（全局仍可为其它节点开启）。
                        foreach (FmNode n in editorSelection) n.RainDotLength = Mathf.Clamp(v, 0f, 100f);
                        // Notify, or the edit is neither saved nor re-rendered — the sibling fields
                        // around every one of these already do. See DrawEditorFloatField. /
                        // 通知，否则改动既不入栈存盘也不重绘——这几处周边的同类字段本来就都会。
                        // 见 DrawEditorFloatField。
                        EditorPropertyChanged();
                    }, "fm_help_rain_dotted");
                    DrawEditorFloatField(I18n.Tr("fm_rain_gap_length"), "fme_rgl_" + first.Id, n => n.RainGapLength, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainGapLength = Mathf.Clamp(v, 0f, 100f);
                        // Notify, or the edit is neither saved nor re-rendered — the sibling fields
                        // around every one of these already do. See DrawEditorFloatField. /
                        // 通知，否则改动既不入栈存盘也不重绘——这几处周边的同类字段本来就都会。
                        // 见 DrawEditorFloatField。
                        EditorPropertyChanged();
                    }, "fm_help_rain_dotted");
                }
                DrawEditorToggle(I18n.Tr("fm_rain_glow_custom"), first.UseCustomRainGlow, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseCustomRainGlow = v;
                        if (v) SeedRainGlowFromGlobals(n);
                    }
                }, "fm_help_rain_glow");
                if (first.UseCustomRainGlow)
                {
                    DrawEditorToggle(I18n.Tr("fm_rain_glow"), first.RainGlowEnabled, v => { foreach (FmNode n in editorSelection) n.RainGlowEnabled = v; }, "fm_help_rain_glow");
                    DrawEditorToggle(I18n.Tr("fm_rain_glow_follow_body"), first.RainGlowFollowBody, v => { foreach (FmNode n in editorSelection) n.RainGlowFollowBody = v; });
                    if (!first.RainGlowFollowBody)
                    {
                        DrawEditorColorField(I18n.Tr("fm_rain_glow_color"), first.RainGlowColor, Color.white, arr => { foreach (FmNode n in editorSelection) n.RainGlowColor = arr; });
                        if (first.RainGlowColorTop != null)
                            DrawEditorColorField(I18n.Tr("fm_rain_glow_top_color"), first.RainGlowColorTop, Color.white,
                                arr => { foreach (FmNode n in editorSelection) n.RainGlowColorTop = arr; });
                    }
                    DrawEditorFloatField(I18n.Tr("fm_rain_glow_range"), "fme_rgr_" + first.Id, n => n.RainGlowRange, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainGlowRange = Mathf.Clamp(v, 0f, 50f);
                        EditorPropertyChanged();
                    }, "fm_help_rain_glow");
                    DrawEditorPercentField(I18n.Tr("fm_rain_glow_opacity"), "fme_rgo_" + first.Id, n => n.RainGlowOpacity, v =>
                    {
                        foreach (FmNode n in editorSelection) n.RainGlowOpacity = Mathf.Clamp01(v);
                        EditorPropertyChanged();
                    }, "fm_help_rain_glow");
                }
                // Per-node GHOST rain shadow/outline — only meaningful with a ghost key bound. /
                // 节点级鬼雨阴影/描边——仅在绑定了鬼键时有意义。
                if (!string.IsNullOrWhiteSpace(first.GhostKey))
                {
                    DrawEditorToggle(I18n.Tr("fm_ghost_rain_params_custom"), first.UseCustomGhostRainParams, v =>
                    {
                        foreach (FmNode n in editorSelection)
                        {
                            n.UseCustomGhostRainParams = v;
                            if (v) SeedGhostRainParams(n);
                        }
                    }, "fm_help_ghost_rain");
                    if (first.UseCustomGhostRainParams)
                    {
                        DrawEditorFloatField(I18n.Tr("rain_width"), "fme_grw_" + first.Id, n => n.GhostRainWidth, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainWidth = Mathf.Max(0f, v);
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain");
                        DrawEditorFloatField(I18n.Tr("rain_height"), "fme_grh_" + first.Id, n => n.GhostRainHeight, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainHeight = Mathf.Max(0f, v);
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain");
                        DrawEditorFloatField(I18n.Tr("rain_speed"), "fme_grs_" + first.Id, n => n.GhostRainSpeed, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainSpeed = Mathf.Max(0f, v);
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain");
                        DrawEditorFloatField(I18n.Tr("fm_rain_offset_x"), "fme_grox_" + first.Id, n => n.GhostRainOffsetX, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainOffsetX = Mathf.Clamp(v, -2000f, 2000f);
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain");
                        DrawEditorFloatField(I18n.Tr("fm_rain_offset_y"), "fme_groy_" + first.Id, n => n.GhostRainOffsetY, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainOffsetY = Mathf.Clamp(v, -2000f, 2000f);
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain");
                    }
                    DrawEditorToggle(I18n.Tr("fm_ghost_rain_shadow_custom"), first.UseCustomGhostRainShadow, v =>
                    {
                        foreach (FmNode n in editorSelection)
                        {
                            n.UseCustomGhostRainShadow = v;
                            if (v) SeedGhostRainShadowFromRow(n);
                        }
                    }, "fm_help_ghost_rain");
                    if (first.UseCustomGhostRainShadow)
                    {
                        DrawEditorToggle(I18n.Tr("rain_shadow"), first.GhostRainShadowEnabled, v => { foreach (FmNode n in editorSelection) n.GhostRainShadowEnabled = v; }, "fm_help_ghost_rain");
                        DrawEditorColorField(I18n.Tr("rain_shadow_color"), first.GhostRainShadowColor, new Color(0f, 0f, 0f, 0.35f), arr => { foreach (FmNode n in editorSelection) n.GhostRainShadowColor = arr; });
                        DrawEditorFloatField("X", "fme_grshx_" + first.Id, n => n.GhostRainShadowOffsetX, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainShadowOffsetX = Mathf.Clamp(v, -50f, 50f);
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain");
                        DrawEditorFloatField("Y", "fme_grshy_" + first.Id, n => n.GhostRainShadowOffsetY, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainShadowOffsetY = Mathf.Clamp(v, -50f, 50f);
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain");
                    }
                    DrawEditorToggle(I18n.Tr("fm_ghost_rain_outline_custom"), first.UseCustomGhostRainOutline, v =>
                    {
                        foreach (FmNode n in editorSelection)
                        {
                            n.UseCustomGhostRainOutline = v;
                            if (v) SeedGhostRainOutlineFromRow(n);
                        }
                    }, "fm_help_ghost_rain");
                    if (first.UseCustomGhostRainOutline)
                    {
                        DrawEditorToggle(I18n.Tr("rain_outline"), first.GhostRainOutlineEnabled, v => { foreach (FmNode n in editorSelection) n.GhostRainOutlineEnabled = v; }, "fm_help_ghost_rain");
                        DrawEditorColorField(I18n.Tr("rain_outline_color"), first.GhostRainOutlineColor, new Color(1f, 1f, 1f, 0.5f), arr => { foreach (FmNode n in editorSelection) n.GhostRainOutlineColor = arr; });
                        DrawEditorFloatField(I18n.Tr("rain_outline_width"), "fme_grow_" + first.Id, n => n.GhostRainOutlineWidth, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainOutlineWidth = Mathf.Clamp(v, 0f, 50f);
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain");
                    }
                    DrawEditorToggle(I18n.Tr("fm_ghost_rain_corner_custom"), first.UseCustomGhostRainCornerRadius, v =>
                    {
                        foreach (FmNode n in editorSelection)
                        {
                            n.UseCustomGhostRainCornerRadius = v;
                            if (v) n.GhostRainCornerRadius = Settings.Data.RainOutlineCornerRadius;
                        }
                    }, "fm_help_ghost_rain_corner");
                    if (first.UseCustomGhostRainCornerRadius)
                    {
                        DrawEditorFloatField(I18n.Tr("fm_ghost_rain_corner_radius"), "fme_gcr_" + first.Id, n => n.GhostRainCornerRadius, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainCornerRadius = Mathf.Clamp(v, 0f, 20f);
                            // Notify, or the edit is neither saved nor re-rendered — the sibling fields
                            // around every one of these already do. See DrawEditorFloatField. /
                            // 通知，否则改动既不入栈存盘也不重绘——这几处周边的同类字段本来就都会。
                            // 见 DrawEditorFloatField。
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain_corner");
                    }
                    DrawEditorToggle(I18n.Tr("fm_ghost_rain_border_sides_custom"), first.UseCustomGhostRainBorderSides, v =>
                    {
                        foreach (FmNode n in editorSelection) n.UseCustomGhostRainBorderSides = v;
                    }, "fm_help_ghost_rain_border_sides");
                    if (first.UseCustomGhostRainBorderSides)
                    {
                        GUILayout.Label(I18n.Tr("rain_outline_sides"));
                        editorGhostSideNames[0] = I18n.Tr("rain_side_all"); editorGhostSideNames[1] = I18n.Tr("rain_side_vertical"); editorGhostSideNames[2] = I18n.Tr("rain_side_horizontal");
            string[] ghostSides = editorGhostSideNames;
                        int ghostSelected = KeyViewerUiTheme.SelectionGrid(Mathf.Clamp(first.GhostRainBorderSides, 0, 2), ghostSides, 3);
                        if (ghostSelected != first.GhostRainBorderSides)
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainBorderSides = ghostSelected;
                            EditorPropertyChanged();
                        }
                    }
                    DrawEditorToggle(I18n.Tr("fm_ghost_rain_dotted_custom"), first.UseCustomGhostRainDotted, v =>
                    {
                        foreach (FmNode n in editorSelection)
                        {
                            n.UseCustomGhostRainDotted = v;
                            if (v)
                            {
                                n.GhostRainDotLength = Settings.Data.RainDotLength;
                                n.GhostRainGapLength = Settings.Data.RainGapLength;
                            }
                        }
                    }, "fm_help_ghost_rain_dotted");
                    if (first.UseCustomGhostRainDotted)
                    {
                        DrawEditorFloatField(I18n.Tr("fm_ghost_rain_dot_length"), "fme_gdl_" + first.Id, n => n.GhostRainDotLength, v =>
                        {
                            // 0 = dotted ghost rain OFF for this node. / 0 = 该节点关闭点状鬼雨。
                            foreach (FmNode n in editorSelection) n.GhostRainDotLength = Mathf.Clamp(v, 0f, 100f);
                            // Notify, or the edit is neither saved nor re-rendered — the sibling fields
                            // around every one of these already do. See DrawEditorFloatField. /
                            // 通知，否则改动既不入栈存盘也不重绘——这几处周边的同类字段本来就都会。
                            // 见 DrawEditorFloatField。
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain_dotted");
                        DrawEditorFloatField(I18n.Tr("fm_ghost_rain_gap_length"), "fme_ggl_" + first.Id, n => n.GhostRainGapLength, v =>
                        {
                            foreach (FmNode n in editorSelection) n.GhostRainGapLength = Mathf.Clamp(v, 0f, 100f);
                            // Notify, or the edit is neither saved nor re-rendered — the sibling fields
                            // around every one of these already do. See DrawEditorFloatField. /
                            // 通知，否则改动既不入栈存盘也不重绘——这几处周边的同类字段本来就都会。
                            // 见 DrawEditorFloatField。
                            EditorPropertyChanged();
                        }, "fm_help_ghost_rain_dotted");
                    }
                }
                // Per-node press scale (the Display tab's press animation per key). /
                // 节点级按压缩放（显示页的按压缩放，按按键配置）。
                DrawEditorToggle(I18n.Tr("fm_press_anim"), first.PressAnimEnabled, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressAnimEnabled = v;
                }, "fm_help_press_anim");
                if (first.PressAnimEnabled)
                {
                    DrawEditorToggle(I18n.Tr("fm_press_anim_custom"), first.UseCustomPressAnim, v =>
                    {
                        foreach (FmNode n in editorSelection) n.UseCustomPressAnim = v;
                    }, "fm_help_press_anim");
                    if (first.UseCustomPressAnim)
                        DrawEditorFloatField(I18n.Tr("fm_press_anim_scale"), "fme_pas_" + first.Id, n => n.PressAnimScale, v =>
                        {
                            foreach (FmNode n in editorSelection) n.PressAnimScale = Mathf.Clamp(v, 0.3f, 2f);
                            EditorPropertyChanged();
                        }, "fm_help_press_anim");
                }
                // Counter bounce . / 计数器弹跳（计数器弹跳动画）。
                DrawEditorToggle(I18n.Tr("fm_counter_anim"), first.CounterAnimEnabled, v =>
                {
                    foreach (FmNode n in editorSelection) n.CounterAnimEnabled = v;
                }, "fm_help_counter_anim");
                if (first.CounterAnimEnabled)
                {
                    DrawEditorFloatField(I18n.Tr("fm_anim_scale"), "fme_ascale_" + first.Id, n => n.CounterAnimScale, v =>
                    {
                        foreach (FmNode n in editorSelection) n.CounterAnimScale = Mathf.Clamp(v, 1f, 2f);
                        EditorPropertyChanged();
                    }, "fm_help_counter_anim");
                    DrawEditorFloatField(I18n.Tr("fm_anim_duration"), "fme_adur_" + first.Id, n => n.CounterAnimDurationMs, v =>
                    {
                        foreach (FmNode n in editorSelection) n.CounterAnimDurationMs = Mathf.Clamp(v, 100f, 5000f);
                        EditorPropertyChanged();
                    }, "fm_help_counter_anim");
                }
            }
            // Editor-only: the running game has no concept of "this node cannot be selected in the
            // editor", so this must not tear the overlay down and rebuild it. The `after` argument
            // is what makes that stick — the default path would still rebuild.
            // It must still persist, though: this was wired to EditorNothing, a deliberate no-op, so
            // the toggle neither pushed history nor saved, and "cannot be selected" silently reverted
            // on the next launch. EditorOnlyChanged is exactly this case — history and disk, no
            // rebuild — and had no call site at all until now.
            // 纯编辑器语义：运行中的游戏没有"此节点在编辑器里不可选中"的概念，不应为此拆掉重建
            // 整层覆盖层。正是 `after` 参数让这一点生效——默认路径仍会重建。
            // 但它**仍须落盘**：此前接的是 EditorNothing（刻意的空实现），于是该开关既不压历史也
            // 不保存，「不可选中」在下次启动时静默还原。EditorOnlyChanged 正是这一情形——压历史、
            // 落盘、不重建——而此前它一个调用点都没有。
            DrawEditorToggle(I18n.Tr("fm_unselectable"), first.Unselectable, v =>
            {
                foreach (FmNode n in editorSelection) n.Unselectable = v;
            }, null, EditorOnlyChanged);
            DrawEditorToggle(I18n.Tr("fm_hidden"), first.Hidden, v => { foreach (FmNode n in editorSelection) n.Hidden = v; });
            DrawEditorFontSize(first);
            if (first.NodeType != 3 || !string.IsNullOrWhiteSpace(first.KeyBind))
                DrawEditorCountTextSection(first);
            DrawEditorToggle(I18n.Tr("fm_hide_label"), first.HideLabel, v => { foreach (FmNode n in editorSelection) n.HideLabel = v; });
            DrawEditorToggle(I18n.Tr("fm_hide_label_while_pressed"), first.HideLabelWhilePressed, v => { foreach (FmNode n in editorSelection) n.HideLabelWhilePressed = v; });
            DrawEditorFloatField(I18n.Tr("fm_label_offset_x"), "fme_lox_" + first.Id, n => n.LabelOffsetX, v =>
            {
                foreach (FmNode n in editorSelection) n.LabelOffsetX = Mathf.Clamp(v, -200f, 200f);
                EditorPropertyChanged();
            });
            DrawEditorFloatField(I18n.Tr("fm_label_offset_y"), "fme_loy_" + first.Id, n => n.LabelOffsetY, v =>
            {
                foreach (FmNode n in editorSelection) n.LabelOffsetY = Mathf.Clamp(v, -200f, 200f);
                EditorPropertyChanged();
            });
            DrawEditorFloatField(I18n.Tr("fm_label_rotation"), "fme_lrot_" + first.Id, n => n.LabelRotation, v =>
            {
                foreach (FmNode n in editorSelection) n.LabelRotation = Mathf.Clamp(v, -180f, 180f);
                EditorPropertyChanged();
            });
            DrawEditorFloatField(I18n.Tr("fm_label_scale"), "fme_lscale_" + first.Id, n => n.LabelScale, v =>
            {
                foreach (FmNode n in editorSelection) n.LabelScale = Mathf.Clamp(v, 0.5f, 2f);
                EditorPropertyChanged();
            });
            DrawEditorToggle(I18n.Tr("fm_pressed_label_scale_custom"), first.UsePressedLabelScale, v =>
            {
                foreach (FmNode n in editorSelection)
                {
                    n.UsePressedLabelScale = v;
                    if (v) n.PressedLabelScale = n.LabelScale;
                }
                EditorPropertyChanged();
            });
            if (first.UsePressedLabelScale)
                DrawEditorFloatField(I18n.Tr("fm_pressed_label_scale"), "fme_pls_" + first.Id, n => n.PressedLabelScale, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedLabelScale = Mathf.Clamp(v, 0.5f, 2f);
                    EditorPropertyChanged();
                });
            DrawEditorToggle(I18n.Tr("fm_pressed_label_rotation_custom"), first.UsePressedLabelRotation, v =>
            {
                foreach (FmNode n in editorSelection)
                {
                    n.UsePressedLabelRotation = v;
                    if (v) n.PressedLabelRotation = n.LabelRotation;
                }
                EditorPropertyChanged();
            });
            if (first.UsePressedLabelRotation)
                DrawEditorFloatField(I18n.Tr("fm_pressed_label_rotation"), "fme_plr_" + first.Id, n => n.PressedLabelRotation, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedLabelRotation = Mathf.Clamp(v, -180f, 180f);
                    EditorPropertyChanged();
                });
            DrawEditorToggle(I18n.Tr("fm_pressed_label_offset_custom"), first.UsePressedLabelOffset, v =>
            {
                foreach (FmNode n in editorSelection) n.UsePressedLabelOffset = v;
                EditorPropertyChanged();
            });
            if (first.UsePressedLabelOffset)
            {
                DrawEditorFloatField(I18n.Tr("fm_pressed_label_offset_x"), "fme_plox_" + first.Id, n => n.PressedLabelOffsetX, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedLabelOffsetX = Mathf.Clamp(v, -200f, 200f);
                    EditorPropertyChanged();
                });
                DrawEditorFloatField(I18n.Tr("fm_pressed_label_offset_y"), "fme_ploy_" + first.Id, n => n.PressedLabelOffsetY, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedLabelOffsetY = Mathf.Clamp(v, -200f, 200f);
                    EditorPropertyChanged();
                });
            }

            // Layer group assignment / 图层组指派
            if (!string.IsNullOrEmpty(first.GroupId))
            {
                FmLayerGroup grp = Settings.Data.LayerGroups.FirstOrDefault(g => g != null && g.Id == first.GroupId);
                GUILayout.Label(I18n.Tr("fm_group") + ": " + (grp != null ? grp.Name : first.GroupId));
                if (GUILayout.Button(I18n.Tr("fm_group_ungroup"), GUILayout.MinWidth(140f)))
                {
                    AssignSelectionToGroup("");
                }
            }

            // Color overrides work for multi-select too: fields show the first node's current
            // values and every change applies to the whole selection. / 配色覆盖对多选同样生效：
            // 字段显示首个节点的当前值，改动应用到整个选区。
            // Color overrides: box colors apply to key/panel nodes; image nodes get TEXT colors
            // only at runtime, but the editor shows the text pair for them too (mixed selection
            // stays uniform — per-type writers skip inapplicable fields). /
            // 配色覆盖：盒子色作用于按键/面板节点；图片节点运行时只有文本色生效，但编辑器对
            // 图片节点同样显示文本双色（混合选区保持界面一致——写入方按类型跳过不适用字段）。
            {
                bool isKps = first.NodeType == 1;
                bool isTotal = first.NodeType == 2;
                bool isImage = first.NodeType == 3;
                Color fbBg = isKps ? Settings.Data.KpsBackground : isTotal ? Settings.Data.TotalBackground : Settings.Data.Background;
                Color fbOl = isKps ? Settings.Data.KpsOutline : isTotal ? Settings.Data.TotalOutline : Settings.Data.Outline;
                GUILayout.Space(4f);
                DrawEditorToggle(I18n.Tr("fm_custom_colors"), first.UseCustomColor, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseCustomColor = v;
                }, "fm_help_custom_colors");
                if (first.UseCustomColor)
                {
                    if (!isImage)
                    {
                        DrawEditorColorField(I18n.Tr("color_bg"), first.Bg, fbBg, arr => { foreach (FmNode n in editorSelection) if (n.NodeType != 3) n.Bg = arr; });
                        DrawEditorColorField(I18n.Tr("color_bg_clicked"), first.BgPressed, fbBg, arr => { foreach (FmNode n in editorSelection) if (n.NodeType != 3) n.BgPressed = arr; });
                        DrawEditorColorField(I18n.Tr("color_outline"), first.Outline, fbOl, arr => { foreach (FmNode n in editorSelection) if (n.NodeType != 3) n.Outline = arr; });
                        DrawEditorColorField(I18n.Tr("color_outline_clicked"), first.OutlinePressed, fbOl, arr => { foreach (FmNode n in editorSelection) if (n.NodeType != 3) n.OutlinePressed = arr; });
                    }
                    Color fbTxt = isKps ? Settings.Data.KpsText : isTotal ? Settings.Data.TotalText : Settings.Data.Text;
                    Color fbTxtP = isKps || isTotal ? fbTxt : Settings.Data.TextClicked;
                    DrawEditorColorField(I18n.Tr("color_text"), first.TextColor, fbTxt, arr => { foreach (FmNode n in editorSelection) n.TextColor = arr; });
                    DrawEditorColorField(I18n.Tr("color_text_clicked"), first.TextColorPressed, fbTxtP, arr => { foreach (FmNode n in editorSelection) n.TextColorPressed = arr; });
                    DrawEditorToggle(I18n.Tr("fm_count_color_custom"), first.UseCustomCountTextColor, v =>
                    {
                        foreach (FmNode n in editorSelection) n.UseCustomCountTextColor = v;
                        EditorPropertyChanged();
                    }, "fm_help_count_color");
                    if (first.UseCustomCountTextColor)
                    {
                        DrawEditorColorField(I18n.Tr("fm_count_color"), first.CountTextColor, fbTxt, arr => { foreach (FmNode n in editorSelection) n.CountTextColor = arr; });
                        DrawEditorColorField(I18n.Tr("fm_count_color_pressed"), first.CountTextColorPressed, fbTxtP, arr => { foreach (FmNode n in editorSelection) n.CountTextColorPressed = arr; });
                    }
                }
            }

            GUILayout.Space(4f);
            DrawEditorFloatField(I18n.Tr("fm_text_opacity"), "fme_to_" + first.Id, n => n.TextOpacity, v =>
            {
                // Floor at 0.01, matching what the renderer treats as opaque. A literal 0 would
                // read back as "unset" and render fully opaque, so letting the slider author it
                // would make the field jump back the moment it is touched. HideLabel is the control
                // for actually hiding a label.
                // 下限取 0.01，与渲染器「当作完全不透明」的判据一致。若让滑杆写出字面量 0，读回来会
                // 被判为「未设置」而按完全不透明渲染，于是这个字段一被碰就会自己弹回去。真正要隐藏
                // 标签请用 HideLabel。
                foreach (FmNode n in editorSelection) n.TextOpacity = Mathf.Clamp(v, 0.01f, 1f);
                EditorTextGradientPropertyChanged();
            });
            DrawEditorFloatField(I18n.Tr("fm_count_text_opacity"), "fme_cto_" + first.Id, n => n.CountTextOpacity, v =>
            {
                foreach (FmNode n in editorSelection) n.CountTextOpacity = Mathf.Clamp(v, 0.01f, 1f);
                EditorTextGradientPropertyChanged();
            });
            Color textFallback = first.NodeType == 1 ? Settings.Data.KpsText
                : first.NodeType == 2 ? Settings.Data.TotalText : Settings.Data.Text;
            DrawEditorToggle(I18n.Tr("fm_text_gradient"), first.UseTextGradient, v =>
            {
                foreach (FmNode n in editorSelection) n.UseTextGradient = v;
                EditorTextGradientPropertyChanged();
            }, "fm_help_text_gradient");
            if (first.UseTextGradient)
            {
                DrawEditorColorField(I18n.Tr("fm_text_gradient_left"), first.TextGradientLeft, textFallback, arr =>
                {
                    foreach (FmNode n in editorSelection) n.TextGradientLeft = arr;
                    EditorTextGradientPropertyChanged();
                });
                DrawEditorColorField(I18n.Tr("fm_text_gradient_right"), first.TextGradientRight, textFallback, arr =>
                {
                    foreach (FmNode n in editorSelection) n.TextGradientRight = arr;
                    EditorTextGradientPropertyChanged();
                });
                DrawEditorToggle(I18n.Tr("fm_text_corner_gradient"), first.UseTextCornerGradient, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseTextCornerGradient = v;
                        if (v)
                        {
                            n.TextGradientTopLeft ??= n.TextGradientLeft;
                            n.TextGradientTopRight ??= n.TextGradientRight;
                            n.TextGradientBottomLeft ??= n.TextGradientLeft;
                            n.TextGradientBottomRight ??= n.TextGradientRight;
                        }
                    }
                    EditorTextGradientPropertyChanged();
                }, "fm_help_corner_gradient");
                if (first.UseTextCornerGradient)
                {
                    DrawEditorColorField(I18n.Tr("fm_text_gradient_tl"), first.TextGradientTopLeft, textFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.TextGradientTopLeft = arr;
                        EditorTextGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_text_gradient_tr"), first.TextGradientTopRight, textFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.TextGradientTopRight = arr;
                        EditorTextGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_text_gradient_bl"), first.TextGradientBottomLeft, textFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.TextGradientBottomLeft = arr;
                        EditorTextGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_text_gradient_br"), first.TextGradientBottomRight, textFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.TextGradientBottomRight = arr;
                        EditorTextGradientPropertyChanged();
                    });
                }
                DrawEditorToggle(I18n.Tr("fm_text_gradient_pressed"), first.UsePressedTextGradient, v =>
                {
                    foreach (FmNode n in editorSelection) n.UsePressedTextGradient = v;
                    EditorTextGradientPropertyChanged();
                }, "fm_help_text_gradient_pressed");
                if (first.UsePressedTextGradient)
                {
                    Color pressedFallback = first.NodeType == 1 || first.NodeType == 2 ? textFallback : Settings.Data.TextClicked;
                    DrawEditorColorField(I18n.Tr("fm_text_gradient_left_pressed"), first.TextGradientLeftPressed, pressedFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.TextGradientLeftPressed = arr;
                        EditorTextGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_text_gradient_right_pressed"), first.TextGradientRightPressed, pressedFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.TextGradientRightPressed = arr;
                        EditorTextGradientPropertyChanged();
                    });
                }
            }
            DrawEditorToggle(I18n.Tr("fm_count_text_gradient"), first.UseCountTextGradient, v =>
            {
                foreach (FmNode n in editorSelection) n.UseCountTextGradient = v;
                EditorTextGradientPropertyChanged();
            }, "fm_help_text_gradient");
            if (first.UseCountTextGradient)
            {
                DrawEditorColorField(I18n.Tr("fm_count_text_gradient_left"), first.CountTextGradientLeft, textFallback, arr =>
                {
                    foreach (FmNode n in editorSelection) n.CountTextGradientLeft = arr;
                    EditorTextGradientPropertyChanged();
                });
                DrawEditorColorField(I18n.Tr("fm_count_text_gradient_right"), first.CountTextGradientRight, textFallback, arr =>
                {
                    foreach (FmNode n in editorSelection) n.CountTextGradientRight = arr;
                    EditorTextGradientPropertyChanged();
                });
                DrawEditorToggle(I18n.Tr("fm_count_corner_gradient"), first.UseCountTextCornerGradient, v =>
                {
                    foreach (FmNode n in editorSelection)
                    {
                        n.UseCountTextCornerGradient = v;
                        if (v)
                        {
                            n.CountTextGradientTopLeft ??= n.CountTextGradientLeft;
                            n.CountTextGradientTopRight ??= n.CountTextGradientRight;
                            n.CountTextGradientBottomLeft ??= n.CountTextGradientLeft;
                            n.CountTextGradientBottomRight ??= n.CountTextGradientRight;
                        }
                    }
                    EditorTextGradientPropertyChanged();
                }, "fm_help_corner_gradient");
                if (first.UseCountTextCornerGradient)
                {
                    DrawEditorColorField(I18n.Tr("fm_count_gradient_tl"), first.CountTextGradientTopLeft, textFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.CountTextGradientTopLeft = arr;
                        EditorTextGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_count_gradient_tr"), first.CountTextGradientTopRight, textFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.CountTextGradientTopRight = arr;
                        EditorTextGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_count_gradient_bl"), first.CountTextGradientBottomLeft, textFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.CountTextGradientBottomLeft = arr;
                        EditorTextGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_count_gradient_br"), first.CountTextGradientBottomRight, textFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.CountTextGradientBottomRight = arr;
                        EditorTextGradientPropertyChanged();
                    });
                }
                DrawEditorToggle(I18n.Tr("fm_count_text_gradient_pressed"), first.UsePressedCountTextGradient, v =>
                {
                    foreach (FmNode n in editorSelection) n.UsePressedCountTextGradient = v;
                    EditorTextGradientPropertyChanged();
                }, "fm_help_text_gradient_pressed");
                if (first.UsePressedCountTextGradient)
                {
                    Color pressedFallback = first.NodeType == 1 || first.NodeType == 2 ? textFallback : Settings.Data.TextClicked;
                    DrawEditorColorField(I18n.Tr("fm_count_text_gradient_left_pressed"), first.CountTextGradientLeftPressed, pressedFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.CountTextGradientLeftPressed = arr;
                        EditorTextGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_count_text_gradient_right_pressed"), first.CountTextGradientRightPressed, pressedFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.CountTextGradientRightPressed = arr;
                        EditorTextGradientPropertyChanged();
                    });
                }
            }

            GUILayout.Space(4f);
            DrawEditorToggle(I18n.Tr("fm_custom_glow"), first.UseGlow, v =>
            {
                foreach (FmNode n in editorSelection) n.UseGlow = v;
                EditorGlowPropertyChanged();
            }, "fm_help_custom_glow");
            if (first.UseGlow)
            {
                DrawEditorToggle(I18n.Tr("fm_glow_follow_body"), first.GlowFollowBody, v =>
                {
                    foreach (FmNode n in editorSelection) n.GlowFollowBody = v;
                    EditorGlowPropertyChanged();
                }, "fm_help_glow_follow_body");
                DrawEditorFloatField(I18n.Tr("fm_glow_size"), "fme_gs_" + first.Id, n => n.GlowSize, v =>
                {
                    foreach (FmNode n in editorSelection) n.GlowSize = Mathf.Clamp(v, 0f, 50f);
                    EditorGlowPropertyChanged();
                }, "fm_help_glow_params");
                DrawEditorPercentField(I18n.Tr("fm_glow_opacity"), "fme_go_" + first.Id, n => n.GlowOpacity, v =>
                {
                    foreach (FmNode n in editorSelection) n.GlowOpacity = Mathf.Clamp01(v);
                    EditorGlowPropertyChanged();
                }, "fm_help_glow_params");
                if (!first.GlowFollowBody)
                {
                    Color glowFallback = first.NodeType == 1 ? Settings.Data.KpsBackground
                        : first.NodeType == 2 ? Settings.Data.TotalBackground
                        : first.NodeType == 3 ? Settings.Data.Outline : Settings.Data.Background;
                    DrawEditorColorField(I18n.Tr("fm_glow_color"), first.GlowColor, glowFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.GlowColor = arr;
                        EditorGlowPropertyChanged();
                    });
                }

                DrawEditorToggle(I18n.Tr("fm_glow_pressed_override"), first.GlowPressedOverride, v =>
                {
                    foreach (FmNode n in editorSelection) n.GlowPressedOverride = v;
                    EditorGlowPropertyChanged();
                }, "fm_help_glow_pressed");
                if (first.GlowPressedOverride)
                {
                    DrawEditorToggle(I18n.Tr("fm_glow_pressed_follow_body"), first.GlowFollowBodyPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.GlowFollowBodyPressed = v;
                        EditorGlowPropertyChanged();
                    }, "fm_help_glow_pressed_follow");
                    DrawEditorFloatField(I18n.Tr("fm_glow_pressed_size"), "fme_gps_" + first.Id, n => n.GlowSizePressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.GlowSizePressed = Mathf.Clamp(v, 0f, 50f);
                        EditorGlowPropertyChanged();
                    }, "fm_help_glow_params");
                    DrawEditorPercentField(I18n.Tr("fm_glow_pressed_opacity"), "fme_gpo_" + first.Id, n => n.GlowOpacityPressed, v =>
                    {
                        foreach (FmNode n in editorSelection) n.GlowOpacityPressed = Mathf.Clamp01(v);
                        EditorGlowPropertyChanged();
                    }, "fm_help_glow_params");
                    if (!first.GlowFollowBodyPressed)
                    {
                        Color pressedGlowFallback = first.NodeType == 1 ? Settings.Data.KpsBackground
                            : first.NodeType == 2 ? Settings.Data.TotalBackground
                            : first.NodeType == 3 ? Settings.Data.Outline : Settings.Data.BackgroundClicked;
                        DrawEditorColorField(I18n.Tr("fm_glow_pressed_color"), first.GlowColorPressed, pressedGlowFallback, arr =>
                        {
                            foreach (FmNode n in editorSelection) n.GlowColorPressed = arr;
                            EditorGlowPropertyChanged();
                        });
                    }
                }
            }

            if (first.NodeType != 3)
            {
                GUILayout.Space(4f);

                GUILayout.Space(4f);
                DrawEditorToggle(I18n.Tr("fm_background_gradient"), first.UseBackgroundGradient, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseBackgroundGradient = v;
                    EditorGradientPropertyChanged();
                }, "fm_help_background_gradient");
                if (first.UseBackgroundGradient)
                {
                    Color normalFallback = first.NodeType == 1 ? Settings.Data.KpsBackground
                        : first.NodeType == 2 ? Settings.Data.TotalBackground : Settings.Data.Background;
                    Color activeFallback = first.NodeType == 1 ? Settings.Data.KpsBackground
                        : first.NodeType == 2 ? Settings.Data.TotalBackground : Settings.Data.BackgroundClicked;
                    DrawEditorColorField(I18n.Tr("fm_background_gradient_top"), first.BackgroundGradientTop, normalFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.BackgroundGradientTop = arr;
                        EditorGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_background_gradient_bottom"), first.BackgroundGradientBottom, normalFallback, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.BackgroundGradientBottom = arr;
                        EditorGradientPropertyChanged();
                    });
                    DrawEditorToggle(I18n.Tr("fm_background_gradient_pressed"), first.UsePressedBackgroundGradient, v =>
                    {
                        foreach (FmNode n in editorSelection) n.UsePressedBackgroundGradient = v;
                        EditorGradientPropertyChanged();
                    }, "fm_help_background_gradient_pressed");
                    if (first.UsePressedBackgroundGradient)
                    {
                        DrawEditorColorField(I18n.Tr("fm_background_gradient_top_pressed"), first.BackgroundGradientTopPressed, activeFallback, arr =>
                        {
                            foreach (FmNode n in editorSelection) n.BackgroundGradientTopPressed = arr;
                            EditorGradientPropertyChanged();
                        });
                        DrawEditorColorField(I18n.Tr("fm_background_gradient_bottom_pressed"), first.BackgroundGradientBottomPressed, activeFallback, arr =>
                        {
                            foreach (FmNode n in editorSelection) n.BackgroundGradientBottomPressed = arr;
                            EditorGradientPropertyChanged();
                        });
                    }
                }

                GUILayout.Space(4f);
                DrawEditorToggle(I18n.Tr("fm_outline_gradient"), first.UseOutlineGradient, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseOutlineGradient = v;
                    EditorGradientPropertyChanged();
                }, "fm_help_outline_gradient");
                // Per-side / per-corner border colours (FreeMake only). This switch is INDEPENDENT
                // of the vertical outline gradient above, and while it is on it covers the whole
                // border (the gradient included) — that is what an override means. Turning it back
                // off restores the previous border exactly. / 逐边/逐角描边色（仅 FreeMake）。该
                // 开关与上方的垂直描边渐变**互相独立**，启用时覆盖整圈描边（含渐变）——这正是
                // 「覆盖」的含义。关掉即恢复原样。
                DrawEditorToggle(I18n.Tr("fm_border_sides"), first.UseBorderSideColors, v =>
                {
                    foreach (FmNode n in editorSelection) n.UseBorderSideColors = v;
                    EditorGradientPropertyChanged();
                }, "fm_help_border_sides", EditorNothing);
                if (first.UseBorderSideColors)
                {
                    Color ol = first.NodeType == 1 ? Settings.Data.KpsOutline
                        : first.NodeType == 2 ? Settings.Data.TotalOutline : Settings.Data.Outline;
                    void SideColor(string labelKey, float[] current, Action<FmNode, float[]> assign)
                    {
                        DrawEditorColorField(I18n.Tr(labelKey), current, ol, arr =>
                        {
                            foreach (FmNode n in editorSelection) assign(n, arr);
                            EditorGradientPropertyChanged();
                        });
                    }
                    SideColor("fm_border_side_top", first.BorderSideTop, (n, v) => n.BorderSideTop = v);
                    SideColor("fm_border_side_right", first.BorderSideRight, (n, v) => n.BorderSideRight = v);
                    SideColor("fm_border_side_bottom", first.BorderSideBottom, (n, v) => n.BorderSideBottom = v);
                    SideColor("fm_border_side_left", first.BorderSideLeft, (n, v) => n.BorderSideLeft = v);
                    SideColor("fm_border_corner_tl", first.BorderCornerTopLeft, (n, v) => n.BorderCornerTopLeft = v);
                    SideColor("fm_border_corner_tr", first.BorderCornerTopRight, (n, v) => n.BorderCornerTopRight = v);
                    SideColor("fm_border_corner_br", first.BorderCornerBottomRight, (n, v) => n.BorderCornerBottomRight = v);
                    SideColor("fm_border_corner_bl", first.BorderCornerBottomLeft, (n, v) => n.BorderCornerBottomLeft = v);
                }
                if (first.UseOutlineGradient)
                {
                    Color normalOutline = first.NodeType == 1 ? Settings.Data.KpsOutline
                        : first.NodeType == 2 ? Settings.Data.TotalOutline : Settings.Data.Outline;
                    Color activeOutline = first.NodeType == 1 ? Settings.Data.KpsOutline
                        : first.NodeType == 2 ? Settings.Data.TotalOutline : Settings.Data.OutlineClicked;
                    DrawEditorColorField(I18n.Tr("fm_outline_gradient_top"), first.OutlineGradientTop, normalOutline, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.OutlineGradientTop = arr;
                        EditorGradientPropertyChanged();
                    });
                    DrawEditorColorField(I18n.Tr("fm_outline_gradient_bottom"), first.OutlineGradientBottom, normalOutline, arr =>
                    {
                        foreach (FmNode n in editorSelection) n.OutlineGradientBottom = arr;
                        EditorGradientPropertyChanged();
                    });
                    DrawEditorToggle(I18n.Tr("fm_outline_gradient_pressed"), first.UsePressedOutlineGradient, v =>
                    {
                        foreach (FmNode n in editorSelection) n.UsePressedOutlineGradient = v;
                        EditorGradientPropertyChanged();
                    }, "fm_help_outline_gradient_pressed");
                    if (first.UsePressedOutlineGradient)
                    {
                        DrawEditorColorField(I18n.Tr("fm_outline_gradient_top_pressed"), first.OutlineGradientTopPressed, activeOutline, arr =>
                        {
                            foreach (FmNode n in editorSelection) n.OutlineGradientTopPressed = arr;
                            EditorGradientPropertyChanged();
                        });
                        DrawEditorColorField(I18n.Tr("fm_outline_gradient_bottom_pressed"), first.OutlineGradientBottomPressed, activeOutline, arr =>
                        {
                            foreach (FmNode n in editorSelection) n.OutlineGradientBottomPressed = arr;
                            EditorGradientPropertyChanged();
                        });
                    }
                }
            }

            // Count reset zeroes ONLY the selected counting nodes — strictly per key, nothing
            // else. A counted key's presses also live in the global TotalCount accumulator
            // (mirrored by the ungrouped Total panel; group panels sum member Counts), so the
            // reset subtracts exactly THIS key's contribution on the way down — otherwise the
            // Total keeps counting presses the key no longer shows. Total/KPS panels display
            // derived values and own no count, so they are out of scope again.
            // 计数重置只清「选中的」计数节点——严格逐键，不碰任何其它东西。计入按键的按压同时记在
            // 全局 TotalCount 累计器里（未分组 Total 面板镜像它；分组面板汇总成员 Count），故清零时
            // 只扣回该键自己的贡献——否则 Total 会一直算着该键已不显示的按压。Total/KPS 面板显示
            // 派生值、自身不计数，重新移出重置范围。
            bool anyCountable = false;
            foreach (FmNode n in editorSelection)
            {
                if (n != null && (n.NodeType == 0
                    || (n.NodeType == 3 && !string.IsNullOrWhiteSpace(n.KeyBind))))
                {
                    anyCountable = true;
                    break;
                }
            }
            if (anyCountable)
            {
                // Manual count entry: set the selected counting nodes' Count to ANY value, not
                // just zero. Recompute the global Total from the whole document so CountInTotal
                // membership and existing counts cannot drift. / 手动输入计数：把选中计数节点
                // 的 Count 设为任意值，而非只能清零；重算整份文档的全局 Total，避免开关与历史计数漂移。
                int seedCount = 0;
                bool hasSeed = false, countMixed = false;
                foreach (FmNode n in editorSelection)
                {
                    if (n == null || (n.NodeType != 0 && !(n.NodeType == 3 && !string.IsNullOrWhiteSpace(n.KeyBind)))) continue;
                    if (!hasSeed) { seedCount = n.Count; hasSeed = true; }
                    else if (n.Count != seedCount) countMixed = true;
                }
                GUILayout.BeginHorizontal();
                GUILayout.Label(I18n.Tr("fm_count_value"), EditorFieldLabelWidth);
                DrawEditorHelpMarker("fm_help_count_value");
                if (TryEditCountField("fme_cnt_" + first.Id, countMixed ? "—" : seedCount.ToString(), EditorFieldEditWidth, out int typedCount)
                    && (countMixed || typedCount != seedCount))
                    ApplyEditorCountEdit(typedCount, clearKeyKps: false);
                GUILayout.EndHorizontal();
                DrawEditorHelpBox("fm_help_count_value");

                GUILayout.BeginHorizontal();
                if (GUILayout.Button(I18n.Tr("fm_reset_count"), GUILayout.MinWidth(140f)))
                    ApplyEditorCountEdit(0, clearKeyKps: true);
                DrawEditorHelpMarker("fm_help_reset_count");
                GUILayout.EndHorizontal();
                DrawEditorHelpBox("fm_help_reset_count");
            }

        }

        private void DrawEditorNodeTypeCombo(FmNode node)
        {
            editorNodeTypeNames[0] = I18n.Tr("fm_add_key"); editorNodeTypeNames[1] = I18n.Tr("fm_add_kps");
            editorNodeTypeNames[2] = I18n.Tr("fm_add_total"); editorNodeTypeNames[3] = I18n.Tr("fm_add_image");
            string[] names = editorNodeTypeNames;
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("fm_node_type"), EditorFieldLabelWidth);
            DrawEditorHelpMarker("fm_help_node_type");
            GUILayout.EndHorizontal();
            int type = node.NodeType;
            int newType = KeyViewerUiTheme.SelectionGrid(type, names, 2, GUILayout.Height(42f));
            DrawEditorHelpBox("fm_help_node_type");
            if (newType == type || newType < 0 || newType > 3) return;
            if ((newType == 1 && GroupHasStat(node.GroupId, 1))
                || (newType == 2 && GroupHasStat(node.GroupId, 2)))
                return; // one stat panel per group / 每组最多 1 个统计面板
            // A conversion can flip which budget the node consumes: a key-like node turned into an
            // UNBOUND image consumes an image slot; an unbound image turned into anything else
            // consumes a key-like slot. Enforce the same budgets add/paste/assign do — the old
            // unconditional conversion let the next EnsureCustomNodes walk silently delete the
            // excess (and undo re-ran the same trim, so nothing came back).
            // 转换可能改变节点占用的预算类别：按键类节点转成**未绑定**图片占用图片名额；未绑定
            // 图片转成其它类型占用按键类名额。与新增/粘贴/指派一样先查预算——过去无条件放行，
            // 下一次 EnsureCustomNodes 走查会静默删除超额者（撤销恢复后同样被裁剪，什么也回不来）。
            bool wasKeyLike = CustomNodeHasKey(node);
            bool becomesKeyLike = newType != 3 || !string.IsNullOrWhiteSpace(node.KeyBind);
            if (wasKeyLike && !becomesKeyLike && UnboundImageCountInGroup(node.GroupId) >= 8)
            {
                Loader.Warning("KeyViewer: node type change refused — the group's 8-image cap is full");
                return;
            }
            if (!wasKeyLike && becomesKeyLike && KeyLikeCountInGroup(node.GroupId) >= CustomKeyNodeCap)
            {
                Loader.Warning("KeyViewer: node type change refused — the group's key cap is full");
                return;
            }
            node.NodeType = newType;
            PushEditorHistory(false);
            EditorMutated();
        }

        // Return and KeypadEnter are bindable; Escape is handled by each capture row as cancel.
        private static bool IsEditorBindableKey(KeyCode keyCode)
        {
            return keyCode != KeyCode.None
                && keyCode != KeyCode.Escape
                && (keyCode < KeyCode.Mouse0 || keyCode > KeyCode.Mouse6);
        }

        /// <summary>Ghost-key capture row: the alternate trigger that drops ghost rain from this
        /// node's column (runtime fully supported it; the editor just never exposed it — the
        /// binding was only settable by hand-editing the profile JSON). / 鬼键捕获行：按它会从
        /// 该节点列掉落鬼雨的备用触发键（运行时早已完整支持，只是编辑器一直没有入口——此前
        /// 只能手改配置 JSON 设置）。</summary>
        private void DrawEditorGhostBindCapture(FmNode node)
        {
            GUILayout.BeginHorizontal();
            string bound = string.IsNullOrWhiteSpace(node.GhostKey) ? "None" : node.GhostKey;
            GUILayout.Label(I18n.Tr("fm_ghost_bind") + ": " + bound,
                GUILayout.MinWidth(70f), GUILayout.ExpandWidth(true));
            bool capturing = fmCaptureGhostNode == node;
            if (GUILayout.Button(capturing ? I18n.Tr("fm_wait_key") : I18n.Tr("fm_bind"),
                KeyViewerUiTheme.EditorToolButtonStyle, GUILayout.Width(72f), GUILayout.Height(34f)))
            {
                if (capturing) fmCaptureGhostNode = null;
                else
                {
                    // Arming the ghost capture must (a) release the settings page's own arm, or the
                    // next key writes BOTH the global ghostKeyCodes slot and this node's GhostKey,
                    // and (b) release the editor's MAIN-key capture, or the same KeyDown would be
                    // handled by both capture blocks in this pass. The main-key button below already
                    // does both; this one did neither.
                    // 武装鬼键捕获必须 (a) 解除设置页自身的武装，否则下一键会**同时**写入全局
                    // ghostKeyCodes 槽位与本节点的 GhostKey；(b) 解除编辑器的**主键**捕获，否则
                    // 同一次 KeyDown 会被本 pass 的两个捕获块都处理。主键按钮本就两者都做，
                    // 鬼键按钮此前两者都没做。
                    SelectedKey = -1;
                    changeState = 0;
                    fmCaptureNode = null;
                    fmCaptureGhostNode = node;
                }
            }
            if (GUILayout.Button(I18n.Tr("fm_clear"), KeyViewerUiTheme.EditorToolButtonStyle,
                GUILayout.Width(48f), GUILayout.Height(34f)))
            {
                node.GhostKey = "";
                fmCaptureGhostNode = null;
                EditorPropertyChanged();
            }
            DrawEditorHelpMarker("fm_help_ghost_key");
            GUILayout.EndHorizontal();
            DrawEditorHelpBox("fm_help_ghost_key");
            if (capturing)
            {
                GUILayout.Label(I18n.Tr("fm_press_hint"));
                Event e = Event.current;
                if (e != null && e.type == EventType.KeyDown)
                {
                    if (e.keyCode == KeyCode.Escape)
                    {
                        fmCaptureGhostNode = null;
                        e.Use();
                    }
                    else if (IsEditorBindableKey(e.keyCode))
                    {
                        node.GhostKey = e.keyCode.ToString();
                        fmCaptureGhostNode = null;
                        e.Use();
                        EditorPropertyChanged();
                    }
                }
            }
        }

        private bool TrySetEditorKeyBinding(FmNode node, KeyCode code)
        {
            bool bind = code != KeyCode.None;
            if (node.NodeType == 3 && bind != CustomNodeHasKey(node)
                && (bind ? KeyLikeCountInGroup(node.GroupId) >= CustomKeyNodeCap : UnboundImageCountInGroup(node.GroupId) >= 8))
            {
                Loader.Warning("KeyViewer: binding change refused — per-group node cap reached");
                return false;
            }
            node.KeyBind = bind ? code.ToString() : "";
            node.CustomText = bind ? KeyToString(code) : "";
            return true;
        }

        private static bool TryAppendEditorKeyBinding(FmNode node, KeyCode code, bool matchAny)
        {
            FmKeyBinding previous = node.Binding;
            string binding = previous.WithMember(code, matchAny);
            if (binding == null) return false;
            bool defaultLabel = string.IsNullOrEmpty(node.CustomText) || node.CustomText == previous.DisplayName
                || node.CustomText == previous.Source;
            node.KeyBind = binding;
            if (defaultLabel) node.CustomText = node.Binding.DisplayName;
            return true;
        }

        private void ArmEditorBindingCapture(FmNode node, char join)
        {
            bool cancel = fmCaptureNode == node && fmCaptureJoin == join;
            SelectedKey = -1;
            changeState = 0;
            fmCaptureGhostNode = null;
            fmCaptureNode = cancel ? null : node;
            fmCaptureJoin = join;
        }

        private void DrawEditorKeyBindCapture(FmNode node)
        {
            GUILayout.BeginHorizontal();
            string bound = string.IsNullOrEmpty(node.KeyBind) ? "None" : node.KeyBind;
            GUILayout.Label(I18n.Tr("fm_bind") + ": " + bound,
                GUILayout.MinWidth(70f), GUILayout.ExpandWidth(true));
            bool capturing = fmCaptureNode == node;
            if (GUILayout.Button(capturing && fmCaptureJoin == '\0' ? I18n.Tr("fm_wait_key") : I18n.Tr("fm_bind"),
                KeyViewerUiTheme.EditorToolButtonStyle, GUILayout.Width(72f), GUILayout.Height(34f)))
                ArmEditorBindingCapture(node, '\0');
            if (GUILayout.Button(I18n.Tr("fm_clear"), KeyViewerUiTheme.EditorToolButtonStyle,
                GUILayout.Width(48f), GUILayout.Height(34f)))
            {
                fmCaptureNode = null;
                if (TrySetEditorKeyBinding(node, KeyCode.None)) EditorPropertyChanged();
            }
            DrawEditorHelpMarker("fm_help_keybind");
            GUILayout.EndHorizontal();
            if (node.Binding.IsBound)
            {
                GUILayout.BeginHorizontal();
                if (GUILayout.Button(I18n.Tr(capturing && fmCaptureJoin == '+' ? "fm_wait_key" : "fm_bind_all")))
                    ArmEditorBindingCapture(node, '+');
                if (GUILayout.Button(I18n.Tr(capturing && fmCaptureJoin == '|' ? "fm_wait_key" : "fm_bind_any")))
                    ArmEditorBindingCapture(node, '|');
                GUILayout.EndHorizontal();
            }
            DrawEditorHelpBox("fm_help_keybind");
            if (capturing)
            {
                GUILayout.Label(I18n.Tr("fm_press_hint"));
                Event e = Event.current;
                if (e != null && e.type == EventType.KeyDown)
                {
                    if (e.keyCode == KeyCode.Escape)
                    {
                        fmCaptureNode = null;
                        e.Use();
                    }
                    else if (IsEditorBindableKey(e.keyCode)
                        // The loader's settings hotkey must never bind, exactly as
                        // ProcessKeySelection already excludes it: the core Update can run BEFORE
                        // the loader consumes the hotkey, so pressing it to close the window while
                        // armed would both bind the hotkey into the node AND close the window.
                        // 加载器的设置热键绝不参与绑定，与 ProcessKeySelection 的排除保持一致：核心
                        // Update 可能先于加载器消费热键运行，故武装中按它关窗会既把热键绑进节点、
                        // 又关掉窗口。
                        && e.keyCode != EditorSettingsHotkey())
                    {
                        KeyCode code = e.keyCode;
                        fmCaptureNode = null;
                        e.Use();
                        bool changed = fmCaptureJoin == '\0' ? TrySetEditorKeyBinding(node, code)
                            : TryAppendEditorKeyBinding(node, code, fmCaptureJoin == '|');
                        if (changed) EditorPropertyChanged();
                    }
                }
            }
        }

        /// <summary>The active loader's settings hotkey, or KeyCode.None when unknown — the same
        /// value ProcessKeySelection compares against, so both capture paths exclude it. /
        /// 当前加载器的设置热键，未知时为 KeyCode.None——与 ProcessKeySelection 比较的是同一个值，
        /// 故两条捕获路径都会排除它。</summary>
        private static KeyCode EditorSettingsHotkey()
            => Loader.Instance != null ? Loader.Instance.SettingsHotkey : KeyCode.None;

        /// <summary>Node font size (0 = follow the global key font size) / 节点字号（0 = 跟随全局按键字号）</summary>
        private void DrawEditorFontSize(FmNode first)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("key_font_size"), EditorFieldLabelWidth);
            DrawEditorHelpMarker("fm_help_font_size");
            int size = Mathf.RoundToInt(KeyViewerUiTheme.HorizontalSlider(first.FontSize, 0f, 72f));
            // Mixed sizes show "—" (never parses → no accidental mass-apply); deliberate input
            // still applies to all. / 字号不一致时显示"—"（永不解析→不会意外群发）；有意输入
            // 仍然应用到全部。
            bool mixed = false;
            for (int i = 1; i < editorSelection.Count; i++)
                if (!Mathf.Approximately(editorSelection[i].FontSize, first.FontSize)) { mixed = true; break; }
            string text = TextInputField("fme_fs_" + first.Id, mixed ? "—" : size.ToString(), GUILayout.Width(56f));
            if (int.TryParse(text.Replace("—", "").Trim(), out int parsed)) size = Mathf.Clamp(parsed, 0, 72);
            GUILayout.Label(size <= 0 ? I18n.Tr("fm_font_global") : size + "px", GUILayout.Width(48f));
            GUILayout.EndHorizontal();
            DrawEditorHelpBox("fm_help_font_size");
            // Same as depth: a slider drag applies on its own; untouched mixed selections keep the
            // slider at the active node's value → no accidental apply. / 与深度同理：拖滑杆即应
            // 用；未触碰的混合选区滑杆停在活动节点值上——不会误应用。
            if (!Mathf.Approximately(size, first.FontSize))
            {
                foreach (FmNode n in editorSelection) n.FontSize = size;
                EditorPropertyChanged();
            }
            DrawEditorFontStyle(first);
            DrawEditorToggle(I18n.Tr("fm_count_font_style_custom"), first.UseCustomCountFontStyle, v =>
            {
                foreach (FmNode n in editorSelection)
                {
                    n.UseCustomCountFontStyle = v;
                    if (v && n.CountFontStyleFlags == 0) n.CountFontStyleFlags = n.FontStyleFlags;
                }
                EditorPropertyChanged();
            });
            if (first.UseCustomCountFontStyle) DrawEditorCountFontStyle(first);
        }

        private void DrawEditorCountTextSection(FmNode first)
        {
            GUILayout.BeginVertical(GUI.skin.box);
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("fm_count_text"));
            DrawEditorHelpMarker("fm_help_count_text");
            GUILayout.EndHorizontal();
            DrawEditorHelpBox("fm_help_count_text");

            DrawEditorFloatField(I18n.Tr("fm_count_font_size"), "fme_cfs_" + first.Id, n => n.CountFontSize, v =>
            {
                foreach (FmNode n in editorSelection) n.CountFontSize = Mathf.Clamp(v, 0f, 72f);
                EditorPropertyChanged();
            }, basis: first);
            DrawEditorFloatField(I18n.Tr("fm_count_offset_x"), "fme_cox_" + first.Id, n => n.CountOffsetX, v =>
            {
                foreach (FmNode n in editorSelection) n.CountOffsetX = Mathf.Clamp(v, -200f, 200f);
                EditorPropertyChanged();
            }, basis: first);
            DrawEditorFloatField(I18n.Tr("fm_count_offset_y"), "fme_coy_" + first.Id, n => n.CountOffsetY, v =>
            {
                foreach (FmNode n in editorSelection) n.CountOffsetY = Mathf.Clamp(v, -200f, 200f);
                EditorPropertyChanged();
            }, basis: first);
            DrawEditorFloatField(I18n.Tr("fm_count_scale"), "fme_cscale_" + first.Id, n => n.CountScale, v =>
            {
                foreach (FmNode n in editorSelection) n.CountScale = Mathf.Clamp(v, 0.5f, 2f);
                EditorPropertyChanged();
            });
            DrawEditorFloatField(I18n.Tr("fm_count_rotation"), "fme_crot_" + first.Id, n => n.CountRotation, v =>
            {
                foreach (FmNode n in editorSelection) n.CountRotation = Mathf.Clamp(v, -180f, 180f);
                EditorPropertyChanged();
            });
            DrawEditorToggle(I18n.Tr("fm_pressed_count_scale_custom"), first.UsePressedCountScale, v =>
            {
                foreach (FmNode n in editorSelection)
                {
                    n.UsePressedCountScale = v;
                    if (v) n.PressedCountScale = n.CountScale;
                }
                EditorPropertyChanged();
            });
            if (first.UsePressedCountScale)
                DrawEditorFloatField(I18n.Tr("fm_pressed_count_scale"), "fme_pcs_" + first.Id, n => n.PressedCountScale, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedCountScale = Mathf.Clamp(v, 0.5f, 2f);
                    EditorPropertyChanged();
                });
            DrawEditorToggle(I18n.Tr("fm_pressed_count_rotation_custom"), first.UsePressedCountRotation, v =>
            {
                foreach (FmNode n in editorSelection)
                {
                    n.UsePressedCountRotation = v;
                    if (v) n.PressedCountRotation = n.CountRotation;
                }
                EditorPropertyChanged();
            });
            if (first.UsePressedCountRotation)
                DrawEditorFloatField(I18n.Tr("fm_pressed_count_rotation"), "fme_pcr_" + first.Id, n => n.PressedCountRotation, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedCountRotation = Mathf.Clamp(v, -180f, 180f);
                    EditorPropertyChanged();
                });
            DrawEditorToggle(I18n.Tr("fm_pressed_count_offset_custom"), first.UsePressedCountOffset, v =>
            {
                foreach (FmNode n in editorSelection) n.UsePressedCountOffset = v;
                EditorPropertyChanged();
            });
            if (first.UsePressedCountOffset)
            {
                DrawEditorFloatField(I18n.Tr("fm_pressed_count_offset_x"), "fme_pcox_" + first.Id, n => n.PressedCountOffsetX, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedCountOffsetX = Mathf.Clamp(v, -200f, 200f);
                    EditorPropertyChanged();
                });
                DrawEditorFloatField(I18n.Tr("fm_pressed_count_offset_y"), "fme_pcoy_" + first.Id, n => n.PressedCountOffsetY, v =>
                {
                    foreach (FmNode n in editorSelection) n.PressedCountOffsetY = Mathf.Clamp(v, -200f, 200f);
                    EditorPropertyChanged();
                });
            }
            DrawEditorToggle(I18n.Tr("fm_hide_count"), first.HideCount, v => { foreach (FmNode n in editorSelection) n.HideCount = v; });
            DrawEditorToggle(I18n.Tr("fm_count_show_while_pressed"), first.CountShowWhilePressed, v => { foreach (FmNode n in editorSelection) n.CountShowWhilePressed = v; });
            GUILayout.EndVertical();
        }

        private void DrawEditorFontStyle(FmNode first)
        {
            // TMP FontStyles values: Bold=1, Italic=2, Underline=4, Strikethrough=64.
            // Keep the numeric masks local to the serialized int field; no per-frame parsing.
            // TMP FontStyles 数值：Bold=1、Italic=2、Underline=4、Strikethrough=64；
            // 序列化 int 只在编辑器属性变更时解析，不做逐帧扫描。
            int flags = first.FontStyleFlags;
            bool mixed = false;
            for (int i = 1; i < editorSelection.Count; i++)
                if (editorSelection[i].FontStyleFlags != flags) { mixed = true; break; }

            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("fm_font_style"), KeyViewerUiTheme.EditorSectionTitleStyle);
            GUILayout.FlexibleSpace();
            if (mixed) GUILayout.Label("—", KeyViewerUiTheme.EditorMutedStyle, GUILayout.Width(20f));
            GUILayout.EndHorizontal();

            bool bold = (flags & 1) != 0;
            bool italic = (flags & 2) != 0;
            bool underline = (flags & 4) != 0;
            bool strike = (flags & 64) != 0;
            GUILayout.BeginHorizontal();
            bool newBold = KeyViewerUiTheme.Switch(bold, I18n.Tr("fm_font_bold"));
            bool newItalic = KeyViewerUiTheme.Switch(italic, I18n.Tr("fm_font_italic"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool newUnderline = KeyViewerUiTheme.Switch(underline, I18n.Tr("fm_font_underline"));
            bool newStrike = KeyViewerUiTheme.Switch(strike, I18n.Tr("fm_font_strikethrough"));
            int mask = (newBold ? 1 : 0) | (newItalic ? 2 : 0) | (newUnderline ? 4 : 0) | (newStrike ? 64 : 0);
            GUILayout.EndHorizontal();

            GUILayout.Label(I18n.Tr("fm_font_transform"), KeyViewerUiTheme.EditorSectionTitleStyle);
            GUILayout.BeginHorizontal();
            bool lower = (flags & 8) != 0;
            bool upper = (flags & 16) != 0;
            bool smallCaps = (flags & 32) != 0;
            bool superscript = (flags & 128) != 0;
            bool subscript = (flags & 256) != 0;
            bool newLower = KeyViewerUiTheme.Switch(lower, I18n.Tr("fm_font_lowercase"));
            bool newUpper = KeyViewerUiTheme.Switch(upper, I18n.Tr("fm_font_uppercase"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool newSmallCaps = KeyViewerUiTheme.Switch(smallCaps, I18n.Tr("fm_font_smallcaps"));
            bool newSuperscript = KeyViewerUiTheme.Switch(superscript, I18n.Tr("fm_font_superscript"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool newSubscript = KeyViewerUiTheme.Switch(subscript, I18n.Tr("fm_font_subscript"));
            mask |= (newLower ? 8 : 0) | (newUpper ? 16 : 0) | (newSmallCaps ? 32 : 0)
                | (newSuperscript ? 128 : 0) | (newSubscript ? 256 : 0);
            GUILayout.EndHorizontal();
            if (mask != flags)
            {
                foreach (FmNode n in editorSelection) n.FontStyleFlags = mask;
                EditorPropertyChanged();
            }
        }

        private void DrawEditorCountFontStyle(FmNode first)
        {
            int flags = first.CountFontStyleFlags;
            bool mixed = false;
            for (int i = 1; i < editorSelection.Count; i++)
                if (editorSelection[i].CountFontStyleFlags != flags) { mixed = true; break; }

            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr("fm_count_font_style"), KeyViewerUiTheme.EditorSectionTitleStyle);
            GUILayout.FlexibleSpace();
            if (mixed) GUILayout.Label("—", KeyViewerUiTheme.EditorMutedStyle, GUILayout.Width(20f));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            bool newBold = KeyViewerUiTheme.Switch((flags & 1) != 0, I18n.Tr("fm_font_bold"));
            bool newItalic = KeyViewerUiTheme.Switch((flags & 2) != 0, I18n.Tr("fm_font_italic"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool newUnderline = KeyViewerUiTheme.Switch((flags & 4) != 0, I18n.Tr("fm_font_underline"));
            bool newStrike = KeyViewerUiTheme.Switch((flags & 64) != 0, I18n.Tr("fm_font_strikethrough"));
            int mask = (newBold ? 1 : 0) | (newItalic ? 2 : 0) | (newUnderline ? 4 : 0) | (newStrike ? 64 : 0);
            GUILayout.EndHorizontal();

            GUILayout.Label(I18n.Tr("fm_font_transform"), KeyViewerUiTheme.EditorSectionTitleStyle);
            GUILayout.BeginHorizontal();
            bool newLower = KeyViewerUiTheme.Switch((flags & 8) != 0, I18n.Tr("fm_font_lowercase"));
            bool newUpper = KeyViewerUiTheme.Switch((flags & 16) != 0, I18n.Tr("fm_font_uppercase"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool newSmallCaps = KeyViewerUiTheme.Switch((flags & 32) != 0, I18n.Tr("fm_font_smallcaps"));
            bool newSuperscript = KeyViewerUiTheme.Switch((flags & 128) != 0, I18n.Tr("fm_font_superscript"));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            bool newSubscript = KeyViewerUiTheme.Switch((flags & 256) != 0, I18n.Tr("fm_font_subscript"));
            mask |= (newLower ? 8 : 0) | (newUpper ? 16 : 0) | (newSmallCaps ? 32 : 0)
                | (newSuperscript ? 128 : 0) | (newSubscript ? 256 : 0);
            GUILayout.EndHorizontal();
            if (mask != flags)
            {
                foreach (FmNode n in editorSelection) n.CountFontStyleFlags = mask;
                EditorPropertyChanged();
            }
        }

        // ---- Inline "?" help markers on editor property rows / 编辑器属性行的行内「?」帮助 ----
        // Click the small self-drawn "?" to toggle a word-wrapped HelpBox under that row.
        // Pure IMGUI — no image assets, identical in both loader variants. The open-state set
        // is keyed by help key, so sibling rows sharing one key (e.g. rain width/height/speed)
        // share one explanation. / 点击行内自绘小「?」，在该行下方展开/收起自动换行的说明框。
        // 纯 IMGUI 自绘，无图片资源，双加载器变体一致。展开状态按帮助键记录——共用同一键的
        // 兄弟行（如雨滴宽/高/速度）共享同一段说明。
        private readonly HashSet<string> fmOpenHelpKeys = new HashSet<string>();
        private static GUIStyle fmHelpButtonStyle;
        private static GUIStyle fmHelpLabelStyle;
        private static GUIStyle fmHelpBoxStyle;

        /// <summary>The "?" toggle itself — call INSIDE the row's horizontal. /
        /// 「?」开关按钮本体——须在该行的 horizontal 内调用。</summary>
        private void DrawEditorHelpMarker(string helpKey)
        {
            if (string.IsNullOrEmpty(helpKey)) return;
            if (fmHelpButtonStyle == null)
            {
                fmHelpButtonStyle = new GUIStyle(GUI.skin.button)
                {
                    fontSize = 11,
                    alignment = TextAnchor.MiddleCenter,
                    margin = new RectOffset(1, 1, 1, 1),
                    padding = new RectOffset(0, 0, 0, 0)
                };
            }
            // GUILayoutOption is a CLASS, so Width()/Height() here allocated two of them on every
            // call — and this runs on essentially every property row (the float/toggle/percent/text
            // and colour field helpers all end with it), which is ~31 rows on a default selection and
            // more once node-level overrides are switched on. The size never varies, so build them
            // once. Instance fields, not static: a static GUILayoutOption would drag
            // UnityEngine.IMGUIModule into this type's static ctor and make every caller that never
            // draws the editor require it (the Harness exposes this immediately).
            // `GUILayoutOption` 是 **class**，故这里的 Width()/Height() 每次调用分配两个——而它几乎在
            // **每一行**属性上都会跑（浮点/toggle/百分比/文本/颜色这几个字段帮助函数都以它收尾），
            // 默认选区即约 31 行，打开节点级覆盖项后更多。尺寸从不变化，故只建一次。
            // 用**实例**字段而非静态：静态 GUILayoutOption 会把 UnityEngine.IMGUIModule 拖进本类型
            // 的静态构造，使从不绘制编辑器的调用方也需要它（Harness 会立刻暴露这一点）。
            if (GUILayout.Button("?", fmHelpButtonStyle, fmHelpMarkerWidth, fmHelpMarkerHeight))
            {
                if (!fmOpenHelpKeys.Remove(helpKey)) fmOpenHelpKeys.Add(helpKey);
            }
        }

        private readonly GUILayoutOption fmHelpMarkerWidth = GUILayout.Width(18f);
        private readonly GUILayoutOption fmHelpMarkerHeight = GUILayout.Height(18f);
        // The property panel's label and edit-field widths. GUILayoutOption is a CLASS, so these
        // were being allocated on every one of the ~31 rows, on every Layout and every Repaint.
        // The sizes never vary. Instance fields, not static — a static GUILayoutOption would drag
        // UnityEngine.IMGUIModule into this type's static ctor.
        // 属性面板的标签宽度与编辑框宽度。`GUILayoutOption` 是 **class**，故此前这约 31 行**每一行**、
        // 每次 Layout 每次 Repaint 都在分配。尺寸从不变化。用**实例**字段而非静态——静态会把
        // UnityEngine.IMGUIModule 拖进本类型的静态构造。
        private readonly GUILayoutOption EditorFieldLabelWidth = GUILayout.Width(96f);
        private readonly GUILayoutOption EditorFieldEditWidth = GUILayout.Width(110f);

        /// <summary>The expanded explanation — call AFTER the row's horizontal ends. /
        /// 展开的说明文本——须在该行 horizontal 结束后调用。</summary>
        private void DrawEditorHelpBox(string helpKey)
        {
            if (string.IsNullOrEmpty(helpKey) || !fmOpenHelpKeys.Contains(helpKey)) return;
            if (fmHelpLabelStyle == null)
                fmHelpLabelStyle = new GUIStyle(GUI.skin.label) { wordWrap = true, fontSize = 11 };
            // Derive from GUI.skin.box, NOT the named "HelpBox" — that style exists only in
            // Unity's EDITOR skin; the game's runtime GameSkin doesn't carry it, and the
            // by-name lookup spammed "Unable to find style 'HelpBox'" every IMGUI event.
            // / 从 GUI.skin.box 派生而非按名字取 "HelpBox"——后者只存在于 Unity 编辑器皮肤，
            // 游戏运行时的 GameSkin 没有，按名查找会在每个 IMGUI 事件刷找不到样式的错误。
            if (fmHelpBoxStyle == null)
                fmHelpBoxStyle = new GUIStyle(GUI.skin.box) { padding = new RectOffset(6, 6, 4, 4) };
            GUILayout.BeginHorizontal();
            GUILayout.BeginVertical(fmHelpBoxStyle);
            GUILayout.Label(I18n.Tr(helpKey), fmHelpLabelStyle);
            GUILayout.EndVertical();
            GUILayout.EndHorizontal();
        }

        /// <summary>Toggle row. `after` decides what follows the apply callback: by default the
        /// generic full-rebuild property change, but callers that already did their own (or that
        /// deliberately do NOT need a rebuild) pass the right one. The old unconditional
        /// EditorPropertyChanged() here silently undid every in-place refresh — EditorOnlyChanged
        /// for the editor-only flag, and the colour/gradient/glow/text-gradient handlers — so
        /// `fm_unselectable` still tore the whole overlay down despite the dedicated no-rebuild
        /// path added for it, and several call sites ran the callback twice (a second full-document
        /// snapshot plus a second teardown per click). / 开关行。`after` 决定 apply 回调之后做什么：
        /// 默认走通用的整层重建属性变更，但已自行处理（或**刻意**不需重建）的调用方要传入对应的那
        /// 个。此处此前无条件调用 EditorPropertyChanged()，悄悄抵消了所有就地刷新路径——
        /// 专为此加的不重建路径被架空，`fm_unselectable` 仍会拆掉整层覆盖层，且若干调用点会
        /// 跑两遍回调（每次点击多一次整档快照与多一次拆解）。
        /// </summary>
        private void DrawEditorToggle(string label, bool value, Action<bool> apply, string helpKey = null, Action after = null)
        {
            GUILayout.BeginHorizontal();
            bool newValue = KeyViewerUiTheme.Switch(value, label);
            DrawEditorHelpMarker(helpKey);
            GUILayout.EndHorizontal();
            DrawEditorHelpBox(helpKey);
            if (newValue == value) return;
            editorInPlaceRefresh = false;
            apply(newValue);
            if (after != null) after();
            else if (!editorInPlaceRefresh) EditorPropertyChanged();
            editorInPlaceRefresh = false;
        }

        /// <summary>No-op "after" for call sites whose apply callback already did all the work. /
        /// apply 回调已完成全部工作的调用点所用的空「之后」动作。</summary>
        private static void EditorNothing() { }

        private void DrawEditorTextField(string label, string ctrl, string value, Action<string> apply, string helpKey = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, EditorFieldLabelWidth);
            DrawEditorHelpMarker(helpKey);
            string text = TextInputField(ctrl, value ?? "", GUILayout.MinWidth(120f));
            GUILayout.EndHorizontal();
            DrawEditorHelpBox(helpKey);
            if (!string.Equals(text, value ?? "", StringComparison.Ordinal)) apply(text ?? "");
        }

        /// <summary>Multi-aware float field. When the selection DISAGREES on the value the field
        /// shows "—" — the active node's value can no longer masquerade as the group's and get
        /// mass-applied by an accidental commit. "—" never parses; typing a number applies it to
        /// the whole selection. Uniform selections behave exactly as before.
        /// / 多选感知浮点字段。选区在该值上不一致时显示"—"——活动节点的值不再冒充组值、也不会
        /// 被一次意外提交群体覆盖；"—"永不解析，输入数字即应用到全部。一致时行为与从前相同。
        /// </summary>
        /// <summary>Every apply callback MUST end with a notifier: EditorPropertyChanged for
        /// geometry/animation and EditorColorPropertyChanged for the cached-font-material text style.
        /// The field itself only writes the node, so a callback that forgets leaves the edit neither
        /// saved nor re-rendered — the box shows the new number while the overlay keeps the old
        /// rendering, and the value is lost if the game exits before some unrelated action happens to
        /// save. Fifteen call sites had exactly that gap (the eight per-node text-style floats plus
        /// press-animation duration and the six rain/ghost-rain geometry fields), while every sibling
        /// field around them notified; the controls looked inert. /
        /// 每个 apply 回调都**必须**以通知收尾：几何/动画用 EditorPropertyChanged，缓存字体材质的
        /// 文字样式用 EditorColorPropertyChanged。字段本身只写入节点，回调漏掉通知就既不入栈存盘、
        /// 也不重绘覆盖层——输入框显示新数字、渲染却维持旧值，且在别的操作碰巧保存前退出游戏就
        /// 丢失改动。共有十五处正是这个缺口（八处节点文字样式浮点，外加按压动画时长与六个雨滴/
        /// 鬼雨几何字段），而它们周边的同类字段全都发了通知；这些控件看起来像坏的。
        /// </summary>
        private void DrawEditorFloatField(string label, string ctrl, Func<FmNode, float> get, Action<float> apply,
            string helpKey = null, FmNode basis = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, EditorFieldLabelWidth);
            DrawEditorHelpMarker(helpKey);
            // The display basis must match whatever the apply callback uses as its reference —
            // see the X/Y fields, which apply a delta from the ACTIVE node. / 显示基准必须与
            // apply 回调所用的参照节点一致（X/Y 字段按活动节点求差）。
            float v0 = get(basis ?? editorSelection[0]);
            bool mixed = false;
            // When a basis node is given it IS the displayed reference, so index 0 must take part
            // in the mixed scan — the old `i = 1` start assumed v0 was editorSelection[0]'s own
            // value. With an active-node basis (X/Y rows) a Ctrl-multi-select whose first member
            // differs from the active node showed no "—" marker even though the values differed,
            // and typing then mass-applied a delta the marker exists to warn about.
            // 传入基准节点时它就是显示参照，索引 0 必须参与混合扫描——旧的 `i = 1` 起点只在 v0
            // 恰为 editorSelection[0] 自身值时成立。以活动节点为基准（X/Y 行）时，若 Ctrl 多选的
            // 首个成员与活动节点不同，值不同却显示不出「—」标记，输入后会整体施加一个本该被
            // 标记警告的差值。
            for (int i = basis != null ? 0 : 1; i < editorSelection.Count; i++)
            {
                if (Math.Abs(get(editorSelection[i]) - v0) > 0.001f)
                {
                    mixed = true;
                    break;
                }
            }
            // "R" round-trips exactly, so merely DRAWING the field can never differ from the value
            // it shows. The old "0.##" seed rounded: a node dragged to X=100.3333 rendered as
            // "100.33", the parse-back differed by more than the 0.001 threshold, and the field
            // therefore "committed" on EVERY Layout/Repaint — silently truncating the value, and
            // running the apply callback (history push + save + full overlay rebuild) once per
            // such field per repaint, i.e. dozens of full teardowns in a single frame. "R" can
            // also be long, so keep the width and fall back to a shorter form when it is huge.
            // "R" 可精确往返，因此**仅仅绘制**该字段永远不会与它显示的值不同。旧的 "0.##" 会
            // 四舍五入：被拖到 X=100.3333 的节点渲染为 "100.33"，回解后差异超过 0.001 阈值，
            // 于是该字段在**每个** Layout/Repaint 都"提交"一次——静默截断数值，并在每次重绘中
            // 对每个此类字段跑一遍 apply 回调（压历史 + 存盘 + 整层重建），即单帧数十次完整拆解。
            // "R" 可能较长，故限制显示宽度，过长时退回较短的写法。
            string seed = mixed ? "—" : FormatFloatForDisplayCached(ctrl, v0);
            string text = TextInputField(ctrl, seed, EditorFieldEditWidth);
            // Strip the mixed marker before parsing: clicking in and typing leaves "—60", which
            // never parsed — the primary multi-select flow (select many, type one value, all
            // apply) was dead. / 解析前剥掉混合标记：点击后直接输入会留下"—60"，此前永不解析
            // ——多选的主流程（选一堆、输一个值、全体生效）等于失效。
            // Guard on a text change AND a numeric change. The text gate keeps "the user typed
            // something" as the trigger; the numeric gate stops an equivalent RE-SPELLING of the
            // stored value from applying. The seed is "R"-formatted (round-trip exact), so text
            // differing while the value does not is exactly the "100.0"/"+5"/"5e1" case — and
            // without the numeric gate every one of those re-ran apply on EVERY Layout/Repaint
            // while the caret stayed in the field: each apply is a history push + save + full
            // ResetKeyViewer teardown (all rain cleared), i.e. several full rebuilds per frame.
            // "R" removed the rounding that originally justified text-only comparison; comparing
            // values is safe again and is what actually bounds the loop. When the field is mixed,
            // v0 is just one node's value, so a typed value is applied whenever it was committed.
            // 以「文本变化**且**数值变化」为闸。文本闸保留「用户确实输入了内容」这一触发；数值闸
            // 挡住对已存值的**等值改写**。种子是 "R" 格式（精确往返），故「文本不同而数值相同」
            // 恰好就是 "100.0"/"+5"/"5e1" 这类情形——没有数值闸时，光标停在字段里的每一帧都会
            // 重跑 apply：每次 apply = 压历史 + 存盘 + 整个 ResetKeyViewer 拆解（雨滴全清），即
            // 每帧数次完整重建。"R" 已消除当初促成「只比文本」的四舍五入问题，现在比较数值既
            // 安全、也正是掐断这个循环的手段。混合态下 v0 只是某个节点的值，故提交了输入就施加。
            string stripped = text.Replace("—", "").Trim();
            if (stripped != seed && float.TryParse(stripped, out float parsed) && IsFiniteFloat(parsed))
            {
                if (mixed || Math.Abs(parsed - v0) > 0.001f)
                    apply(parsed);
            }
            GUILayout.EndHorizontal();
            DrawEditorHelpBox(helpKey);
        }

        /// <summary>Shortest representation of a float that parses back to the same value, so the
        /// editor never shows a number different from the one it would commit. / 能回解为同一值的
        /// 最短浮点表示，使编辑器显示的数与它会提交的数永不不同。</summary>
        /// <summary>Per-field cache for the float display, keyed by the field's control name.
        ///
        /// The pure FormatFloatForDisplay above runs v.ToString("R") and can allocate two strings
        /// (the long form plus the 6-decimal fallback) for a tiny value. With ~31 fields on the
        /// property panel that is ~31 strings per Layout and ~31 per Repaint, every frame the
        /// editor is open — and the Layout and Repaint of one frame carry the SAME value, so the
        /// second one is pure waste.
        ///
        /// The cache is keyed by the control name, which is already unique per field per node
        /// ("fme_x_17") and is the identity TextInputField uses for its own buffer. Comparing the
        /// float means a genuine edit still re-formats. As with the colour channels, a name that
        /// cannot be numbered simply falls through to the uncached path.
        ///
        /// 按**每个字段**缓存的浮点显示，以该字段的控件名为键。
        ///
        /// 上面那个纯函数 `FormatFloatForDisplay` 会跑 `v.ToString("R")`，而极小值还可能再分配一个
        /// 6 位小数的回退串。属性面板约 31 个字段，即编辑器开着时**每帧**每次 Layout 约 31 个、
        /// 每次 Repaint 再约 31 个字符串——而同一帧的 Layout 与 Repaint 带着**同一个**值，第二次
        /// 纯属浪费。
        ///
        /// 缓存以控件名为键——它本就是每字段每节点唯一的（"fme_x_17"），且正是 `TextInputField`
        /// 标识自身缓冲区的那个身份。比较的是 float，故真的编辑过仍会重新格式化。与取色器的通道
        /// 一样：无法解析出编号的名字直接落到未缓存路径。
        /// </summary>
        private string FormatFloatForDisplayCached(string ctrl, float v)
        {
            int i = editorFloatEchoIndex(ctrl);
            if (i < 0) return FormatFloatForDisplay(v);
            if (editorFloatEchoText[i] != null && editorFloatEchoValue[i] == v)
                return editorFloatEchoText[i];
            string s = FormatFloatForDisplay(v);
            editorFloatEchoValue[i] = v;
            editorFloatEchoText[i] = s;
            return s;
        }

        private static readonly float[] editorFloatEchoValue = CreateFloatEchoValues();
        private static readonly string[] editorFloatEchoText = new string[EditorFloatEchoSlots];
        private const int EditorFloatEchoSlots = 128;

        private static float[] CreateFloatEchoValues()
        {
            float[] v = new float[EditorFloatEchoSlots];
            for (int i = 0; i < v.Length; i++) v[i] = float.NaN;
            return v;
        }

        /// <summary>Take the trailing integer of a control name as the cache slot. A float can never
        /// be NaN coming out of a slider or a parse (both are finite-checked), so NaN doubles as
        /// "nothing cached yet". / 取控件名结尾的整数作为缓存槽。滑块或解析出来的浮点不可能是 NaN
        /// （两者都做过有限性检查），故 NaN 兼作「尚未缓存」标记。</summary>
        private static int editorFloatEchoIndex(string ctrl)
        {
            if (ctrl == null) return -1;
            int end = ctrl.Length - 1;
            while (end >= 0 && ctrl[end] >= '0' && ctrl[end] <= '9') end--;
            if (end == ctrl.Length - 1 || end < 0) return -1;
            int n = 0;
            for (int i = end + 1; i < ctrl.Length; i++)
            {
                n = n * 10 + (ctrl[i] - '0');
                if (n >= EditorFloatEchoSlots) return -1;
            }
            return n;
        }

        private static string FormatFloatForDisplay(float v)
        {
            if (float.IsNaN(v) || float.IsInfinity(v)) return "0";
            string s = v.ToString("R");
            // A very small value can round-trip to an absurdly long string; fall back to the
            // 6-decimal form rather than blowing out the 110px field. / 极小值可能往返成长串；退回
            // 6 位小数形式而不是撑爆 110px 的输入框。
            if (s.Length > 14)
            {
                string shorter = v.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture);
                if (float.TryParse(shorter, System.Globalization.NumberStyles.Float,
                        System.Globalization.CultureInfo.InvariantCulture, out float back)
                    && back == v) return shorter;
            }
            return s;
        }

        private void DrawEditorPercentField(string label, string ctrl, Func<FmNode, float> getNormalized,
            Action<float> applyNormalized, string helpKey = null)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(label, EditorFieldLabelWidth);
            DrawEditorHelpMarker(helpKey);
            float value = getNormalized(editorSelection[0]);
            if (float.IsNaN(value) || float.IsInfinity(value)) value = 0f;
            bool mixed = false;
            for (int i = 1; i < editorSelection.Count; i++)
            {
                float other = getNormalized(editorSelection[i]);
                if (float.IsNaN(other) || float.IsInfinity(other) || Mathf.Abs(other - value) > 0.001f)
                {
                    mixed = true;
                    break;
                }
            }
            string text = TextInputField(ctrl, mixed ? "—" : (value * 100f).ToString("0.##"), EditorFieldEditWidth);
            if (float.TryParse(text.Replace("—", "").Trim(), out float percent) && IsFiniteFloat(percent))
            {
                float normalized = Mathf.Clamp01(percent / 100f);
                if (mixed || Mathf.Abs(normalized - value) > 0.001f) applyNormalized(normalized);
            }
            GUILayout.EndHorizontal();
            DrawEditorHelpBox(helpKey);
        }

        private void DrawEditorColorField(string label, float[] arr, Color fallback, Action<float[]> apply)
        {
            Color cur = NodeColor(arr, fallback);
            // Own control-name namespace: the settings window draws colour pickers too and resets
            // the shared sequence counter, so a shared "cpi_" prefix would have both windows'
            // Hex/RGB fields share one text buffer and one focus identity.
            // 独立的控件名命名空间：设置窗口同样绘制取色器并会重置共用计数器，前缀相同会让两个
            // 窗口的 Hex/RGB 输入框共用同一份缓冲与焦点身份。
            Color next = DrawColorPicker(label, cur, fallback, "fme_cpi_");
            if (next != cur)
            {
                apply(new[] { next.r, next.g, next.b, next.a });
                // Colours never need the overlay rebuilt — see EditorColorPropertyChanged.
                // 颜色永远不需要重建覆盖层——见 EditorColorPropertyChanged。
                EditorColorPropertyChanged();
            }
        }

        /// <summary>Per-node text outline / shadow. Off (the default) follows the global Display-tab
        /// style; turning it on seeds every field from the CURRENT globals first, so the node keeps
        /// the look it had and the user only changes what they came for — the same
        /// seed-then-override flow the rain overrides use. / 节点级文字描边/阴影。关闭（默认）跟随
        /// 显示页的全局样式；开启时先用「当前全局值」填充每个字段，使节点保持原有观感，用户只改
        /// 自己关心的项——与雨滴覆盖同款「先填充再覆盖」流程。</summary>
        private void DrawEditorTextStyleSection(FmNode first)
        {
            DrawEditorToggle(I18n.Tr("fm_text_style_custom"), first.UseCustomTextStyle, v =>
            {
                foreach (FmNode n in editorSelection)
                {
                    n.UseCustomTextStyle = v;
                    if (v) SeedTextStyleFromGlobals(n);
                }
            }, "fm_help_text_style_custom");
            // Foreground blur override. INDEPENDENT of the text-style block below: a node may blur
            // its own text without taking over the outline/shadow. While off, the node follows the
            // global setting.
            // 前景模糊覆盖。与下面的文字样式块**互相独立**：节点可以只模糊自己的文字而不接管描边/
            // 阴影。关闭时跟随全局设置。
            DrawEditorToggle(I18n.Tr("fm_foreground_blur_node"), first.UseForegroundBlur, v =>
            {
                foreach (FmNode n in editorSelection) n.UseForegroundBlur = v;
                EditorColorPropertyChanged();
            }, "fm_help_foreground_blur_node", EditorNothing);
            if (first.UseForegroundBlur)
            {
                DrawEditorFloatField(I18n.Tr("fm_foreground_blur_radius"), "fme_fbr_" + first.Id,
                    n => n.ForegroundBlurRadius,
                    v =>
                    {
                        foreach (FmNode n in editorSelection) n.ForegroundBlurRadius = v;
                        EditorColorPropertyChanged();
                    }, "fm_help_foreground_blur_node");
            }
            if (!first.UseCustomTextStyle)
            {
                GUILayout.Label("<i>" + I18n.Tr("fm_text_style_following_global") + "</i>");
                return;
            }

            // Label text / 标签文字
            GUILayout.Label(I18n.Tr("fm_key_text_style"));
            DrawEditorToggle(I18n.Tr("fm_text_outline"), first.KeyTextOutlineEnabled, v =>
            {
                foreach (FmNode n in editorSelection) n.KeyTextOutlineEnabled = v;
            }, "fm_help_text_outline");
            if (first.KeyTextOutlineEnabled)
            {
                DrawEditorColorField(I18n.Tr("fm_text_outline_color"), first.KeyTextOutlineColor, Settings.Data.KeyTextOutlineColor,
                    arr => { foreach (FmNode n in editorSelection) n.KeyTextOutlineColor = arr; });
                DrawEditorFloatField(I18n.Tr("fm_text_outline_thickness"), "fme_kot_" + first.Id, n => n.KeyTextOutlineThickness, v =>
                {
                    foreach (FmNode n in editorSelection) n.KeyTextOutlineThickness = Mathf.Clamp(v, 0f, 1f);
                    // Text style is baked into the cached font material — this is the in-place path the
                    // colour fields already use (see EditorColorPropertyChanged). /
                    // 文字样式烙在缓存字体材质里——这正是颜色字段已用的就地路径（见 EditorColorPropertyChanged）。
                    EditorColorPropertyChanged();
                }, "fm_help_text_outline");
            }
            DrawEditorToggle(I18n.Tr("fm_text_shadow"), first.KeyTextShadowEnabled, v =>
            {
                foreach (FmNode n in editorSelection) n.KeyTextShadowEnabled = v;
            }, "fm_help_text_shadow");
            if (first.KeyTextShadowEnabled)
            {
                DrawEditorColorField(I18n.Tr("fm_text_shadow_color"), first.KeyTextShadowColor, Settings.Data.KeyTextShadowColor,
                    arr => { foreach (FmNode n in editorSelection) n.KeyTextShadowColor = arr; });
                DrawEditorFloatField(I18n.Tr("fm_text_shadow_offset_x"), "fme_ksx_" + first.Id, n => n.KeyTextShadowOffsetX, v =>
                {
                    foreach (FmNode n in editorSelection) n.KeyTextShadowOffsetX = Mathf.Clamp(v, -20f, 20f);
                    // Text style is baked into the cached font material — this is the in-place path the
                    // colour fields already use (see EditorColorPropertyChanged). /
                    // 文字样式烙在缓存字体材质里——这正是颜色字段已用的就地路径（见 EditorColorPropertyChanged）。
                    EditorColorPropertyChanged();
                }, "fm_help_text_shadow");
                DrawEditorFloatField(I18n.Tr("fm_text_shadow_offset_y"), "fme_ksy_" + first.Id, n => n.KeyTextShadowOffsetY, v =>
                {
                    foreach (FmNode n in editorSelection) n.KeyTextShadowOffsetY = Mathf.Clamp(v, -20f, 20f);
                    // Text style is baked into the cached font material — this is the in-place path the
                    // colour fields already use (see EditorColorPropertyChanged). /
                    // 文字样式烙在缓存字体材质里——这正是颜色字段已用的就地路径（见 EditorColorPropertyChanged）。
                    EditorColorPropertyChanged();
                }, "fm_help_text_shadow");
                DrawEditorFloatField(I18n.Tr("fm_text_shadow_softness"), "fme_kss_" + first.Id, n => n.KeyTextShadowSoftness, v =>
                {
                    foreach (FmNode n in editorSelection) n.KeyTextShadowSoftness = Mathf.Clamp(v, 0f, 64f);
                    // Text style is baked into the cached font material — this is the in-place path the
                    // colour fields already use (see EditorColorPropertyChanged). /
                    // 文字样式烙在缓存字体材质里——这正是颜色字段已用的就地路径（见 EditorColorPropertyChanged）。
                    EditorColorPropertyChanged();
                }, "fm_help_text_shadow");
            }

            // Count text / 计数文字
            GUILayout.Label(I18n.Tr("fm_count_text_style"));
            DrawEditorToggle(I18n.Tr("fm_text_outline"), first.CountTextOutlineEnabled, v =>
            {
                foreach (FmNode n in editorSelection) n.CountTextOutlineEnabled = v;
            }, "fm_help_text_outline");
            if (first.CountTextOutlineEnabled)
            {
                DrawEditorColorField(I18n.Tr("fm_text_outline_color"), first.CountTextOutlineColor, Settings.Data.CountTextOutlineColor,
                    arr => { foreach (FmNode n in editorSelection) n.CountTextOutlineColor = arr; });
                DrawEditorFloatField(I18n.Tr("fm_text_outline_thickness"), "fme_cot_" + first.Id, n => n.CountTextOutlineThickness, v =>
                {
                    foreach (FmNode n in editorSelection) n.CountTextOutlineThickness = Mathf.Clamp(v, 0f, 1f);
                    // Text style is baked into the cached font material — this is the in-place path the
                    // colour fields already use (see EditorColorPropertyChanged). /
                    // 文字样式烙在缓存字体材质里——这正是颜色字段已用的就地路径（见 EditorColorPropertyChanged）。
                    EditorColorPropertyChanged();
                }, "fm_help_text_outline");
            }
            DrawEditorToggle(I18n.Tr("fm_text_shadow"), first.CountTextShadowEnabled, v =>
            {
                foreach (FmNode n in editorSelection) n.CountTextShadowEnabled = v;
            }, "fm_help_text_shadow");
            if (first.CountTextShadowEnabled)
            {
                DrawEditorColorField(I18n.Tr("fm_text_shadow_color"), first.CountTextShadowColor, Settings.Data.CountTextShadowColor,
                    arr => { foreach (FmNode n in editorSelection) n.CountTextShadowColor = arr; });
                DrawEditorFloatField(I18n.Tr("fm_text_shadow_offset_x"), "fme_csx_" + first.Id, n => n.CountTextShadowOffsetX, v =>
                {
                    foreach (FmNode n in editorSelection) n.CountTextShadowOffsetX = Mathf.Clamp(v, -20f, 20f);
                    // Text style is baked into the cached font material — this is the in-place path the
                    // colour fields already use (see EditorColorPropertyChanged). /
                    // 文字样式烙在缓存字体材质里——这正是颜色字段已用的就地路径（见 EditorColorPropertyChanged）。
                    EditorColorPropertyChanged();
                }, "fm_help_text_shadow");
                DrawEditorFloatField(I18n.Tr("fm_text_shadow_offset_y"), "fme_csy_" + first.Id, n => n.CountTextShadowOffsetY, v =>
                {
                    foreach (FmNode n in editorSelection) n.CountTextShadowOffsetY = Mathf.Clamp(v, -20f, 20f);
                    // Text style is baked into the cached font material — this is the in-place path the
                    // colour fields already use (see EditorColorPropertyChanged). /
                    // 文字样式烙在缓存字体材质里——这正是颜色字段已用的就地路径（见 EditorColorPropertyChanged）。
                    EditorColorPropertyChanged();
                }, "fm_help_text_shadow");
                DrawEditorFloatField(I18n.Tr("fm_text_shadow_softness"), "fme_css_" + first.Id, n => n.CountTextShadowSoftness, v =>
                {
                    foreach (FmNode n in editorSelection) n.CountTextShadowSoftness = Mathf.Clamp(v, 0f, 64f);
                    // Text style is baked into the cached font material — this is the in-place path the
                    // colour fields already use (see EditorColorPropertyChanged). /
                    // 文字样式烙在缓存字体材质里——这正是颜色字段已用的就地路径（见 EditorColorPropertyChanged）。
                    EditorColorPropertyChanged();
                }, "fm_help_text_shadow");
            }

            if (GUILayout.Button(I18n.Tr("fm_text_style_follow_global"), GUILayout.MinWidth(110f)))
            {
                foreach (FmNode n in editorSelection) n.UseCustomTextStyle = false;
                EditorPropertyChanged();
            }
        }

        /// <summary>Named-easing picker for the editor. Unlike the settings window's version this one
        /// lives inside the scrolling property panel, so it renders a flat button grid instead of a
        /// nested scroll view (a scroll view inside a scroll view is unusable with a mouse wheel).
        /// / 编辑器用的命名缓动选择器。与设置窗口的版本不同，它位于可滚动的属性面板内，故渲染为平铺
        /// 按钮网格而非嵌套滚动区（滚动区套滚动区用滚轮根本没法操作）。</summary>
        private void DrawEditorEasingSelector(string ctrl, string current, Action<string> apply, string labelKey = "press_anim_easing")
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(I18n.Tr(labelKey), EditorFieldLabelWidth);
            string shown = Util.KvEasing.Normalize(current);
            if (GUILayout.Button(shown, GUILayout.Width(140f)))
                fmEasingPicker = fmEasingPicker == ctrl ? null : ctrl;
            GUILayout.EndHorizontal();
            if (fmEasingPicker != ctrl) return;

            // Two per row: a curve preview needs real width to be readable, and 27 entries at two per
            // row is 14 rows — acceptable inside the panel's own scroll view. / 每行两个：曲线预览需要
            // 真实宽度才可读，27 个条目每行两个共 14 行——在面板自身的滚动区内可以接受。
            GUILayout.BeginVertical("box");
            for (int i = 0; i < Util.KvEasing.Names.Length; i += 2)
            {
                GUILayout.BeginHorizontal();
                DrawEditorEasingCell(Util.KvEasing.Names[i], shown, apply);
                if (i + 1 < Util.KvEasing.Names.Length)
                    DrawEditorEasingCell(Util.KvEasing.Names[i + 1], shown, apply);
                GUILayout.EndHorizontal();
            }
            GUILayout.EndVertical();
        }

        private void DrawEditorEasingCell(string name, string shown, Action<string> apply)
        {
            bool selected = string.Equals(name, shown, StringComparison.OrdinalIgnoreCase);
            if (GUILayout.Button((selected ? "✓ " : "  ") + name, GUILayout.MinWidth(120f)))
            {
                apply(name);
                fmEasingPicker = null;
                EditorPropertyChanged();
            }
            DrawEasingCurve(new Rect(GUILayoutUtility.GetRect(46f, 18f).position, new Vector2(46f, 18f)), name);
        }

        /// <summary>Seed a node's text-style override from the current global settings — called when
        /// the user first turns the override on, so enabling it never changes the rendered text.
        /// / 用当前全局设置填充节点的文字样式覆盖——用户首次开启覆盖时调用，使开启动作本身绝不改变
        /// 已渲染的文字。</summary>
        private static void SeedTextStyleFromGlobals(FmNode n)
        {
            ProfileData d = Settings.Data;
            n.KeyTextOutlineEnabled = d.EnableKeyTextOutline;
            n.KeyTextOutlineColor = ColorArray(d.KeyTextOutlineColor);
            n.KeyTextOutlineThickness = d.KeyTextOutlineThickness;
            n.KeyTextShadowEnabled = d.EnableKeyTextShadow;
            n.KeyTextShadowColor = ColorArray(d.KeyTextShadowColor);
            n.KeyTextShadowOffsetX = d.KeyTextShadowOffsetX;
            n.KeyTextShadowOffsetY = d.KeyTextShadowOffsetY;
            n.KeyTextShadowSoftness = d.KeyTextShadowSoftness;
            n.CountTextOutlineEnabled = d.EnableCountTextOutline;
            n.CountTextOutlineColor = ColorArray(d.CountTextOutlineColor);
            n.CountTextOutlineThickness = d.CountTextOutlineThickness;
            n.CountTextShadowEnabled = d.EnableCountTextShadow;
            n.CountTextShadowColor = ColorArray(d.CountTextShadowColor);
            n.CountTextShadowOffsetX = d.CountTextShadowOffsetX;
            n.CountTextShadowOffsetY = d.CountTextShadowOffsetY;
            n.CountTextShadowSoftness = d.CountTextShadowSoftness;
        }

        private static float[] ColorArray(Color c) => new[] { c.r, c.g, c.b, c.a };

        /// <summary>Set by every in-place refresh handler below. DrawEditorToggle resets it before
        /// the apply callback and skips the generic full rebuild when a handler already ran — so a
        /// toggle wired to a glow/gradient/colour/text-gradient refresh does NOT additionally tear
        /// down and rebuild the whole overlay, and does not push a second document snapshot.
        /// / 下方每个就地刷新处理器都会置位。DrawEditorToggle 在调用 apply 前清零，并在有处理器
        /// 跑过时跳过通用整层重建——因此接到光效/渐变/颜色/文字渐变刷新的开关**不会**额外拆掉
        /// 重建整层覆盖层，也不会压第二份整档快照。
        /// </summary>
        private bool editorInPlaceRefresh;

        private void EditorGlowPropertyChanged()
        {
            editorInPlaceRefresh = true;
            PushEditorHistoryNudge();
            SaveSettingsFromGui();
            foreach (FmNode node in editorSelection)
            {
                if (node == null) continue;
                ApplyCustomGlow(node, node.RuntimeKey != null && node.RuntimeKey.isPressed);
            }
        }


        private void EditorTextGradientPropertyChanged()
        {
            editorInPlaceRefresh = true;
            // The per-frame "does this document use gradients at all" scan is stamped on the node
            // COUNT, and InvalidateGradientScanCache had no live call site outside its own file.
            // Ticking a node's gradient toggle changes neither the count nor (with
            // editorInPlaceRefresh) does it rebuild the overlay — so HasTextGradientSettings kept
            // answering the stale `false` and TickTextGradients returned immediately: the toggle
            // appeared to do nothing until something else happened to rebuild. The same stale
            // value in the other direction (turning the LAST gradient off) pinned a full
            // per-frame Keys loop for the rest of the session.
            // 「本文件是否用到了渐变」的逐帧扫描按节点**数**打戳，而 InvalidateGradientScanCache 在
            // 自身文件之外没有任何调用点。勾选节点渐变既不改节点数、也不会（因
            // editorInPlaceRefresh）重建覆盖层——于是 HasTextGradientSettings 一直返回陈旧的
            // false，TickTextGradients 立刻返回：勾选看起来毫无作用，直到别的事件碰巧重建。
            // 反方向的陈旧值（关掉最后一个渐变）则让每帧全量遍历 Keys 的开销**永久**钉住。
            InvalidateGradientScanCache();
            PushEditorHistoryNudge();
            SaveSettingsFromGui();
            foreach (FmNode node in editorSelection)
            {
                if (node == null || node.RuntimeKey == null) continue;
                bool pressed = node.RuntimeKey.isPressed;
                if (node.NodeType == 0 || node.NodeType == 3)
                    ApplyCustomKeyColors(node.RuntimeKey, node, pressed);
                else
                    ApplyCustomSpecialColors(node.RuntimeKey, node, pressed);
            }
            TickTextGradients();
        }

        private void EditorGradientPropertyChanged()
        {
            editorInPlaceRefresh = true;
            PushEditorHistoryNudge();
            SaveSettingsFromGui();
            foreach (FmNode node in editorSelection)
            {
                if (node == null) continue;
                bool pressed = node.RuntimeKey != null && node.RuntimeKey.isPressed;
                ApplyCustomBackgroundGradient(node, pressed);
                ApplyCustomOutlineGradient(node, pressed);
            }
        }

        /// <summary>Colour-only property change: refresh every affected visual IN PLACE instead of
        /// rebuilding the whole overlay. Dragging an R/G/B/A slider fires this on every MouseDrag
        /// event (60-120/s), and each one used to run ResetKeyViewer — destroy and recreate every
        /// key GameObject, re-init both shape layers and clear every rain drop. The glow, gradient
        /// and text-gradient fields already had in-place paths; this covers the solid colours too. /
        /// 仅颜色变更：就地刷新受影响的视觉，不再重建整层覆盖层。拖动 R/G/B/A 滑杆时每个
        /// MouseDrag 事件都会触发它（每秒 60-120 次），此前每次都跑一遍 ResetKeyViewer——
        /// 销毁重建所有按键 GameObject、重置两层形状 mesh 并清空全部雨滴。光效、渐变与文字
        /// 渐变字段已有就地路径，此处把实色也纳入。</summary>
        private void EditorColorPropertyChanged()
        {
            editorInPlaceRefresh = true;
            RecalculateCustomTotalCount();
            PushEditorHistoryNudge();
            SaveSettingsFromGui();
            foreach (FmNode node in editorSelection)
            {
                if (node == null) continue;
                bool pressed = node.RuntimeKey != null && node.RuntimeKey.isPressed;
                if (node.RuntimeKey != null)
                {
                    if (node.NodeType == 0 || node.NodeType == 3) ApplyCustomKeyColors(node.RuntimeKey, node, pressed);
                    else ApplyCustomSpecialColors(node.RuntimeKey, node, pressed);
                }
                ApplyCustomGlow(node, pressed);
                ApplyCustomBackgroundGradient(node, pressed);
                ApplyCustomOutlineGradient(node, pressed);
                // Image/video corner tint lives on a BaseMeshEffect, not in the merged mesh —
                // refresh it in place like the gradients above. / 图片/视频四角染色挂在
                // BaseMeshEffect 上而非合并 mesh 里——与上方渐变一样就地刷新。
                if (node.NodeType == 3) RefreshImageCornerGradient(node);
            }
            // Text outline/shadow colours live in the cached font materials (same path the
            // outline-width/softness sliders use). / 文字描边/阴影颜色走缓存字体材质
            // （与描边宽度/柔和度滑杆同一条路径）。
            UpdateAllFonts();
            TickTextGradients();
            // Rain drop colours are baked into each drop when it is created, so in-flight drops keep
            // the old colour. This used to CLEAR them, which meant a colour-slider drag (60-120
            // events/second) walked every key and every live drop 60-120 times AND made the trail
            // visibly pop in and out while dragging. Repainting in place is the same walk at the
            // same cost, without the pop.
            // 雨滴颜色在创建时烙入，在飞的雨滴仍是旧色。此前是**清空**它们——于是一次颜色滑杆拖动
            // （每秒 60-120 次事件）要把每个键及其每滴存活雨滴走 60-120 遍，且拖动过程中轨迹明显
            // 反复弹出。就地重绘是同样的遍历、同样的成本，但没有弹出。
            rainSystem.RefreshDropColors(Keys);
        }

        private void EditorPropertyChanged()
        {
            // CountInTotal is a membership switch; reconcile the global accumulator before the
            // post-change snapshot so a toggle cannot leave Total/KPS state inconsistent.
            // CountInTotal 是成员开关；先重算全局累计值，再记录后置快照，避免切换后 Total 状态漂移。
            RecalculateCustomTotalCount();
            // Property edits are undoable too: record the POST-change state once per change burst
            // (the 0.4s nudge window coalesces slider drags), so Ctrl+Z steps back to the value
            // the edit started from. Without this, Ctrl+Z after a color tweak didn't revert it —
            // it undid the last STRUCTURAL op instead, destroying unrelated work. /
            // 属性修改同样可撤销：每个修改突发记录一次变更后状态（0.4 秒微调窗口合并滑杆拖动），
            // Ctrl+Z 因而回退到该次编辑开始前的值。此前改完颜色按 Ctrl+Z 不会回退——反而会误撤销
            // 上一个结构性操作，破坏无关改动。
            PushEditorHistoryNudge();
            SaveSettingsFromGui();
            // Video entries are generation-stamped and GetOrCreate compares path, loop and
            // bucketed size. Do not release every selected video on unrelated property edits:
            // that needlessly restarts the decoder for opacity/position/color changes. Path and
            // loop changes still force replacement inside GetOrCreate. / 视频条目按代次标记管理，
            // GetOrCreate 会比较路径、循环和分桶尺寸；不要因无关属性修改就释放选中视频，否则
            // 透明度/位置/颜色调整都会重启解码器。路径和循环变化仍会由 GetOrCreate 自动替换。
            RequestEditorRebuild();
        }

        private void EditorImportImages()
        {
            foreach (FmNode node in editorSelection)
            {
                if (node == null || node.NodeType != 3) continue;
                string p = node.ImagePath?.Trim();
                if (string.IsNullOrWhiteSpace(p)) continue;
                try
                {
                    string abs = Path.IsPathRooted(p) ? p : Path.GetFullPath(Path.Combine(Loader.ResolveModPath(), p));
                    if (!File.Exists(abs)) continue;
                    string dir = Path.Combine(Loader.ResolveModPath(), "CustomImages");
                    if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                    string dest = Path.Combine(dir, Path.GetFileName(abs));
                    if (!string.Equals(Path.GetFullPath(abs), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                        File.Copy(abs, dest, true);
                    node.ImagePath = Path.GetFileName(abs);
                }
                catch (Exception e)
                {
                    Loader.Error($"KeyViewer: image import failed: {e.Message}");
                }
            }
            // Importing overwrites files under CustomImages\ — drop the canvas texture cache or
            // the editor keeps drawing the PRE-import image until restart. The cached Texture2Ds
            // are ours, so they must be destroyed: Clear() alone orphaned every one of them and
            // leaked the GPU memory, once per import. / 导入会覆盖 CustomImages\ 下的文件——清掉
            // 画布贴图缓存，否则编辑器到重启前一直画的是导入前的旧图。这些 Texture2D 归我们所有，
            // 必须销毁：仅 Clear() 会把每一张变成孤儿并泄漏显存，每次导入一次。
            DestroyEditorTextures();
            EditorPropertyChanged();
        }

        private void DestroyEditorTextures()
        {
            foreach (Texture2D tex in fmTexCache.Values)
                if (tex != null) UnityEngine.Object.Destroy(tex);
            fmTexCache.Clear();
            fmTexFailures.Clear();
        }

        private void OpenCustomImagesDir()
        {
            try
            {
                string dir = Path.Combine(Loader.ResolveModPath(), "CustomImages");
                if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
                System.Diagnostics.Process.Start("explorer.exe", dir);
            }
            catch (Exception e)
            {
                Loader.Error($"KeyViewer: failed to open folder: {e.Message}");
            }
        }

        /// <summary>Editor-scoped stale-buffer GC: only "fme_" entries belong to this window's
        /// pass; settings-window buffers are managed by EndTextInputPass and are never touched
        /// here (and vice versa). / 编辑器范围的陈旧缓冲回收：只处理 "fme_" 前缀；设置窗口的
        /// 缓冲归 EndTextInputPass 管，二者互不越界。</summary>
        private void EditorGcBuffers()
        {
            if (textInputBuffer.Count == 0) return;
            string focused = GUI.GetNameOfFocusedControl();
            fmScratchKeys.Clear();
            foreach (string key in textInputBuffer.Keys)
            {
                if (!key.StartsWith("fme_", StringComparison.Ordinal)) continue;
                if (textCtrlsDrawnThisPass.Contains(key) || key == focused) continue;
                fmScratchKeys.Add(key);
            }
            for (int i = 0; i < fmScratchKeys.Count; i++)
                textInputBuffer.Remove(fmScratchKeys[i]);
            textCtrlsDrawnThisPass.Clear();
        }
    }
}
