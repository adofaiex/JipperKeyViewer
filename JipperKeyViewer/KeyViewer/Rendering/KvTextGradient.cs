// Static left-to-right glyph gradients for key labels and counts.
// This is a light, non-animated counterpart to Quartz's CSS glyph-gradient path: colors are
// applied only when the text or gradient settings change, never once per character per frame.
// 静态左右字形渐变：Quartz CSS 路径的轻量非动画版本，仅在文字或渐变设置变化时更新，
// 不逐帧逐字符重算。
using System.Collections.Generic;
using TMPro;
using UnityEngine;
using JipperKeyViewer.KeyViewer.Settings;

namespace JipperKeyViewer.KeyViewer
{
    public partial class KeyViewer
    {
        private sealed class TextGradientState
        {
            public string Text;
            public Color Left;
            public Color Right;
            public Color TopLeft;
            public Color TopRight;
            public Color BottomLeft;
            public Color BottomRight;
            public bool Corner;
            public FmGradientPaint Paint;
            public float PaintOpacity;
            public Color32[] PaintedColors;
            public Vector3[] PaintedPositions;
            public int PaintedVertexCount;
        }

        private readonly Dictionary<TMP_Text, TextGradientState> textGradientStates =
            new Dictionary<TMP_Text, TextGradientState>();

        private bool HasTextGradientSettings()
        {
            if (textGradientStates.Count > 0) return true;
            ProfileData d = Settings.Data;
            if (d.EnableKeyTextGradient || d.EnableCountTextGradient) return true;
            if (!IsCustomLayout || d.CustomNodes == null) return false;
            // Cached per document. This runs EVERY frame, and with no gradient anywhere — the
            // factory default — it used to walk all CustomNodes just to return false, which is
            // pure O(nodes) cost on the default path (a 2048-node document: 2048 iterations per
            // frame, forever). The answer only changes when the node list does.
            // 按文档缓存。该判断**每帧**运行，而在完全没有渐变时（出厂默认）此前都要遍历全部
            // CustomNodes 只为返回 false——纯粹的 O(节点数) 开销落在默认路径上（2048 节点的文档
            // 即每帧 2048 次迭代，且永不停歇）。该答案只在节点表变化时才可能改变。
            if (customGradientCacheCount == d.CustomNodes.Count)
                return customGradientCacheResult;
            bool found = false;
            for (int i = 0; i < d.CustomNodes.Count; i++)
            {
                FmNode node = d.CustomNodes[i];
                if (node != null && (node.UseTextGradient || node.UseCountTextGradient)) { found = true; break; }
            }
            customGradientCacheCount = d.CustomNodes.Count;
            customGradientCacheResult = found;
            return found;
        }

        /// <summary>Document-length stamp + answer for the per-frame scan above. Cleared on every
        // overlay rebuild so an edit that keeps the node COUNT (toggling a gradient on an existing
        // node) is still picked up. / 上面的逐帧扫描所用的「文档长度戳 + 答案」。每次覆盖层重建都
        // 清空，使**节点数不变**的编辑（在已有节点上切换渐变）仍能被看到。</summary>
        private int customGradientCacheCount = -1;
        private bool customGradientCacheResult;

        /// <summary>Forget the cached scan; call whenever the node list is rebuilt or edited. /
        /// 忘记缓存的扫描结果；节点表重建或被编辑时调用。</summary>
        internal void InvalidateGradientScanCache() => customGradientCacheCount = -1;

