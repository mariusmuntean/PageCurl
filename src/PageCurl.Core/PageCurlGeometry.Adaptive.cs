using System.Diagnostics;
using System.Numerics;

namespace PageCurl.Core;

public static partial class PageCurlGeometry
{
    // The cylinder mapping depends only on a point's projection onto the pull
    // direction. Cutting the page along lines of constant projection gives
    // slabs on which the mapping is affine (flat and turned-over regions) or
    // a chord of the bend. Slab order along the pull is depth order.

    /// <summary>
    /// Largest error, in page units, of the material point drawn at any screen
    /// position of a bend chord. Near the front/back tangent the page is seen
    /// edge-on, so a small screen error moves the sampled texture a long way;
    /// bounding the material error refines exactly there.
    /// </summary>
    private const float AdaptiveMaterialTolerance = 0.01f;

    /// <summary>Largest bend angle covered by one slab, so shading stays smooth.</summary>
    private const float AdaptiveMaximumStepAngle = MathF.PI / 8f;

    // Per side of the tangent.
    internal const int AdaptiveMaximumBendSteps = 96;

    // Interior cuts: both sides' steps (at most the budget each), the first
    // and last visible bend angle, and the tangent.
    private const int AdaptiveMaximumCuts = (AdaptiveMaximumBendSteps * 2) + 3;

    // A slab is a rectangle clipped by two parallel lines: at most six corners,
    // four fan triangles. Rounding at a page corner can add one more point to
    // a slab; there are four page corners.
    internal const int AdaptiveStreamCapacity = (((AdaptiveMaximumCuts + 1) * 4) + 8) * 3;

    // One slab between each pair of neighbouring cuts, including the page ends.
    internal const int AdaptiveMaximumStrips = AdaptiveMaximumCuts + 1;

    /// <summary>
    /// Builds a mesh that follows the curl instead of a fixed grid: the page is
    /// cut into strips parallel to the curl axis, with steps over the bend
    /// sized from the radius, and an exact cut at the front/back tangent.
    /// Every vertex is the exact image of its material point. The result is
    /// far smaller than <see cref="Build"/>'s and needs no depth sort.
    /// </summary>
    /// <remarks>
    /// <see cref="PageCurlOptions.MeshColumns"/> and <see cref="PageCurlOptions.MeshRows"/>
    /// are ignored. Inactive or invalid poses produce the same flat quad as
    /// <see cref="Build"/>.
    /// </remarks>
    /// <exception cref="NotSupportedException">
    /// The pose is a pinned-corner turn, or <see cref="PageCurlOptions.TurnAcrossHinge"/>
    /// is set; adaptive tessellation does not cover those turns yet.
    /// </exception>
    public static void BuildAdaptive(
        PageAdaptiveMeshBuffer buffer,
        Vector2 pageSize,
        CurlPose pose,
        PageCurlOptions options) =>
        BuildAdaptiveCore(buffer, pageSize, pose, options, allowTurnAcrossHinge: false);

    /// <summary>
    /// <see cref="BuildAdaptive"/>, optionally including turns across the hinge
    /// and pinned-corner (cone) turns.
    /// </summary>
    /// <remarks>
    /// Spread strips (G2) and cone wedges (G3) are complete and tested, but the
    /// public entry point keeps rejecting them: accepting them changes an
    /// existing G1 assertion, which is left to a separate, approved change.
    /// The rigid hinge rotation is applied to every vertex after the cylinder
    /// mapping, as in <see cref="Build"/>; each stream's strips are reordered
    /// by depth if the rotation breaks their order.
    /// </remarks>
    internal static void BuildAdaptiveCore(
        PageAdaptiveMeshBuffer buffer,
        Vector2 pageSize,
        CurlPose pose,
        PageCurlOptions options,
        bool allowTurnAcrossHinge,
        bool allowPinnedCorners = false)
    {
        ArgumentNullException.ThrowIfNull(buffer);
        ArgumentNullException.ThrowIfNull(options);
        options.Validate();

        var mapping = PrepareMappingCore(pageSize, pose, options);
        switch (mapping.Kind)
        {
            case CurlMappingKind.Cone when allowPinnedCorners:
                BuildConeWedges(buffer, in mapping);
                return;
            case CurlMappingKind.Cone:
                throw new NotSupportedException("Adaptive tessellation does not support pinned-corner turns yet.");
            case CurlMappingKind.Cylinder when mapping.TurnAcrossHinge && !allowTurnAcrossHinge:
                throw new NotSupportedException("Adaptive tessellation does not support turns across the hinge yet.");
            case CurlMappingKind.Cylinder:
                BuildCylinderStrips(buffer, in mapping);
                return;
            default:
                WriteFlatQuad(buffer.FrontVertices, pageSize);
                buffer.FrontVertexCount = 6;
                buffer.BackVertexCount = 0;
                return;
        }
    }

