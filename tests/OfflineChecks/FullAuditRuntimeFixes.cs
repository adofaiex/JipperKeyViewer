using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Xml;
using JipperKeyViewer;
using JipperKeyViewer.KeyViewer;
using JipperKeyViewer.KeyViewer.Settings;
using Newtonsoft.Json.Linq;
using UnityEngine;

internal static partial class Program
{
    private delegate bool RecordFixedPress(ProfileData data, int slot, out int count);

    private static void AuditInputAndDmNote()
    {
        Type viewer = typeof(KeyViewer);
        var record = Method(viewer, "RecordFixedPressCount").CreateDelegate<RecordFixedPress>();
        var profile = new ProfileData { Count = new[] { 37 }, KeyViewerStyle = KeyviewerStyle.Full108 };
        Check(!record(profile, 0, out _) && profile.Count[0] == 37 && profile.TotalCount == 1,
            "108K presses count toward the global Total without touching the fixed-layout slot");
        profile.KeyViewerStyle = KeyviewerStyle.Key16;
        Check(record(profile, 0, out int count) && profile.Count[0] == 38 && count == 38 && profile.TotalCount == 2,
            "fixed-layout presses still update their own persistent counter");
        Check(AuditCalls(viewer, "ProcessKeyGroup", "RecordFixedPressCount"), "the game input loop uses shared count isolation");
        Check(AuditCalls(viewer, "ApplyCustomKeyEdge", "ApplyCustomKeyPressVisuals")
            && AuditCalls(viewer, "ApplyCustomKeyPressVisuals", "UpdateCustomKeyLabel")
            && !EditorReviewInstructions(Method(viewer, "UpdateCustomKeyLabel")).Any(i => i.member?.Name == "value"),
            "pressed text changes leave the per-key KPS value untouched");

        const string css = "[data-state='inactive'] { --key-bg:#0000ff; --key-border:3px solid #00ffff;"
            + " --key-radius:10px; color:#0000ff; font-size:25px; font-weight:700; transform:scale(0.8); }"
            + " [data-state='active'] { background-color:#00ff00 !important; color:#00ff00 !important; }"
            + " .counter[data-counter-state='inactive'] { --counter-color:#ffff00; font-size:26px; font-weight:700; }"
            + " .counter[data-counter-state='active'] { color:#00ffff !important; }";
        var nodes = JArray.Parse("""
            [
                {"x":0,"y":0,"useInlineStyles":true,"backgroundColor":"#ff0000","activeBackgroundColor":null,
                 "fontColor":"rgba(255,0,0,0.5)","fontSize":null,"fontWeight":400,
                 "borderRadius":0,"borderWidth":0,"quartzPressScale":1,
                 "position":{"fontSize":0},
                 "counter":{"fontSize":0,"fontWeight":400,"fill":{"idle":"#ff00ff","active":null}}},
                {"x":60,"y":0,"backgroundColor":null,"fontColor":"unreadable"},
                {"x":120,"y":0,"useInlineStyles":true,"backgroundGradient":{"top":"#ff0000","bottom":"#ffffff"},
                 "noteColor":{"type":"gradient","top":"#ff0000","bottom":"#0000ff"}},
                {"x":180,"y":0},
                {"x":240,"y":0},
                {"x":300,"y":0}
            ]
            """);
        var preset = new JObject
        {
            ["keyPositions"] = new JObject { ["test"] = nodes },
            ["keys"] = new JObject { ["test"] = new JArray("7", "8", "9", "08", "21", "NUMPAD 9") },
            ["useCustomCSS"] = true,
            ["customCSS"] = new JObject { ["content"] = css },
        };
        object?[] args = { preset.ToString(), null, null, null };
        Check(Method(viewer, "TryParseDmNoteJson").Invoke(null, args) is true, $"DmNote preset parsed: {args[2]}");
        var imported = (List<FmNode>)args[1]!.GetType().GetField("Nodes")!.GetValue(args[1])!;
        Check(imported.Select(n => n.KeyBind).SequenceEqual(new[] { "Alpha7", "Alpha8", "Alpha9", "Backspace", "RightAlt", "Keypad9" }),
            "DmNote keeps number-row labels, virtual-key codes and keypad labels distinct");
        FmNode explicitNode = imported[0];
        static string Channels(float[]? c) => c == null ? "null" : string.Join(",", c);
        Check(explicitNode.Bg[0] == 1f && explicitNode.BgPressed[1] == 1f
            && explicitNode.TextColor[0] == 1f && explicitNode.TextColor[3] == 0.5f
            && explicitNode.TextColorPressed[1] == 1f && explicitNode.TextOpacity == 1f,
            "Inline JSON wins against normal CSS; important rendered colours win in the pressed state. "
            + $"Background={Channels(explicitNode.Bg)}/{Channels(explicitNode.BgPressed)}, "
            + $"text={Channels(explicitNode.TextColor)}/{Channels(explicitNode.TextColorPressed)}, opacity={explicitNode.TextOpacity}");
        Check(explicitNode.BorderThickness == 0f && explicitNode.Outline[3] == 0f && explicitNode.OutlinePressed[3] == 0f
            && explicitNode.CornerRadius == 0f && explicitNode.FontSize == 0f
            && explicitNode.UseCustomPressAnim && explicitNode.PressAnimScale == 1f && explicitNode.FontStyleFlags == 0,
            "explicit zero sizes, normal weight and neutral scale override the theme");
        Check(explicitNode.CountFontSize == 0f && explicitNode.CountFontStyleFlags == 0
            && explicitNode.CountTextColor[0] == 1f && explicitNode.CountTextColor[1] == 1f && explicitNode.CountTextColor[2] == 0f
            && explicitNode.CountTextColorPressed[1] == 1f && explicitNode.CountTextColorPressed[2] == 1f,
            "Inline counter typography and CSS-controlled normal/pressed counter ink remain independent");
        Check(imported[1].Bg[2] == 1f && imported[1].TextColor[2] == 1f && imported[1].FontSize == 25f,
            "null or unreadable JSON properties fall back to the CSS theme");
        Check(imported[2].UseBackgroundGradient && imported[2].BackgroundGradientTop[0] == 1f
            && imported[2].UseCustomRainColor && imported[2].RainColorTop[0] == 1f && imported[2].RainColorBottom[2] == 1f,
            "explicit JSON gradients remain active alongside stylesheet colors");
    }

