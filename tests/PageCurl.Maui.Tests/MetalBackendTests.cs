using System.Diagnostics;
using System.Numerics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using PageCurl.Core;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PageCurl.Maui.Tests;

/// <summary>
/// Plan item R5: the opt-in Metal GPU surface. The neutral target has no Metal
/// view, so these tests mark the handler as able to host one and record what
/// a fake factory is asked to create. The real <c>SKMetalView</c> runs in the
/// native Apple fixture (MetalBackendNativeTests).
/// </summary>
internal static class MetalBackendTests
{
    private static readonly long Second = Stopwatch.Frequency;

    public static void RunAll()
    {
        Gpu_api_property_defaults_and_validation();
        Metal_is_hosted_only_when_requested_and_available();
        Metal_frames_and_touches_take_the_view_paths();
        Metal_creation_failure_falls_back_in_auto_and_throws_when_forced();
        Watchdog_and_teardown_cover_the_metal_surface();
    }

    private static void Gpu_api_property_defaults_and_validation()
    {
        TestAssert.Equal(0, (int)PageGpuApi.Auto);
        TestAssert.Equal(1, (int)PageGpuApi.OpenGL);
        TestAssert.Equal(2, (int)PageGpuApi.Metal);
        TestAssert.Equal(PageGpuApi.Auto, (PageGpuApi)PageTurnView.GpuApiProperty.DefaultValue);

        var view = new PageTurnView();
        TestAssert.Equal(PageGpuApi.Auto, view.GpuApi);
        TestAssert.Equal(PageGpuApi.Auto, new PageCurlView().Renderer.GpuApi);
        TestAssert.Equal(PageGpuApi.Auto, new PageSpreadView().Overlay.GpuApi);
        foreach (var invalid in new[] { (PageGpuApi)(-1), (PageGpuApi)3 })
        {
            try { view.GpuApi = invalid; }
            catch (ArgumentException) { }
            TestAssert.Equal(PageGpuApi.Auto, view.GpuApi);
        }

        // The shipped default stays SkiaSharp's own GPU view until plan item R6.
        TestAssert.Equal(PageGpuApi.OpenGL, PageTurnViewHandler.DefaultAutoGpuApi);
        TestAssert.Equal(PageGpuApi.OpenGL, PageTurnViewHandler.AutoGpuApi);
        // The neutral target (like Android and Windows) has no Metal surface.
        TestAssert.False(MauiRenderSurface.MetalAvailable, "The neutral target claims a Metal surface.");
        TestAssert.False(new PageTurnViewHandler().MetalAvailable, "A neutral handler claims a Metal surface.");

        // Without the PageCurl handler the request changes nothing.
        view.GpuApi = PageGpuApi.Metal;
        TestAssert.Equal(PageGpuApi.Metal, view.GpuApi);
        TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
        TestAssert.Equal(PageMeshTessellation.Grid, view.ActiveTessellation);
    }

