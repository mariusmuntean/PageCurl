using CoreGraphics;
using Foundation;
using SkiaSharp;
using SkiaSharp.Views.iOS;
using UIKit;
using MauiPaintGLSurfaceEventArgs = SkiaSharp.Views.Maui.SKPaintGLSurfaceEventArgs;
using MauiTouchAction = SkiaSharp.Views.Maui.SKTouchAction;
using MauiTouchEventArgs = SkiaSharp.Views.Maui.SKTouchEventArgs;

namespace PageCurl.Maui;

/// <summary>
/// The Metal GPU surface (plan item R5): SkiaSharp's <see cref="SKMetalView"/>
/// hosted directly by <see cref="PageTurnViewHandler"/> on iOS and Mac Catalyst.
/// </summary>
/// <remarks>
/// The view draws on demand (<c>Paused</c> with <c>EnableSetNeedsDisplay</c>):
/// every invalidation, including each tick of the display-synchronized clock
/// while a turn settles, marks it for the next display pass, so idle views run
/// no loop. The owner's <c>HasRenderLoop</c> switches to MTKView's own
/// loop. Frames reach the host as the view's GPU paint, with SkiaSharp's MAUI
/// event arguments and pixel scaling; touches follow SkiaSharp's MAUI touch
/// handler (pixel coordinates, ignored presses released to other recognizers).
/// The view creates and owns its <see cref="GRContext"/>, as SkiaSharp's own
/// Metal view does; caller images are never disposed here.
/// </remarks>
internal sealed class PageMetalSurface : IPageRenderSurface
{
    private readonly IPageRenderSurfaceHost _host;
    private readonly MetalView _view;
    private readonly TouchRecognizer _touch;
    private bool _disposed;

    private PageMetalSurface(IPageRenderSurfaceHost host, PageTurnView owner)
    {
        _host = host;
        _view = new MetalView
        {
            BackgroundColor = UIColor.Clear,
            Opaque = false,
        };

        // SKMetalView only logs when the system has no Metal device; it would
        // then never draw. Report it as a creation failure instead.
        if (_view.Device is null)
        {
            _view.Dispose();
            throw new InvalidOperationException("Metal is not available on this device.");
        }

        _view.Surface = this;
        _touch = new TouchRecognizer(this);
        Update(owner);
    }

    public PageRenderBackend Backend => PageRenderBackend.Gpu;

    public object? PlatformView => _view;

    /// <summary>The hosted view, for tests.</summary>
    internal SKMetalView View => _view;

    /// <summary>Whether the touch recognizer is attached to the view, for tests.</summary>
    internal bool TouchAttached => _touch.View is not null;

    /// <summary>Creates the surface; throws when the system has no Metal device.</summary>
    public static IPageRenderSurface Create(IPageRenderSurfaceHost host, PageTurnView owner) => new PageMetalSurface(host, owner);

    public void Invalidate()
    {
        if (_disposed) return;
        if (NSThread.IsMain)
        {
            RequestDisplay();
        }
        else
        {
            _view.BeginInvokeOnMainThread(RequestDisplay);
        }
    }

    public void Update(PageTurnView owner)
    {
        if (_disposed) return;
        var pixelScalingChanged = _view.IgnorePixelScaling != owner.IgnorePixelScaling;
        _view.IgnorePixelScaling = owner.IgnorePixelScaling;
        // The inner view is never in the MAUI tree; the loop follows the owner,
        // like SkiaSharp's GL view in MauiRenderSurface.
        var loop = owner.HasRenderLoop && owner.Window is not null;
        _view.Paused = !loop;
        _view.EnableSetNeedsDisplay = !loop;
        _touch.SetEnabled(_view, owner.EnableTouchEvents);
        if (pixelScalingChanged) RequestDisplay();
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _touch.Detach(_view);
        _view.Surface = null;
        // No further draws; the view keeps its GRContext until it is collected,
        // as SkiaSharp's own Metal view does.
        _view.Paused = true;
        _view.EnableSetNeedsDisplay = false;
    }

    private void RequestDisplay()
    {
        // MTKView's own loop draws every frame; on demand, mark it once.
        if (!_disposed && _view.Paused && _view.EnableSetNeedsDisplay) _view.SetNeedsDisplay();
    }

