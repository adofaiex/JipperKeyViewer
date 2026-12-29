using System;
using System.Collections.Generic;

namespace JipperKeyViewer.KeyViewer.Util
{
    // Rasterize each period once while retaining the timeline's real duration. A
    // segment ends at a track boundary, where the set of changing attributes can change.
    internal sealed class KvSvgFramePlan
    {
        private const int MaxFrames = 120;
        private readonly Segment[] segments;
        private readonly int loopStart;
        internal int Duration { get; }
        internal int[] SampleTimes { get; }

        private struct Segment
        {
            internal int Start, End, Period, ShortestTrack, Offset, Count;
            internal bool Nonuniform, DiscreteOverBudget;
        }

        internal KvSvgFramePlan(KvSvgAnimation[] tracks, int duration, int loopStart)
        {
            Duration = duration;
            this.loopStart = loopStart;
            var boundaries = new SortedSet<int> { 0, duration };
            foreach (var track in tracks)
            {
                boundaries.Add(track.Start);
                if (track.ActiveEnd < duration) boundaries.Add(track.ActiveEnd);
            }
            var ends = new int[boundaries.Count];
            boundaries.CopyTo(ends);
            segments = new Segment[ends.Length - 1];
            var discreteTimes = new SortedSet<int>[segments.Length];
            int requiredExtras = 0, optionalExtras = 0;
            for (int i = 0; i < segments.Length; i++)
            {
                int start = ends[i], end = ends[i + 1], span = end - start;
                int period = 1, shortest = int.MaxValue;
                bool hasContinuous = false;
                foreach (var track in tracks)
                {
                    if (track.Start > start || track.ActiveEnd <= start || track.DiscretePhases?.Length == 1) continue;
                    hasContinuous |= track.DiscretePhases == null;
                    shortest = Math.Min(shortest, track.Period);
                    if (period >= span) continue;
                    long common = (long)(period / Gcd(period, track.Period)) * track.Period;
                    period = (int)Math.Min(span, common);
                }
                // The SVG parser caps tracks at 32, so every segment can keep at least one frame.
                var changes = CollectDiscreteTimes(tracks, start, period, out bool discreteOverBudget);
                discreteTimes[i] = changes;
                int required = changes?.Count ?? 1;
                int regular = changes != null && !hasContinuous ? 1
                    : Math.Min(period, Math.Min(MaxFrames, Math.Max(2, (int)((period * 3L + 99) / 100))));
                // Dense discrete tracks can change much faster than the regular 30 fps target.
                if (discreteOverBudget) regular = MaxFrames;
                int count = Math.Max(regular, required);
                segments[i] = new Segment { Start = start, End = end, Period = period, ShortestTrack = shortest,
                    Count = count, DiscreteOverBudget = discreteOverBudget };
                requiredExtras += required - 1;
                optionalExtras += count - required;
            }

            // Keep each track boundary, then each discrete change, then fill any budget left
            // with regular samples for the continuous tracks.
            int requiredBudget = Math.Min(MaxFrames - segments.Length, requiredExtras);
            int optionalBudget = Math.Min(MaxFrames - segments.Length - requiredBudget, optionalExtras);
            SampleTimes = new int[segments.Length + requiredBudget + optionalBudget];
            int offset = 0, requiredSoFar = 0, optionalSoFar = 0;
            for (int i = 0; i < segments.Length; i++)
            {
                ref Segment segment = ref segments[i];
                var changes = discreteTimes[i];
                int required = changes?.Count ?? 1;
                segment.Count = 1 + Allocate(required - 1, requiredBudget, requiredExtras, ref requiredSoFar)
                    + Allocate(segment.Count - required, optionalBudget, optionalExtras, ref optionalSoFar);
                segment.Offset = offset;
                if (changes != null)
                {
                    segment.Nonuniform = true;
                    foreach (int time in FillDiscreteTimes(changes, segment.Period, segment.Count))
                        SampleTimes[offset++] = segment.Start + time;
                    continue;
                }
                // Incommensurate tracks can still outrun the frame budget. Vary the
                // sampling position within each bin to avoid locking to one cycle phase.
                bool sparse = segment.DiscreteOverBudget || segment.Period >= (long)segment.ShortestTrack * segment.Count;
                for (int frame = 0; frame < segment.Count; frame++)
                {
                    int from = (int)(frame * (long)segment.Period / segment.Count);
                    if (sparse && frame != 0)
                    {
                        int to = (int)((frame + 1L) * segment.Period / segment.Count);
                        from += (int)((to - from) * (long)(frame * 73 % 127) / 127);
                    }
                    SampleTimes[offset++] = segment.Start + from;
                }
            }
        }

