using System.Diagnostics;
using System.Numerics;
using Metal;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using PageCurl.Maui;
using SkiaSharp;
using SkiaSharp.Views.Maui;
using static PageCurl.Apple.Tests.NativeTestSupport;

namespace PageCurl.Apple.Tests;

/// <summary>
/// Plan item R1 on real GPU contexts: the demo's GL surface (the shipped Apple
/// path) and an offscreen Metal context for exact pixel comparison and timing.
/// </summary>
internal static class TextureUploadTests
{
    private const int Width = 1170;
    private const int Height = 1560;

    public static async Task RunAsync(Window window, List<string> results)
    {
        await GlViewUploadsOwnedCopies(window, results);
        MetalCopiesMatchAndMoveTheUpload(results);
    }

    private static async Task GlViewUploadsOwnedCopies(Window window, List<string> results)
    {
        using var front = CreatePage(SKColors.IndianRed, SKColors.White);
        using var back = CreatePage(SKColors.SeaGreen, SKColors.Black);
        using var under = CreatePage(SKColors.SteelBlue, SKColors.White);
        var view = new PageTurnView
        {
            FrontImage = front,
            BackImage = back,
            UnderPageImage = under,
            BacksideMode = PageBacksideMode.CustomContent,
        };
        var painted = 0;
        EventHandler<SKPaintGLSurfaceEventArgs> onPaint = (_, e) =>
        {
            if (e.Surface.Context is GRContext) painted++;
        };
        view.PaintSurface += onPaint;
        window.Page = new ContentPage { Content = view };
        var textures = view.PageRenderer.Textures;
        try
        {
            await WaitUntilAsync(() => painted > 0 && textures.CopyCount == 3);
            for (var slot = PageTextureCache.FrontSlot; slot <= PageTextureCache.UnderPageSlot; slot++)
            {
                Require(textures.CopyAt(slot) is { IsTextureBacked: true }, $"GL slot {slot} holds no texture copy.");
            }

            Require(!front.IsTextureBacked && !back.IsTextureBacked && !under.IsTextureBacked,
                "Caller images changed backing.");
            results.Add("PASS GL idle paint uploads texture copies of front, back and under page");

            // Replacing the back image releases its copy on the next paint.
            var oldBack = textures.CopyAt(PageTextureCache.BackSlot)!;
            using var replacement = CreatePage(SKColors.Goldenrod, SKColors.Black);
            view.BackImage = replacement;
            await WaitUntilAsync(() => oldBack.Handle == IntPtr.Zero
                && textures.CopyAt(PageTextureCache.BackSlot) is { IsTextureBacked: true });
            Require(back.Handle != IntPtr.Zero, "Replacing the back image disposed the caller image.");
            results.Add("PASS GL replacing an image disposes only its internal copy");

            var copies = new[]
            {
                textures.CopyAt(PageTextureCache.FrontSlot)!,
                textures.CopyAt(PageTextureCache.BackSlot)!,
                textures.CopyAt(PageTextureCache.UnderPageSlot)!,
            };
            window.Page = new ContentPage();
            view.Handler?.DisconnectHandler();
            Require(view.Handler is null, "The GL view kept its handler.");
            Require(copies.All(copy => copy.Handle == IntPtr.Zero) && textures.CopyCount == 0,
                "Handler teardown left internal copies.");
            Require(front.Handle != IntPtr.Zero && replacement.Handle != IntPtr.Zero && under.Handle != IntPtr.Zero,
                "Handler teardown disposed a caller image.");
            using (var pixels = front.PeekPixels())
            {
                Require(pixels is not null, "The caller's front image lost its pixels.");
            }

            results.Add("PASS GL handler teardown disposes internal copies and keeps caller images");
        }
        finally
        {
            view.PaintSurface -= onPaint;
        }
    }

