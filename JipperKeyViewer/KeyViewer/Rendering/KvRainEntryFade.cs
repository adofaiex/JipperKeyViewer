using System.Collections.Generic;
using JipperKeyViewer.KeyViewer.Rain;
using UnityEngine;
using UnityEngine.UI;

namespace JipperKeyViewer.KeyViewer.Rendering
{
    /// <summary>Clip and shade rain vertices in track space, preserving interpolated texture
    /// coordinates. Solid, image and ghost passes share the entrance mask; overlapping ramps
    /// are sampled together. Disabled masks do not construct the scratch buffers.</summary>
    internal sealed class KvRainEntryFade
    {
        // A source quad has two triangles. Each can yield up to five band vertices and
        // four opaque vertices: 18 / 4 source vertices, rounded up for the live budget.
        internal const int VertexBudgetMultiplier = 5;
        // A triangle clipped at both ends has at most five vertices. Three interior
        // boundaries (exit start, overlap sample, entry end) add at most four each.
        // Two such triangles per source quad need <= 34 vertices.
        internal const int BothFadesBudgetMultiplier = 9;
        internal readonly VertexHelper Scratch = new VertexHelper();
        private readonly List<UIVertex> triangles = new List<UIVertex>();
        private readonly UIVertex[] triangle = new UIVertex[3];
        private readonly UIVertex[] polygonA = new UIVertex[8];
        private readonly UIVertex[] polygonB = new UIVertex[8];
        private readonly float[] boundaries = new float[5];
        private int boundaryCount;
        private float entry, exit;
        private RawRain drop;

        internal void Dispose() { Scratch.Dispose(); }

        internal bool Append(VertexHelper target, RawRain rain)
        {
            triangles.Clear();
            Scratch.GetUIVertexStream(triangles);
            return AppendTriangles(target, triangles, rain);
        }

        // Managed clipping entry point, also usable by offline checks without CanvasRenderer ECalls.
        internal bool AppendTriangles(VertexHelper target, List<UIVertex> source, RawRain rain)
        {
            SetBands(rain, HasEntry(rain), HasExit(rain));
            for (int i = 0; i + 2 < source.Count; i += 3)
            {
                triangle[0] = source[i];
                triangle[1] = source[i + 1];
                triangle[2] = source[i + 2];
                if (!EmitBands(target, triangle, 3)) return false;
            }
            return true;
        }

        internal static bool HasEntry(RawRain rain)
            => rain.entryFadePx > 0f && RainLayer.IsFinite(rain.entryFadePx)
                && rain.dFar - rain.dNear > 0.0001f && RainLayer.IsFinite(rain.dNear) && RainLayer.IsFinite(rain.dFar);

        internal static bool HasExit(RawRain rain)
            => rain.fadePx > 0.5f && RainLayer.IsFinite(rain.fadePx) && rain.trackHeight > 0.5f
                && RainLayer.IsFinite(rain.trackHeight) && rain.dFar - rain.dNear > 0.0001f
                && RainLayer.IsFinite(rain.dNear) && RainLayer.IsFinite(rain.dFar);

        // The sprite quad is already in layer space (including rotation/offset). Splitting
        // there keeps the fade on the track while the texture moves underneath it.
        internal bool AppendSpriteExit(VertexHelper target, UIVertex[] quad, RawRain rain)
        {
            SetBands(rain, false, true);
            return EmitBands(target, quad, 4);
        }

        private void SetBands(RawRain rain, bool fadeEntry, bool fadeExit)
        {
            drop = rain;
            entry = fadeEntry ? rain.entryFadePx : 0f;
            exit = fadeExit ? rain.fadePx : 0f;
            boundaries[0] = fadeEntry ? 0f : float.NegativeInfinity;
            boundaryCount = 1;
            float end = fadeExit ? rain.trackHeight : float.PositiveInfinity;
            float exitStart = end - exit;
            if (fadeEntry && entry < exitStart) AddBoundary(entry, end);
            if (fadeExit) AddBoundary(exitStart, end);
            if (fadeEntry && entry >= exitStart)
            {
                // In the overlap, alpha is the PRODUCT of two linear ramps. Sampling just
                // their endpoints can make the whole band transparent on a full-length drop.
                AddBoundary((Mathf.Max(0f, exitStart) + Mathf.Min(entry, end)) * 0.5f, end);
                AddBoundary(entry, end);
            }
            boundaries[boundaryCount++] = end;
        }

        private void AddBoundary(float value, float end)
        {
            if (value > boundaries[boundaryCount - 1] && value < end)
                boundaries[boundaryCount++] = value;
        }

