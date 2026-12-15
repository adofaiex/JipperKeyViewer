// Merged rain rendering / 雨滴合并渲染
// Solid rain keeps the single white-texture mesh. Sprite rain uses reusable contiguous texture
// runs so each renderer binds its own image without reordering transparent drops or effects.
// GhostRainLayer still draws ghost bodies separately; both paths share rain state and press scales.
// 纯色雨滴保留单一白贴图 Mesh；贴图雨滴按连续纹理段复用渲染器，正确绑定图片且保持透明叠放顺序。
// 鬼雨本体仍独立绘制，两条路径共用状态与按压缩放。

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

using JipperKeyViewer.KeyViewer.Rain;

namespace JipperKeyViewer.KeyViewer.Rendering

{
    // Solid bodies, outlines, shadows and tiled ghosts all start their first dot at the near end.
    // Reserving ghost tiles uses the same segment cap and scaled dot length as emission.
    internal readonly struct RainDotPattern
    {
        internal const int MaxSegments = 24;
        internal readonly int Count;
        internal readonly float DotLength;
        private readonly float step, naturalStep;

        internal RainDotPattern(RawRain rain, float length)
        {
            float dot = RainLayer.IsFinite(rain.dotLength) ? Mathf.Max(0.5f, rain.dotLength) : 12f;
            float gap = RainLayer.IsFinite(rain.gapLength) ? Mathf.Max(0f, rain.gapLength) : 8f;
            naturalStep = dot + gap;
            step = Mathf.Max(naturalStep, length / MaxSegments);
            Count = Mathf.Clamp(Mathf.CeilToInt(length / step), 0, MaxSegments);
            DotLength = Mathf.Min(length, dot * (step / naturalStep));
        }

        private float ClippedLength(float length, float from) => Mathf.Clamp(length - from, 0f, DotLength);

        // Throughout growth and shrinkage the step is at least naturalStep and a dot
        // is at most DotLength. The last dot may be only a sliver at the maximum length.
        internal float LastLengthBound(float length) => ClippedLength(length, (Count - 1) * naturalStep);

        internal Rect Segment(Rect r, int index, bool horizontal, bool reversed, out float from, out float to)
        {
            float length = horizontal ? r.width : r.height;
            from = Mathf.Min(length, step * index);
            // Subtracting rounded endpoints at a fractional offset could turn a one-tile
            // dot into a slightly larger two-tile rectangle. Store the clipped extent directly.
            float size = ClippedLength(length, from);
            to = Mathf.Min(length, from + size);
            float low = reversed ? length - to : from;
            return horizontal ? new Rect(r.x + low, r.y, size, r.height)
                : new Rect(r.x, r.y + low, r.width, size);
        }
    }

    /// <summary>
    /// Merged rain mesh: normal bodies (solid or sprite) + ghost shadow/outline /
    /// 合并雨滴 Mesh：普通本体（实色或贴图）+ 鬼雨阴影/描边
    /// </summary>
    public class RainLayer : MaskableGraphic
    {
        /// <summary>Rain system providing the drop state / 提供雨滴状态的雨滴系统</summary>
        internal RainSystem System;
        /// <summary>Per-key rain press scale (EnablePressAnimationOnRain), shared with the ghost layer / 每键雨滴按压缩放（雨滴跟随动画），与鬼雨层共享</summary>
        private float[] rainScales;

        private GhostRainLayer ghostLayer;
        private readonly RainBatchPlan batchPlan = new RainBatchPlan();
        private readonly List<RainBatchGraphic> batchGraphics = new List<RainBatchGraphic>();
        private int activeBatchGraphics;
        private bool usingBatches;
        private bool batchUpdatePending;
        private bool warnedVertexBudget;
        private bool warnedBatchBudget;
        private KvRainEntryFade entryFade;
        private KvGradientBands bodyBands;
        private List<UIVertex> paintedBody;

        protected override void OnDestroy()
        {
            if (entryFade != null) entryFade.Dispose();
            base.OnDestroy();
        }

        internal void WarnVertexBudget()
        {
            if (warnedVertexBudget) return;
            warnedVertexBudget = true;
            Loader.Warning("KeyViewer: rain mesh reached its vertex budget; trailing geometry was omitted.");
        }

        private void ReleaseBatches()
        {
            for (int i = 0; i < activeBatchGraphics; i++) batchGraphics[i].ReleaseBatch();
            activeBatchGraphics = 0;
            batchPlan.Reset();
            usingBatches = false;
            batchUpdatePending = false;
        }

        protected override void OnDisable()
        {
            ReleaseBatches();
            base.OnDisable();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            MarkDirty();
        }

        private void PrepareBatches()
        {
            batchPlan.Reset();
            VisitDrops(null, true);
            if (batchPlan.Truncated && !warnedBatchBudget)
            {
                warnedBatchBudget = true;
                Loader.Warning("KeyViewer: rain exceeded 128 contiguous texture runs; trailing drops were omitted.");
            }
            for (int i = 0; i < batchPlan.Count; i++)
            {
                if (i == batchGraphics.Count)
                {
                    var go = new GameObject("RainTextureRun", typeof(RectTransform), typeof(CanvasRenderer));
                    var rt = go.GetComponent<RectTransform>();
                    rt.SetParent(transform, false);
                    rt.anchorMin = Vector2.zero;
                    rt.anchorMax = Vector2.one;
                    rt.pivot = rectTransform.pivot;
                    rt.offsetMin = rt.offsetMax = Vector2.zero;
                    batchGraphics.Add(go.AddComponent<RainBatchGraphic>());
                }
                RainBatchGraphic graphic = batchGraphics[i];
                graphic.Configure(this, batchPlan.Batches[i]);
                if (!graphic.gameObject.activeSelf) graphic.gameObject.SetActive(true);
            }
            for (int i = batchPlan.Count; i < activeBatchGraphics; i++) batchGraphics[i].ReleaseBatch();
            activeBatchGraphics = batchPlan.Count;
        }
        public RainLayer()
        {
            raycastTarget = false;
        }

        /// <summary>Reset per-key scales for a new key count (called on rebuilds) / 为新键数重置每键缩放（重建时调用）</summary>
        public void Init(int keyCount)
        {
            rainScales = new float[keyCount];
            for (int i = 0; i < keyCount; i++) rainScales[i] = 1f;
            MarkDirty();
        }

        public void AttachGhostLayer(GhostRainLayer ghost)
        {
            ghostLayer = ghost;
            System?.InvalidateGeometryBudget();
            MarkDirty();
        }

        internal bool DrawsSolidGhostBody => ghostLayer == null || ghostLayer.Sprite == null;

        /// <summary>Texture whose wrapMode this layer changed to Repeat, and its original value —
        /// restoring it on sprite change keeps a shared texture from staying mutated forever. /
        /// 本层把 wrapMode 改成 Repeat 的贴图及其原值——换精灵时还原，避免共用贴图被永久改写。</summary>
        private Texture wrapModeOwner;
        private TextureWrapMode wrapModeOriginal;

        /// <summary>Set the ghost layer's sprite (null = ghost bodies hidden) / 设置鬼雨层贴图（null = 鬼雨本体不显示）</summary>
        public void SetSprite(Sprite sprite)
        {
            // Single-quad UV tiling needs Repeat — only safe to flip on a standalone texture; a
            // packed/atlas sprite keeps its wrap mode and falls back to per-tile quads.
            // 单四边形 UV 平铺需要 Repeat——仅在独立贴图上翻转才安全；打包/图集贴图保持原 wrap，
            // 渲染时回退为逐平铺四边形。
            //
            // The flip mutates a SHARED Texture2D. It used to be one-way, so a texture used
            // elsewhere (a custom image node pointing at the same PNG, say) stayed Repeat for the
            // rest of the session and started bleeding at its edges. Restore the previous value
            // whenever the sprite changes.
            // 该翻转会修改**共享** Texture2D。此前是单向的：同一张 PNG 若还被自定义图片节点使用，
            // 就会一直保持 Repeat 并在边缘出现拉色。现在换精灵时还原上一次的值。
            RestoreWrapMode();
            if (sprite != null && sprite.texture != null && IsStandaloneRect(sprite))
            {
                wrapModeOwner = sprite.texture;
                wrapModeOriginal = sprite.texture.wrapMode;
                sprite.texture.wrapMode = TextureWrapMode.Repeat;
            }
            if (ghostLayer != null) ghostLayer.Sprite = sprite;
            SetVerticesDirty();
            SetMaterialDirty();
            if (ghostLayer != null)
            {
                // A new sprite may carry geometry the old one could not, so force one rebuild
                // rather than letting the MarkDirty latch skip it.
                // 新贴图可能带旧贴图无法产生的几何，故强制一次重建，不让 MarkDirty 闩锁跳过。
                ghostLayer.HadGhostGeometry = true;
                ghostLayer.SetVerticesDirty();
                ghostLayer.SetMaterialDirty();
            }
        }

        private void RestoreWrapMode()
        {
            if (wrapModeOwner == null) return;
            if (wrapModeOwner.wrapMode == TextureWrapMode.Repeat)
                wrapModeOwner.wrapMode = wrapModeOriginal;
            wrapModeOwner = null;
        }

        /// <summary>Whether the sprite's rect covers its whole texture (no atlas packing) / 贴图矩形是否覆盖整张贴图（无图集打包）</summary>
        internal static bool IsStandaloneRect(Sprite sprite)
        {
            if (sprite == null || sprite.texture == null) return false;
            Rect tr = sprite.textureRect;
            Texture tex = sprite.texture;
            return tr.x <= 0.01f && tr.y <= 0.01f && tr.xMax >= tex.width - 0.01f && tr.yMax >= tex.height - 0.01f;
        }

        public void SetKeyScale(int keyIndex, float scale)
        {
            if (rainScales == null || keyIndex < 0 || keyIndex >= rainScales.Length) return;
            scale = IsFinite(scale) ? Mathf.Max(0f, scale) : 1f;
            if (rainScales[keyIndex] == scale) return;
            rainScales[keyIndex] = scale;
            MarkDirty();
        }

        public float GetKeyScale(int keyIndex)
            => rainScales != null && keyIndex >= 0 && keyIndex < rainScales.Length ? rainScales[keyIndex] : 1f;

        private void LateUpdate()
        {
            if (!batchUpdatePending) return;
            batchUpdatePending = false;
            bool hadBatches = usingBatches;
            usingBatches = System != null && System.HasLiveSpriteDrops;
            if (usingBatches) PrepareBatches();
            else if (hadBatches) ReleaseBatches();
            // Clear the parent when entering batches; repopulate it when returning to solid rain.
            if (hadBatches != usingBatches) SetVerticesDirty();
        }

