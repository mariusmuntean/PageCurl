using Microsoft.Maui;
using Microsoft.Maui.Controls;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;
using SkiaSharp.Views.Maui.Handlers;

namespace PageCurl.Maui;

/// <summary>Receives paints and touches from the surface a <see cref="PageTurnViewHandler"/> hosts.</summary>
internal interface IPageRenderSurfaceHost
{
    /// <summary>
    /// The graphics API for a GPU surface created now:
    /// <see cref="PageGpuApi.OpenGL"/> (SkiaSharp's own GPU view) or
    /// <see cref="PageGpuApi.Metal"/>, never <see cref="PageGpuApi.Auto"/>.
    /// </summary>
    PageGpuApi GpuApi { get; }

    /// <summary>A GPU frame. May run on a render thread.</summary>
    void OnGpuPaint(IPageRenderSurface surface, SKPaintGLSurfaceEventArgs e);

    /// <summary>A raster frame, on the UI thread.</summary>
    void OnSoftwarePaint(IPageRenderSurface surface, SKPaintSurfaceEventArgs e);

    void OnTouch(IPageRenderSurface surface, SKTouchEventArgs e);
}

/// <summary>One native drawing surface hosted by <see cref="PageTurnViewHandler"/>.</summary>
internal interface IPageRenderSurface : IDisposable
{
    PageRenderBackend Backend { get; }

    /// <summary>The native view to place in the handler's container.</summary>
    object? PlatformView { get; }

    void Invalidate();

    /// <summary>Copies the owner's touch, pixel-scaling and render-loop settings.</summary>
    void Update(PageTurnView owner);
}

/// <summary>Creates the surface for <paramref name="backend"/>; throws when it cannot.</summary>
internal delegate IPageRenderSurface PageRenderSurfaceFactory(
    PageRenderBackend backend,
    IPageRenderSurfaceHost host,
    IMauiContext context,
    PageTurnView owner);

/// <summary>
/// A surface backed by SkiaSharp's own MAUI handlers: an <see cref="SKGLView"/>
/// for <see cref="PageRenderBackend.Gpu"/> or an <see cref="SKCanvasView"/> for
/// <see cref="PageRenderBackend.Software"/>. The inner element is not part of
/// the MAUI tree; its native view lives in the owner's container, and its
/// touch handling and pixel scaling are SkiaSharp's. <see cref="Create"/> also
/// creates the Metal surface when the host asks for <see cref="PageGpuApi.Metal"/>.
/// </summary>
internal sealed class MauiRenderSurface : IPageRenderSurface
{
    private readonly View _view;
    private readonly IViewHandler _handler;
    private bool _disposed;

    private MauiRenderSurface(PageRenderBackend backend, IPageRenderSurfaceHost host, IMauiContext context, PageTurnView owner)
    {
        Backend = backend;
        if (backend == PageRenderBackend.Software)
        {
            var canvas = new SKCanvasView();
            canvas.PaintSurface += (_, e) => host.OnSoftwarePaint(this, e);
            canvas.Touch += (_, e) => host.OnTouch(this, e);
            _view = canvas;
            _handler = new SKCanvasViewHandler();
        }
        else
        {
            var gl = new GpuSurfaceView(owner);
            gl.PaintSurface += (_, e) => host.OnGpuPaint(this, e);
            gl.Touch += (_, e) => host.OnTouch(this, e);
            _view = gl;
#pragma warning disable CA1422 // SkiaSharp marks its Apple GL handler obsolete (use Metal: plan item R5).
            _handler = new SKGLViewHandler();
#pragma warning restore CA1422
        }

        Update(owner);
        _handler.SetMauiContext(context);
        try
        {
            _view.Handler = _handler;
            PlatformView = _handler.PlatformView
                ?? throw new InvalidOperationException($"The {backend} surface has no native view.");
        }
        catch
        {
            // Keep the creation error; a half-connected handler may fail to disconnect.
            try { Dispose(); }
            catch (Exception) { }
            throw;
        }
    }

    public PageRenderBackend Backend { get; }

    public object? PlatformView { get; }

    /// <summary>Whether <see cref="Create"/> can host the Metal surface: iOS and Mac Catalyst.</summary>
    public const bool MetalAvailable =
#if IOS || MACCATALYST
        true;
#else
        false;
#endif

    /// <summary>
    /// The <see cref="PageRenderSurfaceFactory"/> used outside tests: a GPU
    /// surface for <see cref="PageGpuApi.Metal"/> is a <c>PageMetalSurface</c>
    /// (iOS and Mac Catalyst); every other surface is SkiaSharp's MAUI view.
    /// </summary>
    public static IPageRenderSurface Create(
        PageRenderBackend backend,
        IPageRenderSurfaceHost host,
        IMauiContext context,
        PageTurnView owner)
    {
        if (backend == PageRenderBackend.Gpu && host.GpuApi == PageGpuApi.Metal)
        {
#if IOS || MACCATALYST
            return PageMetalSurface.Create(host, owner);
#else
            throw new PlatformNotSupportedException("Metal surfaces exist only on iOS and Mac Catalyst.");
#endif
        }

        return new MauiRenderSurface(backend, host, context, owner);
    }

    public void Invalidate()
    {
        if (_disposed) return;
        if (_view is SKCanvasView canvas) canvas.InvalidateSurface();
        else ((SKGLView)_view).InvalidateSurface();
    }

    public void Update(PageTurnView owner)
    {
        if (_disposed) return;
        if (_view is SKCanvasView canvas)
        {
            canvas.EnableTouchEvents = owner.EnableTouchEvents;
            canvas.IgnorePixelScaling = owner.IgnorePixelScaling;
            return;
        }

        var gl = (SKGLView)_view;
        gl.EnableTouchEvents = owner.EnableTouchEvents;
        gl.IgnorePixelScaling = owner.IgnorePixelScaling;
        gl.Handler?.UpdateValue(nameof(ISKGLView.HasRenderLoop));
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        if (_view.Handler is not null) _handler.DisconnectHandler();
    }

    // The inner GL element is never in a window, so SKGLView's own render-loop
    // check would always be false. It follows the owner instead.
    private sealed class GpuSurfaceView(PageTurnView owner) : SKGLView, ISKGLView
    {
        bool ISKGLView.HasRenderLoop => owner.HasRenderLoop && owner.Window is not null;
    }
}
