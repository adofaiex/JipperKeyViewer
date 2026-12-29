using System;
using System.Collections.Generic;
using System.IO;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Util
{
    // Frame data is shared by content. The playback clock belongs to the individual key.
    internal sealed class KvImageClip
    {
        internal const long MaxBytes = 64L * 1024 * 1024;
        internal readonly Texture2D[] Frames;
        private readonly int[] ends;
        private readonly KvSvgFramePlan svgPlan;
        internal readonly long Bytes;
        internal int Duration => svgPlan?.Duration ?? ends[ends.Length - 1];

        // The PNG remains owned by the existing image cache.
        internal KvImageClip(Texture2D still)
        {
            Frames = new[] { still };
            ends = new[] { 100 };
        }

        internal KvImageClip(int[] frameEnds, int width, int height, long available)
            : this(frameEnds.Length, width, height, available)
        {
            ends = frameEnds;
        }

        internal KvImageClip(KvSvgFramePlan plan, int width, int height, long available)
            : this(plan.SampleTimes.Length, width, height, available)
        {
            svgPlan = plan;
        }

        private KvImageClip(int count, int width, int height, long available)
        {
            Bytes = (long)width * height * count * 4;
            if (Bytes <= 0 || Bytes > available || Bytes > MaxBytes)
                throw new InvalidDataException("Image animation exceeds the texture budget");
            Frames = new Texture2D[count];
        }

        internal int FrameIndex(long elapsedMs)
        {
            elapsedMs = Math.Max(0, elapsedMs);
            if (svgPlan != null) return svgPlan.FrameIndex(elapsedMs);
            int t = (int)(elapsedMs % Duration);
            int index = Array.BinarySearch(ends, t);
            return index < 0 ? ~index : index + 1;
        }

        internal void Release()
        {
            foreach (Texture2D tex in Frames)
                if (tex != null) UnityEngine.Object.Destroy(tex);
        }
    }

    internal static partial class KvImageLoader
    {
        private sealed class ClipEntry
        {
            public long Length;
            public DateTime Modified;
            public string ContentKey;
            public KvImageClip Clip;
            public long BudgetAtFailure;
        }

        private static readonly Dictionary<string, ClipEntry> clips =
            new Dictionary<string, ClipEntry>(StringComparer.OrdinalIgnoreCase);
        private static readonly Dictionary<string, (KvImageClip Clip, int Paths)> decodedClips = new();
        internal static int ClipGeneration { get; private set; }

        internal static bool IsClipPath(string path) => path != null &&
            (path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase));

        internal static KvImageClip LoadClip(string path)
        {
            bool retry = false;
            return LoadPlaybackClip(path, ref retry);
        }

        internal static KvImageClip LoadPlaybackClip(string path, ref bool retry)
        {
            if (!IsClipPath(path)) return null;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return null;
                if (clips.TryGetValue(path, out ClipEntry cached))
                {
                    if (cached.Length == info.Length && cached.Modified == info.LastWriteTimeUtc)
                    {
                        if (cached.Clip != null) return cached.Clip;
                        bool alreadyDecoded = cached.ContentKey != null && decodedClips.ContainsKey(cached.ContentKey);
                        if (!alreadyDecoded && liveCachedImageBytes >= cached.BudgetAtFailure) return null;
                    }
                    EvictClip(path, cached);
                }
                var entry = new ClipEntry { Length = info.Length, Modified = info.LastWriteTimeUtc,
                    BudgetAtFailure = liveCachedImageBytes };
                clips[path] = entry;
                bool gif = path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
                using var stream = File.OpenRead(path);
                if (stream.Length == 0 || stream.Length > (gif ? MaxImageBytes : 512 * 1024))
                    throw new InvalidDataException("Invalid animation file size");
                // During a partial import another key may still use the external original.
                // Hash on a cache miss only, then decode once for all identical copies.
                using (var hash = System.Security.Cryptography.SHA256.Create())
                    entry.ContentKey = (gif ? "gif:" : "svg:") + Convert.ToBase64String(hash.ComputeHash(stream));
                if (decodedClips.TryGetValue(entry.ContentKey, out var shared))
                {
                    entry.Clip = shared.Clip;
                    decodedClips[entry.ContentKey] = (shared.Clip, shared.Paths + 1);
                    return entry.Clip;
                }
                stream.Position = 0;
                long available = MaxCachedImageBytes - liveCachedImageBytes;
                entry.Clip = gif ? KvGif.Decode(stream, available) : KvSvg.Decode(stream, available);
                decodedClips.Add(entry.ContentKey, (entry.Clip, 1));
                liveCachedImageBytes += entry.Clip.Bytes;
                return entry.Clip;
            }
            catch (Exception e)
            {
                // A sharing violation can disappear without changing the file fingerprint.
                // Keep the negative cache for invalid data and budget refusals only.
                if (e is UnauthorizedAccessException || (e is IOException && !(e is EndOfStreamException)))
                {
                    if (clips.TryGetValue(path, out var failed) && failed.Clip == null) clips.Remove(path);
                    retry = true;
                }
                Loader.Warning($"KeyViewer: cannot load '{path}': {e.GetBaseException().Message}");
                return null;
            }
        }

        // The overlay and editor share the cache. Reconcile the entire document before
        // loading replacement paths so other keys can keep using their current frames.
        internal static void PruneImageClips(List<FmNode> nodes)
        {
            if (clips.Count == 0) return;
            var stale = new HashSet<string>(clips.Keys, clips.Comparer);
            void Keep(string configured)
            {
                if (IsClipPath(configured)) stale.Remove(KeyViewer.ResolveCustomImagePath(configured));
            }
            if (nodes != null)
            {
                foreach (FmNode node in nodes)
                {
                    if (node == null || node.NodeType != 3) continue;
                    Keep(node.ImagePath);
                    if (string.IsNullOrWhiteSpace(node.KeyBind)) continue;
                    Keep(node.ImagePathPress);
                    Keep(node.ImagePathPressed);
                    Keep(node.ImagePathRelease);
                    if (stale.Count == 0) return;
                }
            }
            foreach (string path in stale)
                if (clips.TryGetValue(path, out var entry)) EvictClip(path, entry);
        }

        private static void EvictClip(string path, ClipEntry entry)
        {
            clips.Remove(path);
            if (entry.Clip == null) return;
            ClipGeneration++;
            var shared = decodedClips[entry.ContentKey];
            if (shared.Paths > 1)
            {
                decodedClips[entry.ContentKey] = (shared.Clip, shared.Paths - 1);
                return;
            }
            decodedClips.Remove(entry.ContentKey);
            liveCachedImageBytes -= entry.Clip.Bytes;
            entry.Clip.Release();
        }

        private static void ReleaseImageClips()
        {
            ClipGeneration++;
            foreach (var shared in decodedClips.Values) shared.Clip.Release();
            decodedClips.Clear();
            clips.Clear();
        }
    }
}