    private static void BuildCylinderStrips(PageAdaptiveMeshBuffer buffer, in CurlMapping mapping)
    {
        var pageSize = mapping.PageSize;
        var direction = mapping.Direction;
        Span<Vector2> corners = stackalloc Vector2[4]
        {
            Vector2.Zero,
            new(pageSize.X, 0),
            pageSize,
            new(0, pageSize.Y),
        };
        Span<float> cornerProjections = stackalloc float[4];
        var minimum = float.PositiveInfinity;
        var maximum = float.NegativeInfinity;
        for (var i = 0; i < 4; i++)
        {
            var projection = Vector2.Dot(corners[i], direction);
            cornerProjections[i] = projection;
            minimum = MathF.Min(minimum, projection);
            maximum = MathF.Max(maximum, projection);
        }

        Span<float> cuts = stackalloc float[AdaptiveMaximumCuts + 2];
        var cutCount = CollectCuts(cuts, in mapping, minimum, maximum, MathF.Max(pageSize.X, pageSize.Y) * 1e-5f);

        var frontCount = 0;
        var backCount = 0;
        var frontStrips = 0;
        var backStrips = 0;
        var spread = mapping.TurnAcrossHinge;
        var tangent = mapping.CurlStart + (mapping.Radius * mapping.TangentAngle);
        Span<Vector2> polygon = stackalloc Vector2[12];
        for (var slab = 0; slab + 1 < cutCount; slab++)
        {
            var lower = cuts[slab];
            var upper = cuts[slab + 1];
            var pointCount = ClipSlab(polygon, corners, cornerProjections, lower, upper);
            if (pointCount < 3)
            {
                continue;
            }

            // Slabs never straddle the tangent, so the midpoint classifies them.
            var isBack = mapping.FacingSign * (tangent - ((lower + upper) * 0.5f)) < 0;
            var target = isBack ? buffer.BackVertices : buffer.FrontVertices;
            ref var count = ref isBack ? ref backCount : ref frontCount;
            Debug.Assert(count + ((pointCount - 2) * 3) <= target.Length, "Adaptive stream capacity exceeded.");
            var stripStart = count;
            var first = MapStripVertex(in mapping, polygon[0]);
            var previous = MapStripVertex(in mapping, polygon[1]);
            var depthSum = first.Depth + previous.Depth;
            for (var i = 2; i < pointCount; i++)
            {
                var current = MapStripVertex(in mapping, polygon[i]);
                target[count++] = first;
                target[count++] = previous;
                target[count++] = current;
                previous = current;
                depthSum += current.Depth;
            }

            if (spread)
            {
                var strips = isBack ? buffer.BackStrips : buffer.FrontStrips;
                ref var stripCount = ref isBack ? ref backStrips : ref frontStrips;
                strips[stripCount++] = new PageAdaptiveMeshBuffer.AdaptiveStrip
                {
                    Start = stripStart,
                    Count = count - stripStart,
                    Depth = depthSum / pointCount,
                };
            }
        }

        buffer.FrontVertexCount = frontCount;
        buffer.BackVertexCount = backCount;
        buffer.LastBuildReorderedStrips = false;
        buffer.FrontStripCount = frontStrips;
        buffer.BackStripCount = backStrips;
        if (spread)
        {
            // Slab order along the pull is depth order before the hinge
            // rotation. The rotation tilts the sheet, so check each stream
            // and sort its few strips by mean depth only if the order broke.
            buffer.LastBuildReorderedStrips |= OrderStripsByDepth(buffer.FrontVertices, frontCount, buffer.FrontStrips, frontStrips, buffer.ReorderScratch);
            buffer.LastBuildReorderedStrips |= OrderStripsByDepth(buffer.BackVertices, backCount, buffer.BackStrips, backStrips, buffer.ReorderScratch);
        }
    }

