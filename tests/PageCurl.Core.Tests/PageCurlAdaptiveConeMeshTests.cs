using System.Numerics;
using PageCurl.Core;

namespace PageCurl.Core.Tests;

/// <summary>
/// Wedge tessellation of pinned-corner (cone) turns through the internal
/// <see cref="PageCurlGeometry.BuildAdaptiveCore"/>. The public
/// <see cref="PageCurlGeometry.BuildAdaptive"/> produces the same output.
/// </summary>
internal static class PageCurlAdaptiveConeMeshTests
{
    private const float MinimumConeSine = 0.08f;

    private static readonly Vector2[] PageSizes =
    {
        new(300, 400), new(1170, 1560), new(120, 160), new(16, 12), new(4096, 3072), new(20000, 30000),
    };

    private static readonly PageAnchor[] Corners =
    {
        PageAnchor.TopLeft, PageAnchor.TopRight, PageAnchor.BottomRight, PageAnchor.BottomLeft,
    };

    public static void RunAll()
    {
        var cases = GeneratePoses();
        TestAssert.True(cases.Count > 400, $"Expected many generated cone poses, got {cases.Count}.");
        var buffer = new PageAdaptiveMeshBuffer();
        Poses_cover_every_corner_and_the_minimum_cone_sine(cases);
        Every_vertex_equals_the_reference_mapping(cases, buffer);
        Wedges_are_classified_by_surface_orientation(cases, buffer);
        Wedges_partition_the_page_without_cracks(cases, buffer);
        Apex_stays_pinned_and_its_highlight_stays_inside_the_ring(cases, buffer);
        Chord_error_is_bounded_in_material_units(cases, buffer);
        Projected_area_matches_the_grid_mesh(cases, buffer);
        Overlapping_triangles_lie_at_equal_depth(cases, buffer);
        Vertex_counts_are_bounded_and_far_below_the_grid(cases, buffer);
        Building_does_not_allocate(cases, buffer);
        Public_entry_point_matches_the_internal_builder(cases, buffer);
        Edge_and_spread_output_is_unchanged_by_the_cone_path(buffer);
        A_grab_behind_the_apex_wraps_on_both_branches(buffer);
    }

    private static void Build(PageAdaptiveMeshBuffer buffer, PoseCase poseCase) =>
        PageCurlGeometry.BuildAdaptiveCore(
            buffer, poseCase.PageSize, poseCase.Pose, poseCase.Options, allowTurnAcrossHinge: false, allowPinnedCorners: true);

    private static void Poses_cover_every_corner_and_the_minimum_cone_sine(List<PoseCase> cases)
    {
        var minimum = 0;
        var flat = 0;
        foreach (var poseCase in cases)
        {
            var mapping = PageCurlGeometry.PrepareMapping(poseCase.PageSize, poseCase.Pose, poseCase.Options);
            TestAssert.Equal(CurlMappingKind.Cone, mapping.Kind);
            if (mapping.ConeSine == MinimumConeSine) minimum++;
            if (mapping.ConeSine == 1) flat++;
        }

        foreach (var corner in Corners)
        {
            TestAssert.True(cases.Count(c => c.Pose.LockedAnchor == corner) > cases.Count / 8, $"Few poses pin {corner}.");
        }

        Console.WriteLine($"ADAPTIVE-CONE poses={cases.Count} minimum-sine={minimum} unit-sine={flat}");
        TestAssert.True(minimum > 16 && flat > 16, $"Cone sine extremes: {minimum} at the minimum, {flat} at one.");
    }