        private void TickTextGradients()
        {
            if (Keys == null) return;
            if (!HasTextGradientSettings())
            {
                // No gradient anywhere, but states may still be recorded — the FreeMake editor's
                // in-place refresh path deliberately does NOT rebuild the overlay, so turning the
                // LAST gradient off left every affected label stuck on the white base colour that
                // was forced while it was active. Nothing else writes the solid colour back: the
                // press path only runs on a key edge, so the labels stayed white until the user
                // happened to press something. Restore them here so every path that removes the
                // last gradient (editor toggle, node delete, profile switch) is covered, not just
                // the one that happens to rebuild.
                // 全局已无渐变，但状态可能仍有记录——FreeMake 编辑器的就地刷新路径**刻意**不重建
                // 覆盖层，于是关掉**最后一个**渐变会把受影响的标签永久留在「渐变生效期间强制」的
                // 白色基色上。没有别处会写回实色：按压路径只在按键边沿跑，故标签会一直白到用户
                // 碰巧按了某个键。在此处恢复，使「移除最后一个渐变」的所有路径（编辑器开关、
                // 删除节点、切换配置）都被覆盖，而不只是碰巧会重建的那一条。
                if (textGradientStates.Count == 0) return;
                textGradientStates.Clear();
                for (int i = 0; i < Keys.Length; i++) RestoreSolidTextColor(Keys[i]);
                RestoreSolidTextColor(Kps);
                RestoreSolidTextColor(Total);
                return;
            }
            // Drop entries whose TMP_Text was destroyed (foot-key reset, node deletion). Keeping
            // them both pins a managed reference to a dead component and keeps HasTextGradientSettings
            // true forever, so Tick would walk every key every frame with nothing to draw. / 清理已
            // 销毁文本的缓存项：否则既会一直持有托管引用，又会让 HasTextGradientSettings 永远为真，
            // 导致每帧空转遍历全部按键。
            if (textGradientStates.Count > 0)
            {
                List<TMP_Text> dead = null;
                foreach (KeyValuePair<TMP_Text, TextGradientState> kv in textGradientStates)
                    if (kv.Key == null)
                    {
                        (dead ?? (dead = new List<TMP_Text>())).Add(kv.Key);
                    }
                if (dead != null)
                    foreach (TMP_Text t in dead) textGradientStates.Remove(t);
            }
            for (int i = 0; i < Keys.Length; i++)
                ApplyTextGradientToKey(Keys[i]);
            // KPS/Total are separate roots in fixed layouts and may not be present in Keys.
            ApplyTextGradientToKey(Kps);
            ApplyTextGradientToKey(Total);
        }

        /// <summary>Put a key's label and count back on their solid colours, undoing the white base
        /// that a gradient forces. Shared by the "no gradients left" sweep above and the
        /// per-text restore when a single gradient is switched off.
        /// 把某个按键的标签与计数恢复到实色，抵消渐变强制写入的白色基色。「全局无渐变」的清扫与
        /// 单个渐变关闭时的逐文本恢复共用。
        /// </summary>
        private void RestoreSolidTextColor(Key key)
        {
            if (key == null) return;
            ApplySolidTextColor(key, key.text, PrimaryTextShowsStatValue(key, key.CustomNode, key.isPressed));
            ApplySolidTextColor(key, key.value, true);
        }

        private void ApplySolidTextColor(Key key, TMP_Text text, bool count)
        {
            if (text == null) return;
            Color restored = ResolveSolidTextColor(key, count);
            if (IsCustomLayout && key?.CustomNode != null)
                restored.a *= global::JipperKeyViewer.KeyViewer.KeyViewer.EffectiveTextOpacity(key.CustomNode, count);
            text.color = restored;
        }

        private void ApplyTextGradientToKey(Key key)
        {
            if (key == null) return;
            bool pressed = key.isPressed;
            bool primaryIsCount = PrimaryTextShowsStatValue(key, key.CustomNode, pressed);
            ResolveTextGradient(key, primaryIsCount, pressed, out bool labelOn, out Color labelLeft, out Color labelRight,
                out bool labelCorner, out Color labelTL, out Color labelTR, out Color labelBL, out Color labelBR);
            ApplyTextGradient(key.text, labelOn, labelLeft, labelRight, labelCorner, labelTL, labelTR, labelBL, labelBR, key, primaryIsCount);
            if (key.value == null) return;
            ResolveTextGradient(key, true, pressed, out bool countOn, out Color countLeft, out Color countRight,
                out bool countCorner, out Color countTL, out Color countTR, out Color countBL, out Color countBR);
            ApplyTextGradient(key.value, countOn, countLeft, countRight, countCorner, countTL, countTR, countBL, countBR, key, true);
        }