    private static void MetalCopiesMatchAndMoveTheUpload(List<string> results)
    {
        var device = MTLDevice.SystemDefault ?? throw new InvalidOperationException("No Metal device.");
        using var queue = device.CreateCommandQueue() ?? throw new InvalidOperationException("No Metal queue.");
        using var backend = new GRMtlBackendContext { Device = device, Queue = queue };
        using var context = GRContext.CreateMetal(backend) ?? throw new InvalidOperationException("No Metal GRContext.");
        var info = new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var plainSurface = SKSurface.Create(context, false, info) ?? throw new InvalidOperationException("No Metal surface.");
        using var copiedSurface = SKSurface.Create(context, false, info)!;

        // Pixels: idle, forward custom backside and backward with a previous page.
        using (var front = CreatePage(SKColors.IndianRed, SKColors.White))
        using (var back = CreatePage(SKColors.SeaGreen, SKColors.Black))
        using (var under = CreatePage(SKColors.SteelBlue, SKColors.White))
        using (var previous = CreatePage(SKColors.MediumPurple, SKColors.Yellow))
        {
            var options = new PageCurlOptions();
            var plain = new PageCurlRenderer(options) { PreUploadTextures = false };
            var copied = new PageCurlRenderer(options);
            var idle = Frame(front, back, under, previous, default, default);
            Draw(plain, plainSurface, context, idle);
            Draw(copied, copiedSurface, context, idle);
            Require(copied.Textures.CopyCount == 4, $"Metal idle frame made {copied.Textures.CopyCount} copies.");
            for (var slot = 0; slot < 4; slot++)
            {
                Require(copied.Textures.CopyAt(slot) is { IsTextureBacked: true }, $"Metal slot {slot} is not texture-backed.");
            }

            CompareSurfaces("idle", plainSurface, copiedSurface);
            foreach (var (name, grab, pointer) in new[]
                     {
                         ("forward", new Vector2(Width - 1, Height * 0.6f), new Vector2(Width * 0.4f, Height * 0.5f)),
                         ("backward", new Vector2(1, Height * 0.6f), new Vector2(Width * 0.6f, Height * 0.5f)),
                     })
            {
                var controller = new PageTurnController(options);
                Require(controller.BeginDrag(grab, new Vector2(Width, Height), PageAnchor.Auto), $"{name} drag did not start.");
                controller.UpdateDrag(pointer);
                var active = Frame(front, back, under, previous, controller.Snapshot, controller.GetCurlPose(new Vector2(Width, Height)));
                Draw(plain, plainSurface, context, active);
                Draw(copied, copiedSurface, context, active);
                CompareSurfaces(name, plainSurface, copiedSurface);
            }

            plain.ReleaseResources();
            copied.ReleaseResources();
            Require(front.Handle != IntPtr.Zero && back.Handle != IntPtr.Zero && under.Handle != IntPtr.Zero && previous.Handle != IntPtr.Zero,
                "Release disposed a caller image.");
        }

        results.Add("PASS Metal texture copies draw the same pixels as caller images (idle, forward, backward)");

        // Timing: fresh images each trial so neither renderer starts with
        // cached textures. Frame = Render + synchronous flush, as a GPU view's
        // paint ends with a flush. The first active frame of a forward turn
        // with a custom backside must upload the back page without R1.
        const int trials = 9;
        var withoutIdle = new double[trials];
        var withoutFirst = new double[trials];
        var withoutSecond = new double[trials];
        var withIdle = new double[trials];
        var withFirst = new double[trials];
        var withSecond = new double[trials];
        for (var trial = 0; trial < trials; trial++)
        {
            foreach (var preUpload in new[] { false, true })
            {
                using var front = CreatePage(SKColors.IndianRed, SKColors.White);
                using var back = CreatePage(SKColors.SeaGreen, SKColors.Black);
                using var under = CreatePage(SKColors.SteelBlue, SKColors.White);
                var options = new PageCurlOptions();
                var renderer = new PageCurlRenderer(options) { PreUploadTextures = preUpload };
                var controller = new PageTurnController(options);
                var surface = preUpload ? copiedSurface : plainSurface;
                var idleMs = TimedDraw(renderer, surface, context, Frame(front, back, under, null, default, default));
                Require(controller.BeginDrag(new Vector2(Width - 1, Height * 0.6f), new Vector2(Width, Height), PageAnchor.Auto),
                    "Timing drag did not start.");
                controller.UpdateDrag(new Vector2(Width * 0.6f, Height * 0.55f));
                var firstMs = TimedDraw(renderer, surface, context,
                    Frame(front, back, under, null, controller.Snapshot, controller.GetCurlPose(new Vector2(Width, Height))));
                controller.UpdateDrag(new Vector2(Width * 0.5f, Height * 0.55f));
                var secondMs = TimedDraw(renderer, surface, context,
                    Frame(front, back, under, null, controller.Snapshot, controller.GetCurlPose(new Vector2(Width, Height))));
                renderer.ReleaseResources();
                context.PurgeResources();
                (preUpload ? withIdle : withoutIdle)[trial] = idleMs;
                (preUpload ? withFirst : withoutFirst)[trial] = firstMs;
                (preUpload ? withSecond : withoutSecond)[trial] = secondMs;
            }
        }

        results.Add(FormattableString.Invariant(
            $"PERF_R1_METAL page={Width}x{Height} trials={trials} median_ms without: idle={Median(withoutIdle):F2} first_turn={Median(withoutFirst):F2} second={Median(withoutSecond):F2} with: idle={Median(withIdle):F2} first_turn={Median(withFirst):F2} second={Median(withSecond):F2} max_first_turn without={withoutFirst.Max():F2} with={withFirst.Max():F2}"));
        Require(Median(withFirst) < Median(withoutFirst),
            $"Pre-upload did not reduce the first turn frame: {Median(withFirst):F2} vs {Median(withoutFirst):F2} ms.");
        results.Add("PASS Metal pre-upload moves the back-page upload from the first turn frame to the idle frame");
    }

