using System.Runtime.InteropServices;
using CoreGraphics;
using Microsoft.Maui.Controls;
using SkiaSharp;
using UIKit;

namespace PageCurl.Maui;

public sealed class PageContentSnapshotter : IPageContentSnapshotter
{
    private const CGImageAlphaInfo SrgbPremultipliedBgra =
        (CGImageAlphaInfo)(CGBitmapFlags.PremultipliedFirst | CGBitmapFlags.ByteOrder32Little);

    // One cached delegate: Skia calls it when the last reference to the
    // image's pixels goes away, on whichever thread drops that reference.
    private static readonly SKImageRasterReleaseDelegate FreePixels =
        static (pixels, _) => FreeNative(pixels);

    /// <summary>
    /// Plan item R3: draw the view hierarchy once, straight into the sRGB,
    /// premultiplied BGRA buffer the returned image wraps. <c>false</c>
    /// restores the previous three-pass capture (UIKit renderer, sRGB redraw,
    /// Skia copy).
    /// </summary>
    internal static bool SinglePassByDefault { get; set; } = true;

    /// <summary>
    /// <c>afterScreenUpdates</c> passed to <c>DrawViewHierarchy</c>. Kept at
    /// <c>true</c>: pending layout and content changes must be in the snapshot.
    /// </summary>
    internal static bool AfterScreenUpdatesByDefault { get; set; } = true;

    /// <summary>
    /// Optional resolution cap in pixels (single-pass only). When positive and
    /// the native pixel size exceeds it, the capture scale is lowered uniformly
    /// so the image fits. Empty, the default, captures at the display scale.
    /// </summary>
    internal SKSizeI MaximumPixelSize { get; set; }

    /// <summary>
    /// When <c>true</c>, <see cref="PageCurlView"/> and <see cref="PageSpreadView"/>
    /// cap their default snapshotter at the renderer's pixel size (the control's
    /// size at the display scale; the renderer spans the control and is hidden,
    /// so unpainted, while idle) before each capture. Off by default: captures
    /// stay at the display scale of the content.
    /// </summary>
    internal static bool CapToRendererPixelSizeByDefault { get; set; }

    internal static void ApplyRendererCap(IPageContentSnapshotter snapshotter, VisualElement control)
    {
        if (!CapToRendererPixelSizeByDefault || snapshotter is not PageContentSnapshotter apple) return;
        var size = new CGSize(Math.Max(control.Width, 0), Math.Max(control.Height, 0));
        apple.MaximumPixelSize = size.Width > 0 && size.Height > 0
            ? PixelSize(size, DisplayScale(size))
            : default;
    }

    public Task<SKImage> CaptureAsync(View content, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(content);
        cancellationToken.ThrowIfCancellationRequested();
        if (content.Handler?.PlatformView is not UIView nativeView)
        {
            throw new InvalidOperationException("The content must have an attached Apple handler.");
        }

        if (nativeView.Bounds.Width <= 0 || nativeView.Bounds.Height <= 0)
        {
            throw new InvalidOperationException("The content must be laid out before capture.");
        }

        // Copy pixels directly instead of round-tripping through a PNG:
        // capturing the same content repeatedly stays cheap and avoids
        // large transient encode and decode buffers.
        nativeView.LayoutIfNeeded();
        var image = SinglePassByDefault
            ? CaptureSinglePass(nativeView, MaximumPixelSize, AfterScreenUpdatesByDefault, cancellationToken)
            : CaptureThreePass(nativeView, AfterScreenUpdatesByDefault, cancellationToken);
        if (cancellationToken.IsCancellationRequested)
        {
            image.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
        }
        return Task.FromResult(image);
    }

    /// <summary>Pixel size of a capture at <paramref name="scale"/>; matches <c>UIGraphicsImageRenderer</c>.</summary>
    internal static SKSizeI PixelSize(CGSize size, nfloat scale) => new(
        checked((int)Math.Ceiling((double)(size.Width * scale))),
        checked((int)Math.Ceiling((double)(size.Height * scale))));

    /// <summary>
    /// The display scale of a capture before any cap: the scale of the format
    /// UIKit picks for a renderer of this size (no bitmap is allocated).
    /// </summary>
    internal static nfloat DisplayScale(CGSize size)
    {
        using var renderer = new UIGraphicsImageRenderer(size);
        using var format = (UIGraphicsImageRendererFormat)renderer.Format;
        return format.Scale;
    }

    /// <summary>The scale a capture of <paramref name="size"/> uses under <paramref name="maximum"/>.</summary>
    internal static nfloat CaptureScale(CGSize size, nfloat displayScale, SKSizeI maximum)
    {
        if (maximum.Width <= 0 || maximum.Height <= 0) return displayScale;
        var full = PixelSize(size, displayScale);
        if (full.Width <= maximum.Width && full.Height <= maximum.Height) return displayScale;
        var fit = Math.Min(maximum.Width / (double)size.Width, maximum.Height / (double)size.Height);
        // Round down to a whole pixel count on the limiting axis so ceiling
        // never exceeds the cap.
        var scale = (nfloat)Math.Min((double)displayScale, fit);
        while (PixelSize(size, scale).Width > maximum.Width || PixelSize(size, scale).Height > maximum.Height)
        {
            scale = (nfloat)Math.BitDecrement((double)scale);
        }
        return scale;
    }

