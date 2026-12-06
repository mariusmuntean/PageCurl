using System.Numerics;
using PageCurl.Core;
using SkiaSharp;

namespace PageCurl.Maui.Tests;

/// <summary>
/// Renders <see cref="PageCurlRenderer"/> onto a CPU raster surface for fixed
/// poses and compares each frame with a committed reference PNG.
/// </summary>
/// <remarks>
/// References live in <c>Golden/</c> and are copied to the output directory.
/// <c>tools/regenerate-goldens.sh</c> rewrites them; tests never do so on
/// their own. Failures write the actual frame and a diff image to
/// <c>golden-failures/</c> in the output directory.
/// </remarks>
internal static class GoldenImageTests
{
    /// <summary>Absolute directory that receives regenerated references.</summary>
    public const string RegenerateVariable = "PAGECURL_REGENERATE_GOLDENS";

    // Maximum per-channel difference for a pixel to count as equal.
    internal const int ChannelTolerance = 2;

    // A pixel matches when some pixel within this radius in the other image is
    // within the channel tolerance, checked in both directions. Mesh textures
    // use nearest-neighbour shader sampling, so an equivalent tessellation can
    // move a high-contrast texel edge by a fraction of a pixel. The symmetric
    // check still fails when a feature appears, vanishes or changes colour.
    private const int NeighbourhoodRadius = 1;

    // Fraction of compared pixels allowed to exceed the channel tolerance.
    private const double MaxDifferingFraction = 0.002;

    // Pixels this close to a mesh silhouette are excluded: antialiasing of
    // sheet edges may legitimately differ between equivalent tessellations.
    private const int SilhouetteBand = 2;

    private const int PageWidth = 120;
    private const int PageHeight = 160;

    public static void RunAll()
    {
        var regenerateDirectory = Environment.GetEnvironmentVariable(RegenerateVariable);
        var referenceDirectory = Path.Combine(AppContext.BaseDirectory, "Golden");
        var failureDirectory = Path.Combine(AppContext.BaseDirectory, "golden-failures");
        if (Directory.Exists(failureDirectory)) Directory.Delete(failureDirectory, recursive: true);

        using var images = new GoldenPageImages();
        var cases = CreateCases();
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var goldenCase in cases)
        {
            TestAssert.True(names.Add(goldenCase.Name), $"Duplicate golden case {goldenCase.Name}.");
        }

        if (!string.IsNullOrEmpty(regenerateDirectory))
        {
            Regenerate(cases, images, regenerateDirectory, names);
            return;
        }

        var failures = new List<string>();
        foreach (var goldenCase in cases)
        {
            using var result = Render(goldenCase, images);
            var referencePath = Path.Combine(referenceDirectory, goldenCase.Name + ".png");
            if (!File.Exists(referencePath))
            {
                failures.Add($"{goldenCase.Name}: missing reference {referencePath}");
                continue;
            }

            using var reference = SKBitmap.Decode(referencePath);
            var comparison = Compare(reference, result.Frame, result.Silhouette);
            if (comparison.Failure is null) continue;

            Directory.CreateDirectory(failureDirectory);
            WritePng(result.Frame, Path.Combine(failureDirectory, goldenCase.Name + ".actual.png"));
            if (comparison.Diff is not null)
            {
                WritePng(comparison.Diff, Path.Combine(failureDirectory, goldenCase.Name + ".diff.png"));
                comparison.Diff.Dispose();
            }

            failures.Add($"{goldenCase.Name}: {comparison.Failure}");
        }

        // Adaptive strip meshes of single-page edge turns must reproduce the
        // grid references within the same tolerance; no separate references.
        var adaptiveCases = 0;
        foreach (var goldenCase in cases)
        {
            if (goldenCase.Grab is null || goldenCase.TurnAcrossHinge || goldenCase.Anchor.IsCorner()) continue;
            adaptiveCases++;
            using var result = Render(goldenCase, images, adaptive: true);
            using var reference = SKBitmap.Decode(Path.Combine(referenceDirectory, goldenCase.Name + ".png"));
            if (reference is null) continue; // Reported as missing by the grid pass.
            var comparison = Compare(reference, result.Frame, result.Silhouette);
            if (comparison.Failure is null) continue;

            Directory.CreateDirectory(failureDirectory);
            WritePng(result.Frame, Path.Combine(failureDirectory, goldenCase.Name + ".adaptive.actual.png"));
            if (comparison.Diff is not null)
            {
                WritePng(comparison.Diff, Path.Combine(failureDirectory, goldenCase.Name + ".adaptive.diff.png"));
                comparison.Diff.Dispose();
            }

            failures.Add($"{goldenCase.Name} (adaptive): {comparison.Failure}");
        }

