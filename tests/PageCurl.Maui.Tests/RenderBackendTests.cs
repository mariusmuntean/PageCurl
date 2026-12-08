using System.ComponentModel;
using System.Diagnostics;
using System.Numerics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Hosting;
using PageCurl.Core;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls.Hosting;
using SkiaSharp.Views.Maui.Handlers;

namespace PageCurl.Maui.Tests;

/// <summary>
/// Plan item R4: the PageCurl handler's backend selection, switching and GPU
/// fallback (with fake surfaces, as the neutral target has no native views),
/// and the software renderer on CPU raster surfaces.
/// </summary>
internal static class RenderBackendTests
{
    private static readonly long Second = Stopwatch.Frequency;

    public static void RunAll()
    {
        Render_backend_property_defaults_and_validation();
        UsePageCurl_registers_the_handler_only_when_called();
        Auto_hosts_the_gpu_surface_and_routes_paint_touch_and_invalidation();
        Software_surface_draws_with_the_software_renderer_and_switches_at_runtime();
        Gpu_creation_failure_in_auto_falls_back_once_and_forced_gpu_throws();
        Gpu_frame_without_context_falls_back_on_the_ui_thread_once();
        Watchdog_falls_back_only_after_the_surface_was_shown_for_the_timeout();
        Watchdog_restarts_after_visibility_changes_and_ignores_stale_checks();
        Teardown_disposes_the_surface_and_keeps_caller_images();
        Disconnect_releases_the_surface_after_maui_cleared_the_platform_view();
        Software_renderer_defaults_follow_the_r4_measurements();
        Software_motion_frames_are_reduced_and_idle_frames_full_resolution();
        Software_frames_allocate_only_skia_vertex_wrappers();
    }

    private static void Render_backend_property_defaults_and_validation()
    {
        TestAssert.Equal(0, (int)PageRenderBackend.Auto);
        TestAssert.Equal(1, (int)PageRenderBackend.Gpu);
        TestAssert.Equal(2, (int)PageRenderBackend.Software);

        var view = new PageTurnView();
        TestAssert.Equal(PageRenderBackend.Auto, view.RenderBackend);
        TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
        TestAssert.Equal(PageRenderBackend.Auto, new PageCurlView().Renderer.RenderBackend);
        TestAssert.Equal(PageRenderBackend.Auto, new PageSpreadView().Overlay.RenderBackend);
        TestAssert.True(PageTurnView.ActiveRenderBackendProperty.IsReadOnly, "ActiveRenderBackend must be read-only.");
        // MAUI rejects (or ignores) writes through the public property.
        try { view.SetValue(PageTurnView.ActiveRenderBackendProperty, PageRenderBackend.Software); }
        catch (InvalidOperationException) { }
        TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);

        foreach (var invalid in new[] { (PageRenderBackend)(-1), (PageRenderBackend)3 })
        {
            try { view.RenderBackend = invalid; }
            catch (ArgumentException) { }
            TestAssert.Equal(PageRenderBackend.Auto, view.RenderBackend);
        }

