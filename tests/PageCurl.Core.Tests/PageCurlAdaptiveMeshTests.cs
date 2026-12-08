using System.Numerics;
using PageCurl.Core;

namespace PageCurl.Core.Tests;

/// <summary>
/// Strip tessellation of single-page edge (cylinder) turns through
/// <see cref="PageCurlGeometry.BuildAdaptive"/>.
/// </summary>
internal static class PageCurlAdaptiveMeshTests
{
    // Includes extreme sizes: the step budget must hold for tiny pages and for
    // radii far larger than any screen.
    private static readonly Vector2[] PageSizes =
    {
        new(300, 400), new(1170, 1560), new(120, 160), new(16, 12), new(4096, 3072), new(20000, 30000),
    };

    public static void RunAll()
    {
        var cases = GeneratePoses();
        TestAssert.True(cases.Count > 400, $"Expected many generated poses, got {cases.Count}.");
        var buffer = new PageAdaptiveMeshBuffer();
        Every_vertex_equals_the_reference_mapping(cases, buffer);
        Strips_split_front_and_back_exactly_at_the_tangent(cases, buffer);
        Strips_partition_the_page_without_cracks(cases, buffer);
        Projected_area_matches_the_grid_mesh(cases, buffer);
        Strip_order_is_depth_order(cases, buffer);
        Vertex_counts_are_bounded_and_far_below_the_grid(cases, buffer);
        Building_does_not_allocate(cases, buffer);
        Inactive_and_invalid_poses_build_a_flat_page(buffer);
        Spread_and_cone_poses_build_and_bad_arguments_are_rejected(buffer);
        Grid_build_is_unchanged_by_the_adaptive_entry_point(cases, buffer);
    }

    private static void Every_vertex_equals_the_reference_mapping(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        foreach (var poseCase in cases)
        {
            PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            var mapping = PageCurlGeometry.PrepareMapping(poseCase.PageSize, poseCase.Pose, poseCase.Options);
            var tolerance = poseCase.PageSize.Y * 2e-5f;
            ForEachVertex(buffer, (vertex, isBack, index) =>
            {
                var source = vertex.TextureCoordinate * poseCase.PageSize;
                var expected = PageCurlGeometry.MapPoint(in mapping, source);
                TestAssert.True(
                    Vector2.Distance(vertex.Position, expected.Position) <= tolerance
                        && MathF.Abs(vertex.Depth - expected.Depth) <= tolerance
                        && MathF.Abs(vertex.Shade - expected.Shade) <= 1e-4f,
                    $"{poseCase.Name}: {(isBack ? "back" : "front")} vertex {index} {vertex} is off the reference {expected}.");
                TestAssert.True(
                    vertex.TextureCoordinate.X is >= 0 and <= 1 && vertex.TextureCoordinate.Y is >= 0 and <= 1,
                    $"{poseCase.Name}: vertex {index} has texture coordinate {vertex.TextureCoordinate}.");
            });
        }
    }

    private static void Strips_split_front_and_back_exactly_at_the_tangent(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var sawBoth = 0;
        foreach (var poseCase in cases)
        {
            PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            var mapping = PageCurlGeometry.PrepareMapping(poseCase.PageSize, poseCase.Pose, poseCase.Options);
            if (buffer.FrontVertexCount > 0 && buffer.BackVertexCount > 0) sawBoth++;
            var tolerance = poseCase.PageSize.Y * 1e-5f;
            ForEachVertex(buffer, (vertex, isBack, index) =>
            {
                var facing = PageCurlGeometry.MapPoint(in mapping, vertex.TextureCoordinate * poseCase.PageSize).Facing;
                TestAssert.True(
                    isBack ? facing <= tolerance : facing >= -tolerance,
                    $"{poseCase.Name}: {(isBack ? "back" : "front")} vertex {index} has facing {facing}.");
            });
        }

        TestAssert.True(sawBoth > cases.Count / 4, $"Only {sawBoth} poses had both a front and a back stream.");
    }

