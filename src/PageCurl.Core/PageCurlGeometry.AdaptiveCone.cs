using System.Diagnostics;
using System.Numerics;

namespace PageCurl.Core;

public static partial class PageCurlGeometry
{
    // A pinned-corner turn rolls the page onto a cone whose apex is the pinned
    // corner. The mapping is linear along each material ray from the apex
    // (a cone generator): distance scales by the cone sine, depth by the cone
    // cosine, and the screen angle is the material angle divided by the cone
    // sine. Shade depends on the angle alone. Cutting the page into wedges
    // around the apex therefore needs subdivision only in angle.

    /// <summary>
    /// Largest number of wedges in one cone mesh, the cuts at the far corner
    /// and at an angle wrap included. Matches the edge strips' total budget.
    /// </summary>
    internal const int AdaptiveMaximumConeWedges = AdaptiveMaximumBendSteps * 2;

    /// <summary>
    /// Radius of the ring cut around the apex, as a fraction of the page
    /// diagonal. The reference mapping gives the apex itself full shade, so a
    /// triangle from the apex to the page edge would spread that highlight
    /// across the whole wedge. Inside the ring it stays within a sliver; outside
    /// it, every vertex of a wedge lies on one of its two generators, so shade
    /// interpolates exactly along each generator.
    /// </summary>
    private const float AdaptiveConeApexRing = 1f / 256f;

    // Up to four rays bounding the angle ranges: both page edges at the apex,
    // the far corner, and a wrap of the material angle.
    private const int AdaptiveMaximumConeRanges = 3;

    private static void BuildConeWedges(PageAdaptiveMeshBuffer buffer, in CurlMapping mapping)
    {
        var pageSize = mapping.PageSize;
        var apex = mapping.Apex;
        var width = pageSize.X;
        var height = pageSize.Y;

        // Apex frame: local x runs from the apex along its horizontal page
        // edge, local y along its vertical edge; a ray at local angle beta in
        // [0, pi/2] covers the page. Its material angle from the grab vector
        // is phi0 + orientation * beta.
        var signX = apex.X > 0 ? -1f : 1f;
        var signY = apex.Y > 0 ? -1f : 1f;
        var orientation = signX * signY;
        var phi0 = SignedAngle(mapping.GrabVector, new Vector2(signX, 0));
        var cornerBeta = MathF.Atan2(height, width);
        var diagonal = pageSize.Length();
        var ring = MathF.Min(diagonal * AdaptiveConeApexRing, MathF.Min(width, height) * 0.5f);
        var epsilon = 1e-5f;

        // A wrap occurs only when the grab vector points away from the page
        // quadrant: the reference mapping's angle jumps from +pi to -pi there.
        var wrapBeta = orientation > 0 ? MathF.PI - phi0 : phi0 + MathF.PI;
        var hasWrap = wrapBeta > epsilon && wrapBeta < (MathF.PI * 0.5f) - epsilon
            && MathF.Abs(wrapBeta - cornerBeta) > epsilon;

        Span<float> bounds = stackalloc float[AdaptiveMaximumConeRanges + 1];
        var boundCount = 0;
        bounds[boundCount++] = 0;
        AddSortedBound(bounds, ref boundCount, cornerBeta);
        if (hasWrap) AddSortedBound(bounds, ref boundCount, wrapBeta);
        bounds[boundCount++] = MathF.PI * 0.5f;

        // Step in screen angle. A wedge of screen angle d draws every point of
        // its far chord at most about rho * d * d * (1 - sine^2) / 8 page units
        // from its exact material point (rho the distance from the apex); the
        // diagonal bounds rho. Steps are also capped so shade stays smooth.
        var sine = mapping.ConeSine;
        var flatness = MathF.Max(0, 1f - (sine * sine));
        var step = flatness > 0
            ? MathF.Min(AdaptiveMaximumStepAngle, MathF.Sqrt(8f * AdaptiveMaterialTolerance / (diagonal * flatness)))
            : AdaptiveMaximumStepAngle;
        Span<int> steps = stackalloc int[AdaptiveMaximumConeRanges];
        var rangeCount = boundCount - 1;
        var total = CountConeSteps(bounds, rangeCount, sine, step, steps);
        for (var attempt = 0; total > AdaptiveMaximumConeWedges && attempt < 64; attempt++)
        {
            // Loosen until the budget holds, as edge strips do.
            var screenRange = MathF.PI * 0.5f / sine;
            step = MathF.Max(step * 1.05f, screenRange / (AdaptiveMaximumConeWedges - rangeCount));
            total = CountConeSteps(bounds, rangeCount, sine, step, steps);
        }

        Debug.Assert(total <= AdaptiveMaximumConeWedges, "Cone wedge budget exceeded.");

        var apexVertex = MapConeVertex(in mapping, apex);
        var frontCount = 0;
        var backCount = 0;
        var flip = orientation < 0;
        ConeRay previous = default;
        var hasPrevious = false;
        for (var range = 0; range < rangeCount; range++)
        {
            var low = bounds[range];
            var high = bounds[range + 1];
            var count = steps[range];
            if (count == 0) continue;

            for (var k = hasPrevious ? 1 : 0; k <= count; k++)
            {
                var beta = k == count ? high : low + ((high - low) * (k / (float)count));
                var ray = CreateConeRay(in mapping, beta, cornerBeta, ring, signX, signY, width, height);
                if (k == count && hasWrap && high == wrapBeta)
                {
                    // The wrap ray closes this range on its own branch of the
                    // angle (+pi or -pi) ...
                    ray = MapConeRayOnBranch(in mapping, ray, phi0 + (orientation * wrapBeta));
                }

                if (hasPrevious)
                {
                    EmitConeWedge(buffer, apexVertex, in previous, in ray, flip, ref frontCount, ref backCount);
                }

                previous = ray;
                hasPrevious = true;
            }

            if (range + 1 < rangeCount && hasWrap && high == wrapBeta)
            {
                // ... and opens the next range on the other branch.
                var wrapped = phi0 + (orientation * wrapBeta);
                wrapped -= MathF.CopySign(2f * MathF.PI, wrapped);
                previous = MapConeRayOnBranch(in mapping, previous, wrapped);
            }
        }

        buffer.FrontVertexCount = frontCount;
        buffer.BackVertexCount = backCount;
        buffer.FrontStripCount = 0;
        buffer.BackStripCount = 0;
        buffer.LastBuildReorderedStrips = false;
    }

