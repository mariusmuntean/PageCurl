using System.Diagnostics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using UIKit;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

/// <summary>
/// Plan item R4 on Mac Catalyst: the PageCurl handler (what <c>UsePageCurl()</c>
/// registers) hosting SkiaSharp's real GPU and raster views. On Mac Catalyst
/// SkiaSharp's <c>SKGLView</c> handler hosts an <c>SKMetalView</c>. The fixture's
/// builder keeps SkiaSharp's handler, so these views get the PageCurl handler
/// assigned before they join the layout, with the layout's MAUI context.
/// </summary>
internal static class RenderBackendNativeTests
{
    private const double HostWidth = 300;
    private const double HostHeight = 400;

    // The watchdog's logic and 3 s default are covered by the neutral tests;
    // here a shorter timeout keeps the real presentation check and dispatcher
    // scheduling within the fixture's time budget.
    private static readonly TimeSpan FixtureWatchdogTimeout = TimeSpan.FromMilliseconds(600);

    public static async Task RunAsync(Window window, List<string> results)
    {
        await Gpu_and_software_surfaces_switch_at_runtime(window, results);
        await Gpu_creation_failure_falls_back_to_software(window, results);
        await Watchdog_falls_back_for_a_shown_surface_that_never_paints(window, results);
        // Timing runs only for evidence (PAGECURL_PERF_R4_ROUNDS=4); the
        // hosted runner bounds the whole fixture at 120 s.
        if (int.TryParse(Environment.GetEnvironmentVariable("PAGECURL_PERF_R4_ROUNDS"), out var rounds) && rounds > 0)
        {
            await Software_frame_timing(window, results, rounds);
        }
    }

