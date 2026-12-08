using System.Numerics;
using PageCurl.Core;

namespace PageCurl.Core.Tests;

/// <summary>
/// Property tests for the internal material-point reference mapping that
/// <see cref="PageCurlGeometry.Build"/> uses for every mesh vertex.
/// </summary>
internal static class PageCurlMappingTests
{
    private static readonly Vector2 PageSize = new(300, 400);

    public static void RunAll()
    {
        var cases = GeneratePoses();
        TestAssert.True(cases.Count > 300, $"Expected many generated poses, got {cases.Count}.");
        Grid_vertices_equal_the_reference_mapping(cases);
        Emitted_vertices_lie_on_the_reference_mapping(cases);
        Hinge_points_stay_stationary(cases);
        Material_distances_are_preserved(cases);
        Reference_mapping_does_not_allocate(cases);
    }

    // Build stores the mapping of each grid vertex verbatim, so the grid must
    // match MapPoint bit for bit.
    private static void Grid_vertices_equal_the_reference_mapping(List<PoseCase> cases)
    {
        foreach (var poseCase in cases)
        {
            var buffer = poseCase.Buffer;
            PageCurlGeometry.Build(buffer, PageSize, poseCase.Pose, poseCase.Options);
            var mapping = PageCurlGeometry.PrepareMapping(PageSize, poseCase.Pose, poseCase.Options);
            if (mapping.Kind == CurlMappingKind.Flat) continue;
            for (var row = 0; row <= buffer.Rows; row++)
            {
                var sourceY = PageSize.Y * (row / (float)buffer.Rows);
                for (var column = 0; column <= buffer.Columns; column++)
                {
                    var source = new Vector2(PageSize.X * (column / (float)buffer.Columns), sourceY);
                    var expected = PageCurlGeometry.MapPoint(in mapping, source);
                    var actual = buffer.Grid[(row * (buffer.Columns + 1)) + column];
                    TestAssert.True(
                        actual.Position == expected.Position
                            && actual.Depth == expected.Depth
                            && actual.Shade == expected.Shade
                            && actual.Facing == expected.Facing,
                        $"{poseCase.Name}: grid ({column},{row}) {actual.Position}/{actual.Depth} differs from reference {expected}.");
                }
            }
        }
    }

    // Every emitted vertex, including tangent-seam intersections, is the
    // reference image of the material point given by its texture coordinate.
    private static void Emitted_vertices_lie_on_the_reference_mapping(List<PoseCase> cases)
    {
        var tolerance = PageSize.Y * 2e-4f;
        foreach (var poseCase in cases)
        {
            var buffer = poseCase.Buffer;
            PageCurlGeometry.Build(buffer, PageSize, poseCase.Pose, poseCase.Options);
            var mapping = PageCurlGeometry.PrepareMapping(PageSize, poseCase.Pose, poseCase.Options);
            if (mapping.Kind == CurlMappingKind.Flat) continue;
            Check(buffer.FrontVertices, buffer.FrontVertexCount, isBack: false);
            Check(buffer.BackVertices, buffer.BackVertexCount, isBack: true);

            void Check(MeshVertex[] vertices, int count, bool isBack)
            {
                for (var i = 0; i < count; i++)
                {
                    var vertex = vertices[i];
                    var source = vertex.TextureCoordinate * PageSize;
                    var expected = PageCurlGeometry.MapPoint(in mapping, source);
                    TestAssert.True(
                        Vector2.Distance(vertex.Position, expected.Position) <= tolerance
                            && MathF.Abs(vertex.Depth - expected.Depth) <= tolerance
                            && MathF.Abs(vertex.Shade - expected.Shade) <= 1e-3f,
                        $"{poseCase.Name}: {(isBack ? "back" : "front")} vertex {i} {vertex} is off the reference {expected}.");
                    if (mapping.Kind == CurlMappingKind.Cylinder)
                    {
                        // The front/back split happens exactly at the tangent.
                        var facing = expected.Facing / PageSize.Y;
                        TestAssert.True(
                            isBack ? facing <= 1e-4f : facing >= -1e-4f,
                            $"{poseCase.Name}: {(isBack ? "back" : "front")} vertex {i} has facing {expected.Facing}.");
                    }
                }
            }
        }
    }