        public void MarkDirty()
        {
            // Multiple press animations can dirty rain in one frame. Prepare runs only once,
            // before Canvas rebuilds, rather than rescan every drop for each animation callback.
            if (usingBatches || (System != null && System.HasLiveSpriteDrops))
                batchUpdatePending = true;
            else SetVerticesDirty();
            // The ghost layer was dirtied on EVERY rain rebuild, for the whole session, even when
            // the document has no ghost binding at all and its mesh is therefore empty both before
            // and after the rebuild. A paired in-game measurement put that at 1.29 ms/frame — the
            // single largest item in the overlay's cost. Rebuilding a mesh that stays empty cannot
            // change a pixel, so skip it; the `HadGhostGeometry` latch keeps the one rebuild that
            // IS needed, the frame the last ghost drop disappears and the mesh must be cleared.
            // 鬼雨层此前在**每次**雨滴重建时都被标脏——整个会话如此——即使文档根本没有鬼雨绑定、
            // 其 mesh 重建前后都是空的。配对实测该项为 1.29ms/帧，是覆盖层成本里最大的一项。
            // 重建一个前后都为空的 mesh 不可能改变任何像素，故跳过；HadGhostGeometry 闩锁保留
            // 那一次真正必需的重建——最后一滴鬼雨消失、必须清空 mesh 的那一帧。
            if (ghostLayer != null)
            {
                bool hasGhost = System != null && System.HasLiveGhostDrops();
                if (hasGhost || ghostLayer.HadGhostGeometry)
                {
                    ghostLayer.HadGhostGeometry = hasGhost;
                    ghostLayer.SetVerticesDirty();
                    ghostLayer.SetMaterialDirty();
                }
            }
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (!usingBatches) VisitDrops(vh, false);
        }

        // One traversal defines the transparent order for both solid and textured rendering.
        private void VisitDrops(VertexHelper vh, bool buildPlan)
        {
            RainSystem rainSystem = System;
            Key[] keys = rainSystem != null ? rainSystem.Keys : null;
            if (keys == null) return;
            List<int> activeKeys = rainSystem.ActiveKeys;
            // Ghost bodies normally render in GhostRainLayer; if the ghost sprite failed to load
            // (missing asset / PNG), fall back to solid ghost-colored quads here (the old
            // no-sprite path drew opaque white — ghost color is the deliberate improvement).
            // 鬼雨本体通常画在 GhostRainLayer；鬼雨贴图加载失败（资源 / PNG 缺失）时
            // 在此退化为鬼雨色纯色四边形（旧版无贴图路径画不透明白色——用鬼雨色是有意改进）。
            bool ghostFallback = DrawsSolidGhostBody;
            for (int a = 0; a < activeKeys.Count; a++)
            {
                int keyIndex = activeKeys[a];
                if ((uint)keyIndex >= (uint)keys.Length) continue;
                Key key = keys[keyIndex];
                if (key == null || key.rainList.Count == 0) continue;
                // Old per-key stacking: normals below, ghost quads above (SetSiblingIndex reserved
                // the +1 slot for ghosts) — two passes reproduce that exactly.
                // 旧版每键内普通雨在下、鬼雨（含阴影/描边）在上（SetSiblingIndex 为鬼雨保留 +1
                // 槽位）——两趟绘制精确复现。
                // One pass for bodies, remembering whether this key even has ghost drops: the
                // second pass only matters for a key that actually owns ghost rain, and a normal-rain
                // key otherwise paid a second full rainList walk every rebuild.
                // 一趟画本体并记录该键是否真的有鬼雨：第二趟只对拥有鬼雨的键有意义，普通雨滴的键
                // 否则每次重建都要再走一遍完整 rainList。
                bool hasGhost = false;
                for (int d = 0; d < key.rainList.Count; d++)
                {
                    RawRain rain = key.rainList[d];
                    if (rain.removed) continue;
                    if (rain.isGhost) { hasGhost = true; continue; }
                    if (!EmitDrop(vh, rain, true, buildPlan)) return;
                }
                if (!hasGhost) continue;
                for (int d = 0; d < key.rainList.Count; d++)
                {
                    RawRain rain = key.rainList[d];
                    if (rain.removed || !rain.isGhost) continue;
                    if (!ghostFallback && !rain.shadowEnabled && !rain.outlineEnabled && !rain.glowEnabled) continue;
                    if (!EmitDrop(vh, rain, ghostFallback, buildPlan)) return;
                }
            }
        }

        private bool EmitDrop(VertexHelper vh, RawRain rain, bool drawMain, bool buildPlan)
        {
            if (buildPlan) return batchPlan.AddDrop(rain, drawMain);
            DrawDrop(vh, rain, drawMain);
            if (HasVertexCapacity(vh.currentVertCount)) return true;
            WarnVertexBudget();
            return false;
        }

        internal static bool HasVertexCapacity(int currentCount, int requested = 4)
            => currentCount >= 0 && requested >= 0
                && currentCount <= RainSystem.RainMeshVertBudget - requested;

        /// <summary>NaN or +/-Infinity? / 是否为 NaN 或 ±无穷？</summary>
        internal static bool IsFinite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);

        /// <summary>Is every component of this drop rect finite? A non-finite component poisons the
        /// WHOLE shared mesh (one drop, every key on screen), and an infinite xMax additionally
        /// hangs the tiling loop, so both layers reject such a drop before emitting vertices.
        /// 该雨滴矩形的每个分量是否都有限？非有限分量会污染**整个**共享 mesh（一滴雨滴、屏幕上
        /// 所有键），而无穷的 xMax 还会让平铺循环卡死，故两层在输出顶点前都拒绝这种雨滴。
        /// </summary>
        internal static bool IsFiniteRect(Rect r)
            => IsFinite(r.xMin) && IsFinite(r.yMin) && IsFinite(r.width) && IsFinite(r.height)
               && IsFinite(r.xMax) && IsFinite(r.yMax);

        /// <summary>Emit one drop's shadow/outline/(main) quads with the trail gradient. The
        /// body carries a bottom→top two-color gradient (bottom-to-top two-color gradient); the
        /// shadow/outline stay single-color. / 输出一滴雨的阴影/描边/(本体)四边形及轨迹渐变。
        /// 本体携带底→顶双色渐变（底→顶双色渐变）；阴影/描边保持单色。</summary>
        internal void DrawDrop(VertexHelper vh, RawRain rain, bool drawMain, RainDrawPart part = RainDrawPart.All)
        {
            int first = rain.TrackRotation == 0f ? 0 : vh.currentVertCount;
            if (!KvRainEntryFade.HasEntry(rain) || !IsFiniteRect(rain.rect))
                DrawDropCore(vh, rain, drawMain, part);
            else
            {
                if (entryFade == null) entryFade = new KvRainEntryFade();
                entryFade.Scratch.Clear();
                DrawDropCore(entryFade.Scratch, rain, drawMain, part);
                if (!entryFade.Append(vh, rain)) WarnVertexBudget();
            }
            if (rain.TrackRotation != 0f) RotateTrackVertices(vh, first, rain);
        }

        // Clip and shade in track space, then rotate just the new vertices about the key
        // center. UVs, draw order and the actual vertex budget do not change.
        internal static void RotateTrackVertices(VertexHelper vh, int first, RawRain rain)
        {
            float radians = rain.TrackRotation * Mathf.Deg2Rad;
            float sin = Mathf.Sin(radians), cos = Mathf.Cos(radians);
            UIVertex v = default;
            for (int i = first, end = vh.currentVertCount; i < end; i++)
            {
                vh.PopulateUIVertex(ref v, i);
                float x = v.position.x - rain.TrackPivot.x, y = v.position.y - rain.TrackPivot.y;
                v.position = new Vector3(rain.TrackPivot.x + x * cos - y * sin, rain.TrackPivot.y + x * sin + y * cos, v.position.z);
                vh.SetUIVertex(v, i);
            }
        }

        private static void ResolveBodyStops(RawRain rain, out Color near, out Color far)
        {
            near = WithA(rain.mainColor, rain.alpha);
            far = WithA(rain.ColorTop, rain.alpha);
            if (!rain.PaintInTrackSpace || rain.trackHeight <= 0f) return;
            Color origin = near;
            near = Color.Lerp(origin, far, rain.dNear / rain.trackHeight);
            far = Color.Lerp(origin, far, rain.dFar / rain.trackHeight);
        }

