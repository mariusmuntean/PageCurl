using System.Numerics;
using Microsoft.Maui.Controls;
using PageCurl.Core;
using SkiaSharp;

namespace PageCurl.Maui.Tests;

/// <summary>
/// Plan item R7: shader lighting is opt-in, applies only to GPU frames (or to
/// raster frames through the renderer's reference seam), falls back to vertex
/// shading, and changes pixels only where it adds a highlight or a shadow.
/// </summary>
/// <remarks>
/// The lighting goldens in <c>GoldenLighting/</c> are CPU raster renderings of
/// the lit path. They are justified by the region checks below (the flap is
/// unchanged, only the front page brightens, only pixels outside the flap
/// darken) and, natively, by the Apple fixture, which draws the same frames
/// on a Metal surface and compares them with these CPU frames.
/// <c>tools/regenerate-lighting-goldens.sh</c> rewrites only those files.
/// </remarks>
internal static class LightingTests
{
    /// <summary>Absolute directory that receives regenerated lighting references.</summary>
    public const string RegenerateVariable = "PAGECURL_REGENERATE_LIGHTING_GOLDENS";

    // A channel must move by more than this to count as lit.
    private const int Tolerance = GoldenImageTests.ChannelTolerance;

    public static void RunAll()
    {
        var regenerateDirectory = Environment.GetEnvironmentVariable(RegenerateVariable);
        if (!string.IsNullOrEmpty(regenerateDirectory))
        {
            RegenerateGoldens(regenerateDirectory);
            return;
        }

        Shipped_default_lighting_is_per_vertex();
        Lighting_property_validates_and_reaches_every_entry_point();
        Default_and_vertex_lighting_draw_exactly_as_before();
        Shader_lighting_needs_a_gpu_frame();
        Compile_failure_falls_back_to_vertex_shading();
        Lit_frames_change_only_highlight_and_shadow_regions();
        Shadow_filters_are_rebuilt_only_when_the_page_size_changes();
        Lit_frames_allocate_only_skia_vertex_wrappers();
        Release_disposes_lighting_objects_and_keeps_caller_images();
        Lit_frames_match_the_lighting_goldens();
    }

    // R7 ships opt-in: Auto keeps resolving to vertex shading until the
    // maintainer switches the default with device evidence.
    private static void Shipped_default_lighting_is_per_vertex()
    {
        TestAssert.Equal(PageLightingQuality.Vertex, PageCurlRenderer.AutoLightingQuality);
        TestAssert.Equal(PageLightingQuality.Auto, (PageLightingQuality)PageTurnView.LightingQualityProperty.DefaultValue);
        var renderer = new PageCurlRenderer(new PageCurlOptions());
        TestAssert.Equal(PageLightingQuality.Auto, renderer.LightingQuality);
        TestAssert.Equal(PageLightingQuality.Vertex, renderer.ActiveLightingQuality);
        TestAssert.Null(renderer.LightingEffects, "A default renderer compiled the lighting effect.");
        TestAssert.Equal(PageLightingQuality.Vertex, new PageTurnView().ActiveLightingQuality);
        TestAssert.Equal(PageLightingQuality.Vertex, new PageCurlView().Renderer.ActiveLightingQuality);
        TestAssert.Equal(PageLightingQuality.Vertex, new PageSpreadView().Overlay.ActiveLightingQuality);
        TestAssert.Equal(PageLightingQuality.Vertex, new PageSoftwareRenderer(new PageCurlOptions()).Renderer.ActiveLightingQuality);
    }