    // Material (texture) triangles must tile the page exactly once, and every
    // occurrence of one material point must map to one bit-identical position,
    // so neighbouring strips share their cut edges without cracks.
    private static void Strips_partition_the_page_without_cracks(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var positions = new Dictionary<Vector2, Vector2>();
        foreach (var poseCase in cases)
        {
            PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            positions.Clear();
            var materialArea = 0.0;
            ForEachTriangle(buffer, (a, b, c, isBack) =>
            {
                var signed = SignedArea(a.TextureCoordinate, b.TextureCoordinate, c.TextureCoordinate);
                TestAssert.True(signed > -1e-9, $"{poseCase.Name}: material triangle is reversed ({signed}).");
                materialArea += signed;
            });
            TestAssert.True(
                Math.Abs(materialArea - 1) <= 1e-4,
                $"{poseCase.Name}: material triangles cover {materialArea} of the page.");

            ForEachVertex(buffer, (vertex, _, index) =>
            {
                if (positions.TryGetValue(vertex.TextureCoordinate, out var previous))
                {
                    TestAssert.True(
                        previous == vertex.Position,
                        $"{poseCase.Name}: material point {vertex.TextureCoordinate} maps to {previous} and {vertex.Position}.");
                }
                else
                {
                    positions[vertex.TextureCoordinate] = vertex.Position;
                }
            });
        }
    }