        private void DrawDropCore(VertexHelper vh, RawRain rain, bool drawMain, RainDrawPart part)
        {
            Rect r = rain.rect;
            if (r.width <= 0f || r.height <= 0f) return;
            // NaN fails every `<=` comparison, so a single poisoned rect/scale would slip past the
            // guard above and write NaN vertices into the SHARED mesh — one bad drop would then
            // corrupt the whole rain canvas. Infinity matters just as much and was missed here:
            // the guard tested IsInfinity on scaleF ONLY, so an infinite width produced
            // xMin = -Inf / xMax = +Inf and AddQuad wrote those into the shared mesh.
            // / NaN 能通过所有 `<=` 比较，坏矩形/缩放会把 NaN 顶点写进共享 mesh，一个坏雨滴就会
            // 污染整块雨滴画布。无穷同样致命而此前被漏掉：守卫只对 scaleF 测了 IsInfinity，
            // 故无限宽会产出 xMin=-Inf / xMax=+Inf 并被 AddQuad 写进共享 mesh。
            if (!IsFiniteRect(r) || !IsFinite(rain.scaleF) || rain.scaleF <= 0f) return;
            float baseA = rain.isGhost && !drawMain ? rain.alpha : rain.mainColor.a * rain.alpha;
            // Direction-aware trail geometry. The motion model ALWAYS grows the rect along the
            // drop's travel axis, but the gradient params (dNear/dFar/trackHeight/fadePx) and the
            // emitters below were written for a VERTICAL trail. For Left/Right the trail runs along
            // X: the quad's colour ramp must interpolate left→right (not bottom→top), and the
            // top-fade must map onto X. Feeding the vertical values into a horizontal rect is what
            // made Left/Right drops invisible — AlphaAtD collapsed the whole trail to alpha 0. /
            // 方向感知的轨迹几何。运动模型总是沿雨滴的生长方向扩大矩形，但渐变参数
            //（dNear/dFar/trackHeight/fadePx）与下方发射器是按**垂直**轨迹写的。左/右方向的
            // 轨迹沿 X 展开：四边形颜色渐变必须沿左→右插值（而非底→顶），顶部渐隐也必须映射到
            // X 轴。把垂直值喂给水平矩形正是左/右雨滴不可见的原因——AlphaAtD 把整条轨迹塌成了
            // 透明度 0。
            bool horizontal = rain.direction == 2 || rain.direction == 3;
            // Which end of the rect sits on the track base (the node)? Up and Right put the NEAR
            // end at the LOW coordinate (yMin / xMin); Down and Left put the FAR (head) end there.
            // The colour ramp and the top-fade both run near→far, so every emitter below must
            // know the orientation — feeding them "low end == near" unconditionally drew Down and
            // Left with their gradient and fade reversed. /
            // 矩形哪一端落在轨道基座（节点）？上、右把**近**端放在低坐标端（yMin / xMin）；下、左
            // 把**远**端（头部）放在那里。颜色渐变与顶部渐隐都沿近→远展开，故下方每个发射器都必须
            // 知道取向——此前一律按「低端 = 近端」处理，下与左的渐变和渐隐都是反的。
            bool reversed = rain.direction == 1 || rain.direction == 2;
            float h = horizontal ? r.width : r.height;
            float span = rain.dFar - rain.dNear;
            // With entrance clipping enabled, apply both spatial ramps to the same unmasked
            // geometry: pre-fading the source destroys the interior alpha before it can be sampled.
            bool simple = !KvRainEntryFade.HasExit(rain) || KvRainEntryFade.HasEntry(rain);
            float sf = rain.scaleF;
            if (part != RainDrawPart.Body && rain.glowEnabled)
                DrawRainGlow(vh, rain, baseA, simple);

            if (part != RainDrawPart.Body && rain.shadowEnabled)
            {
                Color sc = rain.shadowColor;
                sc.a *= baseA;
                if (rain.HasDottedTrail)
                    DrawDottedRainRect(vh, rain, new Rect(r.xMin + rain.shadowOffsetX * sf, r.yMin + rain.shadowOffsetY * sf,
                        r.width, r.height), sc, sc, simple, horizontal, reversed);
                else
                    DrawRainQuad(vh, r.xMin + rain.shadowOffsetX * sf, r.xMax + rain.shadowOffsetX * sf,
                        r.yMin + rain.shadowOffsetY * sf, r.yMax + rain.shadowOffsetY * sf, h, sc, sc,
                        rain.dNear, rain.dFar, rain.trackHeight, rain.fadePx, span, simple, horizontal, reversed);
            }
            if (part != RainDrawPart.Body && rain.outlineEnabled)
            {
                Color oc = rain.outlineColor;
                // The outline color already carries its independent authored opacity. Apply only
                // the drop lifetime here, while DrawRainQuad still applies the shared spatial fade.
                oc.a *= rain.alpha;
                float ow = rain.outlineWidth * sf;
                // A zero outline width with sides==all expands a SOLID quad over the whole drop.
                // For normal rain the body is drawn afterwards and hides it, but GHOST rain is
                // drawn with drawMain:false whenever the ghost sprite is active, so the "outline"
                // became an opaque slab that completely covered the ghost sprite. Only a positive
                // width can produce a border at all. / 宽度为 0 且 sides=all 时会画出覆盖整滴的实心
                // 四边形：普通雨被后画的本体盖住，但鬼雨在 drawMain:false 下会变成一整块实心板把
                // 精灵完全遮住。宽度必须为正才可能形成描边。
                if (ow > 0.01f)
                {
                    if (rain.HasDottedTrail)
                    {
                        var dots = new RainDotPattern(rain, h);
                        for (int i = 0; i < dots.Count; i++)
                        {
                            Rect dot = dots.Segment(r, i, horizontal, reversed, out _, out _);
                            Rect outer = OutlineOuterRect(dot, ow);
                            if (rain.outlineSides == 0)
                                DrawDotOutlineRing(vh, dot, outer, r, rain, oc, simple, horizontal, reversed);
                            else
                                DrawRainOutlineStrips(vh, outer, r, ow, rain.outlineSides, oc, rain.dNear,
                                    rain.dFar, rain.trackHeight, rain.fadePx, span, simple, horizontal, reversed);
                        }
                    }
                    else if (rain.outlineCornerRadius > 0.5f)
                        DrawRoundedRainOutline(vh, r, ow, rain.outlineCornerRadius, rain.outlineSides, oc, rain.dNear, rain.dFar,
                            rain.trackHeight, rain.fadePx, span, simple, horizontal, reversed);
                    else
                        DrawRainOutlineBySide(vh, r, ow, rain.outlineSides, oc, rain.dNear, rain.dFar,
                            rain.trackHeight, rain.fadePx, span, simple, horizontal, reversed);
                }
            }
            if (drawMain && part != RainDrawPart.Effects)
            {
                if (rain.HasSpriteBody)
                {
                    DrawSpriteDrop(vh, rain, r);
                    return;
                }
                if (rain.DrawDetailedBody)
                {
                    if (!rain.HasDottedTrail) DrawPaintedRect(vh, rain, r);
                    else
                    {
                        var dots = new RainDotPattern(rain, h);
                        for (int i = 0; i < dots.Count; i++)
                            DrawPaintedRect(vh, rain, dots.Segment(r, i, horizontal, reversed, out _, out _));
                    }
                    return;
                }
                ResolveBodyStops(rain, out Color cb, out Color ct);
                if (rain.HasDottedTrail)
                    DrawDottedRainRect(vh, rain, r, cb, ct, simple, horizontal, reversed);
                else
                    DrawRainQuad(vh, r.xMin, r.xMax, r.yMin, r.yMax, h, cb, ct,
                        rain.dNear, rain.dFar, rain.trackHeight, rain.fadePx, span, simple, horizontal, reversed);
            }
        }

        /// <summary>Transform the full image and its two color stops together. The spatial fades
        /// are applied to the resulting vertices in track space, independently of the UVs.</summary>
        private void DrawSpriteDrop(VertexHelper vh, RawRain rain, Rect r)
        {
            bool horizontal = rain.direction == 2 || rain.direction == 3;
            bool reversed = rain.direction == 1 || rain.direction == 2;
            ResolveBodyStops(rain, out Color near, out Color far);
            // Map the near/far colours onto the quad's edges along the TRAIL axis: bottom/top for
            // a vertical drop, left/right for a horizontal one, and swapped when the rect's low
            // coordinate end is the far end (Down, Left). Applying them to bottom/top
            // unconditionally gave Left/Right a vertical ramp across the trail's thin thickness —
            // i.e. no visible fade at all along the direction the drop travels. /
            // 按**轨迹轴**把近/远两色映射到四边形边缘：垂直雨滴取底/顶，水平雨滴取左/右，且当矩形
            // 低坐标端是远端（下、左）时互换。此前一律按底/顶施加，左/右雨滴的渐变因此落在轨迹那条
            // 很薄的厚度方向上——即沿雨滴行进方向根本看不到渐隐。
            Color cBL, cBR, cTR, cTL;
            if (horizontal)
            {
                Color left = reversed ? far : near;
                Color right = reversed ? near : far;
                cBL = cTL = left;
                cBR = cTR = right;
            }
            else
            {
                Color bottom = reversed ? far : near;
                Color top = reversed ? near : far;
                cBL = cBR = bottom;
                cTR = cTL = top;
            }
            // Transform present when any channel is non-neutral (scale 1 = natural size; the
            // three others default 0). Values were clamped at resolution; the guards here are the
            // last-line mesh protection every other rect consumer applies. /
            // 任一通道非中性即视为有变换（缩放 1 = 原始尺寸；其余三项默认 0）。数值在解析时已
            // 钳制；这里的守卫是其它矩形消费方都有的最后一道 mesh 防线。
            bool hasTransform = rain.spriteScale != 1f || rain.spriteOffsetX != 0f || rain.spriteOffsetY != 0f || rain.spriteRotation != 0f;
            if (!hasTransform || !IsFinite(rain.spriteScale) || !IsFinite(rain.spriteOffsetX)
                || !IsFinite(rain.spriteOffsetY) || !IsFinite(rain.spriteRotation))
            {
                EmitSpriteQuad(vh, rain,
                    new Vector2(r.xMin, r.yMin), new Vector2(r.xMax, r.yMin),
                    new Vector2(r.xMax, r.yMax), new Vector2(r.xMin, r.yMax),
                    cBL, cBR, cTR, cTL);
                return;
            }
            float scale = Mathf.Clamp(rain.spriteScale, 0.05f, 10f);
            float rad = -Mathf.Clamp(rain.spriteRotation, -180f, 180f) * Mathf.Deg2Rad; // screen Y up → negate for CW-positive input / 屏幕 Y 向上 → 取负
            Vector2 centre = new Vector2(r.center.x + rain.spriteOffsetX, r.center.y + rain.spriteOffsetY);
            if (!IsFinite(centre.x) || !IsFinite(centre.y)) return;
            float hw = r.width * 0.5f * scale;
            float hh = r.height * 0.5f * scale;
            if (!IsFinite(hw) || !IsFinite(hh) || hw <= 0f || hh <= 0f) return;
            float cos = Mathf.Cos(rad), sin = Mathf.Sin(rad);
            EmitSpriteQuad(vh, rain,
                new Vector2(centre.x + (-hw) * cos - (-hh) * sin, centre.y + (-hw) * sin + (-hh) * cos), // bottom-left
                new Vector2(centre.x + hw * cos - (-hh) * sin, centre.y + hw * sin + (-hh) * cos),       // bottom-right
                new Vector2(centre.x + hw * cos - hh * sin, centre.y + hw * sin + hh * cos),             // top-right
                new Vector2(centre.x + (-hw) * cos - hh * sin, centre.y + (-hw) * sin + hh * cos),       // top-left
                cBL, cBR, cTR, cTL);
        }

        /// <summary>Emit the sprite quad with PER-CORNER UVs (0,0)-(1,1) and a PER-CORNER colour, so
        /// the trail ramp can follow whichever axis the drop travels along. /
        /// 以逐角 UV (0,0)-(1,1) 与逐角颜色输出贴图四边形，使轨迹渐变能跟随雨滴行进的轴。</summary>
        private void EmitSpriteQuad(VertexHelper vh, RawRain rain, Vector2 bl, Vector2 br, Vector2 tr, Vector2 tl,
            Color cbl, Color cbr, Color ctr, Color ctl)
        {
            if (!HasVertexCapacity(vh.currentVertCount)) return;
            UIVertex[] verts = RainVertexScratch;
            // uGUI quad order: bottom-left, bottom-right, top-right, top-left. /
            // uGUI 四边形顶点序：左下、右下、右上、左上。
            verts[0].position = bl; verts[0].color = cbl; verts[0].uv0 = new Vector4(0f, 0f, 0f, 0f);
            verts[1].position = br; verts[1].color = cbr; verts[1].uv0 = new Vector4(1f, 0f, 0f, 0f);
            verts[2].position = tr; verts[2].color = ctr; verts[2].uv0 = new Vector4(1f, 1f, 0f, 0f);
            verts[3].position = tl; verts[3].color = ctl; verts[3].uv0 = new Vector4(0f, 1f, 0f, 0f);
            if (rain.DrawDetailedBody)
            {
                DrawPaintedQuad(vh, rain, verts);
                return;
            }
            if (KvRainEntryFade.HasExit(rain) && !KvRainEntryFade.HasEntry(rain))
            {
                if (entryFade == null) entryFade = new KvRainEntryFade();
                if (!entryFade.AppendSpriteExit(vh, verts, rain)) WarnVertexBudget();
            }
            else vh.AddUIVertexQuad(verts);
        }

        /// <summary>Shared scratch quad for the sprite paths (no per-drop allocation). /
        /// 贴图路径共用的四顶点暂存（逐滴零分配）。</summary>
        private static readonly UIVertex[] RainVertexScratch = new UIVertex[4];

        private void DrawPaintedRect(VertexHelper vh, RawRain rain, Rect rect)
        {
            if (rect.width <= 0f || rect.height <= 0f) return;
            var vertices = RainVertexScratch;
            for (int i = 0; i < 4; i++)
            {
                bool right = i == 1 || i == 2, top = i >= 2;
                vertices[i] = UIVertex.simpleVert;
                vertices[i].position = new Vector3(right ? rect.xMax : rect.xMin, top ? rect.yMax : rect.yMin);
                vertices[i].uv0 = new Vector4(right ? 1f : 0f, top ? 1f : 0f, 0f, 0f);
            }
            DrawPaintedQuad(vh, rain, vertices);
        }