    private static void Lighting_property_validates_and_reaches_every_entry_point()
    {
        var view = new PageTurnView();
        view.LightingQuality = PageLightingQuality.Shader;
        TestAssert.Equal(PageLightingQuality.Shader, view.PageRenderer.LightingQuality);
        TestAssert.Equal(PageLightingQuality.Shader, view.ActiveLightingQuality);
        TestAssert.NotNull(view.PageRenderer.LightingEffects, "Requesting shader lighting did not compile the effect.");
        TestAssert.Null(view.LightingFailure, $"The lighting effect failed: {view.LightingFailure}");

        Reject(view, (PageLightingQuality)999);
        Reject(view, (PageLightingQuality)(-1));
        TestAssert.Equal(PageLightingQuality.Shader, view.PageRenderer.LightingQuality);

        view.LightingQuality = PageLightingQuality.Vertex;
        TestAssert.Equal(PageLightingQuality.Vertex, view.ActiveLightingQuality);
        view.LightingQuality = PageLightingQuality.Auto;
        TestAssert.Equal(PageLightingQuality.Auto, view.PageRenderer.LightingQuality);
        TestAssert.Equal(PageLightingQuality.Vertex, view.ActiveLightingQuality);

        var content = new PageCurlView();
        content.Renderer.LightingQuality = PageLightingQuality.Shader;
        TestAssert.Equal(PageLightingQuality.Shader, content.Renderer.ActiveLightingQuality);
        var spread = new PageSpreadView();
        spread.Overlay.LightingQuality = PageLightingQuality.Shader;
        TestAssert.Equal(PageLightingQuality.Shader, spread.Overlay.ActiveLightingQuality);

        var renderer = new PageCurlRenderer(new PageCurlOptions());
        ExpectThrows<ArgumentOutOfRangeException>(() => renderer.LightingQuality = (PageLightingQuality)3);
        TestAssert.Equal(PageLightingQuality.Auto, renderer.LightingQuality);
    }

    // Auto, Vertex, and Shader on a raster canvas without the reference seam
    // draw byte-identical frames to a default renderer.
    private static void Default_and_vertex_lighting_draw_exactly_as_before()
    {
        using var images = new GoldenImageTests.GoldenPageImages();
        foreach (var goldenCase in GoldenImageTests.CreateCases())
        {
            foreach (var tessellation in new[] { PageMeshTessellation.Grid, PageMeshTessellation.Adaptive })
            {
                var expected = RenderPixels(goldenCase, images, tessellation, lighting: null, raster: false, out _);
                foreach (var lighting in new[] { PageLightingQuality.Auto, PageLightingQuality.Vertex, PageLightingQuality.Shader })
                {
                    var actual = RenderPixels(goldenCase, images, tessellation, lighting, raster: false, out var lit);
                    TestAssert.False(lit, $"{goldenCase.Name} {tessellation} {lighting}: a raster frame used shader lighting.");
                    TestAssert.True(
                        actual.AsSpan().SequenceEqual(expected),
                        $"{goldenCase.Name} {tessellation} {lighting}: the frame differs from the default renderer.");
                }

                var vertexOnRaster = RenderPixels(goldenCase, images, tessellation, PageLightingQuality.Vertex, raster: true, out var vertexLit);
                TestAssert.False(vertexLit, $"{goldenCase.Name}: vertex lighting used the shader.");
                TestAssert.True(
                    vertexOnRaster.AsSpan().SequenceEqual(expected),
                    $"{goldenCase.Name} {tessellation}: the reference seam changed a vertex-lit frame.");
            }
        }
    }