    private static void ImageKeyTiming()
    {
        var assembly = typeof(KeyViewer).Assembly;
        var clipType = assembly.GetType("JipperKeyViewer.KeyViewer.Util.KvImageClip", true)!;
        var playback = assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.KvImagePlayback", true)!;
        object clip = Activator.CreateInstance(clipType, Hidden, null,
            new object[] { new[] { 120, 360, 540 }, 64, 64, 49152L }, null)!;
        var frame = Method(clipType, "FrameIndex").CreateDelegate<Func<long, int>>(clip);
        Check(new long[] { 0, 119, 120, 359, 360, 539, 540, 1080 }.Select(frame).SequenceEqual(new[] { 0, 0, 1, 1, 2, 2, 0, 0 }),
            "GIF timing observes individual delays and loops on the exact cycle boundary");
        object player = Activator.CreateInstance(playback, Hidden, null, new[] { clip, clip, clip, clip }, null)!;
        var sample = Method(playback, "Sample");
        string Phase(bool down, long now)
        {
            sample.Invoke(player, new object?[] { down, now, null, null, null });
            return playback.GetProperty("Phase", Hidden)!.GetValue(player)!.ToString()!;
        }
        Check(Phase(false, 0) == "Idle" && Phase(true, 1) == "Press" && Phase(true, 541) == "Hold"
            && Phase(false, 550) == "Release" && Phase(false, 1090) == "Idle", "one-shot edges return to the correct loop");
        Check(Phase(true, 1100) == "Press" && Phase(false, 1101) == "Release" && Phase(true, 1102) == "Press"
            && Phase(true, 1641) == "Press" && Phase(true, 1642) == "Hold", "a rapid re-press interrupts release and restarts its own clock");
        Method(playback, "Reset").Invoke(player, new object[] { true, 2000L });
        Check(Phase(true, 2000) == "Hold", "rebuilding with an already held key skips the press transition");
    }

