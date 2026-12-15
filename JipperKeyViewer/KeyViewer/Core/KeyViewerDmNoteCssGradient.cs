using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using JipperKeyViewer.KeyViewer.Settings;

namespace JipperKeyViewer.KeyViewer
{
    // Keep the editable two-stop representation for old profiles. Modern paint additionally
    // carries the actual projection and stops whenever those two colours are insufficient.
    internal sealed class DmNoteGradient
    {
        internal readonly string Field;
        internal readonly FmGradientPaint Paint;
        internal readonly Color First, Last;
        internal readonly float Angle;
        private bool constant;

        internal DmNoteGradient(string field, float angle, Color first, Color last, FmGradientPaint paint = null)
        {
            Field = field;
            Angle = angle % 360f;
            if (Angle < 0f) Angle += 360f;
            First = first;
            Last = last;
            Paint = paint;
            constant = first.Equals(last);
        }

        internal static DmNoteGradient FromStops(string field, float angle, List<(float Position, Color Color)> stops)
        {
            var paint = new FmGradientPaint { Angle = angle % 360f, Positions = new float[stops.Count], Rgba = new float[4 * stops.Count] };
            if (paint.Angle < 0f) paint.Angle += 360f;
            for (int i = 0; i < stops.Count; i++)
            {
                paint.Positions[i] = stops[i].Position;
                Color c = stops[i].Color;
                int j = i * 4;
                paint.Rgba[j] = c.r; paint.Rgba[j + 1] = c.g; paint.Rgba[j + 2] = c.b; paint.Rgba[j + 3] = c.a;
            }
            var result = new DmNoteGradient(field, angle, stops[0].Color, stops[stops.Count - 1].Color, paint);
            for (int i = 1; result.constant && i < stops.Count - 1; i++)
                result.constant = stops[i].Color.Equals(result.First);
            return result;
        }

        internal DmNoteGradient ColorOnly(string field)
        {
            if (Paint == null)
            {
                Color first = First;
                Color last = Last;
                first.a = 1f;
                last.a = 1f;
                return new DmNoteGradient(field, Angle, first, last);
            }

            var stops = new List<(float Position, Color Color)>(Paint.Positions.Length);
            for (int i = 0; i < Paint.Positions.Length; i++)
            {
                int offset = i * 4;
                Color color = new Color(Paint.Rgba[offset], Paint.Rgba[offset + 1], Paint.Rgba[offset + 2], 1f);
                stops.Add((Paint.Positions[i], color));
            }
            return FromStops(field, Angle, stops);
        }

        internal FmGradientPaint TextPaint => constant ? null : Paint;

        internal FmGradientPaint RainPaint => !constant && Paint != null && ((Angle != 0f && Angle != 180f)
            || Paint.Positions.Length != 2 || Paint.Positions[0] != 0f || Paint.Positions[1] != 1f
            || First.a != Last.a && (First.r != Last.r || First.g != Last.g || First.b != Last.b)) ? Paint : null;

        // The legacy key shape renderer treats an almost transparent endpoint as "unset".
        // Use the full paint in that case, even for an otherwise simple vertical interval.
        internal FmGradientPaint ShapePaint => First.a <= 0.001f || Last.a <= 0.001f ? Paint : RainPaint;

        internal bool SamePaint(DmNoteGradient other)
        {
            if (ReferenceEquals(this, other)) return true;
            if (constant && other != null && other.constant && First.Equals(other.First)) return true;
            if (other == null || Angle != other.Angle || !First.Equals(other.First) || !Last.Equals(other.Last)) return false;
            if (Paint == null || other.Paint == null) return Paint == other.Paint;
            if (Paint.CssCornerDirection != other.Paint.CssCornerDirection || Paint.Positions.Length != other.Paint.Positions.Length) return false;
            for (int i = 0; i < Paint.Positions.Length; i++)
                if (Paint.Positions[i] != other.Paint.Positions[i]) return false;
            for (int i = 0; i < Paint.Rgba.Length; i++)
                if (Paint.Rgba[i] != other.Paint.Rgba[i]) return false;
            return true;
        }

        internal void Vertical(out Color top, out Color bottom)
        {
            bool startsAtTop = Angle >= 90f && Angle < 270f;
            top = startsAtTop ? First : Last;
            bottom = startsAtTop ? Last : First;
        }