        private void DrawPaintedQuad(VertexHelper target, RawRain rain, UIVertex[] vertices)
        {
            // The paint is anchored to the track, not stretched between the changing ends
            // of a moving note. Work before track rotation; sprite UVs survive every cut.
            if (bodyBands == null) bodyBands = new KvGradientBands();
            if (paintedBody == null) paintedBody = new List<UIVertex>(64);
            paintedBody.Clear();
            Color32 tint = new Color(1f, 1f, 1f, rain.alpha);
            for (int i = 0; i < 4; i++) vertices[i].color = tint;
            float t0 = BodyPaintPosition(rain, vertices[0].position), t1 = BodyPaintPosition(rain, vertices[1].position);
            float t2 = BodyPaintPosition(rain, vertices[2].position), t3 = BodyPaintPosition(rain, vertices[3].position);
            int room = RainSystem.RainMeshVertBudget - target.currentVertCount;
            if (!bodyBands.TryAppendTriangle(paintedBody, rain.BodyPaint, vertices[0], t0, vertices[1], t1, vertices[2], t2, room)
                || !bodyBands.TryAppendTriangle(paintedBody, rain.BodyPaint, vertices[2], t2, vertices[3], t3, vertices[0], t0, room))
            {
                WarnVertexBudget();
                return;
            }
            if (rain.BodyPaintPressWeight != 0f)
            {
                for (int i = 0; i < paintedBody.Count; i++)
                {
                    UIVertex v = paintedBody[i];
                    float along = BodyTrackPosition(rain, v.position);
                    Color pressed = Color.Lerp(rain.PressedBodyBottom, rain.PressedBodyTop, along);
                    pressed.a *= rain.alpha;
                    v.color = Color.LerpUnclamped(v.color, pressed, rain.BodyPaintPressWeight);
                    paintedBody[i] = v;
                }
            }
            if (KvRainEntryFade.HasExit(rain) && !KvRainEntryFade.HasEntry(rain))
            {
                if (entryFade == null) entryFade = new KvRainEntryFade();
                if (!entryFade.AppendTriangles(target, paintedBody, rain)) WarnVertexBudget();
                return;
            }
            int start = target.currentVertCount;
            for (int i = 0; i < paintedBody.Count; i++) target.AddVert(paintedBody[i]);
            for (int i = 0; i < paintedBody.Count; i += 3) target.AddTriangle(start + i, start + i + 1, start + i + 2);
        }

        private static float BodyPaintPosition(RawRain rain, Vector3 position)
        {
            Rect rect = rain.rect;
            bool horizontal = rain.direction == 2 || rain.direction == 3;
            float cross = Mathf.Clamp01(horizontal ? (position.y - rect.yMin) / rect.height : (position.x - rect.xMin) / rect.width);
            if (rain.direction == 1 || rain.direction == 3) cross = 1f - cross;
            float track = Mathf.Max(0.0001f, rain.trackHeight);
            float width = (horizontal ? rect.height : rect.width) / Mathf.Max(.0001f, rain.scaleF);
            return rain.BodyPaint.PositionAt(cross, BodyTrackPosition(rain, position), width, track);
        }

        private static float BodyTrackPosition(RawRain rain, Vector3 position)
        {
            Rect rect = rain.rect;
            bool horizontal = rain.direction == 2 || rain.direction == 3;
            float along = horizontal ? (position.x - rect.xMin) / rect.width : (position.y - rect.yMin) / rect.height;
            if (rain.direction == 1 || rain.direction == 2) along = 1f - along;
            return Mathf.Clamp01(Mathf.Lerp(rain.dNear, rain.dFar, along) / Mathf.Max(.0001f, rain.trackHeight));
        }

        /// <summary>Emit one soft-glow quad behind the drop body, using the same padded soft-edge
        /// sprite model as fixed/FreeMake key glow. It stays inside the merged rain mesh, so no
        /// per-drop Image or extra CanvasRenderer is created. / 在雨滴本体下方发出一块柔光四边形，
        /// 沿用固定布局/FreeMake 按键光效的外扩软边模型；仍留在合并雨滴 Mesh 内，不为每滴雨创建
        /// Image 或额外 CanvasRenderer。</summary>
        private void DrawRainGlow(VertexHelper vh, RawRain rain, float baseA, bool simple)
        {
            float range = rain.glowRange;
            float opacity = rain.glowOpacity;
            if (!IsFinite(range) || !IsFinite(opacity)) return;
            range = Mathf.Clamp(range, 0f, 50f);
            opacity = Mathf.Clamp01(opacity);
            if (range <= 0f || opacity <= 0f) return;

            float pad = range * Mathf.Max(rain.scaleF, 0f);
            if (!IsFinite(pad) || pad <= 0f) return;
            if (!IsFiniteRect(rain.rect)) return;

            Color color = rain.glowColor;
            if (!IsFinite(color.r) || !IsFinite(color.g) || !IsFinite(color.b) || !IsFinite(color.a))
                color = rain.mainColor;
            bool gradient = rain.GlowColorTop.HasValue;
            Color low = color;
            if (gradient) color = Color.white;
            color.a *= (rain.PaintInTrackSpace ? rain.alpha : baseA) * opacity;
            color.a = Mathf.Clamp01(color.a);
            if (color.a <= 0f) return;

            float innerRadius = Mathf.Clamp(rain.spriteGlowCornerRadius ?? rain.outlineCornerRadius, 0f,
                Mathf.Min(rain.rect.width, rain.rect.height) * 0.5f);
            bool horizontal = rain.direction == 2 || rain.direction == 3;
            bool reversed = rain.direction == 1 || rain.direction == 2;
            int first = gradient ? vh.currentVertCount : 0;
            DrawRoundedRainGlowRing(vh, rain.rect, innerRadius, pad, color, rain.dNear, rain.dFar,
                rain.trackHeight, rain.fadePx, rain.dFar - rain.dNear, simple, horizontal, reversed);
            if (gradient)
            {
                UIVertex v = default;
                float min = horizontal ? rain.rect.xMin : rain.rect.yMin;
                float length = horizontal ? rain.rect.width : rain.rect.height;
                Color high = rain.GlowColorTop.Value;
                for (int i = first, end = vh.currentVertCount; i < end; i++)
                {
                    vh.PopulateUIVertex(ref v, i);
                    float frac = ((horizontal ? v.position.x : v.position.y) - min) / length;
                    float distance = Mathf.LerpUnclamped(rain.dNear, rain.dFar, reversed ? 1f - frac : frac);
                    Color tint = Color.Lerp(low, high, distance / Mathf.Max(.0001f, rain.trackHeight));
                    tint.a *= v.color.a / 255f;
                    v.color = tint;
                    vh.SetUIVertex(v, i);
                }
            }
        }

        /// <summary>Fade from the body edge to a range-wide outer contour; sample the track fade once.</summary>
        private static void DrawRoundedRainGlowRing(VertexHelper vh, Rect inner, float innerRadius, float pad, Color color,
            float dNear, float dFar, float trackH, float fade, float span, bool simple,
            bool horizontal = false, bool reversed = false)
        {
            if (!IsFiniteRect(inner) || inner.width <= 0f || inner.height <= 0f
                || !IsFinite(innerRadius) || !IsFinite(pad) || pad <= 0f) return;
            Rect outer = new Rect(inner.xMin - pad, inner.yMin - pad,
                inner.width + 2f * pad, inner.height + 2f * pad);
            float innerR = Mathf.Clamp(innerRadius, 0f, Mathf.Min(inner.width, inner.height) * 0.5f);
            float outerR = innerR + pad;
            if (!IsFiniteRect(outer) || !IsFinite(outerR)) return;

            Color transparent = color;
            transparent.a = 0f;
            if (horizontal)
            {
                // The halo's fade runs along the trail's X, like the body's. Sampling it along Y
                // (the thin thickness) made the halo two-tone across its width and perfectly flat
                // along the direction the drop travels. For the side strips the X span is the halo
                // radius, so each is near-uniform — read it at its own X. /
                // 光晕的渐隐与本体一样沿轨迹 X 展开。按 Y（那条很薄的厚度）采样会让光晕在宽度方向上
                // 出现两段色、而沿雨滴行进方向完全平坦。侧条的 X 跨度只是光晕半径，故各自近乎均匀
                //——按自己的 X 取值即可。
                Color left = GlowColorAt(color, inner.xMin, inner.yMin, inner, dNear, dFar, trackH, fade, simple, true, reversed);
                Color right = GlowColorAt(color, inner.xMax, inner.yMin, inner, dNear, dFar, trackH, fade, simple, true, reversed);
                AddRainPoly4(vh, inner.xMin + innerR, inner.yMax, inner.xMax - innerR, inner.yMax,
                    inner.xMax - innerR, outer.yMax, inner.xMin + innerR, outer.yMax,
                    left, right, transparent, transparent);
                AddRainPoly4(vh, inner.xMin + innerR, inner.yMin, inner.xMax - innerR, inner.yMin,
                    inner.xMax - innerR, outer.yMin, inner.xMin + innerR, outer.yMin,
                    left, right, transparent, transparent);
                // The caps are the ring's LEFT/RIGHT ends: their vertical span is the rect's Y
                // inset by the corner radius, and each keeps the colour of its own end. Taking the
                // X inset here (the first cut did) sized the caps from the trail's position in
                // layer space — a node at x≈200 put them ~200px off the drop, leaving a gap at
                // both ends and a stray bar elsewhere. /
                // 端盖是光环的**左/右**两端：纵向跨度是矩形 Y 内缩一个圆角半径，各自沿用本端的
                // 颜色。第一版误用 X 内缩——端盖尺寸取自轨迹在图层空间的 x（节点 x≈200 时端盖
                // 会跑到雨滴外约 200px），两端各留缺口、远处还多出一条杂条。
                float capY0 = inner.yMin + innerR;
                float capY1 = inner.yMax - innerR;
                AddRainPoly4(vh, inner.xMin, capY0, outer.xMin, capY0,
                    outer.xMin, capY1, inner.xMin, capY1,
                    left, transparent, transparent, left);
                AddRainPoly4(vh, inner.xMax, capY0, outer.xMax, capY0,
                    outer.xMax, capY1, inner.xMax, capY1,
                    right, transparent, transparent, right);
                AddGlowArc(vh, inner.xMax - innerR, inner.yMax - innerR, innerR, outerR, 0f, Mathf.PI * 0.5f,
                    color, inner, dNear, dFar, trackH, fade, simple, true, reversed);
                AddGlowArc(vh, inner.xMin + innerR, inner.yMax - innerR, innerR, outerR, Mathf.PI * 0.5f, Mathf.PI,
                    color, inner, dNear, dFar, trackH, fade, simple, true, reversed);
                AddGlowArc(vh, inner.xMin + innerR, inner.yMin + innerR, innerR, outerR, Mathf.PI, Mathf.PI * 1.5f,
                    color, inner, dNear, dFar, trackH, fade, simple, true, reversed);
                AddGlowArc(vh, inner.xMax - innerR, inner.yMin + innerR, innerR, outerR, Mathf.PI * 1.5f, Mathf.PI * 2f,
                    color, inner, dNear, dFar, trackH, fade, simple, true, reversed);
                return;
            }

            Color innerBottom = GlowColorAt(color, inner.xMin, inner.yMin, inner, dNear, dFar, trackH, fade, simple, false, reversed);
            Color innerTop = GlowColorAt(color, inner.xMin, inner.yMax, inner, dNear, dFar, trackH, fade, simple, false, reversed);

            AddRainPoly4(vh, inner.xMin + innerR, inner.yMax, inner.xMax - innerR, inner.yMax,
                inner.xMax - innerR, outer.yMax, inner.xMin + innerR, outer.yMax,
                innerTop, innerTop, transparent, transparent);
            AddRainPoly4(vh, inner.xMin + innerR, inner.yMin, inner.xMax - innerR, inner.yMin,
                inner.xMax - innerR, outer.yMin, inner.xMin + innerR, outer.yMin,
                innerBottom, innerBottom, transparent, transparent);

            float sideY0 = inner.yMin + innerR;
            float sideY1 = inner.yMax - innerR;
            Color sideBottom = GlowColorAt(color, inner.xMin, sideY0, inner, dNear, dFar, trackH, fade, simple, false, reversed);
            Color sideTop = GlowColorAt(color, inner.xMin, sideY1, inner, dNear, dFar, trackH, fade, simple, false, reversed);
            AddRainPoly4(vh, inner.xMin, sideY0, outer.xMin, sideY0,
                outer.xMin, sideY1, inner.xMin, sideY1,
                sideBottom, transparent, transparent, sideTop);
            AddRainPoly4(vh, inner.xMax, sideY0, outer.xMax, sideY0,
                outer.xMax, sideY1, inner.xMax, sideY1,
                sideBottom, transparent, transparent, sideTop);

            AddGlowArc(vh, inner.xMax - innerR, inner.yMax - innerR, innerR, outerR, 0f, Mathf.PI * 0.5f,
                color, inner, dNear, dFar, trackH, fade, simple, false, reversed);
            AddGlowArc(vh, inner.xMin + innerR, inner.yMax - innerR, innerR, outerR, Mathf.PI * 0.5f, Mathf.PI,
                color, inner, dNear, dFar, trackH, fade, simple, false, reversed);
            AddGlowArc(vh, inner.xMin + innerR, inner.yMin + innerR, innerR, outerR, Mathf.PI, Mathf.PI * 1.5f,
                color, inner, dNear, dFar, trackH, fade, simple, false, reversed);
            AddGlowArc(vh, inner.xMax - innerR, inner.yMin + innerR, innerR, outerR, Mathf.PI * 1.5f, Mathf.PI * 2f,
                color, inner, dNear, dFar, trackH, fade, simple, false, reversed);
        }