    private static void Metal_is_hosted_only_when_requested_and_available()
    {
        using var scope = new DispatcherScope();
        var log = new SurfaceLog();
        var view = new PageTurnView();
        var activeChanges = 0;
        view.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(PageTurnView.ActiveRenderBackend)) activeChanges++;
        };
        var handler = Connect(view, log);
        try
        {
            // Auto keeps SkiaSharp's own GPU view.
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));
            TestAssert.Equal(PageGpuApi.OpenGL, handler.SurfaceGpuApi);

            // Metal at runtime: a new surface, created before the old one goes.
            view.GpuApi = PageGpuApi.Metal;
            var metal = log.Single();
            TestAssert.Equal("Gpu/Metal", log.Describe(metal));
            TestAssert.True(log.Created[0].Disposed, "Switching to Metal kept the GL surface.");
            TestAssert.Equal(PageGpuApi.Metal, handler.SurfaceGpuApi);
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
            TestAssert.True(metal.Invalidations > 0, "The Metal surface was not asked for a first frame.");
            view.GpuApi = PageGpuApi.Metal;
            TestAssert.Equal(2, log.Created.Count);

            // Explicit OpenGL, then Auto, which already resolves to OpenGL.
            view.GpuApi = PageGpuApi.OpenGL;
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));
            view.GpuApi = PageGpuApi.Auto;
            TestAssert.Equal(3, log.Created.Count);

            // The software backend ignores the GPU API until it returns to the GPU.
            view.GpuApi = PageGpuApi.Metal;
            view.RenderBackend = PageRenderBackend.Software;
            TestAssert.Equal("Software", log.Describe(log.Single()));
            TestAssert.Null(handler.SurfaceGpuApi, "A software surface reported a GPU API.");
            view.GpuApi = PageGpuApi.OpenGL;
            view.GpuApi = PageGpuApi.Metal;
            TestAssert.Equal(5, log.Created.Count);
            view.RenderBackend = PageRenderBackend.Gpu;
            TestAssert.Equal("Gpu/Metal", log.Describe(log.Single()));
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
            TestAssert.Null(view.RenderBackendFailure, "Requested switches recorded a failure.");
            TestAssert.Equal(
                "Gpu/OpenGL,Gpu/Metal,Gpu/OpenGL,Gpu/Metal,Software,Gpu/Metal",
                string.Join(",", log.Created.Select(log.Describe)));
            // Software and back: the view reports each backend change once.
            TestAssert.Equal(2, activeChanges);
        }
        finally
        {
            view.Handler = null;
        }

        // Platforms without Metal host SkiaSharp's view for a Metal request.
        var plainLog = new SurfaceLog();
        var plain = new PageTurnView { GpuApi = PageGpuApi.Metal };
        var plainHandler = Connect(plain, plainLog, h => h.MetalAvailable = false);
        try
        {
            TestAssert.Equal("Gpu/OpenGL", plainLog.Describe(plainLog.Single()));
            TestAssert.Equal(PageGpuApi.OpenGL, plainHandler.SurfaceGpuApi);
        }
        finally
        {
            plain.Handler = null;
        }

        // The internal switch for Auto (plan item R6, native fixture): Auto resolves to Metal.
        PageTurnViewHandler.AutoGpuApi = PageGpuApi.Metal;
        var switchedLog = new SurfaceLog();
        var switched = new PageTurnView();
        try
        {
            Connect(switched, switchedLog);
            TestAssert.Equal("Gpu/Metal", switchedLog.Describe(switchedLog.Single()));
            switched.GpuApi = PageGpuApi.OpenGL;
            TestAssert.Equal("Gpu/OpenGL", switchedLog.Describe(switchedLog.Single()));
        }
        finally
        {
            PageTurnViewHandler.AutoGpuApi = PageTurnViewHandler.DefaultAutoGpuApi;
            switched.Handler = null;
        }
    }

    private static void Metal_frames_and_touches_take_the_view_paths()
    {
        using var scope = new DispatcherScope();
        using var front = Solid(SKColors.Red);
        var log = new SurfaceLog();
        var view = new PageTurnView { FrontImage = front, ReduceMotion = true, GpuApi = PageGpuApi.Metal };
        var handler = Connect(view, log, h => h.HasGpuContext = static _ => true);
        try
        {
            var metal = log.Single();
            TestAssert.Equal("Gpu/Metal", log.Describe(metal));
            using var target = SKSurface.Create(new SKImageInfo(100, 100));
            SKPaintGLSurfaceEventArgs? seen = null;
            view.PaintSurface += (_, e) => seen = e;
            var args = new SKPaintGLSurfaceEventArgs(target, null!, GRSurfaceOrigin.TopLeft, new SKImageInfo(100, 100));
            metal.Host.OnGpuPaint(metal, args);
            TestAssert.Same(args, seen!);
            TestAssert.True(handler.GpuPainted, "A Metal frame did not count as painted.");
            TestAssert.Equal(new Vector2(100, 100), view.LastCanvasSize);
            TestAssert.Equal(SKColors.Red, Pixel(target, 50, 50));
            TestAssert.Equal(PageMeshTessellation.Grid, view.ActiveTessellation);

            var completed = 0;
            view.PageTurnCompleted += (_, e) => { if (e.Committed) completed++; };
            var press = new SKTouchEventArgs(1, SKTouchAction.Pressed, new SKPoint(99, 50), true);
            metal.Host.OnTouch(metal, press);
            TestAssert.True(press.Handled, "The view did not handle a press from the Metal surface.");
            metal.Host.OnTouch(metal, new SKTouchEventArgs(1, SKTouchAction.Moved, new SKPoint(10, 50), true));
            metal.Host.OnTouch(metal, new SKTouchEventArgs(1, SKTouchAction.Released, new SKPoint(10, 50), false));
            TestAssert.Equal(PageTurnState.Idle, view.Controller.Snapshot.State);
            TestAssert.Equal(1, completed);

            var invalidations = metal.Invalidations;
            view.InvalidateSurface();
            TestAssert.Equal(invalidations + 1, metal.Invalidations);
            var updates = metal.Updates;
            view.IgnorePixelScaling = true;
            view.EnableTouchEvents = false;
            TestAssert.Equal(updates + 2, metal.Updates);
            TestAssert.False(metal.TouchEnabled, "Disabling touch did not reach the Metal surface.");

            // Frames from the replaced surface are ignored after a switch to GL.
            view.GpuApi = PageGpuApi.OpenGL;
            seen = null;
            metal.Host.OnGpuPaint(metal, args);
            TestAssert.Null(seen, "A replaced Metal surface still painted the view.");
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Metal_creation_failure_falls_back_in_auto_and_throws_when_forced()
    {
        using var scope = new DispatcherScope();

        // Auto: one switch to software, as for any GPU surface.
        var log = new SurfaceLog { FailMetal = true };
        var view = new PageTurnView { GpuApi = PageGpuApi.Metal };
        var handler = Connect(view, log);
        try
        {
            TestAssert.Equal("Software", log.Describe(log.Single()));
            TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
            TestAssert.True(handler.GpuFailed, "A failed Metal surface was not recorded.");
            TestAssert.True(view.RenderBackendFailure?.Contains("No Metal surface", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {view.RenderBackendFailure}");
            // The failure holds for this connection, whichever API is asked for.
            view.GpuApi = PageGpuApi.OpenGL;
            TestAssert.Equal(1, log.Created.Count);
        }
        finally
        {
            view.Handler = null;
        }

        // A runtime switch from a working GL surface in Auto falls back too.
        var switchLog = new SurfaceLog { FailMetal = true };
        var switching = new PageTurnView();
        Connect(switching, switchLog);
        try
        {
            TestAssert.Equal("Gpu/OpenGL", switchLog.Describe(switchLog.Single()));
            switching.GpuApi = PageGpuApi.Metal;
            TestAssert.Equal("Software", switchLog.Describe(switchLog.Single()));
            TestAssert.True(switchLog.Created[0].Disposed, "The GL surface was kept after the fallback.");
            TestAssert.Equal(PageRenderBackend.Software, switching.ActiveRenderBackend);
        }
        finally
        {
            switching.Handler = null;
        }

        // Forced GPU: the error propagates and the working surface stays.
        var forcedLog = new SurfaceLog { FailMetal = true };
        var forced = new PageTurnView { RenderBackend = PageRenderBackend.Gpu };
        var forcedHandler = Connect(forced, forcedLog);
        try
        {
            var gl = forcedLog.Single();
            var threw = false;
            try { forced.GpuApi = PageGpuApi.Metal; }
            catch (InvalidOperationException) { threw = true; }
            TestAssert.True(threw, "A forced Metal surface that cannot be created did not throw.");
            TestAssert.Same(gl, forcedHandler.Surface!);
            TestAssert.False(gl.Disposed, "A failed Metal switch disposed the working surface.");
            TestAssert.Equal(PageGpuApi.OpenGL, forcedHandler.SurfaceGpuApi);
            TestAssert.False(forcedHandler.GpuFailed, "A forced switch recorded an Auto fallback.");
        }
        finally
        {
            forced.Handler = null;
        }
    }

    private static void Watchdog_and_teardown_cover_the_metal_surface()
    {
        using var scope = new DispatcherScope();
        using var front = Solid(SKColors.Red);
        var clock = new WatchdogClock { Shown = true };
        var log = new SurfaceLog();
        var view = new PageTurnView { FrontImage = front, GpuApi = PageGpuApi.Metal };
        Connect(view, log, clock.Configure);
        try
        {
            TestAssert.Equal("Gpu/Metal", log.Describe(log.Single()));
            TestAssert.Equal(1, clock.Pending.Count);
            clock.Now += 3 * Second;
            clock.FireNext();
            TestAssert.Equal(PageRenderBackend.Software, view.ActiveRenderBackend);
            TestAssert.True(view.RenderBackendFailure?.Contains("did not paint within 3 s", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {view.RenderBackendFailure}");
            TestAssert.True(log.Created[0].Disposed, "The silent Metal surface was kept.");
        }
        finally
        {
            view.Handler = null;
        }

        // Teardown releases the Metal surface and never disposes caller images.
        var teardownLog = new SurfaceLog();
        var hosted = new PageTurnView { FrontImage = front, GpuApi = PageGpuApi.Metal };
        var handler = Connect(hosted, teardownLog);
        var metal = teardownLog.Single();
        hosted.Handler = null;
        TestAssert.True(metal.Disposed, "Teardown kept the Metal surface.");
        TestAssert.Null(handler.SurfaceGpuApi, "Teardown kept the surface's GPU API.");
        TestAssert.True(front.Handle != IntPtr.Zero, "Teardown disposed a caller image.");
        using var pixels = front.PeekPixels();
        TestAssert.NotNull(pixels, "The caller's image lost its pixels.");
    }

    private static PageTurnViewHandler Connect(PageTurnView view, SurfaceLog log, Action<PageTurnViewHandler>? configure = null)
    {
        var handler = new PageTurnViewHandler
        {
            SurfaceFactory = log.Create,
            MetalAvailable = true,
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

    private static SKImage Solid(SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(64, 64));
        surface.Canvas.Clear(color);
        return surface.Snapshot();
    }

    // Records the backend and, for GPU surfaces, the API the host asked for.
    private sealed class SurfaceLog
    {
        private readonly Dictionary<FakeSurface, PageGpuApi> _apis = new();

        public List<FakeSurface> Created { get; } = new();

        public bool FailMetal { get; set; }

        public IPageRenderSurface Create(PageRenderBackend backend, IPageRenderSurfaceHost host, IMauiContext context, PageTurnView owner)
        {
            TestAssert.NotNull(context, "The handler created a surface without a MAUI context.");
            var api = host.GpuApi;
            TestAssert.True(api is PageGpuApi.OpenGL or PageGpuApi.Metal, $"The host asked for {api}.");
            if (backend == PageRenderBackend.Gpu && api == PageGpuApi.Metal && FailMetal)
            {
                throw new InvalidOperationException("No Metal surface.");
            }

            var surface = new FakeSurface(backend, host);
            _apis[surface] = api;
            Created.Add(surface);
            return surface;
        }

        public string Describe(FakeSurface surface) =>
            surface.Backend == PageRenderBackend.Gpu ? $"Gpu/{_apis[surface]}" : surface.Backend.ToString();

        public FakeSurface Single()
        {
            var live = Created.Where(surface => !surface.Disposed).ToList();
            TestAssert.Equal(1, live.Count);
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

        public void Dispose() => Disposed = true;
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
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => new IdleTimer();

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