    private static void Every_vertex_equals_the_reference_mapping(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            var mapping = PageCurlGeometry.PrepareMapping(poseCase.PageSize, poseCase.Pose, poseCase.Options);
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

    // The grid sends a triangle to the back stream when its projected
    // orientation reverses. The cone mapping preserves orientation (its
    // Jacobian determinant is the cone sine), so every wedge faces front; the
    // grid's large cells near the apex reverse at small cone sines instead.
    private static void Wedges_are_classified_by_surface_orientation(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var gridBack = 0;
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            TestAssert.Equal(0, buffer.BackVertexCount);
            ForEachTriangle(buffer, (a, b, c, isBack) =>
            {
                var screen = SignedArea(a.Position, b.Position, c.Position);
                var scale = (double)MathF.Max(poseCase.PageSize.X, poseCase.PageSize.Y);
                TestAssert.True(
                    isBack ? screen <= 0 : screen >= -scale * scale * 1e-9,
                    $"{poseCase.Name}: {(isBack ? "back" : "front")} triangle has projected area {screen}.");
            });

            if (poseCase.Options.MeshColumns == 64)
            {
                var grid = new PageMeshBuffer(poseCase.Options);
                PageCurlGeometry.Build(grid, poseCase.PageSize, poseCase.Pose, poseCase.Options);
                if (grid.BackVertexCount > 0) gridBack++;
            }
        }

        Console.WriteLine($"ADAPTIVE-CONE grid poses with reversed (back) triangles={gridBack}");
    }

    private static void Wedges_partition_the_page_without_cracks(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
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

    // The pinned corner never moves. The reference mapping gives the apex
    // full shade; that highlight may only reach the ring cut, so every
    // triangle touching the apex stays within a small radius of it.
    private static void Apex_stays_pinned_and_its_highlight_stays_inside_the_ring(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            var apex = poseCase.Pose.LockedAnchor.GetPosition(poseCase.PageSize);
            var apexTexture = apex / poseCase.PageSize;
            var ring = poseCase.PageSize.Length() / 128f;
            var touching = 0;
            ForEachTriangle(buffer, (a, b, c, _) =>
            {
                Span<MeshVertex> vertices = stackalloc MeshVertex[3] { a, b, c };
                var hasApex = false;
                foreach (var vertex in vertices)
                {
                    if (vertex.TextureCoordinate != apexTexture) continue;
                    hasApex = true;
                    TestAssert.True(
                        vertex.Position == apex && vertex.Depth == 0,
                        $"{poseCase.Name}: apex moved to {vertex}.");
                }

                if (!hasApex) return;
                touching++;
                foreach (var vertex in vertices)
                {
                    TestAssert.True(
                        Vector2.Distance(vertex.TextureCoordinate * poseCase.PageSize, apex) <= ring,
                        $"{poseCase.Name}: an apex triangle reaches {vertex.TextureCoordinate * poseCase.PageSize}.");
                }
            });
            TestAssert.True(touching > 0, $"{poseCase.Name}: no triangle touches the apex.");
        }
    }

