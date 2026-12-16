using System.Reflection;
using System.Runtime.CompilerServices;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Rain;
using JipperKeyViewer.KeyViewer.Rendering;
using JipperKeyViewer.KeyViewer.Settings;
using UnityEngine;
using UnityEngine.UI;

internal static partial class Program
{
    private static void MasterReviewRain()
    {
        MasterReviewGhostTileBudget();
        MasterReviewRainColorsAndMotion();
        MasterReviewRainGeometry();
        MasterReviewRainMesh();
        MasterReviewRainSpritesAndDots();
    }

    private delegate void RainColors(RawRain rain, FmNode node, Color fallback, float now, out Color bottom, out Color top);

    private static void MasterReviewRainColorsAndMotion()
    {
        var data = new ProfileData { RainSpeedRow1 = 600f, RainHeightRow1 = 1000f };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        var sync = Method(typeof(RainSystem), "SyncCachedSpeeds").CreateDelegate<Action>(system);
        var motion = Method(typeof(RainSystem), "UpdateRainDropMotion").CreateDelegate<RainMotion>(system);
        var spawn = Method(typeof(RainSystem), "ConfigureNormalRainPress").CreateDelegate<Action<RawRain, FmNode, int, Color, float, bool>>(system);
        var release = Method(typeof(RainSystem), "ReleaseNormalRainDrop").CreateDelegate<Action<RawRain, float, bool>>();
        var colors = Method(typeof(RainSystem), "ResolveNormalRainColors").CreateDelegate<RainColors>();
        sync();
        var rain = new RawRain(0) { growing = true, NodeWidth = 100f };
        motion(rain, null, 0, Color.white, 0f, 50f, out _);
        release(rain, .05f, false);
        motion(rain, null, 0, Color.white, .1f, 50f, out _);
        data.RainSpeedRow1 = 150f;
        sync();
        motion(rain, null, 0, Color.white, .116f, 16f, out _);
        Check(rain.anchoredPosition?.y == 208 && rain.sizeDelta?.y == 100,
            "changing live row speed integrates only the new frame without dragging a released drop backwards");

        var node = new FmNode
        {
            UseCustomRainColor = true, UseRainColorPressed = true,
            RainColorBottom = new[] {1f, 0f, 0f, 1f}, RainColorTop = null,
            RainColorBottomPressed = new[] {0f, 0f, 1f, 1f}, RainColorTopPressed = new[] {1f, 0f, 0f, 1f},
            RainColorDurPress = 1000f, RainColorEasePress = "linear",
            UseRainPressParams = true, RainWidthPressed = 150f, RainWidthDurPress = 1000f,
            RainWidthEasePress = "ease-out-back", RainWidthDurRelease = 1000f, RainWidthEaseRelease = "linear",
            UseRainSpriteTransform = true, RainSpriteScale = 1f, RainSpriteScalePressed = 2f,
            RainSpriteOffsetXPressed = 50f, RainSpriteDurPress = 1000f, RainSpriteEasePress = "ease-out-back",
        };
        rain = new RawRain(0) { growing = true, NodeWidth = 100 };
        spawn(rain, node, 0, Color.white, 0f, true);
        motion(rain, node, 0, Color.white, .5f, 16f, out _);
        Check(rain.mainColor == new Color(.5f, 0f, .5f, 1f) && rain.ColorTop == Color.red,
            "the top color tween starts at the fixed idle top, even when it inherits the idle bottom");
        node.RainColorTopPressed = null;
        colors(rain, node, Color.white, .5f, out Color bottom, out Color top);
        Check(top == bottom, "with neither top stop supplied, both top endpoints inherit the corresponding bottom");
        motion(rain, node, 0, Color.white, .6f, 16f, out _);
        float reached = rain.NodeWidth;
        Check(Math.Abs(reached - 154.9676f) < .02f && Math.Abs(rain.spriteScale - 2.09935f) < .001f
            && Math.Abs(rain.spriteOffsetX - 54.9676f) < .02f, "Back overshoot reaches width and sprite transform before settling");
        release(rain, .6f, false);
        motion(rain, node, 0, Color.white, .6f, 0f, out _);
        Check(Math.Abs(rain.NodeWidth - reached) < .001f, "release starts at the overshoot actually reached");

        rain = new RawRain(0) { growing = true, NodeWidth = 100f };
        node.RainColorDurPress = node.RainColorDurRelease = 0f;
        spawn(rain, node, 0, Color.white, 1f, false);
        release(rain, 1.1f, false);
        motion(rain, node, 0, Color.white, 1.2f, 16f, out _);
        colors(rain, node, Color.white, 1.2f, out bottom, out top);
        Check(rain.mainColor == Color.blue && bottom == rain.mainColor && top == rain.ColorTop,
            "repainting released zero-duration rain selects the same pressed palette as its birth");
    }

