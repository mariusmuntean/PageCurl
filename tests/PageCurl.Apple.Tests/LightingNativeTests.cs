using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using Metal;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

/// <summary>
/// Plan item R7 on a real GPU: shader lighting is drawn by Metal frames, the
/// Metal output matches the CPU raster reference behind the lighting goldens,
/// lit and vertex-lit Metal frames are timed, and a view lights only GPU
/// frames and only when asked.
/// </summary>
internal static class LightingNativeTests
{
    // Reference comparison: small pages keep the CPU reference cheap.
    private const int CompareWidth = 240;
    private const int CompareHeight = 320;

    // Timing: a phone-sized page, as in the R1 upload timing.
    private const int TimingWidth = 1170;
    private const int TimingHeight = 1560;

    // A pixel "differs" when a channel moves by more than this.
    private const int ChannelTolerance = 8;

    public static async Task RunAsync(Window window, List<string> results)
    {
        // Evidence runs (PAGECURL_PERF_R7=1) add the offscreen Metal checks:
        // four turns compared with the CPU lighting reference, and timings.
        // On the hosted runner they cost most of a second (Metal context and
        // pipeline creation), so the default run keeps only the view and demo
        // checks, which still draw lit frames on the GPU.
        if (Environment.GetEnvironmentVariable("PAGECURL_PERF_R7") == "1")
        {
            var device = MTLDevice.SystemDefault ?? throw new InvalidOperationException("No Metal device.");
            using var queue = device.CreateCommandQueue() ?? throw new InvalidOperationException("No Metal queue.");
            using var backend = new GRMtlBackendContext { Device = device, Queue = queue };
            using var context = GRContext.CreateMetal(backend) ?? throw new InvalidOperationException("No Metal GRContext.");
            MetalFramesMatchTheCpuReference(context, results);
            MetalFrameTimings(context, results);
        }

        await ViewLightsOnlyWhenAskedOnTheGpu(window, results);
        Demo_switch_requests_shader_lighting_while_the_overlay_shows(results);
    }

    // The demo's "Lighting effects" switch requests Shader on all three scene
    // renderers (four before D1 folded Backside into Single); off, and hiding
    // the overlay, return them to Auto.
    private static void Demo_switch_requests_shader_lighting_while_the_overlay_shows(List<string> results)
    {
        var page = new PageCurl.Demo.MainPage();
        var overlay = page.FindByName<Microsoft.Maui.Controls.Switch>("PerformanceSwitch");
        var lighting = page.FindByName<Microsoft.Maui.Controls.Switch>("ShaderLightingSwitch");
        var option = page.FindByName<Grid>("ShaderLightingOption");
        // D1: scene views are created on first open; open them before the lookups.
        foreach (var scene in new[] { "Spread", "Content", "Single" }) Click(page, scene + "SceneButton");
        var renderers = new[]
        {
            page.FindByName<PageTurnView>("SinglePageView"),
            page.FindByName<PageSpreadView>("SpreadPageView").Overlay,
            page.FindByName<PageCurlView>("ContentPageView").Renderer,
        };
        string Qualities() => string.Join(",", renderers.Select(renderer => renderer.LightingQuality));
        Require(!option.IsVisible && Qualities() == "Auto,Auto,Auto", $"The demo starts with {Qualities()}.");
        overlay.IsToggled = true;
        Require(option.IsVisible && Qualities() == "Auto,Auto,Auto", $"Showing the overlay changed lighting to {Qualities()}.");
        lighting.IsToggled = true;
        Require(Qualities() == "Shader,Shader,Shader", $"Shader lighting on requested {Qualities()}.");
        Require(renderers.All(renderer => renderer.ActiveLightingQuality == PageLightingQuality.Shader), "A scene renderer cannot use shader lighting.");
        lighting.IsToggled = false;
        Require(Qualities() == "Auto,Auto,Auto", $"Shader lighting off requested {Qualities()}.");
        lighting.IsToggled = true;
        overlay.IsToggled = false;
        Require(!option.IsVisible && !lighting.IsToggled && Qualities() == "Auto,Auto,Auto",
            $"Hiding the overlay with shader lighting on left {Qualities()}.");
        Require(PageCurl.Demo.PerformanceMonitor.DescribeLighting(PageLightingQuality.Auto, PageLightingQuality.Vertex) == "Lighting: per vertex, auto"
                && PageCurl.Demo.PerformanceMonitor.DescribeLighting(PageLightingQuality.Shader, PageLightingQuality.Shader) == "Lighting: shader (GPU)"
                && PageCurl.Demo.PerformanceMonitor.DescribeLighting(PageLightingQuality.Shader, PageLightingQuality.Vertex) == "Lighting: per vertex, shader unavailable",
            "The overlay does not describe the lighting.");
        results.Add("PASS R7 demo Shader lighting requests Shader on every scene while the overlay shows and Auto otherwise");
    }