        private static Color GlowColorAt(Color color, float x, float y, Rect glowInner, float dNear, float dFar,
            float trackH, float fade, bool simple, bool horizontal, bool reversed)
        {
            if (simple) return color;
            float t = horizontal
                ? (glowInner.width <= 0.0001f ? 0f : Mathf.Clamp01((x - glowInner.xMin) / glowInner.width))
                : (glowInner.height <= 0.0001f ? 0f : Mathf.Clamp01((y - glowInner.yMin) / glowInner.height));
            if (reversed) t = 1f - t;
            float distance = Mathf.Lerp(dNear, dFar, t);
            color.a *= AlphaAtD(distance, trackH - fade, trackH, fade);
            return color;
        }

        private static void AddGlowArc(VertexHelper vh, float cx, float cy, float innerRadius, float outerRadius,
            float a0, float a1, Color color, Rect outer, float dNear, float dFar, float trackH, float fade,
            bool simple, bool horizontal = false, bool reversed = false)
        {
            int steps = Mathf.Clamp(Mathf.CeilToInt(outerRadius * 0.35f), 3, 8);
            float previousCos = Mathf.Cos(a0);
            float previousSin = Mathf.Sin(a0);
            for (int i = 1; i <= steps; i++)
            {
                float angle = Mathf.Lerp(a0, a1, i / (float)steps);
                float c = Mathf.Cos(angle);
                float s = Mathf.Sin(angle);
                Color inner0 = GlowColorAt(color, cx + previousCos * innerRadius, cy + previousSin * innerRadius,
                    outer, dNear, dFar, trackH, fade, simple, horizontal, reversed);
                Color inner1 = GlowColorAt(color, cx + c * innerRadius, cy + s * innerRadius,
                    outer, dNear, dFar, trackH, fade, simple, horizontal, reversed);
                Color outer0 = transparentGlow;
                Color outer1 = transparentGlow;
                AddRainPoly4(vh,
                    cx + previousCos * innerRadius, cy + previousSin * innerRadius,
                    cx + previousCos * outerRadius, cy + previousSin * outerRadius,
                    cx + c * outerRadius, cy + s * outerRadius,
                    cx + c * innerRadius, cy + s * innerRadius,
                    inner0, outer0, outer1, inner1);
                previousCos = c;
                previousSin = s;
            }
        }

        private static readonly Color transparentGlow = new Color(0f, 0f, 0f, 0f);

