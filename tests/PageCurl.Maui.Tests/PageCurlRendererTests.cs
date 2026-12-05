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
        Shipped_default_tessellation_is_the_grid();
        Tessellation_option_selects_the_mesh_and_rejects_undefined_values();
        Adaptive_mode_draws_every_turn_kind_from_adaptive_sized_arrays();
        Adaptive_mode_frames_allocate_only_skia_vertex_wrappers();
    }

    // G4 is gated on device evidence: Auto must keep resolving to the grid
    // until the maintainer switches the default.
    private static void Shipped_default_tessellation_is_the_grid()
    {
        TestAssert.Equal(PageMeshTessellation.Grid, PageCurlRenderer.AutoTessellation);
        TestAssert.Equal(PageMeshTessellation.Grid, new PageCurlRenderer(new PageCurlOptions()).Tessellation);
        TestAssert.Equal(PageMeshTessellation.Grid, new PageTurnView().ActiveTessellation);
        TestAssert.Equal(PageMeshTessellation.Grid, new PageCurlView().Renderer.ActiveTessellation);
        TestAssert.Equal(PageMeshTessellation.Grid, new PageSpreadView().Overlay.ActiveTessellation);

        var options = new PageCurlOptions();
        var renderer = new PageCurlRenderer(options);
        using var front = CreateSolidImage(SKColors.Red);
        using var surface = SKSurface.Create(new SKImageInfo(100, 100));
        var viewport = new PageViewportRect(Vector2.Zero, new Vector2(100, 100));
        var controller = new PageTurnController(options);
        TestAssert.True(controller.BeginDrag(new Vector2(99, 50), viewport.Size, PageAnchor.Auto));
        controller.UpdateDrag(new Vector2(30, 50));
        renderer.Render(surface.Canvas, null, CreateFrame(viewport, front, null, controller));
        TestAssert.False(renderer.LastFrameUsedAdaptiveMesh, "The default renderer drew an adaptive mesh.");
        TestAssert.Null(renderer.AdaptiveMeshBuffer, "The default renderer allocated an adaptive buffer.");
        TestAssert.Equal(renderer.MeshBuffer.FrontVertices.Length, renderer.SkiaVertexCapacity);
        renderer.ReleaseResources();
    }

    private static void Tessellation_option_selects_the_mesh_and_rejects_undefined_values()
    {
        foreach (var (requested, expected) in new[]
        {
            (PageMeshTessellation.Auto, PageCurlRenderer.AutoTessellation),
            (PageMeshTessellation.Grid, PageMeshTessellation.Grid),
            (PageMeshTessellation.Adaptive, PageMeshTessellation.Adaptive),
        })
        {
            var options = new PageCurlOptions { Tessellation = requested };
            TestAssert.Equal(expected, new PageCurlRenderer(options).Tessellation);
            TestAssert.Equal(expected, new PageCurlRenderer(new PageCurlOptions(), requested).Tessellation);
            var view = new PageTurnView(options);
            TestAssert.Equal(expected, view.ActiveTessellation);
            TestAssert.Same(options, view.Options);
        }

        foreach (var invalid in new[] { (PageMeshTessellation)(-1), (PageMeshTessellation)3 })
        {
            ExpectThrows<ArgumentOutOfRangeException>(() => _ = new PageCurlRenderer(new PageCurlOptions(), invalid));
            ExpectThrows<ArgumentOutOfRangeException>(() => _ = new PageTurnView(new PageCurlOptions { Tessellation = invalid }));
        }

        ExpectThrows<ArgumentNullException>(() => _ = new PageCurlRenderer(null!));
        ExpectThrows<ArgumentNullException>(() => _ = new PageCurlRenderer(null!, PageMeshTessellation.Adaptive));
        // Adaptive renderers validate the remaining options at construction too.
        ExpectThrows<ArgumentOutOfRangeException>(() =>
            _ = new PageCurlRenderer(new PageCurlOptions { RadiusScale = 0 }, PageMeshTessellation.Adaptive));
    }

    // Adaptive mode uses the public BuildAdaptive for edge, spread and cone
    // turns. Its frames must equal the G1-G3 comparison renderer (grid-sized
    // arrays, the same builders) pixel for pixel, with arrays sized to the
    // adaptive capacity.
    private static void Adaptive_mode_draws_every_turn_kind_from_adaptive_sized_arrays()
    {
        foreach (var turn in TurnKinds())
        {
            var options = new PageCurlOptions { TurnAcrossHinge = turn.Spread };
            var adaptive = new PageCurlRenderer(options, PageMeshTessellation.Adaptive);
            var comparison = new PageCurlRenderer(options, useAdaptiveMesh: true, PageCurlGeometry.BuildAdaptive, PageCurlGeometry.BuildAdaptive);
            var grid = new PageCurlRenderer(options, PageMeshTessellation.Grid);
            using var front = CreateSolidImage(SKColors.Red);
            using var under = CreateSolidImage(SKColors.Blue);
            var frame = CreateTurnFrame(turn, options, front, under);
            var adaptivePixels = RenderPixels(adaptive, turn, frame);
            var comparisonPixels = RenderPixels(comparison, turn, frame);
            var gridPixels = RenderPixels(grid, turn, frame);

            TestAssert.True(adaptive.LastFrameUsedAdaptiveMesh, $"{turn.Name}: adaptive mode drew the grid.");
            TestAssert.True(comparison.LastFrameUsedAdaptiveMesh, $"{turn.Name}: comparison renderer drew the grid.");
            TestAssert.False(grid.LastFrameUsedAdaptiveMesh, $"{turn.Name}: grid mode drew an adaptive mesh.");
            var buffer = adaptive.AdaptiveMeshBuffer!;
            TestAssert.True(buffer.FrontVertexCount >= 3, $"{turn.Name}: no adaptive front mesh.");
            TestAssert.Equal(buffer.FrontVertices.Length, adaptive.SkiaVertexCapacity);
            TestAssert.True(
                adaptive.SkiaVertexCapacity * 10 < grid.SkiaVertexCapacity,
                $"{turn.Name}: adaptive arrays {adaptive.SkiaVertexCapacity}, grid arrays {grid.SkiaVertexCapacity}.");
            TestAssert.True(
                adaptivePixels.AsSpan().SequenceEqual(comparisonPixels),
                $"{turn.Name}: adaptive mode differs from the comparison renderer.");
            TestAssert.False(
                adaptivePixels.AsSpan().SequenceEqual(new byte[adaptivePixels.Length]),
                $"{turn.Name}: adaptive mode drew nothing.");
            TestAssert.Equal(gridPixels.Length, adaptivePixels.Length);
            adaptive.ReleaseResources();
            comparison.ReleaseResources();
            grid.ReleaseResources();
        }
    }

    private static void Adaptive_mode_frames_allocate_only_skia_vertex_wrappers()
    {
        var points = new SKPoint[16];
        var colors = new SKColor[points.Length];
        SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
        long wrapperBytes;
        using (AllocationWindow.Begin())
        {
            var start = GC.GetAllocatedBytesForCurrentThread();
            SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
            wrapperBytes = GC.GetAllocatedBytesForCurrentThread() - start;
        }

        foreach (var turn in TurnKinds())
        {
            var options = new PageCurlOptions { TurnAcrossHinge = turn.Spread, Tessellation = PageMeshTessellation.Adaptive };
            var renderer = new PageCurlRenderer(options);
            using var front = CreateSolidImage(SKColors.Red);
            using var under = CreateSolidImage(SKColors.Blue);
            using var surface = SKSurface.Create(new SKImageInfo(turn.CanvasWidth, 160));
            var frame = CreateTurnFrame(turn, options, front, under);
            for (var i = 0; i < 5; i++) renderer.Render(surface.Canvas, null, frame);

            long maxBytes = 0;
            using (AllocationWindow.Begin())
            {
                for (var i = 0; i < 50; i++)
                {
                    var before = GC.GetAllocatedBytesForCurrentThread();
                    renderer.Render(surface.Canvas, null, frame);
                    maxBytes = Math.Max(maxBytes, GC.GetAllocatedBytesForCurrentThread() - before);
                }
            }

            TestAssert.True(renderer.LastFrameUsedAdaptiveMesh, $"{turn.Name}: adaptive mode drew the grid.");
            TestAssert.True(
                maxBytes <= 2 * wrapperBytes,
                $"{turn.Name}: adaptive frame allocated {maxBytes} bytes; two vertex wrappers use {2 * wrapperBytes}.");
            renderer.ReleaseResources();
            TestAssert.True(front.Handle != IntPtr.Zero && under.Handle != IntPtr.Zero, $"{turn.Name}: caller images were disposed.");
        }
    }

    private static IEnumerable<TurnKind> TurnKinds()
    {
        yield return new("edge", false, 120, new PageViewportRect(Vector2.Zero, new Vector2(120, 160)), PageAnchor.Left, new(120, 100), new(50, 80));
        yield return new("spread", true, 240, new PageViewportRect(new Vector2(120, 0), new Vector2(120, 160)), PageAnchor.Left, new(120, 80), new(-40, 72));
        yield return new("cone", false, 120, new PageViewportRect(Vector2.Zero, new Vector2(120, 160)), PageAnchor.TopLeft, new(120, 128), new(72, 96));
    }

    private static PageCurlRenderFrame CreateTurnFrame(TurnKind turn, PageCurlOptions options, SKImage front, SKImage under)
    {
        var controller = new PageTurnController(options);
        TestAssert.True(controller.BeginDrag(turn.Grab, turn.Viewport.Size, turn.Anchor), $"{turn.Name}: drag did not start.");
        controller.UpdateDrag(turn.Pointer);
        TestAssert.Equal(PageTurnState.Dragging, controller.Snapshot.State);
        return CreateFrame(turn.Viewport, front, under, controller);
    }

    private static byte[] RenderPixels(PageCurlRenderer renderer, TurnKind turn, PageCurlRenderFrame frame)
    {
        var info = new SKImageInfo(turn.CanvasWidth, 160, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        renderer.Render(surface.Canvas, null, frame);
        using var bitmap = new SKBitmap(info);
        TestAssert.True(surface.ReadPixels(info, bitmap.GetPixels(), info.RowBytes, 0, 0));
        return bitmap.Bytes;
    }

    private static void ExpectThrows<TException>(Action action)
        where TException : Exception
    {
        try
        {
            action();
        }
        catch (TException)
        {
            return;
        }

        throw new InvalidOperationException($"Expected {typeof(TException).Name}.");
    }

    private sealed record TurnKind(
        string Name,
        bool Spread,
        int CanvasWidth,
        PageViewportRect Viewport,
        PageAnchor Anchor,
        Vector2 Grab,
        Vector2 Pointer);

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
        var frame = CreateFrame(viewport, front, under, controller);
        long wrapperBytes;
        long maxBytes = 0;
        using (AllocationWindow.Begin())
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            SKVertices.CreateCopy(SKVertexMode.Triangles, points, points, colors).Dispose();
            wrapperBytes = GC.GetAllocatedBytesForCurrentThread() - before;
            for (var i = 0; i < 50; i++)
            {
                before = GC.GetAllocatedBytesForCurrentThread();
                renderer.Render(surface.Canvas, null, frame);
                maxBytes = Math.Max(maxBytes, GC.GetAllocatedBytesForCurrentThread() - before);
            }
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
