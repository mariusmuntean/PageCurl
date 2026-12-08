using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using System.Runtime.InteropServices;
using System.Text;
using PageCurl.Core;
using PageCurl.Maui;
using SkiaSharp;

namespace PageCurl.Benchmarks;

/// <summary>
/// Stopwatch microbenchmarks for geometry, rendering and interaction.
/// Not a pass/fail gate: compare two runs on the same machine.
/// </summary>
internal static class Program
{
    private static readonly Vector2 PageSize = new(1170, 1560);
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public static int Main(string[] args)
    {
        if (args.Length >= 3 && args[0] == "--compare")
        {
            var threshold = 5d;
            var symmetric = false;
            for (var i = 3; i < args.Length; i++)
            {
                if (args[i] == "--symmetric") symmetric = true;
                else if (args[i] == "--threshold" && i + 1 < args.Length) threshold = double.Parse(args[++i], Invariant);
                else return Usage();
            }

            return Compare(args[1], args[2], threshold, symmetric);
        }

        var options = BenchmarkOptions.Parse(args);
        if (options is null) return Usage();

#if DEBUG
        Console.Error.WriteLine("Benchmarks must run in Release (-c Release).");
        return 2;
#else
        var qos = PreferPerformanceCores();
        var loadBefore = LoadAverage();
        var scenarios = Scenarios()
            .Where(scenario => options.Filter is null || scenario.Name.Contains(options.Filter, StringComparison.OrdinalIgnoreCase))
            .ToList();
        List<Result> results;
        try
        {
            results = Measure(scenarios, options);
        }
        finally
        {
            foreach (var scenario in scenarios) scenario.Dispose();
        }

        foreach (var result in results)
        {
            Console.WriteLine(
                $"{result.Name,-28} median={Us(result.Median)} p95={Us(result.P95)} alloc={result.AllocatedBytesPerOp,6:F0} B/op {result.Detail}");
        }

        Console.WriteLine($"Thread QoS: {qos}");
        var report = Report(results, loadBefore, LoadAverage(), options);
        if (options.MarkdownPath is not null)
        {
            File.WriteAllText(options.MarkdownPath, report);
            Console.WriteLine($"Wrote {options.MarkdownPath}");
        }

        return 0;
#endif
    }

    private static int Usage()
    {
        Console.Error.WriteLine("Usage: PageCurl.Benchmarks [--quick] [--filter <text>] [--markdown <path>]");
        Console.Error.WriteLine("       PageCurl.Benchmarks --compare <before.md> <after.md> [--threshold <percent>] [--symmetric]");
        return 2;
    }