    private static SKImage CaptureSinglePass(
        UIView nativeView, SKSizeI maximum, bool afterScreenUpdates, CancellationToken cancellationToken)
    {
        var bounds = nativeView.Bounds;
        var scale = CaptureScale(bounds.Size, DisplayScale(bounds.Size), maximum);
        var pixelSize = PixelSize(bounds.Size, scale);
        var width = pixelSize.Width;
        var height = pixelSize.Height;
        var rowBytes = checked(width * 4);
        var byteCount = checked((nuint)rowBytes * (nuint)height);
        // Zeroed: the capture starts transparent, as a non-opaque UIKit renderer does.
        var pixels = AllocZeroed(byteCount);
        var owned = true;
        try
        {
            using (var colorSpace = CGColorSpace.CreateSrgb())
            using (var context = new CGBitmapContext(pixels, width, height, 8, rowBytes, colorSpace, SrgbPremultipliedBgra))
            {
                // UIKit draws top-down in points; Core Graphics bitmaps are
                // bottom-up in pixels.
                context.TranslateCTM(0, height);
                context.ScaleCTM(scale, -scale);
                UIGraphics.PushContext(context);
                try
                {
                    nativeView.DrawViewHierarchy(bounds, afterScreenUpdates);
                }
                finally
                {
                    UIGraphics.PopContext();
                }
            }
            cancellationToken.ThrowIfCancellationRequested();
            using var skColorSpace = SKColorSpace.CreateSrgb();
            var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul, skColorSpace);
            using var pixmap = new SKPixmap(info, pixels, rowBytes);
            var image = SKImage.FromPixels(pixmap, FreePixels, null)
                ?? throw new InvalidOperationException("SkiaSharp could not wrap the content snapshot.");
            // The image now owns the buffer; Skia frees it through FreePixels.
            owned = false;
            return image;
        }
        finally
        {
            if (owned) FreeNative(pixels);
        }
    }

    /// <summary>
    /// The three-pass renderer's format: UIKit's default for <paramref name="size"/>
    /// (scale, opacity), pinned to the standard range. With the default
    /// <c>Automatic</c> range, a display with EDR headroom above 1 makes UIKit
    /// render a 16-bit float extended-sRGB image, and the sRGB redraw then turns
    /// pure red into 249 instead of 255. The single pass draws into 8-bit sRGB.
    /// </summary>
    internal static UIGraphicsImageRendererFormat ThreePassFormat(CGSize size)
    {
        using var probe = new UIGraphicsImageRenderer(size);
        using var defaults = (UIGraphicsImageRendererFormat)probe.Format;
        var format = (UIGraphicsImageRendererFormat)defaults.Copy();
        format.PreferredRange = UIGraphicsImageRendererFormatRange.Standard;
        return format;
    }

    private static SKImage CaptureThreePass(UIView nativeView, bool afterScreenUpdates, CancellationToken cancellationToken)
    {
        using var format = ThreePassFormat(nativeView.Bounds.Size);
        using var renderer = new UIGraphicsImageRenderer(nativeView.Bounds.Size, format);
        using var nativeImage = renderer.CreateImage(_ =>
            nativeView.DrawViewHierarchy(nativeView.Bounds, afterScreenUpdates));
        cancellationToken.ThrowIfCancellationRequested();
        var cgImage = nativeImage.CGImage
            ?? throw new InvalidOperationException("Apple could not rasterize the content snapshot.");
        // UIKit can return grayscale, RGBA or extended-color pixels. Draw
        // into explicit sRGB, premultiplied BGRA storage before copying to Skia.
        var width = checked((int)cgImage.Width);
        var height = checked((int)cgImage.Height);
        var rowBytes = checked(width * 4);
        using var colorSpace = CGColorSpace.CreateSrgb();
        using var context = new CGBitmapContext(
            IntPtr.Zero, width, height, 8, rowBytes, colorSpace, SrgbPremultipliedBgra);
        context.DrawImage(new CGRect(0, 0, width, height), cgImage);
        cancellationToken.ThrowIfCancellationRequested();
        using var skColorSpace = SKColorSpace.CreateSrgb();
        var info = new SKImageInfo(width, height, SKColorType.Bgra8888, SKAlphaType.Premul, skColorSpace);
        return SKImage.FromPixelCopy(info, context.Data, rowBytes)
            ?? throw new InvalidOperationException("SkiaSharp could not copy the content snapshot.");
    }

    private static long _liveBuffers;

    /// <summary>Single-pass pixel buffers allocated and not yet freed (ownership checks).</summary>
    internal static long LiveBuffers => Interlocked.Read(ref _liveBuffers);

    private static unsafe IntPtr AllocZeroed(nuint byteCount)
    {
        var pixels = (IntPtr)NativeMemory.AllocZeroed(byteCount);
        Interlocked.Increment(ref _liveBuffers);
        return pixels;
    }

    private static unsafe void FreeNative(IntPtr pixels)
    {
        NativeMemory.Free((void*)pixels);
        Interlocked.Decrement(ref _liveBuffers);
    }
}
