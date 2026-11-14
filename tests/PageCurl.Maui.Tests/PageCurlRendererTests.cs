using System.Numerics;
using PageCurl.Core;
using SkiaSharp;

namespace PageCurl.Maui.Tests;

internal static class PageCurlRendererTests
{
    public static void RunAll()
    {
        RendersIdleAndActiveFramesOnRasterCanvas();
        WarmedFramesAllocateOnlySkiaVertexWrappers();
        ReleaseKeepsCallerImages();
    }

    private static void RendersIdleAndActiveFramesOnRasterCanvas()
    {
        var options = new PageCurlOptions();
        var renderer = new PageCurlRenderer(options);
        using var front = CreateSolidImage(SKColors.Red);
        using var under = CreateSolidImage(SKColors.Blue);
        using var surface = SKSurface.Create(new SKImageInfo(120, 160));
        var controller = new PageTurnController(options);
        var viewport = new PageViewportRect(new Vector2(10, 0), new Vector2(100, 160));

        renderer.Render(surface.Canvas, null, CreateFrame(viewport, front, under, controller));
        using (var idleImage = surface.Snapshot())
        using (var idle = SKBitmap.FromImage(idleImage))
        {
            TestAssert.Equal(SKColors.Red, idle.GetPixel(60, 80));
            TestAssert.Equal(new SKColor(0x20, 0x30, 0x40), idle.GetPixel(4, 80));
        }

        TestAssert.True(controller.BeginDrag(new Vector2(99, 80), viewport.Size, PageAnchor.Auto));
        controller.UpdateDrag(new Vector2(20, 80));
        renderer.Render(surface.Canvas, null, CreateFrame(viewport, front, under, controller));
        using var activeImage = surface.Snapshot();
        using var active = SKBitmap.FromImage(activeImage);
        TestAssert.True(renderer.MeshBuffer.FrontVertexCount >= 3, "Active frame built no front mesh.");
        TestAssert.Equal(SKColors.Red, active.GetPixel(15, 80));
        var revealed = active.GetPixel(105, 80);
        TestAssert.True(revealed.Blue > revealed.Red, $"Under page was not revealed: {revealed}.");
        renderer.ReleaseResources();
    }

    private static void WarmedFramesAllocateOnlySkiaVertexWrappers()
    {
        var options = new PageCurlOptions();
        var renderer = new PageCurlRenderer(options);
        using var front = CreateSolidImage(SKColors.Red);
        using var under = CreateSolidImage(SKColors.Blue);
        using var surface = SKSurface.Create(new SKImageInfo(120, 160));
        var controller = new PageTurnController(options);
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(120, 160));
        TestAssert.True(controller.BeginDrag(new Vector2(119, 80), viewport.Size, PageAnchor.Auto));
        controller.UpdateDrag(new Vector2(40, 100));
        for (var i = 0; i < 5; i++)
        {
            renderer.Render(surface.Canvas, null, CreateFrame(viewport, front, under, controller));
        }

        // Each mesh draw owns one native vertex copy; its managed wrapper is
        // the only expected per-frame allocation.
        var points = new SKPoint[renderer.MeshBuffer.FrontVertices.Length];
        var colors = new SKColor[points.Length];
        SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
        var before = GC.GetAllocatedBytesForCurrentThread();
        SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
        var wrapperBytes = GC.GetAllocatedBytesForCurrentThread() - before;

        var frame = CreateFrame(viewport, front, under, controller);
        long maxBytes = 0;
        for (var i = 0; i < 50; i++)
        {
            before = GC.GetAllocatedBytesForCurrentThread();
            renderer.Render(surface.Canvas, null, frame);
            maxBytes = Math.Max(maxBytes, GC.GetAllocatedBytesForCurrentThread() - before);
        }

        TestAssert.True(
            maxBytes <= 2 * wrapperBytes,
            $"Renderer frame allocated {maxBytes} bytes; two vertex wrappers use {2 * wrapperBytes}.");
        renderer.ReleaseResources();
    }

    private static void ReleaseKeepsCallerImages()
    {
        var options = new PageCurlOptions();
        var renderer = new PageCurlRenderer(options);
        using var front = CreateSolidImage(SKColors.Red);
        using var back = CreateSolidImage(SKColors.Green);
        using var surface = SKSurface.Create(new SKImageInfo(100, 100));
        var controller = new PageTurnController(options);
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(100, 100));
        TestAssert.True(controller.BeginDrag(new Vector2(99, 50), viewport.Size, PageAnchor.Auto));
        controller.UpdateDrag(new Vector2(30, 50));
        var frame = CreateFrame(viewport, front, null, controller) with
        {
            BackImage = back,
            BacksideMode = PageBacksideMode.CustomContent,
        };
        renderer.Render(surface.Canvas, null, frame);
        renderer.ReleaseResources();
        TestAssert.True(front.Handle != IntPtr.Zero, "Renderer disposed the caller's front image.");
        TestAssert.True(back.Handle != IntPtr.Zero, "Renderer disposed the caller's back image.");

        // Resources are recreated on the next frame after release.
        renderer.Render(surface.Canvas, null, frame);
        renderer.ReleaseResources();
        TestAssert.True(front.Handle != IntPtr.Zero && back.Handle != IntPtr.Zero);
    }

    private static PageCurlRenderFrame CreateFrame(
        PageViewportRect viewport,
        SKImage? front,
        SKImage? under,
        PageTurnController controller)
    {
        var snapshot = controller.Snapshot;
        return new PageCurlRenderFrame(
            new SKColor(0x20, 0x30, 0x40),
            viewport,
            front,
            null,
            under,
            null,
            PageBacksideMode.MirroredFront,
            0.82f,
            SKColors.White,
            snapshot,
            snapshot.State == PageTurnState.Idle ? default : controller.GetCurlPose(viewport.Size));
    }

    private static SKImage CreateSolidImage(SKColor color)
    {
        using var surface = SKSurface.Create(new SKImageInfo(50, 80));
        surface.Canvas.Clear(color);
        return surface.Snapshot();
    }
}