        private void ApplyTextGradient(TMP_Text text, bool enabled, Color left, Color right,
            bool corner, Color topLeft, Color topRight, Color bottomLeft, Color bottomRight, Key key, bool count)
        {
            if (text == null) return;
            if (!enabled)
            {
                if (textGradientStates.Remove(text)) ApplySolidTextColor(key, text, count);
                return;
            }

            string value = text.text ?? string.Empty;
            FmGradientPaint paint = key?.CustomNode?.GetTextGradientPaint(count, key.isPressed);
            if (paint != null)
            {
                ApplyDetailedTextGradient(text, value, paint, EffectiveTextOpacity(key.CustomNode, count));
                return;
            }
            // Hand-edited / third-party profiles can carry NaN colors; Color32 conversion turns
            // those into 0 (solid black). Fall back to white instead of writing garbage vertices.
            // 手改或第三方配置可能带 NaN 颜色，转成 Color32 会变成纯黑；回退白色而不是写入坏顶点色。
            if (IsInvalidGradientColor(left)) left = Color.white;
            if (IsInvalidGradientColor(right)) right = Color.white;
            // The press path writes the SOLID text color unconditionally (ApplyCustomKeyColors /
            // UpdateKeyColors), and TMP rebuilds the mesh from m_fontColor at the end of the frame.
            // Force the gradient's white base back BEFORE the cache early-return — otherwise the
            // label keeps rendering the pressed solid colour and the gradient never comes back.
            //
            // That white write is ITSELF the dirty trigger, though, and this is why the cache used
            // to be wrong in the other direction: TMP_Text.color's setter sets m_havePropertiesChanged
            // and calls SetVerticesDirty(), which registers a PreRender rebuild, and
            // GenerateTextMesh() unconditionally repaints every vertex colour from m_fontColor32.
            // So a press scheduled a repaint back to solid, we wrote white, the cache below saw
            // unchanged Text/Left/Right and returned — and PreRender then repainted the whole label
            // white. The gradient was destroyed by the very line meant to protect it, and nothing
            // re-applied it because the label's text never changes again. The same happens when a
            // hidden label is re-activated: SetActive(true) -> OnEnable -> SetAllDirty() registers
            // the rebuild, and the colour is already white so the cache hits and returns.
            //
            // Hence the extra condition: the cache is only trusted while the mesh still actually
            // carries the tint we wrote. TMP repaints meshInfo[].colors32 in place, so reading the
            // first visible character's colour detects the repaint for the cost of one array read.
            // 按压路径会无条件写实色并在帧末重建 mesh；必须在缓存早退之前把渐变基色改回白色，
            // 否则标签会一直渲染按下实色、渐变再也回不来。
            //
            // 但这行白色写入**本身就是**标脏的触发器，这也正是旧缓存错在另一侧的原因：
            // TMP_Text.color 的 setter 置 m_havePropertiesChanged 并调 SetVerticesDirty()，
            // 注册一次 PreRender 重建，而 GenerateTextMesh() 会无条件用 m_fontColor32 重绘每个
            // 顶点色。于是按压安排了一次回刷，按压路径写实色，本行写白色，下面的缓存看到
            // Text/Left/Right 都没变便 return——随后 PreRender 把整条标签重绘成纯白。渐变正是被
            // 这行本该保护它的代码毁掉的，而且因为标签文字再也不变，没有任何东西会重新应用它。
            // 隐藏标签重新激活时同理：SetActive(true) → OnEnable → SetAllDirty() 注册重建，
            // 而颜色已经是白色，缓存命中即 return。
            //
            // 故增加一个条件：只在 mesh 仍**确实**带着我们写入的着色时才信任缓存。TMP 就地重绘
            // meshInfo[].colors32，故读第一个可见字符的颜色即能以一次数组读取检测到重绘。
            bool baseColorChanged = text.color != Color.white;
            if (baseColorChanged) text.color = Color.white;
            bool cornerChanged = corner
                && (!IsInvalidGradientColor(topLeft) || !IsInvalidGradientColor(topRight)
                    || !IsInvalidGradientColor(bottomLeft) || !IsInvalidGradientColor(bottomRight));
            if (cornerChanged)
            {
                if (IsInvalidGradientColor(topLeft)) topLeft = left;
                if (IsInvalidGradientColor(topRight)) topRight = right;
                if (IsInvalidGradientColor(bottomLeft)) bottomLeft = left;
                if (IsInvalidGradientColor(bottomRight)) bottomRight = right;
            }
            if (!baseColorChanged
                && textGradientStates.TryGetValue(text, out TextGradientState state)
                && state.Paint == null && state.Text == value && state.Left == left && state.Right == right
                && state.Corner == cornerChanged
                && (!cornerChanged || (state.TopLeft == topLeft && state.TopRight == topRight
                    && state.BottomLeft == bottomLeft && state.BottomRight == bottomRight))
                && GradientStillApplied(text, left, right, cornerChanged, topLeft, topRight, bottomLeft, bottomRight))
                return;

            // Vertex colors are multiplied by TMP_Text.color. Keep the base color white while a
            // gradient is active; when disabled, ResolveSolidTextColor restores the user's color.
            // ignoreActiveState: a hidden label/count (HideLabel / CountShowWhilePressed) would make
            // ForceMeshUpdate skip the rebuild, after which the text would come back plain white.
            // / 必须忽略激活状态：隐藏的文字若跳过重建，重新显示时会是纯白。
            // (This TMP version returns void, so success is inferred from the mesh info below.)
            text.ForceMeshUpdate(true);
            TMP_TextInfo info = text.textInfo;
            if (info == null || info.characterCount <= 0)
            {
                // Nothing to tint (empty or not yet parsed). Remember the state only when the text
                // really is empty; otherwise drop it so a later tick retries the real build.
                if (string.IsNullOrEmpty(value)) textGradientStates[text] =
                    new TextGradientState
                    {
                        Text = value, Left = left, Right = right, Corner = cornerChanged,
                        TopLeft = topLeft, TopRight = topRight, BottomLeft = bottomLeft, BottomRight = bottomRight
                    };
                else textGradientStates.Remove(text);
                return;
            }

            int charCount = info.characterCount;
            // tx must be the ordinal among VISIBLE characters: info.characterInfo also carries
            // invisible entries (spaces, control chars), and the old raw-index version skewed the
            // horizontal interpolation whenever a label contained one.
            // tx 必须按**可见**字符序号计：characterInfo 里还带着不可见条目（空格、控制字符），
            // 旧版用原始下标会让含空格的标签水平插值整体偏移。
            int visibleTotal = 0;
            for (int i = 0; i < charCount; i++)
                if (info.characterInfo[i].isVisible) visibleTotal++;
            int visibleOrdinal = 0;
            for (int i = 0; i < charCount; i++)
            {
                ref TMP_CharacterInfo character = ref info.characterInfo[i];
                if (!character.isVisible) continue;
                int material = character.materialReferenceIndex;
                if (material < 0 || material >= info.meshInfo.Length)
                    continue;
                Color32[] colors = info.meshInfo[material].colors32;
                if (colors == null) continue;
                float tx = visibleTotal > 1 ? (float)visibleOrdinal / (visibleTotal - 1) : 0f;
                visibleOrdinal++;
                int vertex = character.vertexIndex;
                if (vertex < 0 || vertex + 3 >= colors.Length) continue;
                WriteGlyphGradient(colors, vertex, tx, cornerChanged,
                    left, right, topLeft, topRight, bottomLeft, bottomRight);
            }
            text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
            textGradientStates[text] = new TextGradientState
            {
                Text = value, Left = left, Right = right, Corner = cornerChanged,
                TopLeft = topLeft, TopRight = topRight, BottomLeft = bottomLeft, BottomRight = bottomRight
            };
        }