        private bool EmitBands(VertexHelper target, UIVertex[] source, int sourceCount)
        {
            float min = Distance(source[0]), max = min;
            bool varyingAlpha = false;
            for (int i = 1; i < sourceCount; i++)
            {
                float d = Distance(source[i]);
                min = Mathf.Min(min, d);
                max = Mathf.Max(max, d);
                varyingAlpha |= source[i].color.a != source[0].color.a;
            }
            for (int i = 1; i < boundaryCount; i++)
            {
                float lo = boundaries[i - 1], hi = boundaries[i];
                if (max < lo || min > hi) continue;
                if (varyingAlpha && min >= lo && max <= hi && max > min
                    && ((entry > 0f && min < entry) || (exit > 0f && max > drop.trackHeight - exit)))
                {
                    // Opposing tint and mask gradients can also vanish at BOTH ends of a
                    // single ramp. An otherwise unsplit polygon needs one interior sample.
                    float middle = min + (max - min) * 0.5f;
                    int low = Clip(source, sourceCount, polygonA, middle, false);
                    int high = Clip(source, sourceCount, polygonB, middle, true);
                    if (!Emit(target, polygonA, low) || !Emit(target, polygonB, high)) return false;
                    continue;
                }
                UIVertex[] vertices = source;
                int count = sourceCount;
                if (min < lo)
                {
                    count = Clip(vertices, count, polygonA, lo, true);
                    vertices = polygonA;
                }
                if (max > hi)
                {
                    count = Clip(vertices, count, polygonB, hi, false);
                    vertices = polygonB;
                }
                if (!Emit(target, vertices, count)) return false;
            }
            return true;
        }

        internal static float EntryAlpha(float distance, float length)
        {
            if (float.IsNaN(length) || float.IsInfinity(length) || length <= 0f) return 1f;
            if (float.IsNaN(distance) || float.IsInfinity(distance)) return 0f;
            return Mathf.Clamp01(distance / length);
        }

        private float Distance(UIVertex vertex)
        {
            bool horizontal = drop.direction == 2 || drop.direction == 3;
            bool reversed = drop.direction == 1 || drop.direction == 2;
            float size = horizontal ? drop.rect.width : drop.rect.height;
            float coordinate = horizontal ? vertex.position.x - drop.rect.xMin : vertex.position.y - drop.rect.yMin;
            float t = coordinate / size;
            if (reversed) t = 1f - t;
            return drop.dNear + (drop.dFar - drop.dNear) * t;
        }

        private int Clip(UIVertex[] input, int count, UIVertex[] output, float boundary, bool above)
        {
            if (count == 0) return 0;
            int written = 0;
            UIVertex previous = input[count - 1];
            float previousD = Distance(previous);
            bool previousInside = above ? previousD >= boundary : previousD <= boundary;
            for (int i = 0; i < count; i++)
            {
                UIVertex current = input[i];
                float currentD = Distance(current);
                bool inside = above ? currentD >= boundary : currentD <= boundary;
                // A vertex already on the cut is included by the next line. Do not duplicate
                // it as an intersection (or emit spurious degenerate polygons on a band edge).
                if (inside != previousInside && previousD != boundary && currentD != boundary)
                    output[written++] = Interpolate(previous, current, (boundary - previousD) / (currentD - previousD));
                if (inside) output[written++] = current;
                previous = current;
                previousD = currentD;
                previousInside = inside;
            }
            return written;
        }

        private bool Emit(VertexHelper target, UIVertex[] polygon, int count)
        {
            if (count < 3) return true;
            // Publish one indexed polygon, not three new vertices per triangle.
            if (target.currentVertCount + count > RainSystem.RainMeshVertBudget) return false;
            int start = target.currentVertCount;
            for (int i = 0; i < count; i++) Add(target, polygon[i]);
            for (int i = 1; i + 1 < count; i++)
            {
                Vector3 a = polygon[i].position - polygon[0].position;
                Vector3 b = polygon[i + 1].position - polygon[0].position;
                if (Mathf.Abs(a.x * b.y - a.y * b.x) <= 0.000001f) continue;
                target.AddTriangle(start, start + i, start + i + 1);
            }
            return true;
        }

        private void Add(VertexHelper target, UIVertex vertex)
        {
            float d = Distance(vertex);
            float alpha = EntryAlpha(d, entry);
            if (exit > 0f) alpha *= Mathf.Clamp01((drop.trackHeight - d) / exit);
            if (alpha < 1f)
            {
                Color color = vertex.color;
                color.a *= alpha;
                vertex.color = color;
            }
            target.AddVert(vertex);
        }

        internal static UIVertex Interpolate(UIVertex a, UIVertex b, float t)
        {
            UIVertex result = a;
            result.position = Vector3.LerpUnclamped(a.position, b.position, t);
            result.color = Color.LerpUnclamped(a.color, b.color, t);
            result.uv0 = Vector4.LerpUnclamped(a.uv0, b.uv0, t);
            result.uv1 = Vector4.LerpUnclamped(a.uv1, b.uv1, t);
            result.uv2 = Vector4.LerpUnclamped(a.uv2, b.uv2, t);
            result.uv3 = Vector4.LerpUnclamped(a.uv3, b.uv3, t);
            result.normal = Vector3.LerpUnclamped(a.normal, b.normal, t);
            result.tangent = Vector4.LerpUnclamped(a.tangent, b.tangent, t);
            return result;
        }
    }
}