    private static void MetalFramesMatchTheCpuReference(GRContext context, List<string> results)
    {
        var watch = Stopwatch.StartNew();
        var info = new SKImageInfo(CompareWidth, CompareHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var front = CreatePage(CompareWidth, CompareHeight, new SKColor(0xFF, 0xFC, 0xF2), new SKColor(0x1C, 0x2A, 0x48));
        using var under = CreatePage(CompareWidth, CompareHeight, new SKColor(0xFF, 0xF0, 0xF0), new SKColor(0x5A, 0x16, 0x16));
        using var gpuSurface = SKSurface.Create(context, false, info) ?? throw new InvalidOperationException("No Metal surface.");
        using var cpuSurface = SKSurface.Create(info);
        var summary = new List<string>();
        foreach (var turn in Turns(CompareWidth, CompareHeight))
        {
            var options = new PageCurlOptions { TurnAcrossHinge = turn.Spread };
            var frame = Frame(front, under, options, turn, CompareWidth, CompareHeight);
            var lit = new PageCurlRenderer(options) { LightingQuality = PageLightingQuality.Shader };
            var vertex = new PageCurlRenderer(options);
            var reference = new PageCurlRenderer(options) { LightingQuality = PageLightingQuality.Shader, ShaderLightingOnRaster = true };
            var vertexReference = new PageCurlRenderer(options);

            Draw(lit, gpuSurface, context, frame);
            Require(lit.LastFrameUsedShaderLighting, $"{turn.Name}: a Metal frame with Shader requested was not lit.");
            using var gpuLit = Read(gpuSurface, info);
            Draw(vertex, gpuSurface, context, frame);
            Require(!vertex.LastFrameUsedShaderLighting, $"{turn.Name}: a default renderer lit a Metal frame.");
            using var gpuVertex = Read(gpuSurface, info);
            reference.Render(cpuSurface.Canvas, null, in frame);
            Require(reference.LastFrameUsedShaderLighting, $"{turn.Name}: the CPU reference was not lit.");
            using var cpuLit = Read(cpuSurface, info);
            vertexReference.Render(cpuSurface.Canvas, null, in frame);
            using var cpuVertex = Read(cpuSurface, info);

            // The lighting is drawn on the GPU: brighter and darker pixels
            // against the vertex-lit Metal frame.
            var (brighter, darker) = Changes(gpuVertex, gpuLit);
            Require(brighter > 0 && darker > 0, $"{turn.Name}: Metal lighting changed {brighter} pixels up and {darker} down.");

            // The GPU and CPU agree on the lit frame about as well as they do
            // on the vertex-lit frame: rasterization, sampling and blur may
            // differ slightly, the lighting itself must not.
            var litDiffering = Differing(gpuLit, cpuLit, out var litMax);
            var vertexDiffering = Differing(gpuVertex, cpuVertex, out var vertexMax);
            var pixels = CompareWidth * CompareHeight;
            var allowed = vertexDiffering + (pixels / 100);
            Require(
                litDiffering <= allowed,
                $"{turn.Name}: {litDiffering} lit pixels differ between Metal and the CPU reference (vertex-lit {vertexDiffering}, allowed {allowed}, max {litMax}).");
            summary.Add(string.Create(
                CultureInfo.InvariantCulture,
                $"{turn.Name} lit {litDiffering}/{pixels} max {litMax}, vertex {vertexDiffering} max {vertexMax}, lighting +{brighter}/-{darker}"));
            foreach (var renderer in new[] { lit, vertex, reference, vertexReference }) renderer.ReleaseResources();
        }

        results.Add(string.Create(CultureInfo.InvariantCulture,
            $"PASS R7 Metal draws shader lighting only when asked and matches the CPU lighting reference ({watch.ElapsedMilliseconds} ms): ") + string.Join("; ", summary));
    }

    // Lit against vertex-lit frames on the same Metal surface, interleaved.
    // Reported, not asserted: S6 device numbers decide the gate.
    private static void MetalFrameTimings(GRContext context, List<string> results)
    {
        var info = new SKImageInfo(TimingWidth, TimingHeight, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(context, false, info) ?? throw new InvalidOperationException("No Metal surface.");
        using var front = CreatePage(TimingWidth, TimingHeight, new SKColor(0xFF, 0xFC, 0xF2), new SKColor(0x1C, 0x2A, 0x48));
        using var under = CreatePage(TimingWidth, TimingHeight, new SKColor(0xFF, 0xF0, 0xF0), new SKColor(0x5A, 0x16, 0x16));
        var lines = new List<string>();
        var turns = Turns(TimingWidth, TimingHeight).Where(turn => turn.Name is "edge-p60" or "cone").ToArray();
        foreach (var tessellation in new[] { PageMeshTessellation.Grid, PageMeshTessellation.Adaptive })
        {
            foreach (var turn in turns)
            {
                var options = new PageCurlOptions { Tessellation = tessellation };
                var frame = Frame(front, under, options, turn, TimingWidth, TimingHeight);
                var vertex = new PageCurlRenderer(options);
                var lit = new PageCurlRenderer(options) { LightingQuality = PageLightingQuality.Shader };
                for (var i = 0; i < 3; i++)
                {
                    Draw(vertex, surface, context, frame);
                    Draw(lit, surface, context, frame);
                }

                const int samples = 12;
                var vertexTimes = new double[samples];
                var litTimes = new double[samples];
                for (var i = 0; i < samples; i++)
                {
                    // Alternate the order so neither path always runs first.
                    if (i % 2 == 0)
                    {
                        vertexTimes[i] = TimedDraw(vertex, surface, context, frame);
                        litTimes[i] = TimedDraw(lit, surface, context, frame);
                    }
                    else
                    {
                        litTimes[i] = TimedDraw(lit, surface, context, frame);
                        vertexTimes[i] = TimedDraw(vertex, surface, context, frame);
                    }
                }

                Require(lit.LastFrameUsedShaderLighting, $"{turn.Name}: the timed frame was not lit.");
                lines.Add(string.Create(
                    CultureInfo.InvariantCulture,
                    $"{tessellation.ToString().ToLowerInvariant()} {turn.Name} vertex_ms={Median(vertexTimes):F2} lit_ms={Median(litTimes):F2}"));
                vertex.ReleaseResources();
                lit.ReleaseResources();
            }
        }

        results.Add($"R7_TIMING metal {TimingWidth}x{TimingHeight} median of 12 synchronous frames: " + string.Join("; ", lines));
    }

    // The shipped paint path: SkiaSharp's GPU view (Metal on Mac Catalyst)
    // passes its context, so Auto leaves active frames unlit and Shader, set
    // on the same view, lights them.
    private static async Task ViewLightsOnlyWhenAskedOnTheGpu(Window window, List<string> results)
    {
        var watch = Stopwatch.StartNew();
        using var front = CreatePage(150, 200, SKColors.White, SKColors.SteelBlue);
        using var under = CreatePage(150, 200, SKColors.White, SKColors.IndianRed);
        var host = new Grid
        {
            WidthRequest = 150,
            HeightRequest = 200,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
        };
        window.Page = new ContentPage { Content = host };
        var view = new PageTurnView { FrontImage = front, UnderPageImage = under };
        var activeGpuFrames = 0;
        var litFrames = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, e) =>
        {
            if (e.Surface.Context is not GRContext || view.Controller.Snapshot.State == PageTurnState.Idle) return;
            activeGpuFrames++;
            if (view.PageRenderer.LastFrameUsedShaderLighting) litFrames++;
        };
        view.PaintSurface += onPaint;
        try
        {
            host.Children.Add(view);
            await WaitUntilAsync(() => view.LastContentViewport.Size.X > 0);
            var size = view.LastContentViewport.Size;
            Require(view.Controller.BeginDrag(new Vector2(size.X - 1, size.Y * 0.6f), size, PageAnchor.Auto), "Drag did not start.");
            view.Controller.UpdateDrag(new Vector2(size.X * 0.45f, size.Y * 0.5f));
            view.InvalidateSurface();
            await WaitUntilAsync(() => activeGpuFrames > 0);
            Require(litFrames == 0 && view.ActiveLightingQuality == PageLightingQuality.Vertex,
                $"Auto: {litFrames} of {activeGpuFrames} active GPU frames were lit ({view.ActiveLightingQuality}).");

            view.LightingQuality = PageLightingQuality.Shader;
            var before = activeGpuFrames;
            await WaitUntilAsync(() => activeGpuFrames > before);
            Require(litFrames == activeGpuFrames - before && view.ActiveLightingQuality == PageLightingQuality.Shader,
                $"Shader: {litFrames} of {activeGpuFrames - before} active GPU frames were lit ({view.ActiveLightingQuality}).");
            view.Controller.Cancel(animate: false);
        }
        finally
        {
            view.PaintSurface -= onPaint;
            host.Children.Clear();
        }

        results.Add(string.Create(CultureInfo.InvariantCulture,
            $"PASS R7 a PageTurnView on SkiaSharp's GPU view leaves active frames unlit with Auto and lights them with Shader ({watch.ElapsedMilliseconds} ms)"));
    }

    private static IEnumerable<Turn> Turns(int width, int height)
    {
        float w = width, h = height;
        yield return new("edge-p35", false, PageAnchor.Left, new(w, h * 0.5f), new(w * 0.65f, h * 0.5f));
        yield return new("edge-p60", false, PageAnchor.Left, new(w, h * 0.7f), new(w * 0.4f, h * 0.5f));
        yield return new("spread-early", true, PageAnchor.Left, new(w, h * 0.5f), new(w * 0.45f, h * 0.45f));
        yield return new("cone", false, PageAnchor.TopLeft, new(w, h * 0.8f), new(w * 0.6f, h * 0.6f));
    }

    private static PageCurlRenderFrame Frame(SKImage front, SKImage under, PageCurlOptions options, Turn turn, int width, int height)
    {
        var size = new Vector2(width, height);
        var controller = new PageTurnController(options);
        Require(controller.BeginDrag(turn.Grab, size, turn.Anchor), $"{turn.Name}: drag did not start.");
        controller.UpdateDrag(turn.Pointer);
        return new PageCurlRenderFrame(
            new SKColor(0xEB, 0xEB, 0xEB),
            new PageViewportRect(Vector2.Zero, size),
            front,
            null,
            under,
            null,
            PageBacksideMode.MirroredFront,
            0.82f,
            SKColors.White,
            controller.Snapshot,
            controller.GetCurlPose(size));
    }

    private static void Draw(PageCurlRenderer renderer, SKSurface surface, GRContext context, PageCurlRenderFrame frame)
    {
        renderer.Render(surface.Canvas, context, in frame);
        context.Flush(submit: true, synchronous: true);
    }

    private static double TimedDraw(PageCurlRenderer renderer, SKSurface surface, GRContext context, PageCurlRenderFrame frame)
    {
        var start = Stopwatch.GetTimestamp();
        Draw(renderer, surface, context, frame);
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private static SKBitmap Read(SKSurface surface, SKImageInfo info)
    {
        var bitmap = new SKBitmap(info);
        Require(surface.ReadPixels(info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0), "Read-back failed.");
        return bitmap;
    }

    private static (int Brighter, int Darker) Changes(SKBitmap before, SKBitmap after)
    {
        var a = before.GetPixelSpan();
        var b = after.GetPixelSpan();
        int brighter = 0, darker = 0;
        for (var i = 0; i < a.Length; i += 4)
        {
            int up = 0, down = 0;
            for (var c = 0; c < 3; c++)
            {
                var d = b[i + c] - a[i + c];
                up = Math.Max(up, d);
                down = Math.Max(down, -d);
            }

            if (up > ChannelTolerance) brighter++;
            if (down > ChannelTolerance) darker++;
        }

        return (brighter, darker);
    }

    private static int Differing(SKBitmap first, SKBitmap second, out int max)
    {
        var a = first.GetPixelSpan();
        var b = second.GetPixelSpan();
        var differing = 0;
        max = 0;
        for (var i = 0; i < a.Length; i += 4)
        {
            var delta = 0;
            for (var c = 0; c < 4; c++) delta = Math.Max(delta, Math.Abs(a[i + c] - b[i + c]));
            max = Math.Max(max, delta);
            if (delta > ChannelTolerance) differing++;
        }

        return differing;
    }

    private static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    // Paper with a checkerboard and text-like ink stripes, so lighting and
    // sampling differences show.
    private static SKImage CreatePage(int width, int height, SKColor paper, SKColor ink)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var canvas = surface.Canvas;
        canvas.Clear(paper);
        var cell = Math.Max(8, width / 15);
        using var check = new SKPaint { Color = new SKColor(0xD8, 0xE4, 0xF4), IsAntialias = false };
        for (var y = 0; y < height; y += cell)
        {
            for (var x = (y / cell % 2) * cell; x < width; x += cell * 2) canvas.DrawRect(x, y, cell, cell, check);
        }

        using var stroke = new SKPaint { Color = ink, IsAntialias = false };
        var line = Math.Max(4, height / 40);
        for (var y = line * 2; y < height - (line * 2); y += line * 2)
        {
            canvas.DrawRect(width / 10f, y, width * 0.8f * (0.6f + (0.4f * ((y / line) % 3) / 2f)), line * 0.6f, stroke);
        }

        canvas.DrawRect(0, 0, width, 2, stroke);
        return surface.Snapshot();
    }

    private sealed record Turn(string Name, bool Spread, PageAnchor Anchor, Vector2 Grab, Vector2 Pointer);
}