    private static void SvgImageTiming()
    {
        var assembly = typeof(KeyViewer).Assembly;
        var animation = assembly.GetType("JipperKeyViewer.KeyViewer.Util.KvSvgAnimation", true)!;
        var framePlan = assembly.GetType("JipperKeyViewer.KeyViewer.Util.KvSvgFramePlan", true)!;
        var clipType = assembly.GetType("JipperKeyViewer.KeyViewer.Util.KvImageClip", true)!;
        var svg = assembly.GetType("JipperKeyViewer.KeyViewer.Util.KvSvg", true)!;
        Check(EditorReviewInstructions(Method(svg, "Decode")).Any(i => i.member is ConstructorInfo && i.member.DeclaringType == framePlan)
            && AuditCalls(svg, "Decode", "get_SampleTimes"), "SVG decoding rasterizes the same frame plan used for playback");
        var apply = Method(animation, "ApplyFrame");
        var timelineBounds = Method(svg, "TimelineBounds");
        (int Duration, Func<int, string> Sample, int[] Samples, Func<long, int> Frame) Timeline(string content)
        {
            var doc = new XmlDocument();
            doc.LoadXml("<rect x='2' y='3'>" + content + "</rect>");
            var rect = doc.DocumentElement!;
            var tracks = Array.CreateInstance(animation, rect.ChildNodes.Count);
            for (int i = 0; i < tracks.Length; i++)
            {
                var track = Activator.CreateInstance(animation, Hidden, null, new object[] { rect.ChildNodes[i]! }, null)!;
                tracks.SetValue(track, i);
            }
            string Sample(int elapsed)
            {
                apply.Invoke(null, new object[] { tracks, elapsed });
                return rect.GetAttribute("x");
            }
            var (duration, loopStart) = ((int, int))timelineBounds.Invoke(null, new object[] { tracks })!;
            var plan = Activator.CreateInstance(framePlan, Hidden, null, new object[] { tracks, duration, loopStart }, null)!;
            var clip = Activator.CreateInstance(clipType, Hidden, null, new object[] { plan, 64, 64, 2_000_000L }, null)!;
            var samples = (int[])framePlan.GetProperty("SampleTimes", Hidden)!.GetValue(plan)!;
            var frame = Method(clipType, "FrameIndex").CreateDelegate<Func<long, int>>(clip);
            return ((int)clipType.GetProperty("Duration", Hidden)!.GetValue(clip)!, Sample, samples, frame);
        }

        var blink = Timeline("<animate attributeName='x' values='0;1' calcMode='discrete' dur='1s' repeatCount='indefinite'/>");
        Check(blink.Sample(499) == "0" && blink.Sample(500) == "1" && blink.Sample(1000) == "0",
            "discrete SVG values each occupy one equal time interval");
        var steps = Timeline("<animate attributeName='x' values='0;4;9' calcMode='discrete' keyTimes='0;0.2;0.8' dur='1s'/>");
        Check(steps.Sample(200) == "4" && steps.Sample(800) == "9" && steps.Sample(1000) == "2",
            "a discrete track accepts a last key time below one and restores its base value");
        var oddStep = Timeline("<animate attributeName='x' values='0;100' calcMode='discrete' dur='65ms' repeatCount='121'/>");
        string OddAt(long time) => oddStep.Sample(oddStep.Samples[oddStep.Frame(time)]);
        Check(oddStep.Duration == 7865 && oddStep.Samples.SequenceEqual(new[] { 0, 33 })
            && OddAt(32) == "0" && OddAt(33) == "100" && OddAt(64) == "100" && OddAt(65) == "0"
            && OddAt(7832) == "0" && OddAt(7833) == "100",
            "a 65 ms repeated discrete SVG switches at the first whole millisecond in the new state");
        var brief = Timeline("<animate attributeName='x' values='4;54;104' calcMode='discrete' keyTimes='0;0.2;0.21' dur='100ms' repeatCount='121'/>");
        string BriefAt(long time) => brief.Sample(brief.Samples[brief.Frame(time)]);
        Check(brief.Samples.SequenceEqual(new[] { 0, 20, 21 }) && brief.Sample(20) == "54"
            && BriefAt(19) == "4" && BriefAt(20) == "54" && BriefAt(21) == "104" && BriefAt(12020) == "54",
            "SVG rasterization and discrete sampling share exact integer times for a 1 ms state");
        var fractionalBoundary = Timeline("<animate attributeName='x' values='0;1' calcMode='discrete' keyTimes='0;0.14' dur='100ms'/>");
        Check(fractionalBoundary.Samples.SequenceEqual(new[] { 0, 14 })
            && fractionalBoundary.Sample(13) == "0" && fractionalBoundary.Sample(14) == "1",
            "decimal key times on integer boundaries do not round up by an extra millisecond");
        var repeatedKeys = Timeline("<animate attributeName='x' values='"
            + string.Join(";", Enumerable.Range(0, 121).Select(i => i == 1 ? "1" : "0"))
            + "' calcMode='discrete' dur='121ms' repeatCount='121'/>");
        Check(repeatedKeys.Samples.SequenceEqual(new[] { 0, 1, 2 })
            && repeatedKeys.Sample(repeatedKeys.Samples[repeatedKeys.Frame(1)]) == "1"
            && repeatedKeys.Sample(repeatedKeys.Samples[repeatedKeys.Frame(repeatedKeys.Duration - 120)]) == "1",
            "repeated equal discrete keys share a rendered state and preserve a 1 ms pulse within the frame cap");
        var alternating = Timeline("<animate attributeName='x' values='"
            + string.Join(";", Enumerable.Range(0, 121).Select(i => i % 2))
            + "' calcMode='discrete' dur='121ms' repeatCount='121'/>");
        Check(alternating.Duration == 14641 && alternating.Samples.Length == 120
            && alternating.Samples.Select(alternating.Sample).Distinct().Count() == 2
            && alternating.Frame(0) != alternating.Frame(1) && alternating.Frame(1) == alternating.Frame(122),
            "a discrete period just over the frame cap uses its budget and retains both alternating states");
        var pulse = Timeline("<animate attributeName='x' values='0;1;0' calcMode='discrete' keyTimes='0;0.513;0.514' begin='10s' dur='1s'/>"
            + "<animate attributeName='y' from='0' to='10' dur='60s'/>");
        string PulseAt(long time) => pulse.Sample(pulse.Samples[pulse.Frame(time)]);
        Check(pulse.Samples.Length == 120 && pulse.Samples.Contains(10513) && pulse.Samples.Contains(10514)
            && PulseAt(10512) == "0" && PulseAt(10513) == "1" && PulseAt(10514) == "0" && PulseAt(11000) == "2",
            "the frame cap preserves a 1 ms discrete change alongside a long continuous animation");
        var coalesced = Timeline("<animate attributeName='x' values='0;1;2;3' calcMode='discrete' keyTimes='0;0.25;0.4;1' dur='2ms' fill='freeze'/>"
            + "<animate attributeName='y' from='0' to='1' dur='3ms'/>");
        Check(coalesced.Samples.SequenceEqual(new[] { 0, 1, 2 })
            && coalesced.Sample(coalesced.Samples[coalesced.Frame(0)]) == "0"
            && coalesced.Sample(coalesced.Samples[coalesced.Frame(1)]) == "2"
            && coalesced.Sample(coalesced.Samples[coalesced.Frame(2)]) == "3",
            "discrete steps sharing one millisecond coalesce and a frozen final key is sampled at the track end");
        var segments = Timeline("<animate attributeName='x' from='0' to='50' dur='1s'/>" +
            "<animate attributeName='x' from='50' to='100' begin='1s' dur='1s'/>");
        Check(segments.Sample(500) == "25" && segments.Sample(1500) == "75" && segments.Sample(2000) == "2",
            "a delayed SVG animation does not overwrite the current segment");
        var twice = Timeline("<animate attributeName='x' from='0' to='100' dur='600ms' repeatCount='2' fill='freeze'/>");
        Check(twice.Duration == 1200 && twice.Sample(600) == "0" && twice.Sample(900) == "50" && twice.Sample(1200) == "100",
            "finite SVG transitions retain all repeats and freeze at the last value");

        var repeated = Timeline("<animate attributeName='x' from='0' to='100' dur='1s' repeatCount='120'/>");
        Check(repeated.Duration == 120000 && repeated.Samples.Length == 30
            && repeated.Samples.Select(repeated.Sample).Distinct().Count() == 30,
            "a 120-repeat SVG keeps its real duration and rasterizes 30 distinct phases of the reused period");
        Check(repeated.Frame(500) != repeated.Frame(0) && repeated.Frame(500) == repeated.Frame(119500)
            && repeated.Frame(119999) == repeated.Frame(999) && repeated.Frame(120000) == 0,
            "the image clip reuses the same SVG frames in every repeat and wraps at the full duration");
        Check(repeated.Samples.Select((time, index) => repeated.Frame(time) == index).All(match => match),
            "each baked SVG sample belongs to the playback frame interval it represents");

        var still = Timeline("");
        Check(still.Duration == 100 && still.Samples.SequenceEqual(new[] { 0 }) && still.Frame(900) == 0,
            "unanimated SVG keeps its one-frame, 100 ms transition");

        var mixed = Timeline("<animate attributeName='x' from='0' to='100' begin='100ms' dur='1s' repeatCount='120.5' fill='freeze'/>"
            + "<animate attributeName='y' from='0' to='10' begin='1.1s' dur='500ms' repeatCount='indefinite'/>"
            + "<animate attributeName='y' from='0' to='10' begin='1s' dur='1s' repeatCount='121'/>");
        string MixedAt(long t) => mixed.Sample(mixed.Samples[mixed.Frame(t)]);
        Check(mixed.Duration == 122500 && mixed.Samples.Length <= 120 && MixedAt(99) == "2" && MixedAt(100) == "0"
            && MixedAt(120600) == "50" && MixedAt(121999) == "50" && MixedAt(122500) == "50",
            "SVG frame lookup respects the delayed start and the frozen fractional end across overlapping tracks");

        var loop = Timeline("<animate attributeName='x' values='0;1' calcMode='discrete' dur='1s' begin='100ms' repeatCount='indefinite'/>"
            + "<animate attributeName='y' values='0;10' calcMode='discrete' dur='1.5s' repeatCount='indefinite'/>");
        Check(loop.Duration == 3100 && loop.Frame(0) != loop.Frame(3100) && loop.Frame(100) == loop.Frame(3100)
            && loop.Frame(1600) != loop.Frame(100) && loop.Frame(100) == loop.Frame(3000000100L),
            "SVG playback preserves the one-off opening and the full shared cycle of two indefinite tracks");

        var composite = Timeline("<animate attributeName='x' from='0' to='100' dur='1s' repeatCount='120'/>"
            + "<animate attributeName='y' from='0' to='10' dur='1.5s' repeatCount='80'/>");
        Check(composite.Duration == 120000 && composite.Samples.Length == 90 && composite.Frame(500) == composite.Frame(3500)
            && composite.Frame(500) != composite.Frame(1500), "overlapping tracks reuse the full composite period");

        var sparse = Timeline("<animate attributeName='x' from='0' to='100' dur='100ms' repeatCount='120'/>"
            + "<animate attributeName='y' from='0' to='10' dur='12s'/>");
        Check(sparse.Duration == 12000 && sparse.Samples.Length == 120
            && sparse.Samples.Select(sparse.Sample).Distinct().Count() > 2,
            "a mixed track that cannot fit a short cycle avoids locking to a single sampled phase");
    }

