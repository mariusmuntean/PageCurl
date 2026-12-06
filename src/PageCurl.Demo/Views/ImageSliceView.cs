using SkiaSharp;
using SkiaSharp.Views.Maui;
using SkiaSharp.Views.Maui.Controls;

namespace PageCurl.Demo.Views;

// One page of a picture that spans several pages side by side: draws slice
// `slice` of `sliceCount` equal vertical slices of the image, scaled to fill
// the view edge to edge (cropping, never letterboxing), so neighbouring pages
// continue the same picture across the gutter. A single slice draws the whole
// image full-bleed. The image is borrowed; its owner disposes it after the
// view is detached (Magazine scene, plan item D6; meant for D7 as well).
internal sealed class ImageSliceView : SKCanvasView
{
    // Pages are drawn near the picture's own scale; no mipmaps to build per draw.
    private static readonly SKSamplingOptions Sampling = new(SKFilterMode.Linear, SKMipmapMode.None);
    private readonly SKImage _image;

    public ImageSliceView(SKImage image, int slice = 0, int sliceCount = 1)
    {
        ArgumentNullException.ThrowIfNull(image);
        ArgumentOutOfRangeException.ThrowIfLessThan(sliceCount, 1);
        ArgumentOutOfRangeException.ThrowIfNegative(slice);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(slice, sliceCount);
        _image = image;
        Slice = slice;
        SliceCount = sliceCount;
        EnableTouchEvents = false;
        InputTransparent = true;
    }

    public int Slice { get; }

    public int SliceCount { get; }

    // The part of the image this page shows, in image pixels.
    public static SKRect SourceRect(SKImage image, int slice, int sliceCount)
    {
        var width = (float)image.Width / sliceCount;
        return new SKRect(width * slice, 0, width * (slice + 1), image.Height);
    }

    // The part of `source` that fills `destination` without letterboxing:
    // centred, cropped on the axis that is too long.
    public static SKRect FillCrop(SKRect source, SKSize destination)
    {
        if (destination.Width <= 0 || destination.Height <= 0) return source;
        var target = destination.Width / destination.Height;
        var actual = source.Width / source.Height;
        if (actual > target)
        {
            var width = source.Height * target;
            var left = source.Left + ((source.Width - width) / 2);
            return new SKRect(left, source.Top, left + width, source.Bottom);
        }

        var height = source.Width / target;
        var top = source.Top + ((source.Height - height) / 2);
        return new SKRect(source.Left, top, source.Right, top + height);
    }

#if IOS || MACCATALYST
    protected override void OnHandlerChanged()
    {
        base.OnHandlerChanged();
        LimitPixelDensity();
    }

    protected override void OnSizeAllocated(double width, double height)
    {
        base.OnSizeAllocated(width, height);
        LimitPixelDensity();
    }

    // Draw no more pixels than the slice has: a page wider than the slice in
    // device pixels would only upscale the same picture at several times the
    // cost per frame and per snapshot. The view still draws at the display
    // density where the slice is sharper than that. (Apple only: the canvas
    // follows the native view's content scale there.)
    private void LimitPixelDensity()
    {
        if (Handler?.PlatformView is not UIKit.UIView view || Width <= 0) return;
        var display = view.TraitCollection.DisplayScale > 0 ? (double)view.TraitCollection.DisplayScale : 1;
        var scale = (nfloat)Math.Clamp(SourceRect(_image, Slice, SliceCount).Width / Width, 1, display);
        if (Math.Abs(view.ContentScaleFactor - scale) < 0.01) return;
        view.ContentScaleFactor = scale;
        view.SetNeedsDisplay();
    }
#endif

    protected override void OnPaintSurface(SKPaintSurfaceEventArgs e)
    {
        base.OnPaintSurface(e);
        var canvas = e.Surface.Canvas;
        canvas.Clear(SKColors.Transparent);
        // The owner may dispose the image while a detached view still paints.
        if (_image.Handle == IntPtr.Zero) return;
        var size = new SKSize(e.Info.Width, e.Info.Height);
        var source = FillCrop(SourceRect(_image, Slice, SliceCount), size);
        canvas.DrawImage(_image, source, new SKRect(0, 0, size.Width, size.Height), Sampling);
    }
}