    // Software frames and raster frames never light, whatever is requested;
    // GPU frames are checked by the native fixture.
    private static void Shader_lighting_needs_a_gpu_frame()
    {
        var options = new PageCurlOptions();
        using var images = new GoldenImageTests.GoldenPageImages();
        var goldenCase = Case("edge-left-p35");
        var frame = CreateFrame(goldenCase, images, options);
        var info = Info(goldenCase);
        using var surface = SKSurface.Create(info);

        var renderer = new PageCurlRenderer(options) { LightingQuality = PageLightingQuality.Shader };
        renderer.Render(surface.Canvas, null, in frame);
        TestAssert.False(renderer.LastFrameUsedShaderLighting, "A frame without a GPU context used shader lighting.");
        renderer.RenderWithTextureContext(surface.Canvas, new object(), in frame);
        TestAssert.False(renderer.LastFrameUsedShaderLighting, "A texture-context frame on a raster canvas used shader lighting.");
        renderer.ShaderLightingOnRaster = true;
        renderer.Render(surface.Canvas, null, in frame);
        TestAssert.True(renderer.LastFrameUsedShaderLighting, "The reference seam did not light a raster frame.");
        renderer.ReleaseResources();

        var view = new PageTurnView { LightingQuality = PageLightingQuality.Shader };
        TestAssert.Equal(PageLightingQuality.Shader, view.ActiveLightingQuality);
        view.OnRenderBackendActivated(PageRenderBackend.Software, null);
        TestAssert.Equal(PageLightingQuality.Vertex, view.ActiveLightingQuality);
        var software = view.SoftwareRenderer;
        software.MotionScale = 1;
        software.Render(surface.Canvas, info, in frame);
        TestAssert.False(software.Renderer.LastFrameUsedShaderLighting, "The software backend used shader lighting.");
        TestAssert.Null(software.Renderer.LightingEffects, "The software backend compiled the lighting effect.");
        view.OnRenderBackendActivated(PageRenderBackend.Gpu, null);
        TestAssert.Equal(PageLightingQuality.Shader, view.ActiveLightingQuality);
        software.ReleaseResources();
    }

    private static void Compile_failure_falls_back_to_vertex_shading()
    {
        using var images = new GoldenImageTests.GoldenPageImages();
        var goldenCase = Case("edge-left-p60");
        var expected = RenderPixels(goldenCase, images, PageMeshTessellation.Grid, lighting: null, raster: false, out _);

        var options = new PageCurlOptions();
        var renderer = new PageCurlRenderer(options) { ShaderLightingOnRaster = true };
        renderer.LightingSource = "half4 main(half4 color) { return undefined_value; }";
        renderer.LightingQuality = PageLightingQuality.Shader;
        TestAssert.NotNull(renderer.LightingFailure, "Invalid SkSL compiled.");
        TestAssert.Null(renderer.LightingEffects, "A failed effect left lighting objects.");
        TestAssert.Equal(PageLightingQuality.Vertex, renderer.ActiveLightingQuality);
        var frame = CreateFrame(goldenCase, images, options);
        var info = Info(goldenCase);
        using var surface = SKSurface.Create(info);
        for (var i = 0; i < 2; i++)
        {
            renderer.Render(surface.Canvas, null, in frame);
            TestAssert.False(renderer.LastFrameUsedShaderLighting, "A failed effect lit a frame.");
            TestAssert.True(ReadPixels(surface, info).AsSpan().SequenceEqual(expected), "The fallback frame differs from vertex shading.");
        }

        // The failure is remembered: release and reconnect do not recompile.
        renderer.ReleaseResources();
        renderer.EnsureResources();
        renderer.Render(surface.Canvas, null, in frame);
        TestAssert.False(renderer.LastFrameUsedShaderLighting, "A failed effect lit a frame after a release.");
        TestAssert.NotNull(renderer.LightingFailure, "The failure was forgotten.");

        // A valid source recovers (test seam), through the view as well.
        renderer.LightingSource = PageLightingEffects.HighlightSource;
        renderer.Render(surface.Canvas, null, in frame);
        TestAssert.True(renderer.LastFrameUsedShaderLighting, "A valid effect did not light the frame.");
        renderer.ReleaseResources();

        var view = new PageTurnView();
        view.PageRenderer.LightingSource = "not sksl";
        view.LightingQuality = PageLightingQuality.Shader;
        TestAssert.Equal(PageLightingQuality.Vertex, view.ActiveLightingQuality);
        TestAssert.NotNull(view.LightingFailure, "The view did not report the failure.");
    }