    private static void AuditRuntimeRendering()
    {
        ImageKeyTiming();
        SvgImageTiming();
        Type viewerType = typeof(KeyViewer);
        var show = Method(viewerType, "ResolveStatTextVisibility")
            .CreateDelegate<Func<FmNode?, bool, bool, (bool, bool)>>();
        var node = new FmNode { HideLabel = true, CountShowWhilePressed = false };
        Check(show(node, true, false) == (false, true) && show(node, true, true) == (false, false),
            "FreeMake value-only statistics keep the value visible until its own pressed visibility hides it");
        node.HideLabel = false;
        node.HideCount = true;
        Check(show(node, false, false) == (true, false) && show(null, false, true) == (true, true),
            "FreeMake refresh honors hidden counts and fixed panels keep both text roles");
        Check(AuditCalls(viewerType, "SetKpsTotalDisplay", "ResolveStatTextVisibility")
            && AuditCalls(viewerType, "ProcessCustomKeysInUpdate", "RefreshCustomStatKey"),
            "both stat number changes and bound-key edges refresh visibility");
        Check(AuditCalls(viewerType, "ApplyCustomKeyColors", "ApplyCustomBoxRotation")
            && AuditCalls(viewerType, "ApplyCustomSpecialColors", "ApplyCustomBoxRotation")
            && AuditCalls(viewerType, "ProcessCustomKeysInUpdate", "ApplyCustomKeyPressVisuals"),
            "normal and stat boxes apply pressed rotation from their actual visual updates");
        Check(AuditCalls(viewerType, "ApplyCustomKeyPressVisuals", "ApplyCustomKeyImage")
            && AuditCalls(viewerType, "UpdateCustomVideoFallbacks", "ApplyCustomKeyImage")
            && EditorReviewInstructions(Method(viewerType, "ResolveCustomKeyImage"))
                .Any(i => i.member?.Name == "CustomTexNormal"),
            "image press and video-error paths share the normal-image fallback");

        var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(viewerType);
        MethodInfo poseSample = Method(viewerType, "SampleOverlayPressPose");
        Type poseType = poseSample.ReturnType;
        object rest = poseType.GetProperty("Rest")!.GetValue(null)!;
        viewerType.GetField("overlayPressFrom", Hidden)!.SetValue(viewer, rest);
        viewerType.GetField("overlayPressPose", Hidden)!.SetValue(viewer, rest);
        var data = new ProfileData
        {
            OverlayPressOffsetX = 100f, OverlayPressScaleX = 2f, OverlayPressRotationZ = 60f,
            OverlayPressDurationMs = 1000f, OverlayReleaseDurationMs = 1000f,
            OverlayPressEasing = "linear", OverlayReleaseEasing = "linear",
        };
        (float Offset, float Scale, float Angle) Sample(bool pressed, float now)
        {
            object pose = poseSample.Invoke(viewer, new object[] { data, pressed, now })!;
            return (((Vector2)poseType.GetField("Offset")!.GetValue(pose)!).x,
                ((Vector2)poseType.GetField("Scale")!.GetValue(pose)!).x,
                ((Vector3)poseType.GetField("Rotation")!.GetValue(pose)!).z);
        }
        Check(Sample(true, 0f) == (0f, 1f, 0f) && Sample(true, 0.5f) == (50f, 1.5f, 30f),
            "overlay transitions from rest toward its configured press pose");
        Check(Sample(false, 0.5f) == (50f, 1.5f, 30f) && Sample(false, 1f) == (25f, 1.25f, 15f),
            "release starts at the visible partial press pose and uses the release duration");
        Check(Sample(true, 1f) == (25f, 1.25f, 15f) && Sample(true, 2f) == (100f, 2f, 60f)
            && Sample(false, 2f) == (100f, 2f, 60f) && Sample(false, 3f) == (0f, 1f, 0f),
            "repressing mid-release is continuous and completed release returns to rest");

        MethodInfo scaleIterator = viewerType.GetNestedTypes(BindingFlags.NonPublic)
            .Single(t => t.Name.StartsWith("<AnimateKeyScale>"))
            .GetMethod("MoveNext", Hidden)!;
        var easing = viewerType.Assembly.GetType("JipperKeyViewer.KeyViewer.Util.KvEasing")!.GetMethod("Ease")!;
        float back = (float)easing.Invoke(null, new object[] { "ease-out-back", 0.6f })!;
        Check(EditorReviewInstructions(scaleIterator).Any(i => i.member?.Name == "LerpUnclamped")
            && Mathf.LerpUnclamped(1f, 0.8f, back) < 0.8f, "per-key animation retains Back overshoot in production");

        Type video = viewerType.Assembly.GetType("JipperKeyViewer.KeyViewer.Rendering.KvVideoTextureManager", true)!;
        var begin = video.GetMethod("BeginBuild")!.CreateDelegate<Action<ProfileData>>();
        var release = video.GetMethod("ReleaseAll")!.CreateDelegate<Action>();
        FieldInfo budget = video.GetField("liveTextureBytes", Hidden)!;
        release();
        try
        {
            begin(data);
            budget.SetValue(null, 256L * 1024 * 1024);
            begin(data);
            Check((long)budget.GetValue(null)! != 0L, "same-profile rebuild still retains its video players and budget");
            begin(new ProfileData());
            Check((long)budget.GetValue(null)! == 0L && AuditCalls(viewerType, "InitializeCustomLayout", "BeginBuild"),
                "the first build of a switched profile starts with a reclaimed video budget");
        }
        finally { release(); }
    }