        // Spread strips (G2), through the internal Core builder (same output as
        // the public BuildAdaptive);
        // they must reproduce the same grid references and tolerance.
        var adaptiveSpreadCases = 0;
        foreach (var goldenCase in cases)
        {
            if (goldenCase.Grab is null || !goldenCase.TurnAcrossHinge) continue;
            adaptiveSpreadCases++;
            using var result = Render(goldenCase, images, adaptive: true, SpreadAdaptiveBuilder);
            using var reference = SKBitmap.Decode(Path.Combine(referenceDirectory, goldenCase.Name + ".png"));
            if (reference is null) continue; // Reported as missing by the grid pass.
            var comparison = Compare(reference, result.Frame, result.Silhouette);
            if (comparison.Failure is null) continue;

            Directory.CreateDirectory(failureDirectory);
            WritePng(result.Frame, Path.Combine(failureDirectory, goldenCase.Name + ".adaptive.actual.png"));
            if (comparison.Diff is not null)
            {
                WritePng(comparison.Diff, Path.Combine(failureDirectory, goldenCase.Name + ".adaptive.diff.png"));
                comparison.Diff.Dispose();
            }

            failures.Add($"{goldenCase.Name} (adaptive spread): {comparison.Failure}");
        }

        // Cone wedges (G3) are reached through the same internal Core builder;
        // the four pinned corners must reproduce the grid references.
        var adaptiveConeCases = 0;
        foreach (var goldenCase in cases)
        {
            if (goldenCase.Grab is null || !goldenCase.Anchor.IsCorner()) continue;
            adaptiveConeCases++;
            using var result = Render(goldenCase, images, adaptive: true, coneBuilder: ConeAdaptiveBuilder);
            using var reference = SKBitmap.Decode(Path.Combine(referenceDirectory, goldenCase.Name + ".png"));
            if (reference is null) continue; // Reported as missing by the grid pass.
            var comparison = Compare(reference, result.Frame, result.Silhouette);
            if (comparison.Failure is null) continue;

            Directory.CreateDirectory(failureDirectory);
            WritePng(result.Frame, Path.Combine(failureDirectory, goldenCase.Name + ".adaptive.actual.png"));
            if (comparison.Diff is not null)
            {
                WritePng(comparison.Diff, Path.Combine(failureDirectory, goldenCase.Name + ".adaptive.diff.png"));
                comparison.Diff.Dispose();
            }

            failures.Add($"{goldenCase.Name} (adaptive cone): {comparison.Failure}");
        }

        // The renderer's adaptive mode (G4, PageMeshTessellation.Adaptive):
        // every case, idle included, through the public BuildAdaptive with
        // adaptive-sized Skia arrays, against the same grid references.
        var adaptiveModeCases = 0;
        foreach (var goldenCase in cases)
        {
            adaptiveModeCases++;
            using var result = Render(goldenCase, images, adaptive: true, mode: PageMeshTessellation.Adaptive);
            using var reference = SKBitmap.Decode(Path.Combine(referenceDirectory, goldenCase.Name + ".png"));
            if (reference is null) continue; // Reported as missing by the grid pass.
            var comparison = Compare(reference, result.Frame, result.Silhouette);
            if (comparison.Failure is null) continue;

            Directory.CreateDirectory(failureDirectory);
            WritePng(result.Frame, Path.Combine(failureDirectory, goldenCase.Name + ".adaptive-mode.actual.png"));
            if (comparison.Diff is not null)
            {
                WritePng(comparison.Diff, Path.Combine(failureDirectory, goldenCase.Name + ".adaptive-mode.diff.png"));
                comparison.Diff.Dispose();
            }

            failures.Add($"{goldenCase.Name} (adaptive mode): {comparison.Failure}");
        }