    private static void Hinge_points_stay_stationary(List<PoseCase> cases)
    {
        var tolerance = PageSize.Y * 1e-4f;
        var behindHinge = 0;
        foreach (var poseCase in cases)
        {
            var mapping = PageCurlGeometry.PrepareMapping(PageSize, poseCase.Pose, poseCase.Options);
            if (mapping.Kind == CurlMappingKind.Flat) continue;
            if (mapping.Kind == CurlMappingKind.Cone)
            {
                var apex = PageCurlGeometry.MapPoint(in mapping, mapping.Apex);
                TestAssert.True(
                    Vector2.Distance(apex.Position, mapping.Apex) <= tolerance && apex.Depth == 0,
                    $"{poseCase.Name}: cone apex moved to {apex}.");
                continue;
            }

            var (start, end) = HingeEndpoints(poseCase.Pose.HingeEdge);
            // Single-page pulls nearly parallel to the hinge make the grab
            // project behind it; the fold must still stop at the hinge.
            if (!poseCase.Options.TurnAcrossHinge && GrabIsBehindHinge(poseCase.Pose, start, end))
            {
                behindHinge++;
            }

            for (var step = 0; step <= 16; step++)
            {
                var source = Vector2.Lerp(start, end, step / 16f);
                var mapped = PageCurlGeometry.MapPoint(in mapping, source);
                TestAssert.True(
                    Vector2.Distance(mapped.Position, source) <= tolerance && MathF.Abs(mapped.Depth) <= tolerance,
                    $"{poseCase.Name}: hinge point {source} moved to {mapped}.");
            }
        }

        // Keep the generator covering the near-parallel case.
        TestAssert.True(behindHinge > 0, "No generated pose pulls behind the hinge.");
        Console.WriteLine($"MAPPING hinge-stationary poses={cases.Count} including pull-behind-hinge={behindHinge}");
    }

    // Mirrors Build's arc limit: when the grab does not project beyond the
    // hinge along the pull, no arc length is available to the cylinder.
    private static bool GrabIsBehindHinge(CurlPose pose, Vector2 hingeStart, Vector2 hingeEnd)
    {
        var drag = pose.DragStart - pose.Position;
        if (drag.LengthSquared() <= 1e-8f) return false;
        var direction = Vector2.Normalize(drag);
        var hingeProjection = MathF.Max(Vector2.Dot(hingeStart, direction), Vector2.Dot(hingeEnd, direction));
        return Vector2.Dot(pose.DragStart, direction) < hingeProjection;
    }

    // The cylinder, its rigid hinge rotation and the cone are developable:
    // a straight material segment keeps its length on the bent surface.
    private static void Material_distances_are_preserved(List<PoseCase> cases)
    {
        const int Steps = 512;
        var random = new Random(4242);
        foreach (var poseCase in cases)
        {
            var mapping = PageCurlGeometry.PrepareMapping(PageSize, poseCase.Pose, poseCase.Options);
            if (mapping.Kind == CurlMappingKind.Flat) continue;
            for (var sample = 0; sample < 4; sample++)
            {
                var from = RandomPoint(random);
                // Alternate across and along the curl, plus an arbitrary segment.
                var to = sample switch
                {
                    0 when mapping.Kind == CurlMappingKind.Cylinder => ClipToPage(from, mapping.Direction),
                    1 when mapping.Kind == CurlMappingKind.Cylinder => ClipToPage(from, mapping.Axis),
                    _ => RandomPoint(random),
                };
                var material = Vector2.Distance(from, to);
                if (material < 1) continue;
                var length = 0f;
                var previous = Lift(PageCurlGeometry.MapPoint(in mapping, from));
                for (var step = 1; step <= Steps; step++)
                {
                    var current = Lift(PageCurlGeometry.MapPoint(in mapping, Vector2.Lerp(from, to, step / (float)Steps)));
                    length += Vector3.Distance(previous, current);
                    previous = current;
                }

                TestAssert.True(
                    MathF.Abs(length - material) <= material * 2e-3f + 1e-2f,
                    $"{poseCase.Name}: segment {from}->{to} has material length {material} but surface length {length}.");
            }
        }
    }

    private static void Reference_mapping_does_not_allocate(List<PoseCase> cases)
    {
        var sum = 0f;
        foreach (var poseCase in cases.Take(8))
        {
            var mapping = PageCurlGeometry.PrepareMapping(PageSize, poseCase.Pose, poseCase.Options);
            sum += PageCurlGeometry.MapPoint(in mapping, PageSize * 0.5f).Depth;
        }

        long allocated;
        using (AllocationWindow.Begin())
        {
            var before = GC.GetAllocatedBytesForCurrentThread();
            foreach (var poseCase in cases)
            {
                var mapping = PageCurlGeometry.PrepareMapping(PageSize, poseCase.Pose, poseCase.Options);
                for (var i = 0; i < 16; i++)
                {
                    sum += PageCurlGeometry.MapPoint(in mapping, new Vector2(i * 17, i * 23)).Depth;
                }
            }

            allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        }

        TestAssert.Equal(0L, allocated);
        TestAssert.True(float.IsFinite(sum));
    }