        /// <summary>
        /// The one and only per-glyph gradient mapping, shared by the WRITE path and by
        /// <see cref="GradientStillApplied"/>. Keeping it in a single place is the point: the
        /// verification path has to mirror the writer exactly, and two copies of this quad arithmetic
        /// drift the moment either side changes.
        ///
        /// TMP's per-glyph quad is BL, TL, TR, BR at offsets 0..3 of `vertex` (=
        /// TMP_CharacterInfo.vertexIndex, the glyph's ABSOLUTE first vertex in the mesh: 0, 4, 8, …).
        /// `vertex` carries no row information — the old `vertexIndex &lt; 2` test folded every glyph
        /// onto one of the two stops, so a single-character label rendered solid bottomLeft and the
        /// BL→BR gradient never appeared at all.
        /// `t` is the glyph's horizontal position among the VISIBLE characters, 0..1.
        /// Pure: touches no TMP type, so it is exercisable offline by the Harness.
        ///
        /// 写路径与 <see cref="GradientStillApplied"/> 共用的**唯一**逐字形渐变映射。集中一处正是要点：
        /// 验证路径必须与写路径完全一致，而这份四边形算术一旦被复制成两份，任何一侧改动都会立刻失步。
        /// TMP 每字形四顶点为 BL,TL,TR,BR，偏移 0..3；`vertex`（即 TMP_CharacterInfo.vertexIndex）是
        /// 该字形在 mesh 里的**绝对**首顶点下标（0,4,8,…），本身不携带行信息——旧版 `vertexIndex &lt; 2`
        /// 把每个字形折到两个色标之一，于是单字符标签渲染成纯 bottomLeft、BL→BR 渐变完全不可见。
        /// `t` 是该字形在**可见**字符中的水平位置，0..1。本方法为纯函数、不触碰任何 TMP 类型，
        /// 故 Harness 可在离线环境下直接驱动它。
        /// </summary>
        internal static void WriteGlyphGradient(Color32[] colors, int vertex, float t, bool corner,
            Color left, Color right, Color topLeft, Color topRight, Color bottomLeft, Color bottomRight)
        {
            if (corner)
            {
                Color32 bottom = Color32.Lerp(bottomLeft, bottomRight, t);
                Color32 top = Color32.Lerp(topLeft, topRight, t);
                colors[vertex] = bottom;
                colors[vertex + 1] = top;
                colors[vertex + 2] = top;
                colors[vertex + 3] = bottom;
                return;
            }
            // The horizontal gradient is inherently per-character, so all four vertices legitimately
            // share one colour here. / 水平渐变本就逐字符，四顶点共享一色。
            Color32 color = (Color32)Color.Lerp(left, right, t);
            colors[vertex] = color;
            colors[vertex + 1] = color;
            colors[vertex + 2] = color;
            colors[vertex + 3] = color;
        }

