using System.Collections.Generic;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Rendering
{
    // Geometry is supplied by the normal key fill/ring/9-slice emitter in its unrotated
    // coordinates. Rich paint changes neither its silhouette nor its texture mapping.
    internal sealed class KvGradientShapeSink : IKvMeshSink
    {
        private readonly KvGradientBands bands = new KvGradientBands();
        private readonly List<UIVertex> source = new List<UIVertex>();
        private readonly List<float> positions = new List<float>();
        private readonly List<int> indices = new List<int>();
        private readonly List<UIVertex> triangles = new List<UIVertex>();
        private IKvMeshSink target;
        private FmGradientPaint paint;
        private Rect rect;
        private Quaternion rotation;
        private bool rotated, affine, overflow;
        private int limit, baseVertex;

        public int VertexCount => affine ? target.VertexCount - baseVertex : source.Count;

        internal void Begin(IKvMeshSink target, Rect rect, Vector3 angles, FmGradientPaint paint, int budget)
        {
            Clear();
            this.target = target;
            this.rect = rect;
            this.paint = paint;
            limit = budget - target.VertexCount;
            baseVertex = target.VertexCount;
            rotated = angles != Vector3.zero;
            if (rotated) rotation = Quaternion.Euler(angles);
            // The four projected box corners lie in [0,1]. A single full-span interval is
            // affine on every source triangle; preserve its original indices and vertex count.
            affine = paint.BandCuts.Length == 2 && paint.Positions[0] <= 0f && paint.Positions[1] >= 1f;
        }

        public void Clear()
        {
            source.Clear();
            positions.Clear();
            indices.Clear();
            triangles.Clear();
            overflow = false;
        }

        public void AddVert(Vector3 position, Color color, Vector4 uv0)
        {
            float t = paint.PositionAt((position.x - rect.xMin) / rect.width,
                (position.y - rect.yMin) / rect.height, rect.width, rect.height);
            if (affine)
            {
                target.AddVert(Rotate(position), paint.Sample(t, before: t >= 1f) * color, uv0);
                return;
            }
            UIVertex v = UIVertex.simpleVert;
            v.position = position;
            v.color = color;
            v.uv0 = uv0;
            source.Add(v);
            positions.Add(t);
        }

        private Vector3 Rotate(Vector3 p)
        {
            if (!rotated) return p;
            Vector3 center = rect.center;
            return center + rotation * (p - center);
        }

        public void AddTriangle(int a, int b, int c)
        {
            if (affine)
                target.AddTriangle(baseVertex + a, baseVertex + b, baseVertex + c);
            else
            {
                indices.Add(a);
                indices.Add(b);
                indices.Add(c);
                if (!overflow) overflow = !AppendBands(a, b, c, paint.BandCuts);
            }
        }

        private bool AppendBands(int a, int b, int c, float[] cuts)
            => bands.TryAppendTriangle(triangles, paint, source[a], positions[a],
                source[b], positions[b], source[c], positions[c], limit, cuts);

        private Color SampleBaseVertex(int i)
        {
            float t = positions[i];
            return paint.Sample(t, before: t >= 1f) * (Color)source[i].color;
        }

        // A narrow band may fall between every vertex of the unsubdivided face or ring.
        // Keep ordinary samples if any survive Color32 quantization. Otherwise use a
        // visible authored color, with the same paint opacity and original vertex tint.
        private Color? MissedBandColor()
        {
            float min = float.PositiveInfinity, max = float.NegativeInfinity;
            for (int i = 0; i < positions.Count; i++)
            {
                if (((Color32)SampleBaseVertex(i)).a != 0) return null;
                min = Mathf.Min(min, positions[i]);
                max = Mathf.Max(max, positions[i]);
            }
            return paint.MostVisibleColor(min, max);
        }

        internal bool Finish()
        {
            bool fullDetail = !overflow;
            if (overflow && !ReferenceEquals(paint.BandCuts, paint.Positions))
            {
                // Keep authored stops before spending vertices on intermediate alpha correction.
                triangles.Clear();
                overflow = false;
                for (int i = 0; i < indices.Count && !overflow; i += 3)
                    overflow = !AppendBands(indices[i], indices[i + 1], indices[i + 2], paint.Positions);
            }
            if (overflow)
            {
                // Space for the original topology was reserved before any paint was tessellated.
                Color? band = MissedBandColor();
                for (int i = 0; i < source.Count; i++)
                {
                    UIVertex v = source[i];
                    Color color = band.HasValue ? band.Value * (Color)v.color : SampleBaseVertex(i);
                    target.AddVert(Rotate(v.position), color, v.uv0);
                }
                for (int i = 0; i < indices.Count; i += 3)
                    target.AddTriangle(baseVertex + indices[i], baseVertex + indices[i + 1], baseVertex + indices[i + 2]);
                return false;
            }
            if (!affine)
            {
                int start = target.VertexCount;
                foreach (UIVertex v in triangles) target.AddVert(Rotate(v.position), v.color, v.uv0);
                for (int i = 0; i < triangles.Count; i += 3) target.AddTriangle(start + i, start + i + 1, start + i + 2);
            }
            return fullDetail;
        }
    }
}