    // Each wedge's far chord is the worst place for texture error. Map the
    // material midpoint of every far chord exactly and compare with the drawn
    // midpoint, converted to page units through the radial scale (the cone
    // sine). When the step budget holds, the error stays at the tolerance.
    private static void Chord_error_is_bounded_in_material_units(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var withinBudget = 0;
        var worstWithinBudget = 0f;
        var worstOverall = 0f;
        var gridComparisons = 0;
        var worseThanGrid = 0;
        var worstGrid = 0f;
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            var mapping = PageCurlGeometry.PrepareMapping(poseCase.PageSize, poseCase.Pose, poseCase.Options);
            var worst = 0f;
            // Positions are floats: a few units in the last place of the
            // page diagonal, seen through the radial scale, are noise.
            var precision = 4f * poseCase.PageSize.Length() * 1.2e-7f / mapping.ConeSine;
            for (var i = 0; i + 8 < buffer.FrontVertexCount; i += 9)
            {
                // Second triangle of each wedge: near, far, far.
                var first = buffer.FrontVertices[i + 4];
                var second = buffer.FrontVertices[i + 5];
                var material = (first.TextureCoordinate + second.TextureCoordinate) * 0.5f * poseCase.PageSize;
                var exact = PageCurlGeometry.MapPoint(in mapping, material);
                var drawn = (first.Position + second.Position) * 0.5f;
                worst = MathF.Max(worst, Vector2.Distance(exact.Position, drawn) / mapping.ConeSine);
            }

            worstOverall = MathF.Max(worstOverall, worst);
            if (poseCase.Options.MeshColumns == 64)
            {
                // The default grid, measured the same way on every triangle edge.
                var grid = new PageMeshBuffer(poseCase.Options);
                PageCurlGeometry.Build(grid, poseCase.PageSize, poseCase.Pose, poseCase.Options);
                var gridWorst = 0f;
                for (var i = 0; i + 2 < grid.FrontVertexCount; i += 3)
                {
                    for (var e = 0; e < 3; e++)
                    {
                        var first = grid.FrontVertices[i + e];
                        var second = grid.FrontVertices[i + ((e + 1) % 3)];
                        var material = (first.TextureCoordinate + second.TextureCoordinate) * 0.5f * poseCase.PageSize;
                        var exact = PageCurlGeometry.MapPoint(in mapping, material);
                        gridWorst = MathF.Max(gridWorst, Vector2.Distance(exact.Position, (first.Position + second.Position) * 0.5f) / mapping.ConeSine);
                    }
                }

                gridComparisons++;
                if (worst > gridWorst) worseThanGrid++;
                worstGrid = MathF.Max(worstGrid, gridWorst);

                // Finer than the tolerance, the grid may win (tiny pages,
                // nearly flat cones); beyond it the wedges never lose.
                TestAssert.True(
                    worst <= MathF.Max(0.0125f + precision, gridWorst),
                    $"{poseCase.Name}: far-chord material error {worst} exceeds the tolerance and the grid's {gridWorst}.");
            }

            var wedges = buffer.FrontVertexCount / 9;
            if (wedges + 3 < PageCurlGeometry.AdaptiveMaximumConeWedges)
            {
                withinBudget++;
                worstWithinBudget = MathF.Max(worstWithinBudget, worst);
                TestAssert.True(
                    worst <= 0.0125f + precision,
                    $"{poseCase.Name}: far-chord material error {worst} (float precision {precision}) with {wedges} wedges.");
            }
        }

        Console.WriteLine($"ADAPTIVE-CONE chord error: within budget ({withinBudget} poses) {worstWithinBudget:F4}, overall {worstOverall:F3} page units");
        Console.WriteLine($"ADAPTIVE-CONE chord error vs 64x64 grid: grid finer in {worseThanGrid} of {gridComparisons} poses (all within the tolerance), grid worst {worstGrid:F3} page units");
        TestAssert.True(withinBudget > cases.Count / 8, $"Only {withinBudget} poses stayed within the wedge budget.");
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

