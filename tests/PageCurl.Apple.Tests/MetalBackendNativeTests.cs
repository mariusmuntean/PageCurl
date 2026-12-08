using System.Diagnostics;
using CoreGraphics;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using UIKit;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

/// <summary>
/// Plan item R5 on Mac Catalyst: the opt-in Metal surface, SkiaSharp's
/// <c>SKMetalView</c> hosted by the PageCurl handler. SkiaSharp's own GPU view
/// on Mac Catalyst is also a Metal view (its handler's <c>MauiSKMetalView</c>);
/// these checks tell the two apart by the hosted surface.
/// </summary>
internal static class MetalBackendNativeTests
{
    // The 1.5 s surface-recovery retry in PageTurnView paints once on its own;
    // the idle check starts after it.
    private static readonly TimeSpan RecoveryRetry = TimeSpan.FromMilliseconds(1600);

    public static async Task RunAsync(Window window, List<string> results)
    {
        await Metal_surface_draws_on_demand_turns_and_switches(window, results);
        // PAGECURL_FIXTURE_METAL=1 runs every view on Metal through Auto.
        if (PageTurnViewHandler.AutoGpuApi == PageGpuApi.Metal) await Forced_metal_resolves_auto(window, results);
        // Timing runs only for evidence (PAGECURL_PERF_R5_ROUNDS=4); the
        // hosted runner bounds the whole fixture at 120 s.
        if (int.TryParse(Environment.GetEnvironmentVariable("PAGECURL_PERF_R5_ROUNDS"), out var rounds) && rounds > 0)
        {
            await Metal_frame_timing(window, results, rounds);
        }
    }

