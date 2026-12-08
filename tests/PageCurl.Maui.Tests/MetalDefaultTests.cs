using System.Diagnostics;
using Microsoft.Maui;
using Microsoft.Maui.Dispatching;
using SkiaSharp;
using SkiaSharp.Views.Maui;

namespace PageCurl.Maui.Tests;

/// <summary>
/// Plan item R6: Metal as the Apple default. The default is the internal
/// switch <c>PageTurnViewHandler.DefaultAutoGpuApi</c>, which stays OpenGL until
/// device evidence opens the gate; these checks set the switch in use
/// (<c>AutoGpuApi</c>) to Metal, mark the handler as able to host a Metal
/// surface and record what a fake factory is asked to create.
/// </summary>
internal static class MetalDefaultTests
{
    private static readonly long Second = Stopwatch.Frequency;

    public static void RunAll()
    {
        Switch_off_keeps_auto_on_skiasharp_view_and_gives_up_the_gpu_directly();
        Switch_makes_metal_the_apple_default_for_every_entry_point();
        OpenGL_opts_back_per_view_and_keeps_the_cpu_fallback();
        Auto_metal_creation_failure_fails_over_to_skiasharp_view_first();
        Auto_metal_frame_without_context_fails_over_on_the_ui_thread();
        Watchdog_gives_the_replacement_view_its_own_timeout();
        Failover_lasts_for_the_connection_only();
    }

    // With the switch at OpenGL (the shipped value), Auto behaves as before R6:
    // SkiaSharp's view on a Metal-capable handler, and a GPU failure goes
    // straight to the CPU without a Metal step.
    private static void Switch_off_keeps_auto_on_skiasharp_view_and_gives_up_the_gpu_directly()
    {
        using var scope = new DispatcherScope();
        using var off = new SwitchScope(PageGpuApi.OpenGL);
        var log = new SurfaceLog { FailMetal = true, FailOpenGl = true };
        var view = new PageTurnView();
        var handler = Connect(view, log);
        try
        {
            TestAssert.Equal("Software", log.Describe(log.Single()));
            TestAssert.Equal("OpenGL", string.Join(",", log.Requested));
            TestAssert.True(handler.GpuFailed, "The GPU failure was not recorded.");
            TestAssert.False(handler.AutoMetalFailed, "Auto failed over from Metal it never chose.");
        }
        finally
        {
            view.Handler = null;
        }
    }

    private static void Switch_makes_metal_the_apple_default_for_every_entry_point()
    {
        using var scope = new DispatcherScope();
        using var on = new SwitchScope(PageGpuApi.Metal);

        // The public default stays Auto; Auto now hosts the Metal surface.
        var view = new PageTurnView();
        var log = new SurfaceLog();
        var handler = Connect(view, log);
        try
        {
            TestAssert.Equal(PageGpuApi.Auto, view.GpuApi);
            TestAssert.Equal("Gpu/Metal", log.Describe(log.Single()));
            TestAssert.Equal(PageGpuApi.Metal, handler.SurfaceGpuApi);
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
            TestAssert.Null(view.RenderBackendFailure, "Choosing Metal recorded a failure.");

            // The software backend ignores the API; Auto returns to Metal.
            view.RenderBackend = PageRenderBackend.Software;
            TestAssert.Equal("Software", log.Describe(log.Single()));
            view.RenderBackend = PageRenderBackend.Auto;
            TestAssert.Equal("Gpu/Metal", log.Describe(log.Single()));
            view.RenderBackend = PageRenderBackend.Gpu;
            TestAssert.Equal(3, log.Created.Count);
        }
        finally
        {
            view.Handler = null;
        }

        // The renderers inside the wrappers follow the same default.
        foreach (var inner in new[] { new PageCurlView().Renderer, new PageSpreadView().Overlay })
        {
            var innerLog = new SurfaceLog();
            Connect(inner, innerLog);
            try
            {
                TestAssert.Equal("Gpu/Metal", innerLog.Describe(innerLog.Single()));
            }
            finally
            {
                inner.Handler = null;
            }
        }

        // Platforms without the Metal surface (Android, Windows) keep SkiaSharp's view.
        var plainLog = new SurfaceLog();
        var plain = new PageTurnView();
        var plainHandler = Connect(plain, plainLog, static h => h.MetalAvailable = false);
        try
        {
            TestAssert.Equal("Gpu/OpenGL", plainLog.Describe(plainLog.Single()));
            TestAssert.False(plainHandler.AutoMetalFailed, "A platform without Metal recorded a Metal failure.");
        }
        finally
        {
            plain.Handler = null;
        }
    }