    private static void MasterReviewRainGeometry()
    {
        var data = new ProfileData { RainStartYRow1 = -223, GhostRainStartYRow1 = -143, RainEntryFadePx = 40 };
        var system = new RainSystem(new KeyViewerSettings { Data = data });
        Method(typeof(RainSystem), "SyncCachedSpeeds").Invoke(system, null);
        var place = Method(typeof(RainSystem), "UpdateRectAndTrail")
            .CreateDelegate<Action<RawRain, Key, int, Vector2, float, float>>(system);
        Key key = (Key)RuntimeHelpers.GetUninitializedObject(typeof(Key));
        key.keySize = new Vector2(50, 50);
        RawRain ghost = new(0) { isGhost = true, growing = true, startY = 80, NodeWidth = 1000, NodeHeight = 100 };
        ghost.UpdateLocation(true, 1, 100, 100);
        place(ghost, key, 0, Vector2.zero, 100, 1);
        Rect full = ghost.rect;
        Check(full.yMin == 107 && full.yMax == 127 && ghost.dNear == 0 && ghost.dFar == 20,
            "a ghost starting 80px into a 100px track measures its displayed endpoints from its own entrance");
        ghost.UpdateLocation(true, 1, 100, 10000);
        place(ghost, key, 0, Vector2.zero, 100, 1);
        Check(ghost.rect == full && ghost.dNear == 0 && ghost.dFar == 20,
            "saturated ghost motion keeps the same fade distances on the same pixels");

        var layer = (GhostRainLayer)RuntimeHelpers.GetUninitializedObject(typeof(GhostRainLayer));
        Type tiles = typeof(GhostRainLayer).GetNestedType("TileBudget", BindingFlags.NonPublic)!;
        typeof(GhostRainLayer).GetField("tileBudget", Hidden)!.SetValue(layer,
            Activator.CreateInstance(tiles, new object[] { new Vector4(11, 11, 11, 11), 78f, 78f, false }));
        typeof(RainSystem).GetField("GhostLayer", Hidden)!.SetValue(system, layer);
        var cost = Method(typeof(RainSystem), "GhostEntryVertexCost").CreateDelegate<Func<RawRain, FmNode?, int>>(system);
        var admit = Method(typeof(RainSystem), "CanAdmitGhostEntryDrop").CreateDelegate<Func<RawRain, FmNode?, RawRain?, bool>>(system);
        var live = (List<RawRain>)typeof(RainSystem).GetField("ghostBudgetDrops", Hidden)!.GetValue(system)!;
        ghost = new RawRain(0) { isGhost = true, growing = true, NodeWidth = 1000, NodeHeight = 100 };
        ghost.UpdateLocation(true, 1, 100, 100);
        place(ghost, key, 0, Vector2.zero, 100, 1);
        int originalCost = cost(ghost, null);
        ghost.UpdateLocation(true, 1, 100, 10000);
        place(ghost, key, 0, Vector2.zero, 100, 1);
        for (int i = 0; i < 6; i++) live.Add(ghost);
        Check(ghost.rect.height == 100 && cost(ghost, null) == originalCost && admit(ghost, null, null),
            "six saturated tiled ghosts keep bounded visible costs and admit the seventh after another ten seconds");
        ghost.dotted = true; ghost.dotLength = 10; ghost.gapLength = 10;
        using (var tilesForOneDot = new VertexHelper())
        {
            Method(typeof(GhostRainLayer), "DrawTiledWithBorder").Invoke(null, new object[] { tilesForOneDot,
                new Rect(0, 0, 1000, 10), Color.white, 11f, 11f, 11f, 11f, 78f, 78f,
                0f, .11f, .89f, 1f, 0f, .11f, .89f, 1f });
            Check(cost(ghost, null) >= 5 * tilesForOneDot.currentVertCount * 5,
                "dotted ghost admission covers five independently tiled textured bodies and their entrance splits");
        }
        MethodInfo ghostEmitter = typeof(GhostRainLayer).GetMethod("OnPopulateMesh", Hidden, null, new[] { typeof(VertexHelper) }, null)!;
        Check(EditorReviewInstructions(ghostEmitter).Any(i => i.member?.Name == "Segment"
            && i.member.DeclaringType?.Name == "RainDotPattern"), "the actual ghost sprite pass uses the same oriented dot geometry");

        for (int direction = 0; direction < 4; direction++)
        {
            var rain = new RawRain(0) { direction = direction, growing = true, NodeWidth = 20,
                HasTrackBase = true, TrackBaseY = -223, StartOffsetY = 0 };
            rain.UpdateLocation(true, 1, 500, 50);
            place(rain, key, 0, Vector2.zero, 500, .8f);
            float NearEdge(Rect r) => direction switch { 0 => r.yMin, 1 => r.yMax, 2 => r.xMax, _ => r.xMin };
            float anchored = NearEdge(rain.rect);
            float face = direction switch { 0 => 21.6f, 1 => -21.6f, 2 => 5f, _ => 45f };
            Check(Math.Abs(anchored - face) < .001f,
                $"growth starts on the press-scaled key face, direction={direction}");
            rain.UpdateLocation(true, 1, 500, 50);
            place(rain, key, 0, Vector2.zero, 500, .8f);
            Check(Math.Abs(anchored - NearEdge(rain.rect)) < .001f,
                $"scaled growing drop stays attached to the same face throughout, direction={direction}");
            if (direction >= 2)
            {
                float centre = rain.rect.center.y;
                rain.StartOffsetY = 60;
                place(rain, key, 0, Vector2.zero, 500, .8f);
                Check(Math.Abs(rain.rect.center.y - centre - 48) < .001f,
                    $"horizontal rain honors Y offset under the same press scale, direction={direction}");
            }
        }
    }
}
