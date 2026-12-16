using System;
using System.Collections.Generic;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Rendering
{
    // Split in an affine paint coordinate, before applying the gradient. Two copies of a
    // vertex on a hard stop can carry different colours; interpolating UVs keeps the sprite
    // and each effect mask continuous. Scratch is per emitter and reused on every triangle.
    internal sealed class KvGradientBands
    {
        private struct Point
        {
            public UIVertex Vertex;
            public float T;
            public Point(UIVertex vertex, float t) { Vertex = vertex; T = t; }
        }

        private readonly Point[] a = new Point[8], b = new Point[8], band = new Point[8];

        internal void AppendTriangle(List<UIVertex> output, FmGradientPaint paint,
            UIVertex va, float ta, UIVertex vb, float tb, UIVertex vc, float tc)
            => TryAppendTriangle(output, paint, va, ta, vb, tb, vc, tc, int.MaxValue);

        internal bool TryAppendTriangle(List<UIVertex> output, FmGradientPaint paint,
            UIVertex va, float ta, UIVertex vb, float tb, UIVertex vc, float tc, int limit, float[] cuts = null)
        {
            int start = output.Count;
            if (float.IsNaN(ta) || float.IsNaN(tb) || float.IsNaN(tc)
                || float.IsInfinity(ta) || float.IsInfinity(tb) || float.IsInfinity(tc)) return false;
            a[0] = new Point(va, ta);
            a[1] = new Point(vb, tb);
            a[2] = new Point(vc, tc);
            float min = Math.Min(ta, Math.Min(tb, tc)), max = Math.Max(ta, Math.Max(tb, tc));
            var current = a;
            var next = b;
            int count = 3;
            foreach (float cut in cuts ?? paint.BandCuts)
            {
                if (cut <= min) continue;
                if (cut >= max) break;
                int nLow = 0, nHigh = 0;
                Point previous = current[count - 1];
                for (int i = 0; i < count; i++)
                {
                    Point point = current[i];
                    if (previous.T < cut && point.T > cut || previous.T > cut && point.T < cut)
                    {
                        float f = (cut - previous.T) / (point.T - previous.T);
                        var edge = new Point(KvRainEntryFade.Interpolate(previous.Vertex, point.Vertex, f), cut);
                        band[nLow++] = edge;
                        next[nHigh++] = edge;
                    }
                    if (point.T <= cut) band[nLow++] = point;
                    if (point.T >= cut) next[nHigh++] = point;
                    previous = point;
                }
                if (!Emit(output, paint, band, nLow, cut, true, limit))
                {
                    output.RemoveRange(start, output.Count - start);
                    return false;
                }
                var swap = current;
                current = next;
                next = swap;
                count = nHigh;
                min = cut;
            }
            if (Emit(output, paint, current, count, max, max > min, limit)) return true;
            output.RemoveRange(start, output.Count - start);
            return false;
        }

        private static bool Emit(List<UIVertex> output, FmGradientPaint paint, Point[] polygon, int count,
            float end, bool beforeEnd, int limit)
        {
            if (count < 3) return true;
            if (output.Count > limit - 3 * (count - 2)) return false;
            UIVertex first = Shade(polygon[0], paint, end, beforeEnd);
            UIVertex previous = Shade(polygon[1], paint, end, beforeEnd);
            for (int i = 2; i < count; i++)
            {
                UIVertex vertex = Shade(polygon[i], paint, end, beforeEnd);
                output.Add(first);
                output.Add(previous);
                output.Add(vertex);
                previous = vertex;
            }
            return true;
        }

        private static UIVertex Shade(Point p, FmGradientPaint paint, float end, bool beforeEnd)
        {
            UIVertex v = p.Vertex;
            v.color = (Color)v.color * paint.Sample(p.T, beforeEnd && p.T == end);
            return v;
        }
    }
}
