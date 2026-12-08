using System.Numerics;

namespace PageCurl.Core.Tests;

/// <summary>
/// <see cref="PageCurlOptions.Tessellation"/> selects a renderer's mesh only:
/// it defaults to <see cref="PageMeshTessellation.Auto"/>, rejects undefined
/// values, and leaves both Core builders' output unchanged.
/// </summary>
internal static class PageMeshTessellationTests
{
    public static void RunAll()
    {
        Default_is_auto_and_values_are_stable();
        Undefined_values_are_rejected_by_validation();
        Builders_ignore_the_tessellation_option();
    }

    private static void Default_is_auto_and_values_are_stable()
    {
        TestAssert.Equal(PageMeshTessellation.Auto, new PageCurlOptions().Tessellation);
        TestAssert.Equal(PageMeshTessellation.Auto, default(PageMeshTessellation));
        // Persisted or bound values keep their meaning across releases.
        TestAssert.Equal(0, (int)PageMeshTessellation.Auto);
        TestAssert.Equal(1, (int)PageMeshTessellation.Grid);
        TestAssert.Equal(2, (int)PageMeshTessellation.Adaptive);
        TestAssert.Equal(3, Enum.GetValues<PageMeshTessellation>().Length);
    }

    private static void Undefined_values_are_rejected_by_validation()
    {
        var pageSize = new Vector2(300, 400);
        var pose = CurlPose.Inactive(PageTurnDirection.Forward);
        foreach (var invalid in new[] { (PageMeshTessellation)(-1), (PageMeshTessellation)3, (PageMeshTessellation)999 })
        {
            var options = new PageCurlOptions { Tessellation = invalid };
            TestAssert.Throws<ArgumentOutOfRangeException>(() => _ = new PageTurnController(options));
            TestAssert.Throws<ArgumentOutOfRangeException>(() => _ = new PageMeshBuffer(options));
            TestAssert.Throws<ArgumentOutOfRangeException>(() =>
                PageCurlGeometry.BuildAdaptive(new PageAdaptiveMeshBuffer(), pageSize, pose, options));
        }

        foreach (var valid in Enum.GetValues<PageMeshTessellation>())
        {
            var options = new PageCurlOptions { Tessellation = valid };
            _ = new PageTurnController(options);
            _ = new PageMeshBuffer(options);
            PageCurlGeometry.BuildAdaptive(new PageAdaptiveMeshBuffer(), pageSize, pose, options);
        }
    }

    private static void Builders_ignore_the_tessellation_option()
    {
        var pageSize = new Vector2(300, 400);
        var poses = new (string Name, bool Spread, PageAnchor Anchor, Vector2 Grab, Vector2 Pointer)[]
        {
            ("edge", false, PageAnchor.Left, new(300, 240), new(120, 200)),
            ("spread", true, PageAnchor.Left, new(300, 200), new(-60, 180)),
            ("cone", false, PageAnchor.TopLeft, new(300, 320), new(180, 240)),
        };
        foreach (var (name, spread, anchor, grab, pointer) in poses)
        {
            var reference = new PageCurlOptions { TurnAcrossHinge = spread };
            var controller = new PageTurnController(reference);
            TestAssert.True(controller.BeginDrag(grab, pageSize, anchor), $"{name}: drag did not start.");
            controller.UpdateDrag(pointer);
            var pose = controller.GetCurlPose(pageSize);
            var grid = new PageMeshBuffer(reference);
            PageCurlGeometry.Build(grid, pageSize, pose, reference);
            var adaptive = new PageAdaptiveMeshBuffer();
            PageCurlGeometry.BuildAdaptive(adaptive, pageSize, pose, reference);
            foreach (var tessellation in Enum.GetValues<PageMeshTessellation>())
            {
                var options = new PageCurlOptions { TurnAcrossHinge = spread, Tessellation = tessellation };
                var otherGrid = new PageMeshBuffer(options);
                PageCurlGeometry.Build(otherGrid, pageSize, pose, options);
                TestAssert.True(
                    SameStreams(grid.FrontVertices, grid.FrontVertexCount, otherGrid.FrontVertices, otherGrid.FrontVertexCount)
                        && SameStreams(grid.BackVertices, grid.BackVertexCount, otherGrid.BackVertices, otherGrid.BackVertexCount),
                    $"{name}: Build output changed with Tessellation={tessellation}.");
                var otherAdaptive = new PageAdaptiveMeshBuffer();
                PageCurlGeometry.BuildAdaptive(otherAdaptive, pageSize, pose, options);
                TestAssert.True(
                    SameStreams(adaptive.FrontVertices, adaptive.FrontVertexCount, otherAdaptive.FrontVertices, otherAdaptive.FrontVertexCount)
                        && SameStreams(adaptive.BackVertices, adaptive.BackVertexCount, otherAdaptive.BackVertices, otherAdaptive.BackVertexCount),
                    $"{name}: BuildAdaptive output changed with Tessellation={tessellation}.");
            }
        }
    }

    private static bool SameStreams(MeshVertex[] expected, int expectedCount, MeshVertex[] actual, int actualCount) =>
        expectedCount == actualCount
        && expected.AsSpan(0, expectedCount).SequenceEqual(actual.AsSpan(0, actualCount));
}