        /// <summary>Is the tint we last wrote still present in TMP's mesh? A press, a font change,
        /// or re-activating a hidden label all schedule a PreRender rebuild, and
        /// GenerateTextMesh() repaints every vertex colour from the (now white) base colour — so
        /// "the inputs did not change" is NOT evidence that the rendered result did not change.
        /// Mirror the WRITE path exactly, PER VERTEX, by calling the very same
        /// <see cref="WriteGlyphGradient"/> and comparing the result byte for byte.
        ///
        /// The old probe compared only the FIRST visible character against Lerp(left, left, t) — and
        /// with the default white left stop that expected value IS the repainted white, so a
        /// destroyed gradient was judged "still applied" and never re-applied (the label stayed solid
        /// white for the session; counts escaped only because their text changes every press). A
        /// multi-character label always has a vertex whose expected colour differs from the base, so
        /// scanning all of them disambiguates; a SINGLE-character label with a white left stop is
        /// visually identical either way (t=0 renders `left` = the base), so nothing is lost.
        /// Runs only on a cache hit; O(visible glyphs × 4) byte compares.
        ///
        /// 我们上次写入的着色是否还在 TMP 的 mesh 里？按压、换字体、重新激活隐藏标签都会安排一次
        /// PreRender 重建，而 GenerateTextMesh() 会用（此时为白色的）基色重绘每个顶点色——故
        /// 「输入没变」**不能**证明「渲染结果没变」。因此这里逐顶点复用
        /// <see cref="WriteGlyphGradient"/> 计算期望值再逐分量比较：写与校验共用同一份映射，
        /// 任何一侧改动都不会失步。旧探针只读第一个可见字符并与 Lerp(left, left, t) 比较——默认
        /// 左端点是白色时，该期望值**恰好就是**重绘后的白色，于是被毁掉的渐变被判成「仍在」而
        /// 永不重写（标签整场纯白；计数只因每次按压都变文本而幸免）。多字符标签总有顶点的期望色
        /// 不同于基色，全量扫描即可区分；左端点为白的**单**字符标签两种状态视觉本就相同（t=0
        /// 渲染 left = 基色），并无损失。仅在缓存命中时运行；O(可见字形 × 4) 次字节比较。
        /// </summary>
        private static bool GradientStillApplied(TMP_Text text, Color left, Color right,
            bool corner, Color topLeft, Color topRight, Color bottomLeft, Color bottomRight)
        {
            TMP_TextInfo info = text.textInfo;
            if (info == null || info.characterCount <= 0) return true; // nothing to tint yet
            int charCount = info.characterCount;
            int visibleTotal = 0;
            for (int i = 0; i < charCount; i++)
                if (info.characterInfo[i].isVisible) visibleTotal++;
            int visibleOrdinal = 0;
            for (int i = 0; i < charCount; i++)
            {
                ref TMP_CharacterInfo character = ref info.characterInfo[i];
                if (!character.isVisible) continue;
                int material = character.materialReferenceIndex;
                if (material < 0 || material >= info.meshInfo.Length) continue;
                Color32[] colors = info.meshInfo[material].colors32;
                int vertex = character.vertexIndex;
                if (colors == null || vertex < 0 || vertex + 3 >= colors.Length) continue;
                float tx = visibleTotal > 1 ? (float)visibleOrdinal / (visibleTotal - 1) : 0f;
                visibleOrdinal++;
                // Compute the expectation with the WRITE path's own helper, then compare components
                // (this Unity version's Color32 has no == operator).
                // 用写路径自己的辅助函数算期望值，再逐分量比较（该版本 Unity 的 Color32 无 == 运算符）。
                Color32[] want = glyphScratch;
                WriteGlyphGradient(want, 0, tx, corner,
                    left, right, topLeft, topRight, bottomLeft, bottomRight);
                for (int v = 0; v < 4; v++)
                {
                    Color32 expect = want[v];
                    Color32 got = colors[vertex + v];
                    if (got.r != expect.r || got.g != expect.g || got.b != expect.b || got.a != expect.a)
                        return false;
                }
            }
            return true; // every visible glyph still carries our gradient
        }