        // The software backend (R4): every case through PageSoftwareRenderer
        // (adaptive meshes, no mipmaps, no texture uploads) at full
        // resolution, against the same grid references. Turns in motion are
        // drawn at reduced resolution on that backend; RenderBackendTests
        // compares those frames with these full-resolution ones.
        var softwareCases = 0;
        foreach (var goldenCase in cases)
        {
            softwareCases++;
            using var result = RenderSoftware(goldenCase, images);
            using var reference = SKBitmap.Decode(Path.Combine(referenceDirectory, goldenCase.Name + ".png"));
            if (reference is null) continue; // Reported as missing by the grid pass.
            var comparison = Compare(reference, result.Frame, result.Silhouette);
            if (comparison.Failure is null) continue;

            Directory.CreateDirectory(failureDirectory);
            WritePng(result.Frame, Path.Combine(failureDirectory, goldenCase.Name + ".software.actual.png"));
            if (comparison.Diff is not null)
            {
                WritePng(comparison.Diff, Path.Combine(failureDirectory, goldenCase.Name + ".software.diff.png"));
                comparison.Diff.Dispose();
            }

            failures.Add($"{goldenCase.Name} (software): {comparison.Failure}");
        }

        if (failures.Count > 0)
        {
            throw new InvalidOperationException(
                $"{failures.Count} golden image(s) differ; see {failureDirectory}.{Environment.NewLine}"
                + string.Join(Environment.NewLine, failures));
        }