    // Stable insertion sort of whole strips, far to near, without allocating.
    private static bool OrderStripsByDepth(
        MeshVertex[] vertices,
        int vertexCount,
        PageAdaptiveMeshBuffer.AdaptiveStrip[] strips,
        int stripCount,
        MeshVertex[] scratch)
    {
        var ordered = true;
        for (var i = 1; i < stripCount && ordered; i++)
        {
            ordered = strips[i - 1].Depth <= strips[i].Depth;
        }

        if (ordered)
        {
            return false;
        }

        for (var i = 1; i < stripCount; i++)
        {
            var strip = strips[i];
            var j = i - 1;
            while (j >= 0 && strips[j].Depth > strip.Depth)
            {
                strips[j + 1] = strips[j];
                j--;
            }

            strips[j + 1] = strip;
        }

        vertices.AsSpan(0, vertexCount).CopyTo(scratch);
        var written = 0;
        for (var i = 0; i < stripCount; i++)
        {
            scratch.AsSpan(strips[i].Start, strips[i].Count).CopyTo(vertices.AsSpan(written));
            written += strips[i].Count;
        }

        Debug.Assert(written == vertexCount, "Reordered strips do not cover the stream.");
        return true;
    }

    // Sorted cut projections from the page's minimum to its maximum: the curl
    // start, evenly spaced bend angles up to the end of the half turn, and the
    // tangent, keeping only those strictly inside the page.
    private static int CollectCuts(Span<float> cuts, in CurlMapping mapping, float minimum, float maximum, float epsilon)
    {
        var count = 0;
        cuts[count++] = minimum;
        var radius = mapping.Radius;
        var start = mapping.CurlStart;
        var firstAngle = Math.Clamp((minimum - start) / radius, 0, MathF.PI);
        var lastAngle = Math.Clamp((maximum - start) / radius, 0, MathF.PI);
        if (lastAngle > firstAngle)
        {
            var tangentAngle = mapping.TangentAngle;
            AddInteriorCut(cuts, ref count, start + (radius * firstAngle), minimum, maximum, epsilon);
            AddInteriorCut(cuts, ref count, start + (radius * lastAngle), minimum, maximum, epsilon);
            AddInteriorCut(cuts, ref count, start + (radius * tangentAngle), minimum, maximum, epsilon);
            // Walk away from the tangent on each visible side; steps grow
            // with the distance from it.
            AddBendSteps(cuts, ref count, start, radius, tangentAngle, firstAngle, MathF.Min(lastAngle, tangentAngle), -1, minimum, maximum, epsilon);
            AddBendSteps(cuts, ref count, start, radius, tangentAngle, MathF.Max(firstAngle, tangentAngle), lastAngle, 1, minimum, maximum, epsilon);
        }

        // Insertion sort of the few interior cuts, then drop near-duplicates.
        for (var i = 2; i < count; i++)
        {
            var value = cuts[i];
            var j = i - 1;
            while (j >= 1 && cuts[j] > value)
            {
                cuts[j + 1] = cuts[j];
                j--;
            }

            cuts[j + 1] = value;
        }

        var unique = 1;
        for (var i = 1; i < count; i++)
        {
            if (cuts[i] - cuts[unique - 1] > epsilon)
            {
                cuts[unique++] = cuts[i];
            }
        }

        cuts[unique++] = maximum;
        return unique;
    }

    // Steps across [low, high] on one side of the tangent, starting from the
    // end nearest it. A chord of angle d at distance a from the tangent maps
    // a screen point to a material point at most about r*d*d*cot(a)/8 away
    // (r*d/4 for the chord touching the tangent), and its sagitta is r*d*d/8.
    // When the tolerance would need more than the step budget (very large
    // radii or pages), the tolerance is loosened until the steps fit.
    private static void AddBendSteps(
        Span<float> cuts,
        ref int count,
        float start,
        float radius,
        float tangentAngle,
        float low,
        float high,
        int side,
        float minimum,
        float maximum,
        float epsilon)
    {
        if (high - low <= 1e-6f)
        {
            return;
        }

        var tolerance = AdaptiveMaterialTolerance;
        for (var attempt = 0; attempt < 8; attempt++)
        {
            var needed = WalkBendSide(Span<float>.Empty, ref count, start, radius, tangentAngle, low, high, side, minimum, maximum, epsilon, tolerance, write: false);
            if (needed <= AdaptiveMaximumBendSteps)
            {
                WalkBendSide(cuts, ref count, start, radius, tangentAngle, low, high, side, minimum, maximum, epsilon, tolerance, write: true);
                return;
            }

            var ratio = needed / (float)AdaptiveMaximumBendSteps;
            tolerance *= MathF.Max(1.25f, ratio * ratio);
        }

        // Unreachable for finite input; keep the budget regardless.
        for (var i = 1; i < AdaptiveMaximumBendSteps; i++)
        {
            AddInteriorCut(cuts, ref count, start + (radius * (low + ((high - low) * (i / (float)AdaptiveMaximumBendSteps)))), minimum, maximum, epsilon);
        }
    }

