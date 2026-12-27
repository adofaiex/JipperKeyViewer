using System;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;
using UnityEngine;

namespace JipperKeyViewer.KeyViewer.Rendering
{
    internal enum ImagePhase { Idle, Press, Hold, Release }

    // Keep animation sampling independent of input counts, the game time scale and other keys.
    internal sealed class KvImagePlayback
    {
        private KvImageClip idle, press, hold, release;
        private int generation;
        private long retryAt;
        internal bool NeedsRefresh => generation != KvImageLoader.ClipGeneration ||
            (retryAt != 0 && System.Diagnostics.Stopwatch.GetTimestamp() >= retryAt);
        internal Texture2D IdleFrame => idle?.Frames[0];
        private long started;
        private bool down;
        internal ImagePhase Phase { get; private set; }

        internal KvImagePlayback(KvImageClip idle, KvImageClip press, KvImageClip hold, KvImageClip release)
        {
            this.idle = idle;
            this.press = press;
            this.hold = hold;
            this.release = release;
            generation = KvImageLoader.ClipGeneration;
        }

        internal static bool Needed(FmNode node, bool bound)
        {
            if (KvImageLoader.IsClipPath(node.ImagePath)) return true;
            return bound && (KvImageLoader.IsClipPath(node.ImagePathPressed)
                || !string.IsNullOrWhiteSpace(node.ImagePathPress) || !string.IsNullOrWhiteSpace(node.ImagePathRelease));
        }

        internal static KvImagePlayback Load(FmNode node, bool bound)
        {
            bool retry = false;
            KvImageClip Loop(string path) => KvImageLoader.IsClipPath(path)
                ? KvImageLoader.LoadPlaybackClip(KeyViewer.ResolveCustomImagePath(path), ref retry) : null;
            KvImageClip Edge(string path)
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                if (KvImageLoader.IsClipPath(path)) return Loop(path);
                Texture2D still = KvImageLoader.LoadOwnedImage(KeyViewer.ResolveCustomImagePath(path));
                return still == null ? null : new KvImageClip(still);
            }
            var playback = new KvImagePlayback(Loop(node.ImagePath), bound ? Edge(node.ImagePathPress) : null,
                bound ? Loop(node.ImagePathPressed) : null, bound ? Edge(node.ImagePathRelease) : null);
            if (retry) playback.retryAt = System.Diagnostics.Stopwatch.GetTimestamp() + System.Diagnostics.Stopwatch.Frequency;
            return playback;
        }

        internal void Reset(bool held, long now)
        {
            down = held;
            Phase = held ? ImagePhase.Hold : ImagePhase.Idle;
            started = now;
        }

        internal void Refresh(FmNode node, bool bound)
        {
            var updated = Load(node, bound);
            idle = updated.idle;
            press = updated.press;
            hold = updated.hold;
            release = updated.release;
            generation = updated.generation;
            retryAt = updated.retryAt;
        }

        internal Texture Sample(bool held, long now, Texture normal, Texture pressed, Texture video)
        {
            KvImageClip edge = held ? press : release;
            if (held != down)
            {
                Reset(held, now);
                if (edge != null) Phase = held ? ImagePhase.Press : ImagePhase.Release;
            }
            long elapsed = Math.Max(0, now - started);
            if (Phase == ImagePhase.Press || Phase == ImagePhase.Release)
            {
                int duration = edge?.Duration ?? 0;
                if (elapsed < duration) return edge.Frames[edge.FrameIndex(elapsed)];
                started += duration;
                elapsed -= duration;
                Phase = held ? ImagePhase.Hold : ImagePhase.Idle;
            }
            if (held && hold != null) return hold.Frames[hold.FrameIndex(elapsed)];
            if (held && pressed != null) return pressed;
            if (video != null) return video;
            return idle == null ? normal : idle.Frames[idle.FrameIndex(elapsed)];
        }
    }
}
