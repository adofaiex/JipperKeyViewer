using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;
using JipperKeyViewer.KeyViewer.Rain;

namespace JipperKeyViewer.KeyViewer.Rendering
{
    internal enum RainDrawPart : byte { All, Effects, Body }

    internal struct RainDrawCommand
    {
        internal RawRain Drop;
        internal bool DrawMain;
        internal RainDrawPart Part;
    }

    internal sealed class RainRenderBatch
    {
        internal Texture Texture;
        internal readonly List<RainDrawCommand> Commands = new List<RainDrawCommand>();
    }

    // Contiguous runs, not global grouping by texture: transparent overlap keeps its original order.
    // Consecutive drops sharing a texture share a Graphic; no per-drop GameObject is retained.
    internal sealed class RainBatchPlan
    {
        internal const int MaxBatches = 128;
        internal readonly List<RainRenderBatch> Batches = new List<RainRenderBatch>();
        internal int Count;
        internal bool Truncated;

        internal void Reset()
        {
            for (int i = 0; i < Count; i++)
            {
                Batches[i].Commands.Clear();
                Batches[i].Texture = null;
            }
            Count = 0;
            Truncated = false;
        }

        internal bool Add(Texture texture, RawRain drop, bool drawMain, RainDrawPart part)
        {
            if (Truncated) return false;
            if (Count == 0 || !ReferenceEquals(Batches[Count - 1].Texture, texture))
            {
                if (Count >= MaxBatches) { Truncated = true; return false; }
                if (Count == Batches.Count) Batches.Add(new RainRenderBatch());
                Batches[Count].Texture = texture;
                Count++;
            }
            Batches[Count - 1].Commands.Add(new RainDrawCommand
            {
                Drop = drop, DrawMain = drawMain, Part = part
            });
            return true;
        }

        internal bool AddDrop(RawRain drop, bool drawMain)
        {
            if (!drawMain || !drop.HasSpriteBody) return Add(null, drop, drawMain, RainDrawPart.All);
            if ((drop.glowEnabled || drop.shadowEnabled || drop.outlineEnabled)
                && !Add(null, drop, true, RainDrawPart.Effects)) return false;
            return Add(drop.sprite.texture, drop, true, RainDrawPart.Body);
        }
    }

    /// <summary>One reusable transparent texture run with a persistent renderer texture binding.</summary>
    public sealed class RainBatchGraphic : MaskableGraphic
    {
        private RainLayer owner;
        private RainRenderBatch batch;
        private Texture boundTexture;
        public override Texture mainTexture => boundTexture != null ? boundTexture : base.mainTexture;

        public RainBatchGraphic() { raycastTarget = false; }

        internal void Configure(RainLayer source, RainRenderBatch data)
        {
            owner = source;
            batch = data;
            SetVerticesDirty();
            if (!ReferenceEquals(boundTexture, data.Texture))
            {
                boundTexture = data.Texture;
                SetMaterialDirty();
            }
        }

        internal void ReleaseBatch()
        {
            batch = null;
            owner = null;
            boundTexture = null;
            gameObject.SetActive(false);
        }

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (owner == null || batch == null) return;
            for (int i = 0; i < batch.Commands.Count; i++)
            {
                RainDrawCommand command = batch.Commands[i];
                if (command.Drop == null || command.Drop.removed) continue;
                owner.DrawDrop(vh, command.Drop, command.DrawMain, command.Part);
                if (!RainLayer.HasVertexCapacity(vh.currentVertCount))
                {
                    owner.WarnVertexBudget();
                    break;
                }
            }
        }
    }
}
