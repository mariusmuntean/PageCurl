using System.Diagnostics;
using System.Globalization;
using Microsoft.Maui;
using Microsoft.Maui.Handlers;
using SkiaSharp;
using SkiaSharp.Views.Maui;
#if IOS || MACCATALYST
using PlatformView = UIKit.UIView;
#elif ANDROID
using PlatformView = Android.Widget.FrameLayout;
#elif WINDOWS
using PlatformView = Microsoft.UI.Xaml.Controls.Grid;
#else
using PlatformView = System.Object;
#endif

namespace PageCurl.Maui;

/// <summary>
/// The optional PageCurl handler for <see cref="PageTurnView"/> (plan item R4),
/// registered by <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/>. Its
/// native view is a plain container that hosts one drawing surface: SkiaSharp's
/// GL view or its raster canvas view. Paint, touch and invalidation are routed
/// between that surface and the <see cref="PageTurnView"/>, so the view's own
/// paint, gesture and command paths are unchanged.
/// </summary>
/// <remarks>
/// <see cref="PageRenderBackend.Auto"/> hosts the GPU surface and switches once
/// (per connection) to the raster canvas when the GPU surface cannot be
/// created, paints without a GPU context, or has not painted
/// <see cref="GpuFirstPaintTimeout"/> after it was shown. The GPU surface is
/// SkiaSharp's own GPU view or, when <see cref="PageTurnView.GpuApi"/> resolves
/// to <see cref="PageGpuApi.Metal"/> on iOS and Mac Catalyst, an
/// <c>SKMetalView</c> hosted directly (plan item R5). A Metal surface that
/// <see cref="PageGpuApi.Auto"/> chose (plan item R6, behind
/// <see cref="DefaultAutoGpuApi"/>) fails over to SkiaSharp's own GPU view
/// first, under either backend request; a Metal surface the app asked for
/// fails like any GPU surface.
/// </remarks>
internal sealed class PageTurnViewHandler : ViewHandler<PageTurnView, PlatformView>, IPageRenderSurfaceHost
{
    /// <summary>How long a shown GPU surface may stay without its first frame before Auto falls back.</summary>
    internal static readonly TimeSpan DefaultGpuFirstPaintTimeout = TimeSpan.FromSeconds(3);

    /// <summary>The timeout in use: <see cref="DefaultGpuFirstPaintTimeout"/>; the native fixture shortens it.</summary>
    internal static TimeSpan GpuFirstPaintTimeout { get; set; } = DefaultGpuFirstPaintTimeout;

    /// <summary>
    /// What <see cref="PageGpuApi.Auto"/> resolves to: the switch of plan item
    /// R6. <see cref="PageGpuApi.Metal"/> makes the Metal surface the default
    /// on iOS and Mac Catalyst (other platforms have none and keep SkiaSharp's
    /// view), with SkiaSharp's own GPU view as the first fallback when the
    /// Metal surface fails. It stays <see cref="PageGpuApi.OpenGL"/> (SkiaSharp's
    /// own GPU view everywhere) until device evidence opens R6's gate.
    /// </summary>
    internal const PageGpuApi DefaultAutoGpuApi = PageGpuApi.OpenGL;

    /// <summary>
    /// The resolution of <see cref="PageGpuApi.Auto"/> in use:
    /// <see cref="DefaultAutoGpuApi"/>; the native fixture sets Metal to run
    /// every view on the Metal surface.
    /// </summary>
    internal static PageGpuApi AutoGpuApi { get; set; } = DefaultAutoGpuApi;

    public static readonly PropertyMapper<PageTurnView, PageTurnViewHandler> Mapper = new(ViewMapper)
    {
        [nameof(PageTurnView.RenderBackend)] = MapRenderBackend,
        [nameof(PageTurnView.GpuApi)] = MapRenderBackend,
        [nameof(ISKGLView.EnableTouchEvents)] = MapSurfaceOptions,
        [nameof(ISKGLView.IgnorePixelScaling)] = MapSurfaceOptions,
        [nameof(ISKGLView.HasRenderLoop)] = MapSurfaceOptions,
        [nameof(IView.Visibility)] = MapVisibility,
    };

    public static readonly CommandMapper<PageTurnView, PageTurnViewHandler> CommandMapper = new(ViewCommandMapper)
    {
        [nameof(ISKGLView.InvalidateSurface)] = MapInvalidateSurface,
    };