    // The release note's opt-back: GpuApi = OpenGL on the view (or on the
    // wrappers' Renderer and Overlay) keeps SkiaSharp's view with Auto's
    // CPU fallback.
    private static void OpenGL_opts_back_per_view_and_keeps_the_cpu_fallback()
    {
        using var scope = new DispatcherScope();
        using var on = new SwitchScope(PageGpuApi.Metal);

        var content = new PageCurlView();
        var spread = new PageSpreadView();
        content.Renderer.GpuApi = PageGpuApi.OpenGL;
        spread.Overlay.GpuApi = PageGpuApi.OpenGL;
        foreach (var opted in new[] { new PageTurnView { GpuApi = PageGpuApi.OpenGL }, content.Renderer, spread.Overlay })
        {
            var optedLog = new SurfaceLog();
            Connect(opted, optedLog);
            try
            {
                TestAssert.Equal("Gpu/OpenGL", optedLog.Describe(optedLog.Single()));
                TestAssert.Equal("OpenGL", string.Join(",", optedLog.Requested));
            }
            finally
            {
                opted.Handler = null;
            }
        }

        // At runtime: the Metal surface is released for SkiaSharp's view and back.
        var log = new SurfaceLog();
        var view = new PageTurnView();
        var handler = Connect(view, log);
        try
        {
            var metal = log.Single();
            view.GpuApi = PageGpuApi.OpenGL;
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));
            TestAssert.True(metal.Disposed, "Opting back kept the Metal surface.");
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
            TestAssert.Null(view.RenderBackendFailure, "Opting back recorded a failure.");
            TestAssert.False(handler.AutoMetalFailed, "Opting back counted as a Metal failure.");