        // Scratch quad for GradientStillApplied's expectation; never escapes the method. Only ever
        // touched from the (single-threaded) render pass.
        // GradientStillApplied 期望值的暂存四边形；不会逸出方法，只在单线程渲染路径中使用。
        private static readonly Color32[] glyphScratch = new Color32[4];

        private void ApplyDetailedTextGradient(TMP_Text text, string value, FmGradientPaint paint, float opacity)
        {
            bool baseChanged = text.color != Color.white;
            if (baseChanged) text.color = Color.white;
            textGradientStates.TryGetValue(text, out TextGradientState state);
            if (!baseChanged && state?.Paint == paint && state.Text == value && state.PaintOpacity == opacity
                && DetailedGlyphsMatch(text.textInfo, state)) return;

            text.ForceMeshUpdate(true);
            TMP_TextInfo info = text.textInfo;
            if (info == null || info.characterCount == 0 && value.Length != 0)
            {
                textGradientStates.Remove(text);
                return;
            }
            state = state ?? new TextGradientState();
            state.Text = value;
            state.Paint = paint;
            state.PaintOpacity = opacity;
            if (PaintDetailedGlyphs(info, paint, opacity, state))
                text.UpdateVertexData(TMP_VertexDataUpdateFlags.Colors32);
            textGradientStates[text] = state;
        }

        private static bool GlyphMesh(TMP_TextInfo info, int i, out Vector3[] vertices, out Color32[] colors, out int start)
        {
            ref TMP_CharacterInfo glyph = ref info.characterInfo[i];
            start = glyph.vertexIndex;
            vertices = null;
            colors = null;
            if (!glyph.isVisible || glyph.materialReferenceIndex < 0 || glyph.materialReferenceIndex >= info.meshInfo.Length) return false;
            var mesh = info.meshInfo[glyph.materialReferenceIndex];
            vertices = mesh.vertices;
            colors = mesh.colors32;
            return start >= 0 && vertices != null && start <= vertices.Length - 4
                && colors != null && start <= colors.Length - 4;
        }

        private static bool DetailedGlyphsMatch(TMP_TextInfo info, TextGradientState snapshot)
        {
            if (info == null) return false;
            int at = 0;
            for (int i = 0; i < info.characterCount; i++)
            {
                if (!GlyphMesh(info, i, out var vertices, out var colors, out int start)) continue;
                if (at + 4 > snapshot.PaintedVertexCount) return false;
                for (int j = 0; j < 4; j++, at++)
                {
                    Color32 c = colors[start + j], expected = snapshot.PaintedColors[at];
                    if (c.r != expected.r || c.g != expected.g || c.b != expected.b || c.a != expected.a
                        || vertices[start + j] != snapshot.PaintedPositions[at]) return false;
                }
            }
            return at == snapshot.PaintedVertexCount;
        }

