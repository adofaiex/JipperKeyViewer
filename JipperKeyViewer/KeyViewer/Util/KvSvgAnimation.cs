using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Xml;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Util
{
    // A bounded SMIL timeline. Only numeric attributes, solid colours and transforms are sampled.
    internal sealed class KvSvgAnimation
    {
        private readonly XmlElement target;
        private readonly string attribute;
        private readonly string transform;
        private readonly string original;
        private readonly float[][] values;
        private readonly float[] times;
        private readonly int[] discreteSteps;
        private readonly bool indefinite, freeze, discrete;
        private readonly int start, duration;
        internal int Start => start;
        internal bool Indefinite => indefinite;
        internal int End { get; }
        internal int ActiveEnd => indefinite ? int.MaxValue : End;
        internal int Period => duration;
        internal int[] DiscretePhases { get; }
        internal bool DiscreteWrapChanges { get; }

        internal static float Number(string value)
        {
            if (!float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float n) ||
                float.IsNaN(n) || Math.Abs(n) > 1000000f)
                throw new InvalidDataException("Invalid SVG number");
            return n;
        }

        private static int Milliseconds(string value)
        {
            if (string.IsNullOrEmpty(value)) return 0;
            bool ms = value.EndsWith("ms", StringComparison.Ordinal);
            float n = Number(ms ? value.Substring(0, value.Length - 2) : value.TrimEnd('s')) * (ms ? 1f : 1000f);
            if (n < 0 || n > 60000) throw new InvalidDataException("Invalid SVG animation time");
            return Mathf.RoundToInt(n);
        }

        internal KvSvgAnimation(XmlElement tag)
        {
            target = (XmlElement)tag.ParentNode;
            attribute = tag.GetAttribute("attributeName");
            if (tag.LocalName == "animateTransform")
            {
                attribute = "transform";
                transform = tag.GetAttribute("type");
                if (transform != "rotate" && transform != "translate" && transform != "scale" &&
                    transform != "skewX" && transform != "skewY") throw new InvalidDataException("Unsupported SVG transform");
            }
            else if (attribute is not ("x" or "y" or "x1" or "y1" or "x2" or "y2" or "r" or "rx" or "ry" or
                "cx" or "cy" or "width" or "height" or "opacity" or "fill-opacity" or "stroke-opacity" or
                "stroke-width" or "fill" or "stroke"))
                throw new InvalidDataException("Unsupported SVG animation attribute: " + attribute);
            original = target.GetAttribute(attribute);
            start = Milliseconds(tag.GetAttribute("begin"));
            duration = Milliseconds(tag.GetAttribute("dur"));
            string repeatCount = tag.GetAttribute("repeatCount");
            indefinite = repeatCount == "indefinite";
            // Bake one cycle of an indefinite track, or the whole finite transition.
            double repeats = indefinite || repeatCount.Length == 0 ? 1 : Number(repeatCount);
            double length = Math.Round(duration * repeats);
            if (length < 1 || length > int.MaxValue - start) throw new InvalidDataException("Invalid SVG repeat count");
            End = start + (int)length;
            freeze = tag.GetAttribute("fill") == "freeze";
            discrete = tag.GetAttribute("calcMode") == "discrete";
            string from = tag.HasAttribute("from") ? tag.GetAttribute("from") : original;
            if (from.Length == 0 && attribute.EndsWith("opacity", StringComparison.Ordinal)) from = "1";
            string[] steps = tag.HasAttribute("values") ? tag.GetAttribute("values").Split(';') : new[] { from, tag.GetAttribute("to") };
            if (duration < 2 || steps.Length < 2 || steps.Length > 128) throw new InvalidDataException("Invalid SVG animation");
            values = new float[steps.Length][];
            times = tag.HasAttribute("keyTimes") ? Array.ConvertAll(tag.GetAttribute("keyTimes").Split(';'), Number) : new float[steps.Length];
            if (times.Length != steps.Length) throw new InvalidDataException("Invalid SVG keyTimes");
            for (int i = 0; i < steps.Length; i++)
            {
                if (!tag.HasAttribute("keyTimes")) times[i] = (float)i / (discrete ? steps.Length : steps.Length - 1);
                if (attribute == "fill" || attribute == "stroke")
                {
                    if (!ColorUtility.TryParseHtmlString(steps[i].Trim(), out Color c)) throw new InvalidDataException("Invalid SVG colour");
                    values[i] = new[] { c.r, c.g, c.b };
                }
                else values[i] = Array.ConvertAll(steps[i].Split(new[] { ',', ' ', (char)9, (char)10, (char)13 }, StringSplitOptions.RemoveEmptyEntries), Number);
                if (values[i].Length < 1 || values[i].Length > 3 || values[i].Length != values[0].Length ||
                    (i > 0 && times[i] <= times[i - 1])) throw new InvalidDataException("Invalid SVG keyframe");
            }
            float last = times[times.Length - 1];
            if (times[0] != 0f || last > 1f || (!discrete && last != 1f)) throw new InvalidDataException("Invalid SVG time range");
            if (discrete)
            {
                discreteSteps = CreateDiscreteSteps(tag.GetAttribute("keyTimes"));
                var phases = new List<int> { 0 };
                int first = 0, previous = 0;
                for (int i = 1; i < discreteSteps.Length; i++)
                {
                    int step = discreteSteps[i];
                    // Several source keys can land on the same millisecond. Apply uses
                    // the last such key, so only that rendered change needs a texture.
                    while (i + 1 < discreteSteps.Length && discreteSteps[i + 1] == step) i++;
                    if (step >= duration) break;
                    if (step == 0) first = i;
                    if (step != 0 && !SameDiscreteValue(previous, i)) phases.Add(step);
                    previous = i;
                }
                DiscretePhases = phases.ToArray();
                DiscreteWrapChanges = !SameDiscreteValue(previous, first);
            }
        }

        private bool SameDiscreteValue(int a, int b)
        {
            for (int i = 0; i < values[a].Length; i++)
                if (values[a][i] != values[b][i]) return false;
            return true;
        }

        private int[] CreateDiscreteSteps(string keyTimes)
        {
            var steps = new int[times.Length];
            string[] specified = keyTimes.Length == 0 ? null : keyTimes.Split(';');
            for (int i = 1; i < times.Length; i++)
            {
                if (specified == null)
                {
                    steps[i] = (int)((i * (long)duration + times.Length - 1) / times.Length);
                    continue;
                }
                // Parse the source precision and compile the switch to one integer clock.
                // Mono can otherwise retain extra float precision in just one comparison.
                double keyTime = double.Parse(specified[i], NumberStyles.Float, CultureInfo.InvariantCulture);
                int left = steps[i - 1], right = duration;
                while (left < right)
                {
                    int mid = (left + right) / 2;
                    if (mid / (double)duration >= keyTime) right = mid;
                    else left = mid + 1;
                }
                steps[i] = left;
            }
            return steps;
        }

        internal static void ApplyFrame(KvSvgAnimation[] tracks, int elapsed)
        {
            // Restore the base attributes before compositing active tracks. An inactive
            // later track must never overwrite an earlier animation on the same element.
            foreach (var track in tracks)
            {
                if (track.original.Length == 0) track.target.RemoveAttribute(track.attribute);
                else track.target.SetAttribute(track.attribute, track.original);
            }
            foreach (var track in tracks) track.Apply(elapsed);
        }

        private void Apply(int elapsed)
        {
            if (elapsed < start || (!indefinite && !freeze && elapsed >= End)) return;
            bool frozen = !indefinite && elapsed >= End;
            int time = ((frozen ? End : elapsed) - start) % duration;
            float t = frozen && time == 0 ? 1f : time / (float)duration;
            int current = 0;
            if (discrete)
            {
                int discreteTime = frozen && time == 0 ? duration : time;
                while (current + 1 < discreteSteps.Length && discreteTime >= discreteSteps[current + 1]) current++;
            }
            else while (current + 1 < times.Length && t >= times[current + 1]) current++;
            int next = discrete ? current : Math.Min(current + 1, times.Length - 1);
            float weight = next == current ? 0f : Mathf.InverseLerp(times[current], times[next], t);
            float Interpolate(int i) => Mathf.Lerp(values[current][i], values[next][i], weight);
            if (attribute == "fill" || attribute == "stroke")
            {
                target.SetAttribute(attribute, "#" + ColorUtility.ToHtmlStringRGB(new Color(Interpolate(0), Interpolate(1), Interpolate(2))));
                return;
            }
            string[] args = new string[values[next].Length];
            for (int i = 0; i < args.Length; i++) args[i] = Interpolate(i).ToString("0.######", CultureInfo.InvariantCulture);
            string value = string.Join(" ", args);
            target.SetAttribute(attribute, transform == null ? value : transform + "(" + value + ")");
        }
    }
}