    private static IEnumerable<Scenario> Scenarios()
    {
        var w = PageSize.X;
        var h = PageSize.Y;
        var grid64 = new PageCurlOptions();
        var grid24 = new PageCurlOptions { MeshColumns = 24, MeshRows = 32 };
        foreach (var (label, mesh) in new[] { ("64x64", grid64), ("24x32", grid24) })
        {
            yield return BuildScenario($"build edge {label}", mesh, false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f));
            yield return BuildScenario($"build spread {label}", mesh, true, PageAnchor.Left, new(w, h * 0.5f), new(-w * 0.2f, h * 0.45f));
            yield return BuildScenario($"build cone {label}", mesh, false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f));
        }

        yield return RenderScenario("render edge 64x64", grid64, false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f));
        yield return RenderScenario("render spread 64x64", grid64, true, PageAnchor.Left, new(w, h * 0.5f), new(-w * 0.2f, h * 0.45f));
        yield return RenderScenario("render cone 64x64", grid64, false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f));
        yield return RenderScenario("render edge 24x32", grid24, false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f));
        yield return RenderScenario("render idle", grid64, false, null, default, default);
        yield return VerticesScenario("skvertices copy 64x64", grid64);
        yield return VerticesScenario("skvertices copy 24x32", grid24);
        yield return DragScenario();
        yield return SettleScenario();
        yield return AdaptiveBuildScenario("build adaptive edge", PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f));
        yield return AdaptiveBuildScenario("build adaptive edge straight", PageAnchor.Left, new(w, h * 0.5f), new(w * 0.5f, h * 0.5f));
        yield return RenderScenario("render adaptive edge", grid64, false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f), adaptive: true);

        // G2: spread strips, through the internal Core builder (same output as
        // the public BuildAdaptive). The first pose
        // is the "build spread" pose, past the 50% threshold; the second is
        // before it. Both have a turned-over part and take the reorder path.
        yield return AdaptiveSpreadBuildScenario("build adaptive spread", new(w, h * 0.5f), new(-w * 0.2f, h * 0.45f));
        yield return AdaptiveSpreadBuildScenario("build adaptive spread early", new(w, h * 0.5f), new(w * 0.4f, h * 0.45f));
        yield return RenderScenario("render adaptive spread", grid64, true, PageAnchor.Left, new(w, h * 0.5f), new(-w * 0.2f, h * 0.45f), adaptive: true);

        // G3: cone wedges, through the internal Core builder (same output as
        // the public BuildAdaptive). The first pose is
        // the "build cone" pose; the second pulls the pointer to the pinned
        // corner, the minimum cone sine, where the page wraps around the apex.
        yield return AdaptiveConeBuildScenario("build adaptive cone", new(w, h * 0.8f), new(w * 0.6f, h * 0.6f));
        yield return AdaptiveConeBuildScenario("build adaptive cone min sine", new(w, h), Vector2.Zero);
        yield return BuildScenario("build cone min sine 64x64", grid64, false, PageAnchor.TopLeft, new(w, h), Vector2.Zero);
        yield return RenderScenario("render adaptive cone", grid64, false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f), adaptive: true);

        // G4: the renderer's adaptive mode (PageMeshTessellation.Adaptive):
        // every turn kind uses the public BuildAdaptive and the Skia arrays
        // are sized to the adaptive capacity. The scenarios above keep the
        // G1-G3 comparison mode (grid-sized arrays).
        yield return RenderScenario("render adaptive mode edge", grid64, false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f), mode: PageMeshTessellation.Adaptive);
        yield return RenderScenario("render adaptive mode spread", grid64, true, PageAnchor.Left, new(w, h * 0.5f), new(-w * 0.2f, h * 0.45f), mode: PageMeshTessellation.Adaptive);
        yield return RenderScenario("render adaptive mode cone", grid64, false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f), mode: PageMeshTessellation.Adaptive);

        // CPU-side frame work (mesh build, vertex conversion, SKVertices copy)
        // on a canvas that discards draws, so rasterization is excluded. This
        // is the part a GPU backend pays on the UI thread.
        foreach (var mode in new[] { PageMeshTessellation.Grid, PageMeshTessellation.Adaptive })
        {
            var label = mode == PageMeshTessellation.Grid ? "grid" : "adaptive";
            yield return RenderScenario($"cpu frame {label} edge", grid64, false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f), mode: mode, noDraw: true);
            yield return RenderScenario($"cpu frame {label} spread", grid64, true, PageAnchor.Left, new(w, h * 0.5f), new(-w * 0.2f, h * 0.45f), mode: mode, noDraw: true);
            yield return RenderScenario($"cpu frame {label} cone", grid64, false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f), mode: mode, noDraw: true);
        }

        // R7: the same CPU-side frame work with shader lighting, which adds
        // draw calls (sheet shadow layer, highlight, flap edge shadow) for the
        // same two vertex objects. The GPU work is timed by the native fixture.
        foreach (var mode in new[] { PageMeshTessellation.Grid, PageMeshTessellation.Adaptive })
        {
            var label = mode == PageMeshTessellation.Grid ? "grid" : "adaptive";
            yield return RenderScenario($"cpu frame lit {label} edge", grid64, false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f), mode: mode, noDraw: true, lit: true);
            yield return RenderScenario($"cpu frame lit {label} spread", grid64, true, PageAnchor.Left, new(w, h * 0.5f), new(-w * 0.2f, h * 0.45f), mode: mode, noDraw: true, lit: true);
            yield return RenderScenario($"cpu frame lit {label} cone", grid64, false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f), mode: mode, noDraw: true, lit: true);
        }

        // R4: the software backend's renderer on a CPU raster surface: adaptive
        // meshes, no mipmaps, and turns in motion drawn at half resolution then
        // scaled up ("software frame"); "software full" draws turns at full
        // resolution. "cone grid" keeps the grid for pinned corners, the
        // alternative G4 left for R4 to measure.
        yield return SoftwareScenario("software frame idle", false, null, default, default, false, PageSoftwareRenderer.MotionScaleDefault);
        foreach (var (label, scale) in new[] { ("frame", PageSoftwareRenderer.MotionScaleDefault), ("full", 1f) })
        {
            yield return SoftwareScenario($"software {label} edge", false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f), false, scale);
            yield return SoftwareScenario($"software {label} spread", true, PageAnchor.Left, new(w, h * 0.5f), new(-w * 0.2f, h * 0.45f), false, scale);
            yield return SoftwareScenario($"software {label} cone", false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f), false, scale);
            yield return SoftwareScenario($"software {label} cone grid", false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f), true, scale);
            yield return SoftwareScenario($"software {label} cone min sine", false, PageAnchor.TopLeft, new(w, h), Vector2.Zero, false, scale);
            yield return SoftwareScenario($"software {label} cone min sine grid", false, PageAnchor.TopLeft, new(w, h), Vector2.Zero, true, scale);
        }

        yield return SoftwareScenario("software frame edge linear upscale", false, PageAnchor.Left, new(w, h * 0.6f), new(w * 0.45f, h * 0.5f), false, PageSoftwareRenderer.MotionScaleDefault, linearUpscale: true);
    }

    private static void BuildAdaptiveCone(PageAdaptiveMeshBuffer buffer, Vector2 pageSize, CurlPose pose, PageCurlOptions options) =>
        PageCurlGeometry.BuildAdaptiveCore(buffer, pageSize, pose, options, allowTurnAcrossHinge: false, allowPinnedCorners: true);

    private static Scenario AdaptiveConeBuildScenario(string name, Vector2 grab, Vector2 pointer)
    {
        var options = new PageCurlOptions();
        var buffer = new PageAdaptiveMeshBuffer();
        var pose = Pose(options, PageAnchor.TopLeft, grab, pointer, out _);
        BuildAdaptiveCone(buffer, PageSize, pose, options);
        var detail = $"vertices={buffer.FrontVertexCount + buffer.BackVertexCount} capacity={buffer.FrontVertices.Length}";
        return new Scenario(name, 200, () => BuildAdaptiveCone(buffer, PageSize, pose, options), detail);
    }

    private static void BuildAdaptiveSpread(PageAdaptiveMeshBuffer buffer, Vector2 pageSize, CurlPose pose, PageCurlOptions options) =>
        PageCurlGeometry.BuildAdaptiveCore(buffer, pageSize, pose, options, allowTurnAcrossHinge: true);

    private static Scenario AdaptiveSpreadBuildScenario(string name, Vector2 grab, Vector2 pointer)
    {
        var options = new PageCurlOptions { TurnAcrossHinge = true };
        var buffer = new PageAdaptiveMeshBuffer();
        var pose = Pose(options, PageAnchor.Left, grab, pointer, out _);
        BuildAdaptiveSpread(buffer, PageSize, pose, options);
        var detail = $"vertices={buffer.FrontVertexCount + buffer.BackVertexCount} capacity={buffer.FrontVertices.Length} reordered={buffer.LastBuildReorderedStrips}";
        return new Scenario(name, 200, () => BuildAdaptiveSpread(buffer, PageSize, pose, options), detail);
    }

    private static Scenario AdaptiveBuildScenario(string name, PageAnchor anchor, Vector2 grab, Vector2 pointer)
    {
        var options = new PageCurlOptions();
        var buffer = new PageAdaptiveMeshBuffer();
        var pose = Pose(options, anchor, grab, pointer, out _);
        PageCurlGeometry.BuildAdaptive(buffer, PageSize, pose, options);
        var detail = $"vertices={buffer.FrontVertexCount + buffer.BackVertexCount} capacity={buffer.FrontVertices.Length}";
        return new Scenario(name, 200, () => PageCurlGeometry.BuildAdaptive(buffer, PageSize, pose, options), detail);
    }

    private static CurlPose Pose(PageCurlOptions options, PageAnchor anchor, Vector2 grab, Vector2 pointer, out PageTurnSnapshot snapshot)
    {
        var controller = new PageTurnController(options);
        if (!controller.BeginDrag(grab, PageSize, anchor)) throw new InvalidOperationException("Benchmark drag did not start.");
        controller.UpdateDrag(pointer);
        snapshot = controller.Snapshot;
        return controller.GetCurlPose(PageSize);
    }

    private static Scenario BuildScenario(string name, PageCurlOptions mesh, bool spread, PageAnchor anchor, Vector2 grab, Vector2 pointer)
    {
        var options = new PageCurlOptions { MeshColumns = mesh.MeshColumns, MeshRows = mesh.MeshRows, TurnAcrossHinge = spread };
        var buffer = new PageMeshBuffer(options);
        var pose = Pose(options, anchor, grab, pointer, out _);
        PageCurlGeometry.Build(buffer, PageSize, pose, options);
        var detail = $"vertices={buffer.FrontVertexCount + buffer.BackVertexCount} capacity={buffer.FrontVertices.Length}";
        return new Scenario(name, 200, () => PageCurlGeometry.Build(buffer, PageSize, pose, options), detail);
    }

    private static Scenario RenderScenario(
        string name,
        PageCurlOptions mesh,
        bool spread,
        PageAnchor? anchor,
        Vector2 grab,
        Vector2 pointer,
        bool adaptive = false,
        PageMeshTessellation? mode = null,
        bool noDraw = false,
        bool lit = false)
    {
        var options = new PageCurlOptions { MeshColumns = mesh.MeshColumns, MeshRows = mesh.MeshRows, TurnAcrossHinge = spread };
        var renderer = mode is { } tessellation
            ? new PageCurlRenderer(options, tessellation)
            : new PageCurlRenderer(
                options,
                adaptive,
                adaptive && spread ? BuildAdaptiveSpread : null,
                adaptive && anchor is { } corner && corner.IsCorner() ? BuildAdaptiveCone : null);
        if (lit)
        {
            renderer.LightingQuality = PageLightingQuality.Shader;
            renderer.ShaderLightingOnRaster = true;
        }

        var canvasWidth = spread ? (int)PageSize.X * 2 : (int)PageSize.X;
        var viewport = new PageViewportRect(new Vector2(spread ? PageSize.X : 0, 0), PageSize);
        var surface = noDraw ? null : SKSurface.Create(new SKImageInfo(canvasWidth, (int)PageSize.Y, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface?.Canvas ?? new SKNoDrawCanvas(canvasWidth, (int)PageSize.Y);
        var front = CreatePage(new SKColor(0xFF, 0xFC, 0xF2), new SKColor(0x1C, 0x2A, 0x48));
        var under = CreatePage(new SKColor(0xFF, 0xF0, 0xF0), new SKColor(0x5A, 0x16, 0x16));
        PageTurnSnapshot snapshot = default;
        var pose = anchor is { } a ? Pose(options, a, grab, pointer, out snapshot) : default;
        var frame = new PageCurlRenderFrame(
            new SKColor(0xEB, 0xEB, 0xEB), viewport, front, null, under, null,
            PageBacksideMode.MirroredFront, 0.82f, SKColors.White, snapshot, pose);
        renderer.Render(canvas, null, in frame);
        var detail = anchor is null
            ? "idle"
            : renderer.LastFrameUsedAdaptiveMesh
                ? $"vertices={renderer.AdaptiveMeshBuffer!.FrontVertexCount + renderer.AdaptiveMeshBuffer.BackVertexCount} (adaptive)"
                : $"vertices={renderer.MeshBuffer.FrontVertexCount + renderer.MeshBuffer.BackVertexCount}";
        if (mode is not null) detail += $" arrays={renderer.SkiaVertexCapacity}";
        if (lit && !renderer.LastFrameUsedShaderLighting) throw new InvalidOperationException($"{name}: the frame was not lit.");
        if (lit) detail += " lit";
        return new Scenario(
            name,
            anchor is null ? 40 : noDraw ? 50 : 10,
            () =>
            {
                renderer.Render(canvas, null, in frame);
                surface?.Flush();
            },
            detail,
            () =>
            {
                renderer.ReleaseResources();
                if (surface is null) canvas.Dispose();
                surface?.Dispose();
                front.Dispose();
                under.Dispose();
            });
    }

    private static Scenario SoftwareScenario(
        string name,
        bool spread,
        PageAnchor? anchor,
        Vector2 grab,
        Vector2 pointer,
        bool gridForPinnedCorners,
        float motionScale,
        bool linearUpscale = false)
    {
        var options = new PageCurlOptions { TurnAcrossHinge = spread };
        var renderer = new PageSoftwareRenderer(options, gridForPinnedCorners) { MotionScale = motionScale, LinearUpscale = linearUpscale };
        var canvasWidth = spread ? (int)PageSize.X * 2 : (int)PageSize.X;
        var viewport = new PageViewportRect(new Vector2(spread ? PageSize.X : 0, 0), PageSize);
        var info = new SKImageInfo(canvasWidth, (int)PageSize.Y, SKColorType.Rgba8888, SKAlphaType.Premul);
        var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        var front = CreatePage(new SKColor(0xFF, 0xFC, 0xF2), new SKColor(0x1C, 0x2A, 0x48));
        var under = CreatePage(new SKColor(0xFF, 0xF0, 0xF0), new SKColor(0x5A, 0x16, 0x16));
        PageTurnSnapshot snapshot = default;
        var pose = anchor is { } a ? Pose(options, a, grab, pointer, out snapshot) : default;
        var frame = new PageCurlRenderFrame(
            new SKColor(0xEB, 0xEB, 0xEB), viewport, front, null, under, null,
            PageBacksideMode.MirroredFront, 0.82f, SKColors.White, snapshot, pose);
        renderer.Render(canvas, info, in frame);
        var inner = renderer.Renderer;
        var detail = anchor is null
            ? "idle"
            : inner.LastFrameUsedAdaptiveMesh
                ? $"vertices={inner.AdaptiveMeshBuffer!.FrontVertexCount + inner.AdaptiveMeshBuffer.BackVertexCount} (adaptive)"
                : $"vertices={inner.MeshBuffer.FrontVertexCount + inner.MeshBuffer.BackVertexCount} (grid)";
        detail += $" scale={renderer.LastFrameScale.ToString("0.##", Invariant)} arrays={inner.SkiaVertexCapacity}";
        return new Scenario(
            name,
            anchor is null ? 40 : 10,
            () =>
            {
                renderer.Render(canvas, info, in frame);
                surface.Flush();
            },
            detail,
            () =>
            {
                renderer.ReleaseResources();
                surface.Dispose();
                front.Dispose();
                under.Dispose();
            });
    }

    private static Scenario VerticesScenario(string name, PageCurlOptions options)
    {
        var buffer = new PageMeshBuffer(options);
        var points = new SKPoint[buffer.FrontVertices.Length];
        var texture = new SKPoint[points.Length];
        var colors = new SKColor[points.Length];
        return new Scenario(
            name,
            100,
            () => SKVertices.CreateCopy(SKVertexMode.Triangles, points, texture, colors).Dispose(),
            $"capacity={points.Length}");
    }

    private static Scenario DragScenario()
    {
        var options = new PageCurlOptions();
        var controller = new PageTurnController(options);
        var step = 0;
        var time = 0d;
        controller.BeginDrag(new(PageSize.X, PageSize.Y * 0.6f), PageSize, PageAnchor.Left);
        return new Scenario(
            "controller drag sample",
            5000,
            () =>
            {
                // One pointer sample plus the pose a renderer would request.
                step = (step + 1) % 120;
                time += 1d / 120;
                var t = step / 120f;
                controller.UpdateDrag(new(PageSize.X * (1 - (0.9f * t)), PageSize.Y * (0.6f - (0.1f * t))), time);
                _ = controller.GetCurlPose(PageSize);
            },
            "UpdateDrag + GetCurlPose");
    }

    private static Scenario SettleScenario()
    {
        var options = new PageCurlOptions();
        var controller = new PageTurnController(options);
        var ticks = 0;
        void Turn()
        {
            // Release a drag past the threshold and tick at 60 Hz to idle.
            controller.BeginDrag(new(PageSize.X, PageSize.Y * 0.5f), PageSize, PageAnchor.Left);
            controller.UpdateDrag(new(PageSize.X * 0.3f, PageSize.Y * 0.45f), 0);
            controller.EndDrag();
            ticks = 0;
            while (controller.Tick(1d / 60) && ticks < 600)
            {
                _ = controller.GetCurlPose(PageSize);
                ticks++;
            }
        }

        Turn();
        return new Scenario("controller settle turn", 200, Turn, $"drag, release, {ticks} ticks at 60 Hz to idle");
    }

    // Samples are taken round-robin across scenarios so a burst of background
    // load spreads over every scenario instead of skewing one of them.
    private static List<Result> Measure(List<Scenario> scenarios, BenchmarkOptions options)
    {
        var samples = options.Quick ? 7 : 41;
        var iterations = scenarios.Select(s => Math.Max(1, options.Quick ? s.Iterations / 4 : s.Iterations)).ToArray();
        var allocated = new double[scenarios.Count];
        for (var index = 0; index < scenarios.Count; index++)
        {
            var scenario = scenarios[index];
            var warmupDeadline = Stopwatch.GetTimestamp() + (Stopwatch.Frequency / (options.Quick ? 4 : 1));
            do
            {
                scenario.Run();
            }
            while (Stopwatch.GetTimestamp() < warmupDeadline);

            GC.Collect();
            GC.WaitForPendingFinalizers();
            GC.Collect();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var i = 0; i < iterations[index]; i++) scenario.Run();
            allocated[index] = (GC.GetAllocatedBytesForCurrentThread() - before) / (double)iterations[index];
        }

        var times = new double[scenarios.Count][];
        for (var index = 0; index < scenarios.Count; index++) times[index] = new double[samples];
        for (var sample = 0; sample < samples; sample++)
        {
            for (var index = 0; index < scenarios.Count; index++)
            {
                var scenario = scenarios[index];
                var start = Stopwatch.GetTimestamp();
                for (var i = 0; i < iterations[index]; i++) scenario.Run();
                times[index][sample] = (Stopwatch.GetTimestamp() - start) * 1000d / Stopwatch.Frequency / iterations[index];
            }
        }

        var results = new List<Result>(scenarios.Count);
        for (var index = 0; index < scenarios.Count; index++)
        {
            Array.Sort(times[index]);
            results.Add(new Result(
                scenarios[index].Name,
                Percentile(times[index], 0.5),
                Percentile(times[index], 0.95),
                allocated[index],
                scenarios[index].Detail));
        }

        return results;
    }

    // macOS schedules default-QoS threads on efficiency cores at times, which
    // makes repeated runs bimodal. User-interactive QoS prefers performance cores.
    private static string PreferPerformanceCores()
    {
        if (!OperatingSystem.IsMacOS()) return "default";
        const int UserInteractive = 0x21;
        return NativeMethods.pthread_set_qos_class_self_np(UserInteractive, 0) == 0
            ? "user-interactive"
            : "default (QoS request failed)";
    }

    // Compares the medians of two --markdown reports. Exits 1 when a scenario
    // is slower by more than the threshold (or differs either way with
    // --symmetric, for run-to-run agreement), or is missing.
    private static int Compare(string beforePath, string afterPath, double thresholdPercent, bool symmetric)
    {
        var before = ReadMedians(beforePath);
        var after = ReadMedians(afterPath);
        var exceeded = 0;
        Console.WriteLine($"| Scenario | Before µs | After µs | Change |");
        Console.WriteLine("| --- | ---: | ---: | ---: |");
        foreach (var (name, beforeMedian) in before)
        {
            if (!after.TryGetValue(name, out var afterMedian))
            {
                Console.WriteLine($"| {name} | {beforeMedian.ToString("F2", Invariant)} | missing | |");
                exceeded++;
                continue;
            }

            var change = beforeMedian > 0 ? (afterMedian - beforeMedian) / beforeMedian * 100 : 0;
            var flag = (symmetric ? Math.Abs(change) : change) > thresholdPercent ? " (exceeds)" : string.Empty;
            if (flag.Length > 0) exceeded++;
            Console.WriteLine(
                $"| {name} | {beforeMedian.ToString("F2", Invariant)} | {afterMedian.ToString("F2", Invariant)} | {change.ToString("+0.0;-0.0", Invariant)}%{flag} |");
        }

        var relation = symmetric ? "different" : "slower";
        Console.WriteLine(exceeded == 0
            ? $"PASS no scenario {relation} by more than {thresholdPercent.ToString(Invariant)}%"
            : $"FAIL {exceeded} scenario(s) {relation} by more than {thresholdPercent.ToString(Invariant)}% or missing");
        return exceeded == 0 ? 0 : 1;
    }

    private static Dictionary<string, double> ReadMedians(string path)
    {
        var medians = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var line in File.ReadLines(path))
        {
            var cells = line.Split('|', StringSplitOptions.TrimEntries);
            if (cells.Length < 4 || !double.TryParse(cells[2], NumberStyles.Float, Invariant, out var median)) continue;
            medians[cells[1]] = median;
        }

        if (medians.Count == 0) throw new InvalidOperationException($"No benchmark rows in {path}.");
        return medians;
    }

    private static double Percentile(double[] sorted, double fraction)
    {
        var position = fraction * (sorted.Length - 1);
        var lower = (int)Math.Floor(position);
        var upper = (int)Math.Ceiling(position);
        return sorted[lower] + ((sorted[upper] - sorted[lower]) * (position - lower));
    }

    private static string Report(List<Result> results, string loadBefore, string loadAfter, BenchmarkOptions options)
    {
        var text = new StringBuilder();
        text.AppendLine(Invariant, $"Run: {DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC, {RuntimeInformation.OSDescription}, {RuntimeInformation.ProcessArchitecture}, .NET {Environment.Version}, {Environment.ProcessorCount} logical CPUs");
        text.AppendLine(Invariant, $"Mode: {(options.Quick ? "quick" : "full")}, interleaved samples; load average before: {loadBefore}; after: {loadAfter}");
        text.AppendLine();
        text.AppendLine("| Scenario | Median µs | p95 µs | Allocated B/op | Detail |");
        text.AppendLine("| --- | ---: | ---: | ---: | --- |");
        foreach (var result in results)
        {
            text.AppendLine(Invariant, $"| {result.Name} | {result.Median * 1000:F2} | {result.P95 * 1000:F2} | {result.AllocatedBytesPerOp:F0} | {result.Detail} |");
        }

        var report = text.ToString();
        Console.WriteLine();
        Console.Write(report);
        return report;
    }

    private static string LoadAverage()
    {
        try
        {
            if (OperatingSystem.IsMacOS() || OperatingSystem.IsLinux())
            {
                using var process = Process.Start(new ProcessStartInfo("uptime") { RedirectStandardOutput = true });
                var output = process?.StandardOutput.ReadToEnd() ?? string.Empty;
                process?.WaitForExit();
                var index = output.IndexOf("load average", StringComparison.Ordinal);
                return index < 0 ? "unknown" : output[index..].Split(':', 2)[1].Trim();
            }
        }
        catch (System.ComponentModel.Win32Exception)
        {
        }

        return "unknown";
    }

    private static string Us(double milliseconds) => (milliseconds * 1000).ToString("F2", Invariant).PadLeft(10) + " µs";

    // A 1170x1560 page: checkerboard plus text-like stripes, as in the goldens.
    private static SKImage CreatePage(SKColor paper, SKColor ink)
    {
        var info = new SKImageInfo((int)PageSize.X, (int)PageSize.Y, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        var canvas = surface.Canvas;
        canvas.Clear(paper);
        using var fill = new SKPaint { Color = ink.WithAlpha(40) };
        for (var y = 0; y < info.Height; y += 48)
        {
            for (var x = (y / 48 % 2) * 48; x < info.Width; x += 96) canvas.DrawRect(x, y, 48, 48, fill);
        }

        fill.Color = ink;
        var state = 2654435761u;
        for (var y = 80; y < info.Height - 60; y += 36)
        {
            for (var x = 60f; x < info.Width - 60;)
            {
                state = (state * 1664525u) + 1013904223u;
                var word = 20 + (state >> 26);
                canvas.DrawRect(x, y, word, 14, fill);
                x += word + 14;
            }
        }

        return surface.Snapshot();
    }

    private static class NativeMethods
    {
        [DllImport("libSystem.dylib")]
        public static extern int pthread_set_qos_class_self_np(int qosClass, int relativePriority);
    }

    private sealed record Result(string Name, double Median, double P95, double AllocatedBytesPerOp, string Detail);

    private sealed class Scenario(string name, int iterations, Action run, string detail, Action? cleanup = null) : IDisposable
    {
        public string Name { get; } = name;

        public int Iterations { get; } = iterations;

        public string Detail { get; } = detail;

        public void Run() => run();

        public void Dispose() => cleanup?.Invoke();
    }

    private sealed record BenchmarkOptions(bool Quick, string? Filter, string? MarkdownPath)
    {
        public static BenchmarkOptions? Parse(string[] args)
        {
            var quick = false;
            string? filter = null;
            string? markdown = null;
            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i])
                {
                    case "--quick":
                        quick = true;
                        break;
                    case "--filter" when i + 1 < args.Length:
                        filter = args[++i];
                        break;
                    case "--markdown" when i + 1 < args.Length:
                        markdown = Path.GetFullPath(args[++i]);
                        break;
                    default:
                        return null;
                }
            }

            return new BenchmarkOptions(quick, filter, markdown);
        }
    }
}