    private static void AddSortedBound(Span<float> bounds, ref int count, float value)
    {
        var index = count;
        while (index > 0 && bounds[index - 1] > value)
        {
            bounds[index] = bounds[index - 1];
            index--;
        }

        bounds[index] = value;
        count++;
    }

    private static int CountConeSteps(ReadOnlySpan<float> bounds, int rangeCount, float sine, float step, Span<int> steps)
    {
        var total = 0;
        for (var range = 0; range < rangeCount; range++)
        {
            var width = bounds[range + 1] - bounds[range];
            steps[range] = width <= 1e-6f ? 0 : Math.Max(1, (int)MathF.Ceiling(width / sine / step));
            total += steps[range];
        }

        return total;
    }

    // One generator: its point on the ring and on the far page edge, in page
    // coordinates and mapped. Points on page edges get exact edge coordinates,
    // so neighbouring wedges share bit-identical vertices.
    private static ConeRay CreateConeRay(
        in CurlMapping mapping,
        float beta,
        float cornerBeta,
        float ring,
        float signX,
        float signY,
        float width,
        float height)
    {
        Vector2 far;
        if (beta == cornerBeta)
        {
            far = new Vector2(width, height);
        }
        else if (beta < cornerBeta)
        {
            far = new Vector2(width, Math.Clamp(width * MathF.Tan(beta), 0, height));
        }
        else
        {
            far = new Vector2(Math.Clamp(height / MathF.Tan(beta), 0, width), height);
        }

        var (sin, cos) = MathF.SinCos(beta);
        var near = new Vector2(Math.Clamp(ring * cos, 0, width), Math.Clamp(ring * sin, 0, height));
        var nearSource = FromApexFrame(near, signX, signY, width, height);
        var farSource = FromApexFrame(far, signX, signY, width, height);
        return new ConeRay(
            MapConeVertex(in mapping, nearSource),
            MapConeVertex(in mapping, farSource));
    }

    private static Vector2 FromApexFrame(Vector2 local, float signX, float signY, float width, float height) => new(
        signX > 0 ? local.X : width - local.X,
        signY > 0 ? local.Y : height - local.Y);

    // Re-maps a ray's points with an explicit material angle: at a wrap the
    // reference angle is +pi on one side and -pi on the other.
    private static ConeRay MapConeRayOnBranch(in CurlMapping mapping, in ConeRay ray, float materialAngle)
    {
        return new ConeRay(Remap(in mapping, ray.Near, materialAngle), Remap(in mapping, ray.Far, materialAngle));

        static MeshVertex Remap(in CurlMapping mapping, MeshVertex vertex, float materialAngle)
        {
            var source = vertex.TextureCoordinate * mapping.PageSize;
            var point = MapConeGenerator(in mapping, Vector2.Distance(source, mapping.Apex), materialAngle);
            return new MeshVertex(point.Position, vertex.TextureCoordinate, point.Shade, point.Depth);
        }
    }

    private static void EmitConeWedge(
        PageAdaptiveMeshBuffer buffer,
        MeshVertex apex,
        in ConeRay first,
        in ConeRay second,
        bool flip,
        ref int frontCount,
        ref int backCount)
    {
        // Material order with positive orientation: apex, then the ray at the
        // smaller local angle first unless the apex frame is mirrored.
        var a = flip ? second : first;
        var b = flip ? first : second;

        // Classify by surface orientation, as the grid does per triangle: the
        // whole wedge turns one way, so its outer corners decide.
        var isBack = Cross(a.Far.Position - apex.Position, b.Far.Position - apex.Position) < 0;
        var target = isBack ? buffer.BackVertices : buffer.FrontVertices;
        ref var count = ref isBack ? ref backCount : ref frontCount;
        Debug.Assert(count + 9 <= target.Length, "Adaptive stream capacity exceeded.");
        target[count++] = apex;
        target[count++] = a.Near;
        target[count++] = b.Near;
        target[count++] = a.Near;
        target[count++] = a.Far;
        target[count++] = b.Far;
        target[count++] = a.Near;
        target[count++] = b.Far;
        target[count++] = b.Near;
    }

    private static MeshVertex MapConeVertex(in CurlMapping mapping, Vector2 source)
    {
        var point = MapCone(in mapping, source);
        var pageSize = mapping.PageSize;
        var texture = new Vector2(
            Math.Clamp(source.X / pageSize.X, 0, 1),
            Math.Clamp(source.Y / pageSize.Y, 0, 1));
        return new MeshVertex(point.Position, texture, point.Shade, point.Depth);
    }

    private readonly record struct ConeRay(MeshVertex Near, MeshVertex Far);
}