    private static List<PoseCase> GeneratePoses()
    {
        var cases = new List<PoseCase>();
        var random = new Random(20261114);
        var w = PageSize.X;
        var h = PageSize.Y;
        var meshes = new[]
        {
            new PageCurlOptions(),
            new PageCurlOptions { MeshColumns = 24, MeshRows = 32 },
            new PageCurlOptions { MeshColumns = 7, MeshRows = 5 },
        };
        foreach (var options in meshes)
        {
            var buffer = new PageMeshBuffer(options);
            for (var k = 0; k < 12; k++)
            {
                var p = 0.02f + (0.96f * (float)random.NextDouble());
                var g = 0.1f + (0.8f * (float)random.NextDouble());
                var d = ((float)random.NextDouble() - 0.5f) * 0.6f;
                Add($"left{k}", options, buffer, PageAnchor.Left, new(w, h * g), new(w * (1 - p), h * (g + d)));
                Add($"right{k}", options, buffer, PageAnchor.Right, new(0, h * g), new(w * p, h * (g + d)));
                Add($"top{k}", options, buffer, PageAnchor.Top, new(w * g, h), new(w * (g + d), h * (1 - p)));
                Add($"bottom{k}", options, buffer, PageAnchor.Bottom, new(w * g, 0), new(w * (g + d), h * p));
                Add($"topleft{k}", options, buffer, PageAnchor.TopLeft, new(w, h * g), new(w * (1 - (p * 0.9f)), h * g * (1 - (p * 0.5f))));
                Add($"topright{k}", options, buffer, PageAnchor.TopRight, new(0, h * g), new(w * p * 0.9f, h * g * (1 - (p * 0.5f))));
                Add($"bottomright{k}", options, buffer, PageAnchor.BottomRight, new(0, h * g), new(w * p * 0.9f, h * (g + ((1 - g) * p * 0.5f))));
                Add($"bottomleft{k}", options, buffer, PageAnchor.BottomLeft, new(w, h * g), new(w * (1 - (p * 0.9f)), h * (g + ((1 - g) * p * 0.5f))));
            }
        }

        var spread = new PageCurlOptions { TurnAcrossHinge = true };
        var spreadBuffer = new PageMeshBuffer(spread);
        for (var k = 0; k < 16; k++)
        {
            var p = 0.02f + (0.96f * (float)random.NextDouble());
            var g = 0.1f + (0.8f * (float)random.NextDouble());
            var d = ((float)random.NextDouble() - 0.5f) * 0.4f;
            Add($"spread-forward{k}", spread, spreadBuffer, PageAnchor.Left, new(w, h * g), new(w * (1 - (2 * p)), h * (g + d)));
            Add($"spread-backward{k}", spread, spreadBuffer, PageAnchor.Right, new(0, h * g), new(w * 2 * p, h * (g + d)));
        }

        // Endpoints and the 50% spread threshold.
        foreach (var p in new[] { 0.001f, 0.5f, 0.999f })
        {
            Add($"spread-p{p}", spread, spreadBuffer, PageAnchor.Left, new(w, h * 0.5f), new(w * (1 - (2 * p)), h * 0.5f));
        }

        return cases;

        void Add(string name, PageCurlOptions options, PageMeshBuffer buffer, PageAnchor anchor, Vector2 grab, Vector2 pointer)
        {
            var controller = new PageTurnController(options);
            TestAssert.True(controller.BeginDrag(grab, PageSize, anchor), $"{name}: drag did not start.");
            controller.UpdateDrag(pointer);
            cases.Add(new(name, options, buffer, controller.GetCurlPose(PageSize)));
            // Settling poses reuse the release trajectory.
            controller.EndDrag();
            for (var frame = 0; frame < 2 && controller.Tick(0.05); frame++)
            {
                cases.Add(new($"{name}-settle{frame}", options, buffer, controller.GetCurlPose(PageSize)));
            }
        }
    }

    private static (Vector2 Start, Vector2 End) HingeEndpoints(PageEdge edge) => edge switch
    {
        PageEdge.Top => (Vector2.Zero, new Vector2(PageSize.X, 0)),
        PageEdge.Right => (new Vector2(PageSize.X, 0), PageSize),
        PageEdge.Bottom => (new Vector2(0, PageSize.Y), PageSize),
        PageEdge.Left => (Vector2.Zero, new Vector2(0, PageSize.Y)),
        _ => throw new InvalidOperationException($"Pose has no physical hinge: {edge}."),
    };

    private static Vector2 RandomPoint(Random random) =>
        new((float)random.NextDouble() * PageSize.X, (float)random.NextDouble() * PageSize.Y);

    // The farthest page point from origin along direction (both ways).
    private static Vector2 ClipToPage(Vector2 origin, Vector2 direction)
    {
        var t = float.MaxValue;
        if (MathF.Abs(direction.X) > 1e-6f)
            t = MathF.Min(t, MathF.Max((0 - origin.X) / direction.X, (PageSize.X - origin.X) / direction.X));
        if (MathF.Abs(direction.Y) > 1e-6f)
            t = MathF.Min(t, MathF.Max((0 - origin.Y) / direction.Y, (PageSize.Y - origin.Y) / direction.Y));
        return origin + (direction * t);
    }

    private static Vector3 Lift(MappedPoint point) => new(point.Position, point.Depth);

    private sealed record PoseCase(string Name, PageCurlOptions Options, PageMeshBuffer Buffer, CurlPose Pose);
}