    private void OnPaint(MetalView view, SKPaintMetalSurfaceEventArgs e)
    {
        if (_disposed) return;
        var info = e.Info;
        var rawInfo = e.RawInfo;
        if (view.IgnorePixelScaling)
        {
            // As SkiaSharp's MAUI Metal view: draw in points on a scaled canvas.
            var canvas = e.Surface.Canvas;
            canvas.Scale((float)view.ContentScaleFactor);
            canvas.Save();
            rawInfo = info;
            info = info.WithSize(new SKSizeI((int)view.Bounds.Width, (int)view.Bounds.Height));
        }

        _host.OnGpuPaint(this, new MauiPaintGLSurfaceEventArgs(e.Surface, e.BackendRenderTarget, e.Origin, info, rawInfo));
    }

    private bool OnTouch(MauiTouchAction action, UITouch touch, bool inContact) =>
        _touch.View is { } view
        && DeliverTouch(action, ((IntPtr)touch.Handle).ToInt64(), touch.LocationInView(view), inContact);

    /// <summary>
    /// Routes one touch at <paramref name="location"/> (view points) to the host
    /// in canvas pixels, or in points with <c>IgnorePixelScaling</c>, and returns
    /// whether it was handled. The recognizer's path; the native fixture calls it
    /// because it cannot create <see cref="UITouch"/> values.
    /// </summary>
    internal bool DeliverTouch(MauiTouchAction action, long id, CGPoint location, bool inContact)
    {
        if (_disposed) return false;
        double x = location.X;
        double y = location.Y;
        if (!_view.IgnorePixelScaling)
        {
            var scale = _view.ContentScaleFactor;
            x *= scale;
            y *= scale;
        }

        var args = new MauiTouchEventArgs(id, action, new SKPoint((float)x, (float)y), inContact);
        _host.OnTouch(this, args);
        return args.Handled;
    }

    private sealed class MetalView : SKMetalView
    {
        public PageMetalSurface? Surface { get; set; }

        public bool IgnorePixelScaling { get; set; }

        protected override void OnPaintSurface(SKPaintMetalSurfaceEventArgs e) => Surface?.OnPaint(this, e);
    }

    // SkiaSharp's MAUI touch handler for Apple views, which is internal to
    // SkiaSharp: one recognizer that never recognizes, reporting each touch.
    private sealed class TouchRecognizer : UIGestureRecognizer
    {
        private PageMetalSurface? _surface;

        public TouchRecognizer(PageMetalSurface surface)
        {
            _surface = surface;
        }

        public void SetEnabled(UIView view, bool enabled)
        {
            if (!view.UserInteractionEnabled) view.UserInteractionEnabled = enabled;
            var attached = Attached(view);
            if (enabled && !attached)
            {
                view.AddGestureRecognizer(this);
            }
            else if (!enabled && attached)
            {
                view.RemoveGestureRecognizer(this);
            }
        }

        public void Detach(UIView view)
        {
            SetEnabled(view, false);
            _surface = null;
        }

        public override void TouchesBegan(NSSet touches, UIEvent evt)
        {
            base.TouchesBegan(touches, evt);
            foreach (var touch in touches.ToArray<UITouch>())
            {
                if (!Fire(MauiTouchAction.Pressed, touch, true)) IgnoreTouch(touch, evt);
            }
        }

        public override void TouchesMoved(NSSet touches, UIEvent evt)
        {
            base.TouchesMoved(touches, evt);
            foreach (var touch in touches.ToArray<UITouch>()) Fire(MauiTouchAction.Moved, touch, true);
        }

        public override void TouchesEnded(NSSet touches, UIEvent evt)
        {
            base.TouchesEnded(touches, evt);
            foreach (var touch in touches.ToArray<UITouch>()) Fire(MauiTouchAction.Released, touch, false);
        }

        public override void TouchesCancelled(NSSet touches, UIEvent evt)
        {
            base.TouchesCancelled(touches, evt);
            foreach (var touch in touches.ToArray<UITouch>()) Fire(MauiTouchAction.Cancelled, touch, false);
        }

        private bool Fire(MauiTouchAction action, UITouch touch, bool inContact) =>
            _surface?.OnTouch(action, touch, inContact) ?? false;

        private bool Attached(UIView view)
        {
            var recognizers = view.GestureRecognizers;
            if (recognizers is null) return false;
            foreach (var recognizer in recognizers)
            {
                if (ReferenceEquals(recognizer, this)) return true;
            }

            return false;
        }
    }
}