    // Returns the number of steps the walk takes, or one more than the budget
    // if it would exceed it. Only writes cuts when asked to.
    private static int WalkBendSide(
        Span<float> cuts,
        ref int count,
        float start,
        float radius,
        float tangentAngle,
        float low,
        float high,
        int side,
        float minimum,
        float maximum,
        float epsilon,
        float tolerance,
        bool write)
    {
        var touchingStep = 4f * tolerance / radius;
        var sagittaStep = MathF.Sqrt(8f * tolerance / radius);
        var angle = side < 0 ? high : low;
        var end = side < 0 ? low : high;
        for (var step = 0; step <= AdaptiveMaximumBendSteps; step++)
        {
            var fromTangent = MathF.Abs(angle - tangentAngle);
            var materialStep = MathF.Sqrt(8f * tolerance * MathF.Tan(MathF.Min(fromTangent, 1.5f)) / radius);
            var stepAngle = MathF.Min(
                AdaptiveMaximumStepAngle,
                MathF.Min(sagittaStep, MathF.Max(touchingStep, materialStep)));
            if (MathF.Abs(end - angle) <= stepAngle * 1.05f)
            {
                return step;
            }

            angle += side * stepAngle;
            if (write)
            {
                AddInteriorCut(cuts, ref count, start + (radius * angle), minimum, maximum, epsilon);
            }
        }

        return AdaptiveMaximumBendSteps + 1;
    }

    private static void AddInteriorCut(Span<float> cuts, ref int count, float value, float minimum, float maximum, float epsilon)
    {
        if (value > minimum + epsilon && value < maximum - epsilon)
        {
            cuts[count++] = value;
        }
    }

    // Walks the page boundary and keeps the part between two cut lines. Each
    // crossing is computed from its page edge and cut value alone, so the two
    // slabs sharing a cut produce bit-identical points and no crack.
    private static int ClipSlab(
        Span<Vector2> polygon,
        ReadOnlySpan<Vector2> corners,
        ReadOnlySpan<float> projections,
        float lower,
        float upper)
    {
        var count = 0;
        for (var edge = 0; edge < 4; edge++)
        {
            var next = (edge + 1) & 3;
            var startProjection = projections[edge];
            var endProjection = projections[next];
            if (startProjection >= lower && startProjection <= upper)
            {
                Append(polygon, ref count, corners[edge]);
            }

            // Along the edge, crossings appear in projection order.
            var increasing = endProjection > startProjection;
            var firstCut = increasing ? lower : upper;
            var secondCut = increasing ? upper : lower;
            AppendCrossing(polygon, ref count, corners[edge], corners[next], startProjection, endProjection, firstCut);
            AppendCrossing(polygon, ref count, corners[edge], corners[next], startProjection, endProjection, secondCut);
        }

        if (count > 1 && polygon[0] == polygon[count - 1])
        {
            count--;
        }

        return count;
    }

    private static void AppendCrossing(
        Span<Vector2> polygon,
        ref int count,
        Vector2 start,
        Vector2 end,
        float startProjection,
        float endProjection,
        float cut)
    {
        if ((startProjection - cut) * (endProjection - cut) >= 0)
        {
            return;
        }

        var amount = (cut - startProjection) / (endProjection - startProjection);
        Append(polygon, ref count, start + ((end - start) * amount));
    }

    private static void Append(Span<Vector2> polygon, ref int count, Vector2 point)
    {
        if (count == 0 || polygon[count - 1] != point)
        {
            polygon[count++] = point;
        }
    }

    private static MeshVertex MapStripVertex(in CurlMapping mapping, Vector2 source)
    {
        var point = MapCylinderSurface(in mapping, source);
        if (mapping.TurnAcrossHinge)
        {
            point = RotateAcrossHinge(in mapping, point);
        }

        var pageSize = mapping.PageSize;
        var texture = new Vector2(
            Math.Clamp(source.X / pageSize.X, 0, 1),
            Math.Clamp(source.Y / pageSize.Y, 0, 1));
        return new MeshVertex(point.Position, texture, point.Shade, point.Depth);
    }
}