        internal void Horizontal(out Color left, out Color right)
        {
            bool startsAtLeft = Angle > 0f && Angle <= 180f;
            left = startsAtLeft ? First : Last;
            right = startsAtLeft ? Last : First;
        }

        // Same endpoint mapping for CSS replacement images and the JSON angle/stops siblings.
        internal static DmNoteGradient FromCss(string field, string value)
        {
            const string prefix = "linear-gradient(";
            if (string.IsNullOrEmpty(value) || !value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                || !value.EndsWith(")", StringComparison.Ordinal)) return null;
            var parts = new List<string>(DmNoteCss.SplitTopLevel(value.Substring(prefix.Length,
                value.Length - prefix.Length - 1), ','));
            if (parts.Count < 2) return null;
            int firstStop = 0;
            float angle = 180f;
            bool corner = false;
            string direction = parts[0].Trim().ToLowerInvariant();
            if (AngleUnit(direction, out int suffix, out float factor))
            {
                if (!float.TryParse(direction.Substring(0, direction.Length - suffix), NumberStyles.Float,
                    CultureInfo.InvariantCulture, out angle)) return null;
                angle *= factor;
                if (float.IsNaN(angle) || float.IsInfinity(angle)) return null;
                firstStop = 1;
            }
            else if (direction.StartsWith("to ", StringComparison.Ordinal))
            {
                switch (direction)
                {
                    case "to top": angle = 0f; break;
                    case "to right": angle = 90f; break;
                    case "to bottom": angle = 180f; break;
                    case "to left": angle = 270f; break;
                    case "to top right": case "to right top": angle = 45f; corner = true; break;
                    case "to bottom right": case "to right bottom": angle = 135f; corner = true; break;
                    case "to bottom left": case "to left bottom": angle = 225f; corner = true; break;
                    case "to top left": case "to left top": angle = 315f; corner = true; break;
                    default: return null;
                }
                firstStop = 1;
            }
            int count = parts.Count - firstStop;
            if (count < 2) return null;
            var stops = new List<(float Position, Color Color)>(count);
            for (int i = firstStop; i < parts.Count; i++)
            {
                var tokens = new List<string>(DmNoteCss.SplitTopLevel(parts[i].Trim(), ' '));
                if (tokens.Count == 0 || tokens.Count > 3) return null;
                float[] rgba = DmNoteCss.ParseColor(tokens[0]);
                if (rgba == null) return null;
                Color color = new Color(rgba[0], rgba[1], rgba[2], rgba[3]);
                if (tokens.Count == 1)
                    stops.Add((i == firstStop ? 0f : i == parts.Count - 1 ? 1f : float.NaN, color));
                for (int j = 1; j < tokens.Count; j++)
                {
                    string position = tokens[j];
                    if (!position.EndsWith("%", StringComparison.Ordinal)
                        || !float.TryParse(position.Substring(0, position.Length - 1), NumberStyles.Float,
                            CultureInfo.InvariantCulture, out float percent)
                        || float.IsInfinity(percent) || float.IsNaN(percent)) return null;
                    stops.Add((percent / 100f, color));
                }
            }
            // CSS does not sort explicit stops. A backward mark is pinned to the preceding
            // one; unspecified marks are distributed between their nearest explicit neighbours.
            int previous = 0;
            for (int i = 1; i < stops.Count; i++)
            {
                if (float.IsNaN(stops[i].Position)) continue;
                float left = stops[previous].Position, right = Math.Max(left, stops[i].Position);
                for (int j = previous + 1; j < i; j++)
                    stops[j] = (left + (right - left) * ((float)(j - previous) / (i - previous)), stops[j].Color);
                stops[i] = (right, stops[i].Color);
                previous = i;
            }
            var result = FromStops(field, angle, stops);
            result.Paint.CssCornerDirection = corner;
            return result;
        }

        private static bool AngleUnit(string v, out int suffix, out float factor)
        {
            if (v.EndsWith("deg", StringComparison.Ordinal)) { suffix = 3; factor = 1f; }
            else if (v.EndsWith("turn", StringComparison.Ordinal)) { suffix = 4; factor = 360f; }
            else if (v.EndsWith("grad", StringComparison.Ordinal)) { suffix = 4; factor = .9f; }
            else if (v.EndsWith("rad", StringComparison.Ordinal)) { suffix = 3; factor = 180f / (float)Math.PI; }
            else { suffix = 0; factor = 0; return false; }
            return true;
        }
    }
}