    private static async Task Metal_surface_draws_on_demand_turns_and_switches(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.IndianRed, SKColors.IndianRed, 600, 800);
        using var under = CreatePage(SKColors.SteelBlue, SKColors.SteelBlue, 600, 800);
        var view = new PageTurnView
        {
            FrontImage = front,
            UnderPageImage = under,
            GpuApi = PageGpuApi.Metal,
            PerformanceDiagnosticsEnabled = true,
        };
        var frames = 0;
        SKPaintGLSurfaceEventArgs? last = null;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, e) =>
        {
            if (e.Surface.Context is GRContext { Backend: GRBackend.Metal } && e.BackendRenderTarget is not null)
            {
                frames++;
                last = e;
            }
        };
        view.PaintSurface += onPaint;
        var completed = 0;
        view.PageTurnCompleted += (_, e) => { if (e.Committed) completed++; };
        var host = await ShowHostAsync(window);
        var attached = Stopwatch.StartNew();
        var handler = Attach(host, view);
        var container = (UIView)handler.PlatformView;
        try
        {
            await WaitUntilAsync(() => frames > 0);
            var firstFrame = attached.Elapsed;
            await WaitUntilAsync(() => view.PageRenderer.Textures.CopyCount == 2);
            var metal = handler.Surface as PageMetalSurface
                ?? throw new InvalidOperationException($"The handler hosts {handler.Surface?.GetType().Name}, not the Metal surface.");
            Require(handler.SurfaceGpuApi == PageGpuApi.Metal, $"The Metal surface was recorded as {handler.SurfaceGpuApi}.");
            Require(container.Subviews.Length == 1 && ReferenceEquals(container.Subviews[0], metal.View)
                    && container.Subviews[0].Frame == container.Bounds,
                $"The container hosts {Describe(container)}, not the Metal view filling it.");
            Require(view.ActiveRenderBackend == PageRenderBackend.Gpu && handler.GpuPainted && !handler.GpuFailed
                    && view.RenderBackendFailure is null,
                $"Metal did not settle on the GPU: {view.ActiveRenderBackend}, {view.RenderBackendFailure}.");
            var canvasPixels = last!.Info.Size;
            Require(view.GRContext is { Backend: GRBackend.Metal } && view.CanvasSize == new SKSize(canvasPixels.Width, canvasPixels.Height)
                    && canvasPixels.Width >= 300,
                $"Context {view.GRContext?.Backend} and canvas {view.CanvasSize} ({canvasPixels}) were not forwarded.");
            Require(metal.View.Paused && metal.View.EnableSetNeedsDisplay && metal.TouchAttached,
                "The Metal view does not draw on demand or has no touch recognizer.");
            results.Add(FormattableString.Invariant(
                $"PASS R5 Metal hosts PageCurl's SKMetalView, paints with a Metal GRContext and uploads textures (first frame {firstFrame.TotalMilliseconds:F0} ms after attach)"));

            // Settling: one frame per display-clock tick; idle afterwards.
            view.ResetPerformanceSnapshot();
            var before = frames;
            Require(view.TryTurn(PageTurnDirection.Forward), "The Metal turn did not start.");
            await WaitUntilAsync(() => completed == 1);
            var turnFrames = frames - before;
            var turnAllocation = view.PerformanceSnapshot.MaxFrameAllocatedBytes;
            Require(turnFrames > 10, $"The Metal turn painted {turnFrames} frames.");

            // Touches (the recognizer's path) in pixels: a drag to a committed turn.
            view.ReduceMotion = true;
            var size = view.LastContentViewport.Size;
            var scale = (double)metal.View.ContentScaleFactor;
            CGPoint Points(float x, float y) => new(x / scale, y / scale);
            Require(metal.DeliverTouch(SKTouchAction.Pressed, 7, Points(size.X - 1, size.Y * 0.5f), true),
                "The view did not handle a press from the Metal surface.");
            metal.DeliverTouch(SKTouchAction.Moved, 7, Points(size.X * 0.1f, size.Y * 0.5f), true);
            metal.DeliverTouch(SKTouchAction.Released, 7, Points(size.X * 0.1f, size.Y * 0.5f), false);
            Require(completed == 2 && view.Controller.Snapshot.State == PageTurnState.Idle,
                $"The Metal drag completed {completed - 1} turns, state {view.Controller.Snapshot.State}.");
            view.ReduceMotion = false;

            // Pixel scaling as SkiaSharp's MAUI views: points with IgnorePixelScaling.
            view.IgnorePixelScaling = true;
            await WaitUntilAsync(() => last is { } e && e.Info.Width == 300 && e.RawInfo.Width == canvasPixels.Width);
            Require(view.CanvasSize.Width == 300, $"IgnorePixelScaling reported a {view.CanvasSize} canvas.");
            view.IgnorePixelScaling = false;
            await WaitUntilAsync(() => last is { } e && e.Info.Width == canvasPixels.Width && e.RawInfo.Width == canvasPixels.Width);

            // The view's render loop maps to MTKView's own loop.
            view.HasRenderLoop = true;
            Require(!metal.View.Paused && !metal.View.EnableSetNeedsDisplay, "HasRenderLoop did not start MTKView's loop.");
            var loopStart = frames;
            await WaitUntilAsync(() => frames - loopStart >= 3);
            view.HasRenderLoop = false;
            Require(metal.View.Paused && metal.View.EnableSetNeedsDisplay, "Clearing HasRenderLoop kept MTKView's loop.");

            // Idle: no frames without a request, once the recovery retry has run.
            var wait = RecoveryRetry - attached.Elapsed;
            if (wait > TimeSpan.Zero) await Task.Delay(wait);
            await Task.Delay(50);
            var idleStart = frames;
            await Task.Delay(250);
            Require(frames == idleStart, $"The idle Metal view painted {frames - idleStart} frames in 250 ms.");
            results.Add($"PASS R5 Metal settles on the display clock ({turnFrames} frames per turn, renderer max {turnAllocation} B per frame), takes touches in pixels, follows pixel scaling and the render loop, and paints nothing while idle");

            // Runtime switches: SkiaSharp's own GPU view, then Metal again.
            view.GpuApi = PageGpuApi.OpenGL;
            Require(handler.Surface is MauiRenderSurface && handler.SurfaceGpuApi == PageGpuApi.OpenGL
                    && container.Subviews.Length == 1 && container.Subviews[0] is SkiaSharp.Views.iOS.SKMetalView
                    && !ReferenceEquals(container.Subviews[0], metal.View),
                $"OpenGL did not restore SkiaSharp's GPU view: {Describe(container)}.");
            Require(!metal.TouchAttached && metal.View.Superview is null, "The released Metal surface kept its view or recognizer.");
            var glFrames = frames;
            await WaitUntilAsync(() => frames > glFrames);
            view.GpuApi = PageGpuApi.Metal;
            var again = handler.Surface as PageMetalSurface;
            Require(again is not null && !ReferenceEquals(again, metal), "Metal was not hosted again.");
            var metalFrames = frames;
            await WaitUntilAsync(() => frames > metalFrames && view.ActiveRenderBackend == PageRenderBackend.Gpu);
            results.Add("PASS R5 GpuApi switches at runtime between SkiaSharp's GPU view and the Metal surface");
        }
        finally
        {
            view.PaintSurface -= onPaint;
            Detach(window, host, view);
        }

        Require(container.Subviews.Length == 0 && handler.SurfaceGpuApi is null, "Teardown left a surface in the container.");
        Require(front.Handle != IntPtr.Zero && under.Handle != IntPtr.Zero, "Teardown disposed a caller image.");
        using (var pixels = front.PeekPixels()) Require(pixels is not null, "The caller's front image lost its pixels.");
        results.Add("PASS R5 Metal teardown removes the surface and keeps caller images");
    }

    private static async Task Forced_metal_resolves_auto(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.SeaGreen, SKColors.SeaGreen, 600, 800);
        var view = new PageTurnView { FrontImage = front };
        var frames = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, e) => { if (e.Surface.Context is GRContext { Backend: GRBackend.Metal }) frames++; };
        view.PaintSurface += onPaint;
        var host = await ShowHostAsync(window);
        var handler = Attach(host, view);
        try
        {
            await WaitUntilAsync(() => frames > 0);
            Require(view.GpuApi == PageGpuApi.Auto && handler.Surface is PageMetalSurface && handler.SurfaceGpuApi == PageGpuApi.Metal,
                $"Auto hosts {handler.Surface?.GetType().Name} for {handler.SurfaceGpuApi} with the fixture's Metal switch.");
            results.Add("PASS R5 forced Metal: Auto resolves to the Metal surface for every view");
        }
        finally
        {
            view.PaintSurface -= onPaint;
            Detach(window, host, view);
        }
    }

    // Programmatic turns of a 585 by 780 point page (1170 by 1560 pixels at
    // 2x) through SkiaSharp's own GPU view (on Mac Catalyst its MauiSKMetalView)
    // and the PageCurl Metal surface. Paint time is the view's paint handler;
    // the frame interval is the time between paints while the turn settles.
    private static async Task Metal_frame_timing(Window window, List<string> results, int rounds)
    {
        using var front = CreatePage(SKColors.IndianRed, SKColors.White, 1170, 1560);
        using var under = CreatePage(SKColors.SteelBlue, SKColors.White, 1170, 1560);
        var host = await ShowHostAsync(window, 585, 780);
        var configs = new (string Name, PageGpuApi Api)[]
        {
            ("skiasharp_view", PageGpuApi.OpenGL),
            ("pagecurl_metal", PageGpuApi.Metal),
        };
        var stats = configs.ToDictionary(config => config.Name, _ => new List<(double Avg, double Max, int Frames, double Ms, double Interval, double MaxInterval, long Alloc)>());
        var view = new PageTurnView { FrontImage = front, UnderPageImage = under, PerformanceDiagnosticsEnabled = true };
        var worst = 0d;
        var stamps = new List<long>(256);
        var recording = false;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, _) =>
        {
            if (!recording) return;
            worst = Math.Max(worst, view.PerformanceSnapshot.LastFrameMilliseconds);
            stamps.Add(Stopwatch.GetTimestamp());
        };
        view.PaintSurface += onPaint;
        var completed = 0;
        view.PageTurnCompleted += (_, _) => completed++;
        var handler = Attach(host, view);
        try
        {
            await WaitUntilAsync(() => view.PerformanceSnapshot.FrameCount > 0);
            var direction = PageTurnDirection.Forward;
            for (var round = 0; round < rounds; round++)
            {
                foreach (var config in configs)
                {
                    view.GpuApi = config.Api;
                    await WaitUntilAsync(() => handler.SurfaceGpuApi == config.Api);
                    await Task.Delay(150);
                    view.ResetPerformanceSnapshot();
                    worst = 0;
                    stamps.Clear();
                    recording = true;
                    var target = completed + 1;
                    var watch = Stopwatch.StartNew();
                    Require(view.TryTurn(direction), $"The {config.Name} timing turn did not start.");
                    await WaitUntilAsync(() => completed == target);
                    recording = false;
                    var snapshot = view.PerformanceSnapshot;
                    var intervals = new List<double>();
                    for (var i = 1; i < stamps.Count; i++) intervals.Add((stamps[i] - stamps[i - 1]) * 1000d / Stopwatch.Frequency);
                    stats[config.Name].Add((snapshot.AverageFrameMilliseconds, worst, (int)snapshot.FrameCount,
                        watch.Elapsed.TotalMilliseconds, intervals.Count == 0 ? 0 : intervals.Average(), intervals.Count == 0 ? 0 : intervals.Max(),
                        snapshot.MaxFrameAllocatedBytes));
                    direction = direction == PageTurnDirection.Forward ? PageTurnDirection.Backward : PageTurnDirection.Forward;
                }
            }
        }
        finally
        {
            view.PaintSurface -= onPaint;
            Detach(window, host, view);
        }

        string Line(string name)
        {
            var runs = stats[name];
            return FormattableString.Invariant(
                $"{name}: avg_ms={Median(runs.Select(run => run.Avg)):F2} max_ms={Median(runs.Select(run => run.Max)):F2} frames={Median(runs.Select(run => (double)run.Frames)):F0} turn_ms={Median(runs.Select(run => run.Ms)):F0} interval_ms={Median(runs.Select(run => run.Interval)):F2} max_interval_ms={Median(runs.Select(run => run.MaxInterval)):F2} max_alloc={runs.Max(run => run.Alloc)}");
        }

        results.Add($"PERF_R5 page=1170x1560 turns={rounds} median of turns {Line("skiasharp_view")} {Line("pagecurl_metal")}");
        results.Add("PASS R5 Metal frame timing recorded for SkiaSharp's GPU view and the Metal surface");
    }

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(value => value).ToArray();
        return sorted.Length == 0 ? 0 : sorted.Length % 2 == 1
            ? sorted[sorted.Length / 2]
            : (sorted[(sorted.Length / 2) - 1] + sorted[sorted.Length / 2]) / 2;
    }

    private static async Task<Grid> ShowHostAsync(Window window, double width = 300, double height = 400)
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
    private static PageTurnViewHandler Attach(Grid host, PageTurnView view)
    {
        var handler = new PageTurnViewHandler();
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
}
