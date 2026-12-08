using System.Numerics;
using PageCurl.Core;

namespace PageCurl.Core.Tests;

/// <summary>
/// Strip tessellation of spread (across-hinge) turns through the internal
/// <see cref="PageCurlGeometry.BuildAdaptiveCore"/>. The public
/// <see cref="PageCurlGeometry.BuildAdaptive"/> produces the same output.
/// </summary>
internal static class PageCurlAdaptiveSpreadMeshTests
{
    private static readonly Vector2[] PageSizes =
    {
        new(300, 400), new(1170, 1560), new(120, 160), new(16, 12), new(4096, 3072), new(20000, 30000),
    };

    public static void RunAll()
    {
        var cases = GeneratePoses();
        TestAssert.True(cases.Count > 400, $"Expected many generated spread poses, got {cases.Count}.");
        var buffer = new PageAdaptiveMeshBuffer();
        Every_vertex_equals_the_reference_mapping(cases, buffer);
        Strips_split_front_and_back_exactly_at_the_tangent(cases, buffer);
        Strips_partition_the_page_without_cracks(cases, buffer);
        Hinge_points_stay_stationary(cases, buffer);
        Projected_area_matches_the_grid_mesh(cases, buffer);
        Strips_are_ordered_by_depth_after_the_hinge_rotation(cases, buffer);
        Overlapping_triangles_are_drawn_far_to_near(cases, buffer);
        Vertex_counts_are_bounded_and_far_below_the_grid(cases, buffer);
        Building_does_not_allocate(cases, buffer);
        Public_entry_point_matches_the_internal_builder(cases, buffer);
        Single_page_output_is_unchanged_by_the_spread_path(buffer);
    }

    private static void Build(PageAdaptiveMeshBuffer buffer, PoseCase poseCase) =>
        PageCurlGeometry.BuildAdaptiveCore(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options, allowTurnAcrossHinge: true);

    private static void Every_vertex_equals_the_reference_mapping(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            var mapping = PageCurlGeometry.PrepareMapping(poseCase.PageSize, poseCase.Pose, poseCase.Options);
            TestAssert.True(mapping.TurnAcrossHinge, $"{poseCase.Name}: not a spread mapping.");
            var tolerance = MathF.Max(poseCase.PageSize.X, poseCase.PageSize.Y) * 2e-5f;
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
        var sawFlippedFacing = 0;
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            var mapping = PageCurlGeometry.PrepareMapping(poseCase.PageSize, poseCase.Pose, poseCase.Options);
            if (buffer.FrontVertexCount > 0 && buffer.BackVertexCount > 0) sawBoth++;
            if (mapping.FacingSign < 0) sawFlippedFacing++;
            var tolerance = MathF.Max(poseCase.PageSize.X, poseCase.PageSize.Y) * 1e-5f;
            ForEachVertex(buffer, (vertex, isBack, index) =>
            {
                var facing = PageCurlGeometry.MapPoint(in mapping, vertex.TextureCoordinate * poseCase.PageSize).Facing;
                TestAssert.True(
                    isBack ? facing <= tolerance : facing >= -tolerance,
                    $"{poseCase.Name}: {(isBack ? "back" : "front")} vertex {index} has facing {facing}.");
            });
        }

