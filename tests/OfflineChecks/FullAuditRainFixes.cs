using System.Collections;
using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using JipperKeyViewer.KeyViewer.Util;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private delegate bool RainMotion(RawRain rain, FmNode? node, int row, Color fallback, float now, float deltaMs, out float height);

    private static void FullAuditRainFixes()
    {
        NarrowGhostRainBorders();
        DottedRainWithSprite();
        InFlightRainPress();
        GhostRainBackBudget();
    }

    private static void NarrowGhostRainBorders()
    {
        MethodInfo draw = Method(typeof(GhostRainLayer), "DrawTiledWithBorder");
        using var mesh = new VertexHelper();
        foreach (var (width, height, expected) in new[] { (10, 50, 24), (50, 10, 24), (10, 10, 16), (50, 50, 36) })
        {
            mesh.Clear();
            draw.Invoke(null, new object[]
            {
                mesh, new Rect(0, 0, width, height), Color.white, 11f, 11f, 11f, 11f, 78f, 78f,
                0f, .11f, .89f, 1f, 0f, .11f, .89f, 1f,
            });
            Check(mesh.currentVertCount == expected, $"bordered ghost keeps each unsqueezed axis: {width}x{height}");
            float area = 0;
            for (int i = 0; i < mesh.currentVertCount; i += 4)
            {
                UIVertex first = default, opposite = default;
                mesh.PopulateUIVertex(ref first, i);
                mesh.PopulateUIVertex(ref opposite, i + 2);
                area += (opposite.position.x - first.position.x) * (opposite.position.y - first.position.y);
            }
            Check(area == width * height, $"bordered ghost fills the entire rect without overlapping strips: {width}x{height}");
            if (width == 10 && height == 50 || width == 50 && height == 10)
            {
                UIVertex clipped = default;
                mesh.PopulateUIVertex(ref clipped, 2);
                float uv = width == 10 ? clipped.uv0.y : clipped.uv0.x;
                Check(Math.Abs(uv - .39f) < 1e-5f, "short final border tile clips its UV on the unsqueezed axis");
            }
        }
    }

    private static void DottedRainWithSprite()
    {
        var drop = new RawRain(0)
        {
            sprite = (Sprite)RuntimeHelpers.GetUninitializedObject(typeof(Sprite)),
            dotted = true, dotLength = 10f, gapLength = 5f, rect = new Rect(0, 0, 20, 40),
            dNear = 0f, dFar = 40f, mainColor = Color.red, ColorTop = Color.red,
        };
        Type planType = typeof(RainLayer).Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.RainBatchPlan", true)!;
        object plan = Activator.CreateInstance(planType, nonPublic: true)!;
        bool accepted = (bool)Method(planType, "AddDrop").Invoke(plan, new object[] { drop, true })!;
        Check(accepted && (int)planType.GetField("Count", Hidden)!.GetValue(plan)! == 1,
            "dotted sprite is admitted to one batch without accessing the sprite's native texture");
        object batch = ((IList)planType.GetField("Batches", Hidden)!.GetValue(plan)!)[0]!;
        object command = ((IList)batch.GetType().GetField("Commands", Hidden)!.GetValue(batch)!)[0]!;
        object part = command.GetType().GetField("Part", Hidden)!.GetValue(command)!;
        Check(ReferenceEquals(batch.GetType().GetField("Texture", Hidden)!.GetValue(batch), null)
            && part.ToString() == "All", "dotted sprite batch binds the solid texture and includes the main body");
        using var mesh = new VertexHelper();
        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        Method(typeof(RainLayer), "DrawDropCore").Invoke(layer, new object[] { mesh, drop, true, part });
        Check(mesh.currentVertCount == 12, "dotted sprite emits three visible solid dots");
        UIVertex end = default, next = default;
        mesh.PopulateUIVertex(ref end, 2);
        mesh.PopulateUIVertex(ref next, 4);
        Check(end.position.y == 10f && next.position.y == 15f && end.color.r == 255 && end.color.g == 0,
            "dotted fallback preserves the gap and body color");
    }

    private static void InFlightRainPress()
    {
        var data = new ProfileData { RainWidthRow1 = 50f, RainHeightRow1 = 120f, RainSpeedRow1 = 60f, RainFadeDuration = 1f };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        Type systemType = typeof(RainSystem);
        Method(systemType, "SyncCachedSpeeds").Invoke(system, null);
        var spawn = Method(systemType, "ConfigureNormalRainPress").CreateDelegate<Action<RawRain, FmNode, int, Color, float, bool>>(system);
        var step = Method(systemType, "UpdateRainDropMotion").CreateDelegate<RainMotion>(system);
        var release = Method(systemType, "ReleaseNormalRainDrop").CreateDelegate<Action<RawRain, float, bool>>();
        var node = new FmNode
        {
            UseRainPressParams = true, RainWidthPressed = 90f, RainHeightPressed = 200f, RainSpeedPressed = 120f,
            RainWidthDurPress = 1000f, RainHeightDurPress = 1000f, RainSpeedDurPress = 1000f,
            RainWidthDurRelease = 1000f, RainHeightDurRelease = 1000f, RainSpeedDurRelease = 1000f,
            RainHeightEasePress = "ease-in-quad", RainWidthEaseRelease = "ease-in-quad",
            UseCustomRainColor = true, UseRainColorPressed = true, RainColorDurPress = 1000f, RainColorDurRelease = 1000f,
            RainColorBottom = new[] { 1f, 0f, 0f, 1f }, RainColorBottomPressed = new[] { 0f, 0f, 1f, 1f },
            RainColorTop = new[] { 0f, 1f, 0f, 1f }, RainColorTopPressed = new[] { 1f, 1f, 1f, 1f },
            UseRainSpriteTransform = true, RainSpriteDurPress = 1000f, RainSpriteDurRelease = 1000f,
            RainSpriteScale = 1f, RainSpriteScalePressed = 2f, RainSpriteOffsetXPressed = 80f,
            RainSpriteOffsetYPressed = -40f, RainSpriteRotationPressed = 60f,
        };
        var rain = new RawRain(0) { growing = true, NodeWidth = 50f };
        spawn(rain, node, 0, Color.white, 100f, true);
        Check(step(rain, node, 0, Color.white, 100f, 100f, out float height)
            && rain.FinalSize == new Vector2(50f, 20f) && height == 120f,
            "ordinary rain starts from inherited row width, height and speed");
        Check(step(rain, node, 0, Color.white, 100.5f, 100f, out height)
            && rain.FinalSize == new Vector2(70f, 50f) && height == 140f,
            "the same growing drop changes width, height and speed with its channel curves");
        Check(rain.mainColor == new Color(.5f, 0f, .5f, 1f) && rain.ColorTop == new Color(.5f, 1f, .5f, 1f)
            && rain.spriteScale == 1.5f && rain.spriteOffsetX == 40f && rain.spriteOffsetY == -20f && rain.spriteRotation == 30f,
            "both color stops and the complete sprite transform animate on the in-flight drop");

        release(rain, 100.5f, false);
        Check(step(rain, node, 0, Color.white, 100.5f, 0f, out height) && rain.NodeWidth == 70f && height == 140f
            && rain.spriteScale == 1.5f, "early release starts from the achieved press value without jumping");
        var subsequent = new RawRain(0) { growing = true, NodeWidth = 50f };
        spawn(subsequent, node, 0, Color.white, 100.75f, true);
        Check(step(rain, node, 0, Color.white, 101f, 100f, out height)
            && rain.sizeDelta == new Vector2(65f, 50f) && height == 130f && rain.anchoredPosition?.y == 75f
            && rain.mainColor == new Color(.75f, 0f, .25f, 1f) && rain.ColorTop == new Color(.25f, 1f, .25f, 1f)
            && rain.spriteScale == 1.25f && rain.spriteOffsetX == 20f && rain.spriteOffsetY == -10f && rain.spriteRotation == 15f,
            "release eases all channels on the same drop, retains its length and keeps the head moving forward");
        Check(step(subsequent, node, 0, Color.white, 101f, 100f, out _) && subsequent.NodeWidth == 60f
            && rain.NodeWidth == 65f && !rain.growing && subsequent.growing,
            "a new press animates its new drop while the previous trail continues its own release");
        Check(step(rain, node, 0, Color.white, 101.5f, 100f, out height)
            && rain.sizeDelta == new Vector2(50f, 50f) && height == 120f && rain.spriteScale == 1f
            && rain.mainColor == Color.red && rain.ColorTop == Color.green && rain.alpha == 1f && !rain.fadingOut,
            "release settles at idle and respects disabled release fade");
        Check(!step(rain, node, 0, Color.white, 102.5f, 1000f, out _), "released animated rain still retires past the track end");

        var instantNode = new FmNode { UseRainPressParams = true, RainWidthPressed = 90f, RainHeightPressed = 200f, RainSpeedPressed = 120f };
        var instant = new RawRain(0) { growing = true, NodeWidth = 50f };
        spawn(instant, instantNode, 0, Color.white, 100f, false);
        Check(step(instant, instantNode, 0, Color.white, 100f, 100f, out height)
            && instant.FinalSize == new Vector2(90f, 40f) && height == 200f,
            "legacy zero-duration channels start instantly at their pressed values");
        release(instant, 100.25f, true);
        Method(systemType, "UpdateFade").Invoke(system, new object?[] { instant, .5f, null, 0 });
        Check(step(instant, instantNode, 0, Color.white, 100.75f, 100f, out height)
            && instant.sizeDelta == new Vector2(90f, 40f) && height == 200f && instant.fadingOut && instant.alpha == .25f,
            "zero-duration snapshots keep their geometry and an enabled release fade stays independent");
        instantNode.RainWidthDurRelease = 1000f;
        var releaseOnly = new RawRain(0) { growing = true, NodeWidth = 50f };
        spawn(releaseOnly, instantNode, 0, Color.white, 110f, false);
        Check(step(releaseOnly, instantNode, 0, Color.white, 110f, 100f, out _) && releaseOnly.NodeWidth == 90f,
            "a release-only channel still snaps to pressed at birth");
        release(releaseOnly, 110.25f, false);
        Check(step(releaseOnly, instantNode, 0, Color.white, 110.75f, 100f, out _) && releaseOnly.NodeWidth == 70f,
            "a positive release duration animates even when the press duration is zero");

        var ghost = new RawRain(0) { isGhost = true, growing = true, NodeWidth = 10f, NodeHeight = 100f, NodeSpeed = 60f };
        Check(step(ghost, node, 0, Color.red, 100.5f, 100f, out height)
            && ghost.FinalSize == new Vector2(10f, 20f) && height == 100f && ghost.mainColor == Color.white && ghost.spriteScale == 1f,
            "ghost motion and appearance ignore the ordinary rain channel overrides");

        for (int i = 0; i < 64; i++) step(subsequent, node, 0, Color.white, 101f, 1f, out _);
        long allocated = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 1024; i++) step(subsequent, node, 0, Color.white, 101f, 1f, out _);
        Check(GC.GetAllocatedBytesForCurrentThread() == allocated, "animated geometry, color and sprite transform allocate no managed memory during motion updates");

        bool Calls(MethodInfo caller, string name) => EditorReviewInstructions(caller).Any(i => i.member?.Name == name);
        Check(Calls(Method(systemType, "CreateRainDropForKey"), "ConfigureNormalRainPress")
            && Calls(Method(systemType, "UpdateSingleRainDrop"), "UpdateRainDropMotion")
            && Calls(systemType.GetMethod("ReleaseRainEffect")!, "ReleaseNormalRainDrop"),
            "real spawn, per-frame update and release reach the tested rain logic (IL only)");
        Check(!Calls(systemType.GetMethod("TriggerGhostRain")!, "rainPressEdgeTime")
            && !Calls(systemType.GetMethod("ReleaseGhostRain")!, "rainReleaseEdgeTime")
            && !Calls(Method(systemType, "ApplyNormalRainPress"), "GetOrCreateRainSprite")
            && !Calls(Method(systemType, "UpdateRainDropMotion"), "ApplyRainSpriteList"),
            "ghost edges leave ordinary timings alone and live rain never reloads its sprite (IL only)");
    }

    private static void GhostRainBackBudget()
    {
        var data = new ProfileData { RainEntryFadePx = 20f, EnablePressAnimation = true, EnablePressAnimationOnRain = true };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        Type systemType = typeof(RainSystem);
        var ceiling = Method(systemType, "RainPressScaleCeiling").CreateDelegate<Func<FmNode?, float>>(system);
        foreach (float target in new[] { .5f, 2f })
        {
            data.PressAnimationScale = target;
            data.PressAnimationEasing = "linear";
            Check(ceiling(null) == Math.Max(1f, target), "linear rain scale budget stays at the larger endpoint");
            foreach (string curve in new[] { "ease-in-back", "ease-out-back", "ease-in-out-back" })
            {
                data.PressAnimationEasing = curve;
                float reached = 1;
                for (int i = 0; i <= 1024; i++)
                {
                    float weight = KvEasing.Ease(curve, i / 1024f);
                    reached = Math.Max(reached, Mathf.LerpUnclamped(1f, target, weight));
                    reached = Math.Max(reached, Mathf.LerpUnclamped(target, 1f, weight));
                }
                Check(reached > Math.Max(1f, target) && ceiling(null) >= reached,
                    $"ghost budget covers both Back edges: {curve}, scale={target}");
            }
        }
        var node = new FmNode { PressAnimEnabled = true, UseCustomPressAnim = true, PressAnimScale = .5f,
            UseCustomPressEasing = true, PressAnimEasing = "linear" };
        Type ghostType = typeof(GhostRainLayer);
        var ghost = (GhostRainLayer)RuntimeHelpers.GetUninitializedObject(ghostType);
        Type budgetType = ghostType.GetNestedType("TileBudget", BindingFlags.NonPublic)!;
        object budget = Activator.CreateInstance(budgetType, new object[] { Vector4.one, 10f, 10f, false })!;
        ghostType.GetField("tileBudget", Hidden)!.SetValue(ghost, budget);
        systemType.GetField("GhostLayer", Hidden)!.SetValue(system, ghost);
        var drop = new RawRain(0) { isGhost = true, NodeWidth = 50f, NodeHeight = 100f };
        var cost = Method(systemType, "GhostEntryVertexCost").CreateDelegate<Func<RawRain, FmNode, int>>(system);
        int linear = cost(drop, node);
        node.PressAnimEasing = "ease-in-out-back";
        Check(cost(drop, node) > linear, "Back easing increases the tiled ghost admission cost across a tile boundary");

        var layer = (RainLayer)RuntimeHelpers.GetUninitializedObject(typeof(RainLayer));
        typeof(RainLayer).GetField("rainScales", Hidden)!.SetValue(layer, new[] { 0f, 1f });
        layer.SetKeyScale(0, -.2f);
        layer.SetKeyScale(1, float.PositiveInfinity);
        Check(layer.GetKeyScale(0) == 0f && layer.GetKeyScale(1) == 1f,
            "shared normal/ghost rain scale rejects negative and non-finite animation output");
    }
}