        TestAssert.True(adaptiveCases >= 20, $"Only {adaptiveCases} golden cases exercised adaptive meshes.");
        Console.WriteLine($"GOLDEN cases={cases.Count} adaptive={adaptiveCases} tolerance={ChannelTolerance} radius={NeighbourhoodRadius}px band={SilhouetteBand}px");
        TestAssert.True(adaptiveSpreadCases >= 2, $"Only {adaptiveSpreadCases} golden cases exercised adaptive spread meshes.");
        Console.WriteLine($"GOLDEN adaptive-spread={adaptiveSpreadCases}");
        TestAssert.True(adaptiveConeCases >= 4, $"Only {adaptiveConeCases} golden cases exercised adaptive cone meshes.");
        Console.WriteLine($"GOLDEN adaptive-cone={adaptiveConeCases}");
        TestAssert.True(adaptiveModeCases == cases.Count, $"Only {adaptiveModeCases} golden cases exercised the adaptive mode.");
        Console.WriteLine($"GOLDEN adaptive-mode={adaptiveModeCases}");
        TestAssert.True(softwareCases == cases.Count, $"Only {softwareCases} golden cases exercised the software backend.");
        Console.WriteLine($"GOLDEN software={softwareCases}");
    }

    private static void ConeAdaptiveBuilder(PageAdaptiveMeshBuffer buffer, Vector2 pageSize, CurlPose pose, PageCurlOptions options) =>
        PageCurlGeometry.BuildAdaptiveCore(buffer, pageSize, pose, options, allowTurnAcrossHinge: false, allowPinnedCorners: true);

    private static void SpreadAdaptiveBuilder(PageAdaptiveMeshBuffer buffer, Vector2 pageSize, CurlPose pose, PageCurlOptions options) =>
        PageCurlGeometry.BuildAdaptiveCore(buffer, pageSize, pose, options, allowTurnAcrossHinge: true);

    private static void Regenerate(
        IReadOnlyList<GoldenCase> cases,
        GoldenPageImages images,
        string directory,
        HashSet<string> names)
    {
        TestAssert.True(Path.IsPathRooted(directory), $"{RegenerateVariable} must be an absolute directory.");
        Directory.CreateDirectory(directory);
        foreach (var goldenCase in cases)
        {
            using var result = Render(goldenCase, images);
            WritePng(result.Frame, Path.Combine(directory, goldenCase.Name + ".png"));
        }

        var stale = Directory.EnumerateFiles(directory, "*.png")
            .Select(Path.GetFileNameWithoutExtension)
            .Where(name => name is not null && !names.Contains(name))
            .Order(StringComparer.Ordinal)
            .ToList();
        var staleNote = stale.Count == 0 ? string.Empty : $" Stale references: {string.Join(", ", stale)}.";
        // Regeneration is never a passing test run.
        throw new InvalidOperationException(
            $"Regenerated {cases.Count} golden references in {directory}.{staleNote} "
            + $"Review and commit them, then rerun without {RegenerateVariable}.");
    }

    internal static List<GoldenCase> CreateCases()
    {
        const float w = PageWidth;
        const float h = PageHeight;
        var page = new PageViewportRect(Vector2.Zero, new Vector2(w, h));
        var cases = new List<GoldenCase>
        {
            new("idle", PageWidth, PageHeight, page, PageAnchor.Auto, null, default),
        };

        float[] progresses = [0.1f, 0.35f, 0.6f, 0.9f];
        foreach (var progress in progresses)
        {
            var suffix = ((int)MathF.Round(progress * 100)).ToString("D2", System.Globalization.CultureInfo.InvariantCulture);
            cases.Add(new($"edge-left-p{suffix}", PageWidth, PageHeight, page, PageAnchor.Left,
                new(w, h * 0.5f), new(w * (1 - progress), h * 0.5f)) { ExpectedProgress = progress });
            cases.Add(new($"edge-right-p{suffix}", PageWidth, PageHeight, page, PageAnchor.Right,
                new(0, h * 0.5f), new(w * progress, h * 0.5f)) { ExpectedProgress = progress });
            cases.Add(new($"edge-top-p{suffix}", PageWidth, PageHeight, page, PageAnchor.Top,
                new(w * 0.5f, h), new(w * 0.5f, h * (1 - progress))) { ExpectedProgress = progress });
            cases.Add(new($"edge-bottom-p{suffix}", PageWidth, PageHeight, page, PageAnchor.Bottom,
                new(w * 0.5f, 0), new(w * 0.5f, h * progress)) { ExpectedProgress = progress });
        }

        cases.Add(new("diagonal-up", PageWidth, PageHeight, page, PageAnchor.Left,
            new(w, h * 0.75f), new(w * 0.4f, h * 0.45f)) { ExpectedProgress = 0.6f });
        cases.Add(new("diagonal-down", PageWidth, PageHeight, page, PageAnchor.Left,
            new(w, h * 0.25f), new(w * 0.4f, h * 0.6f)) { ExpectedProgress = 0.6f });
        cases.Add(new("diagonal-auto-corner", PageWidth, PageHeight, page, PageAnchor.Auto,
            new(w, h), new(w * 0.55f, h * 0.75f)));

        cases.Add(new("corner-topleft", PageWidth, PageHeight, page, PageAnchor.TopLeft,
            new(w, h * 0.8f), new(w * 0.6f, h * 0.6f)));
        cases.Add(new("corner-topright", PageWidth, PageHeight, page, PageAnchor.TopRight,
            new(0, h * 0.8f), new(w * 0.4f, h * 0.6f)));
        cases.Add(new("corner-bottomright", PageWidth, PageHeight, page, PageAnchor.BottomRight,
            new(0, h * 0.2f), new(w * 0.4f, h * 0.4f)));
        cases.Add(new("corner-bottomleft", PageWidth, PageHeight, page, PageAnchor.BottomLeft,
            new(w, h * 0.2f), new(w * 0.6f, h * 0.4f)));

        // Spreads: one renderer spans two page cells; the page mesh is aligned
        // to the half that turns, as PageSpreadView does.
        cases.Add(new("spread-forward", PageWidth * 2, PageHeight,
            new PageViewportRect(new Vector2(w, 0), new Vector2(w, h)), PageAnchor.Left,
            new(w, h * 0.5f), new(-w * 0.4f, h * 0.45f)) { TurnAcrossHinge = true, ExpectedProgress = 0.7f });
        cases.Add(new("spread-backward", PageWidth * 2, PageHeight,
            new PageViewportRect(Vector2.Zero, new Vector2(w, h)), PageAnchor.Right,
            new(0, h * 0.5f), new(w * 1.4f, h * 0.45f)) { TurnAcrossHinge = true, ExpectedProgress = 0.7f });

        foreach (var mode in Enum.GetValues<PageBacksideMode>())
        {
            cases.Add(new($"backside-{mode.ToString().ToLowerInvariant()}", PageWidth, PageHeight, page,
                PageAnchor.Left, new(w, h * 0.7f), new(w * 0.4f, h * 0.5f))
            {
                BacksideMode = mode,
                ExpectedProgress = 0.6f,
            });
        }

        // AspectFit letterboxing: a 3:4 page centered in a wider canvas.
        var letterboxed = PageAspectLayout.PlaceHorizontal(
            PageAspectLayout.Fit(new Vector2(200, h), 0, new Vector2(240, 320)),
            200,
            PageHorizontalPlacement.Center);
        cases.Add(new("aspectfit-idle", 200, PageHeight, letterboxed, PageAnchor.Auto, null, default));
        cases.Add(new("aspectfit-edge-left", 200, PageHeight, letterboxed, PageAnchor.Left,
            new(letterboxed.Size.X, h * 0.5f), new(letterboxed.Size.X * 0.65f, h * 0.5f)) { ExpectedProgress = 0.35f });
        return cases;
    }

    private static RenderResult Render(
        GoldenCase goldenCase,
        GoldenPageImages images,
        bool adaptive = false,
        PageCurlRenderer.AdaptiveMeshBuilder? spreadBuilder = null,
        PageCurlRenderer.AdaptiveMeshBuilder? coneBuilder = null,
        PageMeshTessellation? mode = null)
    {
        var options = new PageCurlOptions { TurnAcrossHinge = goldenCase.TurnAcrossHinge };
        var renderer = mode is { } tessellation
            ? new PageCurlRenderer(options, tessellation)
            : new PageCurlRenderer(options, adaptive, spreadBuilder, coneBuilder);
        var controller = new PageTurnController(options);
        var pageSize = goldenCase.Viewport.Size;
        if (goldenCase.Grab is { } grab)
        {
            TestAssert.True(
                controller.BeginDrag(grab, pageSize, goldenCase.Anchor),
                $"{goldenCase.Name}: drag did not start.");
            controller.UpdateDrag(goldenCase.Pointer);
            TestAssert.Equal(PageTurnState.Dragging, controller.Snapshot.State);
            if (goldenCase.ExpectedProgress is { } expected)
            {
                var actual = controller.Snapshot.Progress;
                TestAssert.True(
                    MathF.Abs(actual - expected) < 1e-4f,
                    $"{goldenCase.Name}: progress {actual}, expected {expected}.");
            }
        }

        var snapshot = controller.Snapshot;
        var frame = new PageCurlRenderFrame(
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

        var info = new SKImageInfo(goldenCase.Width, goldenCase.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        renderer.Render(surface.Canvas, null, in frame);
        var bitmap = new SKBitmap(info);
        TestAssert.True(surface.ReadPixels(info, bitmap.GetPixels(), info.RowBytes, 0, 0));
        TestAssert.True(
            renderer.LastFrameUsedAdaptiveMesh == (adaptive && snapshot.State != PageTurnState.Idle),
            $"{goldenCase.Name}: adaptive={adaptive} but the renderer used {(renderer.LastFrameUsedAdaptiveMesh ? "adaptive" : "grid")}.");
        bool[]? silhouette = null;
        if (snapshot.State != PageTurnState.Idle)
        {
            silhouette = renderer.LastFrameUsedAdaptiveMesh
                ? RenderSilhouette(info,
                    renderer.AdaptiveMeshBuffer!.FrontVertices, renderer.AdaptiveMeshBuffer.FrontVertexCount,
                    renderer.AdaptiveMeshBuffer.BackVertices, renderer.AdaptiveMeshBuffer.BackVertexCount,
                    goldenCase.Viewport.Origin)
                : RenderSilhouette(info,
                    renderer.MeshBuffer.FrontVertices, renderer.MeshBuffer.FrontVertexCount,
                    renderer.MeshBuffer.BackVertices, renderer.MeshBuffer.BackVertexCount,
                    goldenCase.Viewport.Origin);
        }

        renderer.ReleaseResources();
        return new RenderResult(bitmap, silhouette);
    }

    private static RenderResult RenderSoftware(GoldenCase goldenCase, GoldenPageImages images)
    {
        var options = new PageCurlOptions { TurnAcrossHinge = goldenCase.TurnAcrossHinge };
        var software = new PageSoftwareRenderer(options) { MotionScale = 1 };
        var controller = new PageTurnController(options);
        var pageSize = goldenCase.Viewport.Size;
        if (goldenCase.Grab is { } grab)
        {
            TestAssert.True(controller.BeginDrag(grab, pageSize, goldenCase.Anchor), $"{goldenCase.Name}: drag did not start.");
            controller.UpdateDrag(goldenCase.Pointer);
        }

        var snapshot = controller.Snapshot;
        var frame = new PageCurlRenderFrame(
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
        var info = new SKImageInfo(goldenCase.Width, goldenCase.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(info);
        software.Render(surface.Canvas, info, in frame);
        var bitmap = new SKBitmap(info);
        TestAssert.True(surface.ReadPixels(info, bitmap.GetPixels(), info.RowBytes, 0, 0));
        var renderer = software.Renderer;
        TestAssert.Equal(1f, software.LastFrameScale);
        TestAssert.True(
            renderer.LastFrameUsedAdaptiveMesh == (snapshot.State != PageTurnState.Idle),
            $"{goldenCase.Name}: the software backend used {(renderer.LastFrameUsedAdaptiveMesh ? "adaptive" : "grid")} meshes.");
        var silhouette = snapshot.State == PageTurnState.Idle
            ? null
            : RenderSilhouette(info,
                renderer.AdaptiveMeshBuffer!.FrontVertices, renderer.AdaptiveMeshBuffer.FrontVertexCount,
                renderer.AdaptiveMeshBuffer.BackVertices, renderer.AdaptiveMeshBuffer.BackVertexCount,
                goldenCase.Viewport.Origin);
        software.ReleaseResources();
        return new RenderResult(bitmap, silhouette);
    }

    // Rasterizes both mesh streams as opaque white without antialiasing; its
    // boundaries locate the sheet silhouette independently of the texture.
    internal static bool[]? RenderSilhouette(
        SKImageInfo info,
        MeshVertex[] frontVertices,
        int frontCount,
        MeshVertex[] backVertices,
        int backCount,
        Vector2 offset)
    {
        var maskInfo = new SKImageInfo(info.Width, info.Height, SKColorType.Rgba8888, SKAlphaType.Premul);
        using var surface = SKSurface.Create(maskInfo);
        surface.Canvas.Clear(SKColors.Black);
        using var paint = new SKPaint { Color = SKColors.White, IsAntialias = false };
        DrawSolid(surface.Canvas, frontVertices, frontCount, offset, paint);
        DrawSolid(surface.Canvas, backVertices, backCount, offset, paint);
        using var mask = new SKBitmap(maskInfo);
        TestAssert.True(surface.ReadPixels(maskInfo, mask.GetPixels(), maskInfo.RowBytes, 0, 0));
        var covered = new bool[info.Width * info.Height];
        for (var y = 0; y < info.Height; y++)
        {
            for (var x = 0; x < info.Width; x++)
            {
                covered[(y * info.Width) + x] = mask.GetPixel(x, y).Red > 127;
            }
        }

        var band = new bool[covered.Length];
        for (var y = 0; y < info.Height; y++)
        {
            for (var x = 0; x < info.Width; x++)
            {
                var value = covered[(y * info.Width) + x];
                for (var dy = -SilhouetteBand; dy <= SilhouetteBand && !band[(y * info.Width) + x]; dy++)
                {
                    for (var dx = -SilhouetteBand; dx <= SilhouetteBand; dx++)
                    {
                        var nx = x + dx;
                        var ny = y + dy;
                        if (nx < 0 || ny < 0 || nx >= info.Width || ny >= info.Height) continue;
                        if (covered[(ny * info.Width) + nx] != value)
                        {
                            band[(y * info.Width) + x] = true;
                            break;
                        }
                    }
                }
            }
        }

        return band;
    }

    private static void DrawSolid(SKCanvas canvas, MeshVertex[] vertices, int count, Vector2 offset, SKPaint paint)
    {
        if (count < 3) return;
        var points = new SKPoint[count];
        var colors = new SKColor[count];
        for (var i = 0; i < count; i++)
        {
            points[i] = new SKPoint(vertices[i].Position.X + offset.X, vertices[i].Position.Y + offset.Y);
            colors[i] = SKColors.White;
        }

        using var mesh = SKVertices.CreateCopy(SKVertexMode.Triangles, points, null, colors);
        canvas.DrawVertices(mesh, SKBlendMode.Modulate, paint);
    }

    internal static Comparison Compare(SKBitmap? reference, SKBitmap actual, bool[]? silhouette)
    {
        if (reference is null) return new Comparison("reference could not be decoded", null);
        if (reference.Width != actual.Width || reference.Height != actual.Height)
        {
            return new Comparison(
                $"size {actual.Width}x{actual.Height}, reference {reference.Width}x{reference.Height}",
                null);
        }

        var diff = new SKBitmap(new SKImageInfo(actual.Width, actual.Height, SKColorType.Rgba8888, SKAlphaType.Premul));
        var expectedPixels = ReadColors(reference);
        var actualPixels = ReadColors(actual);
        var width = actual.Width;
        var compared = 0;
        var differing = 0;
        var maxDelta = 0;
        for (var y = 0; y < actual.Height; y++)
        {
            for (var x = 0; x < width; x++)
            {
                var index = (y * width) + x;
                if (silhouette?[index] == true)
                {
                    diff.SetPixel(x, y, new SKColor(0, 0, 96));
                    continue;
                }

                compared++;
                var delta = Math.Max(
                    NearestDelta(actualPixels[index], expectedPixels, x, y, width, actual.Height),
                    NearestDelta(expectedPixels[index], actualPixels, x, y, width, actual.Height));
                maxDelta = Math.Max(maxDelta, delta);
                if (delta > ChannelTolerance)
                {
                    differing++;
                    diff.SetPixel(x, y, new SKColor(255, (byte)Math.Max(0, 255 - (delta * 4)), 0));
                }
                else
                {
                    var expected = expectedPixels[index];
                    var gray = (byte)(((expected.Red + expected.Green + expected.Blue) / 3 / 4) + 32);
                    diff.SetPixel(x, y, new SKColor(gray, gray, gray));
                }
            }
        }

        var allowed = (int)Math.Floor(compared * MaxDifferingFraction);
        if (differing <= allowed)
        {
            diff.Dispose();
            return new Comparison(null, null);
        }

        return new Comparison(
            $"{differing} of {compared} pixels differ by more than {ChannelTolerance} (allowed {allowed}, max delta {maxDelta})",
            diff);
    }

    private static SKColor[] ReadColors(SKBitmap bitmap)
    {
        var colors = new SKColor[bitmap.Width * bitmap.Height];
        for (var y = 0; y < bitmap.Height; y++)
        {
            for (var x = 0; x < bitmap.Width; x++)
            {
                colors[(y * bitmap.Width) + x] = bitmap.GetPixel(x, y);
            }
        }

        return colors;
    }

    // Smallest channel difference between a pixel and the neighbourhood of the
    // same position in the other image.
    private static int NearestDelta(SKColor value, SKColor[] other, int x, int y, int width, int height)
    {
        var best = int.MaxValue;
        for (var dy = -NeighbourhoodRadius; dy <= NeighbourhoodRadius; dy++)
        {
            for (var dx = -NeighbourhoodRadius; dx <= NeighbourhoodRadius; dx++)
            {
                var nx = x + dx;
                var ny = y + dy;
                if (nx < 0 || ny < 0 || nx >= width || ny >= height) continue;
                var candidate = other[(ny * width) + nx];
                var delta = Math.Max(
                    Math.Max(Math.Abs(candidate.Red - value.Red), Math.Abs(candidate.Green - value.Green)),
                    Math.Max(Math.Abs(candidate.Blue - value.Blue), Math.Abs(candidate.Alpha - value.Alpha)));
                best = Math.Min(best, delta);
            }
        }

        return best;
    }

    internal static void WritePng(SKBitmap bitmap, string path)
    {
        using var image = SKImage.FromBitmap(bitmap);
        using var data = image.Encode(SKEncodedImageFormat.Png, 100);
        using var stream = File.Create(path);
        data.SaveTo(stream);
    }

    internal sealed record GoldenCase(
        string Name,
        int Width,
        int Height,
        PageViewportRect Viewport,
        PageAnchor Anchor,
        Vector2? Grab,
        Vector2 Pointer)
    {
        public bool TurnAcrossHinge { get; init; }

        public PageBacksideMode BacksideMode { get; init; } = PageBacksideMode.MirroredFront;

        public float? ExpectedProgress { get; init; }
    }

    private sealed record RenderResult(SKBitmap Frame, bool[]? Silhouette) : IDisposable
    {
        public void Dispose() => Frame.Dispose();
    }

    internal sealed record Comparison(string? Failure, SKBitmap? Diff);

    /// <summary>
    /// Deterministic 2x page textures: a checkerboard for texture swimming and
    /// text-like stripes for sampling detail. No fonts, so no host dependency.
    /// </summary>
    internal sealed class GoldenPageImages : IDisposable
    {
        public GoldenPageImages()
        {
            Front = CreatePage(new SKColor(0xFF, 0xFC, 0xF2), new SKColor(0xD8, 0xE4, 0xF4), new SKColor(0x1C, 0x2A, 0x48), 1);
            Back = CreatePage(new SKColor(0xF2, 0xFF, 0xF0), new SKColor(0xC8, 0xEC, 0xC4), new SKColor(0x1E, 0x4A, 0x22), 2);
            Under = CreatePage(new SKColor(0xFF, 0xF0, 0xF0), new SKColor(0xF4, 0xCC, 0xCC), new SKColor(0x5A, 0x16, 0x16), 3);
            Previous = CreatePage(new SKColor(0xF6, 0xF0, 0xFF), new SKColor(0xDC, 0xCC, 0xF4), new SKColor(0x34, 0x18, 0x5E), 4);
        }

        public SKImage Front { get; }

        public SKImage Back { get; }

        public SKImage Under { get; }

        public SKImage Previous { get; }

        public void Dispose()
        {
            Front.Dispose();
            Back.Dispose();
            Under.Dispose();
            Previous.Dispose();
        }

        private static SKImage CreatePage(SKColor paper, SKColor check, SKColor ink, uint seed)
        {
            const int width = PageWidth * 2;
            const int height = PageHeight * 2;
            const int cell = 16;
            var info = new SKImageInfo(width, height, SKColorType.Rgba8888, SKAlphaType.Premul);
            using var surface = SKSurface.Create(info);
            var canvas = surface.Canvas;
            canvas.Clear(paper);
            using var fill = new SKPaint { Color = check, IsAntialias = false };
            for (var y = 0; y < height; y += cell)
            {
                for (var x = (y / cell % 2) * cell; x < width; x += cell * 2)
                {
                    canvas.DrawRect(x, y, cell, cell, fill);
                }
            }

            fill.Color = ink;
            var state = seed * 2654435761u;
            for (var y = 28; y < height - 24; y += 14)
            {
                var x = 20f;
                var right = width - 20f;
                while (x < right)
                {
                    state = (state * 1664525u) + 1013904223u;
                    var word = 8 + (state >> 27);
                    if (x + word > right) break;
                    canvas.DrawRect(x, y, word, 5, fill);
                    x += word + 5;
                }
            }

            using var border = new SKPaint { Color = ink, IsAntialias = false, Style = SKPaintStyle.Stroke, StrokeWidth = 4 };
            canvas.DrawRect(2, 2, width - 4, height - 4, border);
            return surface.Snapshot();
        }
    }
}