    private IPageRenderSurface? _surface;
    private PageGpuApi? _surfaceGpuApi;
    private bool _gpuFailed;
    private bool _autoMetalFailed;
    private volatile bool _gpuPainted;
    private bool _watchdogPending;
    private int _watchdogGeneration;
    private long _shownSince;
    private Microsoft.Maui.Visibility _lastVisibility;
    private SKSizeI _lastCanvasSize;
    private GRContext? _lastContext;

    public PageTurnViewHandler()
        : base(Mapper, CommandMapper)
    {
    }

    /// <summary>Creates surfaces. Tests replace it before connecting.</summary>
    internal PageRenderSurfaceFactory SurfaceFactory { get; set; } = MauiRenderSurface.Create;

    /// <summary>
    /// Whether this platform can host the Metal surface: iOS and Mac Catalyst.
    /// Neutral tests set it to exercise the selection with fake surfaces.
    /// </summary>
    internal bool MetalAvailable { get; set; } = MauiRenderSurface.MetalAvailable;

    /// <summary>Schedules a watchdog check on the UI thread. Tests replace it.</summary>
    internal Action<TimeSpan, Action>? ScheduleWatchdog { get; set; }

    /// <summary>Whether the container is on screen. Tests replace it.</summary>
    internal Func<bool>? IsShownProvider { get; set; }

    /// <summary>
    /// Whether a GPU frame carries a GPU context. Tests without a GPU replace
    /// it to deliver raster frames as GPU frames.
    /// </summary>
    internal Func<SKPaintGLSurfaceEventArgs, bool> HasGpuContext { get; set; } = static e => e.Surface?.Context is GRContext;

    /// <summary>Monotonic timestamp in <see cref="Stopwatch"/> ticks. Tests replace it.</summary>
    internal Func<long> Timestamp { get; set; } = Stopwatch.GetTimestamp;

    /// <summary>The hosted surface, if connected.</summary>
    internal IPageRenderSurface? Surface => _surface;

    /// <summary>
    /// The graphics API the hosted GPU surface was created for:
    /// <see cref="PageGpuApi.OpenGL"/> (SkiaSharp's own GPU view) or
    /// <see cref="PageGpuApi.Metal"/>; null while no GPU surface is hosted.
    /// </summary>
    internal PageGpuApi? SurfaceGpuApi => _surfaceGpuApi;

    /// <summary>Whether this connection has given up the GPU surface.</summary>
    internal bool GpuFailed => _gpuFailed;

    /// <summary>
    /// Whether this connection has given up the Metal surface that
    /// <see cref="PageGpuApi.Auto"/> resolved to; <see cref="PageGpuApi.Auto"/>
    /// then hosts SkiaSharp's own GPU view until the handler reconnects.
    /// </summary>
    internal bool AutoMetalFailed => _autoMetalFailed;

    /// <summary>Whether the GPU surface has delivered a frame with a GPU context.</summary>
    internal bool GpuPainted => _gpuPainted;

    /// <summary>Whether a watchdog check is scheduled.</summary>
    internal bool WatchdogPending => _watchdogPending;

    protected override PlatformView CreatePlatformView()
    {
#if IOS || MACCATALYST
        return new UIKit.UIView();
#elif ANDROID
        return new PlatformView(Context);
#elif WINDOWS
        return new PlatformView();
#else
        return new object();
#endif
    }

    protected override void ConnectHandler(PlatformView platformView)
    {
        base.ConnectHandler(platformView);
        _gpuFailed = false;
        _autoMetalFailed = false;
        _gpuPainted = false;
        _shownSince = 0;
        _lastCanvasSize = default;
        _lastContext = null;
        _lastVisibility = ((IView)VirtualView).Visibility;
        VirtualView.Loaded += OnLoaded;
        UpdateSurface();
    }

    protected override void DisconnectHandler(PlatformView platformView)
    {
        VirtualView.Loaded -= OnLoaded;
        CancelWatchdog();
        // MAUI clears PlatformView before it calls DisconnectHandler, so the
        // release uses the native view it passes in.
        ReleaseSurface(platformView);
        base.DisconnectHandler(platformView);
    }

    private static void MapRenderBackend(PageTurnViewHandler handler, PageTurnView view) => handler.UpdateSurface();

    private static void MapSurfaceOptions(PageTurnViewHandler handler, PageTurnView view) => handler._surface?.Update(view);

    private static void MapVisibility(PageTurnViewHandler handler, PageTurnView view)
    {
        ViewHandler.MapVisibility(handler, view);
        var visibility = ((IView)view).Visibility;
        if (visibility == handler._lastVisibility) return;
        handler._lastVisibility = visibility;
        // A newly shown surface gets the full timeout.
        handler._shownSince = 0;
        handler.ArmWatchdog();
    }