        // Without the PageCurl handler the request changes nothing.
        view.RenderBackend = PageRenderBackend.Software;
        TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
        TestAssert.Equal(PageMeshTessellation.Grid, view.ActiveTessellation);
        TestAssert.Null(view.SoftwareRendererIfCreated, "A view without the PageCurl handler created a software renderer.");
    }

    private static void UsePageCurl_registers_the_handler_only_when_called()
    {
        TestAssert.Equal(typeof(SKGLViewHandler), HandlerTypeFor(typeof(PageTurnView), usePageCurl: false));
        TestAssert.Equal(typeof(PageTurnViewHandler), HandlerTypeFor(typeof(PageTurnView), usePageCurl: true));
        TestAssert.Equal(typeof(PageTurnViewHandler), HandlerTypeFor(typeof(PageTurnView), usePageCurl: true, pageCurlFirst: true));
        // Other SkiaSharp views keep SkiaSharp's handlers.
        TestAssert.Equal(typeof(SKGLViewHandler), HandlerTypeFor(typeof(SkiaSharp.Views.Maui.Controls.SKGLView), usePageCurl: true));
        TestAssert.Equal(typeof(SKCanvasViewHandler), HandlerTypeFor(typeof(SkiaSharp.Views.Maui.Controls.SKCanvasView), usePageCurl: true));
        var threw = false;
        try { PageCurlAppBuilderExtensions.UsePageCurl(null!); }
        catch (ArgumentNullException) { threw = true; }
        TestAssert.True(threw, "UsePageCurl accepted a null builder.");
    }

    private static Type? HandlerTypeFor(Type viewType, bool usePageCurl, bool pageCurlFirst = false)
    {
        var builder = MauiApp.CreateBuilder();
        if (usePageCurl && pageCurlFirst) builder.UsePageCurl();
        builder.UseSkiaSharp();
        if (usePageCurl && !pageCurlFirst) builder.UsePageCurl();
        using var app = builder.Build();
        var factory = (IMauiHandlersFactory)app.Services.GetService(typeof(IMauiHandlersFactory))!;
        return factory.GetHandlerType(viewType);
    }

    private static void Auto_hosts_the_gpu_surface_and_routes_paint_touch_and_invalidation()
    {
        using var scope = new DispatcherScope();
        using var front = Solid(SKColors.Red);
        var log = new SurfaceLog();
        var view = new PageTurnView { FrontImage = front, ReduceMotion = true };
        var handler = Connect(view, log, h => h.HasGpuContext = static _ => true);
        try
        {
            var gpu = log.Single(PageRenderBackend.Gpu);
            TestAssert.Same(gpu, handler.Surface!);
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
            TestAssert.True(gpu.Invalidations > 0, "Connecting did not request a first frame.");
            TestAssert.True(gpu.TouchEnabled, "The surface did not take the view's touch setting.");

            // InvalidateSurface reaches the hosted surface.
            var invalidations = gpu.Invalidations;
            view.InvalidateSurface();
            TestAssert.Equal(invalidations + 1, gpu.Invalidations);

            // A GPU frame is the view's own paint event, with the same arguments.
            using var target = SKSurface.Create(new SKImageInfo(100, 100));
            SKPaintGLSurfaceEventArgs? seen = null;
            view.PaintSurface += (_, e) => seen = e;
            var args = new SKPaintGLSurfaceEventArgs(target, null!, GRSurfaceOrigin.TopLeft, new SKImageInfo(100, 100));
            gpu.Host.OnGpuPaint(gpu, args);
            TestAssert.Same(args, seen!);
            TestAssert.True(handler.GpuPainted, "A GPU frame did not count as painted.");
            TestAssert.Equal(new Vector2(100, 100), view.LastCanvasSize);
            TestAssert.Equal(new SKSize(100, 100), view.CanvasSize);
            TestAssert.Equal(SKColors.Red, Pixel(target, 50, 50));
            TestAssert.Null(view.SoftwareRendererIfCreated, "A GPU frame created the software renderer.");

            // Touches from the surface drive the view's gesture and completion path.
            var completed = 0;
            view.PageTurnCompleted += (_, e) => { if (e.Committed) completed++; };
            var press = new SKTouchEventArgs(1, SKTouchAction.Pressed, new SKPoint(99, 50), true);
            gpu.Host.OnTouch(gpu, press);
            TestAssert.True(press.Handled, "The view did not handle a press routed from the surface.");
            TestAssert.Equal(PageTurnState.Dragging, view.Controller.Snapshot.State);
            gpu.Host.OnTouch(gpu, new SKTouchEventArgs(1, SKTouchAction.Moved, new SKPoint(10, 50), true));
            gpu.Host.OnTouch(gpu, new SKTouchEventArgs(1, SKTouchAction.Released, new SKPoint(10, 50), false));
            TestAssert.Equal(PageTurnState.Idle, view.Controller.Snapshot.State);
            TestAssert.Equal(1, completed);

            // The view's touch and pixel-scaling settings follow to the surface.
            view.EnableTouchEvents = false;
            TestAssert.False(gpu.TouchEnabled, "Disabling touch did not reach the surface.");
            var updates = gpu.Updates;
            view.IgnorePixelScaling = true;
            TestAssert.Equal(updates + 1, gpu.Updates);
            TestAssert.Equal(1, log.Created.Count);
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Software_surface_draws_with_the_software_renderer_and_switches_at_runtime()
    {
        using var scope = new DispatcherScope();
        using var front = Solid(SKColors.Red);
        using var under = Solid(SKColors.Blue);
        var log = new SurfaceLog();
        var view = new PageTurnView { FrontImage = front, UnderPageImage = under, RenderBackend = PageRenderBackend.Software };
        var activeChanges = new List<PageRenderBackend>();
        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PageTurnView.ActiveRenderBackend)) activeChanges.Add(view.ActiveRenderBackend);
        };
        var handler = Connect(view, log);
        try
        {
            var software = log.Single(PageRenderBackend.Software);
            TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
            TestAssert.Equal(PageMeshTessellation.Adaptive, view.ActiveTessellation);
            TestAssert.Equal(PageMeshTessellation.Grid, view.PageRenderer.Tessellation);
            TestAssert.False(handler.WatchdogPending, "A software surface armed the GPU watchdog.");

            // Idle frame: full resolution, raised as the view's paint event with
            // a raster surface and no render target.
            var info = new SKImageInfo(100, 100);
            using var target = SKSurface.Create(info);
            SKPaintGLSurfaceEventArgs? seen = null;
            view.PaintSurface += (_, e) => seen = e;
            software.Host.OnSoftwarePaint(software, new SKPaintSurfaceEventArgs(target, info));
            TestAssert.NotNull(seen, "A software frame did not raise PaintSurface.");
            TestAssert.Same(target, seen!.Surface);
            TestAssert.Null(seen.Surface.Context, "A software frame reported a GPU context.");
            TestAssert.Null(seen.BackendRenderTarget, "A software frame reported a render target.");
            TestAssert.Equal(new SKSize(100, 100), view.CanvasSize);
            TestAssert.Equal(new Vector2(100, 100), view.LastCanvasSize);
            var renderer = view.SoftwareRendererIfCreated!;
            TestAssert.Equal(1f, renderer.LastFrameScale);
            TestAssert.Equal(SKColors.Red, Pixel(target, 50, 50));

            // A drag in motion: half resolution, adaptive mesh, owned surface.
            TestAssert.True(view.TryBeginInteraction(new Vector2(99, 50), new Vector2(100, 100), PageAnchor.Auto));
            view.UpdateInteraction(new Vector2(40, 50));
            software.Host.OnSoftwarePaint(software, new SKPaintSurfaceEventArgs(target, info));
            TestAssert.Equal(0.5f, renderer.LastFrameScale);
            TestAssert.Equal(new SKSizeI(50, 50), renderer.MotionSurfaceSize);
            TestAssert.True(renderer.Renderer.LastFrameUsedAdaptiveMesh, "The software frame did not draw an adaptive mesh.");
            TestAssert.False(view.PageRenderer.LastFrameUsedAdaptiveMesh, "The GPU renderer drew a software frame.");

            // Back to idle: the next frame is full resolution again.
            view.CancelInteraction();
            software.Host.OnSoftwarePaint(software, new SKPaintSurfaceEventArgs(target, info));
            TestAssert.Equal(1f, renderer.LastFrameScale);
            TestAssert.Equal(SKColors.Red, Pixel(target, 50, 50));

            // Runtime switches replace the surface once per change.
            view.RenderBackend = PageRenderBackend.Gpu;
            TestAssert.True(software.Disposed, "Switching to the GPU kept the raster surface.");
            var gpu = log.Single(PageRenderBackend.Gpu);
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
            TestAssert.Equal(PageMeshTessellation.Grid, view.ActiveTessellation);
            TestAssert.Equal(SKSizeI.Empty, renderer.MotionSurfaceSize);
            view.RenderBackend = PageRenderBackend.Gpu;
            TestAssert.Equal(2, log.Created.Count);
            view.RenderBackend = PageRenderBackend.Auto;
            TestAssert.Equal(2, log.Created.Count);
            TestAssert.False(gpu.Disposed, "Auto replaced a working GPU surface.");
            view.RenderBackend = PageRenderBackend.Software;
            TestAssert.True(gpu.Disposed, "Switching to software kept the GPU surface.");
            TestAssert.Equal(3, log.Created.Count);
            TestAssert.Equal(PageRenderBackend.Software, log.Created[2].Backend);

            // A late frame from a replaced surface is ignored.
            seen = null;
            software.Host.OnSoftwarePaint(software, new SKPaintSurfaceEventArgs(target, info));
            TestAssert.Null(seen, "A replaced surface still painted the view.");
            TestAssert.Equal(
                string.Join(",", new[] { PageRenderBackend.Software, PageRenderBackend.Gpu, PageRenderBackend.Software }),
                string.Join(",", activeChanges));
            TestAssert.Null(view.RenderBackendFailure, "Requested switches recorded a failure.");
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Gpu_creation_failure_in_auto_falls_back_once_and_forced_gpu_throws()
    {
        using var scope = new DispatcherScope();
        var log = new SurfaceLog { Fail = backend => backend == PageRenderBackend.Gpu };
        var view = new PageTurnView();
        var handler = Connect(view, log);
        try
        {
            log.Single(PageRenderBackend.Software);
            TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
            TestAssert.True(handler.GpuFailed, "A failed GPU surface was not recorded.");
            TestAssert.True(view.RenderBackendFailure?.Contains("could not be created", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {view.RenderBackendFailure}");

            // Auto stays on the CPU for this connection.
            view.InvalidateSurface();
            TestAssert.Equal(1, log.Created.Count);

            // Forcing the GPU reports the error and keeps the working surface.
            var threw = false;
            try { view.RenderBackend = PageRenderBackend.Gpu; }
            catch (InvalidOperationException) { threw = true; }
            TestAssert.True(threw, "A forced GPU surface that cannot be created did not throw.");
            TestAssert.Same(log.Created[0], handler.Surface!);
            TestAssert.False(log.Created[0].Disposed, "A failed switch disposed the working surface.");
            TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
        }
        finally
        {
            view.Handler = null;
        }

        // A reconnection tries the GPU again.
        log.Fail = null;
        view.RenderBackend = PageRenderBackend.Auto;
        var reconnected = Connect(view, log);
        try
        {
            TestAssert.Equal(PageRenderBackend.Gpu, reconnected.Surface!.Backend);
            TestAssert.False(reconnected.GpuFailed, "A new connection inherited the GPU failure.");
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Gpu_frame_without_context_falls_back_on_the_ui_thread_once()
    {
        using var scope = new DispatcherScope();
        using var target = SKSurface.Create(new SKImageInfo(40, 40));
        var args = new SKPaintGLSurfaceEventArgs(target, null!, GRSurfaceOrigin.TopLeft, new SKImageInfo(40, 40));
        var log = new SurfaceLog();
        var view = new PageTurnView();
        var handler = Connect(view, log);
        try
        {
            var gpu = log.Single(PageRenderBackend.Gpu);
            var painted = 0;
            view.PaintSurface += (_, _) => painted++;
            gpu.Host.OnGpuPaint(gpu, args);
            gpu.Host.OnGpuPaint(gpu, args);
            TestAssert.Equal(0, painted);
            // The switch never happens inside the surface's own draw.
            TestAssert.False(gpu.Disposed, "The GPU surface was torn down inside its paint callback.");
            TestAssert.Equal(2, scope.Dispatcher.Posted.Count);
            scope.Dispatcher.RunPosted();
            TestAssert.True(gpu.Disposed, "The failed GPU surface was kept.");
            log.Single(PageRenderBackend.Software);
            TestAssert.Equal(2, log.Created.Count);
            TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
            TestAssert.True(view.RenderBackendFailure?.Contains("without a GPU context", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {view.RenderBackendFailure}");

            // Late frames from the old surface neither paint nor switch again.
            gpu.Host.OnGpuPaint(gpu, args);
            scope.Dispatcher.RunPosted();
            TestAssert.Equal(2, log.Created.Count);
            TestAssert.Equal(0, painted);
            TestAssert.False(handler.GpuPainted);
        }
        finally
        {
            view.Handler = null;
        }

        // A forced GPU records the failure without switching.
        var forcedLog = new SurfaceLog();
        var forced = new PageTurnView { RenderBackend = PageRenderBackend.Gpu };
        Connect(forced, forcedLog);
        try
        {
            var gpu = forcedLog.Single(PageRenderBackend.Gpu);
            gpu.Host.OnGpuPaint(gpu, args);
            scope.Dispatcher.RunPosted();
            TestAssert.False(gpu.Disposed, "A forced GPU surface was replaced.");
            TestAssert.Equal(1, forcedLog.Created.Count);
            TestAssert.Equal(PageRenderBackend.Gpu, forced.ActiveRenderBackend);
            TestAssert.NotNull(forced.RenderBackendFailure, "A forced GPU failure was not recorded.");
        }
        finally
        {
            forced.Handler = null;
        }
    }

    private static void Watchdog_falls_back_only_after_the_surface_was_shown_for_the_timeout()
    {
        using var scope = new DispatcherScope();
        var timeout = PageTurnViewHandler.GpuFirstPaintTimeout;
        TestAssert.Equal(TimeSpan.FromSeconds(3), PageTurnViewHandler.DefaultGpuFirstPaintTimeout);
        TestAssert.Equal(PageTurnViewHandler.DefaultGpuFirstPaintTimeout, timeout);

        // Shown for the whole timeout without a frame: one switch.
        {
            var clock = new WatchdogClock();
            var log = new SurfaceLog();
            var view = new PageTurnView();
            Connect(view, log, clock.Configure);
            try
            {
                TestAssert.Equal(0, clock.Pending.Count);
                clock.Shown = true;
                view.InvalidateSurface();
                view.InvalidateSurface();
                TestAssert.Equal(1, clock.Pending.Count);
                TestAssert.Equal(timeout, clock.Pending[0].Delay);
                clock.Now += 3 * Second;
                clock.FireNext();
                TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
                TestAssert.True(view.RenderBackendFailure?.Contains("did not paint within 3 s", StringComparison.Ordinal) == true,
                    $"Unexpected failure reason: {view.RenderBackendFailure}");
                TestAssert.Equal(2, log.Created.Count);
                view.InvalidateSurface();
                TestAssert.Equal(0, clock.Pending.Count);
            }
            finally
            {
                view.Handler = null;
            }
        }

        // A GPU frame before the deadline ends the watch.
        {
            var clock = new WatchdogClock { Shown = true };
            var log = new SurfaceLog();
            var view = new PageTurnView();
            var handler = Connect(view, log, h =>
            {
                clock.Configure(h);
                h.HasGpuContext = static _ => true;
            });
            try
            {
                TestAssert.Equal(1, clock.Pending.Count);
                var gpu = log.Single(PageRenderBackend.Gpu);
                using var target = SKSurface.Create(new SKImageInfo(10, 10));
                gpu.Host.OnGpuPaint(gpu, new SKPaintGLSurfaceEventArgs(target, null!, GRSurfaceOrigin.TopLeft, new SKImageInfo(10, 10)));
                clock.Now += 10 * Second;
                clock.FireNext();
                TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
                TestAssert.False(handler.GpuFailed);
                view.InvalidateSurface();
                TestAssert.Equal(0, clock.Pending.Count);
            }
            finally
            {
                view.Handler = null;
            }
        }

        // Forced GPU and software requests run no watchdog.
        foreach (var backend in new[] { PageRenderBackend.Gpu, PageRenderBackend.Software })
        {
            var clock = new WatchdogClock { Shown = true };
            var view = new PageTurnView { RenderBackend = backend };
            Connect(view, new SurfaceLog(), clock.Configure);
            try
            {
                view.InvalidateSurface();
                TestAssert.Equal(0, clock.Pending.Count);
            }
            finally
            {
                view.Handler = null;
            }
        }
    }

    private static void Watchdog_restarts_after_visibility_changes_and_ignores_stale_checks()
    {
        using var scope = new DispatcherScope();

        // Hidden when the check runs: no switch; shown again: a full new timeout.
        {
            var clock = new WatchdogClock { Shown = true };
            var log = new SurfaceLog();
            var view = new PageTurnView();
            Connect(view, log, clock.Configure);
            try
            {
                TestAssert.Equal(1, clock.Pending.Count);
                clock.Now += 3 * Second;
                clock.Shown = false;
                clock.FireNext();
                TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
                TestAssert.Equal(0, clock.Pending.Count);
                view.InvalidateSurface();
                TestAssert.Equal(0, clock.Pending.Count);
                clock.Shown = true;
                clock.Now += 1 * Second;
                view.InvalidateSurface();
                TestAssert.Equal(PageTurnViewHandler.GpuFirstPaintTimeout, clock.Pending.Single().Delay);
                clock.Now += 2 * Second;
                clock.FireNext();
                TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
                TestAssert.Equal(TimeSpan.FromSeconds(1), clock.Pending.Single().Delay);
                clock.Now += 1 * Second;
                clock.FireNext();
                TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
            }
            finally
            {
                view.Handler = null;
            }
        }

        // Toggling the view's visibility restarts the window at the next check.
        {
            var clock = new WatchdogClock { Shown = true };
            var view = new PageTurnView();
            Connect(view, new SurfaceLog(), clock.Configure);
            try
            {
                clock.Now += 2 * Second;
                view.IsVisible = false;
                view.IsVisible = true;
                TestAssert.Equal(1, clock.Pending.Count);
                clock.Now += 1 * Second;
                clock.FireNext();
                TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
                TestAssert.Equal(PageTurnViewHandler.GpuFirstPaintTimeout, clock.Pending.Single().Delay);
                clock.Now += 3 * Second;
                clock.FireNext();
                TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
            }
            finally
            {
                view.Handler = null;
            }
        }

        // A check scheduled before teardown does nothing afterwards.
        {
            var clock = new WatchdogClock { Shown = true };
            var log = new SurfaceLog();
            var view = new PageTurnView();
            Connect(view, log, clock.Configure);
            TestAssert.Equal(1, clock.Pending.Count);
            view.Handler = null;
            TestAssert.True(log.Created.Single().Disposed, "Teardown kept the GPU surface.");
            clock.Now += 5 * Second;
            clock.FireNext();
            TestAssert.Equal(1, log.Created.Count);
            TestAssert.Null(view.RenderBackendFailure, "A stale check recorded a failure.");
        }
    }

    private static void Teardown_disposes_the_surface_and_keeps_caller_images()
    {
        using var scope = new DispatcherScope();
        using var front = Solid(SKColors.Red);
        using var back = Solid(SKColors.Green);
        using var under = Solid(SKColors.Blue);
        var log = new SurfaceLog();
        var view = new PageTurnView
        {
            FrontImage = front,
            BackImage = back,
            UnderPageImage = under,
            BacksideMode = PageBacksideMode.CustomContent,
            RenderBackend = PageRenderBackend.Software,
        };
        Connect(view, log);
        var software = log.Single(PageRenderBackend.Software);
        var info = new SKImageInfo(100, 100);
        using var target = SKSurface.Create(info);
        TestAssert.True(view.TryBeginInteraction(new Vector2(99, 50), new Vector2(100, 100), PageAnchor.Auto));
        view.UpdateInteraction(new Vector2(30, 50));
        software.Host.OnSoftwarePaint(software, new SKPaintSurfaceEventArgs(target, info));
        var renderer = view.SoftwareRendererIfCreated!;
        TestAssert.Equal(new SKSizeI(50, 50), renderer.MotionSurfaceSize);

        view.Handler = null;
        TestAssert.True(software.Disposed, "Teardown kept the raster surface.");
        TestAssert.Equal(SKSizeI.Empty, renderer.MotionSurfaceSize);
        TestAssert.Equal(PageTurnState.Idle, view.Controller.Snapshot.State);
        foreach (var image in new[] { front, back, under })
        {
            TestAssert.True(image.Handle != IntPtr.Zero, "Teardown disposed a caller image.");
            using var pixels = image.PeekPixels();
            TestAssert.NotNull(pixels, "A caller image lost its pixels.");
        }

        // Requests after teardown do nothing until a handler connects again.
        view.RenderBackend = PageRenderBackend.Gpu;
        TestAssert.Equal(1, log.Created.Count);
    }

    // MAUI clears the handler's PlatformView before it calls DisconnectHandler,
    // and the typed property then throws. The Benchmark mesh picker disconnects
    // a replaced view this way; on Android and Windows the release read it and
    // threw "PlatformView cannot be null here", leaving the surface hosted.
    private static void Disconnect_releases_the_surface_after_maui_cleared_the_platform_view()
    {
        using var scope = new DispatcherScope();
        foreach (var backend in new[] { PageRenderBackend.Auto, PageRenderBackend.Gpu, PageRenderBackend.Software })
        {
            var log = new SurfaceLog();
            var view = new PageTurnView { RenderBackend = backend };
            var handler = Connect(view, log);
            var surface = log.Created.Single();
            TestAssert.NotNull(((IElementHandler)handler).PlatformView, "The handler connected without a native view.");
            var releasedAfterClear = false;
            surface.Disposing = () =>
            {
                var typedPropertyThrows = false;
                try { _ = handler.PlatformView; }
                catch (InvalidOperationException) { typedPropertyThrows = true; }
                releasedAfterClear = ((IElementHandler)handler).PlatformView is null && typedPropertyThrows;
            };

            view.Handler?.DisconnectHandler();
            TestAssert.True(surface.Disposed, $"Disconnect kept the {surface.Backend} surface.");
            TestAssert.True(releasedAfterClear, "The surface was released before MAUI cleared PlatformView; this check no longer covers disconnect.");
            TestAssert.Null(handler.Surface, "The handler still reports the released surface.");
            TestAssert.Null(handler.SurfaceGpuApi);
            TestAssert.False(handler.WatchdogPending, "Disconnect left a watchdog check pending.");
            TestAssert.Null(view.Handler, "Disconnect left the view attached to its handler.");
            TestAssert.Null(view.ActiveFrameClock);

            // Requests after the disconnect create nothing.
            view.RenderBackend = backend == PageRenderBackend.Software ? PageRenderBackend.Gpu : PageRenderBackend.Software;
            view.InvalidateSurface();
            TestAssert.Equal(1, log.Created.Count);
        }
    }

    private static void Software_renderer_defaults_follow_the_r4_measurements()
    {
        TestAssert.Equal(0.5f, PageSoftwareRenderer.MotionScaleDefault);
        TestAssert.Equal(PageMeshTessellation.Adaptive, PageSoftwareRenderer.AutoTessellation);
        // R4 measured cone wedges no slower than the grid at the motion scale.
        TestAssert.False(PageSoftwareRenderer.GridForPinnedCornersByDefault, "Software cones must use wedges.");

        var renderer = new PageSoftwareRenderer(new PageCurlOptions());
        TestAssert.Equal(PageMeshTessellation.Adaptive, renderer.Tessellation);
        TestAssert.False(renderer.GridForPinnedCorners);
        TestAssert.False(renderer.Renderer.UseMipmaps, "The software renderer samples mipmaps.");
        TestAssert.False(renderer.Renderer.PreUploadTextures, "The software renderer uploads textures.");
        TestAssert.Equal(renderer.Renderer.AdaptiveMeshBuffer!.FrontVertices.Length, renderer.Renderer.SkiaVertexCapacity);
        TestAssert.Equal(PageMeshTessellation.Grid, new PageSoftwareRenderer(new PageCurlOptions { Tessellation = PageMeshTessellation.Grid }).Tessellation);
        TestAssert.Equal(PageMeshTessellation.Adaptive, new PageSoftwareRenderer(new PageCurlOptions { Tessellation = PageMeshTessellation.Adaptive }).Tessellation);
        TestAssert.True(new PageCurlRenderer(new PageCurlOptions()).UseMipmaps, "The GPU renderer lost its mipmaps.");

        // The measured alternative: adaptive strips, grid cones.
        var options = new PageCurlOptions();
        var mixed = new PageSoftwareRenderer(options, gridForPinnedCorners: true) { MotionScale = 1 };
        TestAssert.True(mixed.GridForPinnedCorners);
        TestAssert.False(new PageSoftwareRenderer(new PageCurlOptions { Tessellation = PageMeshTessellation.Adaptive }, true).GridForPinnedCorners,
            "An explicit Adaptive option was overridden.");
        using var front = Solid(SKColors.Red);
        var info = new SKImageInfo(100, 100);
        using var surface = SKSurface.Create(info);
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(100, 100));
        mixed.Render(surface.Canvas, info, Frame(options, viewport, front, PageAnchor.TopLeft, new(99, 80), new(60, 60)));
        TestAssert.False(mixed.Renderer.LastFrameUsedAdaptiveMesh, "Grid cones drew wedges.");
        mixed.Render(surface.Canvas, info, Frame(options, viewport, front, PageAnchor.Left, new(99, 50), new(40, 50)));
        TestAssert.True(mixed.Renderer.LastFrameUsedAdaptiveMesh, "Grid cones also drew edge turns from the grid.");
        mixed.ReleaseResources();
    }

    // Turns in motion are drawn into a half-size owned surface and replicated
    // two by two; idle frames are the full-resolution frame. A misplaced or
    // mis-scaled low-resolution frame differs from the full one over large
    // areas; texture aliasing and antialiasing only along detail and edges.
    private static void Software_motion_frames_are_reduced_and_idle_frames_full_resolution()
    {
        const int width = 120;
        const int height = 160;
        using var front = Pattern(SKColors.White, new SKColor(0x1C, 0x2A, 0x48));
        using var under = Pattern(new SKColor(0xFF, 0xF0, 0xF0), new SKColor(0x5A, 0x16, 0x16));
        var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(width, height));
        var cases = new (string Name, PageAnchor Anchor, Vector2 Grab, Vector2 Pointer)[]
        {
            ("edge left", PageAnchor.Left, new(width, height * 0.5f), new(width * 0.4f, height * 0.5f)),
            ("edge top", PageAnchor.Top, new(width * 0.5f, height), new(width * 0.5f, height * 0.4f)),
            ("diagonal", PageAnchor.Left, new(width, height * 0.75f), new(width * 0.4f, height * 0.45f)),
            ("corner", PageAnchor.TopLeft, new(width, height * 0.8f), new(width * 0.6f, height * 0.6f)),
        };
        var worst = 0d;
        foreach (var (name, anchor, grab, pointer) in cases)
        {
            var options = new PageCurlOptions();
            var frame = Frame(options, viewport, front, anchor, grab, pointer, under);
            using var full = SKSurface.Create(info);
            using var motion = SKSurface.Create(info);
            var fullRenderer = new PageSoftwareRenderer(options) { MotionScale = 1 };
            var motionRenderer = new PageSoftwareRenderer(options);
            fullRenderer.Render(full.Canvas, info, frame);
            motion.Canvas.Clear(SKColors.Magenta);
            motionRenderer.Render(motion.Canvas, info, frame);
            TestAssert.Equal(1f, fullRenderer.LastFrameScale);
            TestAssert.Equal(0.5f, motionRenderer.LastFrameScale);
            TestAssert.Equal(new SKSizeI(width / 2, height / 2), motionRenderer.MotionSurfaceSize);

            var fullPixels = Read(full, info);
            var motionPixels = Read(motion, info);
            long sum = 0;
            for (var y = 0; y < height; y++)
            {
                for (var x = 0; x < width; x++)
                {
                    var value = motionPixels[(y * width) + x];
                    TestAssert.True(value != SKColors.Magenta, $"{name}: pixel {x},{y} was not drawn.");
                    // Pixel replication: every pixel equals the top-left of its 2 by 2 block.
                    TestAssert.Equal(motionPixels[((y & ~1) * width) + (x & ~1)], value);
                    var expected = fullPixels[(y * width) + x];
                    sum += Math.Abs(value.Red - expected.Red) + Math.Abs(value.Green - expected.Green) + Math.Abs(value.Blue - expected.Blue);
                }
            }

            var mean = sum / (3d * width * height);
            worst = Math.Max(worst, mean);
            TestAssert.True(mean < 12, $"{name}: motion frame differs from the full frame by {mean:F2} levels on average.");

            // The same renderer draws idle frames at full resolution, identical
            // to the full-resolution renderer.
            var idle = Frame(options, viewport, front, null, default, default, under);
            using var idleFull = SKSurface.Create(info);
            using var idleMotion = SKSurface.Create(info);
            fullRenderer.Render(idleFull.Canvas, info, idle);
            motionRenderer.Render(idleMotion.Canvas, info, idle);
            TestAssert.Equal(1f, motionRenderer.LastFrameScale);
            var a = Read(idleFull, info);
            var b = Read(idleMotion, info);
            for (var i = 0; i < a.Length; i++) TestAssert.Equal(a[i], b[i]);
            TestAssert.True(front.Handle != IntPtr.Zero && under.Handle != IntPtr.Zero);
            fullRenderer.ReleaseResources();
            motionRenderer.ReleaseResources();
            TestAssert.Equal(SKSizeI.Empty, motionRenderer.MotionSurfaceSize);
        }

        Console.WriteLine($"SOFTWARE motion-vs-full worst mean difference {worst:F2} levels");

        // Odd sizes round the owned surface up and still cover every pixel.
        var oddInfo = new SKImageInfo(101, 77, SKColorType.Rgba8888, SKAlphaType.Premul);
        var oddOptions = new PageCurlOptions();
        var odd = new PageSoftwareRenderer(oddOptions);
        using var oddSurface = SKSurface.Create(oddInfo);
        oddSurface.Canvas.Clear(SKColors.Magenta);
        odd.Render(oddSurface.Canvas, oddInfo, Frame(oddOptions, new PageViewportRect(Vector2.Zero, new Vector2(101, 77)), front,
            PageAnchor.Left, new(100, 38), new(50, 38), under));
        TestAssert.Equal(new SKSizeI(51, 39), odd.MotionSurfaceSize);
        foreach (var pixel in Read(oddSurface, oddInfo)) TestAssert.True(pixel != SKColors.Magenta, "An odd-sized motion frame left a pixel undrawn.");
        odd.ReleaseResources();
    }

    private static void Software_frames_allocate_only_skia_vertex_wrappers()
    {
        var options = new PageCurlOptions();
        var renderer = new PageSoftwareRenderer(options);
        using var front = Solid(SKColors.Red);
        using var under = Solid(SKColors.Blue);
        var info = new SKImageInfo(120, 160);
        using var surface = SKSurface.Create(info);
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(120, 160));
        var active = Frame(options, viewport, front, PageAnchor.Auto, new(119, 80), new(40, 100), under);
        var idle = Frame(options, viewport, front, null, default, default, under);
        for (var i = 0; i < 5; i++)
        {
            renderer.Render(surface.Canvas, info, active);
            renderer.Render(surface.Canvas, info, idle);
        }

        var points = new SKPoint[renderer.Renderer.SkiaVertexCapacity];
        var colors = new SKColor[points.Length];
        SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
        long wrapperBytes;
        long activeBytes = 0;
        long idleBytes = 0;
        using (AllocationWindow.Begin())
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
            wrapperBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            for (var i = 0; i < 50; i++)
            {
                before = GC.GetAllocatedBytesForCurrentThread();
                renderer.Render(surface.Canvas, info, active);
                activeBytes = Math.Max(activeBytes, GC.GetAllocatedBytesForCurrentThread() - before);
                before = GC.GetAllocatedBytesForCurrentThread();
                renderer.Render(surface.Canvas, info, idle);
                idleBytes = Math.Max(idleBytes, GC.GetAllocatedBytesForCurrentThread() - before);
            }
        }

        TestAssert.True(activeBytes <= 2 * wrapperBytes,
            $"Software motion frame allocated {activeBytes} bytes; two vertex wrappers use {2 * wrapperBytes}.");
        TestAssert.Equal(0L, idleBytes);
        renderer.ReleaseResources();
    }

    private static PageCurlRenderFrame Frame(
        PageCurlOptions options,
        PageViewportRect viewport,
        SKImage front,
        PageAnchor? anchor,
        Vector2 grab,
        Vector2 pointer,
        SKImage? under = null)
    {
        var controller = new PageTurnController(options);
        if (anchor is { } a)
        {
            TestAssert.True(controller.BeginDrag(grab, viewport.Size, a), "Drag did not start.");
            controller.UpdateDrag(pointer);
        }

        var snapshot = controller.Snapshot;
        return new PageCurlRenderFrame(
            new SKColor(0xEB, 0xEB, 0xEB),
            viewport,
            front,
            null,
            under,
            null,
            PageBacksideMode.MirroredFront,
            0.82f,
            SKColors.White,
            snapshot,
            snapshot.State == PageTurnState.Idle ? default : controller.GetCurlPose(viewport.Size));
    }

    private static PageTurnViewHandler Connect(PageTurnView view, SurfaceLog log, Action<PageTurnViewHandler>? configure = null)
    {
        var handler = new PageTurnViewHandler
        {
            SurfaceFactory = log.Create,
            IsShownProvider = static () => false,
            ScheduleWatchdog = static (_, _) => throw new InvalidOperationException("Unexpected watchdog."),
        };
        configure?.Invoke(handler);
        handler.SetMauiContext(new TestMauiContext());
        view.Handler = handler;
        return handler;
    }

    private static SKColor Pixel(SKSurface surface, int x, int y)
    {
        var info = new SKImageInfo(1, 1, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var bitmap = new SKBitmap(info);
        TestAssert.True(surface.ReadPixels(info, bitmap.GetPixels(), info.RowBytes, x, y));
        return bitmap.GetPixel(0, 0);
    }

    private static SKColor[] Read(SKSurface surface, SKImageInfo info)
    {
        using var bitmap = new SKBitmap(info);
        TestAssert.True(surface.ReadPixels(info, bitmap.GetPixels(), info.RowBytes, 0, 0));
        var colors = new SKColor[info.Width * info.Height];
        for (var y = 0; y < info.Height; y++)
        {
            for (var x = 0; x < info.Width; x++) colors[(y * info.Width) + x] = bitmap.GetPixel(x, y);
        }

        return colors;
    }

    private static SKImage Solid(SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));
        surface.Canvas.Clear(color);
        return surface.Snapshot();
    }

    // A 2x page: 16 px checkerboard, as in the goldens, without fine stripes.
    private static SKImage Pattern(SKColor paper, SKColor ink)
    {
        var info = new SKImageInfo(240, 320, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        surface.Canvas.Clear(paper);
        using var fill = new SKPaint { Color = ink.WithAlpha(60), IsAntialias = false };
        for (var y = 0; y < info.Height; y += 16)
        {
            for (var x = (y / 16 % 2) * 16; x < info.Width; x += 32) surface.Canvas.DrawRect(x, y, 16, 16, fill);
        }

        return surface.Snapshot();
    }

    private sealed class SurfaceLog
    {
        public List<FakeSurface> Created { get; } = new();

        public Func<PageRenderBackend, bool>? Fail { get; set; }

        public IPageRenderSurface Create(PageRenderBackend backend, IPageRenderSurfaceHost host, IMauiContext context, PageTurnView owner)
        {
            TestAssert.NotNull(context, "The handler created a surface without a MAUI context.");
            if (Fail?.Invoke(backend) == true) throw new InvalidOperationException($"No {backend} surface.");
            var surface = new FakeSurface(backend, host);
            Created.Add(surface);
            return surface;
        }

        public FakeSurface Single(PageRenderBackend backend)
        {
            var live = Created.Where(surface => !surface.Disposed).ToList();
            TestAssert.Equal(1, live.Count);
            TestAssert.Equal(backend, live[0].Backend);
            return live[0];
        }
    }

    private sealed class FakeSurface(PageRenderBackend backend, IPageRenderSurfaceHost host) : IPageRenderSurface
    {
        public PageRenderBackend Backend => backend;

        public object? PlatformView { get; } = new();

        public IPageRenderSurfaceHost Host => host;

        public int Invalidations { get; private set; }

        public int Updates { get; private set; }

        public bool TouchEnabled { get; private set; }

        public bool Disposed { get; private set; }

        public void Invalidate()
        {
            TestAssert.False(Disposed, "A disposed surface was invalidated.");
            Invalidations++;
        }

        public void Update(PageTurnView owner)
        {
            Updates++;
            TouchEnabled = owner.EnableTouchEvents;
        }

        public Action? Disposing { get; set; }

        public void Dispose()
        {
            Disposing?.Invoke();
            Disposed = true;
        }
    }

    private sealed class WatchdogClock
    {
        public long Now { get; set; } = 1000 * Second;

        public bool Shown { get; set; }

        public List<(TimeSpan Delay, Action Action)> Pending { get; } = new();

        public void Configure(PageTurnViewHandler handler)
        {
            handler.Timestamp = () => Now;
            handler.IsShownProvider = () => Shown;
            handler.ScheduleWatchdog = (delay, action) => Pending.Add((delay, action));
        }

        public void FireNext()
        {
            TestAssert.True(Pending.Count > 0, "No watchdog check was scheduled.");
            var next = Pending[0];
            Pending.RemoveAt(0);
            next.Action();
        }
    }

    private sealed class TestMauiContext : IMauiContext
    {
        public IServiceProvider Services { get; } = new EmptyServices();

        public IMauiHandlersFactory Handlers => throw new NotSupportedException();

        private sealed class EmptyServices : IServiceProvider
        {
            public object? GetService(Type serviceType) => null;
        }
    }

    private sealed class DispatcherScope : IDisposable
    {
        private readonly IDispatcherProvider _previous = DispatcherProvider.Current;

        public DispatcherScope()
        {
            DispatcherProvider.SetCurrent(new Provider(Dispatcher));
        }

        public ManualDispatcher Dispatcher { get; } = new();

        public void Dispose() => DispatcherProvider.SetCurrent(_previous);

        private sealed class Provider(IDispatcher dispatcher) : IDispatcherProvider
        {
            public IDispatcher GetForCurrentThread() => dispatcher;
        }
    }

    private sealed class ManualDispatcher : IDispatcher
    {
        public Queue<Action> Posted { get; } = new();

        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            Posted.Enqueue(action);
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => new IdleTimer();

        public void RunPosted()
        {
            while (Posted.Count > 0) Posted.Dequeue()();
        }

        private sealed class IdleTimer : IDispatcherTimer
        {
            public TimeSpan Interval { get; set; }

            public bool IsRepeating { get; set; }

            public bool IsRunning { get; private set; }

            public event EventHandler? Tick { add { } remove { } }

            public void Start() => IsRunning = true;

            public void Stop() => IsRunning = false;
        }
    }
}