        Console.WriteLine($"ADAPTIVE-CONE worst projected-area difference {worst:P3} of the page");
    }

    // Below a cone sine of 1/4 the page wraps more than once around the apex
    // and overlaps itself. A screen point at distance d from the apex is the
    // image of material points at distance d / sine on every layer, so the
    // exact layers there have equal depth and any draw order is correct.
    // Check that wherever two drawn triangles overlap, their depths at a
    // common point agree up to chord error (at most 2% of the radius for the
    // largest step, pi/8) plus a small absolute tolerance.
    private static void Overlapping_triangles_lie_at_equal_depth(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var triangles = new List<Triangle>();
        var overlapping = 0;
        foreach (var poseCase in cases)
        {
            if (poseCase.Options.MeshColumns != 64) continue;
            Build(buffer, poseCase);
            var scale = MathF.Max(poseCase.PageSize.X, poseCase.PageSize.Y);
            var overlapTolerance = scale * 1e-4f;
            var depthTolerance = scale * 1e-3f;
            triangles.Clear();
            ForEachTriangle(buffer, (a, b, c, _) => triangles.Add(new Triangle(a, b, c)));
            for (var i = 0; i < triangles.Count; i++)
            {
                for (var j = i + 1; j < triangles.Count; j++)
                {
                    var earlier = triangles[i];
                    var later = triangles[j];
                    if (!earlier.BoundsOverlap(later, overlapTolerance)) continue;
                    if (!Overlap(earlier, later, overlapTolerance)) continue;
                    if (!CommonPoint(earlier, later, overlapTolerance * overlapTolerance, out var point)) continue;
                    if (!earlier.Interpolate(point, out var earlierDepth) || !later.Interpolate(point, out var laterDepth)) continue;
                    overlapping++;
                    TestAssert.True(
                        MathF.Abs(earlierDepth - laterDepth) <= depthTolerance + (0.02f * MathF.Max(earlierDepth, laterDepth)),
                        $"{poseCase.Name}: overlapping triangles {i} and {j} have depths {earlierDepth} and {laterDepth} at {point}.");
                }
            }
        }

        Console.WriteLine($"ADAPTIVE-CONE overlapping-pairs={overlapping}");
        TestAssert.True(overlapping > 0, "No generated cone pose wrapped the page onto itself.");
    }

    private static void Vertex_counts_are_bounded_and_far_below_the_grid(List<PoseCase> cases, PageAdaptiveMeshBuffer buffer)
    {
        var maximum = 0;
        foreach (var poseCase in cases)
        {
            Build(buffer, poseCase);
            TestAssert.True(buffer.FrontVertexCount % 9 == 0 && buffer.BackVertexCount % 9 == 0,
                $"{poseCase.Name}: streams are not whole wedges.");
            var total = buffer.FrontVertexCount + buffer.BackVertexCount;
            TestAssert.True(
                total <= PageCurlGeometry.AdaptiveMaximumConeWedges * 9 && total <= buffer.FrontVertices.Length,
                $"{poseCase.Name}: {total} vertices exceed the wedge budget or the capacity.");
            maximum = Math.Max(maximum, total);
            if (poseCase.Options.MeshColumns == 64 && poseCase.Options.MeshRows == 64)
            {
                var grid = new PageMeshBuffer(poseCase.Options);
                PageCurlGeometry.Build(grid, poseCase.PageSize, poseCase.Pose, poseCase.Options);
                var gridTotal = grid.FrontVertexCount + grid.BackVertexCount;
                TestAssert.True(
                    total * 10 <= gridTotal,
                    $"{poseCase.Name}: adaptive cone mesh has {total} vertices, grid {gridTotal}.");
            }
        }

        Console.WriteLine($"ADAPTIVE-CONE max-vertices={maximum} capacity={buffer.FrontVertices.Length}");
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

    // The maintainer approved replacing the former "still rejects cones"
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

    private static void Edge_and_spread_output_is_unchanged_by_the_cone_path(PageAdaptiveMeshBuffer buffer)
    {
        var other = new PageAdaptiveMeshBuffer();
        foreach (var spread in new[] { false, true })
        {
            var options = new PageCurlOptions { TurnAcrossHinge = spread };
            foreach (var pageSize in PageSizes)
            {
                var controller = new PageTurnController(options);
                TestAssert.True(controller.BeginDrag(new(pageSize.X, pageSize.Y * 0.6f), pageSize, PageAnchor.Left));
                controller.UpdateDrag(new(pageSize.X * (spread ? -0.2f : 0.45f), pageSize.Y * 0.5f));
                var pose = controller.GetCurlPose(pageSize);
                PageCurlGeometry.BuildAdaptiveCore(buffer, pageSize, pose, options, allowTurnAcrossHinge: true);
                PageCurlGeometry.BuildAdaptiveCore(other, pageSize, pose, options, allowTurnAcrossHinge: true, allowPinnedCorners: true);
                TestAssert.True(
                    buffer.FrontVertices.AsSpan(0, buffer.FrontVertexCount).SequenceEqual(other.FrontVertices.AsSpan(0, other.FrontVertexCount))
                        && buffer.BackVertices.AsSpan(0, buffer.BackVertexCount).SequenceEqual(other.BackVertices.AsSpan(0, other.BackVertexCount)),
                    $"{pageSize} spread={spread}: output differs with cones allowed.");
            }
        }
    }

    // A hand-made pose whose grab vector points away from the page: the
    // reference angle jumps from +pi to -pi inside the page. The mesh cuts
    // exactly there and maps each side on its own branch, so every vertex off
    // the cut still equals the reference and the page is still covered once.
    private static void A_grab_behind_the_apex_wraps_on_both_branches(PageAdaptiveMeshBuffer buffer)
    {
        var pageSize = new Vector2(300, 400);
        var options = new PageCurlOptions();
        var checkedPoses = 0;
        foreach (var (anchor, grab) in new[]
        {
            (PageAnchor.TopLeft, new Vector2(-100, -40)),
            (PageAnchor.TopRight, new Vector2(400, -40)),
            (PageAnchor.BottomRight, new Vector2(400, 440)),
            (PageAnchor.BottomLeft, new Vector2(-100, 440)),
        })
        {
            var apex = anchor.GetPosition(pageSize);
            var pose = new CurlPose(apex + ((pageSize * 0.5f) - apex) * 0.6f, Vector2.UnitX, 40, 0.5f, PageTurnDirection.Forward, true)
            {
                LockedAnchor = anchor,
                DragStart = grab,
                HasDragStart = true,
            };
            PageCurlGeometry.BuildAdaptiveCore(buffer, pageSize, pose, options, allowTurnAcrossHinge: false, allowPinnedCorners: true);
            var mapping = PageCurlGeometry.PrepareMapping(pageSize, pose, options);
            TestAssert.Equal(CurlMappingKind.Cone, mapping.Kind);
            var materialArea = 0.0;
            ForEachTriangle(buffer, (a, b, c, _) => materialArea += SignedArea(a.TextureCoordinate, b.TextureCoordinate, c.TextureCoordinate));
            TestAssert.True(Math.Abs(materialArea - 1) <= 1e-4, $"{anchor}: material triangles cover {materialArea}.");

            var wrapDirection = Vector2.Normalize(-mapping.GrabVector);
            var onCut = 0;
            ForEachVertex(buffer, (vertex, _, index) =>
            {
                var source = vertex.TextureCoordinate * pageSize;
                var offset = source - apex;
                if (offset.Length() > 1e-3f && MathF.Abs((offset.X * wrapDirection.Y) - (offset.Y * wrapDirection.X)) <= 1e-2f)
                {
                    onCut++;
                    return;
                }

                var expected = PageCurlGeometry.MapPoint(in mapping, source);
                TestAssert.True(
                    Vector2.Distance(vertex.Position, expected.Position) <= 0.01f && MathF.Abs(vertex.Shade - expected.Shade) <= 1e-4f,
                    $"{anchor}: wrapped-pose vertex {index} {vertex} is off the reference {expected}.");
            });
            TestAssert.True(onCut > 0, $"{anchor}: no vertex lies on the wrap cut.");
            checkedPoses++;
        }

        TestAssert.Equal(4, checkedPoses);
    }

    private static List<PoseCase> GeneratePoses()
    {
        var cases = new List<PoseCase>();
        var random = new Random(20261206);
        var meshes = new[] { new PageCurlOptions(), new PageCurlOptions { MeshColumns = 24, MeshRows = 32 } };
        foreach (var pageSize in PageSizes)
        {
            foreach (var options in meshes)
            {
                foreach (var corner in Corners)
                {
                    var apex = corner.GetPosition(pageSize);
                    // From the apex to the opposite corner.
                    var far = pageSize - (2 * apex);
                    for (var k = 0; k < 6; k++)
                    {
                        // A grab in the half of the page away from the apex and
                        // a pointer anywhere between the apex and beyond it.
                        var grab = apex + (far * new Vector2(0.5f + (0.5f * (float)random.NextDouble()), 0.5f + (0.5f * (float)random.NextDouble())));
                        var pointer = apex + (far * new Vector2((float)random.NextDouble(), (float)random.NextDouble()));
                        Add($"{corner}{k}", corner, grab, pointer);
                    }

                    // Extremes: pointer at the apex (minimum cone sine), close
                    // to it, and at the grab (unit sine, a rigid rotation).
                    Add($"{corner}-apex", corner, apex + far, apex);
                    Add($"{corner}-near-apex", corner, apex + far, apex + (far * 0.03f));
                    Add($"{corner}-unit", corner, apex + (far * new Vector2(1, 0.7f)), apex + (far * new Vector2(0.7f, 1)));
                }

                void Add(string name, PageAnchor anchor, Vector2 grab, Vector2 pointer)
                {
                    var label = $"cone-{name}@{pageSize.X}x{pageSize.Y}/{options.MeshColumns}x{options.MeshRows}";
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

        return cases.Where(c => c.Pose.IsActive
            && PageCurlGeometry.PrepareMapping(c.PageSize, c.Pose, c.Options).Kind == CurlMappingKind.Cone).ToList();
    }

    private readonly record struct Triangle(MeshVertex A, MeshVertex B, MeshVertex C)
    {
        public bool BoundsOverlap(Triangle other, float tolerance)
        {
            var (minA, maxA) = Bounds(this);
            var (minB, maxB) = Bounds(other);
            return minA.X < maxB.X - tolerance && minB.X < maxA.X - tolerance
                && minA.Y < maxB.Y - tolerance && minB.Y < maxA.Y - tolerance;

            static (Vector2 Min, Vector2 Max) Bounds(Triangle t) => (
                Vector2.Min(t.A.Position, Vector2.Min(t.B.Position, t.C.Position)),
                Vector2.Max(t.A.Position, Vector2.Max(t.B.Position, t.C.Position)));
        }

        // Screen-space barycentric interpolation of depth; false for
        // triangles seen edge-on, which cover no area.
        public bool Interpolate(Vector2 point, out float depth)
        {
            var area = Cross(B.Position - A.Position, C.Position - A.Position);
            depth = 0;
            if (MathF.Abs(area) <= 1e-9f) return false;
            var wb = Cross(point - A.Position, C.Position - A.Position) / area;
            var wc = Cross(B.Position - A.Position, point - A.Position) / area;
            depth = A.Depth + (wb * (B.Depth - A.Depth)) + (wc * (C.Depth - A.Depth));
            return true;
        }
    }

    // A point inside both triangles: the centroid of their intersection,
    // when that intersection has more than the given area.
    private static bool CommonPoint(Triangle first, Triangle second, float minimumArea, out Vector2 point)
    {
        Span<Vector2> polygon = stackalloc Vector2[12];
        Span<Vector2> next = stackalloc Vector2[12];
        polygon[0] = first.A.Position;
        polygon[1] = first.B.Position;
        polygon[2] = first.C.Position;
        var count = 3;
        Span<Vector2> clip = stackalloc Vector2[3] { second.A.Position, second.B.Position, second.C.Position };
        var orientation = MathF.Sign(Cross(clip[1] - clip[0], clip[2] - clip[0]));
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

    private static float Cross(Vector2 first, Vector2 second) => (first.X * second.Y) - (first.Y * second.X);

    private static bool Overlap(Triangle first, Triangle second, float tolerance)
    {
        Span<Vector2> a = stackalloc Vector2[3] { first.A.Position, first.B.Position, first.C.Position };
        Span<Vector2> b = stackalloc Vector2[3] { second.A.Position, second.B.Position, second.C.Position };
        for (var side = 0; side < 2; side++)
        {
            var edges = side == 0 ? a : b;
            for (var i = 0; i < 3; i++)
            {
                var edge = edges[(i + 1) % 3] - edges[i];
                if (edge.LengthSquared() <= 1e-12f) continue;
                var axis = Vector2.Normalize(new Vector2(-edge.Y, edge.X));
                var (minA, maxA) = Project(a, axis);
                var (minB, maxB) = Project(b, axis);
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