    // The adaptive mesh is the more exact one; the grid's chords lie inside
    // the bend, so its projected area may differ slightly.
    private static void Projected_area_matches_the_grid_mesh(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        foreach (var poseCase in cases)
        {
            if (poseCase.Options.MeshColumns < 64) continue;
            PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            var grid = new PageMeshBuffer(poseCase.Options);
            PageCurlGeometry.Build(grid, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            var adaptiveArea = ProjectedArea(buffer.FrontVertices, buffer.FrontVertexCount)
                + ProjectedArea(buffer.BackVertices, buffer.BackVertexCount);
            var gridArea = ProjectedArea(grid.FrontVertices, grid.FrontVertexCount)
                + ProjectedArea(grid.BackVertices, grid.BackVertexCount);
            var pageArea = poseCase.PageSize.X * poseCase.PageSize.Y;
            TestAssert.True(
                Math.Abs(adaptiveArea - gridArea) <= pageArea * 5e-3,
                $"{poseCase.Name}: adaptive projected area {adaptiveArea}, grid {gridArea}.");
        }
    }

    // Strips are emitted far to near, so the renderer needs no sort: drawing
    // the front stream and then the back stream in order never paints a
    // farther triangle over a nearer one. Whenever two triangles overlap on
    // screen, the earlier one is no nearer than the later one.
    private static void Strip_order_is_depth_order(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var triangles = new List<(Vector2 A, Vector2 B, Vector2 C, float MinDepth, float MaxDepth)>();
        var overlapping = 0;
        foreach (var poseCase in cases)
        {
            PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            var tolerance = poseCase.PageSize.Y * 1e-5f;
            var overlapTolerance = poseCase.PageSize.Y * 1e-4f;
            triangles.Clear();
            ForEachTriangle(buffer, (a, b, c, _) => triangles.Add((
                a.Position,
                b.Position,
                c.Position,
                MathF.Min(a.Depth, MathF.Min(b.Depth, c.Depth)),
                MathF.Max(a.Depth, MathF.Max(b.Depth, c.Depth)))));

            for (var i = 0; i < triangles.Count; i++)
            {
                for (var j = i + 1; j < triangles.Count; j++)
                {
                    var earlier = triangles[i];
                    var later = triangles[j];
                    if (!Overlap(earlier.A, earlier.B, earlier.C, later.A, later.B, later.C, overlapTolerance)) continue;
                    overlapping++;
                    TestAssert.True(
                        earlier.MaxDepth <= later.MinDepth + tolerance,
                        $"{poseCase.Name}: triangle {i} (depth {earlier.MinDepth}..{earlier.MaxDepth}) is drawn before overlapping nearer triangle {j} ({later.MinDepth}..{later.MaxDepth}).");
                }
            }
        }

        TestAssert.True(overlapping > 0, "No generated pose folded a triangle over another.");
    }

    // Separating-axis test for two triangles: true when they overlap by more
    // than the tolerance along every edge normal, so shared edges and
    // touching corners do not count.
    private static bool Overlap(Vector2 a0, Vector2 a1, Vector2 a2, Vector2 b0, Vector2 b1, Vector2 b2, float tolerance)
    {
        Span<Vector2> first = stackalloc Vector2[3] { a0, a1, a2 };
        Span<Vector2> second = stackalloc Vector2[3] { b0, b1, b2 };
        for (var side = 0; side < 2; side++)
        {
            var edges = side == 0 ? first : second;
            for (var i = 0; i < 3; i++)
            {
                var edge = edges[(i + 1) % 3] - edges[i];
                if (edge.LengthSquared() <= 1e-12f) continue;
                var axis = Vector2.Normalize(new Vector2(-edge.Y, edge.X));
                var (minA, maxA) = Project(first, axis);
                var (minB, maxB) = Project(second, axis);
                if (MathF.Min(maxA, maxB) - MathF.Max(minA, minB) <= tolerance) return false;
            }
        }

        return true;

        static (float Min, float Max) Project(ReadOnlySpan<Vector2> points, Vector2 axis)
        {
            var min = float.PositiveInfinity;
            var max = float.NegativeInfinity;
            foreach (var point in points)
            {
                var value = Vector2.Dot(point, axis);
                min = MathF.Min(min, value);
                max = MathF.Max(max, value);
            }

            return (min, max);
        }
    }

    private static void Vertex_counts_are_bounded_and_far_below_the_grid(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var maximum = 0;
        foreach (var poseCase in cases)
        {
            PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            TestAssert.True(buffer.FrontVertexCount % 3 == 0 && buffer.BackVertexCount % 3 == 0,
                $"{poseCase.Name}: streams are not whole triangle lists.");
            TestAssert.True(
                buffer.FrontVertexCount <= buffer.FrontVertices.Length && buffer.BackVertexCount <= buffer.BackVertices.Length,
                $"{poseCase.Name}: streams exceed capacity.");
            var total = buffer.FrontVertexCount + buffer.BackVertexCount;
            maximum = Math.Max(maximum, total);
            if (poseCase.Options.MeshColumns == 64 && poseCase.Options.MeshRows == 64)
            {
                var grid = new PageMeshBuffer(poseCase.Options);
                PageCurlGeometry.Build(grid, poseCase.PageSize, poseCase.Pose, poseCase.Options);
                var gridTotal = grid.FrontVertexCount + grid.BackVertexCount;
                TestAssert.True(
                    total * 10 <= gridTotal,
                    $"{poseCase.Name}: adaptive mesh has {total} vertices, grid {gridTotal}.");
            }
        }

        // The buffer is fixed-size, allocated once, and far smaller than the
        // default grid buffer.
        Console.WriteLine($"ADAPTIVE poses={cases.Count} max-vertices={maximum} capacity={buffer.FrontVertices.Length}");
        var gridCapacity = new PageMeshBuffer(new PageCurlOptions()).FrontVertices.Length;
        TestAssert.True(buffer.FrontVertices.Length * 8 <= gridCapacity && buffer.BackVertices.Length * 8 <= gridCapacity,
            $"Adaptive capacity {buffer.FrontVertices.Length} is not far below the grid's {gridCapacity}.");
    }

    private static void Building_does_not_allocate(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        foreach (var poseCase in cases.Take(8))
        {
            PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
        }

        long allocated;
        using (AllocationWindow.Begin())
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            foreach (var poseCase in cases)
            {
                PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        TestAssert.Equal(0L, allocated);
    }

    private static void Inactive_and_invalid_poses_build_a_flat_page(PageAdaptiveMeshBuffer buffer)
    {
        var options = new PageCurlOptions();
        var pageSize = new Vector2(300, 400);
        foreach (var pose in new[]
        {
            CurlPose.Inactive(PageTurnDirection.Forward),
            new CurlPose(new Vector2(float.NaN, 1), Vector2.UnitX, 10, 0.5f, PageTurnDirection.Forward, true),
            new CurlPose(new Vector2(150, 200), Vector2.UnitX, 0, 0.5f, PageTurnDirection.Forward, true),
        })
        {
            PageCurlGeometry.BuildAdaptive(buffer, pageSize, pose, options);
            TestAssert.Equal(6, buffer.FrontVertexCount);
            TestAssert.Equal(0, buffer.BackVertexCount);
            for (var i = 0; i < 6; i++)
            {
                var vertex = buffer.FrontVertices[i];
                TestAssert.True(
                    vertex.Position == vertex.TextureCoordinate * pageSize && vertex.Depth == 0 && vertex.Shade == 1,
                    $"Flat vertex {i} is {vertex}.");
            }
        }

        // An invalid page size yields a degenerate, finite quad like Build.
        PageCurlGeometry.BuildAdaptive(buffer, new Vector2(0, 400), CurlPose.Inactive(PageTurnDirection.Forward), options);
        TestAssert.Equal(6, buffer.FrontVertexCount);
        TestAssert.True(buffer.FrontVertices.Take(6).All(v => v.Position == Vector2.Zero), "Invalid size was not degenerate.");
    }

    // Spreads and cones were rejected here until G2 and G3 landed; the
    // maintainer approved replacing those placeholder assertions (2026-12-05).
    private static void Spread_and_cone_poses_build_and_bad_arguments_are_rejected(PageAdaptiveMeshBuffer buffer)
    {
        var pageSize = new Vector2(300, 400);
        var options = new PageCurlOptions();
        var controller = new PageTurnController(options);
        TestAssert.True(controller.BeginDrag(new Vector2(300, 400), pageSize, PageAnchor.TopLeft));
        controller.UpdateDrag(new Vector2(200, 300));
        var cone = controller.GetCurlPose(pageSize);
        TestAssert.Equal(CurlMappingKind.Cone, PageCurlGeometry.PrepareMapping(pageSize, cone, options).Kind);
        AssertPublicBuildMatchesInternal(buffer, pageSize, cone, options, "cone");

        var spread = new PageCurlOptions { TurnAcrossHinge = true };
        var spreadController = new PageTurnController(spread);
        TestAssert.True(spreadController.BeginDrag(new Vector2(300, 200), pageSize, PageAnchor.Left));
        spreadController.UpdateDrag(new Vector2(100, 200));
        var spreadPose = spreadController.GetCurlPose(pageSize);
        TestAssert.True(PageCurlGeometry.PrepareMapping(pageSize, spreadPose, spread).TurnAcrossHinge, "Spread pose does not turn across the hinge.");
        AssertPublicBuildMatchesInternal(buffer, pageSize, spreadPose, spread, "spread");

        var pose = CurlPose.Inactive(PageTurnDirection.Forward);
        AssertThrows<ArgumentNullException>(() => PageCurlGeometry.BuildAdaptive(null!, pageSize, pose, options));
        AssertThrows<ArgumentNullException>(() => PageCurlGeometry.BuildAdaptive(buffer, pageSize, pose, null!));
        AssertThrows<ArgumentOutOfRangeException>(() =>
            PageCurlGeometry.BuildAdaptive(buffer, pageSize, pose, new PageCurlOptions { RadiusScale = 0 }));
    }

    // The new entry point shares the mapping with Build but must not touch
    // the grid path: one Build before and after many adaptive builds agrees.
    private static void Grid_build_is_unchanged_by_the_adaptive_entry_point(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var poseCase = cases[cases.Count / 2];
        var first = new PageMeshBuffer(poseCase.Options);
        var second = new PageMeshBuffer(poseCase.Options);
        PageCurlGeometry.Build(first, poseCase.PageSize, poseCase.Pose, poseCase.Options);
        foreach (var other in cases) PageCurlGeometry.BuildAdaptive(buffer, other.PageSize, other.Pose, other.Options);
        PageCurlGeometry.Build(second, poseCase.PageSize, poseCase.Pose, poseCase.Options);
        TestAssert.Equal(first.FrontVertexCount, second.FrontVertexCount);
        TestAssert.Equal(first.BackVertexCount, second.BackVertexCount);
        TestAssert.True(
            first.FrontVertices.AsSpan(0, first.FrontVertexCount).SequenceEqual(second.FrontVertices.AsSpan(0, second.FrontVertexCount))
                && first.BackVertices.AsSpan(0, first.BackVertexCount).SequenceEqual(second.BackVertices.AsSpan(0, second.BackVertexCount)),
            "Grid output changed after adaptive builds.");
    }

    private static List<PoseCase> GeneratePoses()
    {
        var cases = new List<PoseCase>();
        var random = new Random(20261115);
        var meshes = new[] { new PageCurlOptions(), new PageCurlOptions { MeshColumns = 24, MeshRows = 32 } };
        foreach (var pageSize in PageSizes)
        {
            var w = pageSize.X;
            var h = pageSize.Y;
            foreach (var options in meshes)
            {
                for (var k = 0; k < 10; k++)
                {
                    var p = 0.02f + (0.96f * (float)random.NextDouble());
                    var g = 0.1f + (0.8f * (float)random.NextDouble());
                    var d = ((float)random.NextDouble() - 0.5f) * 0.6f;
                    Add($"left{k}", PageAnchor.Left, new(w, h * g), new(w * (1 - p), h * (g + d)));
                    Add($"right{k}", PageAnchor.Right, new(0, h * g), new(w * p, h * (g + d)));
                    Add($"top{k}", PageAnchor.Top, new(w * g, h), new(w * (g + d), h * (1 - p)));
                    Add($"bottom{k}", PageAnchor.Bottom, new(w * g, 0), new(w * (g + d), h * p));
                }

                // Endpoints, a straight pull, and pulls nearly parallel to the hinge.
                foreach (var p in new[] { 0.001f, 0.5f, 0.999f })
                {
                    Add($"straight-p{p}", PageAnchor.Left, new(w, h * 0.5f), new(w * (1 - p), h * 0.5f));
                }

                Add("near-parallel-down", PageAnchor.Left, new(w, h * 0.705f), new(w * 0.98f, h * 0.8125f));
                Add("near-parallel-up", PageAnchor.Left, new(w, h * 0.3f), new(w * 0.98f, h * 0.1925f));
                Add("auto-edge", PageAnchor.Auto, new(w, h * 0.5f), new(w * 0.4f, h * 0.55f));

                void Add(string name, PageAnchor anchor, Vector2 grab, Vector2 pointer)
                {
                    var label = $"{name}@{w}x{h}/{options.MeshColumns}x{options.MeshRows}";
                    var controller = new PageTurnController(options);
                    TestAssert.True(controller.BeginDrag(grab, pageSize, anchor), $"{label}: drag did not start.");
                    controller.UpdateDrag(pointer);
                    cases.Add(new(label, options, pageSize, controller.GetCurlPose(pageSize)));
                    controller.EndDrag();
                    for (var frame = 0; frame < 2 && controller.Tick(0.05); frame++)
                    {
                        cases.Add(new($"{label}-settle{frame}", options, pageSize, controller.GetCurlPose(pageSize)));
                    }
                }
            }
        }

        return cases.Where(c => c.Pose.IsActive).ToList();
    }

    private static void ForEachVertex(PageAdaptiveMeshBuffer buffer, Action<MeshVertex, bool, int> check)
    {
        for (var i = 0; i < buffer.FrontVertexCount; i++) check(buffer.FrontVertices[i], false, i);
        for (var i = 0; i < buffer.BackVertexCount; i++) check(buffer.BackVertices[i], true, i);
    }

    private static void ForEachTriangle(PageAdaptiveMeshBuffer buffer, Action<MeshVertex, MeshVertex, MeshVertex, bool> check)
    {
        for (var i = 0; i + 2 < buffer.FrontVertexCount; i += 3)
            check(buffer.FrontVertices[i], buffer.FrontVertices[i + 1], buffer.FrontVertices[i + 2], false);
        for (var i = 0; i + 2 < buffer.BackVertexCount; i += 3)
            check(buffer.BackVertices[i], buffer.BackVertices[i + 1], buffer.BackVertices[i + 2], true);
    }

    private static double SignedArea(Vector2 a, Vector2 b, Vector2 c) =>
        0.5 * (((double)(b.X - a.X) * (c.Y - a.Y)) - ((double)(b.Y - a.Y) * (c.X - a.X)));

    private static double ProjectedArea(MeshVertex[] vertices, int count)
    {
        var area = 0.0;
        for (var i = 0; i + 2 < count; i += 3)
        {
            area += Math.Abs(SignedArea(vertices[i].Position, vertices[i + 1].Position, vertices[i + 2].Position));
        }

        return area;
    }

    private static void AssertPublicBuildMatchesInternal(
        PageAdaptiveMeshBuffer buffer, Vector2 pageSize, CurlPose pose, PageCurlOptions options, string name)
    {
        PageCurlGeometry.BuildAdaptive(buffer, pageSize, pose, options);
        TestAssert.True(
            buffer.FrontVertexCount + buffer.BackVertexCount > 0
                && buffer.FrontVertexCount % 3 == 0 && buffer.BackVertexCount % 3 == 0,
            $"{name}: public build has {buffer.FrontVertexCount} front and {buffer.BackVertexCount} back vertices.");
        TestAssert.True(
            buffer.FrontVertices.Take(buffer.FrontVertexCount).Concat(buffer.BackVertices.Take(buffer.BackVertexCount))
                .All(v => float.IsFinite(v.Position.X) && float.IsFinite(v.Position.Y) && float.IsFinite(v.Depth)),
            $"{name}: public build has a non-finite vertex.");

        var reference = new PageAdaptiveMeshBuffer();
        PageCurlGeometry.BuildAdaptiveCore(reference, pageSize, pose, options, allowTurnAcrossHinge: true, allowPinnedCorners: true);
        TestAssert.True(
            buffer.FrontVertices.AsSpan(0, buffer.FrontVertexCount).SequenceEqual(reference.FrontVertices.AsSpan(0, reference.FrontVertexCount))
                && buffer.BackVertices.AsSpan(0, buffer.BackVertexCount).SequenceEqual(reference.BackVertices.AsSpan(0, reference.BackVertexCount)),
            $"{name}: public build differs from the internal builder.");
    }

    private static void AssertThrows<TException>(Action action)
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

    private sealed record PoseCase(string Name, PageCurlOptions Options, Vector2 PageSize, CurlPose Pose);
}
