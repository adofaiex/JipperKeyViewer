using System;
using System.Collections.Generic;
using System.IO;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Util
{
    // Frame data is shared by path. The playback clock belongs to the individual key.
    internal sealed class KvImageClip
    {
        internal const long MaxBytes = 64L * 1024 * 1024;
        internal readonly Texture2D[] Frames;
        private readonly int[] ends;
        internal readonly long Bytes;
        internal int Duration => ends[ends.Length - 1];

        // The PNG remains owned by the existing image cache.
        internal KvImageClip(Texture2D still)
        {
            Frames = new[] { still };
            ends = new[] { 100 };
        }

        internal KvImageClip(int[] frameEnds, int width, int height, long available)
        {
            ends = frameEnds;
            Bytes = (long)width * height * ends.Length * 4;
            if (Bytes <= 0 || Bytes > available || Bytes > MaxBytes)
                throw new InvalidDataException("Image animation exceeds the texture budget");
            Frames = new Texture2D[ends.Length];
        }

        internal int FrameIndex(long elapsedMs)
        {
            int t = (int)(Math.Max(0, elapsedMs) % Duration);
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
            public KvImageClip Clip;
            public long BudgetAtFailure;
        }

        private static readonly Dictionary<string, ClipEntry> clips =
            new Dictionary<string, ClipEntry>(StringComparer.OrdinalIgnoreCase);
        internal static int ClipGeneration { get; private set; }

        internal static bool IsClipPath(string path) => path != null &&
            (path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase));

        internal static KvImageClip LoadClip(string path)
        {
            if (!IsClipPath(path)) return null;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists) return null;
                if (clips.TryGetValue(path, out ClipEntry cached))
                {
                    if (cached.Length == info.Length && cached.Modified == info.LastWriteTimeUtc &&
                        (cached.Clip != null || liveCachedImageBytes >= cached.BudgetAtFailure))
                        return cached.Clip;
                    EvictClip(path, cached);
                }
                var entry = new ClipEntry { Length = info.Length, Modified = info.LastWriteTimeUtc,
                    BudgetAtFailure = liveCachedImageBytes };
                clips[path] = entry;
                bool gif = path.EndsWith(".gif", StringComparison.OrdinalIgnoreCase);
                using var stream = File.OpenRead(path);
                if (stream.Length == 0 || stream.Length > (gif ? MaxImageBytes : 512 * 1024))
                    throw new InvalidDataException("Invalid animation file size");
                long available = MaxCachedImageBytes - liveCachedImageBytes;
                entry.Clip = gif ? KvGif.Decode(stream, available) : KvSvg.Decode(stream, available);
                liveCachedImageBytes += entry.Clip.Bytes;
                return entry.Clip;
            }
            catch (Exception e)
            {
                Loader.Warning($"KeyViewer: cannot load '{path}': {e.GetBaseException().Message}");
                return null;
            }
        }

        private static void EvictClip(string path, ClipEntry entry)
        {
            clips.Remove(path);
            if (entry.Clip == null) return;
            ClipGeneration++;
            liveCachedImageBytes -= entry.Clip.Bytes;
            entry.Clip.Release();
        }

        private static void ReleaseImageClips()
        {
            ClipGeneration++;
            foreach (ClipEntry entry in clips.Values) entry.Clip?.Release();
            clips.Clear();
        }
    }
}
