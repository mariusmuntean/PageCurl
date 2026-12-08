using System.Numerics;
using Microsoft.Maui;
using Microsoft.Maui.Controls;
using Microsoft.Maui.Dispatching;
using Microsoft.Maui.Graphics;
using PageCurl.Core;
using SkiaSharp;

namespace PageCurl.Maui.Tests;

/// <summary>
/// Plan item R1: GPU copies of page images are uploaded on idle frames, drawn
/// instead of the caller's images, and owned and disposed by the library.
/// A neutral host has no GPU context, so these checks key the cache by a test
/// object and upload raster copies. The native fixture covers a real context.
/// </summary>
internal static class PageTextureCacheTests
{
    private static readonly object Context = new();
    private static readonly object OtherContext = new();

    public static void RunAll()
    {
        Pre_upload_is_on_by_default_and_raster_frames_never_upload();
        Idle_frames_upload_each_distinct_image_once_and_draw_the_copies();
        Active_frames_draw_sources_until_the_next_idle_frame();
        Replacing_an_image_disposes_only_its_copy();
        Release_disposes_copies_and_keeps_caller_images();
        View_teardown_disposes_copies_and_keeps_caller_images();
        Context_change_or_loss_disposes_copies();
        Uploads_that_return_the_source_or_fail_are_not_owned_or_retried();
        Copies_draw_the_same_pixels_as_the_sources();
        Warmed_frames_with_copies_allocate_nothing_extra();
        Switch_off_keeps_todays_path();
    }

