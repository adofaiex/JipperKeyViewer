using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Settings
{
    [Serializable, JsonObject(MemberSerialization.Fields)]
    public sealed class FmGradientPaint
    {
        public float Angle;
        // CSS "to top right" joins opposite rectangle corners in normalised coordinates,
        // unlike a fixed 45-degree line when the box is not square.
        [JsonProperty(DefaultValueHandling = DefaultValueHandling.Ignore)] public bool CssCornerDirection;
        public float[] Positions;
        // Straight RGBA, four floats per stop. Equal positions deliberately represent a hard edge.
        public float[] Rgba;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] public float? Opacity;
        [JsonProperty(NullValueHandling = NullValueHandling.Ignore)] private float[] editableEndpoints;
        [NonSerialized] private bool directionReady;
        [NonSerialized] private float cachedAngle, dirX, dirY;
        [NonSerialized] private float[] bandCuts;

        // Positions is the immutable authoring data. The renderer additionally needs a few
        // linear pieces when straight-alpha vertex interpolation differs from DM Note's
        // premultiplied sRGB interpolation. Opaque paints reuse Positions without allocating.
        public float[] BandCuts
        {
            get
            {
                if (!HasStops) return Array.Empty<float>();
                if (bandCuts != null) return bandCuts;
                List<float> cuts = null;
                for (int i = 1; i < Positions.Length; i++)
                {
                    if (Positions[i] > Positions[i - 1])
                    {
                        Color a = Interpolate(i - 1, i, 0), b = Interpolate(i - 1, i, 1);
                        if (RequiresSubdivision(a, b))
                        {
                            if (cuts == null)
                            {
                                cuts = new List<float>(Positions.Length);
                                for (int k = 0; k < i; k++) cuts.Add(Positions[k]);
                            }
                            Subdivide(cuts, i, 0f, 1f, a, b, 0);
                        }
                    }
                    cuts?.Add(Positions[i]);
                }
                return bandCuts = cuts?.ToArray() ?? Positions;
            }
        }

        private static bool RequiresSubdivision(Color a, Color b)
        {
            // After compositing, a straight-linear segment departs from its premultiplied
            // reference by (change in alpha)*(change in RGB)*t*(1-t), peaking at t=1/2.
            float delta = Math.Max(Math.Abs(a.r - b.r), Math.Max(Math.Abs(a.g - b.g), Math.Abs(a.b - b.b)));
            return Math.Abs(a.a - b.a) * delta > 4f / 255f;
        }

        private void Subdivide(List<float> cuts, int end, float lo, float hi, Color a, Color b, int depth)
        {
            float mid = (lo + hi) * .5f;
            Color c = Interpolate(end - 1, end, mid);
            if (depth < 8 && RequiresSubdivision(a, c)) Subdivide(cuts, end, lo, mid, a, c, depth + 1);
            cuts.Add(Positions[end - 1] + (Positions[end] - Positions[end - 1]) * mid);
            if (depth < 8 && RequiresSubdivision(c, b)) Subdivide(cuts, end, mid, hi, c, b, depth + 1);
        }

        internal bool IsWellFormed()
        {
            if (!Finite(Angle) || !HasStops || Opacity.HasValue && !Unit(Opacity.Value)) return false;
            for (int i = 0; i < Positions.Length; i++)
                if (!Finite(Positions[i]) || i != 0 && Positions[i] < Positions[i - 1]) return false;
            for (int i = 0; i < Rgba.Length; i++) if (!Unit(Rgba[i])) return false;
            return true;
        }

        private static bool Finite(float v) => !float.IsNaN(v) && !float.IsInfinity(v);
        private static bool Unit(float v) => Finite(v) && v >= 0f && v <= 1f;
        private bool HasStops => Positions != null && Positions.Length >= 2 && Rgba != null && Rgba.LongLength == 4L * Positions.Length;

        public float PositionAt(float x01, float y01, float width, float height)
        {
            if (!directionReady || cachedAngle != Angle)
            {
                if (!Finite(Angle)) return 0.5f;
                double radians = Angle * Math.PI / 180d;
                dirX = (float)Math.Sin(radians);
                dirY = (float)Math.Cos(radians);
                // Keep cardinal hard edges exactly on grid-aligned vertices.
                if (Math.Abs(dirX) < 1e-7f) dirX = 0f;
                if (Math.Abs(dirY) < 1e-7f) dirY = 0f;
                cachedAngle = Angle;
                directionReady = true;
            }
            float x = CssCornerDirection ? Math.Sign(dirX) : dirX * width;
            float y = CssCornerDirection ? Math.Sign(dirY) : dirY * height;
            float length = Math.Abs(x) + Math.Abs(y);
            return length > 0f ? 0.5f + ((x01 - 0.5f) * x + (y01 - 0.5f) * y) / length : 0.5f;
        }

        public Color Sample(float t) => Sample(t, before: false);

        // Alpha is linear between stops, so its maximum is at an endpoint or a stop.
        // Only consider the span actually covered by the shape, with the inward-facing
        // colors at its boundaries. A middle stop in a run of coincident stops has no area.
        internal Color MostVisibleColor(float from, float to)
        {
            if (!HasStops || !Finite(from) || !Finite(to) || from >= to) return Color.clear;
            Color best = Sample(from);
            Color end = Sample(to, before: true);
            if (end.a > best.a) best = end;
            for (int i = 0; i < Positions.Length; i++)
            {
                float t = Positions[i];
                if (t <= from) continue;
                if (t >= to) break;
                if (i > 0 && i + 1 < Positions.Length && Positions[i - 1] == t && Positions[i + 1] == t) continue;
                Color stop = Stop(i);
                if (stop.a > best.a) best = stop;
            }
            return best;
        }

        internal Color Sample(float t, bool before)
        {
            if (!HasStops || float.IsNaN(t)) return Color.clear;
            // Lower/upper bound gives each side of a repeated stop its own colour.
            int low = 0, high = Positions.Length;
            while (low < high)
            {
                int mid = low + (high - low) / 2;
                if (Positions[mid] < t || (!before && Positions[mid] == t)) low = mid + 1;
                else high = mid;
            }
            if (low == 0) return Stop(0);
            if (low == Positions.Length) return Stop(low - 1);
            float a = Positions[low - 1], b = Positions[low];
            return Interpolate(low - 1, low, (t - a) / (b - a));
        }

        private Color Interpolate(int from, int to, float t)
        {
            Color a = Stop(from), b = Stop(to);
            float alpha = a.a * (1f - t) + b.a * t;
            // The RGB of a transparent boundary is invisible there, but not after the GPU
            // interpolates it to its neighbour. Choose the visible side's limiting RGB.
            if (a.a == 0f) return new Color(b.r, b.g, b.b, alpha);
            if (b.a == 0f) return new Color(a.r, a.g, a.b, alpha);
            float w = b.a * t / alpha;
            return new Color(a.r + (b.r - a.r) * w, a.g + (b.g - a.g) * w, a.b + (b.b - a.b) * w, alpha);
        }

        private Color Stop(int i)
        {
            int n = i * 4;
            return new Color(Rgba[n], Rgba[n + 1], Rgba[n + 2], Rgba[n + 3] * (Opacity ?? 1f));
        }

        // The existing colour editor still owns its two stops. If the user changes either
        // swatch, render their edited pair instead of silently drawing stale imported colours.
        internal void BindEditableEndpoints(float[] first, float[] last)
        {
            if (first?.Length != 4 || last?.Length != 4) return;
            editableEndpoints = new float[8];
            Array.Copy(first, 0, editableEndpoints, 0, 4);
            Array.Copy(last, 0, editableEndpoints, 4, 4);
        }

        internal bool MatchesEndpoints(float[] first, float[] last)
        {
            if (!HasStops) return false;
            if (editableEndpoints == null) return true;
            if (editableEndpoints.Length != 8 || first?.Length != 4 || last?.Length != 4) return false;
            for (int i = 0; i < 4; i++)
                if (first[i] != editableEndpoints[i] || last[i] != editableEndpoints[i + 4]) return false;
            return true;
        }
    }
}
