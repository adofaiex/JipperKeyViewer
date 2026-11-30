using System.Collections;
using System.Reflection;
using JipperKeyViewer.KeyViewer.Settings;

internal static partial class Program
{
    // Texture.GetPixels32 / Sprite.Create need Unity. These checks cover the production
    // pre-allocation planner and its retry conditions, not the native texture operations.
    private static void PreblurReviewRegressions()
    {
        Type loader = typeof(ProfileData).Assembly.GetType(
            "JipperKeyViewer.KeyViewer.Util.KvImageLoader", true)!;
        MethodInfo plan = loader.GetMethod("TryPlanRainPreblur", Hidden)!;
        long cap = (long)loader.GetField("MaxCachedImageBytes", Hidden)!.GetRawConstantValue()!;
        int edge = (int)loader.GetField("MaxPreblurDimension", Hidden)!.GetRawConstantValue()!;

        (bool Fits, int Width, int Height, long Bytes) Plan(int width, int height, long used)
        {
            object[] args = { width, height, used, 0, 0, 0L };
            bool fits = (bool)plan.Invoke(null, args)!;
            return (fits, (int)args[3], (int)args[4], (long)args[5]);
        }

        var small = Plan(123, 77, 0L);
        Check(small == (true, 123, 77, 123L * 77 * 4),
            "preblur: sub-limit source keeps exact dimensions and byte cost");
        var wide = Plan(edge * 4, edge * 2, 0L);
        Check(wide == (true, edge, edge / 2, (long)edge * (edge / 2) * 4),
            "preblur: budget uses the downscaled working size, not the source size");
        var tall = Plan(1280, 1871, 0L);
        Check(edge == 1024 && tall == (true, 701, 1024, 701L * 1024 * 4),
            "preblur: non-integer downsampling has the same rounded size as the bake");
        var thin = Plan(edge * 4, 1, 0L);
        Check(thin == (true, edge, 1, edge * 4L),
            "preblur: a thin downscaled source keeps at least one pixel per axis");
        Check(!Plan(0, 16, 0L).Fits && !Plan(16, -1, 0L).Fits,
            "preblur: invalid source dimensions are refused before allocation");

        long wanted = small.Bytes;
        Check(Plan(123, 77, cap - wanted).Fits
            && !Plan(123, 77, cap - wanted + 1L).Fits,
            "preblur: exact remaining capacity fits, one byte less is refused");
        bool allRefused = true;
        for (int i = 0; i < 100; i++)
            allRefused &= !Plan(123, 77, cap).Fits;
        Check(allRefused && Plan(123, 77, cap - wanted).Fits,
            "preblur: unchanged full budget stays refused, freed capacity permits retry");
        Check(!Plan(edge, edge, cap - 64L).Fits && Plan(4, 4, cap - 64L).Fits,
            "preblur: a smaller replacement source can fit without a lower budget watermark");
        Check(!Plan(1, 1, -1L).Fits && !Plan(1, 1, long.MaxValue).Fits,
            "preblur: invalid or overflowing budget values never permit a bake");

        Array variants = (Array)loader.GetField("preblurRefusals", Hidden)!.GetValue(null)!;
        object originalRefusals = loader.GetField("textureRefusals", Hidden)!.GetValue(null)!;
        byte maxLevel = (byte)typeof(ProfileData).GetField("MaxRainBlurLevel", Hidden)!.GetRawConstantValue()!;
        bool isolated = variants.Length == maxLevel + 1 && variants.GetValue(0) == null;
        for (int level = 1; level < variants.Length; level++)
        {
            object dictionary = variants.GetValue(level)!;
            isolated &= dictionary is IDictionary && !ReferenceEquals(dictionary, originalRefusals);
            for (int prior = 1; prior < level; prior++)
                isolated &= !ReferenceEquals(dictionary, variants.GetValue(prior));
        }
        Check(isolated,
            "preblur: each blur level has refusals separate from the usable original texture");
        MethodInfo variant = loader.GetMethods(Hidden).Single(m => m.Name == "GetOrCreateRainSprite"
            && m.GetParameters().Length == 2);
        var instructions = EditorReviewInstructions(variant);
        int planned = instructions.FindIndex(i => i.member?.Name == "TryPlanRainPreblur");
        int baked = instructions.FindIndex(i => i.member?.Name == "PreblurRainTexture");
        Check(planned >= 0 && baked > planned
            && instructions.Take(planned).Any(i => i.member is FieldInfo f && f.Name == "liveCachedImageBytes")
            && !instructions.Any(i => i.member is FieldInfo f && f.Name == "textureRefusals"),
            "preblur: compiled variant checks the live ledger before baking and never rejects the base image (IL only)");
    }
}