    private static void Pre_upload_is_on_by_default_and_raster_frames_never_upload()
    {
        TestAssert.True(PageCurlRenderer.PreUploadTexturesByDefault, "R1 pre-upload is not the default.");
        TestAssert.True(new PageCurlRenderer(new PageCurlOptions()).PreUploadTextures);
        TestAssert.True(new PageTurnView().PageRenderer.PreUploadTextures);

        // A raster surface has no GPU context: the public entry point never uploads.
        var uploads = new UploadLog();
        var renderer = CreateRenderer(uploads);
        using var front = CreateSolidImage(SKColors.Red);
        using var under = CreateSolidImage(SKColors.Blue);
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));
        var frame = IdleFrame(front, null, under, null);
        renderer.Render(surface.Canvas, null, frame);
        renderer.Render(surface.Canvas, surface.Context, frame);
        TestAssert.Equal(0, uploads.Count);
        TestAssert.Equal(0, renderer.Textures.CopyCount);
        renderer.ReleaseResources();
    }

    private static void Idle_frames_upload_each_distinct_image_once_and_draw_the_copies()
    {
        var uploads = new UploadLog(tint: SKColors.Yellow);
        var renderer = CreateRenderer(uploads);
        using var front = CreateSolidImage(SKColors.Red);
        using var back = CreateSolidImage(SKColors.Green);
        using var under = CreateSolidImage(SKColors.Blue);
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));

        // Front doubles as the previous page: one upload serves both slots.
        var frame = IdleFrame(front, back, under, front);
        renderer.RenderWithTextureContext(surface.Canvas, Context, frame);
        TestAssert.Equal(3, uploads.Count);
        TestAssert.Equal(3, renderer.Textures.CopyCount);
        TestAssert.Same(renderer.Textures.CopyAt(PageTextureCache.FrontSlot)!, renderer.Textures.CopyAt(PageTextureCache.PreviousPageSlot)!);
        TestAssert.Equal(SKColors.Yellow, ReadPixel(surface, 25, 40));

        for (var i = 0; i < 5; i++)
        {
            renderer.RenderWithTextureContext(surface.Canvas, Context, frame);
        }

        TestAssert.Equal(3, uploads.Count);
        renderer.ReleaseResources();
    }

    private static void Active_frames_draw_sources_until_the_next_idle_frame()
    {
        var uploads = new UploadLog(tint: SKColors.Yellow);
        var renderer = CreateRenderer(uploads);
        using var front = CreateSolidImage(SKColors.Red);
        using var surface = SKSurface.Create(new SKImageInfo(100, 100));
        var options = new PageCurlOptions();
        var controller = new PageTurnController(options);
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(100, 100));
        TestAssert.True(controller.BeginDrag(new Vector2(99, 50), viewport.Size, PageAnchor.Auto));
        controller.UpdateDrag(new Vector2(60, 50));
        renderer.RenderWithTextureContext(surface.Canvas, Context, ActiveFrame(viewport, front, controller));
        TestAssert.Equal(0, uploads.Count);
        TestAssert.Equal(SKColors.Red, ReadPixel(surface, 10, 50));

        controller.Cancel(animate: false);
        renderer.RenderWithTextureContext(surface.Canvas, Context, ActiveFrame(viewport, front, controller));
        TestAssert.Equal(1, uploads.Count);

        TestAssert.True(controller.BeginDrag(new Vector2(99, 50), viewport.Size, PageAnchor.Auto));
        controller.UpdateDrag(new Vector2(60, 50));
        renderer.RenderWithTextureContext(surface.Canvas, Context, ActiveFrame(viewport, front, controller));
        TestAssert.Equal(1, uploads.Count);
        TestAssert.Equal(SKColors.Yellow, ReadPixel(surface, 10, 50));
        renderer.ReleaseResources();
    }

    private static void Replacing_an_image_disposes_only_its_copy()
    {
        var uploads = new UploadLog();
        var renderer = CreateRenderer(uploads);
        using var first = CreateSolidImage(SKColors.Red);
        using var second = CreateSolidImage(SKColors.Green);
        using var under = CreateSolidImage(SKColors.Blue);
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));

        // The same image as front and back shares one copy.
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(first, first, under, null));
        TestAssert.Equal(2, uploads.Count);
        var firstCopy = renderer.Textures.CopyAt(PageTextureCache.FrontSlot)!;
        var underCopy = renderer.Textures.CopyAt(PageTextureCache.UnderPageSlot)!;

        // Replacing only the front keeps the copy the back still uses.
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(second, first, under, null));
        TestAssert.True(firstCopy.Handle != IntPtr.Zero, "A copy still in use was disposed.");
        TestAssert.Same(firstCopy, renderer.Textures.CopyAt(PageTextureCache.BackSlot)!);
        TestAssert.Equal(3, uploads.Count);

        // Moving an image between slots reuses its copy without uploading.
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(under, second, first, null));
        TestAssert.Equal(3, uploads.Count);
        TestAssert.Same(underCopy, renderer.Textures.CopyAt(PageTextureCache.FrontSlot)!);
        TestAssert.Same(firstCopy, renderer.Textures.CopyAt(PageTextureCache.UnderPageSlot)!);

        // Clearing slots disposes the copies that no slot uses.
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(under, null, null, null));
        TestAssert.True(firstCopy.Handle == IntPtr.Zero, "A replaced copy was not disposed.");
        TestAssert.True(underCopy.Handle != IntPtr.Zero, "The front copy was disposed.");
        TestAssert.Equal(1, renderer.Textures.CopyCount);
        TestAssert.Equal(2, renderer.Textures.DisposedCopyCount);
        AssertAlive(first, second, under);
        renderer.ReleaseResources();
        AssertAlive(first, second, under);
    }

    private static void Release_disposes_copies_and_keeps_caller_images()
    {
        var uploads = new UploadLog();
        var renderer = CreateRenderer(uploads);
        using var front = CreateSolidImage(SKColors.Red);
        using var back = CreateSolidImage(SKColors.Green);
        using var under = CreateSolidImage(SKColors.Blue);
        using var previous = CreateSolidImage(SKColors.Gray);
        using var surface = SKSurface.Create(new SKImageInfo(100, 100));
        var options = new PageCurlOptions();
        var controller = new PageTurnController(options);
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(100, 100));
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(front, back, under, previous));

        // An active frame leaves shaders that reference the copies.
        TestAssert.True(controller.BeginDrag(new Vector2(99, 50), viewport.Size, PageAnchor.Auto));
        controller.UpdateDrag(new Vector2(30, 50));
        var active = ActiveFrame(viewport, front, controller) with
        {
            BackImage = back,
            UnderPageImage = under,
            PreviousPageImage = previous,
            BacksideMode = PageBacksideMode.CustomContent,
        };
        renderer.RenderWithTextureContext(surface.Canvas, Context, active);
        var copies = uploads.Copies.ToArray();
        TestAssert.Equal(4, copies.Length);

        renderer.ReleaseResources();
        foreach (var copy in copies)
        {
            TestAssert.True(copy.Handle == IntPtr.Zero, "Release left an internal copy undisposed.");
        }

        TestAssert.Equal(0, renderer.Textures.CopyCount);
        AssertAlive(front, back, under, previous);

        // The next idle frame after release uploads again.
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(front, back, under, previous));
        TestAssert.Equal(8, uploads.Count);
        renderer.ReleaseResources();
        AssertAlive(front, back, under, previous);
    }

    private static void View_teardown_disposes_copies_and_keeps_caller_images()
    {
        var previousDispatcher = DispatcherProvider.Current;
        DispatcherProvider.SetCurrent(new InlineDispatcherProvider());
        using var front = CreateSolidImage(SKColors.Red);
        using var back = CreateSolidImage(SKColors.Green);
        var view = new PageTurnView { FrontImage = front, BackImage = back };
        try
        {
            view.Handler = new ManualViewHandler(view);
            var uploads = new UploadLog();
            var renderer = view.PageRenderer;
            renderer.UseTextureCache(new PageTextureCache(uploads.Upload));
            using var surface = SKSurface.Create(new SKImageInfo(50, 80));
            renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(view.FrontImage, view.BackImage, null, null));
            TestAssert.Equal(2, renderer.Textures.CopyCount);

            view.Handler = null;
            TestAssert.Equal(0, renderer.Textures.CopyCount);
            foreach (var copy in uploads.Copies)
            {
                TestAssert.True(copy.Handle == IntPtr.Zero, "Handler teardown left an internal copy undisposed.");
            }

            AssertAlive(front, back);
            TestAssert.Same(front, view.FrontImage!);
            TestAssert.Same(back, view.BackImage!);
        }
        finally
        {
            view.Handler = null;
            DispatcherProvider.SetCurrent(previousDispatcher);
        }
    }

    private static void Context_change_or_loss_disposes_copies()
    {
        var uploads = new UploadLog();
        var renderer = CreateRenderer(uploads);
        using var front = CreateSolidImage(SKColors.Red);
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));
        var frame = IdleFrame(front, null, null, null);
        renderer.RenderWithTextureContext(surface.Canvas, Context, frame);
        var first = renderer.Textures.CopyAt(PageTextureCache.FrontSlot)!;

        renderer.RenderWithTextureContext(surface.Canvas, OtherContext, frame);
        TestAssert.True(first.Handle == IntPtr.Zero, "A copy outlived its context.");
        TestAssert.Equal(2, uploads.Count);
        TestAssert.Same(OtherContext, uploads.LastContext!);
        var second = renderer.Textures.CopyAt(PageTextureCache.FrontSlot)!;

        // No context (lost, abandoned or raster): copies go, sources draw.
        renderer.RenderWithTextureContext(surface.Canvas, null, frame);
        TestAssert.True(second.Handle == IntPtr.Zero, "A copy survived context loss.");
        TestAssert.Equal(0, renderer.Textures.CopyCount);
        TestAssert.Equal(SKColors.Red, ReadPixel(surface, 25, 40));
        TestAssert.Equal(2, uploads.Count);
        AssertAlive(front);
        renderer.ReleaseResources();
    }

    private static void Uploads_that_return_the_source_or_fail_are_not_owned_or_retried()
    {
        using var front = CreateSolidImage(SKColors.Red);
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));
        var frame = IdleFrame(front, null, null, null);

        var identityCalls = 0;
        var identity = new PageCurlRenderer(new PageCurlOptions());
        identity.UseTextureCache(new PageTextureCache((source, _) => { identityCalls++; return source; }));
        identity.RenderWithTextureContext(surface.Canvas, Context, frame);
        identity.RenderWithTextureContext(surface.Canvas, Context, frame);
        TestAssert.Equal(1, identityCalls);
        TestAssert.Equal(0, identity.Textures.CopyCount);
        identity.ReleaseResources();
        AssertAlive(front);

        var failedCalls = 0;
        var failing = new PageCurlRenderer(new PageCurlOptions());
        failing.UseTextureCache(new PageTextureCache((_, _) => { failedCalls++; return null; }));
        for (var i = 0; i < 3; i++)
        {
            failing.RenderWithTextureContext(surface.Canvas, Context, frame);
        }

        TestAssert.Equal(1, failedCalls);
        TestAssert.Equal(SKColors.Red, ReadPixel(surface, 25, 40));
        failing.ReleaseResources();
        AssertAlive(front);
    }

    private static void Copies_draw_the_same_pixels_as_the_sources()
    {
        using var front = CreatePatternImage(SKColors.Red, SKColors.White);
        using var back = CreatePatternImage(SKColors.Green, SKColors.Black);
        using var under = CreatePatternImage(SKColors.Blue, SKColors.White);
        using var previous = CreatePatternImage(SKColors.Purple, SKColors.Yellow);
        var options = new PageCurlOptions();
        var viewport = new PageViewportRect(new Vector2(5, 0), new Vector2(110, 160));
        var cases = new (string Name, PageBacksideMode Mode, PageTurnDirection Direction)[]
        {
            ("mirrored forward", PageBacksideMode.MirroredFront, PageTurnDirection.Forward),
            ("custom forward", PageBacksideMode.CustomContent, PageTurnDirection.Forward),
            ("solid backward", PageBacksideMode.SolidColor, PageTurnDirection.Backward),
        };
        foreach (var (name, mode, direction) in cases)
        {
            var controller = new PageTurnController(options);
            var plain = new PageCurlRenderer(options);
            var copied = CreateRenderer(new UploadLog());
            using var plainSurface = SKSurface.Create(new SKImageInfo(120, 160));
            using var copiedSurface = SKSurface.Create(new SKImageInfo(120, 160));
            var idle = IdleFrame(front, back, under, previous) with { ContentViewport = viewport, BacksideMode = mode };
            plain.Render(plainSurface.Canvas, null, idle);
            copied.RenderWithTextureContext(copiedSurface.Canvas, Context, idle);
            AssertSamePixels($"{name} idle", plainSurface, copiedSurface);

            var grab = direction == PageTurnDirection.Forward ? new Vector2(109, 80) : new Vector2(1, 80);
            var pointer = direction == PageTurnDirection.Forward ? new Vector2(40, 90) : new Vector2(70, 90);
            TestAssert.True(controller.BeginDrag(grab, viewport.Size, PageAnchor.Auto), $"{name}: drag did not start.");
            controller.UpdateDrag(pointer);
            var active = idle with
            {
                Snapshot = controller.Snapshot,
                Pose = controller.GetCurlPose(viewport.Size),
            };
            plain.Render(plainSurface.Canvas, null, active);
            copied.RenderWithTextureContext(copiedSurface.Canvas, Context, active);
            TestAssert.Equal(4, copied.Textures.CopyCount);
            AssertSamePixels($"{name} active", plainSurface, copiedSurface);
            plain.ReleaseResources();
            copied.ReleaseResources();
        }
    }

    private static void Warmed_frames_with_copies_allocate_nothing_extra()
    {
        var options = new PageCurlOptions();
        var renderer = CreateRenderer(new UploadLog());
        using var front = CreateSolidImage(SKColors.Red);
        using var under = CreateSolidImage(SKColors.Blue);
        using var surface = SKSurface.Create(new SKImageInfo(120, 160));
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(120, 160));
        var idle = IdleFrame(front, null, under, null) with { ContentViewport = viewport };
        for (var i = 0; i < 3; i++) renderer.RenderWithTextureContext(surface.Canvas, Context, idle);
        long idleBytes = 0;
        using (AllocationWindow.Begin())
        {
            for (var i = 0; i < 20; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                renderer.RenderWithTextureContext(surface.Canvas, Context, idle);
                idleBytes = Math.Max(idleBytes, GC.GetAllocatedBytesForCurrentThread() - before);
            }
        }

        TestAssert.Equal(0L, idleBytes);

        var controller = new PageTurnController(options);
        TestAssert.True(controller.BeginDrag(new Vector2(119, 80), viewport.Size, PageAnchor.Auto));
        controller.UpdateDrag(new Vector2(40, 100));
        var active = idle with { Snapshot = controller.Snapshot, Pose = controller.GetCurlPose(viewport.Size) };
        for (var i = 0; i < 5; i++) renderer.RenderWithTextureContext(surface.Canvas, Context, active);
        var points = new SKPoint[renderer.MeshBuffer.FrontVertices.Length];
        var colors = new SKColor[points.Length];
        SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
        long wrapperBytes;
        long activeBytes = 0;
        using (AllocationWindow.Begin())
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
            wrapperBytes = GC.GetAllocatedBytesForCurrentThread() - start;
            for (var i = 0; i < 50; i++)
            {
                var before = GC.GetAllocatedBytesForCurrentThread();
                renderer.RenderWithTextureContext(surface.Canvas, Context, active);
                activeBytes = Math.Max(activeBytes, GC.GetAllocatedBytesForCurrentThread() - before);
            }
        }

        TestAssert.True(
            activeBytes <= 2 * wrapperBytes,
            $"Frame with copies allocated {activeBytes} bytes; two vertex wrappers use {2 * wrapperBytes}.");
        renderer.ReleaseResources();
    }

    private static void Switch_off_keeps_todays_path()
    {
        var uploads = new UploadLog(tint: SKColors.Yellow);
        var renderer = CreateRenderer(uploads);
        renderer.PreUploadTextures = false;
        using var front = CreateSolidImage(SKColors.Red);
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(front, null, null, null));
        TestAssert.Equal(0, uploads.Count);
        TestAssert.Equal(SKColors.Red, ReadPixel(surface, 25, 40));

        renderer.PreUploadTextures = true;
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(front, null, null, null));
        var copy = renderer.Textures.CopyAt(PageTextureCache.FrontSlot)!;
        renderer.PreUploadTextures = false;
        renderer.RenderWithTextureContext(surface.Canvas, Context, IdleFrame(front, null, null, null));
        TestAssert.True(copy.Handle == IntPtr.Zero, "Switching pre-upload off kept a copy.");
        TestAssert.Equal(SKColors.Red, ReadPixel(surface, 25, 40));
        renderer.ReleaseResources();
        AssertAlive(front);
    }

    private static PageCurlRenderer CreateRenderer(UploadLog uploads)
    {
        var renderer = new PageCurlRenderer(new PageCurlOptions());
        renderer.UseTextureCache(new PageTextureCache(uploads.Upload));
        return renderer;
    }

    private static PageCurlRenderFrame IdleFrame(SKImage? front, SKImage? back, SKImage? under, SKImage? previous) => new(
        new SKColor(0x20, 0x30, 0x40),
        new PageViewportRect(Vector2.Zero, new Vector2(50, 80)),
        front,
        back,
        under,
        previous,
        PageBacksideMode.MirroredFront,
        0.82f,
        SKColors.White,
        default,
        default);

    private static PageCurlRenderFrame ActiveFrame(PageViewportRect viewport, SKImage front, PageTurnController controller)
    {
        var snapshot = controller.Snapshot;
        return IdleFrame(front, null, null, null) with
        {
            ContentViewport = viewport,
            Snapshot = snapshot,
            Pose = snapshot.State == PageTurnState.Idle ? default : controller.GetCurlPose(viewport.Size),
        };
    }

    private static void AssertAlive(params SKImage[] images)
    {
        foreach (var image in images)
        {
            TestAssert.True(image.Handle != IntPtr.Zero, "An internal-copy path disposed a caller image.");
            using var pixels = image.PeekPixels();
            TestAssert.NotNull(pixels, "A caller image lost its pixels.");
        }
    }

    private static void AssertSamePixels(string name, SKSurface expected, SKSurface actual)
    {
        using var expectedImage = expected.Snapshot();
        using var actualImage = actual.Snapshot();
        using var expectedBitmap = SKBitmap.FromImage(expectedImage);
        using var actualBitmap = SKBitmap.FromImage(actualImage);
        var expectedBytes = expectedBitmap.GetPixelSpan();
        var actualBytes = actualBitmap.GetPixelSpan();
        TestAssert.True(expectedBytes.SequenceEqual(actualBytes), $"{name}: drawing the copies changed pixels.");
    }

    private static SKColor ReadPixel(SKSurface surface, int x, int y)
    {
        using var image = surface.Snapshot();
        using var bitmap = SKBitmap.FromImage(image);
        return bitmap.GetPixel(x, y);
    }

    private static SKImage CreateSolidImage(SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));
        surface.Canvas.Clear(color);
        return surface.Snapshot();
    }

    private static SKImage CreatePatternImage(SKColor primary, SKColor secondary)
    {
        using var surface = SKSurface.Create(new SKImageInfo(64, 96));
        surface.Canvas.Clear(primary);
        using var paint = new SKPaint { Color = secondary };
        for (var y = 0; y < 96; y += 8)
        {
            for (var x = (y / 8) % 2 * 8; x < 64; x += 16)
            {
                surface.Canvas.DrawRect(x, y, 8, 8, paint);
            }
        }

        return surface.Snapshot();
    }

    /// <summary>Raster stand-in for <see cref="SKImage.ToTextureImage(GRContext, bool)"/>.</summary>
    private sealed class UploadLog(SKColor? tint = null)
    {
        public List<SKImage> Copies { get; } = [];

        public int Count => Copies.Count;

        public object? LastContext { get; private set; }

        public SKImage? Upload(SKImage source, object context)
        {
            LastContext = context;
            SKImage copy;
            if (tint is { } color)
            {
                using var surface = SKSurface.Create(new SKImageInfo(source.Width, source.Height));
                surface.Canvas.Clear(color);
                copy = surface.Snapshot();
            }
            else
            {
                // An exact pixel copy with its own native object.
                using var pixels = source.PeekPixels();
                copy = SKImage.FromPixelCopy(pixels);
            }

            Copies.Add(copy);
            return copy;
        }
    }

    private sealed class InlineDispatcherProvider : IDispatcherProvider
    {
        public IDispatcher GetForCurrentThread() => new InlineDispatcher();
    }

    private sealed class InlineDispatcher : IDispatcher
    {
        public bool IsDispatchRequired => false;

        public bool Dispatch(Action action)
        {
            action();
            return true;
        }

        public bool DispatchDelayed(TimeSpan delay, Action action) => true;

        public IDispatcherTimer CreateTimer() => throw new NotSupportedException();
    }

    private sealed class ManualViewHandler(IView view) : IViewHandler
    {
        public object PlatformView { get; } = new object();

        public IView VirtualView => view;

        IElement IElementHandler.VirtualView => view;

        public IMauiContext MauiContext => null!;

        public bool HasContainer { get; set; }

        public object? ContainerView => null;

        public void SetMauiContext(IMauiContext mauiContext) { }

        public void SetVirtualView(IElement view) { }

        public void UpdateValue(string property) { }

        public void Invoke(string command, object? args) { }

        public void DisconnectHandler() { }

        public Size GetDesiredSize(double widthConstraint, double heightConstraint) => Size.Zero;

        public void PlatformArrange(Rect frame) { }
    }
}