    // Relative to vertex shading, a lit frame keeps the flap unchanged,
    // brightens only the front page (the highlight), darkens only pixels
    // outside the flap (the shadows) and, for a single page, changes nothing
    // outside the page. Every turn kind shows a highlight and a shadow on the
    // page underneath; edge turns also shadow the front page along the flap.
    private static void Lit_frames_change_only_highlight_and_shadow_regions()
    {
        using var images = new GoldenImageTests.GoldenPageImages();
        var totals = new Dictionary<string, (int Brighter, int UnderShadow, int FrontShadow)>(StringComparer.Ordinal);
        foreach (var goldenCase in LitCases())
        {
            var kind = goldenCase.TurnAcrossHinge ? "spread" : goldenCase.Anchor.IsCorner() ? "cone" : "edge";
            foreach (var tessellation in new[] { PageMeshTessellation.Grid, PageMeshTessellation.Adaptive })
            {
                var vertex = RenderPixels(goldenCase, images, tessellation, lighting: null, raster: false, out _);
                var lit = RenderPixels(goldenCase, images, tessellation, PageLightingQuality.Shader, raster: true, out var usedShader, out var masks);
                TestAssert.True(usedShader, $"{goldenCase.Name}: the lit frame did not use shader lighting.");
                var width = goldenCase.Width;
                var page = goldenCase.Viewport;
                int brighter = 0, underShadow = 0, frontShadow = 0;
                for (var index = 0; index < width * goldenCase.Height; index++)
                {
                    var (up, down) = Delta(vertex, lit, index);
                    var x = index % width;
                    var y = index / width;
                    var where = $"{goldenCase.Name} {tessellation} pixel ({x}, {y})";
                    var insidePage = x >= page.Origin.X && x < page.Origin.X + page.Size.X
                        && y >= page.Origin.Y && y < page.Origin.Y + page.Size.Y;
                    if (!goldenCase.TurnAcrossHinge && !insidePage)
                    {
                        TestAssert.True(up <= Tolerance && down <= Tolerance, $"{where}: changed outside the page ({up}, {down}).");
                        continue;
                    }

                    if (masks.Band[index]) continue;
                    if (masks.Back[index])
                    {
                        TestAssert.True(up <= Tolerance && down <= Tolerance, $"{where}: the flap changed ({up}, {down}).");
                        continue;
                    }

                    if (up > Tolerance)
                    {
                        TestAssert.True(masks.Front[index], $"{where}: brightened outside the front page.");
                        brighter++;
                    }

                    if (down > Tolerance)
                    {
                        if (masks.Front[index]) frontShadow++;
                        else underShadow++;
                    }
                }

                totals.TryGetValue(kind, out var total);
                totals[kind] = (total.Brighter + brighter, total.UnderShadow + underShadow, total.FrontShadow + frontShadow);
            }
        }

        foreach (var kind in new[] { "edge", "spread", "cone" })
        {
            TestAssert.True(totals.TryGetValue(kind, out var total), $"No {kind} case was lit.");
            Console.WriteLine($"LIGHTING {kind}: brighter={total.Brighter} under-shadow={total.UnderShadow} front-shadow={total.FrontShadow}");
            TestAssert.True(total.Brighter > 0, $"{kind}: no highlight.");
            TestAssert.True(total.UnderShadow > 0, $"{kind}: no shadow on the page underneath.");
            // Only edge turns lay a flap over their own front page.
            if (kind == "edge") TestAssert.True(total.FrontShadow > 0, $"{kind}: no edge shadow on the front page.");
        }
    }

    private static void Shadow_filters_are_rebuilt_only_when_the_page_size_changes()
    {
        var options = new PageCurlOptions();
        using var images = new GoldenImageTests.GoldenPageImages();
        var goldenCase = Case("edge-left-p60");
        var renderer = new PageCurlRenderer(options) { LightingQuality = PageLightingQuality.Shader, ShaderLightingOnRaster = true };
        var info = Info(goldenCase);
        using var surface = SKSurface.Create(info);
        var frame = CreateFrame(goldenCase, images, options);
        renderer.Render(surface.Canvas, null, in frame);
        var lighting = renderer.LightingEffects!;
        var cast = lighting.SheetShadowPaint.ImageFilter;
        var edge = lighting.EdgeShadowPaint.ImageFilter;
        TestAssert.NotNull(cast, "No sheet shadow filter.");
        TestAssert.NotNull(edge, "No edge shadow filter.");
        TestAssert.Equal(goldenCase.Viewport.Size.X, lighting.ShadowExtent);
        for (var i = 0; i < 3; i++) renderer.Render(surface.Canvas, null, in frame);
        TestAssert.True(ReferenceEquals(cast, lighting.SheetShadowPaint.ImageFilter), "The sheet shadow filter was rebuilt for the same page.");
        TestAssert.True(ReferenceEquals(edge, lighting.EdgeShadowPaint.ImageFilter), "The edge shadow filter was rebuilt for the same page.");
        TestAssert.True(ReferenceEquals(lighting, renderer.LightingEffects), "The lighting objects were recreated.");

        var smaller = frame with { ContentViewport = new PageViewportRect(Vector2.Zero, new Vector2(100, 140)) };
        renderer.Render(surface.Canvas, null, in smaller);
        TestAssert.Equal(100f, lighting.ShadowExtent);
        TestAssert.False(ReferenceEquals(cast, lighting.SheetShadowPaint.ImageFilter), "The sheet shadow kept the old page size.");
        renderer.ReleaseResources();
    }