        /// <summary>Trail-gradient quad, ported verbatim from the old RainGraphic and extended to
        /// a bottom→top two-color body (single-color callers pass the same color twice). /
        /// 轨迹渐变四边形，自旧 RainGraphic 原样移植并扩展为底→顶双色（单色调用方传同一颜色
        /// 两次）。</summary>
        private static void DrawRainOutlineBySide(VertexHelper vh, Rect body, float width, int sides, Color color,
            float dNear, float dFar, float trackH, float fade, float span, bool simple,
            bool horizontal = false, bool reversed = false)
        {
            Rect outer = OutlineOuterRect(body, width);
            DrawRainOutlineStrips(vh, outer, outer, width, sides, color, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
        }

        private static Rect OutlineOuterRect(Rect body, float width)
            => new Rect(body.xMin - width, body.yMin - width, body.width + 2f * width, body.height + 2f * width);

        // A dot with all four faces shares its eight corners. Its outline costs the same as
        // either pair of sides, and translucent corners are covered exactly once.
        private static void DrawDotOutlineRing(VertexHelper vh, Rect inner, Rect outer, Rect trail, RawRain rain,
            Color color, bool simple, bool horizontal, bool reversed)
        {
            int start = vh.currentVertCount;
            if (!HasVertexCapacity(start, 8)) return;
            UIVertex v = UIVertex.simpleVert;
            v.uv0 = new Vector4(.5f, .5f, 0f, 0f);
            for (int i = 0; i < 8; i++)
            {
                Rect r = i < 4 ? outer : inner;
                int corner = i & 3;
                float x = corner == 1 || corner == 2 ? r.xMax : r.xMin;
                float y = corner >= 2 ? r.yMax : r.yMin;
                v.position = new Vector3(x, y, 0f);
                v.color = RainColorAt(color, x, y, trail, rain.dNear, rain.dFar, rain.trackHeight,
                    rain.fadePx, simple, horizontal, reversed);
                vh.AddVert(v);
            }
            for (int side = 0; side < 4; side++)
            {
                int next = (side + 1) & 3;
                vh.AddTriangle(start + side, start + next, start + 4 + next);
                vh.AddTriangle(start + side, start + 4 + next, start + 4 + side);
            }
        }

        private static void DrawRainOutlineStrips(VertexHelper vh, Rect outer, Rect gradient, float width, int sides, Color color,
            float dNear, float dFar, float trackH, float fade, float span, bool simple, bool horizontal, bool reversed)
        {
            // GUI contract (KeyViewerRainGUI): sides 1 = "vertical" = draw the LEFT/RIGHT bars,
            // sides 2 = "horizontal" = draw the TOP/BOTTOM bars. The old mapping inverted it —
            // sides 1 painted the top/bottom strips (horizontal bars) and sides 2 the left/right
            // ones, so both single-axis modes drew perpendicular to their label. The rename here
            // described the STRIP orientation while the flags gate the AXIS they run along.
            // / GUI 契约（KeyViewerRainGUI）：sides 1 =「垂直」= 画**左右**条，sides 2 =「水平」
            // = 画**上下**条。旧映射恰好相反——sides 1 画上下条（水平条带）、sides 2 画左右条，
            // 两种单轴模式都画在了与标签垂直的方向。旧命名描述的是条带朝向，而开关门控的是条带
            // 沿哪根轴延伸。
            bool drawTopBottom = sides != 1;
            bool drawLeftRight = sides != 2;
            // NO full-quad fast path for the "all sides" case. It used to emit ONE solid quad over
            // the whole expanded drop and let the body paint on top of it — visually a border,
            // but every pixel of the interior was blended and then immediately covered. The
            // measured cost was 1.75 ms/frame of rain, of which only 0.43 ms appeared inside the
            // canvas pass; the remaining ~1.3 ms is fill/overdraw that lands after it, on the
            // GPU, and it scales with drop area × drop count. The drop body is a large
            // alpha-blended quad (50 px wide by up to `RainHeight` tall), so a profile with both
            // shadow and outline enabled paid roughly four full-area blended quads per drop where
            // three were needed.
            // The strip emitters below already produce exactly the same visible border: with both
            // axes set they draw the top/bottom strips at full width and the left/right strips at
            // full height, whose union IS the complete ring. The interior is simply never emitted.
            // 描边「全部」模式不再走整块四边形快路径。旧实现对整滴外扩矩形画一块实心四边形、再由
            // 本体覆盖——视觉上是边框，但中间每一个像素都被混合了一次随即被覆盖。实测雨滴每帧
            // 1.75ms 中只有 0.43ms 落在画布 pass 内，其余约 1.3ms 是其后的填充/overdraw、开销
            // 随雨滴面积与数量增长。雨滴本体是又宽又高的半透明四边形，故同时开阴影与描边的配置
            // 每滴要付约四块全面积混合，而只需要三块。
            //
            // 下方条带发射器给出的可见边框完全相同：两轴都开时先画满宽的上下条、再画满高的左右条，
            // 其并集正是完整边框环，内部区域根本不会被发出。
            if (drawTopBottom)
            {
                DrawRainSolidRect(vh, outer.xMin, outer.xMax, outer.yMin, outer.yMin + width, color, gradient,
                    dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
                DrawRainSolidRect(vh, outer.xMin, outer.xMax, outer.yMax - width, outer.yMax, color, gradient,
                    dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
            }
            if (drawLeftRight)
            {
                DrawRainSolidRect(vh, outer.xMin, outer.xMin + width, outer.yMin, outer.yMax, color, gradient,
                    dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
                DrawRainSolidRect(vh, outer.xMax - width, outer.xMax, outer.yMin, outer.yMax, color, gradient,
                    dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
            }
        }

        private static void DrawRoundedRainOutline(VertexHelper vh, Rect body, float width, float requestedRadius, int sides,
            Color color, float dNear, float dFar, float trackH, float fade, float span, bool simple,
            bool horizontal = false, bool reversed = false)
        {
            float halfW = Mathf.Min(width, Mathf.Min(body.width, body.height) * 0.5f);
            if (halfW <= 0.01f)
            {
                DrawRainOutlineBySide(vh, body, width, sides, color, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
                return;
            }
            Rect outer = new Rect(body.xMin - halfW, body.yMin - halfW,
                body.width + halfW * 2f, body.height + halfW * 2f);
            float radius = Mathf.Clamp(requestedRadius, 0f, Mathf.Min(outer.width, outer.height) * 0.5f);
            if (radius <= 0.01f)
            {
                DrawRainOutlineBySide(vh, new Rect(outer.xMin + halfW, outer.yMin + halfW,
                    outer.width - halfW * 2f, outer.height - halfW * 2f), halfW, sides, color,
                    dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
                return;
            }
            DrawRoundedRainOutlineWithRadius(vh, outer, radius, halfW, sides, color, dNear, dFar, trackH, fade, span, simple,
                horizontal, reversed);
        }

        private static void DrawRoundedRainOutlineWithRadius(VertexHelper vh, Rect outer, float radius, float width,
            int sides, Color color, float dNear, float dFar, float trackH, float fade, float span, bool simple,
            bool horizontal = false, bool reversed = false)
        {
            float inner = Mathf.Max(0f, radius - width);
            // Same sides mapping as DrawRainOutlineBySide — see its comment. /
            // 与 DrawRainOutlineBySide 相同的 sides 映射——见其注释。
            bool drawTopBottom = sides != 1;
            bool drawLeftRight = sides != 2;
            if (drawTopBottom)
            {
                DrawRainSolidRect(vh, outer.xMin + radius, outer.xMax - radius, outer.yMin, outer.yMin + width,
                    color, outer, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
                DrawRainSolidRect(vh, outer.xMin + radius, outer.xMax - radius, outer.yMax - width, outer.yMax,
                    color, outer, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
            }
            if (drawLeftRight)
            {
                DrawRainSolidRect(vh, outer.xMin, outer.xMin + width, outer.yMin + radius, outer.yMax - radius,
                    color, outer, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
                DrawRainSolidRect(vh, outer.xMax - width, outer.xMax, outer.yMin + radius, outer.yMax - radius,
                    color, outer, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
            }
            // ALL FOUR corner arcs, in every side mode. The two axis flags gate only the straight
            // strips, and both single-axis modes keep bars whose ends are the top AND the bottom
            // corners -- so gating the arcs on the same flags left the opposite pair undrawn and
            // punched two radius x radius transparent notches out of the outline ring (sides == 2
            // lost the top pair, sides == 1 the bottom pair). / 四角弧在**任何** sides 模式下都
            // 全部发出。两个轴开关只门控直条，而两种单轴模式保留下来的直条其两端都是**上下**
            // 两组角，于是沿用同一组开关门控弧会让对侧那对弧不发，在描边环上挖出两个
            // radius x radius 的透明缺口（sides == 2 缺顶部、sides == 1 缺底部）。
            AddRainArc(vh, outer.xMax - radius, outer.yMax - radius, radius, inner, 0f, Mathf.PI * 0.5f,
                color, outer, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
            AddRainArc(vh, outer.xMin + radius, outer.yMax - radius, radius, inner, Mathf.PI * 0.5f, Mathf.PI,
                color, outer, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
            AddRainArc(vh, outer.xMin + radius, outer.yMin + radius, radius, inner, Mathf.PI, Mathf.PI * 1.5f,
                color, outer, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
            AddRainArc(vh, outer.xMax - radius, outer.yMin + radius, radius, inner, Mathf.PI * 1.5f, Mathf.PI * 2f,
                color, outer, dNear, dFar, trackH, fade, span, simple, horizontal, reversed);
        }

        private static void DrawRainSolidRect(VertexHelper vh, float xL, float xR, float yB, float yT, Color color,
            Rect outer, float dNear, float dFar, float trackH, float fade, float span, bool simple,
            bool horizontal = false, bool reversed = false)
        {
            if (xR <= xL || yT <= yB) return;
            if (horizontal)
            {
                // The fade runs along X, so the top/bottom bars get a left→right ramp and the
                // vertical side bars (whose X span is just the outline width) read as near-uniform
                // — which is exactly what they should be. /
                // 渐隐沿 X 展开：上下条得到左→右渐变，竖直侧条（X 跨度只是描边宽度）自然近乎均匀
                //——本来就是如此。
                Color left = RainColorAt(color, xL, yB, outer, dNear, dFar, trackH, fade, simple, true, reversed);
                Color right = RainColorAt(color, xR, yB, outer, dNear, dFar, trackH, fade, simple, true, reversed);
                AddQuadH(vh, xL, xR, yB, yT, left, right);
                return;
            }
            Color bottom = RainColorAt(color, xL, yB, outer, dNear, dFar, trackH, fade, simple, false, reversed);
            Color top = RainColorAt(color, xL, yT, outer, dNear, dFar, trackH, fade, simple, false, reversed);
            AddQuad(vh, xL, xR, yB, yT, 0f, 1f, 0f, 1f, bottom, top);
        }

        private static Color RainColorAt(Color color, float x, float y, Rect outer, float dNear, float dFar,
            float trackH, float fade, bool simple, bool horizontal, bool reversed)
        {
            if (simple) return color;
            float t = horizontal
                ? (outer.width <= 0.0001f ? 0f : Mathf.Clamp01((x - outer.xMin) / outer.width))
                : (outer.height <= 0.0001f ? 0f : Mathf.Clamp01((y - outer.yMin) / outer.height));
            if (reversed) t = 1f - t;
            float distance = Mathf.Lerp(dNear, dFar, t);
            color.a *= AlphaAtD(distance, trackH - fade, trackH, fade);
            return color;
        }

        private static void AddRainArc(VertexHelper vh, float cx, float cy, float outerRadius, float innerRadius,
            float a0, float a1, Color color, Rect outer, float dNear, float dFar, float trackH, float fade,
            float span, bool simple, bool horizontal = false, bool reversed = false)
        {
            int steps = Mathf.Clamp(Mathf.CeilToInt(outerRadius * 0.5f), 3, 12);
            float previousCos = Mathf.Cos(a0);
            float previousSin = Mathf.Sin(a0);
            for (int i = 1; i <= steps; i++)
            {
                float angle = Mathf.Lerp(a0, a1, i / (float)steps);
                float c = Mathf.Cos(angle);
                float s = Mathf.Sin(angle);
                Color c0 = RainColorAt(color, cx + previousCos * outerRadius, cy + previousSin * outerRadius,
                    outer, dNear, dFar, trackH, fade, simple, horizontal, reversed);
                Color c1 = RainColorAt(color, cx + c * outerRadius, cy + s * outerRadius,
                    outer, dNear, dFar, trackH, fade, simple, horizontal, reversed);
                AddRainPoly4(vh,
                    cx + previousCos * innerRadius, cy + previousSin * innerRadius,
                    cx + previousCos * outerRadius, cy + previousSin * outerRadius,
                    cx + c * outerRadius, cy + s * outerRadius,
                    cx + c * innerRadius, cy + s * innerRadius,
                    c0, c0, c1, c1);
                previousCos = c;
                previousSin = s;
            }
        }

        private static void AddRainPoly4(VertexHelper vh, float x0, float y0, float x1, float y1,
            float x2, float y2, float x3, float y3, Color c0, Color c1, Color c2, Color c3)
        {
            if (!HasVertexCapacity(vh.currentVertCount)) return;
            int i = vh.currentVertCount;
            UIVertex v = UIVertex.simpleVert;
            v.uv0 = new Vector4(0.5f, 0.5f, 0f, 0f);
            v.position = new Vector3(x0, y0, 0f); v.color = c0; vh.AddVert(v);
            v.position = new Vector3(x1, y1, 0f); v.color = c1; vh.AddVert(v);
            v.position = new Vector3(x2, y2, 0f); v.color = c2; vh.AddVert(v);
            v.position = new Vector3(x3, y3, 0f); v.color = c3; vh.AddVert(v);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i, i + 2, i + 3);
        }

        private static void DrawDottedRainRect(VertexHelper vh, RawRain rain, Rect r, Color near, Color far, bool simple,
            bool horizontal = false, bool reversed = false)
        {
            float length = horizontal ? r.width : r.height;
            var dots = new RainDotPattern(rain, length);
            for (int i = 0; i < dots.Count; i++)
            {
                Rect segment = dots.Segment(r, i, horizontal, reversed, out float from, out float to);
                float nearT = from / length, farT = to / length;
                float dNear = Mathf.Lerp(rain.dNear, rain.dFar, nearT);
                float dFar = Mathf.Lerp(rain.dNear, rain.dFar, farT);
                DrawRainQuad(vh, segment.xMin, segment.xMax, segment.yMin, segment.yMax, horizontal ? segment.width : segment.height,
                    Color.Lerp(near, far, nearT), Color.Lerp(near, far, farT), dNear, dFar, rain.trackHeight,
                    rain.fadePx, dFar - dNear, simple, horizontal, reversed);
            }
        }

        private static void DrawRainQuad(VertexHelper vh, float xL, float xR, float yB, float yT, float h, Color colNear, Color colFar,
            float dNear, float dFar, float trackH, float fade, float span, bool simple,
            bool horizontal = false, bool reversed = false)
        {
            // The ramp runs NEAR → FAR. `reversed` means the rect's LOW coordinate end is the FAR
            // end (Down, Left), so the two colours swap and the fade boundary is measured from the
            // high end instead. Flipping only the colours would still leave the fade split at the
            // wrong end; flipping only the split would paint the wrong side. Both flip together. /
            // 渐变沿**近→远**展开。`reversed` 表示矩形低坐标端是**远**端（下、左），故两色互换、
            // 渐隐边界改从高端量起。只翻颜色会让切分留在错端，只翻切分会涂错一侧——两者必须一起翻。
            Color cLow = reversed ? colFar : colNear;
            Color cHigh = reversed ? colNear : colFar;
            if (simple)
            {
                if (horizontal) AddQuadH(vh, xL, xR, yB, yT, cLow, cHigh);
                else AddQuad(vh, xL, xR, yB, yT, 0f, 1f, 0f, 1f, cLow, cHigh);
                return;
            }

            float fadeStartD = trackH - fade;
            float aNear = AlphaAtD(dNear, fadeStartD, trackH, fade);
            float aFar = AlphaAtD(dFar, fadeStartD, trackH, fade);
            Color cLowA = WithA(cLow, reversed ? aFar : aNear);
            Color cHighA = WithA(cHigh, reversed ? aNear : aFar);
            bool crosses = dNear < fadeStartD && dFar > fadeStartD;
            bool sampleTint = colNear.a != colFar.a && dNear >= fadeStartD && dFar > dNear;
            if (!crosses && !sampleTint)
            {
                if (horizontal) AddQuadH(vh, xL, xR, yB, yT, cLowA, cHighA);
                else AddQuad(vh, xL, xR, yB, yT, 0f, 1f, 0f, 1f, cLowA, cHighA);
                return;
            }
            float t = crosses ? (fadeStartD - dNear) / span : 0.5f;
            Color cMid = WithA(Color.Lerp(colNear, colFar, t),
                crosses ? 1f : AlphaAtD(Mathf.Lerp(dNear, dFar, t), fadeStartD, trackH, fade));
            // Fraction of the rect measured from its LOW end to the fade boundary: the boundary is
            // `t` away from the near end, which IS the high end when reversed. /
            // 从矩形低端量到渐隐边界的比例：边界距近端 `t`，而 reversed 时近端正是高端。
            float tLow = reversed ? 1f - t : t;
            if (horizontal)
            {
                // Split the quad along X at the fade boundary: the colour ramp runs left→right. /
                // 在渐隐边界处沿 X 切分四边形：颜色渐变沿左→右展开。
                float xMid = xL + tLow * h;
                AddQuadH(vh, xL, xMid, yB, yT, cLowA, cMid);
                AddQuadH(vh, xMid, xR, yB, yT, cMid, cHighA);
            }
            else
            {
                float yMid = yB + tLow * h;
                AddQuad(vh, xL, xR, yB, yMid, 0f, 1f, 0f, 0.5f, cLowA, cMid);
                AddQuad(vh, xL, xR, yMid, yT, 0f, 1f, 0.5f, 1f, cMid, cHighA);
            }
        }

        /// <summary>Axis-swapped quad for horizontal (Left/Right) trails: same four corners as
        /// AddQuad but the colour ramp runs left→right instead of bottom→top, so the trail's
        /// gradient and top-fade follow the X axis the drop actually travels along. /
        /// 水平（左/右）轨迹的轴交换四边形：四角与 AddQuad 相同，但颜色渐变沿左→右而非底→顶，
        /// 使轨迹渐变与顶部渐隐跟随雨滴真实行进的 X 轴。</summary>
        private static void AddQuadH(VertexHelper vh, float x0, float x1, float y0, float y1, Color left, Color right)
        {
            if (!HasVertexCapacity(vh.currentVertCount)) return;
            int i = vh.currentVertCount;
            UIVertex vert = UIVertex.simpleVert;
            Vector4 centreUv = new Vector4(0.5f, 0.5f, 0f, 0f);
            vert.position = new Vector3(x0, y0, 0f); vert.uv0 = centreUv; vert.color = left; vh.AddVert(vert);
            vert.position = new Vector3(x1, y0, 0f); vert.uv0 = centreUv; vert.color = right; vh.AddVert(vert);
            vert.position = new Vector3(x1, y1, 0f); vert.uv0 = centreUv; vert.color = right; vh.AddVert(vert);
            vert.position = new Vector3(x0, y1, 0f); vert.uv0 = centreUv; vert.color = left; vh.AddVert(vert);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i, i + 2, i + 3);
        }

        private static Color WithA(Color c, float mul)
        {
            c.a *= mul;
            return c;
        }

        private static float AlphaAtD(float d, float fadeStartD, float trackH, float fade)
        {
            if (d <= fadeStartD) return 1f;
            if (d >= trackH) return 0f;
            return (trackH - d) / fade;
        }

        internal static void AddQuad(VertexHelper vh, float x0, float x1, float y0, float y1,
            float u0, float u1, float v0, float v1, Color bot, Color top)
        {
            if (!HasVertexCapacity(vh.currentVertCount)) return;
            int i = vh.currentVertCount;
            UIVertex vert = UIVertex.simpleVert;
            // The UV bounds are a CONTRACT: the ghost sprite paths (repeat quad, 9-slice, tiling)
            // pass real per-corner UVs and every caller previously had them flattened to the
            // centre texel, so each quad sampled ONE texel and textured ghost rain degraded into
            // colour blocks / torn strips. Solid emitters pass the full 0..1 range, which is
            // exactly what the old centre-of-0..1 produced, so they are unaffected.
            // UV 边界是**契约**：鬼雨精灵路径（Repeat 单块、九宫格、平铺）传入真实的四角 UV，
            // 而此前一律被压成中心纹素——每片四边形只采一个 texel，贴图鬼雨退化成色块/断条。
            // 实色发射器传的是完整 0..1 区间，其中心恰是旧写法的结果，故不受影响。
            vert.position = new Vector3(x0, y0, 0f);
            vert.uv0 = new Vector4(u0, v0, 0f, 0f);
            vert.color = bot;
            vh.AddVert(vert);
            vert.position = new Vector3(x1, y0, 0f);
            vert.uv0 = new Vector4(u1, v0, 0f, 0f);
            vh.AddVert(vert);
            vert.position = new Vector3(x1, y1, 0f);
            vert.uv0 = new Vector4(u1, v1, 0f, 0f);
            vert.color = top;
            vh.AddVert(vert);
            vert.position = new Vector3(x0, y1, 0f);
            vert.uv0 = new Vector4(u0, v1, 0f, 0f);
            vh.AddVert(vert);
            vh.AddTriangle(i, i + 1, i + 2);
            vh.AddTriangle(i, i + 2, i + 3);
        }
    }

    /// <summary>
    /// Ghost rain sprite bodies — reproduced as uGUI Image.Type.Tiled did: with a bordered sprite
    /// (the 11px 9-slice GhostRain border) the inner region and border strips tile separately;
    /// borderless standalone textures use a single Repeat-wrapped UV quad / 鬼雨贴图本体——按
    /// uGUI Image.Type.Tiled 的行为复刻：带边框贴图（GhostRain 的 11px 九宫格）内区与边框条
    /// 分别平铺；无边框独立贴图用 Repeat wrap 的单四边形 UV 平铺
    /// </summary>
    public class GhostRainLayer : MaskableGraphic
    {
        internal const int MaxBorderTilesPerAxis = 32;
        internal const int MaxAtlasTilesPerAxis = 256;
        internal TileBudget tileBudget;

        // Sprite-space measurements shared by admission and emission.
        internal readonly struct TileBudget
        {
            internal readonly Vector4 Border;
            internal readonly float TileWidth, TileHeight;
            internal readonly bool Single, Bordered;
            private readonly bool present;
            public TileBudget(Vector4 border, float tileW, float tileH, bool single)
            {
                Border = border; TileWidth = tileW; TileHeight = tileH;
                Single = single;
                Bordered = HasBorder(border);
                present = true;
            }

            internal int MaxSourceVertices(float width, float height)
            {
                if (!present) return 0;
                if (Single) return 4;
                if (!Bordered) return 4 * AtlasTiles(width, TileWidth) * AtlasTiles(height, TileHeight);
                int x = BorderTiles(width, Border.x, Border.z, TileWidth, out _, out _);
                int y = BorderTiles(height, Border.y, Border.w, TileHeight, out _, out _);
                // A larger body stretches, but growth or shrinkage can reach the last fully
                // tiled size. A squeezed axis has zero center tiles and still has its two borders.
                return 4 * (2 + Mathf.Min(x, MaxBorderTilesPerAxis)) * (2 + Mathf.Min(y, MaxBorderTilesPerAxis));
            }
        }

        private static bool HasBorder(Vector4 b) => b.x > 0f || b.y > 0f || b.z > 0f || b.w > 0f;

        private static int BoundedTileCount(float span, float step, int limit)
        {
            if (span <= 0f) return 0;
            if (step <= 0f || !RainLayer.IsFinite(step)) return limit;
            float count = span / step;
            return count < limit ? Mathf.CeilToInt(count) : limit;
        }

        private static int BorderTiles(float size, float leading, float trailing, float step, out float start, out float end)
        {
            float inset = leading + trailing;
            if (inset > 0f && size <= inset)
            {
                start = end = size * (leading / inset);
                return 0;
            }
            start = leading;
            end = size - trailing;
            // Keep the emitted endpoint arithmetic: (size - trailing) - leading can round
            // differently from (size - leading) - trailing at a tile boundary.
            return BoundedTileCount(end - start, step, MaxBorderTilesPerAxis + 1);
        }

        private static int AtlasTiles(float size, float step)
            => BoundedTileCount(size - 0.01f, step, MaxAtlasTilesPerAxis);
        internal RainSystem System;

        /// <summary>True when the last rebuild actually emitted ghost geometry. Latched so the
        /// frame that removes the FINAL ghost drop still dirties this layer, otherwise its mesh
        /// would keep the last ghost drawn forever.
        /// 上一次重建是否真的发出了鬼雨几何。作为闩锁，使移除**最后一滴**鬼雨的那一帧仍会标脏
        /// 本层，否则其 mesh 会把最后一滴鬼雨永久留在画面上。</summary>
        internal bool HadGhostGeometry;
        private bool warnedVertexBudget;

        private Sprite sprite;
        public Sprite Sprite
        {
            get => sprite;
            set
            {
                sprite = value;
                System?.InvalidateGeometryBudget();
                tileBudget = default;
                if (value == null) return;
                Rect tr = value.textureRect;
                Vector4 b = value.border;
                float ppu = value.pixelsPerUnit > 0f ? 100f / value.pixelsPerUnit : 1f;
                float tw = (tr.width - b.x - b.z) * ppu;
                float th = (tr.height - b.y - b.w) * ppu;
                bool bordered = HasBorder(b);
                bool single = bordered && (tw <= 0f || th <= 0f)
                    || !bordered && RainLayer.IsStandaloneRect(value);
                if (!RainLayer.IsFinite(tw) || tw <= 0f) tw = tr.width > 0f ? tr.width : 1f;
                if (!RainLayer.IsFinite(th) || th <= 0f) th = tr.height > 0f ? tr.height : 1f;
                tileBudget = new TileBudget(b * ppu, tw, th, single);
            }
        }
        private KvRainEntryFade entryFade;

        protected override void OnDestroy()
        {
            if (entryFade != null) entryFade.Dispose();
            base.OnDestroy();
        }

        public override Texture mainTexture => Sprite != null ? Sprite.texture : base.mainTexture;

        public GhostRainLayer()
        {
            raycastTarget = false;
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (Sprite == null) return;
            // The latch must reflect whether THIS rebuild really emitted geometry. Setting it
            // unconditionally would re-arm on every rebuild and the MarkDirty guard above would
            // never stop skipping again — which is the exact waste this latch exists to remove.
            // Start pessimistic and raise it only when a quad is actually produced.
            // 闩锁必须反映**本次重建**是否真的发出了几何。无条件置位会在每次重建时重新武装，
            // 使上方的 MarkDirty 守卫再也停不下来——恰是它要消除的那种浪费。先按悲观置位，
            // 只有真正产出四边形时才抬起。
            HadGhostGeometry = false;
            Key[] keys = System != null ? System.Keys : null;
            if (keys == null) return;
            Rect tr = Sprite.textureRect;
            Texture tex = Sprite.texture;
            float tw = tex.width;
            float th = tex.height;
            Vector4 border = Sprite.border;
            // The GhostRain sprite carries an 11px 9-slice border (matching the Unity import
            // settings), and the old ghost Image used Image.Type.Tiled — which for a bordered
            // sprite tiles the INNER region and the border strips separately (per-tile quads),
            // not the whole texture. Port that layout here; whole-texture tiling (single Repeat
            // quad or per-tile quads) only applies to borderless sprites.
            // GhostRain 贴图带 11px 九宫格边框（与 Unity 导入设置一致），旧版鬼雨 Image 是
            // Image.Type.Tiled——带边框的 sprite 只平铺内侧区域，边框条单独按方向平铺
            //（逐四边形），而不是整张贴图重复。此处移植该布局；整图平铺（Repeat 单四边形
            // 或逐块四边形）仅适用于无边框贴图。
            // Outer = textureRect, inner = inset by border (uGUI DataUtility outer/inner UV) /
            // 外圈 = textureRect，内圈 = 内缩边框（uGUI DataUtility 的 outer/inner UV）
            float oL = tr.x / tw, oR = tr.xMax / tw, oB = tr.y / th, oT = tr.yMax / th;
            float iL = (tr.x + border.x) / tw, iR = (tr.xMax - border.z) / tw;
            float iB = (tr.y + border.y) / th, iT = (tr.yMax - border.w) / th;
            float tileW = tileBudget.TileWidth, tileH = tileBudget.TileHeight;
            Vector4 inset = tileBudget.Border;
            RainSystem rainSystem = System;
            List<int> activeKeys = rainSystem != null ? rainSystem.ActiveKeys : null;
            if (activeKeys == null) return;
            for (int a = 0; a < activeKeys.Count; a++)
            {
                int keyIndex = activeKeys[a];
                if ((uint)keyIndex >= (uint)keys.Length) continue;
                Key key = keys[keyIndex];
                if (key == null || key.rainList.Count == 0) continue;
                for (int d = 0; d < key.rainList.Count; d++)
                {
                    RawRain rain = key.rainList[d];
                    if (rain.removed || !rain.isGhost) continue;
                    if (!RainLayer.HasVertexCapacity(vh.currentVertCount))
                    {
                        if (!warnedVertexBudget)
                        {
                            warnedVertexBudget = true;
                            Loader.Warning("KeyViewer: ghost rain mesh reached its vertex budget; trailing geometry was omitted.");
                        }
                        return;
                    }
                    Rect r = rain.rect;
                    // Same hazard DrawDrop guards against, and it was missing HERE: this layer
                    // reads the SAME rain.rect from the SAME shared rainList. The old test
                    // (`r.width <= 0f`) is false for NaN AND for +/-Inf, so a single poisoned
                    // drop wrote 8 NaN vertices per quad into the shared ghost mesh and corrupted
                    // the ENTIRE ghost canvas (every key, every drop) on every frame for the rest
                    // of the session. AddTiled is worse: its `while (x < r.xMax - 0.01f)` loop has
                    // no iteration bound, so an infinite xMax never terminates and grows the
                    // VertexHelper until the process hangs.
                    // 与 DrawDrop 相同、而此处**缺失**的防护：这一层读的是**同一个**共享 rainList
                    // 里的**同一个** rain.rect。旧判据（`r.width <= 0f`）对 NaN 与 ±Inf 都为假，
                    // 故一滴坏雨滴就会把每帧 8 个 NaN 顶点写进共享鬼雨 mesh，把**整块**鬼雨画布
                    // （所有键、所有雨滴）在本次会话余下时间里全部搞坏。AddTiled 更糟：它的
                    // `while (x < r.xMax - 0.01f)` 循环**没有迭代上限**，xMax 为无穷时永不退出，
                    // 不断撑大 VertexHelper 直到进程卡死。
                    if (!RainLayer.IsFiniteRect(r) || r.width <= 0f || r.height <= 0f
                        || !RainLayer.IsFinite(rain.scaleF) || rain.scaleF <= 0f) continue;
                    // A real drop is about to be emitted — raise the latch so the NEXT MarkDirty
                    // knows this layer still has content worth clearing.
                    // 即将发出真实雨滴——抬起闩锁，使下一次 MarkDirty 知道本层仍有需清空的内容。
                    HadGhostGeometry = true;
                    Color c = rain.mainColor;
                    c.a *= rain.alpha;
                    VertexHelper target = vh;
                    int first = rain.TrackRotation == 0f ? 0 : vh.currentVertCount;
                    bool fadeEntry = KvRainEntryFade.HasEntry(rain);
                    if (fadeEntry)
                    {
                        if (entryFade == null) entryFade = new KvRainEntryFade();
                        entryFade.Scratch.Clear();
                        target = entryFade.Scratch;
                    }
                    bool horizontal = rain.direction == 2 || rain.direction == 3;
                    bool reversed = rain.direction == 1 || rain.direction == 2;
                    bool dotted = rain.HasDottedTrail;
                    var dots = dotted ? new RainDotPattern(rain, horizontal ? r.width : r.height) : default;
                    int count = dotted ? dots.Count : 1;
                    for (int i = 0; i < count; i++)
                    {
                        Rect body = dotted ? dots.Segment(r, i, horizontal, reversed, out _, out _) : r;
                        if (tileBudget.Bordered && !tileBudget.Single)
                            DrawTiledWithBorder(target, body, c, inset.x, inset.z, inset.y, inset.w,
                                tileW, tileH, oL, iL, iR, oR, oB, iB, iT, oT);
                        else if (tileBudget.Bordered)
                            RainLayer.AddQuad(target, body.xMin, body.xMax, body.yMin, body.yMax, oL, oR, oB, oT, c, c);
                        else if (tileBudget.Single)
                            RainLayer.AddQuad(target, body.xMin, body.xMax, body.yMin, body.yMax,
                                0f, body.width / tileW, 0f, body.height / tileH, c, c);
                        else
                            AddTiled(target, body, tr, tw, th, tileW, tileH, c);
                    }
                    bool complete = !fadeEntry || entryFade.Append(vh, rain);
                    if (rain.TrackRotation != 0f) RainLayer.RotateTrackVertices(vh, first, rain);
                    if (!complete)
                    {
                        if (!warnedVertexBudget)
                        {
                            warnedVertexBudget = true;
                            Loader.Warning("KeyViewer: ghost rain entrance fade reached its vertex budget; trailing geometry was omitted.");
                        }
                        return;
                    }
                }
            }
        }

        /// <summary>
        /// Port of uGUI Image.Type.Tiled for a bordered sprite (GenerateTiledSpriteToVertexBuffer):
        /// the border strips tile only along their own direction — sampled from the inner band —
        /// and the center region tiles as whole quads clipped at the edge. Borders squeeze
        /// proportionally when the rect is smaller than the combined borders (GetAdjustedBorders).
        /// uGUI Image.Type.Tiled 带边框 sprite 的移植（GenerateTiledSpriteToVertexBuffer）：
        /// 边框条只沿自身方向平铺——取样自内侧带——中心区域整块平铺并在边缘裁剪。
        /// 矩形容不下两侧边框时按比例压缩（GetAdjustedBorders）。
        /// </summary>
        private static void DrawTiledWithBorder(VertexHelper vh, Rect r, Color c,
            float bx, float bz, float by, float bw, float tileW, float tileH,
            float oL, float iL, float iR, float oR, float oB, float iB, float iT, float oT)
        {
            int nTilesW = BorderTiles(r.width, bx, bz, tileW, out float xMin, out float xMax);
            int nTilesH = BorderTiles(r.height, by, bw, tileH, out float yMin, out float yMax);
            // A user-replaceable ghost sprite and a large custom node can otherwise turn one drop
            // into an unbounded nested tile loop. The border path historically had no cap at all;
            // fail soft to one stretched quad when the requested tile count is pathological. This
            // preserves a visible ghost and, more importantly, makes one malformed asset unable to
            // freeze the main thread or allocate millions of vertices.
            // 可替换鬼雨贴图配合大自定义节点会把一滴雨变成无界嵌套平铺循环。带边框路径此前完全没
            // 上限；遇到病态平铺数量时退化为一个拉伸四边形，保留可见鬼雨并防止主线程卡死/顶点爆炸。
            // A squeezed axis has no center tiles. The other axis still has its own border strips.
            // 一根轴被边框挤满时中心没有平铺，另一根轴仍需画自己的边条。
            if (nTilesW > MaxBorderTilesPerAxis || nTilesH > MaxBorderTilesPerAxis)
            {
                RainLayer.AddQuad(vh, r.xMin, r.xMax, r.yMin, r.yMax, oL, oR, oB, oT, c, c);
                return;
            }
            float px = r.xMin, py = r.yMin;

            // Center tiles / 中心平铺
            for (int j = 0; nTilesW > 0 && j < nTilesH; j++)
            {
                float y1 = yMin + j * tileH, y2 = y1 + tileH;
                float vClip = iT;
                if (y2 > yMax) { vClip = iB + (iT - iB) * (yMax - y1) / (y2 - y1); y2 = yMax; }
                for (int i = 0; i < nTilesW; i++)
                {
                    float x1 = xMin + i * tileW, x2 = x1 + tileW;
                    float uClip = iR;
                    if (x2 > xMax) { uClip = iL + (iR - iL) * (xMax - x1) / (x2 - x1); x2 = xMax; }
                    RainLayer.AddQuad(vh, px + x1, px + x2, py + y1, py + y2, iL, uClip, iB, vClip, c, c);
                }
            }
            // Left and right border columns, tiled vertically from the inner band / 左右边框列，
            // 取样内侧带纵向平铺
            for (int j = 0; j < nTilesH; j++)
            {
                float y1 = yMin + j * tileH, y2 = y1 + tileH;
                float vClip = iT;
                if (y2 > yMax) { vClip = iB + (iT - iB) * (yMax - y1) / (y2 - y1); y2 = yMax; }
                RainLayer.AddQuad(vh, px, px + xMin, py + y1, py + y2, oL, iL, iB, vClip, c, c);
                RainLayer.AddQuad(vh, px + xMax, px + r.width, py + y1, py + y2, iR, oR, iB, vClip, c, c);
            }
            // Bottom and top border rows, tiled horizontally from the inner band / 上下边框行，
            // 取样内侧带横向平铺
            for (int i = 0; i < nTilesW; i++)
            {
                float x1 = xMin + i * tileW, x2 = x1 + tileW;
                float uClip = iR;
                if (x2 > xMax) { uClip = iL + (iR - iL) * (xMax - x1) / (x2 - x1); x2 = xMax; }
                RainLayer.AddQuad(vh, px + x1, px + x2, py, py + yMin, iL, uClip, oB, iB, c, c);
                RainLayer.AddQuad(vh, px + x1, px + x2, py + yMax, py + r.height, iL, uClip, iT, oT, c, c);
            }
            // Corners / 四角
            RainLayer.AddQuad(vh, px, px + xMin, py, py + yMin, oL, iL, oB, iB, c, c);
            RainLayer.AddQuad(vh, px + xMax, px + r.width, py, py + yMin, iR, oR, oB, iB, c, c);
            RainLayer.AddQuad(vh, px, px + xMin, py + yMax, py + r.height, oL, iL, iT, oT, c, c);
            RainLayer.AddQuad(vh, px + xMax, px + r.width, py + yMax, py + r.height, iR, oR, iT, oT, c, c);
        }

        private static void AddTiled(VertexHelper vh, Rect r, Rect tr, float texW, float texH, float tileW, float tileH, Color c)
        {
            float u0 = tr.x / texW, u1 = tr.xMax / texW;
            float v0 = tr.y / texH, v1 = tr.yMax / texH;
            // Count in rect-local coordinates. Translating a drop must not change how many
            // tiles it requests or accumulate rounding error across a row of 256 tiles.
            if (!RainLayer.IsFinite(tileW) || tileW <= 0f) tileW = r.width > 0f ? r.width : 1f;
            if (!RainLayer.IsFinite(tileH) || tileH <= 0f) tileH = r.height > 0f ? r.height : 1f;
            int nx = AtlasTiles(r.width, tileW), ny = AtlasTiles(r.height, tileH);
            for (int tx = 0; tx < nx; tx++)
            {
                float localX = tx * tileW;
                float x0 = r.xMin + localX;
                float x1 = r.xMin + Mathf.Min(r.width, (tx + 1) * tileW);
                float wTile = Mathf.Min(tileW, r.width - localX);
                float uu1 = u0 + (u1 - u0) * (wTile / tileW);
                for (int ty = 0; ty < ny; ty++)
                {
                    float localY = ty * tileH;
                    float y0 = r.yMin + localY;
                    float y1 = r.yMin + Mathf.Min(r.height, (ty + 1) * tileH);
                    float hTile = Mathf.Min(tileH, r.height - localY);
                    float vv1 = v0 + (v1 - v0) * (hTile / tileH);
                    RainLayer.AddQuad(vh, x0, x1, y0, y1, u0, uu1, v0, vv1, c, c);
                }
            }
        }
    }
}