    private static async Task Gpu_and_software_surfaces_switch_at_runtime(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.IndianRed, SKColors.IndianRed, 600, 800);
        using var under = CreatePage(SKColors.SteelBlue, SKColors.SteelBlue, 600, 800);
        var view = new PageTurnView { FrontImage = front, UnderPageImage = under };
        var gpuFrames = 0;
        var softwareFrames = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, e) =>
        {
            if (e.Surface.Context is GRContext && e.BackendRenderTarget is not null) gpuFrames++;
            else if (e.Surface.Context is null && e.BackendRenderTarget is null) softwareFrames++;
        };
        view.PaintSurface += onPaint;
        var completed = 0;
        view.PageTurnCompleted += (_, e) => { if (e.Committed) completed++; };
        var host = await ShowHostAsync(window);
        var handler = Attach(host, view);
        var container = (UIView)handler.PlatformView;
        try
        {
            // Auto: SkiaSharp's GPU view inside the container, with R1 uploads.
            await WaitUntilAsync(() => gpuFrames > 0 && view.PageRenderer.Textures.CopyCount == 2);
            Require(container.Subviews.Length == 1 && container.Subviews[0] is SkiaSharp.Views.iOS.SKMetalView,
                $"The container hosts {Describe(container)}, not one GPU view.");
            Require(container.Subviews[0].Frame == container.Bounds, "The GPU view does not fill the container.");
            // A check armed before the first frame may still be pending; it ends without effect.
            Require(view.ActiveRenderBackend == PageRenderBackend.Gpu && handler.GpuPainted && !handler.GpuFailed
                    && view.RenderBackendFailure is null,
                $"Auto did not settle on the GPU: {view.ActiveRenderBackend}, {view.RenderBackendFailure}.");
            Require(view.GRContext is not null && view.CanvasSize.Width > 0, "The GPU context or canvas size was not forwarded.");
            Require(view.TryTurn(PageTurnDirection.Forward), "The GPU turn did not start.");
            await WaitUntilAsync(() => completed == 1);
            results.Add("PASS R4 Auto hosts SkiaSharp's GPU view, paints with a GRContext, uploads textures and turns");

            // Software at runtime: SkiaSharp's raster view, the same page on screen.
            view.RenderBackend = PageRenderBackend.Software;
            Require(container.Subviews.Length == 1 && container.Subviews[0] is SkiaSharp.Views.iOS.SKCanvasView,
                $"The container hosts {Describe(container)}, not one canvas view.");
            Require(view.ActiveRenderBackend == PageRenderBackend.Software, "The switch did not report Software.");
            await WaitUntilAsync(() => softwareFrames > 0);
            await Task.Delay(50);
            var pixel = await CenterPixelAsync(host);
            Require(Near(pixel, SKColors.IndianRed), $"The software page shows {pixel}, expected the front page.");
            Require(view.ActiveTessellation == PageMeshTessellation.Adaptive && view.GRContext is null,
                "The software view kept the GPU mesh or context.");
            var renderer = view.SoftwareRendererIfCreated!;
            var size = view.LastContentViewport.Size;
            Require(view.TryBeginInteraction(new(size.X - 1, size.Y * 0.5f), size, PageAnchor.Auto), "The software drag did not start.");
            view.UpdateInteraction(new(size.X * 0.4f, size.Y * 0.5f));
            await WaitUntilAsync(() => renderer.LastFrameScale == 0.5f);
            var canvas = view.LastCanvasSize;
            Require(renderer.MotionSurfaceSize == new SKSizeI((int)Math.Ceiling(canvas.X / 2), (int)Math.Ceiling(canvas.Y / 2)),
                $"Motion surface {renderer.MotionSurfaceSize} for a {canvas} canvas.");
            view.CancelInteraction();
            await WaitUntilAsync(() => renderer.LastFrameScale == 1f);
            var before = softwareFrames;
            Require(view.TryTurn(PageTurnDirection.Backward), "The software turn did not start.");
            await WaitUntilAsync(() => completed == 2);
            Require(softwareFrames - before > 3, $"The software turn painted {softwareFrames - before} frames.");
            results.Add("PASS R4 Software hosts the canvas view: front page on screen, half-resolution drag frames, full idle frame, turns");

            // Back to Auto: a new GPU view paints again.
            var gpuBefore = gpuFrames;
            view.RenderBackend = PageRenderBackend.Auto;
            Require(container.Subviews.Length == 1 && container.Subviews[0] is SkiaSharp.Views.iOS.SKMetalView,
                $"Auto did not restore the GPU view: {Describe(container)}.");
            await WaitUntilAsync(() => gpuFrames > gpuBefore);
            Require(view.ActiveRenderBackend == PageRenderBackend.Gpu && renderer.MotionSurfaceSize == SKSizeI.Empty,
                "Returning to the GPU kept the software surface.");
            results.Add("PASS R4 switching back to Auto restores the GPU view");
        }
        finally
        {
            view.PaintSurface -= onPaint;
            Detach(window, host, view);
        }

        Require(container.Subviews.Length == 0, "Teardown left a surface in the container.");
        Require(front.Handle != IntPtr.Zero && under.Handle != IntPtr.Zero, "Teardown disposed a caller image.");
        using (var pixels = front.PeekPixels()) Require(pixels is not null, "The caller's front image lost its pixels.");
        results.Add("PASS R4 handler teardown removes the surface and keeps caller images");
    }

    private static async Task Gpu_creation_failure_falls_back_to_software(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.SeaGreen, SKColors.SeaGreen, 600, 800);
        var view = new PageTurnView { FrontImage = front };
        var softwareFrames = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, e) => { if (e.Surface.Context is null) softwareFrames++; };
        view.PaintSurface += onPaint;
        var host = await ShowHostAsync(window);
        var handler = Attach(host, view, h => h.SurfaceFactory = (backend, surfaceHost, context, owner) =>
            backend == PageRenderBackend.Gpu
                ? throw new InvalidOperationException("Simulated: no GPU context.")
                : MauiRenderSurface.Create(backend, surfaceHost, context, owner));
        try
        {
            Require(view.ActiveRenderBackend == PageRenderBackend.Software && handler.GpuFailed
                    && view.RenderBackendFailure?.Contains("Simulated: no GPU context.", StringComparison.Ordinal) == true,
                $"Auto did not fall back: {view.ActiveRenderBackend}, {view.RenderBackendFailure}.");
            await WaitUntilAsync(() => softwareFrames > 0);
            await Task.Delay(50);
            var pixel = await CenterPixelAsync(host);
            Require(Near(pixel, SKColors.SeaGreen), $"The fallback page shows {pixel}.");
            results.Add("PASS R4 Auto falls back to the canvas view when the GPU view cannot be created");
        }
        finally
        {
            view.PaintSurface -= onPaint;
            Detach(window, host, view);
        }
    }

    private static async Task Watchdog_falls_back_for_a_shown_surface_that_never_paints(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.Goldenrod, SKColors.Goldenrod, 600, 800);
        PageRenderSurfaceFactory deadGpu = (backend, surfaceHost, context, owner) =>
            backend == PageRenderBackend.Gpu ? new DeadGpuSurface() : MauiRenderSurface.Create(backend, surfaceHost, context, owner);
        var shown = new PageTurnView { FrontImage = front };
        var hidden = new PageTurnView { FrontImage = front, IsVisible = false };
        var host = await ShowHostAsync(window);
        var timeout = FixtureWatchdogTimeout;
        PageTurnViewHandler.GpuFirstPaintTimeout = timeout;
        var watch = Stopwatch.StartNew();
        var shownHandler = Attach(host, shown, h => h.SurfaceFactory = deadGpu);
        var hiddenHandler = Attach(host, hidden, h => h.SurfaceFactory = deadGpu);
        try
        {
            while (shown.ActiveRenderBackend != PageRenderBackend.Software && watch.Elapsed < TimeSpan.FromSeconds(4))
            {
                await Task.Delay(20);
            }

            var elapsed = watch.Elapsed;
            Require(shown.ActiveRenderBackend == PageRenderBackend.Software,
                "A shown GPU surface that never painted was kept for 4 s.");
            Require(elapsed >= timeout - TimeSpan.FromMilliseconds(50) && elapsed < timeout + TimeSpan.FromSeconds(2),
                $"The watchdog switched after {elapsed.TotalMilliseconds:F0} ms for a {timeout.TotalMilliseconds:F0} ms timeout.");
            Require(shown.RenderBackendFailure?.Contains("did not paint within 0.6 s", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {shown.RenderBackendFailure}");
            Require(hidden.ActiveRenderBackend == PageRenderBackend.Gpu && !hiddenHandler.GpuFailed && !hiddenHandler.WatchdogPending,
                "A hidden GPU surface was given up.");
            await Task.Delay(100);
            var pixel = await CenterPixelAsync(host);
            Require(Near(pixel, SKColors.Goldenrod), $"The page after the watchdog switch shows {pixel}.");
            results.Add(FormattableString.Invariant(
                $"PASS R4 watchdog ({timeout.TotalSeconds:F1} s in the fixture) falls back after {elapsed.TotalSeconds:F2} s for a shown GPU surface that never paints and keeps a hidden one"));
            Require(shownHandler.Surface?.Backend == PageRenderBackend.Software, "The watchdog switch left no canvas view.");
        }
        finally
        {
            PageTurnViewHandler.GpuFirstPaintTimeout = PageTurnViewHandler.DefaultGpuFirstPaintTimeout;
            Detach(window, host, shown);
            hidden.Handler?.DisconnectHandler();
        }
    }

    // Programmatic turns of a 585 by 780 point page (1170 by 1560 pixels at
    // 2x) with the GPU, software motion frames at half resolution, and
    // software frames at full resolution. Paint time is the view's own paint
    // handler; frames per turn include the platform's cost of presenting them.
    private static async Task Software_frame_timing(Window window, List<string> results, int rounds)
    {
        using var front = CreatePage(SKColors.IndianRed, SKColors.White, 1170, 1560);
        using var under = CreatePage(SKColors.SteelBlue, SKColors.White, 1170, 1560);
        var host = await ShowHostAsync(window, 585, 780);
        var configs = new (string Name, PageRenderBackend Backend, float MotionScale)[]
        {
            ("gpu", PageRenderBackend.Gpu, PageSoftwareRenderer.MotionScaleDefault),
            ("software", PageRenderBackend.Software, PageSoftwareRenderer.MotionScaleDefault),
            ("software_full", PageRenderBackend.Software, 1f),
        };
        var stats = configs.ToDictionary(config => config.Name, _ => new List<(double Avg, double Max, int Frames, double Ms)>());
        var view = new PageTurnView { FrontImage = front, UnderPageImage = under, PerformanceDiagnosticsEnabled = true };
        var worst = 0d;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) => worst = Math.Max(worst, view.PerformanceSnapshot.LastFrameMilliseconds);
        view.PaintSurface += onPaint;
        var completed = 0;
        view.PageTurnCompleted += (_, _) => completed++;
        Attach(host, view);
        try
        {
            await WaitUntilAsync(() => view.PerformanceSnapshot.FrameCount > 0);
            var direction = PageTurnDirection.Forward;
            for (var round = 0; round < rounds; round++)
            {
                foreach (var config in configs)
                {
                    view.RenderBackend = config.Backend;
                    view.SoftwareRenderer.MotionScale = config.MotionScale;
                    await WaitUntilAsync(() => view.ActiveRenderBackend == config.Backend);
                    await Task.Delay(100);
                    view.ResetPerformanceSnapshot();
                    worst = 0;
                    var target = completed + 1;
                    var watch = Stopwatch.StartNew();
                    Require(view.TryTurn(direction), $"The {config.Name} timing turn did not start.");
                    await WaitUntilAsync(() => completed == target);
                    var snapshot = view.PerformanceSnapshot;
                    stats[config.Name].Add((snapshot.AverageFrameMilliseconds, worst, (int)snapshot.FrameCount, watch.Elapsed.TotalMilliseconds));
                    direction = direction == PageTurnDirection.Forward ? PageTurnDirection.Backward : PageTurnDirection.Forward;
                }
            }
        }
        finally
        {
            view.PaintSurface -= onPaint;
            view.SoftwareRenderer.MotionScale = PageSoftwareRenderer.MotionScaleDefault;
            Detach(window, host, view);
        }

        string Line(string name)
        {
            var runs = stats[name];
            return FormattableString.Invariant(
                $"{name}: avg_ms={Median(runs.Select(run => run.Avg)):F2} max_ms={Median(runs.Select(run => run.Max)):F2} frames={Median(runs.Select(run => (double)run.Frames)):F0} turn_ms={Median(runs.Select(run => run.Ms)):F0}");
        }

        results.Add($"PERF_R4 page=1170x1560 turns={rounds} median of turns {Line("gpu")} {Line("software")} {Line("software_full")}");
        results.Add("PASS R4 software frame timing recorded for GPU, half-resolution and full-resolution turns");
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        return sorted.Length == 0 ? 0 : sorted.Length % 2 == 1
            ? sorted[sorted.Length / 2]
            : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private static async Task<Grid> ShowHostAsync(Window window, double width = HostWidth, double height = HostHeight)
    {
        var host = new Grid
        {
            WidthRequest = width,
            HeightRequest = height,
            HorizontalOptions = LayoutOptions.Start,
            VerticalOptions = LayoutOptions.Start,
        };
        window.Page = new ContentPage { Content = host };
        await WaitUntilAsync(() => host.Handler?.MauiContext is not null && host.Width > 0);
        return host;
    }

    // What UsePageCurl() registers, attached with the layout's own context so
    // the layout reuses it instead of creating SkiaSharp's handler.
    private static PageTurnViewHandler Attach(Grid host, PageTurnView view, Action<PageTurnViewHandler>? configure = null)
    {
        var handler = new PageTurnViewHandler();
        configure?.Invoke(handler);
        handler.SetMauiContext(host.Handler!.MauiContext!);
        view.Handler = handler;
        host.Children.Add(view);
        Require(ReferenceEquals(view.Handler, handler), "The layout replaced the PageCurl handler.");
        return handler;
    }

    private static void Detach(Window window, Grid host, PageTurnView view)
    {
        host.Children.Clear();
        window.Page = new ContentPage();
        view.Handler?.DisconnectHandler();
        Require(view.Handler is null, "The view kept its handler.");
    }

    private static async Task<SKColor> CenterPixelAsync(Grid host)
    {
        using var image = await new PageContentSnapshotter().CaptureAsync(host, default);
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(image.Width / 2, image.Height / 2);
    }

    private static bool Near(SKColor actual, SKColor expected) =>
        Math.Abs(actual.Red - expected.Red) <= 8
        && Math.Abs(actual.Green - expected.Green) <= 8
        && Math.Abs(actual.Blue - expected.Blue) <= 8;

    private static string Describe(UIView container) =>
        string.Join(", ", container.Subviews.Select(view => view.GetType().Name)) is { Length: > 0 } names ? names : "nothing";

    private static SKImage CreatePage(SKColor primary, SKColor secondary, int width, int height)
    {
        using var surface = SKSurface.Create(new SKImageInfo(width, height));
        surface.Canvas.Clear(primary);
        using var paint = new SKPaint { Color = secondary, IsAntialias = false };
        for (var y = 0; y < height; y += 6)
        {
            for (var x = (y / 6) % 2 * 6; x < width; x += 12) surface.Canvas.DrawRect(x, y, 6, 3, paint);
        }

        return surface.Snapshot();
    }

    // A GPU surface whose native view never draws, like a GPU view without a
    // working GPU.
    private sealed class DeadGpuSurface : IPageRenderSurface
    {
        public PageRenderBackend Backend => PageRenderBackend.Gpu;

        public object? PlatformView { get; } = new UIView { BackgroundColor = UIColor.Clear };

        public void Invalidate()
        {
        }

        public void Update(PageTurnView owner)
        {
        }

        public void Dispose()
        {
        }
    }
}