    private static void AuditHostShutdown()
    {
        var directory = Directory.CreateTempSubdirectory("jkv-host-shutdown-");
        var loader = typeof(Loader).GetProperty(nameof(Loader.Instance))!;
        var previousLoader = Loader.Instance;
        var previousViewer = KeyViewer.instance;
        var previousSettings = KeyViewer.Settings;
        Type viewerType = typeof(KeyViewer);
        try
        {
            var viewer = (KeyViewer)RuntimeHelpers.GetUninitializedObject(viewerType);
            var data = new ProfileData();
            KeyViewer.instance = viewer;
            KeyViewer.Settings = new KeyViewerSettings { CurrentProfile = "Audit", ProfileNames = new[] { "Audit" }, Data = data };
            viewerType.GetProperty("ComponentInitialized", Hidden)!.SetValue(viewer, true);
            string owner = Directory.CreateDirectory(Path.Combine(directory.FullName, "active")).FullName;
            string fallback = Directory.CreateDirectory(Path.Combine(directory.FullName, "later")).FullName;
            loader.SetValue(null, new OfflineLoader(owner));
            data.Count[0] = 29;
            Method(viewerType, "PrepareForHostDestroy").Invoke(viewer, null);
            string path = Path.Combine(owner, "config", "profiles", "Audit.json");
            using var saved = JsonDocument.Parse(File.ReadAllText(path));
            Check(saved.RootElement.GetProperty("Count")[0].GetInt32() == 29,
                "host teardown flushes the current count to the active loader before destruction");
            loader.SetValue(null, new OfflineLoader(fallback));
            data.Count[0] = 41;
            viewer.SaveSettings();
            Check(!Directory.Exists(Path.Combine(fallback, "config"))
                && AuditCalls(typeof(JipperKeyViewer.Main), "DisableKeyViewer", "PrepareForHostDestroy"),
                "host destruction callbacks cannot save under another loader's paths");
        }
        finally
        {
            KeyViewer.instance = previousViewer;
            KeyViewer.Settings = previousSettings;
            loader.SetValue(null, previousLoader);
            directory.Delete(recursive: true);
        }
    }

    private static bool AuditCalls(Type owner, string caller, string callee)
        => EditorReviewInstructions(Method(owner, caller)).Any(i => i.member is MethodBase called && called.Name == callee);
}