    private static void MapInvalidateSurface(PageTurnViewHandler handler, PageTurnView view, object? args)
    {
        handler.ArmWatchdog();
        handler._surface?.Invalidate();
    }

    private void OnLoaded(object? sender, EventArgs e)
    {
        _shownSince = 0;
        ArmWatchdog();
    }

    private PageRenderBackend ResolveBackend() => VirtualView.RenderBackend switch
    {
        PageRenderBackend.Software => PageRenderBackend.Software,
        PageRenderBackend.Gpu => PageRenderBackend.Gpu,
        _ => _gpuFailed ? PageRenderBackend.Software : PageRenderBackend.Gpu,
    };

    // The API of a GPU surface created now. Metal where the platform hosts it;
    // everything else is SkiaSharp's own GPU view. Auto keeps SkiaSharp's view
    // once its Metal surface has failed on this connection.
    private PageGpuApi ResolveGpuApi()
    {
        var requested = VirtualView?.GpuApi ?? PageGpuApi.Auto;
        if (requested == PageGpuApi.Auto) requested = _autoMetalFailed ? PageGpuApi.OpenGL : AutoGpuApi;
        return requested == PageGpuApi.Metal && MetalAvailable ? PageGpuApi.Metal : PageGpuApi.OpenGL;
    }

    PageGpuApi IPageRenderSurfaceHost.GpuApi => ResolveGpuApi();

    // A Metal surface that Auto chose, not one the app asked for. Its failure
    // costs only the Metal surface: SkiaSharp's own GPU view, Auto's previous
    // choice, takes its place, and only that view's failure gives up the GPU.
    private bool IsAutoMetal(PageGpuApi? api) =>
        api == PageGpuApi.Metal && VirtualView?.GpuApi == PageGpuApi.Auto && !_autoMetalFailed;

    // Hosts the surface the current request resolves to; UI thread.
    // failure: why the GPU was given up, reported with the switch.
    private void UpdateSurface(string? failure = null)
    {
        if (VirtualView is null || PlatformView is null || MauiContext is null) return;
        var backend = ResolveBackend();
        PageGpuApi? api = backend == PageRenderBackend.Gpu ? ResolveGpuApi() : null;
        if (_surface?.Backend == backend && _surfaceGpuApi == api)
        {
            // Only Auto's Metal surface fails without a switch: it could not
            // be created while SkiaSharp's view, its replacement, was hosted.
            if (failure is not null) VirtualView.OnRenderBackendActivated(backend, failure);
            return;
        }

        // The new surface is created first: if a forced backend cannot be
        // created, the error propagates and the current surface stays.
        IPageRenderSurface surface;
        try
        {
            surface = SurfaceFactory(backend, this, MauiContext, VirtualView);
        }
        catch (Exception exception) when (IsAutoMetal(api))
        {
            // Under either backend request: Auto's GPU API may pick any GPU view.
            FailAutoMetal("The Metal surface could not be created: " + exception.Message);
            return;
        }
        catch (Exception exception) when (backend == PageRenderBackend.Gpu
            && VirtualView.RenderBackend == PageRenderBackend.Auto)
        {
            _gpuFailed = true;
            failure = "The GPU surface could not be created: " + exception.Message;
            backend = PageRenderBackend.Software;
            api = null;
            if (_surface?.Backend == backend)
            {
                VirtualView.OnRenderBackendActivated(backend, failure);
                return;
            }

            surface = SurfaceFactory(backend, this, MauiContext, VirtualView);
        }

        ReleaseSurface(PlatformView);
        _surface = surface;
        _surfaceGpuApi = api;
        AddPlatformChild(surface.PlatformView);
        surface.Update(VirtualView);
        VirtualView.OnRenderBackendActivated(backend, failure);
        _shownSince = 0;
        ArmWatchdog();
        surface.Invalidate();
    }

    // container: the native view hosting the surface. During DisconnectHandler
    // only the argument MAUI passes is valid; PlatformView would throw.
    private void ReleaseSurface(PlatformView container)
    {
        var surface = _surface;
        if (surface is null) return;
        _surface = null;
        _surfaceGpuApi = null;
        CancelWatchdog();
        RemovePlatformChild(container, surface.PlatformView);
        surface.Dispose();
        _lastCanvasSize = default;
        _lastContext = null;
        // The view must not report the context of a surface it no longer has.
        if (VirtualView is ISKGLView view) view.OnGRContextChanged(null!);
    }

