using System.Collections.Generic;
using JipperKeyViewer.KeyViewer.Rain;
using UnityEngine;
using UnityEngine.UI;

namespace JipperKeyViewer.KeyViewer.Rendering
{
    /// <summary>Spatial soft edge at the track entrance, shared by solid, textured and ghost rain.
    /// Splits at the end of the ramp so a long trail does not fade across its entire length.
    /// Buffers are reused; the disabled path never constructs this helper.</summary>
    internal sealed class KvRainEntryFade
    {
        // A source quad has two triangles. Each can yield up to five band vertices and
        // four opaque vertices: 18 / 4 source vertices, rounded up for the live budget.
        internal const int VertexBudgetMultiplier = 5;
        internal readonly VertexHelper Scratch = new VertexHelper();
        private readonly List<UIVertex> triangles = new List<UIVertex>();
        private readonly UIVertex[] polygonA = new UIVertex[8];
        private readonly UIVertex[] polygonB = new UIVertex[8];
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
            drop = rain;
            for (int i = 0; i + 2 < source.Count; i += 3)
            {
                // Two non-overlapping polygons: the entrance band and the opaque remainder.
                polygonA[0] = source[i];
                polygonA[1] = source[i + 1];
                polygonA[2] = source[i + 2];
                int count = Clip(polygonA, 3, polygonB, 0f, true);
                count = Clip(polygonB, count, polygonA, rain.entryFadePx, false);
                if (!Emit(target, polygonA, count, true)) return false;
                polygonA[0] = source[i];
                polygonA[1] = source[i + 1];
                polygonA[2] = source[i + 2];
                count = Clip(polygonA, 3, polygonB, rain.entryFadePx, true);
                if (!Emit(target, polygonB, count, false)) return false;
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
                if (inside != previousInside)
                    output[written++] = Interpolate(previous, current, (boundary - previousD) / (currentD - previousD));
                if (inside) output[written++] = current;
                previous = current;
                previousD = currentD;
                previousInside = inside;
            }
            return written;
        }

        private bool Emit(VertexHelper target, UIVertex[] polygon, int count, bool ramp)
        {
            if (count < 3) return true;
            // Publish one indexed polygon, not three new vertices per triangle.
            if (target.currentVertCount + count > RainSystem.RainMeshVertBudget) return false;
            int start = target.currentVertCount;
            for (int i = 0; i < count; i++) Add(target, polygon[i], ramp);
            for (int i = 1; i + 1 < count; i++)
            {
                Vector3 a = polygon[i].position - polygon[0].position;
                Vector3 b = polygon[i + 1].position - polygon[0].position;
                if (Mathf.Abs(a.x * b.y - a.y * b.x) <= 0.000001f) continue;
                target.AddTriangle(start, start + i, start + i + 1);
            }
            return true;
        }

        private void Add(VertexHelper target, UIVertex vertex, bool ramp)
        {
            if (ramp)
            {
                Color color = vertex.color;
                color.a *= EntryAlpha(Distance(vertex), drop.entryFadePx);
                vertex.color = color;
            }
            target.AddVert(vertex);
        }

        private static UIVertex Interpolate(UIVertex a, UIVertex b, float t)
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