        private static int Allocate(int wanted, int budget, int total, ref int soFar)
        {
            if (total == 0) return 0;
            int previous = soFar * budget / total;
            soFar += wanted;
            return soFar * budget / total - previous;
        }

        private static SortedSet<int> CollectDiscreteTimes(KvSvgAnimation[] tracks, int start, int period, out bool overBudget)
        {
            overBudget = false;
            SortedSet<int> changes = null;
            foreach (var track in tracks)
            {
                if (track.DiscretePhases == null || track.DiscretePhases.Length == 1 || track.Start > start || track.ActiveEnd <= start) continue;
                changes ??= new SortedSet<int> { 0 };
                int startPhase = (start - track.Start) % track.Period;
                foreach (int phase in track.DiscretePhases)
                {
                    // The segment's local zero is already kept. A track's repeated zero
                    // only needs another texture when wrapping actually changes its value.
                    if (phase == 0 && !track.DiscreteWrapChanges) continue;
                    int offset = (phase - startPhase + track.Period) % track.Period;
                    for (long time = offset; time < period; time += track.Period)
                    {
                        changes.Add((int)time);
                        if (changes.Count > MaxFrames)
                        {
                            overBudget = true;
                            return null;
                        }
                    }
                }
            }
            return changes;
        }

        private static IEnumerable<int> FillDiscreteTimes(SortedSet<int> changes, int period, int count)
        {
            if (changes.Count > count)
            {
                int kept = 0, index = 0;
                foreach (int time in changes)
                    if (index++ == kept * changes.Count / count)
                    {
                        kept++;
                        yield return time;
                    }
                yield break;
            }

            // Put additional samples in the widest unsampled stretches. Each discrete
            // interval keeps its exact start, including when it lasts just one millisecond.
            while (changes.Count < count)
            {
                int widestFrom = 0, widest = 0, previous = 0;
                foreach (int time in changes)
                {
                    if (time - previous > widest)
                    {
                        widest = time - previous;
                        widestFrom = previous;
                    }
                    previous = time;
                }
                if (period - previous > widest)
                    changes.Add(previous + (period - previous) / 2);
                else changes.Add(widestFrom + widest / 2);
            }
            foreach (int time in changes) yield return time;
        }

        private static int Gcd(int a, int b)
        {
            while (b != 0)
            {
                int remainder = a % b;
                a = b;
                b = remainder;
            }
            return a;
        }

        internal int FrameIndex(long elapsedMs)
        {
            // A delayed or finite introduction plays only once before the repeating tail.
            int elapsed = elapsedMs < Duration ? (int)elapsedMs
                : loopStart + (int)((elapsedMs - loopStart) % (Duration - loopStart));
            int left = 0, right = segments.Length - 1;
            while (left < right)
            {
                int mid = (left + right) / 2;
                if (elapsed < segments[mid].End) right = mid;
                else left = mid + 1;
            }
            ref readonly Segment segment = ref segments[left];
            int phase = (elapsed - segment.Start) % segment.Period;
            if (segment.Nonuniform)
            {
                int index = Array.BinarySearch(SampleTimes, segment.Offset, segment.Count, segment.Start + phase);
                return index >= 0 ? index : ~index - 1;
            }
            // Invert the integer frame boundaries floor(frame * period / count).
            int frame = (int)(((phase + 1L) * segment.Count - 1) / segment.Period);
            return segment.Offset + frame;
        }
    }
}