        // TMP owns glyph topology. Sample in the bounding box of the actual visible glyphs
        // (including fallback font meshes), rather than at character ordinals or node corners.
        // Sharp/narrow bands entirely inside a glyph triangle interpolate between its vertices.
        private static bool PaintDetailedGlyphs(TMP_TextInfo info, FmGradientPaint paint, float opacity, TextGradientState snapshot)
        {
            float left = float.PositiveInfinity, bottom = float.PositiveInfinity;
            float right = float.NegativeInfinity, top = float.NegativeInfinity;
            int count = 0;
            for (int i = 0; i < info.characterCount; i++)
            {
                if (!GlyphMesh(info, i, out var vertices, out _, out int start)) continue;
                for (int j = start; j < start + 4; j++)
                {
                    var p = vertices[j];
                    left = Mathf.Min(left, p.x); right = Mathf.Max(right, p.x);
                    bottom = Mathf.Min(bottom, p.y); top = Mathf.Max(top, p.y);
                }
                count += 4;
            }
            snapshot.PaintedVertexCount = count;
            if (count == 0) return false;
            if (snapshot.PaintedColors == null || snapshot.PaintedColors.Length < count)
            {
                snapshot.PaintedColors = new Color32[count];
                snapshot.PaintedPositions = new Vector3[count];
            }
            float w = Mathf.Max(0.0001f, right - left), h = Mathf.Max(0.0001f, top - bottom);
            int at = 0;
            for (int i = 0; i < info.characterCount; i++)
            {
                if (!GlyphMesh(info, i, out var vertices, out var colors, out int start)) continue;
                for (int j = start; j < start + 4; j++, at++)
                {
                    Vector3 p = vertices[j];
                    Color color = paint.Sample(paint.PositionAt((p.x - left) / w, (p.y - bottom) / h, w, h));
                    color.a *= opacity;
                    colors[j] = snapshot.PaintedColors[at] = color;
                    snapshot.PaintedPositions[at] = p;
                }
            }
            return true;
        }

        private static bool IsInvalidGradientColor(Color c) =>
            float.IsNaN(c.r) || float.IsNaN(c.g) || float.IsNaN(c.b) || float.IsNaN(c.a)
            || float.IsInfinity(c.r) || float.IsInfinity(c.g) || float.IsInfinity(c.b) || float.IsInfinity(c.a);

        private void ResolveTextGradient(Key key, bool count, bool pressed, out bool enabled, out Color left, out Color right,
            out bool corner, out Color topLeft, out Color topRight, out Color bottomLeft, out Color bottomRight)
        {
            ProfileData d = Settings.Data;
            FmNode node = key?.CustomNode;
            if (IsCustomLayout && node != null)
            {
                bool usePressed = pressed && (count ? node.UsePressedCountTextGradient : node.UsePressedTextGradient);
                enabled = count ? node.UseCountTextGradient : node.UseTextGradient;
                float[] leftArray = count
                    ? (usePressed ? node.CountTextGradientLeftPressed : node.CountTextGradientLeft)
                    : (usePressed ? node.TextGradientLeftPressed : node.TextGradientLeft);
                float[] rightArray = count
                    ? (usePressed ? node.CountTextGradientRightPressed : node.CountTextGradientRight)
                    : (usePressed ? node.TextGradientRightPressed : node.TextGradientRight);
                Color fallback = ResolveSolidTextColor(key, count);
                float opacity = global::JipperKeyViewer.KeyViewer.KeyViewer.EffectiveTextOpacity(node, count);
                left = NodeColor(leftArray, fallback);
                right = NodeColor(rightArray, fallback);
                corner = count ? node.UseCountTextCornerGradient : node.UseTextCornerGradient;
                topLeft = NodeColor(count ? node.CountTextGradientTopLeft : node.TextGradientTopLeft, left);
                topRight = NodeColor(count ? node.CountTextGradientTopRight : node.TextGradientTopRight, right);
                bottomLeft = NodeColor(count ? node.CountTextGradientBottomLeft : node.TextGradientBottomLeft, left);
                bottomRight = NodeColor(count ? node.CountTextGradientBottomRight : node.TextGradientBottomRight, right);
                topLeft.a *= opacity; topRight.a *= opacity; bottomLeft.a *= opacity; bottomRight.a *= opacity;
                left.a *= opacity;
                right.a *= opacity;
                return;
            }
            bool globalPressed = pressed && (count ? d.CountTextGradientPressedOverride : d.KeyTextGradientPressedOverride);
            enabled = count ? d.EnableCountTextGradient : d.EnableKeyTextGradient;
            left = globalPressed
                ? (count ? d.CountTextGradientLeftPressed : d.KeyTextGradientLeftPressed)
                : (count ? d.CountTextGradientLeft : d.KeyTextGradientLeft);
            right = globalPressed
                ? (count ? d.CountTextGradientRightPressed : d.KeyTextGradientRightPressed)
                : (count ? d.CountTextGradientRight : d.KeyTextGradientRight);
            corner = false;
            topLeft = left; topRight = right; bottomLeft = left; bottomRight = right;
        }