    // Lit frames create the same two vertex objects as vertex-lit frames and
    // nothing else on the managed heap.
    private static void Lit_frames_allocate_only_skia_vertex_wrappers()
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

        using var images = new GoldenImageTests.GoldenPageImages();
        foreach (var name in new[] { "edge-left-p60", "spread-forward", "corner-topleft" })
        {
            var goldenCase = Case(name);
            foreach (var tessellation in new[] { PageMeshTessellation.Grid, PageMeshTessellation.Adaptive })
            {
                var options = new PageCurlOptions { TurnAcrossHinge = goldenCase.TurnAcrossHinge, Tessellation = tessellation };
                var renderer = new PageCurlRenderer(options) { LightingQuality = PageLightingQuality.Shader, ShaderLightingOnRaster = true };
                var info = Info(goldenCase);
                using var surface = SKSurface.Create(info);
                var frame = CreateFrame(goldenCase, images, options);
                for (var i = 0; i < 5; i++) renderer.Render(surface.Canvas, null, in frame);

                long maxBytes = 0;
                using (AllocationWindow.Begin())
                {
                    for (var i = 0; i < 20; i++)
                    {
                        var before = GC.GetAllocatedBytesForCurrentThread();
                        renderer.Render(surface.Canvas, null, in frame);
                        maxBytes = Math.Max(maxBytes, GC.GetAllocatedBytesForCurrentThread() - before);
                    }
                }

                TestAssert.True(renderer.LastFrameUsedShaderLighting, $"{name} {tessellation}: the frame was not lit.");
                TestAssert.True(
                    maxBytes <= 2 * wrapperBytes,
                    $"{name} {tessellation}: lit frame allocated {maxBytes} bytes; two vertex wrappers use {2 * wrapperBytes}.");
                renderer.ReleaseResources();
            }
        }
    }

    private static void Release_disposes_lighting_objects_and_keeps_caller_images()
    {
        var options = new PageCurlOptions();
        using var images = new GoldenImageTests.GoldenPageImages();
        var goldenCase = Case("backside-customcontent");
        var renderer = new PageCurlRenderer(options) { LightingQuality = PageLightingQuality.Shader, ShaderLightingOnRaster = true };
        var info = Info(goldenCase);
        using var surface = SKSurface.Create(info);
        var frame = CreateFrame(goldenCase, images, options);
        renderer.Render(surface.Canvas, null, in frame);
        var lighting = renderer.LightingEffects!;
        var highlightPaint = lighting.HighlightPaint;
        renderer.ReleaseResources();
        TestAssert.Null(renderer.LightingEffects, "Release kept the lighting objects.");
        TestAssert.True(highlightPaint.Handle == IntPtr.Zero, "Release did not dispose the lighting paints.");
        TestAssert.True(
            images.Front.Handle != IntPtr.Zero && images.Back.Handle != IntPtr.Zero && images.Under.Handle != IntPtr.Zero,
            "Release disposed caller images.");
        TestAssert.Equal(PageLightingQuality.Shader, renderer.ActiveLightingQuality);

        renderer.EnsureResources();
        renderer.Render(surface.Canvas, null, in frame);
        TestAssert.True(renderer.LastFrameUsedShaderLighting, "A released renderer did not light again.");
        TestAssert.NotNull(renderer.LightingEffects, "A released renderer did not recreate its lighting objects.");
        renderer.ReleaseResources();
    }

    private static void Lit_frames_match_the_lighting_goldens()
    {
        var referenceDirectory = Path.Combine(AppContext.BaseDirectory, "GoldenLighting");
        var failureDirectory = Path.Combine(AppContext.BaseDirectory, "golden-lighting-failures");
        if (Directory.Exists(failureDirectory)) Directory.Delete(failureDirectory, recursive: true);
        using var images = new GoldenImageTests.GoldenPageImages();
        var failures = new List<string>();
        var compared = 0;
        foreach (var goldenCase in LitCases())
        {
            foreach (var tessellation in new[] { PageMeshTessellation.Grid, PageMeshTessellation.Adaptive })
            {
                compared++;
                using var frame = RenderBitmap(goldenCase, images, tessellation, out var masks);
                var label = ReferenceName(goldenCase, tessellation);
                var referencePath = Path.Combine(referenceDirectory, label + ".png");
                if (!File.Exists(referencePath))
                {
                    failures.Add($"{label}: missing reference {referencePath}");
                    continue;
                }

                using var reference = SKBitmap.Decode(referencePath);
                var comparison = GoldenImageTests.Compare(reference, frame, masks.Band);
                if (comparison.Failure is null) continue;
                Directory.CreateDirectory(failureDirectory);
                GoldenImageTests.WritePng(frame, Path.Combine(failureDirectory, label + ".actual.png"));
                if (comparison.Diff is not null)
                {
                    GoldenImageTests.WritePng(comparison.Diff, Path.Combine(failureDirectory, label + ".diff.png"));
                    comparison.Diff.Dispose();
                }

                failures.Add($"{label}: {comparison.Failure}");
            }
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException(
                $"{failures.Count} lighting golden image(s) differ; see {failureDirectory}.{Environment.NewLine}"
                + string.Join(Environment.NewLine, failures));
        }

        TestAssert.True(compared >= 60, $"Only {compared} lit frames were compared.");
        Console.WriteLine($"GOLDEN lighting={compared} (grid and adaptive references)");
    }

    // The highlight is evaluated per pixel from the interpolated vertex shade,
    // so grid and adaptive meshes place it slightly differently: each
    // tessellation has its own references.
    private static string ReferenceName(GoldenImageTests.GoldenCase goldenCase, PageMeshTessellation tessellation) =>
        tessellation == PageMeshTessellation.Adaptive ? goldenCase.Name + ".adaptive" : goldenCase.Name;

    private static void RegenerateGoldens(string directory)
    {
        TestAssert.True(Path.IsPathRooted(directory), $"{RegenerateVariable} must be an absolute directory.");
        Directory.CreateDirectory(directory);
        using var images = new GoldenImageTests.GoldenPageImages();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var goldenCase in LitCases())
        {
            foreach (var tessellation in new[] { PageMeshTessellation.Grid, PageMeshTessellation.Adaptive })
            {
                using var frame = RenderBitmap(goldenCase, images, tessellation, out _);
                var name = ReferenceName(goldenCase, tessellation);
                TestAssert.True(names.Add(name), $"Duplicate lighting golden {name}.");
                GoldenImageTests.WritePng(frame, Path.Combine(directory, name + ".png"));
            }
        }

        var stale = Directory.EnumerateFiles(directory, "*.png")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name is not null && !names.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToList();
        var staleNote = stale.Count == 0 ? string.Empty : $" Stale references: {string.Join(", ", stale)}.";
        throw new InvalidOperationException(
            $"Regenerated {names.Count} lighting golden references in {directory}.{staleNote} "
            + $"Review and commit them, then rerun without {RegenerateVariable}.");
    }

    // Every turning case of the unlit set (edges at four progresses, diagonals,
    // pinned corners, spreads, each backside mode and letterboxing), plus
    // early spread turns, whose front page still shows its bend.
    private static IEnumerable<GoldenImageTests.GoldenCase> LitCases()
    {
        foreach (var goldenCase in GoldenImageTests.CreateCases())
        {
            if (goldenCase.Grab is not null) yield return goldenCase;
        }

        const float w = 120;
        const float h = 160;
        yield return new("spread-forward-early", 240, 160,
            new PageViewportRect(new Vector2(w, 0), new Vector2(w, h)), PageAnchor.Left,
            new(w, h * 0.5f), new(w * 0.45f, h * 0.45f)) { TurnAcrossHinge = true };
        yield return new("spread-backward-early", 240, 160,
            new PageViewportRect(Vector2.Zero, new Vector2(w, h)), PageAnchor.Right,
            new(0, h * 0.5f), new(w * 0.55f, h * 0.55f)) { TurnAcrossHinge = true };
    }

    private static GoldenImageTests.GoldenCase Case(string name) =>
        LitCases().Single(goldenCase => goldenCase.Name == name);

    private static SKImageInfo Info(GoldenImageTests.GoldenCase goldenCase) =>
        new(goldenCase.Width, goldenCase.Height, SKColorType.Rgba8888, SKAlphaType.Premul);

    internal static PageCurlRenderFrame CreateFrame(
        GoldenImageTests.GoldenCase goldenCase,
        GoldenImageTests.GoldenPageImages images,
        PageCurlOptions options)
    {
        var controller = new PageTurnController(options);
        var pageSize = goldenCase.Viewport.Size;
        if (goldenCase.Grab is { } grab)
        {
            TestAssert.True(controller.BeginDrag(grab, pageSize, goldenCase.Anchor), $"{goldenCase.Name}: drag did not start.");
            controller.UpdateDrag(goldenCase.Pointer);
        }

        var snapshot = controller.Snapshot;
        return new PageCurlRenderFrame(
            new SKColor(0xEB, 0xEB, 0xEB),
            goldenCase.Viewport,
            images.Front,
            images.Back,
            images.Under,
            images.Previous,
            goldenCase.BacksideMode,
            0.82f,
            new SKColor(0xF4, 0xE8, 0xD0),
            snapshot,
            snapshot.State == PageTurnState.Idle ? default : controller.GetCurlPose(pageSize));
    }

    private static byte[] RenderPixels(
        GoldenImageTests.GoldenCase goldenCase,
        GoldenImageTests.GoldenPageImages images,
        PageMeshTessellation tessellation,
        PageLightingQuality? lighting,
        bool raster,
        out bool usedShader) =>
        RenderPixels(goldenCase, images, tessellation, lighting, raster, out usedShader, out _);

    private static byte[] RenderPixels(
        GoldenImageTests.GoldenCase goldenCase,
        GoldenImageTests.GoldenPageImages images,
        PageMeshTessellation tessellation,
        PageLightingQuality? lighting,
        bool raster,
        out bool usedShader,
        out Masks masks)
    {
        var options = new PageCurlOptions { TurnAcrossHinge = goldenCase.TurnAcrossHinge, Tessellation = tessellation };
        var renderer = new PageCurlRenderer(options) { ShaderLightingOnRaster = raster };
        if (lighting is { } quality) renderer.LightingQuality = quality;
        var info = Info(goldenCase);
        using var surface = SKSurface.Create(info);
        var frame = CreateFrame(goldenCase, images, options);
        renderer.Render(surface.Canvas, null, in frame);
        usedShader = renderer.LastFrameUsedShaderLighting;
        masks = CreateMasks(renderer, goldenCase, frame.Snapshot.State != PageTurnState.Idle);
        var pixels = ReadPixels(surface, info);
        renderer.ReleaseResources();
        return pixels;
    }

    private static SKBitmap RenderBitmap(
        GoldenImageTests.GoldenCase goldenCase,
        GoldenImageTests.GoldenPageImages images,
        PageMeshTessellation tessellation,
        out Masks masks)
    {
        var options = new PageCurlOptions { TurnAcrossHinge = goldenCase.TurnAcrossHinge, Tessellation = tessellation };
        var renderer = new PageCurlRenderer(options) { LightingQuality = PageLightingQuality.Shader, ShaderLightingOnRaster = true };
        var info = Info(goldenCase);
        using var surface = SKSurface.Create(info);
        var frame = CreateFrame(goldenCase, images, options);
        renderer.Render(surface.Canvas, null, in frame);
        TestAssert.True(renderer.LastFrameUsedShaderLighting, $"{goldenCase.Name}: the frame was not lit.");
        masks = CreateMasks(renderer, goldenCase, active: true);
        var bitmap = new SKBitmap(info);
        TestAssert.True(surface.ReadPixels(info, bitmap.GetPixels(), info.RowBytes, 0, 0));
        renderer.ReleaseResources();
        return bitmap;
    }

    private static byte[] ReadPixels(SKSurface surface, SKImageInfo info)
    {
        using var bitmap = new SKBitmap(info);
        TestAssert.True(surface.ReadPixels(info, bitmap.GetPixels(), info.RowBytes, 0, 0));
        return bitmap.Bytes;
    }

    private static Masks CreateMasks(PageCurlRenderer renderer, GoldenImageTests.GoldenCase goldenCase, bool active)
    {
        var size = goldenCase.Width * goldenCase.Height;
        if (!active) return new Masks(new bool[size], new bool[size], new bool[size], 0);
        MeshVertex[] front, back;
        int frontCount, backCount;
        if (renderer.LastFrameUsedAdaptiveMesh)
        {
            var buffer = renderer.AdaptiveMeshBuffer!;
            (front, frontCount, back, backCount) = (buffer.FrontVertices, buffer.FrontVertexCount, buffer.BackVertices, buffer.BackVertexCount);
        }
        else
        {
            var buffer = renderer.MeshBuffer;
            (front, frontCount, back, backCount) = (buffer.FrontVertices, buffer.FrontVertexCount, buffer.BackVertices, buffer.BackVertexCount);
        }

        var info = Info(goldenCase);
        var offset = goldenCase.Viewport.Origin;
        var band = GoldenImageTests.RenderSilhouette(info, front, frontCount, back, backCount, offset)!;
        return new Masks(
            Coverage(info, front, frontCount, offset),
            Coverage(info, back, backCount, offset),
            band,
            backCount);
    }

    private static bool[] Coverage(SKImageInfo info, MeshVertex[] vertices, int count, Vector2 offset)
    {
        var covered = new bool[info.Width * info.Height];
        if (count < 3) return covered;
        using var surface = SKSurface.Create(info);
        surface.Canvas.Clear(SKColors.Black);
        var points = new SKPoint[count];
        var colors = new SKColor[count];
        for (var i = 0; i < count; i++)
        {
            points[i] = new SKPoint(vertices[i].Position.X + offset.X, vertices[i].Position.Y + offset.Y);
            colors[i] = SKColors.White;
        }

        using (var mesh = SKVertices.CreateCopy(SKVertexMode.Triangles, points, null, colors))
        using (var paint = new SKPaint { Color = SKColors.White, IsAntialias = false })
        {
            surface.Canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
        }

        var pixels = ReadPixels(surface, info);
        for (var i = 0; i < covered.Length; i++) covered[i] = pixels[i * 4] > 127;
        return covered;
    }

    // Largest channel increase and decrease from the vertex frame to the lit one.
    private static (int Up, int Down) Delta(byte[] vertex, byte[] lit, int index)
    {
        int up = 0, down = 0;
        for (var channel = 0; channel < 3; channel++)
        {
            var difference = lit[(index * 4) + channel] - vertex[(index * 4) + channel];
            up = Math.Max(up, difference);
            down = Math.Max(down, -difference);
        }

        return (up, down);
    }

    private static void Reject(PageTurnView view, PageLightingQuality value)
    {
        var before = view.LightingQuality;
        try { view.SetValue(PageTurnView.LightingQualityProperty, value); }
        catch (ArgumentException) { }
        TestAssert.Equal(before, view.LightingQuality);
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

    private sealed record Masks(bool[] Front, bool[] Back, bool[] Band, int BackCount);
}