    void IPageRenderSurfaceHost.OnGpuPaint(IPageRenderSurface surface, SKPaintGLSurfaceEventArgs e)
    {
        var view = VirtualView;
        if (view is null || !ReferenceEquals(surface, _surface)) return;
        if (e.Surface is null || !HasGpuContext(e))
        {
            ReportGpuFailure("The GPU surface painted without a GPU context.");
            return;
        }

        _gpuPainted = true;
        var context = e.Surface.Context as GRContext;
        var glView = (ISKGLView)view;
        var size = e.Info.Size;
        if (size != _lastCanvasSize)
        {
            _lastCanvasSize = size;
            glView.OnCanvasSizeChanged(size);
        }

        if (!ReferenceEquals(context, _lastContext))
        {
            _lastContext = context;
            glView.OnGRContextChanged(context!);
        }

        glView.OnPaintSurface(e);
    }

    void IPageRenderSurfaceHost.OnSoftwarePaint(IPageRenderSurface surface, SKPaintSurfaceEventArgs e)
    {
        var view = VirtualView;
        if (view is null || !ReferenceEquals(surface, _surface)) return;
        var glView = (ISKGLView)view;
        var size = e.Info.Size;
        if (size != _lastCanvasSize)
        {
            _lastCanvasSize = size;
            glView.OnCanvasSizeChanged(size);
        }

        view.PaintSoftwareFrame(e.Surface, e.Info, e.RawInfo);
    }

    void IPageRenderSurfaceHost.OnTouch(IPageRenderSurface surface, SKTouchEventArgs e)
    {
        var view = VirtualView;
        if (view is null || !ReferenceEquals(surface, _surface)) return;
        ((ISKGLView)view).OnTouch(e);
    }

    // GPU callbacks may run on a render thread and inside the surface's own
    // draw; the switch always happens later on the UI thread.
    private void ReportGpuFailure(string reason)
    {
        var dispatcher = VirtualView?.Dispatcher;
        if (dispatcher is null) return;
        var generation = _watchdogGeneration;
        dispatcher.Dispatch(() =>
        {
            if (generation == _watchdogGeneration) FailGpu(reason);
        });
    }

    private void FailGpu(string reason)
    {
        if (VirtualView is null || _gpuFailed || _surface?.Backend != PageRenderBackend.Gpu) return;
        if (IsAutoMetal(_surfaceGpuApi))
        {
            try
            {
                FailAutoMetal(reason);
                return;
            }
            catch (Exception exception) when (VirtualView.RenderBackend == PageRenderBackend.Gpu)
            {
                // A forced GPU keeps the failed surface when SkiaSharp's view
                // cannot be created either; this runs outside any caller.
                reason += " SkiaSharp's GPU view could not be created: " + exception.Message;
            }
        }

        _gpuFailed = true;
        if (VirtualView.RenderBackend == PageRenderBackend.Auto)
        {
            UpdateSurface(reason);
        }
        else
        {
            VirtualView.OnRenderBackendActivated(PageRenderBackend.Gpu, reason);
        }
    }

    // Gives up Auto's Metal surface for this connection: Auto resolves to
    // SkiaSharp's own GPU view until the handler reconnects (plan item R6).
    // A hosted Metal surface that failed is replaced, and its replacement gets
    // its own first-paint watch. UI thread.
    private void FailAutoMetal(string reason)
    {
        _autoMetalFailed = true;
        if (_surfaceGpuApi == PageGpuApi.Metal) _gpuPainted = false;
        UpdateSurface(reason);
    }

    // Before the first GPU frame, every paint request, visibility change and
    // load arms one pending check. A check fails the GPU only when the surface
    // has been shown for the whole timeout without a frame.
    private void ArmWatchdog()
    {
        if (_watchdogPending || _gpuPainted || _gpuFailed || VirtualView is null
            || VirtualView.RenderBackend != PageRenderBackend.Auto
            || _surface?.Backend != PageRenderBackend.Gpu)
        {
            return;
        }

        if (!IsShown())
        {
            _shownSince = 0;
            return;
        }

        var now = Timestamp();
        if (_shownSince == 0) _shownSince = now;
        var remaining = GpuFirstPaintTimeout - Elapsed(_shownSince, now);
        if (remaining < TimeSpan.Zero) remaining = TimeSpan.Zero;
        var generation = _watchdogGeneration;
        _watchdogPending = true;
        var schedule = ScheduleWatchdog ?? DefaultSchedule;
        schedule(remaining, () => OnWatchdog(generation));
    }