    private static PageCurlRenderFrame Frame(
        SKImage front,
        SKImage back,
        SKImage under,
        SKImage? previous,
        PageTurnSnapshot snapshot,
        CurlPose pose) => new(
        new SKColor(0x20, 0x30, 0x40),
        new PageViewportRect(Vector2.Zero, new Vector2(Width, Height)),
        front,
        back,
        under,
        previous,
        PageBacksideMode.CustomContent,
        0.82f,
        SKColors.White,
        snapshot,
        pose);

    private static void Draw(PageCurlRenderer renderer, SKSurface surface, GRContext context, PageCurlRenderFrame frame)
    {
        renderer.Render(surface.Canvas, context, in frame);
        context.Flush(submit: true, synchronous: true);
    }

    private static double TimedDraw(PageCurlRenderer renderer, SKSurface surface, GRContext context, PageCurlRenderFrame frame)
    {
        var start = Stopwatch.GetTimestamp();
        Draw(renderer, surface, context, frame);
        return Stopwatch.GetElapsedTime(start).TotalMilliseconds;
    }

    private static void CompareSurfaces(string name, SKSurface expected, SKSurface actual)
    {
        using var expectedBitmap = Read(expected);
        using var actualBitmap = Read(actual);
        var a = expectedBitmap.GetPixelSpan();
        var b = actualBitmap.GetPixelSpan();
        var differing = 0;
        for (var i = 0; i < a.Length; i++)
        {
            if (a[i] != b[i]) differing++;
        }

        Require(differing == 0, $"Metal {name}: {differing} bytes differ between caller images and texture copies.");
    }

    private static SKBitmap Read(SKSurface surface)
    {
        var bitmap = new SKBitmap(new SKImageInfo(Width, Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        Require(surface.ReadPixels(bitmap.Info, bitmap.GetPixels(), bitmap.RowBytes, 0, 0), "Metal read-back failed.");
        return bitmap;
    }

    private static double Median(double[] values)
    {
        var sorted = values.Order().ToArray();
        return sorted[sorted.Length / 2];
    }

    // A large raster page with fine detail, so uploads and mipmaps cost what
    // a real page does.
    private static SKImage CreatePage(SKColor primary, SKColor secondary)
    {
        using var surface = SKSurface.Create(new SKImageInfo(Width, Height));
        surface.Canvas.Clear(primary);
        using var paint = new SKPaint { Color = secondary, IsAntialias = false };
        for (var y = 0; y < Height; y += 6)
        {
            for (var x = (y / 6) % 2 * 6; x < Width; x += 12)
            {
                surface.Canvas.DrawRect(x, y, 6, 3, paint);
            }
        }

        return surface.Snapshot();
    }
}
