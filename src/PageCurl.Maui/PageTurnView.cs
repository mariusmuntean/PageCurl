using System.Numerics;
using System.Diagnostics;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Graphics;
using PageCurl.Core;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PageCurl.Maui;

/// <summary>
/// A GPU-backed MAUI view that renders a draggable page curl using SkiaSharp.
/// The images are supplied as SKImage instances so applications can own and
/// cache their decoding pipeline. With
/// <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/> it can also draw on
/// the CPU; see <see cref="RenderBackend"/>.
/// </summary>
public sealed class PageTurnView : SKGLView
{
    internal Func<long> AnimationTimestampProvider { get; set; } = Stopwatch.GetTimestamp;

    /// <summary>
    /// Creates the clock that drives settling. Tests inject a manual clock; the
    /// default is the platform's display-synchronized clock (plan item R2).
    /// </summary>
    internal Func<IDispatcher, IFrameClock> FrameClockFactory { get; set; } = FrameClock.CreateDefault;

    /// <summary>The clock created for this view, if any. It exists only while a handler is connected.</summary>
    internal IFrameClock? ActiveFrameClock => _frameClock;

    public static readonly BindableProperty FrontImageProperty = BindableProperty.Create(
        nameof(FrontImage),
        typeof(SKImage),
        typeof(PageTurnView),
        default(SKImage),
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty BackImageProperty = BindableProperty.Create(
        nameof(BackImage),
        typeof(SKImage),
        typeof(PageTurnView),
        default(SKImage),
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty UnderPageImageProperty = BindableProperty.Create(
        nameof(UnderPageImage),
        typeof(SKImage),
        typeof(PageTurnView),
        default(SKImage),
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty ReduceMotionProperty = BindableProperty.Create(
        nameof(ReduceMotion),
        typeof(bool),
        typeof(PageTurnView),
        false);

    public static readonly BindableProperty LockedEdgeProperty = BindableProperty.Create(
        nameof(LockedEdge),
        typeof(PageEdge),
        typeof(PageTurnView),
        PageEdge.Auto,
        validateValue: static (_, value) => value is PageEdge edge
            && Enum.IsDefined(edge),
        propertyChanged: OnLockedEdgeChanged);

    public static readonly BindableProperty LockedAnchorProperty = BindableProperty.Create(
        nameof(LockedAnchor),
        typeof(PageAnchor),
        typeof(PageTurnView),
        PageAnchor.Auto,
        validateValue: static (_, value) => value is PageAnchor anchor
            && Enum.IsDefined(anchor),
        propertyChanged: OnLockedAnchorChanged);

    public static readonly BindableProperty PageChangeThresholdProperty = BindableProperty.Create(
        nameof(PageChangeThreshold),
        typeof(float),
        typeof(PageTurnView),
        0.5f,
        validateValue: static (_, value) => value is float threshold
            && float.IsFinite(threshold)
            && threshold is >= 0 and <= 1,
        propertyChanged: OnInteractionOptionChanged);

    public static readonly BindableProperty FlickEnabledProperty = BindableProperty.Create(
        nameof(FlickEnabled),
        typeof(bool),
        typeof(PageTurnView),
        true,
        propertyChanged: OnInteractionOptionChanged);

    public static readonly BindableProperty FlickVelocityThresholdProperty = BindableProperty.Create(
        nameof(FlickVelocityThreshold),
        typeof(float),
        typeof(PageTurnView),
        1.5f,
        validateValue: static (_, value) => value is float threshold
            && float.IsFinite(threshold)
            && threshold > 0,
        propertyChanged: OnInteractionOptionChanged);

    public static readonly BindableProperty PageAspectRatioProperty = BindableProperty.Create(
        nameof(PageAspectRatio),
        typeof(float),
        typeof(PageTurnView),
        0f,
        validateValue: static (_, value) => value is float ratio
            && float.IsFinite(ratio)
            && ratio >= 0,
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty PageHorizontalPlacementProperty = BindableProperty.Create(
        nameof(PageHorizontalPlacement),
        typeof(PageHorizontalPlacement),
        typeof(PageTurnView),
        PageHorizontalPlacement.Center,
        validateValue: static (_, value) => value is PageHorizontalPlacement placement
            && Enum.IsDefined(placement),
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty BacksideModeProperty = BindableProperty.Create(
        nameof(BacksideMode),
        typeof(PageBacksideMode),
        typeof(PageTurnView),
        PageBacksideMode.MirroredFront,
        validateValue: static (_, value) => value is PageBacksideMode mode
            && Enum.IsDefined(mode),
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty BacksideColorProperty = BindableProperty.Create(
        nameof(BacksideColor),
        typeof(Color),
        typeof(PageTurnView),
        Colors.White,
        validateValue: PropertyValidation.IsColor,
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty BacksideDimFactorProperty = BindableProperty.Create(
        nameof(BacksideDimFactor),
        typeof(float),
        typeof(PageTurnView),
        0.82f,
        validateValue: static (_, value) => value is float factor && float.IsFinite(factor),
        coerceValue: static (_, value) => float.IsFinite((float)value) ? Math.Clamp((float)value, 0, 1) : value,
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty ContentScaleProperty = BindableProperty.Create(
        nameof(ContentScale),
        typeof(PageContentScale),
        typeof(PageTurnView),
        PageContentScale.Fill,
        validateValue: static (_, value) => value is PageContentScale scale && Enum.IsDefined(scale),
        propertyChanged: OnVisualPropertyChanged);

    public static readonly BindableProperty SurfaceColorProperty = BindableProperty.Create(
        nameof(SurfaceColor),
        typeof(Color),
        typeof(PageTurnView),
        Color.FromArgb("#EBEBEB"),
        validateValue: PropertyValidation.IsColor,
        propertyChanged: OnVisualPropertyChanged);

    /// <summary>
    /// Selects how the view draws when the app registers the PageCurl handler
    /// with <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/>. Without that
    /// handler the view always draws on the GPU and this property has no effect.
    /// </summary>
    public static readonly BindableProperty RenderBackendProperty = BindableProperty.Create(
        nameof(RenderBackend),
        typeof(PageRenderBackend),
        typeof(PageTurnView),
        PageRenderBackend.Auto,
        validateValue: static (_, value) => value is PageRenderBackend backend
            && Enum.IsDefined(backend));

    private static readonly BindablePropertyKey ActiveRenderBackendPropertyKey = BindableProperty.CreateReadOnly(
        nameof(ActiveRenderBackend),
        typeof(PageRenderBackend),
        typeof(PageTurnView),
        PageRenderBackend.Gpu);

    /// <summary>Identifies the read-only <see cref="ActiveRenderBackend"/> property.</summary>
    public static readonly BindableProperty ActiveRenderBackendProperty = ActiveRenderBackendPropertyKey.BindableProperty;

    /// <summary>
    /// Selects the graphics API of the GPU surface when the app registers the
    /// PageCurl handler with <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/>.
    /// Without that handler this property has no effect.
    /// </summary>
    public static readonly BindableProperty GpuApiProperty = BindableProperty.Create(
        nameof(GpuApi),
        typeof(PageGpuApi),
        typeof(PageTurnView),
        PageGpuApi.Auto,
        validateValue: static (_, value) => value is PageGpuApi api
            && Enum.IsDefined(api));

    /// <summary>
    /// Selects how turning pages are lit. <see cref="PageLightingQuality.Shader"/>
    /// adds a GPU lighting effect; the software backend always shades per vertex.
    /// </summary>
    public static readonly BindableProperty LightingQualityProperty = BindableProperty.Create(
        nameof(LightingQuality),
        typeof(PageLightingQuality),
        typeof(PageTurnView),
        PageLightingQuality.Auto,
        validateValue: static (_, value) => value is PageLightingQuality quality
            && Enum.IsDefined(quality),
        propertyChanged: OnLightingQualityChanged);

    /// <summary>Identifies the <see cref="PreferHighRefreshRate"/> bindable property.</summary>
    public static readonly BindableProperty PreferHighRefreshRateProperty = BindableProperty.Create(
        nameof(PreferHighRefreshRate),
        typeof(bool),
        typeof(PageTurnView),
        false,
        defaultValueCreator: static _ => FrameClock.HighRefreshRateByDefault);

    private readonly PageCurlOptions _options;
    private readonly PageCurlRenderer _renderer;
    private PageSoftwareRenderer? _softwareRenderer;
    private Vector2 _canvasSize;
    private PageViewportRect _contentViewport;
    private readonly PageTurnPointerCapture _pointerCapture = new();
    private bool _animationLoopActive;
    private int _animationGeneration;
    private IFrameClock? _frameClock;
    private bool _eventsAttached;
    private bool _handlerDisconnected;
    private bool _syncingAnchor;
    private int _surfaceGeneration;
    private long _frameCount;
    private double _lastFrameMilliseconds;
    private double _totalFrameMilliseconds;
    private long _lastFrameAllocatedBytes;
    private long _maxFrameAllocatedBytes;

    public PageTurnView()
        : this(new PageCurlOptions())
    {
    }

    public PageTurnView(PageCurlOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _options = options;
        _renderer = new PageCurlRenderer(options);
        Controller = new PageTurnController(options);

        var pageChangeThreshold = options.PageChangeThreshold;
        var flickEnabled = options.FlickEnabled;
        var flickVelocityThreshold = options.FlickVelocityThreshold;
        PageChangeThreshold = pageChangeThreshold;
        FlickEnabled = flickEnabled;
        FlickVelocityThreshold = flickVelocityThreshold;

        EnableTouchEvents = true;
        AttachViewHandlers();
        _renderer.EnsureResources();
    }

    public SKImage? FrontImage
    {
        get => (SKImage?)GetValue(FrontImageProperty);
        set => SetValue(FrontImageProperty, value);
    }

    public SKImage? BackImage
    {
        get => (SKImage?)GetValue(BackImageProperty);
        set => SetValue(BackImageProperty, value);
    }

    public SKImage? UnderPageImage
    {
        get => (SKImage?)GetValue(UnderPageImageProperty);
        set => SetValue(UnderPageImageProperty, value);
    }

    public bool ReduceMotion
    {
        get => (bool)GetValue(ReduceMotionProperty);
        set => SetValue(ReduceMotionProperty, value);
    }

    /// <summary>Locks a physical edge as the stationary hinge for gestures.</summary>
    public PageEdge LockedEdge
    {
        get => (PageEdge)GetValue(LockedEdgeProperty);
        set => SetValue(LockedEdgeProperty, value);
    }

    /// <summary>Locks an edge or pins a corner for gestures.</summary>
    public PageAnchor LockedAnchor
    {
        get => (PageAnchor)GetValue(LockedAnchorProperty);
        set => SetValue(LockedAnchorProperty, value);
    }

    /// <summary>Normalized page travel required to make release commit.</summary>
    public float PageChangeThreshold
    {
        get => (float)GetValue(PageChangeThresholdProperty);
        set => SetValue(PageChangeThresholdProperty, value);
    }

    public bool FlickEnabled
    {
        get => (bool)GetValue(FlickEnabledProperty);
        set => SetValue(FlickEnabledProperty, value);
    }

    public float FlickVelocityThreshold
    {
        get => (float)GetValue(FlickVelocityThresholdProperty);
        set => SetValue(FlickVelocityThresholdProperty, value);
    }

    /// <summary>Page width divided by height. Zero uses image dimensions.</summary>
    public float PageAspectRatio
    {
        get => (float)GetValue(PageAspectRatioProperty);
        set => SetValue(PageAspectRatioProperty, value);
    }

    public PageHorizontalPlacement PageHorizontalPlacement
    {
        get => (PageHorizontalPlacement)GetValue(PageHorizontalPlacementProperty);
        set => SetValue(PageHorizontalPlacementProperty, value);
    }

    public PageBacksideMode BacksideMode
    {
        get => (PageBacksideMode)GetValue(BacksideModeProperty);
        set => SetValue(BacksideModeProperty, value);
    }

    public Color BacksideColor
    {
        get => (Color)GetValue(BacksideColorProperty);
        set => SetValue(BacksideColorProperty, value);
    }

    public float BacksideDimFactor
    {
        get => (float)GetValue(BacksideDimFactorProperty);
        set => SetValue(BacksideDimFactorProperty, value);
    }

    /// <summary>Controls whether page images fill or preserve their aspect ratio.</summary>
    public PageContentScale ContentScale
    {
        get => (PageContentScale)GetValue(ContentScaleProperty);
        set => SetValue(ContentScaleProperty, value);
    }

    public Color SurfaceColor
    {
        get => (Color)GetValue(SurfaceColorProperty);
        set => SetValue(SurfaceColorProperty, value);
    }

    /// <summary>Optional page revealed while the user turns backward.</summary>
    public static readonly BindableProperty PreviousPageImageProperty = BindableProperty.Create(
        nameof(PreviousPageImage),
        typeof(SKImage),
        typeof(PageTurnView),
        default(SKImage),
        propertyChanged: OnVisualPropertyChanged);

    public SKImage? PreviousPageImage
    {
        get => (SKImage?)GetValue(PreviousPageImageProperty);
        set => SetValue(PreviousPageImageProperty, value);
    }

    public PageTurnController Controller { get; }

    /// <summary>
    /// Gets or sets the requested backend: <see cref="PageRenderBackend.Auto"/>
    /// (the default) draws on the GPU and switches once to the CPU when the GPU
    /// surface fails. Takes effect only with
    /// <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/>.
    /// </summary>
    public PageRenderBackend RenderBackend
    {
        get => (PageRenderBackend)GetValue(RenderBackendProperty);
        set => SetValue(RenderBackendProperty, value);
    }

    /// <summary>
    /// Gets the backend that draws this view: <see cref="PageRenderBackend.Gpu"/>
    /// or <see cref="PageRenderBackend.Software"/>. It changes when the PageCurl
    /// handler hosts a different surface, including a GPU fallback, and raises
    /// <see cref="BindableObject.PropertyChanged"/>. Without the PageCurl
    /// handler it stays <see cref="PageRenderBackend.Gpu"/>.
    /// </summary>
    public PageRenderBackend ActiveRenderBackend => (PageRenderBackend)GetValue(ActiveRenderBackendProperty);

    /// <summary>
    /// Gets or sets the graphics API of the GPU surface:
    /// <see cref="PageGpuApi.Auto"/> (the default) keeps SkiaSharp's own GPU
    /// view; <see cref="PageGpuApi.Metal"/> draws through SkiaSharp's
    /// <c>SKMetalView</c> on iOS and Mac Catalyst. It applies while
    /// <see cref="ActiveRenderBackend"/> is <see cref="PageRenderBackend.Gpu"/>
    /// and takes effect only with <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/>.
    /// </summary>
    public PageGpuApi GpuApi
    {
        get => (PageGpuApi)GetValue(GpuApiProperty);
        set => SetValue(GpuApiProperty, value);
    }

    /// <summary>
    /// Gets or sets how turning pages are lit: <see cref="PageLightingQuality.Auto"/>
    /// (the default) lets the library choose and currently shades per vertex,
    /// as earlier releases did; <see cref="PageLightingQuality.Shader"/> adds a
    /// specular highlight along the bend, a soft shadow on the page underneath
    /// and a shadow along the turning sheet's edges, drawn on the GPU. It works
    /// with or without <see cref="PageCurlAppBuilderExtensions.UsePageCurl"/>.
    /// </summary>
    public PageLightingQuality LightingQuality
    {
        get => (PageLightingQuality)GetValue(LightingQualityProperty);
        set => SetValue(LightingQualityProperty, value);
    }

    /// <summary>
    /// Gets or sets whether turn and settle animations may run above 60 frames per
    /// second. <see langword="false"/> (the default) caps them at 60.
    /// <see langword="true"/> lets them follow the screen's refresh rate up to 120
    /// frames per second; 60 Hz screens are unaffected.
    /// </summary>
    /// <remarks>
    /// <para>
    /// Higher frame rates look smoother but use more battery and run the GPU
    /// warmer while pages move. The view draws frames only while a page turns or
    /// settles; an idle view draws nothing whatever this is set to.
    /// </para>
    /// <para>
    /// On iPhone, iOS keeps apps at 60 Hz unless the app's <c>Info.plist</c> sets
    /// <c>CADisableMinimumFrameDurationOnPhone</c> to <c>true</c>; without that key
    /// this property has no effect there. iPad and Mac do not need the key. On
    /// Android, frames follow the display's current refresh rate; the view does
    /// not ask the system to change it. iOS and Android may still lower the rate,
    /// for example in Low Power Mode.
    /// </para>
    /// <para>
    /// A change applies from the next turn or settle animation, without recreating
    /// the view; an animation already running keeps its rate.
    /// </para>
    /// </remarks>
    public bool PreferHighRefreshRate
    {
        get => (bool)GetValue(PreferHighRefreshRateProperty);
        set => SetValue(PreferHighRefreshRateProperty, value);
    }

    /// <summary>
    /// Gets the lighting this view draws with: <see cref="PageLightingQuality.Shader"/>
    /// when it is requested (directly or through <see cref="PageLightingQuality.Auto"/>),
    /// the view draws on the GPU and the lighting effect compiled; otherwise
    /// <see cref="PageLightingQuality.Vertex"/>.
    /// </summary>
    public PageLightingQuality ActiveLightingQuality => ActiveRenderBackend == PageRenderBackend.Software
        ? PageLightingQuality.Vertex
        : _renderer.ActiveLightingQuality;

    /// <summary>Why the lighting effect could not be created, for diagnostics; null if it never failed.</summary>
    internal string? LightingFailure => _renderer.LightingFailure;

    /// <summary>Why the PageCurl handler last gave up the GPU surface, for diagnostics; null if it never did.</summary>
    internal string? RenderBackendFailure { get; private set; }

    /// <summary>The software backend's renderer, created on first use.</summary>
    internal PageSoftwareRenderer SoftwareRenderer => _softwareRenderer ??= new PageSoftwareRenderer(_options);

    /// <summary>The software backend's renderer if it has been created.</summary>
    internal PageSoftwareRenderer? SoftwareRendererIfCreated => _softwareRenderer;

    public PageCurlOptions Options => _options;

    /// <summary>
    /// Gets the mesh this view draws: <see cref="PageMeshTessellation.Grid"/> or
    /// <see cref="PageMeshTessellation.Adaptive"/>, with
    /// <see cref="PageMeshTessellation.Auto"/> in <see cref="PageCurlOptions.Tessellation"/>
    /// resolved to the library default.
    /// </summary>
    public PageMeshTessellation ActiveTessellation => ActiveRenderBackend == PageRenderBackend.Software
        ? SoftwareRenderer.Tessellation
        : _renderer.Tessellation;

    /// <summary>The renderer behind this view, for tests and diagnostics.</summary>
    internal PageCurlRenderer PageRenderer => _renderer;

    /// <summary>
    /// Gets the pixel dimensions of the most recently painted surface. It is
    /// zero until the view has produced its first paint frame.
    /// </summary>
    public Vector2 LastCanvasSize => _canvasSize;

    /// <summary>Gets the most recently painted page-content rectangle.</summary>
    public PageViewportRect LastContentViewport => _contentViewport;

    public bool PerformanceDiagnosticsEnabled { get; set; }

    public PageTurnPerformanceSnapshot PerformanceSnapshot => new(
        _frameCount,
        _lastFrameMilliseconds,
        _frameCount == 0 ? 0 : _totalFrameMilliseconds / _frameCount,
        _lastFrameAllocatedBytes,
        _maxFrameAllocatedBytes);

    public void ResetPerformanceSnapshot()
    {
        _frameCount = 0;
        _lastFrameMilliseconds = 0;
        _totalFrameMilliseconds = 0;
        _lastFrameAllocatedBytes = 0;
        _maxFrameAllocatedBytes = 0;
    }

    public event EventHandler<PageTurnCompletedEventArgs>? PageTurnCompleted
    {
        add => Controller.PageTurnCompleted += value;
        remove => Controller.PageTurnCompleted -= value;
    }

    public event EventHandler<PageChangeThresholdCrossedEventArgs>? PageChangeThresholdCrossed
    {
        add => Controller.PageChangeThresholdCrossed += value;
        remove => Controller.PageChangeThresholdCrossed -= value;
    }

    public bool TryTurn(PageTurnDirection direction)
    {
        var pageSize = _contentViewport.Size;
        if (!IsValidPageSize(pageSize))
        {
            var canvasSize = GetFallbackCanvasSize();
            pageSize = GetContentViewport(canvasSize).Size;
        }

        return TryTurn(direction, pageSize);
    }

    internal bool TryTurn(PageTurnDirection direction, Vector2 pageSize)
    {
        if (_handlerDisconnected) return false;

        if (!Controller.BeginProgrammaticTurn(pageSize, direction, animate: !ReduceMotion))
        {
            return false;
        }

        StartAnimationLoop();
        InvalidateSurface();
        return true;
    }

    public void CancelInteraction()
    {
        var wasActive = Controller.Snapshot.State != PageTurnState.Idle;
        _pointerCapture.Cancel();
        StopAnimationLoop();
        Controller.Cancel(animate: false);
        if (wasActive) InvalidateSurface();
    }

    internal bool TryBeginInteraction(
        Vector2 pointer,
        Vector2 pageSize,
        PageAnchor lockedAnchor)
    {
        if (_handlerDisconnected
            || Controller.Snapshot.State != PageTurnState.Idle
            || !Controller.BeginDrag(pointer, pageSize, lockedAnchor))
        {
            return false;
        }

        InvalidateSurface();
        return true;
    }

    internal void UpdateInteraction(Vector2 pointer)
    {
        Controller.UpdateDrag(
            pointer,
            AnimationTimestampProvider() / (double)Stopwatch.Frequency);
        InvalidateSurface();
    }

    internal void EndInteraction(bool cancelled)
    {
        if (cancelled)
        {
            Controller.Cancel(animate: !ReduceMotion);
        }
        else
        {
            Controller.EndDrag(animate: !ReduceMotion);
        }

        StartAnimationLoop();
        InvalidateSurface();
    }

    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        _surfaceGeneration++;
        if (Handler is null)
        {
            _handlerDisconnected = true;
            _pointerCapture.Cancel();
            StopAnimationLoop();
            ReleaseFrameClock();
            Controller.Cancel(animate: false);
            DetachViewHandlers();
            _renderer.ReleaseResources();
            _softwareRenderer?.ReleaseResources();
            return;
        }

        _handlerDisconnected = false;
        AttachViewHandlers();
        _renderer.EnsureResources();
        StartAnimationLoop();
        InvalidateSurface();
        QueueSurfaceRecovery();
    }

    protected override void OnPropertyChanged(string? propertyName = null)
    {
        base.OnPropertyChanged(propertyName);
        // A hidden idle GL surface may have consumed earlier invalidations.
        // Showing it must paint its current images even when they are unchanged.
        if (propertyName == IsVisibleProperty.PropertyName && IsVisible && !_handlerDisconnected)
            InvalidateSurface();
    }

    private static void OnVisualPropertyChanged(BindableObject bindable, object? oldValue, object? newValue)
    {
        var view = (PageTurnView)bindable;
        if (!view._handlerDisconnected)
        {
            view.InvalidateSurface();
        }
    }

    private static void OnLightingQualityChanged(BindableObject bindable, object? oldValue, object? newValue)
    {
        var view = (PageTurnView)bindable;
        view._renderer.LightingQuality = (PageLightingQuality)newValue!;
        OnVisualPropertyChanged(bindable, oldValue, newValue);
    }

    private static void OnInteractionOptionChanged(
        BindableObject bindable,
        object? oldValue,
        object? newValue)
    {
        var view = (PageTurnView)bindable;
        view._options.PageChangeThreshold = view.PageChangeThreshold;
        view._options.FlickEnabled = view.FlickEnabled;
        view._options.FlickVelocityThreshold = view.FlickVelocityThreshold;
    }

    private static void OnLockedEdgeChanged(
        BindableObject bindable,
        object? oldValue,
        object? newValue)
    {
        var view = (PageTurnView)bindable;
        if (!view._syncingAnchor)
        {
            view._syncingAnchor = true;
            view.LockedAnchor = PageAnchorExtensions.FromEdge((PageEdge)newValue!);
            view._syncingAnchor = false;
        }

        OnVisualPropertyChanged(bindable, oldValue, newValue);
    }

    private static void OnLockedAnchorChanged(
        BindableObject bindable,
        object? oldValue,
        object? newValue)
    {
        var view = (PageTurnView)bindable;
        if (!view._syncingAnchor)
        {
            view._syncingAnchor = true;
            var anchor = (PageAnchor)newValue!;
            view.LockedEdge = anchor.TryGetEdge(out var edge) ? edge : PageEdge.Auto;
            view._syncingAnchor = false;
        }

        OnVisualPropertyChanged(bindable, oldValue, newValue);
    }

    private void OnPaintSurface(object? sender, SKPaintGLSurfaceEventArgs e)
    {
        if (_handlerDisconnected)
        {
            return;
        }

        var measure = PerformanceDiagnosticsEnabled;
        var startTimestamp = measure ? Stopwatch.GetTimestamp() : 0;
        var startAllocatedBytes = measure ? GC.GetAllocatedBytesForCurrentThread() : 0;
        try
        {
            var info = e.Info;
            _canvasSize = new Vector2(MathF.Max(info.Width, 0), MathF.Max(info.Height, 0));
            _contentViewport = GetContentViewport(_canvasSize);
            var snapshot = Controller.Snapshot;
            var pose = snapshot.State == PageTurnState.Idle
                ? default
                : Controller.GetCurlPose(_contentViewport.Size);
            var frame = new PageCurlRenderFrame(
                ToSkColor(SurfaceColor),
                _contentViewport,
                FrontImage,
                BackImage,
                UnderPageImage,
                PreviousPageImage,
                BacksideMode,
                BacksideDimFactor,
                ToSkColor(BacksideColor),
                snapshot,
                pose);
            if (e is SoftwarePaintSurfaceEventArgs)
            {
                SoftwareRenderer.Render(e.Surface.Canvas, info, in frame);
            }
            else
            {
                _renderer.Render(e.Surface.Canvas, e.Surface.Context, in frame);
            }
        }
        finally
        {
            if (measure)
            {
                var elapsedMilliseconds = (Stopwatch.GetTimestamp() - startTimestamp) * 1000d / Stopwatch.Frequency;
                var allocatedBytes = GC.GetAllocatedBytesForCurrentThread() - startAllocatedBytes;
                _frameCount++;
                _lastFrameMilliseconds = elapsedMilliseconds;
                _totalFrameMilliseconds += elapsedMilliseconds;
                _lastFrameAllocatedBytes = allocatedBytes;
                _maxFrameAllocatedBytes = Math.Max(_maxFrameAllocatedBytes, allocatedBytes);
            }
        }
    }

    /// <summary>
    /// Paints one frame of the software backend: the PageCurl handler calls
    /// this from its raster canvas. Subscribers of <see cref="SKGLView.PaintSurface"/>
    /// receive the raster surface; its <c>Context</c> and the event's
    /// <see cref="SKPaintGLSurfaceEventArgs.BackendRenderTarget"/> are null.
    /// </summary>
    internal void PaintSoftwareFrame(SKSurface surface, SKImageInfo info, SKImageInfo rawInfo)
    {
        ArgumentNullException.ThrowIfNull(surface);
        ((SkiaSharp.Views.Maui.ISKGLView)this).OnPaintSurface(new SoftwarePaintSurfaceEventArgs(surface, info, rawInfo));
    }

    /// <summary>Called by the PageCurl handler when it hosts a surface for <paramref name="backend"/>.</summary>
    internal void OnRenderBackendActivated(PageRenderBackend backend, string? failure)
    {
        if (failure is not null) RenderBackendFailure = failure;
        if (backend != PageRenderBackend.Software)
        {
            // The owned low-resolution surface is not needed on the GPU.
            _softwareRenderer?.ReleaseResources();
        }

        SetValue(ActiveRenderBackendPropertyKey, backend);
    }

    private void OnTouch(object? sender, SKTouchEventArgs e)
    {
        if (_handlerDisconnected)
        {
            return;
        }

        switch (e.ActionType)
        {
            case SKTouchAction.Pressed:
                if (!TryGetPagePointer(e.Location, out var pressedPointer, out var pageSize))
                {
                    break;
                }

                if (!_pointerCapture.TryCapture(e.Id))
                {
                    e.Handled = true;
                    break;
                }

                if (TryBeginInteraction(pressedPointer, pageSize, LockedAnchor))
                {
                    e.Handled = true;
                }
                else
                {
                    _pointerCapture.Cancel();
                }

                break;
            case SKTouchAction.Moved:
                if (_pointerCapture.Owns(e.Id))
                {
                    UpdateInteraction(ToPagePointer(e.Location));
                    e.Handled = true;
                }

                break;
            case SKTouchAction.Released:
            case SKTouchAction.Cancelled:
                if (_pointerCapture.Release(e.Id))
                {
                    EndInteraction(cancelled: e.ActionType == SKTouchAction.Cancelled);
                    e.Handled = true;
                }

                break;
        }
    }

    private void StartAnimationLoop()
    {
        if (_handlerDisconnected || _animationLoopActive || Controller.Snapshot.State != PageTurnState.Settling || Dispatcher is null)
        {
            return;
        }

        var clock = _frameClock ??= FrameClockFactory(Dispatcher);
        _animationLoopActive = true;
        var generation = ++_animationGeneration;
        var timestampProvider = AnimationTimestampProvider;
        var previousTimestamp = timestampProvider();
        // End any run this view no longer tracks before starting the new one.
        clock.Stop();
        // Read on every start, so a PreferHighRefreshRate change applies to the
        // next animation on the same clock.
        clock.MaximumFramesPerSecond = FrameClock.MaximumFramesPerSecondFor(PreferHighRefreshRate);
        var started = clock.Start(() =>
        {
            if (_handlerDisconnected || Handler is null || generation != _animationGeneration)
            {
                if (generation == _animationGeneration)
                {
                    _animationLoopActive = false;
                }

                return false;
            }

            var timestamp = timestampProvider();
            var elapsedSeconds = (timestamp - previousTimestamp) / (double)Stopwatch.Frequency;
            previousTimestamp = timestamp;
            var active = Controller.Tick(elapsedSeconds);
            InvalidateSurface();
            if (generation != _animationGeneration) return false;
            _animationLoopActive = active;

            return active;
        });
        if (!started && generation == _animationGeneration) _animationLoopActive = false;
    }

    // Retained with its original signature: the native Apple fixture
    // (NativeMeshTests) invokes it through reflection.
    private static void DrawMesh(
        SKCanvas canvas,
        MeshVertex[] vertices,
        int count,
        SKImage? image,
        PageBacksideMode backsideMode,
        float dimFactor,
        SKColor solidColor,
        SKPaint paint,
        ref SKShader? shader,
        ref SKImage? shaderImage,
        SKPoint[] points,
        SKPoint[] texturePoints,
        SKColor[] colors,
        SKPoint offset,
        PageEdge freeEdge,
        ref int previousCount) =>
        PageCurlRenderer.DrawMesh(
            canvas,
            vertices,
            count,
            image,
            backsideMode,
            dimFactor,
            solidColor,
            paint,
            ref shader,
            ref shaderImage,
            points,
            texturePoints,
            colors,
            offset,
            freeEdge,
            ref previousCount);

    private void AttachViewHandlers()
    {
        if (_eventsAttached || _handlerDisconnected)
        {
            return;
        }

        PaintSurface += OnPaintSurface;
        Touch += OnTouch;
        SizeChanged += OnSizeChanged;
        _eventsAttached = true;
    }

    private void DetachViewHandlers()
    {
        if (!_eventsAttached)
        {
            return;
        }

        PaintSurface -= OnPaintSurface;
        Touch -= OnTouch;
        SizeChanged -= OnSizeChanged;
        _eventsAttached = false;
    }

    private void OnSizeChanged(object? sender, EventArgs e) => InvalidateSurface();

    private void QueueSurfaceRecovery()
    {
        var generation = _surfaceGeneration;
        Dispatcher.DispatchDelayed(TimeSpan.FromMilliseconds(1500), () =>
        {
            if (generation == _surfaceGeneration
                && !_handlerDisconnected
                && Handler is not null)
            {
                // An iOS GL surface can reject its first draw while the native
                // window is still becoming active. One on-demand retry avoids
                // a blank idle page without enabling a permanent render loop.
                // Kept for the Metal surface (plan item R5): SKMetalView also
                // skips a draw without a drawable, and the retry costs one frame.
                InvalidateSurface();
            }
        });
    }

    private void StopAnimationLoop()
    {
        _animationGeneration++;
        _animationLoopActive = false;
        _frameClock?.Stop();
    }

    // Handler teardown: no clock outlives the native view.
    private void ReleaseFrameClock()
    {
        var clock = _frameClock;
        _frameClock = null;
        clock?.Dispose();
    }

    // Fitted viewports may letterbox, so presses outside the page are rejected.
    private bool UsesFittedViewport =>
        PageAspectRatio > 0 || ContentScale == PageContentScale.AspectFit;

    private PageViewportRect GetContentViewport(Vector2 canvasSize)
    {
        if (!IsValidPageSize(canvasSize))
        {
            return default;
        }

        var image = FrontImage ?? UnderPageImage;
        if (UsesFittedViewport)
        {
            var intrinsicSize = image is null
                ? Vector2.Zero
                : new Vector2(image.Width, image.Height);
            var fitted = PageAspectLayout.Fit(canvasSize, PageAspectRatio, intrinsicSize);
            return PageAspectLayout.PlaceHorizontal(
                fitted,
                canvasSize.X,
                PageHorizontalPlacement);
        }

        return new PageViewportRect(Vector2.Zero, canvasSize);
    }

    private bool TryGetPagePointer(SKPoint location, out Vector2 pointer, out Vector2 pageSize)
    {
        if (!_contentViewport.IsValid)
        {
            var canvasSize = GetFallbackCanvasSize();
            _contentViewport = GetContentViewport(canvasSize);
        }

        pageSize = _contentViewport.Size;
        if (!IsValidPageSize(pageSize))
        {
            pointer = default;
            return false;
        }

        var raw = new Vector2(location.X, location.Y);
        var right = _contentViewport.Origin.X + pageSize.X;
        var bottom = _contentViewport.Origin.Y + pageSize.Y;
        if (UsesFittedViewport
            && (raw.X < _contentViewport.Origin.X
                || raw.X > right
                || raw.Y < _contentViewport.Origin.Y
                || raw.Y > bottom))
        {
            pointer = default;
            return false;
        }

        pointer = raw - _contentViewport.Origin;
        return true;
    }

    private Vector2 GetFallbackCanvasSize()
    {
        var pixels = CanvasSize;
        return pixels.Width > 0 && pixels.Height > 0
            ? new Vector2(pixels.Width, pixels.Height)
            : new Vector2((float)Math.Max(Width, 0), (float)Math.Max(Height, 0));
    }

        private Vector2 ToPagePointer(SKPoint location)
    {
        var viewport = _contentViewport.IsValid
            ? _contentViewport
            : GetContentViewport(GetFallbackCanvasSize());
        return new Vector2(location.X - viewport.Origin.X, location.Y - viewport.Origin.Y);
    }

    // Marks a frame drawn by the software backend. GPU frames come from
    // SkiaSharp with a backend render target; this type is never one of them.
    private sealed class SoftwarePaintSurfaceEventArgs(SKSurface surface, SKImageInfo info, SKImageInfo rawInfo)
        : SKPaintGLSurfaceEventArgs(surface, null!, GRSurfaceOrigin.TopLeft, info, rawInfo);

    private static bool IsValidPageSize(Vector2 value) =>
        float.IsFinite(value.X) && float.IsFinite(value.Y) && value.X > 0 && value.Y > 0;

    private static SKColor ToSkColor(Color color) => new(
        ToByte(color.Red),
        ToByte(color.Green),
        ToByte(color.Blue),
        ToByte(color.Alpha));

    private static byte ToByte(float component) =>
        (byte)Math.Clamp((int)MathF.Round(component * 255), 0, 255);
}