        // Both sides of the 50% threshold, where the visible side flips.
        TestAssert.True(sawBoth > cases.Count / 4, $"Only {sawBoth} spread poses had both a front and a back stream.");
        TestAssert.True(
            sawFlippedFacing > cases.Count / 8 && sawFlippedFacing < cases.Count * 7 / 8,
            $"{sawFlippedFacing} of {cases.Count} spread poses were past the 50% threshold.");
    }

    private static void Strips_partition_the_page_without_cracks(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var positions = new Dictionary<Vector2, Vector2>();
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            positions.Clear();
            var materialArea = 0.0;
            ForEachTriangle(buffer, (a, b, c, _) =>
            {
                var signed = SignedArea(a.TextureCoordinate, b.TextureCoordinate, c.TextureCoordinate);
                TestAssert.True(signed > -1e-9, $"{poseCase.Name}: material triangle is reversed ({signed}).");
                materialArea += signed;
            });
            TestAssert.True(
                Math.Abs(materialArea - 1) <= 1e-4,
                $"{poseCase.Name}: material triangles cover {materialArea} of the page.");

            ForEachVertex(buffer, (vertex, _, _) =>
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

    // The spine never moves: vertices on the hinge edge stay where they are,
    // at depth zero, through the bend and the rigid rotation.
    private static void Hinge_points_stay_stationary(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var checkedPoints = 0;
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            var tolerance = MathF.Max(poseCase.PageSize.X, poseCase.PageSize.Y) * 1e-4f;
            var hinge = poseCase.Pose.HingeEdge;
            ForEachVertex(buffer, (vertex, _, index) =>
            {
                var uv = vertex.TextureCoordinate;
                var onHinge = hinge switch
                {
                    PageEdge.Left => uv.X == 0,
                    PageEdge.Right => uv.X == 1,
                    PageEdge.Top => uv.Y == 0,
                    PageEdge.Bottom => uv.Y == 1,
                    _ => throw new InvalidOperationException($"{poseCase.Name}: no physical hinge ({hinge})."),
                };
                if (!onHinge) return;
                checkedPoints++;
                var source = uv * poseCase.PageSize;
                TestAssert.True(
                    Vector2.Distance(vertex.Position, source) <= tolerance && MathF.Abs(vertex.Depth) <= tolerance,
                    $"{poseCase.Name}: hinge vertex {index} at {source} moved to {vertex}.");
            });
        }

        TestAssert.True(checkedPoints > cases.Count, $"Only {checkedPoints} hinge vertices were checked.");
    }

    private static void Projected_area_matches_the_grid_mesh(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var worst = 0.0;
        foreach (var poseCase in cases)
        {
            if (poseCase.Options.MeshColumns < 64) continue;
            Build(buffer, poseCase);
            var grid = new PageMeshBuffer(poseCase.Options);
            PageCurlGeometry.Build(grid, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            var adaptiveArea = ProjectedArea(buffer.FrontVertices, buffer.FrontVertexCount)
                + ProjectedArea(buffer.BackVertices, buffer.BackVertexCount);
            var gridArea = ProjectedArea(grid.FrontVertices, grid.FrontVertexCount)
                + ProjectedArea(grid.BackVertices, grid.BackVertexCount);
            var pageArea = poseCase.PageSize.X * poseCase.PageSize.Y;
            worst = Math.Max(worst, Math.Abs(adaptiveArea - gridArea) / pageArea);
            TestAssert.True(
                Math.Abs(adaptiveArea - gridArea) <= pageArea * 5e-3,
                $"{poseCase.Name}: adaptive projected area {adaptiveArea}, grid {gridArea}.");
        }

        Console.WriteLine($"ADAPTIVE-SPREAD worst projected-area difference {worst:P3} of the page");
    }

    // Slab order along the pull is depth order before the rigid rotation. After
    // it, each stream must be laid out as whole strips in non-decreasing mean
    // depth, and both the in-order and the reordering path must occur.
    private static void Strips_are_ordered_by_depth_after_the_hinge_rotation(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var reordered = 0;
        var distinct = new Dictionary<Vector2, float>();
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            if (buffer.LastBuildReorderedStrips) reordered++;
            var tolerance = MathF.Max(poseCase.PageSize.X, poseCase.PageSize.Y) * 1e-5f;
            CheckStream(poseCase.Name, "front", buffer.FrontVertices, buffer.FrontVertexCount, buffer.FrontStrips, buffer.FrontStripCount, tolerance);
            CheckStream(poseCase.Name, "back", buffer.BackVertices, buffer.BackVertexCount, buffer.BackStrips, buffer.BackStripCount, tolerance);
        }

        Console.WriteLine($"ADAPTIVE-SPREAD poses={cases.Count} reordered={reordered}");
        TestAssert.True(reordered > 0 && reordered < cases.Count, $"Strips were reordered in {reordered} of {cases.Count} poses.");

        void CheckStream(
            string name,
            string stream,
            MeshVertex[] vertices,
            int count,
            PageAdaptiveMeshBuffer.AdaptiveStrip[] strips,
            int stripCount,
            float tolerance)
        {
            var offset = 0;
            for (var s = 0; s < stripCount; s++)
            {
                var strip = strips[s];
                TestAssert.True(strip.Count > 0 && strip.Count % 3 == 0, $"{name}: {stream} strip {s} has {strip.Count} vertices.");
                TestAssert.True(
                    s == 0 || strips[s - 1].Depth <= strip.Depth,
                    $"{name}: {stream} strip {s} (mean depth {strip.Depth}) follows a nearer strip ({strips[Math.Max(0, s - 1)].Depth}).");

                // The recorded depth is the mean over the strip's own corners,
                // which must be exactly the vertices now at this position.
                distinct.Clear();
                for (var i = offset; i < offset + strip.Count; i++) distinct[vertices[i].TextureCoordinate] = vertices[i].Depth;
                var mean = distinct.Values.Average();
                TestAssert.True(
                    MathF.Abs(mean - strip.Depth) <= tolerance,
                    $"{name}: {stream} strip {s} records depth {strip.Depth} but its vertices average {mean}.");
                offset += strip.Count;
            }

            TestAssert.Equal(count, offset);
        }
    }

    // Painter's order checked where it matters: wherever two triangles overlap
    // on screen, the one drawn first (front stream, then back stream, each in
    // order) is no nearer at a common point of both.
    private static void Overlapping_triangles_are_drawn_far_to_near(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var triangles = new List<(Vector2 A, Vector2 B, Vector2 C, float DA, float DB, float DC)>();
        var overlapping = 0;
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            var scale = MathF.Max(poseCase.PageSize.X, poseCase.PageSize.Y);
            var overlapTolerance = scale * 1e-4f;
            var depthTolerance = scale * 1e-3f;
            triangles.Clear();
            ForEachTriangle(buffer, (a, b, c, _) => triangles.Add((a.Position, b.Position, c.Position, a.Depth, b.Depth, c.Depth)));
            for (var i = 0; i < triangles.Count; i++)
            {
                for (var j = i + 1; j < triangles.Count; j++)
                {
                    var earlier = triangles[i];
                    var later = triangles[j];
                    if (!Overlap(earlier.A, earlier.B, earlier.C, later.A, later.B, later.C, overlapTolerance)) continue;
                    if (!CommonPoint(earlier.A, earlier.B, earlier.C, later.A, later.B, later.C, overlapTolerance * overlapTolerance, out var point)) continue;
                    if (!Interpolate(earlier.A, earlier.B, earlier.C, earlier.DA, earlier.DB, earlier.DC, point, out var earlierDepth)) continue;
                    if (!Interpolate(later.A, later.B, later.C, later.DA, later.DB, later.DC, point, out var laterDepth)) continue;
                    overlapping++;
                    TestAssert.True(
                        earlierDepth <= laterDepth + depthTolerance,
                        $"{poseCase.Name}: triangle {i} (depth {earlierDepth} at {point}) is drawn before overlapping nearer triangle {j} ({laterDepth}).");
                }
            }
        }

        Console.WriteLine($"ADAPTIVE-SPREAD overlapping-pairs={overlapping}");
        TestAssert.True(overlapping > 0, "No generated spread pose folded a triangle over another.");
    }

    private static void Vertex_counts_are_bounded_and_far_below_the_grid(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var maximum = 0;
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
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
                    $"{poseCase.Name}: adaptive spread mesh has {total} vertices, grid {gridTotal}.");
            }
        }

        Console.WriteLine($"ADAPTIVE-SPREAD max-vertices={maximum} capacity={buffer.FrontVertices.Length}");
    }

    private static void Building_does_not_allocate(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        foreach (var poseCase in cases.Take(8))
        {
            Build(buffer, poseCase);
        }

        long allocated;
        using (AllocationWindow.Begin())
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            foreach (var poseCase in cases)
            {
                Build(buffer, poseCase);
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        TestAssert.Equal(0L, allocated);
    }

    // The maintainer approved replacing the former "still rejects spreads"
    // placeholder with this check (2026-12-05).
    private static void Public_entry_point_matches_the_internal_builder(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var other = new PageAdaptiveMeshBuffer();
        foreach (var poseCase in cases.Take(16))
        {
            PageCurlGeometry.BuildAdaptive(buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options);
            Build(other, poseCase);
            TestAssert.True(buffer.FrontVertexCount + buffer.BackVertexCount > 0, $"{poseCase.Name}: public BuildAdaptive built an empty mesh.");
            TestAssert.True(
                buffer.FrontVertices.AsSpan(0, buffer.FrontVertexCount).SequenceEqual(other.FrontVertices.AsSpan(0, other.FrontVertexCount))
                    && buffer.BackVertices.AsSpan(0, buffer.BackVertexCount).SequenceEqual(other.BackVertices.AsSpan(0, other.BackVertexCount)),
                $"{poseCase.Name}: public BuildAdaptive differs from the internal builder.");
        }
    }

    // The spread path must not change single-page output: the internal entry
    // point with spreads allowed equals the public one for edge turns.
    private static void Single_page_output_is_unchanged_by_the_spread_path(PageAdaptiveMeshBuffer buffer)
    {
        var other = new PageAdaptiveMeshBuffer();
        var options = new PageCurlOptions();
        foreach (var pageSize in PageSizes)
        {
            var controller = new PageTurnController(options);
            TestAssert.True(controller.BeginDrag(new(pageSize.X, pageSize.Y * 0.6f), pageSize, PageAnchor.Left));
            controller.UpdateDrag(new(pageSize.X * 0.45f, pageSize.Y * 0.5f));
            var pose = controller.GetCurlPose(pageSize);
            PageCurlGeometry.BuildAdaptive(buffer, pageSize, pose, options);
            PageCurlGeometry.BuildAdaptiveCore(other, pageSize, pose, options, allowTurnAcrossHinge: true);
            TestAssert.True(!buffer.LastBuildReorderedStrips && !other.LastBuildReorderedStrips, "A single-page build reordered strips.");
            TestAssert.True(
                buffer.FrontVertices.AsSpan(0, buffer.FrontVertexCount).SequenceEqual(other.FrontVertices.AsSpan(0, other.FrontVertexCount))
                    && buffer.BackVertices.AsSpan(0, buffer.BackVertexCount).SequenceEqual(other.BackVertices.AsSpan(0, other.BackVertexCount)),
                $"{pageSize}: single-page output differs between entry points.");
        }
    }

    private static List<PoseCase> GeneratePoses()
    {
        var cases = new List<PoseCase>();
        var random = new Random(20261205);
        var meshes = new[]
        {
            new PageCurlOptions { TurnAcrossHinge = true },
            new PageCurlOptions { TurnAcrossHinge = true, MeshColumns = 24, MeshRows = 32 },
        };
        foreach (var pageSize in PageSizes)
        {
            var w = pageSize.X;
            var h = pageSize.Y;
            foreach (var options in meshes)
            {
                for (var k = 0; k < 8; k++)
                {
                    var p = 0.02f + (0.96f * (float)random.NextDouble());
                    var g = 0.1f + (0.8f * (float)random.NextDouble());
                    var d = ((float)random.NextDouble() - 0.5f) * 0.4f;
                    Add($"forward{k}", PageAnchor.Left, new(w, h * g), new(w * (1 - (2 * p)), h * (g + d)));
                    Add($"backward{k}", PageAnchor.Right, new(0, h * g), new(w * 2 * p, h * (g + d)));
                    Add($"up{k}", PageAnchor.Top, new(w * g, h), new(w * (g + d), h * (1 - (2 * p))));
                    Add($"down{k}", PageAnchor.Bottom, new(w * g, 0), new(w * (g + d), h * 2 * p));
                }

                // Endpoints and both sides of the 50% threshold.
                foreach (var p in new[] { 0.001f, 0.49f, 0.5f, 0.51f, 0.999f })
                {
                    Add($"forward-p{p}", PageAnchor.Left, new(w, h * 0.5f), new(w * (1 - (2 * p)), h * 0.5f));
                    Add($"backward-p{p}", PageAnchor.Right, new(0, h * 0.5f), new(w * 2 * p, h * 0.5f));
                }

                void Add(string name, PageAnchor anchor, Vector2 grab, Vector2 pointer)
                {
                    var label = $"spread-{name}@{w}x{h}/{options.MeshColumns}x{options.MeshRows}";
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

    // A point inside both triangles: the centroid of their intersection,
    // when that intersection has more than the given area.
    private static bool CommonPoint(Vector2 a0, Vector2 a1, Vector2 a2, Vector2 b0, Vector2 b1, Vector2 b2, float minimumArea, out Vector2 point)
    {
        Span<Vector2> polygon = stackalloc Vector2[12];
        Span<Vector2> next = stackalloc Vector2[12];
        polygon[0] = a0;
        polygon[1] = a1;
        polygon[2] = a2;
        var count = 3;
        Span<Vector2> clip = stackalloc Vector2[3] { b0, b1, b2 };
        var orientation = MathF.Sign(Cross(b1 - b0, b2 - b0));
        point = default;
        if (orientation == 0) return false;
        for (var edge = 0; edge < 3 && count > 0; edge++)
        {
            var start = clip[edge];
            var end = clip[(edge + 1) % 3];
            var nextCount = 0;
            for (var i = 0; i < count; i++)
            {
                var current = polygon[i];
                var previous = polygon[(i + count - 1) % count];
                var currentSide = orientation * Cross(end - start, current - start);
                var previousSide = orientation * Cross(end - start, previous - start);
                if (currentSide >= 0)
                {
                    if (previousSide < 0) next[nextCount++] = Intersect(previous, current, previousSide, currentSide);
                    next[nextCount++] = current;
                }
                else if (previousSide >= 0)
                {
                    next[nextCount++] = Intersect(previous, current, previousSide, currentSide);
                }
            }

            next[..nextCount].CopyTo(polygon);
            count = nextCount;
        }

        if (count < 3) return false;
        var area = 0f;
        var centroid = Vector2.Zero;
        for (var i = 1; i + 1 < count; i++)
        {
            var triangleArea = MathF.Abs(Cross(polygon[i] - polygon[0], polygon[i + 1] - polygon[0])) * 0.5f;
            area += triangleArea;
            centroid += (polygon[0] + polygon[i] + polygon[i + 1]) / 3f * triangleArea;
        }

        if (area <= minimumArea) return false;
        point = centroid / area;
        return true;

        static Vector2 Intersect(Vector2 from, Vector2 to, float fromSide, float toSide) =>
            Vector2.Lerp(from, to, fromSide / (fromSide - toSide));
    }

    // Screen-space barycentric interpolation of depth; false for triangles
    // seen edge-on, which cover no area.
    private static bool Interpolate(Vector2 a, Vector2 b, Vector2 c, float da, float db, float dc, Vector2 point, out float depth)
    {
        var area = Cross(b - a, c - a);
        depth = 0;
        if (MathF.Abs(area) <= 1e-9f) return false;
        var wb = Cross(point - a, c - a) / area;
        var wc = Cross(b - a, point - a) / area;
        depth = da + (wb * (db - da)) + (wc * (dc - da));
        return true;
    }

    private static float Cross(Vector2 first, Vector2 second) => (first.X * second.Y) - (first.Y * second.X);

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

    private sealed record PoseCase(string Name, PageCurlOptions Options, Vector2 PageSize, CurlPose Pose);
}