    private void OnWatchdog(int generation)
    {
        if (generation != _watchdogGeneration) return;
        _watchdogPending = false;
        if (_gpuPainted || _gpuFailed || VirtualView is null
            || VirtualView.RenderBackend != PageRenderBackend.Auto
            || _surface?.Backend != PageRenderBackend.Gpu)
        {
            return;
        }

        if (!IsShown())
        {
            // Re-armed by the next paint request, visibility change or load.
            _shownSince = 0;
            return;
        }

        if (_shownSince != 0 && Elapsed(_shownSince, Timestamp()) >= GpuFirstPaintTimeout)
        {
            FailGpu(string.Format(
                CultureInfo.InvariantCulture,
                "The GPU surface did not paint within {0:0.#} s of being shown.",
                GpuFirstPaintTimeout.TotalSeconds));
            return;
        }

        ArmWatchdog();
    }

    private void CancelWatchdog()
    {
        _watchdogGeneration++;
        _watchdogPending = false;
    }

    private static TimeSpan Elapsed(long start, long now) =>
        TimeSpan.FromSeconds((now - start) / (double)Stopwatch.Frequency);

    private void DefaultSchedule(TimeSpan delay, Action action)
    {
        if (VirtualView?.Dispatcher is not { } dispatcher || !dispatcher.DispatchDelayed(delay, action))
        {
            _watchdogPending = false;
        }
    }

    private bool IsShown()
    {
        if (IsShownProvider is { } provider) return provider();
        return PlatformView is { } container && IsContainerShown(container);
    }

#if IOS || MACCATALYST
    private static bool IsContainerShown(PlatformView container)
    {
        if (container.Window is null
            || UIKit.UIApplication.SharedApplication.ApplicationState == UIKit.UIApplicationState.Background
            || container.Bounds.Width <= 0
            || container.Bounds.Height <= 0)
        {
            return false;
        }

        for (var view = container; view is not null; view = view.Superview)
        {
            if (view.Hidden || view.Alpha < 0.01f) return false;
        }

        return true;
    }

    private void AddPlatformChild(object? child)
    {
        if (child is not UIKit.UIView view) return;
        view.Frame = PlatformView.Bounds;
        view.AutoresizingMask = UIKit.UIViewAutoresizing.FlexibleWidth | UIKit.UIViewAutoresizing.FlexibleHeight;
        PlatformView.AddSubview(view);
    }

    private static void RemovePlatformChild(PlatformView container, object? child)
    {
        if (child is UIKit.UIView view) view.RemoveFromSuperview();
    }
#elif ANDROID
    private static bool IsContainerShown(PlatformView container)
    {
        if (!container.IsAttachedToWindow
            || !container.IsShown
            || container.WindowVisibility != Android.Views.ViewStates.Visible
            || container.Width <= 0
            || container.Height <= 0)
        {
            return false;
        }

        for (Android.Views.IViewParent? parent = container; parent is Android.Views.View view; parent = view.Parent)
        {
            if (view.Alpha < 0.01f) return false;
        }

        return true;
    }

    private void AddPlatformChild(object? child)
    {
        if (child is not Android.Views.View view) return;
        PlatformView.AddView(view, new Android.Widget.FrameLayout.LayoutParams(
            Android.Views.ViewGroup.LayoutParams.MatchParent,
            Android.Views.ViewGroup.LayoutParams.MatchParent));
    }

    private static void RemovePlatformChild(PlatformView container, object? child)
    {
        if (child is Android.Views.View view) container.RemoveView(view);
    }
#elif WINDOWS
    private static bool IsContainerShown(PlatformView container)
    {
        if (container.XamlRoot is null || !container.IsLoaded || container.ActualWidth <= 0 || container.ActualHeight <= 0)
        {
            return false;
        }

        for (Microsoft.UI.Xaml.DependencyObject? node = container; node is not null;
             node = Microsoft.UI.Xaml.Media.VisualTreeHelper.GetParent(node))
        {
            if (node is Microsoft.UI.Xaml.UIElement element
                && (element.Visibility != Microsoft.UI.Xaml.Visibility.Visible || element.Opacity < 0.01))
            {
                return false;
            }
        }

        return true;
    }

    private void AddPlatformChild(object? child)
    {
        if (child is Microsoft.UI.Xaml.UIElement element) PlatformView.Children.Add(element);
    }

    private static void RemovePlatformChild(PlatformView container, object? child)
    {
        if (child is Microsoft.UI.Xaml.UIElement element) container.Children.Remove(element);
    }
#else
    private static bool IsContainerShown(PlatformView container) => false;

    private static void AddPlatformChild(object? child)
    {
    }

    private static void RemovePlatformChild(PlatformView container, object? child)
    {
    }
#endif
}