            // The opt-back holds across a software round trip.
            view.RenderBackend = PageRenderBackend.Software;
            view.RenderBackend = PageRenderBackend.Auto;
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));

            view.GpuApi = PageGpuApi.Auto;
            TestAssert.Equal("Gpu/Metal", log.Describe(log.Single()));
            TestAssert.Equal(
                "Gpu/Metal,Gpu/OpenGL,Software,Gpu/OpenGL,Gpu/Metal",
                string.Join(",", log.Created.Select(log.Describe)));
        }
        finally
        {
            view.Handler = null;
        }

        // An opted-back view whose GL view cannot be created still falls back to the CPU.
        var failingLog = new SurfaceLog { FailOpenGl = true };
        var failing = new PageTurnView { GpuApi = PageGpuApi.OpenGL };
        var failingHandler = Connect(failing, failingLog);
        try
        {
            TestAssert.Equal("Software", failingLog.Describe(failingLog.Single()));
            TestAssert.Equal(PageRenderBackend.Software, failing.ActiveRenderBackend);
            TestAssert.True(failingHandler.GpuFailed, "The GL failure was not recorded.");
            TestAssert.Equal("OpenGL", string.Join(",", failingLog.Requested));
        }
        finally
        {
            failing.Handler = null;
        }
    }

    private static void Auto_metal_creation_failure_fails_over_to_skiasharp_view_first()
    {
        using var scope = new DispatcherScope();
        using var on = new SwitchScope(PageGpuApi.Metal);

        // Auto backend: SkiaSharp's view takes the Metal surface's place on the GPU.
        var log = new SurfaceLog { FailMetal = true };
        var view = new PageTurnView();
        var handler = Connect(view, log);
        try
        {
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));
            TestAssert.Equal("Metal,OpenGL", string.Join(",", log.Requested));
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
            TestAssert.Equal(PageGpuApi.OpenGL, handler.SurfaceGpuApi);
            TestAssert.True(handler.AutoMetalFailed, "The Metal failure was not recorded.");
            TestAssert.False(handler.GpuFailed, "A Metal failure gave up the GPU.");
            TestAssert.True(view.RenderBackendFailure?.Contains("The Metal surface could not be created: No Metal surface.", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {view.RenderBackendFailure}");

            // Only the replacement's failure gives up the GPU.
            log.FailOpenGl = true;
            view.RenderBackend = PageRenderBackend.Software;
            view.RenderBackend = PageRenderBackend.Auto;
            TestAssert.Equal("Software", log.Describe(log.Single()));
            TestAssert.True(handler.GpuFailed, "SkiaSharp's view failing did not give up the GPU.");
            TestAssert.Equal("Metal,OpenGL,OpenGL", string.Join(",", log.Requested));
        }
        finally
        {
            view.Handler = null;
        }

        // Neither GPU view can be created: one step to the CPU.
        var noneLog = new SurfaceLog { FailMetal = true, FailOpenGl = true };
        var none = new PageTurnView();
        var noneHandler = Connect(none, noneLog);
        try
        {
            TestAssert.Equal("Software", noneLog.Describe(noneLog.Single()));
            TestAssert.Equal(1, noneLog.Created.Count);
            TestAssert.True(noneHandler.GpuFailed && noneHandler.AutoMetalFailed, "Both GPU failures were not recorded.");
            TestAssert.True(none.RenderBackendFailure?.Contains("The GPU surface could not be created", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {none.RenderBackendFailure}");
        }
        finally
        {
            none.Handler = null;
        }

        // A Metal surface the app asked for fails like any GPU surface (R5).
        var askedLog = new SurfaceLog { FailMetal = true };
        var asked = new PageTurnView { GpuApi = PageGpuApi.Metal };
        var askedHandler = Connect(asked, askedLog);
        try
        {
            TestAssert.Equal("Software", askedLog.Describe(askedLog.Single()));
            TestAssert.Equal("Metal", string.Join(",", askedLog.Requested));
            TestAssert.False(askedHandler.AutoMetalFailed, "An explicit Metal request failed over to GL.");
        }
        finally
        {
            asked.Handler = null;
        }

        // Forced GPU with Auto's API: SkiaSharp's view, no error.
        var forcedLog = new SurfaceLog { FailMetal = true };
        var forced = new PageTurnView { RenderBackend = PageRenderBackend.Gpu };
        var forcedHandler = Connect(forced, forcedLog);
        try
        {
            TestAssert.Equal("Gpu/OpenGL", forcedLog.Describe(forcedLog.Single()));
            TestAssert.False(forcedHandler.GpuFailed, "A forced GPU recorded an Auto fallback.");

            // An explicit Metal request still throws and keeps the working view.
            var gl = forcedLog.Single();
            var threw = false;
            try { forced.GpuApi = PageGpuApi.Metal; }
            catch (InvalidOperationException) { threw = true; }
            TestAssert.True(threw, "A forced Metal surface that cannot be created did not throw.");
            TestAssert.Same(gl, forcedHandler.Surface!);
        }
        finally
        {
            forced.Handler = null;
        }

        // Forced GPU when no GPU view can be created: the error propagates and
        // the current (software) surface stays.
        var stuckLog = new SurfaceLog();
        var stuck = new PageTurnView { RenderBackend = PageRenderBackend.Software };
        var stuckHandler = Connect(stuck, stuckLog);
        try
        {
            var software = stuckLog.Single();
            stuckLog.FailMetal = true;
            stuckLog.FailOpenGl = true;
            var threw = false;
            try { stuck.RenderBackend = PageRenderBackend.Gpu; }
            catch (InvalidOperationException exception) when (exception.Message == "No OpenGL surface.") { threw = true; }
            TestAssert.True(threw, "A forced GPU without any GPU view did not throw SkiaSharp's view's error.");
            TestAssert.Same(software, stuckHandler.Surface!);
            TestAssert.False(software.Disposed, "A failed switch disposed the working surface.");
            TestAssert.Equal(PageRenderBackend.Software, stuck.ActiveRenderBackend);
        }
        finally
        {
            stuck.Handler = null;
        }

        // Switching an opted-back view to Auto keeps SkiaSharp's view when Metal fails.
        var backLog = new SurfaceLog { FailMetal = true };
        var back = new PageTurnView { GpuApi = PageGpuApi.OpenGL };
        var backHandler = Connect(back, backLog);
        try
        {
            var gl = backLog.Single();
            back.GpuApi = PageGpuApi.Auto;
            TestAssert.Same(gl, backHandler.Surface!);
            TestAssert.Equal(1, backLog.Created.Count);
            TestAssert.Equal("OpenGL,Metal", string.Join(",", backLog.Requested));
            TestAssert.True(backHandler.AutoMetalFailed, "The Metal failure was not recorded.");
            TestAssert.True(back.RenderBackendFailure?.Contains("The Metal surface could not be created", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {back.RenderBackendFailure}");
        }
        finally
        {
            back.Handler = null;
        }
    }

    private static void Auto_metal_frame_without_context_fails_over_on_the_ui_thread()
    {
        using var scope = new DispatcherScope();
        using var on = new SwitchScope(PageGpuApi.Metal);
        using var target = SKSurface.Create(new SKImageInfo(40, 40));
        var args = new SKPaintGLSurfaceEventArgs(target, null!, GRSurfaceOrigin.TopLeft, new SKImageInfo(40, 40));

        var log = new SurfaceLog();
        var view = new PageTurnView();
        var handler = Connect(view, log);
        try
        {
            var metal = log.Single();
            var painted = 0;
            view.PaintSurface += (_, _) => painted++;
            metal.Host.OnGpuPaint(metal, args);
            metal.Host.OnGpuPaint(metal, args);
            TestAssert.False(metal.Disposed, "The Metal surface was torn down inside its paint callback.");
            TestAssert.Equal(2, scope.Dispatcher.Posted.Count);
            scope.Dispatcher.RunPosted();
            TestAssert.True(metal.Disposed, "The failed Metal surface was kept.");
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));
            TestAssert.Equal(2, log.Created.Count);
            TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
            TestAssert.True(handler.AutoMetalFailed && !handler.GpuFailed, "The failover state is wrong.");
            TestAssert.True(view.RenderBackendFailure?.Contains("without a GPU context", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {view.RenderBackendFailure}");

            // Late frames from the Metal surface neither paint nor switch again.
            metal.Host.OnGpuPaint(metal, args);
            scope.Dispatcher.RunPosted();
            TestAssert.Equal(2, log.Created.Count);
            TestAssert.Equal(0, painted);

            // SkiaSharp's view failing the same way gives up the GPU.
            var gl = log.Single();
            gl.Host.OnGpuPaint(gl, args);
            scope.Dispatcher.RunPosted();
            TestAssert.Equal("Software", log.Describe(log.Single()));
            TestAssert.True(handler.GpuFailed, "SkiaSharp's view failing did not give up the GPU.");
        }
        finally
        {
            view.Handler = null;
        }

        // Forced GPU: the failover happens; SkiaSharp's view then only records failures.
        var forcedLog = new SurfaceLog();
        var forced = new PageTurnView { RenderBackend = PageRenderBackend.Gpu };
        var forcedHandler = Connect(forced, forcedLog);
        try
        {
            var metal = forcedLog.Single();
            metal.Host.OnGpuPaint(metal, args);
            scope.Dispatcher.RunPosted();
            var gl = forcedLog.Single();
            TestAssert.Equal("Gpu/OpenGL", forcedLog.Describe(gl));
            TestAssert.True(forcedHandler.AutoMetalFailed && !forcedHandler.GpuFailed, "The forced failover state is wrong.");
            gl.Host.OnGpuPaint(gl, args);
            scope.Dispatcher.RunPosted();
            TestAssert.Same(gl, forcedHandler.Surface!);
            TestAssert.False(gl.Disposed, "A forced GPU surface was replaced.");
            TestAssert.True(forcedHandler.GpuFailed, "The forced GL failure was not recorded.");
            TestAssert.Equal(PageRenderBackend.Gpu, forced.ActiveRenderBackend);
        }
        finally
        {
            forced.Handler = null;
        }

        // Forced GPU when SkiaSharp's view cannot be created either: the
        // failure is recorded on the UI thread, nothing throws, the surface stays.
        var stuckLog = new SurfaceLog();
        var stuck = new PageTurnView { RenderBackend = PageRenderBackend.Gpu };
        var stuckHandler = Connect(stuck, stuckLog);
        try
        {
            var metal = stuckLog.Single();
            stuckLog.FailOpenGl = true;
            metal.Host.OnGpuPaint(metal, args);
            scope.Dispatcher.RunPosted();
            TestAssert.Same(metal, stuckHandler.Surface!);
            TestAssert.False(metal.Disposed, "The forced Metal surface was released without a replacement.");
            TestAssert.True(stuckHandler.GpuFailed, "The forced GPU failure was not recorded.");
            TestAssert.True(stuck.RenderBackendFailure?.Contains("SkiaSharp's GPU view could not be created: No OpenGL surface.", StringComparison.Ordinal) == true,
                $"Unexpected failure reason: {stuck.RenderBackendFailure}");
            TestAssert.Equal(PageRenderBackend.Gpu, stuck.ActiveRenderBackend);
        }
        finally
        {
            stuck.Handler = null;
        }
    }

    private static void Watchdog_gives_the_replacement_view_its_own_timeout()
    {
        using var scope = new DispatcherScope();
        using var on = new SwitchScope(PageGpuApi.Metal);

        // A silent Metal surface, then a silent GL view: two full timeouts.
        {
            var clock = new WatchdogClock { Shown = true };
            var log = new SurfaceLog();
            var view = new PageTurnView();
            var handler = Connect(view, log, clock.Configure);
            try
            {
                TestAssert.Equal("Gpu/Metal", log.Describe(log.Single()));
                TestAssert.Equal(1, clock.Pending.Count);
                clock.Now += 3 * Second;
                clock.FireNext();
                TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));
                TestAssert.Equal(PageRenderBackend.Gpu, view.ActiveRenderBackend);
                TestAssert.True(view.RenderBackendFailure?.Contains("did not paint within 3 s", StringComparison.Ordinal) == true,
                    $"Unexpected failure reason: {view.RenderBackendFailure}");
                TestAssert.Equal(1, clock.Pending.Count);
                TestAssert.Equal(PageTurnViewHandler.GpuFirstPaintTimeout, clock.Pending[0].Delay);
                clock.Now += 3 * Second;
                clock.FireNext();
                TestAssert.Equal("Software", log.Describe(log.Single()));
                TestAssert.True(handler.GpuFailed, "The silent GL view was kept.");
            }
            finally
            {
                view.Handler = null;
            }
        }

        // A Metal surface that painted and then lost its context: the
        // replacement is watched again and a frame ends the watch.
        {
            var clock = new WatchdogClock { Shown = true };
            var log = new SurfaceLog();
            var view = new PageTurnView();
            var context = true;
            var handler = Connect(view, log, h =>
            {
                clock.Configure(h);
                h.HasGpuContext = _ => context;
            });
            try
            {
                using var target = SKSurface.Create(new SKImageInfo(10, 10));
                var args = new SKPaintGLSurfaceEventArgs(target, null!, GRSurfaceOrigin.TopLeft, new SKImageInfo(10, 10));
                var metal = log.Single();
                metal.Host.OnGpuPaint(metal, args);
                TestAssert.True(handler.GpuPainted, "The Metal frame did not count.");
                clock.FireNext();
                TestAssert.Equal(0, clock.Pending.Count);
                context = false;
                metal.Host.OnGpuPaint(metal, args);
                scope.Dispatcher.RunPosted();
                var gl = log.Single();
                TestAssert.Equal("Gpu/OpenGL", log.Describe(gl));
                TestAssert.False(handler.GpuPainted, "The replacement inherited the Metal surface's frame.");
                TestAssert.Equal(1, clock.Pending.Count);
                context = true;
                gl.Host.OnGpuPaint(gl, args);
                clock.Now += 10 * Second;
                clock.FireNext();
                TestAssert.Same(gl, handler.Surface!);
                TestAssert.False(handler.GpuFailed, "A painting GL view was given up.");
            }
            finally
            {
                view.Handler = null;
            }
        }
    }

    private static void Failover_lasts_for_the_connection_only()
    {
        using var scope = new DispatcherScope();
        using var on = new SwitchScope(PageGpuApi.Metal);
        var log = new SurfaceLog { FailMetal = true };
        var view = new PageTurnView();
        var handler = Connect(view, log);
        try
        {
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));

            // An explicit request tries Metal again; Auto keeps SkiaSharp's view.
            log.FailMetal = false;
            view.GpuApi = PageGpuApi.Metal;
            TestAssert.Equal("Gpu/Metal", log.Describe(log.Single()));
            view.GpuApi = PageGpuApi.Auto;
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));
            view.RenderBackend = PageRenderBackend.Software;
            view.RenderBackend = PageRenderBackend.Auto;
            TestAssert.Equal("Gpu/OpenGL", log.Describe(log.Single()));
            TestAssert.True(handler.AutoMetalFailed, "The connection forgot the Metal failure.");
        }
        finally
        {
            view.Handler = null;
        }

        // Reconnecting the same handler chooses Metal again.
        view.Handler = handler;
        try
        {
            TestAssert.Equal("Gpu/Metal", log.Describe(log.Single()));
            TestAssert.False(handler.AutoMetalFailed, "A new connection inherited the Metal failure.");
        }
        finally
        {
            view.Handler = null;
        }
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

    // Sets the switch Auto resolves through and restores the shipped value.
    private sealed class SwitchScope : IDisposable
    {
        public SwitchScope(PageGpuApi autoGpuApi)
        {
            TestAssert.Equal(PageTurnViewHandler.DefaultAutoGpuApi, PageTurnViewHandler.AutoGpuApi);
            PageTurnViewHandler.AutoGpuApi = autoGpuApi;
        }

        public void Dispose() => PageTurnViewHandler.AutoGpuApi = PageTurnViewHandler.DefaultAutoGpuApi;
    }

    // Records the backend and, for GPU surfaces, every API the host asked for,
    // including requests whose surface could not be created.
    private sealed class SurfaceLog
    {
        private readonly Dictionary<FakeSurface, PageGpuApi> _apis = new();

        public List<FakeSurface> Created { get; } = new();

        public List<PageGpuApi> Requested { get; } = new();

        public bool FailMetal { get; set; }

        public bool FailOpenGl { get; set; }

        public IPageRenderSurface Create(PageRenderBackend backend, IPageRenderSurfaceHost host, IMauiContext context, PageTurnView owner)
        {
            TestAssert.NotNull(context, "The handler created a surface without a MAUI context.");
            var api = host.GpuApi;
            TestAssert.True(api is PageGpuApi.OpenGL or PageGpuApi.Metal, $"The host asked for {api}.");
            if (backend == PageRenderBackend.Gpu)
            {
                Requested.Add(api);
                if ((api == PageGpuApi.Metal && FailMetal) || (api == PageGpuApi.OpenGL && FailOpenGl))
                {
                    throw new InvalidOperationException($"No {api} surface.");
                }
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

        public bool Disposed { get; private set; }

        public void Invalidate() => TestAssert.False(Disposed, "A disposed surface was invalidated.");

        public void Update(PageTurnView owner)
        {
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