        private Color ResolveSolidTextColor(Key key, bool count)
        {
            if (key == null) return Color.white;
            ProfileData d = Settings.Data;
            FmNode node = key.CustomNode;
            if (IsCustomLayout && node != null)
            {
                if (node.NodeType == 1 || node.NodeType == 2)
                    return ResolveCustomStatColor(node, count, key.isPressed);
                Color fallback = d.Text;
                if (count && node.UseCustomCountTextColor)
                {
                    if (node.CountTextColor != null) fallback = NodeColor(node.CountTextColor, fallback);
                    if (key.isPressed && node.CountTextColorPressed != null)
                        fallback = NodeColor(node.CountTextColorPressed, fallback);
                }
                else
                {
                    if (node.UseCustomColor && node.TextColor != null)
                        fallback = NodeColor(node.TextColor, fallback);
                    // The pressed colour must sit INSIDE the UseCustomColor gate, exactly like the idle
                    // one above it and like both count-colour reads in the branch above. It did not:
                    // unticking "custom colours" hides the whole panel but never clears the stored
                    // arrays, so a node still holding a stale TextColorPressed painted its held state
                    // in that stale node colour instead of the global TextClicked — a control taking
                    // effect precisely when the user turned it off. Undo back to a snapshot taken
                    // before the tick reaches the same state.
                    // 按下色必须放在 UseCustomColor 门**内**，与上面的常态色、以及上面那个分支里的两处
                    // 计数色读取完全一致。此前不在：取消勾选「自定义颜色」会隐藏整块面板，却**不会**
                    // 清掉已存的数组，故仍持有旧 TextColorPressed 的节点在按住时会用那个旧节点色而
                    // 非全局 TextClicked 上色——恰好在用户把它关掉的时候生效。撤销回到勾选前的快照
                    // 也会落到同一状态。
                    if (node.UseCustomColor && key.isPressed && node.TextColorPressed != null)
                        fallback = NodeColor(node.TextColorPressed, fallback);
                }
                return fallback;
            }

            int index = key.shapeSlot;
            if (d.EnablePerKeyColors && d.PerKeyText != null && d.PerKeyTextClicked != null
                && index >= 0 && index < d.PerKeyText.Length && index < d.PerKeyTextClicked.Length)
                return key.isPressed ? d.PerKeyTextClicked[index] : d.PerKeyText[index];
            if (IsFullKeyboard)
            {
                bool unified = d.EnableFullKeyboardUnifiedColor;
                if (key == Kps) return d.KpsText;
                if (key == Total) return d.TotalText;
                return key.isPressed
                    ? (unified ? d.FullKeyboardTextClicked : d.TextClicked)
                    : (unified ? d.FullKeyboardText : d.Text);
            }
            if (key == Kps) return d.KpsText;
            if (key == Total) return d.TotalText;
            return key.isPressed ? d.TextClicked : d.Text;
        }

        private void ClearTextGradientStates()
        {
            textGradientStates.Clear();
            // Every caller is an overlay rebuild / font change, which is exactly when the cached
            // "does this document use text gradients at all" scan must be redone. / 每个调用方都是
            // 覆盖层重建/字体变更，正是必须重算"本文档是否用到文字渐变"缓存的时刻。
            InvalidateGradientScanCache();
        }
    }
}
